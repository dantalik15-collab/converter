using System.Globalization;
using System.Text.Json.Serialization;

namespace MediaDownloader.Core;

public enum OutputKind { Video, Mp3 }
public enum Stage { Download, Convert, Verify }

public sealed record Job(string Source, string Folder, OutputKind Kind, int QualityIndex, bool Local = false, YouTubeProxy? Proxy = null);
public sealed record Update(Stage Stage, double? Percent = null, double? BytesPerSecond = null,
    double? SecondsLeft = null, string? Title = null);
public sealed record Preview(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("duration")] double? Duration,
    [property: JsonPropertyName("thumbnail")] string? Thumbnail);

public static class Media
{
    public static readonly string[] AudioLabels = ["V0", "320 кбит/с", "256 кбит/с", "192 кбит/с"];
    public static readonly string[] VideoLabels = ["Лучшее доступное", "До 2160p", "До 1440p", "До 1080p", "До 720p", "До 480p"];

    public static string? Platform(string input)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var url) ||
            url.Scheme is not ("https" or "http") || !url.IsDefaultPort ||
            url.UserInfo.Length != 0 || url.AbsolutePath.Trim('/').Length == 0) return null;
        return url.IdnHost.ToLowerInvariant() switch
        {
            "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or
                "youtu.be" or "www.youtu.be" or "www.youtube-nocookie.com" => "YouTube",
            "rutube.ru" or "www.rutube.ru" or "m.rutube.ru" => "Rutube",
            _ => null
        };
    }

    public static string Format(OutputKind kind, int index)
    {
        if (kind == OutputKind.Mp3) return "ba/b";
        if (index == 0) return "bv*+ba/b";
        int[] heights = [0, 2160, 1440, 1080, 720, 480];
        return $"bv*[height<={heights[index]}]+ba/b[height<={heights[index]}]";
    }

    public static string[] AudioOptions(string codec, int channels, int quality)
    {
        if (codec == "mp3") return ["-c:a", "copy"];
        string[] bitrate = ["", "320k", "256k", "192k"];
        string[] rate = quality == 0 ? ["-q:a", "0"] : ["-b:a", bitrate[quality]];
        string[] mix = channels > 2 ? ["-ac", "2"] : [];
        return ["-c:a", "libmp3lame", .. rate, .. mix];
    }

    public static string Clock(double? seconds)
    {
        if (seconds is not >= 0 or > 31536000) return "—";
        var t = TimeSpan.FromSeconds(seconds.Value);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    internal static double? Number(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
        double.IsFinite(n) && n >= 0 ? n : null;

    public static Update? Progress(string line)
    {
        var p = line.Split('|');
        if (p.Length != 6 || p[0] != "DL") return null;
        var total = Number(p[2]) ?? Number(p[3]);
        double? percent = total > 0 && Number(p[1]) is double n ? Math.Min(100, n * 100 / total.Value) : null;
        return new(Stage.Download, percent, Number(p[4]), Number(p[5]));
    }

    public static string SafeTitle(string value)
    {
        var clean = new string(value.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).Trim();
        if (clean.Length > 120) clean = clean[..(char.IsHighSurrogate(clean[119]) ? 119 : 120)];
        clean = clean.TrimEnd('.', ' ');
        if (clean.Length == 0) return "Media";
        var stem = clean.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "AUX" or "CON" or "PRN" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
            "0123456789¹²³".Contains(stem[3]))) clean = "_" + clean;
        return clean;
    }
}
