namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// Pure default-browser registration contract. Windows 10/11 will not let an app silently take
/// over <c>http</c>/<c>https</c> without the user confirming in Settings; this policy supplies the
/// ProgID, command line and Settings URI the app writes/opens.
/// </summary>
public static class DefaultBrowserPolicy
{
    public const string ProgId = "ZhuoBrowser.html";

    public const string ClientKey = @"Software\Clients\StartMenuInternet\ZhuoBrowser";

    public const string CapabilitiesPath = ClientKey + @"\Capabilities";

    public const string SettingsUri = "ms-settings:defaultapps";

    public const string DisplayName = "卓阅浏览器";

    public static string OpenCommand(string executablePath) =>
        "\"" + (executablePath ?? string.Empty).Trim().Trim('"') + "\" \"%1\"";

    public static bool IsZhuoCommand(string? command) =>
        !string.IsNullOrWhiteSpace(command) &&
        command.Contains("ZhuoBrowser", StringComparison.OrdinalIgnoreCase) &&
        command.Contains("%1", StringComparison.Ordinal);

    /// <summary>Extracts the executable from the registered command so a moved install can be detected.</summary>
    public static string? ExecutableFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var value = command.Trim();
        if (value.StartsWith('"'))
        {
            var end = value.IndexOf('"', 1);
            return end > 1 ? value[1..end] : null;
        }

        var space = value.IndexOf(' ');
        return space > 0 ? value[..space] : value;
    }
}
