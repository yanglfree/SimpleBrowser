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

    /// <summary>
    /// True when the registered open command still points at an executable that exists and is this
    /// binary. A portable folder that was moved or renamed keeps its old command in the registry,
    /// which used to read as "registered" forever.
    /// </summary>
    public static bool RegistrationIsCurrent(string? command, string? currentExecutablePath)
    {
        var registered = ExecutableFromCommand(command);
        if (string.IsNullOrWhiteSpace(registered) || string.IsNullOrWhiteSpace(currentExecutablePath))
        {
            return false;
        }

        if (!File.Exists(registered))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(registered),
                Path.GetFullPath(currentExecutablePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            // Unresolvable paths (bad characters, disconnected drive) can only be compared loosely.
            return Path.GetFileName(registered)
                .Equals(Path.GetFileName(currentExecutablePath), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Windows 10+ records the user's real choice in
    /// <c>HKCU\...\UrlAssociations\http\UserChoice</c>; owning the capability keys does not make
    /// the app the default, so the shell has to read this value to report the truth.
    /// </summary>
    public static bool UserChoiceIsOurs(string? progId) =>
        !string.IsNullOrWhiteSpace(progId) && progId.Equals(ProgId, StringComparison.OrdinalIgnoreCase);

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
