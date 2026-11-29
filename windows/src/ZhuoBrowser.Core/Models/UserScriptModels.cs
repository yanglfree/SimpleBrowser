using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZhuoBrowser.Core.Models;

/// <summary>Metadata block of a Tampermonkey/Greasemonkey <c>.user.js</c> script.</summary>
public sealed class ParsedUserScript
{
    public string Name { get; set; } = "自定义用户脚本";

    public string? Namespace { get; set; }

    public string Version { get; set; } = "1.0.0";

    public string Description { get; set; } = "通过 UserScript 导入的浏览器增强脚本";

    public string? Author { get; set; }

    public List<string> Matches { get; set; } = new();

    public List<string> ExcludeMatches { get; set; } = new();

    public List<string> IncludeGlobs { get; set; } = new();

    public List<string> ExcludeGlobs { get; set; } = new();

    public string RunAt { get; set; } = "document_end";

    public bool AllFrames { get; set; } = true;

    public List<string> Grants { get; set; } = new();

    public string SourceCode { get; set; } = string.Empty;
}

/// <summary>
/// Parses the <c>==UserScript==</c> metadata block and builds a Chrome MV3 extension around the
/// script, mirroring <c>UserScriptParser</c> on macOS so a script file behaves the same on both
/// desktops (and produces the same canonical id via <see cref="ExtensionPolicy.IdForUserScript"/>).
/// </summary>
public static class UserScriptParser
{
    public static ParsedUserScript Parse(string? scriptContent, string fallbackName = "自定义用户脚本")
    {
        var source = scriptContent ?? string.Empty;
        var result = new ParsedUserScript { Name = fallbackName, SourceCode = source };
        string? localizedName = null;
        string? localizedDescription = null;
        var insideHeader = false;

        foreach (var rawLine in source.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.StartsWith("// ==UserScript==", StringComparison.Ordinal))
            {
                insideHeader = true;
                continue;
            }

            if (line.StartsWith("// ==/UserScript==", StringComparison.Ordinal))
            {
                break;
            }

            if (!insideHeader || !line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var body = line[2..].Trim();
            if (!body.StartsWith('@'))
            {
                continue;
            }

            var space = body.IndexOf(' ');
            var key = (space < 0 ? body : body[..space]).ToLowerInvariant();
            var value = space < 0 ? string.Empty : body[(space + 1)..].Trim();
            if (value.Length == 0)
            {
                switch (key)
                {
                    case "@noframes":
                        result.AllFrames = false;
                        break;
                }

                continue;
            }

            switch (key)
            {
                case "@name:zh-cn" or "@name:zh":
                    localizedName = value;
                    break;
                case "@name":
                    result.Name = value;
                    break;
                case "@namespace":
                    result.Namespace = value;
                    break;
                case "@version":
                    result.Version = value;
                    break;
                case "@description:zh-cn" or "@description:zh":
                    localizedDescription = value;
                    break;
                case "@description":
                    result.Description = value;
                    break;
                case "@author":
                    result.Author = value;
                    break;
                case "@match" or "@include":
                    if (ExtensionMatchPattern.IsValid(value))
                    {
                        result.Matches.Add(value);
                    }
                    else
                    {
                        result.IncludeGlobs.Add(value);
                    }

                    break;
                case "@exclude" or "@exclude-match":
                    if (ExtensionMatchPattern.IsValid(value))
                    {
                        result.ExcludeMatches.Add(value);
                    }
                    else
                    {
                        result.ExcludeGlobs.Add(value);
                    }

                    break;
                case "@run-at":
                    var normalized = value.Replace('-', '_').ToLowerInvariant();
                    if (normalized is "document_start" or "document_end" or "document_idle")
                    {
                        result.RunAt = normalized;
                    }

                    break;
                case "@grant" when !value.Equals("none", StringComparison.OrdinalIgnoreCase):
                    result.Grants.Add(value);
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(localizedName))
        {
            result.Name = localizedName!;
        }

        if (!string.IsNullOrWhiteSpace(localizedDescription))
        {
            result.Description = localizedDescription!;
        }

        if (result.Name.Length == 0)
        {
            result.Name = fallbackName;
        }

        if (result.Matches.Count == 0)
        {
            result.Matches.Add("<all_urls>");
        }

        return result;
    }

    /// <summary>Chrome MV3 manifest for the parsed script (same shape as the macOS builder).</summary>
    public static ExtensionManifest BuildManifest(ParsedUserScript script, string jsFileName = "userscript.js")
    {
        var contentScript = new ExtensionContentScript
        {
            Matches = script.Matches.ToList(),
            ExcludeMatches = script.ExcludeMatches.ToList(),
            IncludeGlobs = script.IncludeGlobs.ToList(),
            ExcludeGlobs = script.ExcludeGlobs.ToList(),
            Js = script.SourceCode.Trim().Length == 0 ? new List<string>() : new List<string> { jsFileName },
            RunAt = script.RunAt,
            AllFrames = script.AllFrames,
        };

        return new ExtensionManifest
        {
            ManifestVersion = 3,
            Name = script.Name,
            Version = string.IsNullOrWhiteSpace(script.Version) ? "1.0.0" : script.Version,
            Description = script.Description,
            Author = script.Author ?? string.Empty,
            Permissions = new List<string> { "storage", "activeTab", "scripting" },
            HostPermissions = script.Matches.ToList(),
            ActionTitle = script.Name,
            ContentScripts = new List<ExtensionContentScript> { contentScript },
        };
    }

    /// <summary>Writes <c>manifest.json</c> + <c>userscript.js</c> into a managed folder.</summary>
    public static ExtensionPackage.Result? Install(
        string source,
        string fallbackName,
        string destinationRoot,
        out string error)
    {
        error = string.Empty;
        var parsed = Parse(source, fallbackName);
        var manifest = BuildManifest(parsed);
        var id = ExtensionPolicy.IdForUserScript(parsed.Namespace, parsed.Name);
        var folder = Path.Combine(destinationRoot, id);

        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            Directory.CreateDirectory(folder);
            File.WriteAllText(
                Path.Combine(folder, "userscript.js"),
                parsed.SourceCode,
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(folder, "manifest.json"),
                BuildManifestJson(manifest),
                new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "写入用户脚本失败：" + ex.Message;
            return null;
        }

        var loaded = ExtensionManifest.Load(folder);
        if (loaded is null)
        {
            error = "生成的 manifest.json 无效";
            return null;
        }

        return new ExtensionPackage.Result { FolderPath = folder, Manifest = loaded };
    }

    private static string BuildManifestJson(ExtensionManifest manifest)
    {
        var contentScripts = new JsonArray();
        foreach (var script in manifest.ContentScripts)
        {
            var entry = new JsonObject
            {
                ["matches"] = new JsonArray(script.Matches.Select(value => (JsonNode)value).ToArray()),
                ["js"] = new JsonArray(script.Js.Select(value => (JsonNode)value).ToArray()),
                ["run_at"] = script.RunAt,
                ["all_frames"] = script.AllFrames,
            };
            if (script.ExcludeMatches.Count > 0)
            {
                entry["exclude_matches"] =
                    new JsonArray(script.ExcludeMatches.Select(value => (JsonNode)value).ToArray());
            }

            if (script.IncludeGlobs.Count > 0)
            {
                entry["include_globs"] =
                    new JsonArray(script.IncludeGlobs.Select(value => (JsonNode)value).ToArray());
            }

            if (script.ExcludeGlobs.Count > 0)
            {
                entry["exclude_globs"] =
                    new JsonArray(script.ExcludeGlobs.Select(value => (JsonNode)value).ToArray());
            }

            if (script.Css.Count > 0)
            {
                entry["css"] = new JsonArray(script.Css.Select(value => (JsonNode)value).ToArray());
            }

            contentScripts.Add(entry);
        }

        var root = new JsonObject
        {
            ["manifest_version"] = manifest.ManifestVersion,
            ["name"] = manifest.Name,
            ["version"] = manifest.Version,
            ["description"] = manifest.Description,
            ["permissions"] = new JsonArray(manifest.Permissions.Select(value => (JsonNode)value).ToArray()),
            ["host_permissions"] =
                new JsonArray(manifest.HostPermissions.Select(value => (JsonNode)value).ToArray()),
            ["action"] = new JsonObject { ["default_title"] = manifest.ActionTitle },
            ["content_scripts"] = contentScripts,
        };

        if (!string.IsNullOrWhiteSpace(manifest.Author))
        {
            root["author"] = manifest.Author;
        }

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
