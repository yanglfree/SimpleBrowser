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
            var value = command?.GetValue(null) as string;
            return DefaultBrowserPolicy.IsZhuoCommand(value) &&
                   DefaultBrowserPolicy.RegistrationIsCurrent(value, ExecutablePath);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when Windows actually routes http/https here (the user's own choice).</summary>
    public static bool IsUserChoice()
    {
        try
        {
            foreach (var protocol in new[] { "http", "https" })
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\" +
                    protocol + @"\UserChoice");
                if (!DefaultBrowserPolicy.UserChoiceIsOurs(key?.GetValue("ProgId") as string))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The honest answer for the settings row: the capability keys exist, still point at this
    /// executable, and Windows accepts us for both http and https.
    /// </summary>
    public static bool IsDefaultBrowser => IsRegistered() && IsUserChoice();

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
