using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// HKCU-only default-browser registration. Windows 10+ still requires the user to confirm the
/// choice in Settings, so <see cref="Register"/> writes the capabilities and then the UI opens the
/// Settings page rather than pretending the app became the default.
/// </summary>
public static class DefaultBrowserService
{
    public static string ExecutablePath
    {
        get
        {
            var process = Process.GetCurrentProcess().MainModule?.FileName;
            return !string.IsNullOrWhiteSpace(process)
                ? process
                : Path.Combine(AppContext.BaseDirectory, "ZhuoBrowser.exe");
        }
    }

    public static bool IsRegistered()
    {
        try
        {
            using var command = Registry.CurrentUser.OpenSubKey(
                DefaultBrowserPolicy.ClientKey + @"\shell\open\command");
            return DefaultBrowserPolicy.IsZhuoCommand(command?.GetValue(null) as string);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool Register()
    {
        var exe = ExecutablePath;
        try
        {
            using var client = Registry.CurrentUser.CreateSubKey(DefaultBrowserPolicy.ClientKey);
            client.SetValue(null, DefaultBrowserPolicy.DisplayName);

            using var capabilities = Registry.CurrentUser.CreateSubKey(DefaultBrowserPolicy.CapabilitiesPath);
            capabilities.SetValue("ApplicationName", DefaultBrowserPolicy.DisplayName);
            capabilities.SetValue("ApplicationDescription", "原生轻量 Windows 浏览器");
            capabilities.SetValue("ApplicationIcon", exe + ",0");

            using (var fileAssociations = capabilities.CreateSubKey("FileAssociations"))
            {
                fileAssociations.SetValue(".html", DefaultBrowserPolicy.ProgId);
                fileAssociations.SetValue(".htm", DefaultBrowserPolicy.ProgId);
            }

            using (var urlAssociations = capabilities.CreateSubKey("UrlAssociations"))
            {
                urlAssociations.SetValue("http", DefaultBrowserPolicy.ProgId);
                urlAssociations.SetValue("https", DefaultBrowserPolicy.ProgId);
            }

            using (var command = client.CreateSubKey(@"shell\open\command"))
            {
                command.SetValue(null, DefaultBrowserPolicy.OpenCommand(exe));
            }

            using (var icon = client.CreateSubKey("DefaultIcon"))
            {
                icon.SetValue(null, exe + ",0");
            }

            using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + DefaultBrowserPolicy.ProgId))
            {
                prog.SetValue(null, "卓阅浏览器 HTML 文档");
                using var command = prog.CreateSubKey(@"shell\open\command");
                command.SetValue(null, DefaultBrowserPolicy.OpenCommand(exe));
                using var icon = prog.CreateSubKey("DefaultIcon");
                icon.SetValue(null, exe + ",0");
            }

            using var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
            registered.SetValue("ZhuoBrowser", DefaultBrowserPolicy.CapabilitiesPath);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool Unregister()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(DefaultBrowserPolicy.ClientKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(
                @"Software\Classes\" + DefaultBrowserPolicy.ProgId, throwOnMissingSubKey: false);
            using var registered = Registry.CurrentUser.OpenSubKey(
                @"Software\RegisteredApplications", writable: true);
            registered?.DeleteValue("ZhuoBrowser", throwOnMissingValue: false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool OpenDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = DefaultBrowserPolicy.SettingsUri,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "control.exe",
                    Arguments = "/name Microsoft.DefaultPrograms /page pageDefaultProgram",
                    UseShellExecute = true,
                });
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
