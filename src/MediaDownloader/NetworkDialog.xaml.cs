using System.IO;
using System.Windows;
using MediaDownloader.Core;

namespace MediaDownloader;

public partial class NetworkDialog : Window
{
    private static readonly string Settings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaDownloader", "youtube-proxy.txt");
    private readonly MediaService service;
    private readonly string url;
    private CancellationTokenSource? checking;
    public YouTubeProxy? Selected { get; private set; }

    public static YouTubeProxy? Remembered()
    {
        try { return File.Exists(Settings) ? YouTubeProxy.Parse(File.ReadAllText(Settings)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    public NetworkDialog(MediaService service, YouTubeProxy? current, string url)
    {
        this.service = service;
        this.url = url;
        InitializeComponent();
        Address.Text = current?.Address ?? "";
        Remember.IsChecked = current != null && current.Address == Remembered()?.Address;
        Check.IsEnabled = Media.Platform(url) == "YouTube";
        ExplainTest();
        Closed += (_, _) => checking?.Cancel();
    }

    private void ExplainTest() => Status.Text = Media.Platform(url) == "YouTube"
        ? "Проверка запросит название видео по текущей ссылке без скачивания файла."
        : "Для проверки сначала вставьте ссылку на YouTube в главном окне.";

    private void Edited(object sender, RoutedEventArgs e)
    {
        if (Status == null) return;
        checking?.Cancel();
        ExplainTest();
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        Address.Clear();
        Remember.IsChecked = false;
    }

    private bool ValidateAddress()
    {
        try { Selected = YouTubeProxy.Parse(Address.Text); return true; }
        catch (FormatException ex) { Status.Text = ex.Message; return false; }
    }

    private async void TestConnection(object sender, RoutedEventArgs e)
    {
        if (!ValidateAddress() || checking != null) return;
        var proxy = Selected;
        string original = Address.Text;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        checking = request;
        Check.IsEnabled = false;
        Status.Text = "Проверяем доступ к ролику…";
        try
        {
            var info = await Task.Run(() => service.Inspect(url, request.Token, proxy), request.Token);
            if (!request.IsCancellationRequested)
                Status.Text = "Видео доступно — " + info.Title[..Math.Min(85, info.Title.Length)];
        }
        catch (OperationCanceledException)
        {
            if (IsVisible && original == Address.Text) Status.Text = "Время ожидания истекло. Проверьте подключение.";
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested) Status.Text = YouTubeErrors.Explain(ex.Message, proxy != null);
        }
        finally { checking = null; Check.IsEnabled = true; }
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (!ValidateAddress()) return;
        try
        {
            if (Remember.IsChecked == true && Selected != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
                File.WriteAllText(Settings, Selected.Address);
            }
            else if (File.Exists(Settings)) File.Delete(Settings);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Не удалось изменить сохранённые настройки. Проверьте права на папку приложения.";
        }
    }
}
