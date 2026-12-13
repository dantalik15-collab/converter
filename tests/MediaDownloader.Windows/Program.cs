using System.IO;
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
        var source = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        source.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(source));
        using (var file = File.Create("window.png")) png.Save(file);

        var choices = Descendants(window).OfType<RadioButton>().ToArray();
        var quality = Descendants(window).OfType<ComboBox>().Single();
        if (!model.Mp3 || quality.SelectedIndex != 0) throw new Exception("Invalid initial quality");
        quality.SelectedIndex = 1;
        choices.Single(x => Equals(x.Content, "Видео")).IsChecked = true;
        if (model.Mp3 || quality.Items.Count != 6) throw new Exception("Video selection");
        quality.SelectedIndex = 3;
        choices.Single(x => Equals(x.Content, "MP3")).IsChecked = true;
        if (!model.Mp3 || quality.SelectedIndex != 1) throw new Exception("MP3 settings lost");
        Console.WriteLine("WPF bindings OK");
        window.Close();
        return app.Run();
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
