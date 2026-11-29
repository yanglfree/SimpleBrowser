using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.App;

public sealed class AccountUser
{
    public string Id { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string AvatarUrl { get; set; } = string.Empty;

    public override string ToString() =>
        string.IsNullOrWhiteSpace(DisplayName) ? Email : DisplayName + " (" + Email + ")";
}

public sealed record RemoteSettings(int Version, long UpdatedAtMs, string PayloadJson)
{
    /// <summary>
    /// False when the deployed sync service does not know this scope yet (it only echoes scopes
    /// from its own allow-list). Callers should report "等待服务端升级" instead of a silent no-op.
    /// </summary>
    public bool Supported { get; init; } = true;
}

/// <summary>
/// Account + settings-scope cloud sync against the shared auth service. The token is stored with
/// DPAPI (current user), and the same service handles the macOS/Harmony account so the settings
/// document is interchangeable.
/// </summary>
public sealed class AccountService
{
    private static readonly string[] DefaultBaseUrls =
    {
        "https://auth.zhuobrowser.youdroid.top",
        "https://zhuobrowser-auth-service.memoryphoto.workers.dev",
    };

    private readonly string[] _baseUrls;

    public AccountService(params string[]? baseUrls)
    {
        _baseUrls = baseUrls is { Length: > 0 } ? baseUrls : DefaultBaseUrls;
        Load();
    }

    private static readonly HttpClient Client = CreateClient();

    private sealed class StoredAccount
    {
        public string TokenProtected { get; set; } = string.Empty;

        public string UserId { get; set; } = string.Empty;

        public string Email { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string AvatarUrl { get; set; } = string.Empty;

        public string DeviceId { get; set; } = string.Empty;

        public long LastSyncUnix { get; set; }
    }

    public AccountUser? User { get; private set; }

    public bool IsLoggedIn => User is not null && Token.Length > 0;

    public string DeviceId { get; private set; } = Guid.NewGuid().ToString("N");

    public long LastSyncUnix { get; private set; }

    private string Token { get; set; } = string.Empty;

    private string DeviceName =>
        (Environment.MachineName ?? "Windows").Trim() is { Length: > 0 } name
            ? name[..Math.Min(name.Length, 120)]
            : "Windows";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ZhuoBrowser/1.0");
        return client;
    }

    // ---------------------------------------------------------------- auth

    public async Task<(bool Ok, string Message)> LoginAsync(string email, string password)
    {
        var payload = new
        {
            email = (email ?? string.Empty).Trim(),
            password = password ?? string.Empty,
            deviceId = DeviceId,
            deviceName = DeviceName,
            platform = "windows",
        };
        return await AuthenticateAsync("/api/auth/login", payload).ConfigureAwait(false);
    }

    public async Task<(bool Ok, string Message)> RegisterAsync(
        string email, string password, string displayName)
    {
        var payload = new
        {
            email = (email ?? string.Empty).Trim(),
            password = password ?? string.Empty,
            displayName = (displayName ?? string.Empty).Trim(),
            deviceId = DeviceId,
            deviceName = DeviceName,
            platform = "windows",
        };
        return await AuthenticateAsync("/api/auth/register", payload).ConfigureAwait(false);
    }

    public async Task<(bool Ok, string Message)> SendOtpAsync(string email)
    {
        var (status, body) = await SendAsync(
            HttpMethod.Post, "/api/auth/otp/send",
            new { email = (email ?? string.Empty).Trim() }, authenticated: false).ConfigureAwait(false);
        return status is HttpStatusCode.OK or HttpStatusCode.Created
            ? (true, "验证码已发送")
            : (false, ReadError(body, "验证码发送失败"));
    }

    public async Task<(bool Ok, string Message)> VerifyOtpAsync(
        string email, string code, string displayName)
    {
        var payload = new
        {
            email = (email ?? string.Empty).Trim(),
            code = (code ?? string.Empty).Trim(),
            displayName = (displayName ?? string.Empty).Trim(),
            deviceId = DeviceId,
            deviceName = DeviceName,
            platform = "windows",
        };
        return await AuthenticateAsync("/api/auth/otp/verify", payload).ConfigureAwait(false);
    }

    private async Task<(bool Ok, string Message)> AuthenticateAsync(string path, object payload)
    {
        var (status, body) = await SendAsync(
            HttpMethod.Post, path, payload, authenticated: false).ConfigureAwait(false);
        if (status is not (HttpStatusCode.OK or HttpStatusCode.Created))
        {
            return (false, ReadError(body, "认证失败"));
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var token = root.TryGetProperty("token", out var tokenValue) ? tokenValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(token) ||
                !root.TryGetProperty("user", out var userElement))
            {
                return (false, "认证响应缺少凭据");
            }

            User = ParseUser(userElement);
            Token = token;
            Save();
            return (true, "已登录：" + User);
        }
        catch (JsonException)
        {
            return (false, "认证响应格式无效");
        }
    }

