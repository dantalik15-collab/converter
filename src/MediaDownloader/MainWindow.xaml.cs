using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MediaDownloader.Core;
using Microsoft.Win32;

namespace MediaDownloader;

public partial class MainWindow : Window
{
    private readonly MainViewModel model;
    private readonly MediaService service;
    private bool closing, stopped;

    public MainWindow()
    {
        var tools = Path.Combine(AppContext.BaseDirectory, "tools");
        service = new MediaService(new ToolRunner(tools), tools);
        model = new MainViewModel(service, NetworkDialog.Remembered());
        InitializeComponent();
        DataContext = model;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => Link.Focus();
    }

    private void NetworkSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new NetworkDialog(service, model.Proxy, model.Url.Trim()) { Owner = this };
        if (dialog.ShowDialog() == true) model.SetProxy(dialog.Selected);
    }

    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void WindowStateChanged(object? sender, EventArgs e)
    {
        var max = WindowState == WindowState.Maximized;
        Root.Margin = max ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
        MaxButton.ToolTip = max ? "Восстановить" : "Развернуть";
    }
    private void CloseApp(object sender, RoutedEventArgs e) => Close();

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (stopped) return;
        e.Cancel = true;
        if (closing) return;
        if (model.Busy && MessageBox.Show(this, "Остановить текущую задачу, очистить очередь и выйти?",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        closing = true;
        IsEnabled = false;
        await Task.Yield();
        await model.Stop();
        stopped = true;
        Close();
    }

    private void Home(object sender, RoutedEventArgs e) { Page.ScrollToTop(); Link.Focus(); }
    private void VideoSelected(object sender, RoutedEventArgs e) => model.Mp3 = false;
    private void Start(object sender, RoutedEventArgs e) => model.Download();
    private void Cancel(object sender, RoutedEventArgs e) => model.Cancel();
    private void LinkKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) model.Download(); }
    private void PasteUrl(object sender, RoutedEventArgs e)
    {
        try { model.Url = Clipboard.GetText().Trim(); Link.Focus(); }
        catch (System.Runtime.InteropServices.ExternalException) { Alert("Буфер обмена занят. Повторите попытку."); }
    }
    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Папка сохранения" };
        if (Directory.Exists(model.Folder)) picker.InitialDirectory = model.Folder;
        if (picker.ShowDialog(this) == true) model.SetFolder(picker.FolderName);
    }
    private void AddFile(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Конвертировать в MP3", Multiselect = true,
            Filter = "Видео и аудио|*.mp4;*.webm;*.mov;*.mkv;*.avi;*.m4v;*.wmv;*.ts;*.flv;*.m4a;*.ogg;*.mp3;*.wav;*.flac;*.opus|Все файлы|*.*"
        };
        if (picker.ShowDialog(this) == true)
            foreach (var file in picker.FileNames) model.ConvertFile(file);
    }
    private void DragFiles(object sender, DragEventArgs e)
    {
        var valid = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        DropArea.Fill = valid ? new SolidColorBrush(Color.FromArgb(50, 160, 128, 255)) : Brushes.Transparent;
        e.Handled = true;
    }
    private void LeaveFiles(object sender, DragEventArgs e) => DropArea.Fill = Brushes.Transparent;
    private void DropFiles(object sender, DragEventArgs e)
    {
        LeaveFiles(sender, e);
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var file in files.Where(File.Exists)) model.ConvertFile(file);
    }
    private static Result Row(object sender) => (Result)((FrameworkElement)sender).DataContext;
    private void ConvertResult(object sender, RoutedEventArgs e) => model.ConvertFile(Row(sender).File!);
    private void RemoveResult(object sender, RoutedEventArgs e) => model.History.Remove(Row(sender));
    private void ClearHistory(object sender, RoutedEventArgs e) => model.History.Clear();
    private void ToggleHistory(object sender, RoutedEventArgs e) => model.History.Toggle();

    private void CardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border { DataContext: Result row } card || row.Presented) return;
        row.Presented = true;
        if (!SystemParameters.ClientAreaAnimation) return;
        var duration = TimeSpan.FromMilliseconds(220);
        var move = new TranslateTransform();
        card.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop });
    }

    private void Retry(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        model.History.Remove(row);
        model.Enqueue(row.Job);
    }
    private void Details(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        Alert(row.Hint == null ? row.Error! : $"{row.Hint}\n\n{row.Error}");
    }
    private void Alert(string text) => MessageBox.Show(this, text, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    private void ShowFile(object sender, RoutedEventArgs e)
    {
        var file = Row(sender).File;
        if (!File.Exists(file)) { Alert("Файл перемещён или удалён."); return; }
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe"), $"/select,\"{file}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Win32Exception ex) { Alert(ex.Message); }
    }
}
