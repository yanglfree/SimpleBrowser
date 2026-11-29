using ZhuoBrowser.Core.Storage;

namespace ZhuoBrowser.Core.Policy;

/// <summary>
/// The <c>settings</c> scope document last pulled from the sync server. A push replaces the whole
/// document, so this snapshot is what lets <see cref="SettingsSyncPolicy.BuildPayload"/> carry
/// over the fields another client owns instead of wiping them. It is persisted next to the local
/// settings so the first push after a restart is lossless too.
/// </summary>
public sealed class SettingsSyncBaseDocument
{
    public string PayloadJson { get; set; } = string.Empty;

    /// <summary>Server-side timestamp of that document (UTC ms), 0 when it carried none.</summary>
    public long UpdatedAtMs { get; set; }

    /// <summary>Scope version the snapshot came from, so a retry can base the push correctly.</summary>
    public int Version { get; set; }

    public bool HasPayload => !string.IsNullOrWhiteSpace(PayloadJson);

    public static SettingsSyncBaseDocument Load(string path) =>
        JsonStore.Load<SettingsSyncBaseDocument>(path) ?? new SettingsSyncBaseDocument();

    public void Remember(string payloadJson, long updatedAtMs, int version)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return;
        }

        PayloadJson = payloadJson;
        UpdatedAtMs = updatedAtMs;
        Version = version;
    }

    public void Save(string path) => JsonStore.Save(path, this);
}
