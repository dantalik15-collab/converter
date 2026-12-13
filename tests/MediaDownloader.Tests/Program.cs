using System.Diagnostics;
using MediaDownloader.Core;

int tests = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("OK " + description);
    tests++;
}

Check(Media.Platform("https://www.youtube.com/watch?v=test") == "YouTube", "YouTube URL");
Check(Media.Platform("https://youtu.be/123") == "YouTube", "Short URL");
Check(Media.Platform("https://rutube.ru/video/test/") == "Rutube", "Rutube URL");
foreach (var value in new[] { "https://rutube.ru.example.org/1", "file:///test", "--exec", "https://youtube.com@localhost/test", "https://youtube.com/" })
    Check(Media.Platform(value) == null, "Reject " + value);
Check(Media.SafeTitle("con.mp4") == "_con.mp4" && Media.SafeTitle("a:/b? .") == "a__b_", "Windows filenames");
Check(Media.SafeTitle(new string('t', 119) + "🎬").Length == 119, "No split surrogate");
Check(Media.Clock(3601) == "1:00:01" && Media.Clock(null) == "—", "Clock");
Check(Media.Progress("DL|100|NA|400|512.3|2") is { Percent: 25, BytesPerSecond: 512.3, SecondsLeft: 2 }, "Estimated progress");
Check(Media.Progress("DL|64|NA|NA|NA|NA") is { Percent: null }, "Unknown size");
Check(Media.Format(OutputKind.Video, 3) == "bv*[height<=1080]+ba/b[height<=1080]", "Height cap");
Check(Media.AudioOptions("mp3", 2, 1).SequenceEqual(["-c:a", "copy"]), "Stream copy");
Check(Media.AudioOptions("aac", 1, 0).SequenceEqual(["-c:a", "libmp3lame", "-q:a", "0"]), "Mono V0");
Check(Media.AudioOptions("aac", 6, 1).SequenceEqual(["-c:a", "libmp3lame", "-b:a", "320k", "-ac", "2"]), "Multichannel downmix");

Check(YouTubeProxy.Parse("  ") == null, "Default network");
var custom = YouTubeProxy.Parse(" socks5://127.0.0.1:1080/ ")!;
Check(custom.Address == "socks5://127.0.0.1:1080", "SOCKS5 normalization");
Check(YouTubeProxy.Parse("https://proxy.example:443")?.Address == "https://proxy.example:443", "Explicit default port");
Check(custom.ArgumentsFor("https://rutube.ru/video/test/").Length == 0, "Rutube routing unchanged");
Check(custom.ArgumentsFor("https://youtu.be/123").SequenceEqual(["--proxy", custom.Address]), "YouTube proxy");
foreach (string bad in new[] { "https://user:password@proxy:443", "http://host", "ftp://test:22", "http://localhost:0", "https://test:443/key", "http://test:65536", "http://test:80?token=a" })
{
    try { YouTubeProxy.Parse(bad); throw new Exception("Invalid proxy accepted"); }
    catch (FormatException) { Check(true, "Reject malformed or sensitive proxy"); }
}
Check(YouTubeErrors.Explain("Sign in to confirm you're not a bot", false).Contains("подтверждение"), "Challenge is not a network error");
Check(YouTubeErrors.Explain("ProxyError: connection refused", true).Contains("порт"), "Proxy diagnostic");

