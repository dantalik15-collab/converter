using System.Net;
using System.Text.RegularExpressions;

namespace MediaDownloader.Core;

public sealed class YouTubeProxy
{
    private YouTubeProxy(string address) => Address = address;
    public string Address { get; }

    public static YouTubeProxy? Parse(string input)
    {
        input = input.Trim();
        if (input.Length == 0) return null;
        // Never put credentials, paths, or tokens in the child process command line.
        if (input.Length > 350 ||
            !Regex.IsMatch(input, @"^(?:https?|socks5)://(?:[a-zA-Z0-9._-]+|\[[0-9a-fA-F:]+\]):[0-9]{1,5}/?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            !Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Port is < 1 or > 65535 ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            throw new FormatException("Укажите тип, адрес и порт прокси без логина и пароля. Пример — socks5://127.0.0.1:1080");
        return new($"{uri.Scheme}://{uri.Host}:{uri.Port}");
    }

    public string[] ArgumentsFor(string url) => Media.Platform(url) == "YouTube" ? ["--proxy", Address] : [];

    public HttpClient CreateClient() => new(new HttpClientHandler
    {
        UseProxy = true, Proxy = new WebProxy(Address)
    })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 5_000_000
    };
}

public static class YouTubeErrors
{
    public static string Explain(string detail, bool customProxy)
    {
        bool Has(string text) => detail.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("not a bot") || Has("sign in") || Has("login required") || Has("cookies-from-browser"))
            return "YouTube требует вход или подтверждение. Смена сети не гарантирует доступ к видео.";
        if (Has("private video") || Has("video unavailable") || Has("not available in your country"))
            return "Видео недоступно. Проверьте ссылку и ограничения доступа к ролику.";
        if (Has("429") || Has("too many requests"))
            return "YouTube ограничил частоту запросов. Попробуйте позже.";
        if (Has("407") || Has("proxy authentication"))
            return "Прокси требует пароль. Выберите прокси без авторизации или VPN для Windows.";
        if (Has("proxyerror") || Has("tunnel connection failed") || Has("connection refused") ||
            Has("timed out") || Has("timeout") || Has("connection reset") || Has("getaddrinfo") ||
            Has("10054") || Has("10060") || Has("10061") || Has("network is unreachable"))
            return customProxy
                ? "Нет соединения с YouTube. Проверьте адрес, порт и доступность прокси."
                : "Нет соединения с YouTube. Проверьте сеть, VPN для Windows или настройте прокси YouTube.";
        if (Has("403"))
            return "Сервер отклонил запрос (403). Проверьте доступ к ролику и версию yt-dlp.";
        if (Has("javascript") || Has("deno") || Has("challenge solving"))
            return "Проверьте наличие deno.exe в папке tools и версию yt-dlp.";
        if (Has("requested format is not available"))
            return "Формат недоступен. Попробуйте другое качество.";
        return "Не удалось получить видео с YouTube.";
    }
}
