using System.IO;
using System.Windows;

namespace ZhuoBrowser.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
            WriteCrash(crash.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, crash) =>
        {
            WriteCrash(crash.Exception);
            MessageBox.Show(
                "发生未处理的错误：" + crash.Exception.Message,
                "卓阅浏览器",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            crash.Handled = true;
        };

        // Chrome brushes must exist before the first window parses its XAML.
        ThemeService.Apply(Core.Models.ThemeMode.System);

        var smoke = Environment.GetCommandLineArgs()
            .Contains("--smoke", StringComparer.OrdinalIgnoreCase);

        var window = new MainWindow(smoke);
        MainWindow = window;
        window.Show();
    }

    private static void WriteCrash(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(Path.Combine(AppPaths.StateFolder, "crash.log"), exception.ToString());
        }
        catch (Exception)
        {
            // Logging must never mask the original failure.
        }
    }
}