if (args.Length != 0)
{
    var tools = Path.GetFullPath(args[0]);
    var runner = new ToolRunner(tools);
    var service = new MediaService(runner, tools);
    var temp = Directory.CreateTempSubdirectory("media-tests-").FullName;
    var reports = new Reports();
    try
    {
        var video = Path.Combine(temp, "Клип & концерт 1.mp4");
        var silent = Path.Combine(temp, "silent.mp4");
        await runner.Run("ffmpeg", ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=160x90:r=15",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-t", "3", "-c:v", "libx264",
            "-c:a", "aac", video], temp, _ => { }, default);
        await runner.Run("ffmpeg", ["-v", "error", "-i", video, "-an", "-c:v", "copy", silent], temp, _ => { }, default);
        var local = new Job(video, temp, OutputKind.Mp3, 0, true);
        var mp3 = await service.Execute(local, reports, default);
        Check(File.Exists(mp3) && File.Exists(video), "AAC to MP3, original untouched");
        Check(reports.Events.Any(x => x is { Stage: Stage.Convert, Percent: > 0 }), "Conversion progress");
        string info = "";
        await runner.Run("ffprobe", ["-v", "error", "-show_entries", "stream=sample_rate,channels",
            "-of", "csv=p=0", mp3], temp, x => info = x, default);
        Check(info == "48000,1", "Native sample rate and channels");
        var copy = await service.Execute(local with { Source = mp3 }, reports, default);
        Check(copy.EndsWith(" (1).mp3"), "No overwrite");
        async Task<string> Hash(string file)
        {
            string hash = "";
            await runner.Run("ffmpeg", ["-v", "error", "-i", file, "-map", "0:a", "-c", "copy",
                "-f", "hash", "-"], temp, x => hash = x, default);
            return hash;
        }
        var originalHash = await Hash(mp3);
        Check(originalHash.Length > 0 && originalHash == await Hash(copy), "Identical compressed MP3 packets");
        try { await service.Execute(local with { Source = silent }, reports, default); throw new Exception(); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains("звуковой"), "Reject silent video"); }
        using var cts = new CancellationTokenSource(350);
        var watch = Stopwatch.StartNew();
        try
        {
            await runner.Run("ffmpeg", ["-v", "error", "-re", "-f", "lavfi", "-i", "sine", "-t", "15",
                "-f", "null", "-"], temp, _ => { }, cts.Token);
            throw new Exception();
        }
        catch (OperationCanceledException) { Check(watch.Elapsed.TotalSeconds < 8, "Interrupt FFmpeg"); }

        using (var endpoint = new ProxyFixture(await File.ReadAllBytesAsync(video)))
        using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
        {
            // The target has no DNS record. Only the local HTTP proxy can serve this clip.
            var proxyService = new MediaService(new FixtureRunner(runner, "http://fixture.invalid/clip.mp4"), tools);
            const string proxyUrl = "https://youtu.be/local-fixture";
            var preview = await proxyService.Inspect(proxyUrl, limit.Token, endpoint.Proxy);
            Check(preview.Title.Length > 0 && endpoint.Requests > 0, "yt-dlp preview via proxy");
            int before = endpoint.Requests;
            var saved = await proxyService.Execute(new(proxyUrl, temp, OutputKind.Video, 0, Proxy: endpoint.Proxy),
                reports, limit.Token);
            Check(File.Exists(saved) && endpoint.Requests > before, "yt-dlp download via proxy");
        }

        if (args.Length > 1)
        {
            var fixtureService = new MediaService(new FixtureRunner(runner, args[1]), tools);
            const string url = "https://youtu.be/local-fixture";
            var preview = await fixtureService.Inspect(url, default);
            Check(preview.Title.Length > 0, "yt-dlp preview");
            foreach (var kind in new[] { OutputKind.Video, OutputKind.Mp3 })
            {
                var result = await fixtureService.Execute(new(url, temp, kind, 0), reports, default);
                Check(File.Exists(result) && Path.GetExtension(result) == (kind == OutputKind.Video ? ".mp4" : ".mp3"),
                    "yt-dlp download " + kind);
            }
            Check(reports.Events.Any(x => x is { Stage: Stage.Download, Percent: > 0 }), "yt-dlp progress");
        }
        Check(!Directory.EnumerateDirectories(temp).Any(), "Clean staging directories");
    }
    finally { Directory.Delete(temp, true); }
}
Console.WriteLine($"{tests} checks passed.");

sealed class Reports : IProgress<Update>
{
    public readonly List<Update> Events = [];
    public void Report(Update update) => Events.Add(update);
}

// Exercise the actual CLI with a controlled HTTP source without weakening production URL validation.
sealed class FixtureRunner(IToolRunner runner, string fixture) : IToolRunner
{
    public Task Run(string tool, IEnumerable<string> args, string directory, Action<string> output, CancellationToken token) =>
        runner.Run(tool, args.Select(a => a == "https://youtu.be/local-fixture" ? fixture : a), directory, output, token);
}
