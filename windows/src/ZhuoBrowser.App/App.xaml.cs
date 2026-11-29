using System.IO;
using System.Windows;

namespace ZhuoBrowser.App;

public partial class App : Application
{
    private SingleInstanceGuard? _guard;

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

        var arguments = Environment.GetCommandLineArgs().Skip(1).ToList();
        var smoke = arguments.Contains("--smoke", StringComparer.OrdinalIgnoreCase);
        if (smoke)
        {
            // Keep a self-check from reading or writing the developer's real profile, and start
            // from a known-empty state so assertions do not depend on previous runs.
            var smokeRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZhuoBrowser-smoke");
            try
            {
                if (Directory.Exists(smokeRoot))
                {
                    Directory.Delete(smokeRoot, recursive: true);
                }
            }
            catch (IOException)
            {
                // A WebView2 helper still holding a file only costs determinism, not correctness.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: fall through and let the run use whatever remains.
            }

            Environment.SetEnvironmentVariable(AppPaths.StateRootVariable, smokeRoot);
        }

        // Chrome brushes must exist before the first window parses its XAML, so apply the saved
        // scheme instead of the OS default — otherwise a dark desktop flashes before the light
        // default (or a user's dark choice) is applied after settings load.
        ThemeService.Apply(ResolveStartupTheme());
        Microsoft.Win32.SystemEvents.UserPreferenceChanged +=
            (_, _) => ThemeService.OnSystemPreferenceChanged(Current);

        var initialUrl = arguments
            .Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))
            .Select(argument =>
            {
                if (argument.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    argument.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    argument.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                {
                    return argument;
                }

                try
                {
                    return File.Exists(argument)
                        ? new Uri(Path.GetFullPath(argument)).AbsoluteUri
                        : null;
                }
                catch (Exception)
                {
                    return null;
                }
            })
            .FirstOrDefault(value => value is not null);

        // One browser per desktop session: a second launch hands its URL to the running window.
        // A smoke run is deliberately independent so a build can verify the binary even when the
        // developer already has the browser open.
        if (smoke)
        {
            var smokeWindow = new MainWindow(smoke: true, initialUrl);
            MainWindow = smokeWindow;
            smokeWindow.Show();
            return;
        }

        _guard = new SingleInstanceGuard();
        if (!_guard.TryAcquire())
        {
            SingleInstanceGuard.Forward(initialUrl ?? string.Empty);
            Shutdown();
            return;
        }

        var window = new MainWindow(smoke, initialUrl);
        MainWindow = window;
        _guard.ActivationRequested += payload =>
            Dispatcher.Invoke(() => window.ActivateFromSecondInstance(payload));
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _guard?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Theme from the last session, or the shipped light default when there is none.</summary>
    private static Core.Models.ThemeMode ResolveStartupTheme()
    {
        try
        {
            var settings = Core.Storage.JsonStore.Load<Core.Models.BrowserSettings>(AppPaths.SettingsPath);
            return Core.Models.BrowserSettings.Normalize(settings).Theme;
        }
        catch (Exception)
        {
            // A corrupt settings file must not stop the window from opening; the shell reloads
            // and normalizes it again after the first frame.
            return Core.Models.ThemeMode.Light;
        }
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
