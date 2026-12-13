using System.IO;
using MediaDownloader.Core;
using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MediaDownloader.Windows;

internal static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application();
        app.Resources = new ResourceDictionary { Source = new Uri("/MediaDownloader;component/Theme.xaml", UriKind.Relative) };
        var window = new MainWindow { Width = 1230, Height = 820 };
        window.Show();
        var model = (MainViewModel)window.DataContext;
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var choices = Descendants(window).OfType<RadioButton>().ToArray();
        var audio = (ComboBox)window.FindName("AudioQuality");
        var video = (ComboBox)window.FindName("VideoQuality");
        if (!model.Mp3 || audio.SelectedIndex != 0) throw new Exception("Invalid initial quality");
        audio.SetCurrentValue(Selector.SelectedIndexProperty, 1);
        for (int i = 0; i < 2; i++)
        {
            choices.Single(x => Equals(x.Content, "Видео")).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (model.Mp3 || !video.IsVisible || audio.IsVisible || video.Items.Count != 6 ||
                video.SelectedIndex != (i == 0 ? 0 : 3)) throw new Exception("Video selection");
            video.SetCurrentValue(Selector.SelectedIndexProperty, 3);
            choices.Single(x => Equals(x.Content, "MP3")).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (!model.Mp3 || model.AudioIndex != 1 || model.VideoIndex != 3 || !audio.IsVisible || video.IsVisible ||
                !Equals(audio.SelectionBoxItem, "320 кбит/с")) throw new Exception("MP3 settings lost");
        }
        Console.WriteLine("WPF bindings OK");
        var page = Descendants(window).OfType<PageScrollViewer>().Single();
        var bar = (ScrollBar)page.Template.FindName("PART_VerticalScrollBar", page);
        double initialWidth = page.ViewportWidth;
        var history = model.History;
        string original = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp4");
        File.WriteAllText(original, "Test file");
        try
        {
            var job = new Job("https://youtu.be/example", Path.GetTempPath(), OutputKind.Video, 0);
            string[] samples = ["Город на рассвете", "Запись концерта", "Акустический сет", "Летний фестиваль", "Вечер у моря", "Поездка в горы"];
            foreach (var title in samples)
                history.Add(new(job, original, title, null));
            if (history.Completed != 6 || !history.CanExpand || history.Visible.Count != 3 ||
                history.Visible[0].Title != samples[^1]) throw new Exception("Recent history");
            var failed = new Result(job, null, "Ошибка", "yt-dlp: connection refused");
            history.Add(failed);
            if (history.Completed != 6 || failed.Hint == null) throw new Exception("Error counted as completion");
            history.Remove(failed);
            if (history.Visible.Count != 3 || history.Visible[2].Title != samples[3]) throw new Exception("Refill recent items");
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (bar.Visibility != Visibility.Visible || Math.Abs(initialWidth - page.ViewportWidth) > 1)
                throw new Exception("Scrollbar moved the page");
            page.ScrollToBottom();
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (page.VerticalOffset <= 0 || bar.Value <= 0) throw new Exception("Page failed to scroll");
            // Render after the entrance animation so all recent rows appear.
            Thread.Sleep(320);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Capture(window, "window.png");
            history.Toggle();
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (!history.Expanded || history.Visible.Count != 6) throw new Exception("Expand history");
            history.Toggle();
            if (history.Visible.Count != 3) throw new Exception("Collapse history");
            history.Remove(history.Visible[1]);
            if (history.Completed != 5 || history.Visible.Count != 3) throw new Exception("Remove entry");
            history.Clear();
            if (history.Completed != 0 || history.Any || history.Visible.Count != 0 || !File.Exists(original))
                throw new Exception("Clear should preserve files");
            Console.WriteLine("History, overlay scrolling and file retention OK");
        }
        finally { File.Delete(original); }

        var dialog = new NetworkDialog(new MediaService(new ToolRunner("."), "."), null, "") { Owner = window };
        dialog.Show();
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Capture(dialog, "network.png");
        dialog.Close();
        window.Close();
        return app.Run();
    }

    private static void Capture(Window window, string name)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(name);
        png.Save(file);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
