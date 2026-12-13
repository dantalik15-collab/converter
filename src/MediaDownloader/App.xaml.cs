using System.Globalization;
using System.Windows;

namespace MediaDownloader;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        base.OnStartup(e);
    }
}
