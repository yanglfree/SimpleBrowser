using System.Security.Cryptography;
using System.Text.Json;

namespace ZhuoBrowser.Core.Models;

/// <summary>Signed-by-hash update manifest. The deployment can serve it from any HTTPS URL,
/// drop it beside the exe, or point <c>ZHUOBROWSER_UPDATE_URL</c> at it.</summary>
public sealed class UpdateManifest
{
    public string Version { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public bool Mandatory { get; set; }
}

public static class UpdatePolicy
{
    public static UpdateManifest? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });
            if (manifest is null ||
                string.IsNullOrWhiteSpace(manifest.Version) ||
                string.IsNullOrWhiteSpace(manifest.Url))
            {
                return null;
            }

            manifest.Version = manifest.Version.Trim().TrimStart('v', 'V');
            manifest.Url = manifest.Url.Trim();
            manifest.Sha256 = (manifest.Sha256 ?? string.Empty).Trim();
            return manifest;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Numeric semantic comparison; a malformed version never counts as newer.</summary>
    public static bool IsNewer(string? current, string? candidate)
    {
        if (!Version.TryParse((candidate ?? string.Empty).Trim().TrimStart('v', 'V'), out var next) ||
            !Version.TryParse((current ?? string.Empty).Trim().TrimStart('v', 'V'), out var now))
        {
            return false;
        }

        return next > now;
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static bool MatchesHash(string path, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            return ComputeSha256(path).Equals(
                expected.Trim().ToLowerInvariant(), StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Installer file name from the manifest URL; falls back to a stable name.</summary>
    public static string FileName(string url, string version)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            var name = Path.GetFileName(parsed.LocalPath);
            if (!string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            {
                return name;
            }
        }

        return "ZhuoBrowser-" + version + "-setup.exe";
    }
}
