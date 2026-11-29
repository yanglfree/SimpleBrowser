using System.Diagnostics;
using System.IO;
using System.Net.Http;
using ZhuoBrowser.Core.Models;
using ZhuoBrowser.Core.Policy;

namespace ZhuoBrowser.App;

/// <summary>
/// Configurable update checker. There is no hard-coded public feed: the manifest comes from
/// <c>ZHUOBROWSER_UPDATE_URL</c>, <c>update.json</c> beside the exe, or
/// <c>%LOCALAPPDATA%\ZhuoBrowser\state\update.json</c>. Downloads are SHA-256 verified before the
/// installer is offered, so a mangled or wrong file is never launched.
/// </summary>
public sealed class UpdateService
{
    public const string ManifestVariable = "ZHUOBROWSER_UPDATE_URL";

    private static readonly HttpClient Client = CreateClient();

    private readonly string? _manifestUrl;

    public UpdateService(string? manifestUrl = null)
    {
        _manifestUrl = manifestUrl;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ZhuoBrowser/1.0");
        return client;
    }

    public static string CurrentVersion
    {
        get
        {
            var version = typeof(UpdateService).Assembly.GetName().Version;
            return version is null
                ? "0.0.0"
                : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public static string? ResolveManifestUrl()
    {
        var configured = Environment.GetEnvironmentVariable(ManifestVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var besideExe = Path.Combine(AppContext.BaseDirectory, "update.json");
        if (File.Exists(besideExe))
        {
            return new Uri(besideExe).AbsoluteUri;
        }

        var stateFile = Path.Combine(AppPaths.StateFolder, "update.json");
        return File.Exists(stateFile) ? new Uri(stateFile).AbsoluteUri : null;
    }

    public async Task<(UpdateManifest? Manifest, string? Error)> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        var source = string.IsNullOrWhiteSpace(_manifestUrl) ? ResolveManifestUrl() : _manifestUrl;
        if (source is null)
        {
            return (null, "未配置更新源");
        }

        try
        {
            string json;
            if (Uri.TryCreate(source, UriKind.Absolute, out var sourceUri) &&
                sourceUri.IsFile)
            {
                json = await File.ReadAllTextAsync(sourceUri.LocalPath, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                json = await Client.GetStringAsync(source, cancellationToken).ConfigureAwait(false);
            }

            var manifest = UpdatePolicy.Parse(json);
            if (manifest is null)
            {
                return (null, "更新清单格式无效");
            }

            if (string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                return (null, "更新清单缺少 SHA-256，已拒绝安装");
            }

            return UpdatePolicy.IsNewer(CurrentVersion, manifest.Version)
                ? (manifest, null)
                : (null, "已是最新版本 " + CurrentVersion);
        }
        catch (Exception ex)
        {
            return (null, "检查更新失败：" + ex.Message);
        }
    }

    public async Task<(string? Path, string? Error)> DownloadAsync(
        UpdateManifest manifest,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "ZhuoBrowser-update");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, UpdatePolicy.FileName(manifest.Url, manifest.Version));
            var temp = path + ".part";

            if (Uri.TryCreate(manifest.Url, UriKind.Absolute, out var sourceUri) && sourceUri.IsFile)
            {
                File.Copy(sourceUri.LocalPath, temp, overwrite: true);
            }
            else
            {
                using var response = await Client.GetAsync(
                    manifest.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return (null, "下载失败：HTTP " + (int)response.StatusCode);
                }

                var total = response.Content.Headers.ContentLength ?? 0;
                long received = 0;
                await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken)
                                 .ConfigureAwait(false))
                await using (var target = File.Create(temp))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        received += read;
                        if (total > 0)
                        {
                            progress?.Report(Math.Clamp(received / (double)total, 0, 1));
                        }
                    }
                }
            }

            if (!UpdatePolicy.MatchesHash(temp, manifest.Sha256))
            {
                File.Delete(temp);
                return (null, "下载文件校验失败");
            }

            File.Move(temp, path, overwrite: true);
            return (path, null);
        }
        catch (Exception ex)
        {
            return (null, "下载失败：" + ex.Message);
        }
    }

    public static bool LaunchInstaller(string path)
    {
        try
        {
            if (path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "msiexec.exe",
                    Arguments = "/i \"" + path + "\"",
                    UseShellExecute = true,
                });
                return true;
            }

            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
