using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace MediaDownloader.Core;

public sealed class MediaService(IToolRunner runner, string tools)
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".webm", ".mov", ".flv", ".ts", ".m4v", ".avi", ".3gp", ".ogv" };

    private IEnumerable<string> Common(string url, YouTubeProxy? proxy)
    {
        if (Media.Platform(url) == null) throw new ArgumentException("Укажите ссылку YouTube или Rutube.");
        string[] runtime = OperatingSystem.IsWindows()
            ? ["--no-js-runtimes", "--js-runtimes", "deno:" + Path.Combine(tools, "deno.exe")] : [];
        return ["--ignore-config", "--no-plugin-dirs", "--no-playlist", "--playlist-end", "1",
            "--encoding", "utf-8", "--socket-timeout", "18", "--extractor-retries", "2",
            "--ffmpeg-location", tools, "--no-colors", .. runtime, .. (proxy?.ArgumentsFor(url) ?? [])];
    }

    public async Task<Preview> Inspect(string url, CancellationToken token, YouTubeProxy? proxy = null)
    {
        Preview? info = null;
        await runner.Run("yt-dlp", [.. Common(url, proxy), "--simulate", "--print", "%(.{title,duration,thumbnail})j",
            "--", url], tools, line => info = JsonSerializer.Deserialize<Preview>(line), token);
        return info ?? throw new InvalidDataException("Нет данных о видео.");
    }

    public async Task<string> Execute(Job job, IProgress<Update> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string folder = Path.GetFullPath(job.Folder);
        Directory.CreateDirectory(folder);
        string temp = Directory.CreateDirectory(Path.Combine(folder, $".media-{Guid.NewGuid():N}")).FullName;
        try
        {
            string source, title;
            if (job.Local)
            {
                if (job.Kind != OutputKind.Mp3 || !File.Exists(job.Source))
                    throw new FileNotFoundException("Исходный файл недоступен.");
                source = Path.GetFullPath(job.Source);
                title = Path.GetFileNameWithoutExtension(source);
            }
            else
            {
                (source, title) = await Download(job, temp, progress, token);
            }

            var result = source;
            if (job.Kind == OutputKind.Mp3)
            {
                progress.Report(new(Stage.Convert));
                var audio = await Probe(source, "a:0", temp, token);
                result = Path.Combine(temp, "result.mp3");
                await Convert(source, result, job.QualityIndex, audio, temp, progress, token);
            }
            else if (!VideoExtensions.Contains(Path.GetExtension(result)))
                throw new InvalidDataException("Неизвестный формат видео.");

            progress.Report(new(Stage.Verify));
            var final = await Probe(result, job.Kind == OutputKind.Mp3 ? "a:0" : "V:0", temp, token);
            if (job.Kind == OutputKind.Mp3 && final.Codec != "mp3")
                throw new InvalidDataException("Ошибка проверки MP3.");
            token.ThrowIfCancellationRequested();
            return Publish(result, folder, Media.SafeTitle(title));
        }
        finally
        {
            try { Directory.Delete(temp, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<(string Path, string Title)> Download(Job job, string temp, IProgress<Update> progress, CancellationToken token)
    {
        string? title = null;
        string? file = null;
        progress.Report(new(Stage.Download));
        await runner.Run("yt-dlp", [.. Common(job.Source, job.Proxy), "--no-simulate", "--newline", "--progress",
            "--progress-delta", "0.35", "--concurrent-fragments", "4", "--abort-on-unavailable-fragments",
            "--match-filters", "!is_live & !is_upcoming", "-f", Media.Format(job.Kind, job.QualityIndex),
            "-o", "input.%(ext)s", "--print", "before_dl:TITLE:%(title)j",
            "--print", "after_move:FILE:%(filepath)j",
            "--progress-template", "download:DL|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
            "--", job.Source], temp, line =>
        {
            if (line.StartsWith("TITLE:", StringComparison.Ordinal))
            {
                title = JsonSerializer.Deserialize<string>(line[6..]);
                progress.Report(new(Stage.Download, Title: title));
            }
            else if (line.StartsWith("FILE:", StringComparison.Ordinal))
                file = JsonSerializer.Deserialize<string>(line[5..]);
            else if (Media.Progress(line) is { } update) progress.Report(update);
        }, token);

        if (file == null) throw new InvalidDataException("Нет доступной записи. Проверьте ссылку и статус трансляции.");
        var path = Path.GetFullPath(file, temp);
        if (!string.Equals(Path.GetDirectoryName(path), temp, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileNameWithoutExtension(path) != "input" || !File.Exists(path))
            throw new InvalidDataException("Загрузчик не вернул ожидаемый файл.");
        return (path, title ?? "Media");
    }

    private sealed record StreamInfo(string Codec, int Channels, double? Duration);

    private async Task<StreamInfo> Probe(string file, string select, string temp, CancellationToken token)
    {
        var json = new StringBuilder();
        await runner.Run("ffprobe", ["-v", "error", "-protocol_whitelist", "file",
            "-select_streams", select, "-show_entries", "stream=codec_name,channels:format=duration",
            "-of", "json", file], temp, line => json.AppendLine(line), token);
        using var doc = JsonDocument.Parse(json.ToString());
        var streams = doc.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() == 0)
            throw new InvalidDataException(select == "a:0" ? "В файле нет звуковой дорожки." : "В файле нет видео.");
        var stream = streams[0];
        var duration = doc.RootElement.GetProperty("format").TryGetProperty("duration", out var d)
            ? Media.Number(d.GetString()) : null;
        return new(stream.GetProperty("codec_name").GetString() ?? "",
            stream.TryGetProperty("channels", out var c) ? c.GetInt32() : 0, duration);
    }

    private async Task Convert(string input, string output, int quality, StreamInfo audio, string temp,
        IProgress<Update> progress, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        await runner.Run("ffmpeg", ["-nostdin", "-v", "error", "-xerror", "-nostats", "-progress", "pipe:1",
            "-protocol_whitelist", "file", "-i", input, "-map", "0:a:0", "-vn", "-map_metadata", "0",
            .. Media.AudioOptions(audio.Codec, audio.Channels, quality), "-id3v2_version", "3", "-n", output],
            temp, line =>
        {
            if (!line.StartsWith("out_time_us=", StringComparison.Ordinal) || audio.Duration is not > 0 ||
                Media.Number(line[12..]) is not double us) return;
            var ratio = Math.Clamp(us / 1e6 / audio.Duration.Value, 0, 1);
            progress.Report(new(Stage.Convert, ratio * 100,
                SecondsLeft: ratio > 0 ? watch.Elapsed.TotalSeconds * (1 - ratio) / ratio : null));
        }, token);
    }

    private static string Publish(string source, string folder, string title)
    {
        for (int i = 0; ; i++)
        {
            var suffix = i == 0 ? "" : $" ({i})";
            string path = Path.Combine(folder, title + suffix + Path.GetExtension(source));
            try { File.Move(source, path); return path; }
            catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { }
        }
    }
}