    public async Task<(bool Ok, string Message)> RefreshUserAsync()
    {
        if (!IsLoggedIn)
        {
            return (false, "未登录");
        }

        var (status, body) = await SendAsync(
            HttpMethod.Get, "/api/auth/me", null, authenticated: true).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Clear();
            }

            return (false, ReadError(body, "账号信息刷新失败"));
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var user = root.TryGetProperty("user", out var userElement) ? userElement : root;
            User = ParseUser(user);
            Save();
            return (true, "账号信息已刷新");
        }
        catch (JsonException)
        {
            return (false, "账号响应格式无效");
        }
    }

    public async Task LogoutAsync()
    {
        if (IsLoggedIn)
        {
            await SendAsync(HttpMethod.Post, "/api/auth/logout", null, authenticated: true)
                .ConfigureAwait(false);
        }

        Clear();
    }

    // -------------------------------------------------------------- settings

    public Task<(RemoteSettings? Remote, string? Error)> PullSettingsAsync() =>
        PullScopeAsync("settings");

    public Task<(RemoteSettings? Remote, string? Error)> PullBookmarksAsync() =>
        PullScopeAsync("bookmarks");

    public Task<(RemoteSettings? Remote, string? Error)> PullExtensionsAsync() =>
        PullScopeAsync("extensions");

    public async Task<(RemoteSettings? Remote, string? Error)> PullScopeAsync(string scope)
    {
        if (!IsLoggedIn)
        {
            return (null, "未登录");
        }

        var path = "/api/sync/v3/pull?scopes=" + Uri.EscapeDataString(scope) +
                   "&excludeDeviceId=" + Uri.EscapeDataString(DeviceId);
        var (status, body) = await SendAsync(
            HttpMethod.Get, path, null, authenticated: true).ConfigureAwait(false);
        if (status != HttpStatusCode.OK)
        {
            return (null, ReadError(body, "云端数据拉取失败"));
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("scopes", out var scopes))
            {
                return (null, null);
            }

            if (!scopes.TryGetProperty(scope, out var settings))
            {
                // The service answered but does not know this scope (older deployment).
                return (new RemoteSettings(0, 0, string.Empty) { Supported = false }, null);
            }

            var version = settings.TryGetProperty("version", out var versionValue) &&
                          versionValue.TryGetInt32(out var parsedVersion)
                ? parsedVersion
                : 0;
            var updatedAt = settings.TryGetProperty("updatedAt", out var updatedValue) &&
                            updatedValue.TryGetInt64(out var parsedUpdated)
                ? parsedUpdated
                : 0;
            var payload = settings.TryGetProperty("payload", out var payloadValue) &&
                          payloadValue.ValueKind != JsonValueKind.Null
                ? payloadValue.GetRawText()
                : string.Empty;
            if (version == 0 && payload.Length == 0)
            {
                return (null, null);
            }

            return (new RemoteSettings(version, updatedAt, payload), null);
        }
        catch (JsonException)
        {
            return (null, "云端数据响应格式无效");
        }
    }

    public Task<(bool Ok, int Version, RemoteSettings? Conflict, string? Error)> PushSettingsAsync(
        object payload, int baseVersion) =>
        PushScopeAsync("settings", payload, baseVersion);

    public Task<(bool Ok, int Version, RemoteSettings? Conflict, string? Error)> PushBookmarksAsync(
        object payload, int baseVersion) =>
        PushScopeAsync("bookmarks", payload, baseVersion);

    public Task<(bool Ok, int Version, RemoteSettings? Conflict, string? Error)> PushExtensionsAsync(
        object payload, int baseVersion) =>
        PushScopeAsync("extensions", payload, baseVersion);

    public async Task<(bool Ok, int Version, RemoteSettings? Conflict, string? Error)> PushScopeAsync(
        string scope, object payload, int baseVersion)
    {
        if (!IsLoggedIn)
        {
            return (false, baseVersion, null, "未登录");
        }

        var body = new
        {
            deviceId = DeviceId,
            deviceName = DeviceName,
            platform = "windows",
            scopes = new Dictionary<string, object>
            {
                [scope] = new
                {
                    baseVersion,
                    encryptionMode = "none",
                    payload,
                },
            },
        };

        var (status, response) = await SendAsync(
            HttpMethod.Post, "/api/sync/v3/push", body, authenticated: true).ConfigureAwait(false);
        if (status == HttpStatusCode.Conflict)
        {
            return (false, baseVersion, ParseConflict(response), "数据版本冲突");
        }

        if (status is not (HttpStatusCode.OK or HttpStatusCode.Created))
        {
            return (false, baseVersion, null, ReadError(response, "云端数据推送失败"));
        }

        try
        {
            using var document = JsonDocument.Parse(response);
            var version = document.RootElement.TryGetProperty("appliedScopes", out var applied) &&
                          applied.TryGetProperty(scope, out var settings) &&
                          settings.TryGetProperty("version", out var versionValue) &&
                          versionValue.TryGetInt32(out var parsed)
                ? parsed
                : baseVersion + 1;
            LastSyncUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Save();
            return (true, version, null, null);
        }
        catch (JsonException)
        {
            return (true, baseVersion + 1, null, null);
        }
    }

    private static RemoteSettings? ParseConflict(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("conflicts", out var conflicts) ||
                conflicts.ValueKind != JsonValueKind.Array ||
                conflicts.GetArrayLength() == 0)
            {
                return null;
            }

            var conflict = conflicts[0];
            var version = conflict.TryGetProperty("currentVersion", out var versionValue) &&
                          versionValue.TryGetInt32(out var parsedVersion)
                ? parsedVersion
                : 0;
            var updatedAt = conflict.TryGetProperty("updatedAt", out var updatedValue) &&
                            updatedValue.TryGetInt64(out var parsedUpdated)
                ? parsedUpdated
                : 0;
            var payload = conflict.TryGetProperty("currentPayload", out var payloadValue) &&
                          payloadValue.ValueKind != JsonValueKind.Null
                ? payloadValue.GetRawText()
                : string.Empty;
            return new RemoteSettings(version, updatedAt, payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- storage

    private void Load()
    {
        var stored = JsonStore.Load<StoredAccount>(AppPaths.AccountPath);
        if (stored is null)
        {
            return;
        }

        DeviceId = string.IsNullOrWhiteSpace(stored.DeviceId) ? DeviceId : stored.DeviceId;
        LastSyncUnix = stored.LastSyncUnix;
        if (string.IsNullOrWhiteSpace(stored.TokenProtected))
        {
            return;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(stored.TokenProtected);
            var plain = ProtectedData.Unprotect(
                protectedBytes, null, DataProtectionScope.CurrentUser);
            Token = Encoding.UTF8.GetString(plain);
            User = new AccountUser
            {
                Id = stored.UserId,
                Email = stored.Email,
                DisplayName = stored.DisplayName,
                AvatarUrl = stored.AvatarUrl,
            };
        }
        catch (Exception)
        {
            // A copied profile or a different Windows user cannot decrypt the token.
            Token = string.Empty;
            User = null;
        }
    }

    private void Save()
    {
        var stored = new StoredAccount
        {
            UserId = User?.Id ?? string.Empty,
            Email = User?.Email ?? string.Empty,
            DisplayName = User?.DisplayName ?? string.Empty,
            AvatarUrl = User?.AvatarUrl ?? string.Empty,
            DeviceId = DeviceId,
            LastSyncUnix = LastSyncUnix,
        };

        if (Token.Length > 0)
        {
            try
            {
                var protectedBytes = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(Token), null, DataProtectionScope.CurrentUser);
                stored.TokenProtected = Convert.ToBase64String(protectedBytes);
            }
            catch (Exception)
            {
                // Refuse to write a plaintext token; the user can log in again next launch.
                stored.TokenProtected = string.Empty;
            }
        }

        JsonStore.Save(AppPaths.AccountPath, stored);
    }

    private void Clear()
    {
        Token = string.Empty;
        User = null;
        LastSyncUnix = 0;
        Save();
    }

    // ---------------------------------------------------------------- transport

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method,
        string path,
        object? payload,
        bool authenticated)
    {
        Exception? lastError = null;
        foreach (var baseUrl in _baseUrls)
        {
            try
            {
                using var request = new HttpRequestMessage(method, baseUrl + path);
                if (payload is not null)
                {
                    request.Content = new StringContent(
                        JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                }

                if (authenticated && Token.Length > 0)
                {
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                        "Bearer", Token);
                }

                using var response = await Client.SendAsync(request).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if ((int)response.StatusCode >= 500)
                {
                    lastError = new HttpRequestException("HTTP " + (int)response.StatusCode);
                    continue;
                }

                return (response.StatusCode, body);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        return (HttpStatusCode.ServiceUnavailable, lastError?.Message ?? "网络不可用");
    }

    private static AccountUser ParseUser(JsonElement element) => new()
    {
        Id = element.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty,
        Email = element.TryGetProperty("email", out var email) ? email.GetString() ?? string.Empty : string.Empty,
        DisplayName = element.TryGetProperty("displayName", out var name) ? name.GetString() ?? string.Empty : string.Empty,
        AvatarUrl = element.TryGetProperty("avatarUrl", out var avatar) ? avatar.GetString() ?? string.Empty : string.Empty,
    };

    private static string ReadError(string body, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String)
            {
                var message = error.GetString();
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to the caller's message.
        }

        return string.IsNullOrWhiteSpace(body) ? fallback : fallback + "：" + body;
    }
}
