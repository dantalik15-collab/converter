using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using MediaDownloader.Core;

namespace MediaDownloader;

public sealed class Result(Job job, string? file, string title, string? error)
{
    public Job Job { get; } = job;
    public string? File { get; } = file;
    public string Title { get; } = title;
    public string? Error { get; } = error;
    internal bool Presented { get; set; }

    public bool Failed => Error != null;
    public bool CanConvert => !Failed && Job.Kind == OutputKind.Video;
    public string? Hint => Failed && !Job.Local && Media.Platform(Job.Source) == "YouTube" &&
        Error!.StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase)
        ? YouTubeErrors.Explain(Error, Job.Proxy != null) : null;
    public string Details => Failed ? "Ошибка  ·  " + (Hint ?? Error!.Split('\n').Last()) :
        (CanConvert ? "Видео" : "Аудио") + "  ·  " + Path.GetExtension(File)![1..].ToUpperInvariant();
}

public sealed class MainViewModel(MediaService service, YouTubeProxy? initialProxy = null) : INotifyPropertyChanged
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 5_000_000 };
    private readonly Queue<Job> waiting = new();
    private CancellationTokenSource? active, preview;
    private Task worker = Task.CompletedTask, inspecting = Task.CompletedTask;
    private string url = "";
    private bool mp3 = true;
    private int audioIndex, videoIndex;
    private Update status = new(Stage.Download);
    private string current = "Нет активных задач";
    private bool stopping;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(params string[] properties)
    {
        foreach (var name in properties) PropertyChanged?.Invoke(this, new(name));
    }

    public ResultHistory History { get; } = new();
    public string Folder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads", "MediaDownloader");
    public void SetFolder(string folder)
    {
        Folder = folder;
        Notify(nameof(Folder));
    }

    public YouTubeProxy? Proxy { get; private set; } = initialProxy;
    public string NetworkLabel => Proxy == null ? "Сеть YouTube" : "YouTube · прокси";
    public void SetProxy(YouTubeProxy? proxy)
    {
        Proxy = proxy;
        Notify(nameof(NetworkLabel));
        if (Media.Platform(Url) != "YouTube") return;
        preview?.Cancel();
        inspecting = LoadPreview(Url.Trim());
    }

    public string Url
    {
        get => url;
        set
        {
            if (value == url) return;
            url = value;
            Notify(nameof(Url), nameof(CanDownload));
            preview?.Cancel();
            inspecting = LoadPreview(value.Trim());
        }
    }
    public bool CanDownload => Media.Platform(Url) != null;
    public string VideoTitle { get; private set; } = "Предпросмотр видео";
    public string Description { get; private set; } = "Вставьте ссылку выше";
    public string Duration { get; private set; } = "";
    public BitmapSource? Thumbnail { get; private set; }

    private async Task LoadPreview(string source)
    {
        var site = Media.Platform(source);
        var proxy = site == "YouTube" ? Proxy : null;
        VideoTitle = source == "" ? "Предпросмотр видео" : site == null ? "Проверьте ссылку" : "Получаем данные…";
        Description = site ?? (source == "" ? "Вставьте ссылку выше" : "Укажите адрес видео YouTube или Rutube");
        Duration = "";
        Thumbnail = null;
        Notify(nameof(VideoTitle), nameof(Description), nameof(Duration), nameof(Thumbnail));
        if (site == null) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        preview = request;
        var token = request.Token;
        try
        {
            await Task.Delay(550, token);
            var info = await Task.Run(() => service.Inspect(source, token, proxy), token);
            token.ThrowIfCancellationRequested();
            VideoTitle = info.Title;
            Duration = info.Duration > 0 ? Media.Clock(info.Duration) : "";
            Description = site + (Duration == "" ? "" : "  ·  " + Duration);
            Notify(nameof(VideoTitle), nameof(Description), nameof(Duration));
            if (!Uri.TryCreate(info.Thumbnail, UriKind.Absolute, out var uri) || uri.Scheme != "https") return;
            try
            {
                using var routed = proxy?.CreateClient();
                var bytes = await (routed ?? Http).GetByteArrayAsync(uri, token);
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 540;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }, token);
                token.ThrowIfCancellationRequested();
                Thumbnail = bitmap;
                Notify(nameof(Thumbnail));
            }
            catch (Exception) { /* Artwork is optional. */ }
        }
        catch (Exception) when (preview != request || stopping || Url.Trim() != source) { }
        catch (Exception ex)
        {
            VideoTitle = "Предпросмотр недоступен";
            Description = site == "YouTube" ? YouTubeErrors.Explain(ex.Message, proxy != null)
                : site + "  ·  Можно попробовать скачать";
            Notify(nameof(VideoTitle), nameof(Description));
        }
        finally { if (preview == request) preview = null; }
    }

    public bool Mp3
    {
        get => mp3;
        set
        {
            if (mp3 == value) return;
            mp3 = value;
            Notify(nameof(Mp3), nameof(QualityLabel), nameof(Qualities), nameof(QualityIndex), nameof(DownloadText));
        }
    }
    public string QualityLabel => Mp3 ? "Качество звука" : "Качество видео";
    public string[] Qualities => Mp3 ? Media.AudioLabels : Media.VideoLabels;
    public int QualityIndex
    {
        get => Mp3 ? audioIndex : videoIndex;
        set
        {
            if (value < 0 || value >= Qualities.Length) return;
            if (Mp3) audioIndex = value;
            else videoIndex = value;
            Notify(nameof(QualityIndex));
        }
    }
    public string DownloadText => Mp3 ? "Скачать MP3" : "Скачать видео";
    public bool Busy => active != null;
    public bool CanCancel => active is { IsCancellationRequested: false };
    public bool Downloading => Busy && status.Stage == Stage.Download;
    public bool Converting => Busy && status.Stage == Stage.Convert;
    public string Current => current;
    public string Percent => status.Stage == Stage.Verify ? "✓" : status.Percent is double p ? $"{p:0}%" : Busy ? "…" : "0%";
    public double RingValue => status.Percent ?? (status.Stage == Stage.Verify ? 100 : 0);
    public string Speed => status.BytesPerSecond is double b ? b >= 1048576 ? $"{b / 1048576:0.0} МБ/с" : $"{b / 1024:0} КБ/с" : "—";
    public string Eta => Media.Clock(status.SecondsLeft);
    public string QueueLabel => waiting.Count == 0 ? "Очередь пуста" : $"+{waiting.Count} в очереди";

    public void Download()
    {
        if (CanDownload) Enqueue(new(Url.Trim(), Folder, Mp3 ? OutputKind.Mp3 : OutputKind.Video, QualityIndex));
    }

    public void ConvertFile(string file) => Enqueue(new(file, Folder, OutputKind.Mp3, audioIndex, true));

    public void Enqueue(Job job)
    {
        if (stopping) return;
        // Retrying a failed item picks up any network change made since the first attempt.
        waiting.Enqueue(job with { Proxy = !job.Local && Media.Platform(job.Source) == "YouTube" ? Proxy : null });
        Notify(nameof(QueueLabel));
        if (!Busy) worker = ProcessQueue();
    }

    private void Refresh() => Notify(nameof(Current), nameof(Busy), nameof(CanCancel), nameof(Downloading),
        nameof(Converting), nameof(Percent), nameof(RingValue), nameof(Speed), nameof(Eta), nameof(QueueLabel));

    // Queue ownership and collection changes stay on the WPF dispatcher.
    private async Task ProcessQueue()
    {
        while (!stopping && waiting.TryDequeue(out var job))
        {
            using var cancel = new CancellationTokenSource();
            active = cancel;
            var name = job.Local ? Path.GetFileName(job.Source) :
                job.Source == Url.Trim() && Duration.Length != 0 ? VideoTitle : Media.Platform(job.Source) ?? job.Source;
            current = name;
            status = new(job.Local ? Stage.Convert : Stage.Download);
            Refresh();
            var progress = new Progress<Update>(value =>
            {
                if (active != cancel || cancel.IsCancellationRequested) return;
                name = value.Title ?? name;
                current = value.Stage == Stage.Verify ? "Проверка файла…" : name;
                status = value;
                Refresh();
            });
            try
            {
                var path = await Task.Run(() => service.Execute(job, progress, cancel.Token));
                History.Add(new(job, path, Path.GetFileNameWithoutExtension(path), null));
                current = "Готово";
                status = new(Stage.Download, 100);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                current = "Задача отменена";
                status = new(Stage.Download);
            }
            catch (Exception ex)
            {
                History.Add(new(job, null, name, ex.Message));
                current = "Не удалось выполнить";
                status = new(Stage.Download);
            }
            finally { active = null; Refresh(); }
        }
    }

    public void Cancel()
    {
        if (!CanCancel) return;
        current = "Отмена…";
        active!.Cancel();
        Refresh();
    }

    public async Task Stop()
    {
        stopping = true;
        preview?.Cancel();
        waiting.Clear();
        Cancel();
        await Task.WhenAll(worker, inspecting);
    }
}
