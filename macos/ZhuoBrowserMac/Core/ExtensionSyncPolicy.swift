import CryptoKit
import Foundation

/// One extension record on the `extensions` sync wire (see `core/spec/sync-models.ts`).
public struct ExtensionSyncRecord: Equatable, Sendable {
    public var id: String
    public var name: String
    public var version: String
    public var source: ExtensionSourceKind
    public var enabled: Bool
    public var pinnedToToolbar: Bool
    public var allowInPrivate: Bool
    public var hostAccess: ExtensionHostAccessMode
    public var allowedHosts: [String]
    public var blockedHosts: [String]
    public var fingerprint: String
    public var installedAtMs: Int64
    public var updatedAtMs: Int64

    public init(
        id: String,
        name: String,
        version: String,
        source: ExtensionSourceKind,
        enabled: Bool,
        pinnedToToolbar: Bool,
        allowInPrivate: Bool,
        hostAccess: ExtensionHostAccessMode,
        allowedHosts: [String],
        blockedHosts: [String],
        fingerprint: String,
        installedAtMs: Int64,
        updatedAtMs: Int64
    ) {
        self.id = id
        self.name = name
        self.version = version
        self.source = source
        self.enabled = enabled
        self.pinnedToToolbar = pinnedToToolbar
        self.allowInPrivate = allowInPrivate
        self.hostAccess = hostAccess
        self.allowedHosts = allowedHosts
        self.blockedHosts = blockedHosts
        self.fingerprint = fingerprint
        self.installedAtMs = installedAtMs
        self.updatedAtMs = updatedAtMs
    }
}

public struct ExtensionSyncTombstone: Codable, Equatable, Sendable {
    public var id: String
    public var deletedAtMs: Int64

    public init(id: String, deletedAtMs: Int64) {
        self.id = id
        self.deletedAtMs = deletedAtMs
    }
}

public struct ExtensionSyncPayload: Equatable, Sendable {
    public var extensions: [ExtensionSyncRecord]
    public var tombstones: [ExtensionSyncTombstone]
    public var updatedAtMs: Int64

    public init(
        extensions: [ExtensionSyncRecord] = [],
        tombstones: [ExtensionSyncTombstone] = [],
        updatedAtMs: Int64 = 0
    ) {
        self.extensions = extensions
        self.tombstones = tombstones
        self.updatedAtMs = updatedAtMs
    }
}

/// Cross-device extension preferences. This is the Swift mirror of `mergeExtensionSync` in
/// `core/src/sync-policy.mjs` and `ExtensionSyncPolicy` in the Windows Core project: same payload
/// keys, same fingerprint, same merge order. Code and install folders never travel.
public enum ExtensionSyncPolicy {
    public static let tombstoneRetentionMs: Int64 = 60 * 24 * 60 * 60 * 1000

    /// Chrome-style identity derived from name+version; must stay byte-compatible with the other
    /// clients (unit tests pin the values for `Dark Reader` / `4.9.1`).
    public static func fingerprint(name: String, version: String) -> String {
        let canonicalName = collapseWhitespace(name.lowercased())
        let trimmedVersion = version.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let canonicalVersion = trimmedVersion.isEmpty ? "0" : trimmedVersion
        let data = Data((canonicalName + "\u{0}" + canonicalVersion).utf8)
        let digest = SHA256.hash(data: data)
        let hex = digest.map { String(format: "%02x", $0) }.joined()
        return String(hex.prefix(16))
    }

    public static func fingerprint(for item: InstalledExtension) -> String {
        fingerprint(name: item.manifest.name, version: item.manifest.version)
    }

    /// Seconds in legacy payloads become milliseconds, like every other sync scope.
    public static func normalizeTimestampMs(_ raw: Int64, fallback: Int64) -> Int64 {
        if raw <= 0 {
            return fallback
        }
        return raw < 10_000_000_000 ? raw * 1000 : raw
    }

    public static func record(from item: InstalledExtension, nowMs: Int64 = ExtensionSyncPolicy.nowMs()) -> ExtensionSyncRecord {
        ExtensionSyncRecord(
            id: item.id,
            name: item.manifest.name,
            version: item.manifest.version,
            source: item.sourceKind,
            enabled: item.isEnabled,
            pinnedToToolbar: item.isPinnedToToolbar,
            allowInPrivate: item.allowInPrivateBrowsing,
            hostAccess: item.hostAccessMode,
            allowedHosts: normalizeHosts(item.customAllowedHosts),
            blockedHosts: normalizeHosts(item.blockedHosts),
            fingerprint: fingerprint(for: item),
            installedAtMs: millis(item.installedAt, fallback: nowMs),
            updatedAtMs: millis(item.updatedAt, fallback: nowMs)
        )
    }

    /// Lightweight item used for a record synced from another device (no code on this machine).
    public static func pendingItem(from record: ExtensionSyncRecord) -> InstalledExtension {
        let manifest = ExtensionManifest(
            name: record.name.isEmpty ? record.id : record.name,
            version: record.version.isEmpty ? "0" : record.version
        )
        return InstalledExtension(
            id: record.id,
            manifest: manifest,
            sourceKind: record.source,
            directoryPath: "",
            isEnabled: record.enabled,
            isPinnedToToolbar: record.pinnedToToolbar,
            allowInPrivateBrowsing: record.allowInPrivate,
            hostAccessMode: record.hostAccess,
            customAllowedHosts: record.allowedHosts,
            blockedHosts: record.blockedHosts,
            installedAt: Date(timeIntervalSince1970: Double(record.installedAtMs) / 1000),
            updatedAt: Date(timeIntervalSince1970: Double(record.updatedAtMs) / 1000)
        )
    }

    public static func encode(_ payload: ExtensionSyncPayload) -> [String: Any] {
        let extensions: [[String: Any]] = payload.extensions.map { record in
            [
                "id": record.id,
                "name": record.name,
                "version": record.version,
                "source": record.source.rawValue,
                "enabled": record.enabled,
                "pinnedToToolbar": record.pinnedToToolbar,
                "allowInPrivate": record.allowInPrivate,
                "hostAccess": record.hostAccess.rawValue,
                "allowedHosts": record.allowedHosts,
                "blockedHosts": record.blockedHosts,
                "fingerprint": record.fingerprint,
                "installedAt": record.installedAtMs,
                "updatedAt": record.updatedAtMs
            ]
        }
        let tombstones: [[String: Any]] = payload.tombstones.map { tombstone in
            ["id": tombstone.id, "deletedAt": tombstone.deletedAtMs]
        }
        return [
            "extensions": extensions,
            "tombstones": tombstones,
            "updatedAt": payload.updatedAtMs
        ]
    }

    /// Accepts the JSON payload object produced by `JSONSerialization` (or nil).
    public static func parse(_ payload: Any?, nowMs: Int64 = ExtensionSyncPolicy.nowMs()) -> ExtensionSyncPayload {
        guard let root = payload as? [String: Any] else {
            return ExtensionSyncPayload(updatedAtMs: 0)
        }

        var result = ExtensionSyncPayload(updatedAtMs: int64Value(root["updatedAt"]) ?? 0)
        if let rawExtensions = root["extensions"] as? [[String: Any]] {
            for raw in rawExtensions {
                if let record = normalize(raw, nowMs: nowMs) {
                    result.extensions.append(record)
                }
            }
        }
        if let rawTombstones = root["tombstones"] as? [[String: Any]] {
            for raw in rawTombstones {
                guard let id = (raw["id"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
                      !id.isEmpty else { continue }
                let deletedAt = normalizeTimestampMs(
                    int64Value(raw["deletedAt"]) ?? nowMs,
                    fallback: nowMs
                )
                result.tombstones.append(ExtensionSyncTombstone(id: id, deletedAtMs: deletedAt))
            }
        }
        return result
    }

    /// Port of the shared merge: tombstones → per-id newest → tombstone filter → fingerprint
    /// collapse → stable order.
    public static func merge(
        local: ExtensionSyncPayload,
        remote: ExtensionSyncPayload,
        nowMs: Int64 = ExtensionSyncPolicy.nowMs()
    ) -> ExtensionSyncPayload {
        var tombstoneMap: [String: Int64] = [:]
        for tombstone in local.tombstones + remote.tombstones {
            tombstoneMap[tombstone.id] = max(tombstoneMap[tombstone.id] ?? 0, tombstone.deletedAtMs)
        }
        let cutoff = nowMs - tombstoneRetentionMs
        let tombstones = tombstoneMap
            .filter { $0.value >= cutoff }
            .map { ExtensionSyncTombstone(id: $0.key, deletedAtMs: $0.value) }
            .sorted { $0.id < $1.id }

        var byID: [String: ExtensionSyncRecord] = [:]
        for record in local.extensions + remote.extensions where !record.id.isEmpty {
            if let existing = byID[record.id], record.updatedAtMs <= existing.updatedAtMs {
                continue
            }
            byID[record.id] = record
        }

        let live = byID.values.filter { record in
            guard let deletedAt = tombstoneMap[record.id] else { return true }
            return deletedAt < record.updatedAtMs
        }

        var byFingerprint: [String: ExtensionSyncRecord] = [:]
        for record in live {
            let key = record.fingerprint.isEmpty ? record.id : record.fingerprint
            guard let existing = byFingerprint[key] else {
                byFingerprint[key] = record
                continue
            }
            if record.updatedAtMs != existing.updatedAtMs {
                if record.updatedAtMs > existing.updatedAtMs {
                    byFingerprint[key] = record
                }
            } else if record.id < existing.id {
                byFingerprint[key] = record
            }
        }

        let extensions = byFingerprint.values.sorted { left, right in
            if left.installedAtMs != right.installedAtMs {
                return left.installedAtMs < right.installedAtMs
            }
            return left.id < right.id
        }

        let liveIDs = Set(extensions.map(\.id))
        let updatedAt = (
            [local.updatedAtMs, remote.updatedAtMs, nowMs]
                + extensions.map(\.updatedAtMs)
                + tombstones.map(\.deletedAtMs)
        ).max() ?? nowMs

        return ExtensionSyncPayload(
            extensions: extensions,
            tombstones: tombstones.filter { !liveIDs.contains($0.id) },
            updatedAtMs: updatedAt
        )
    }

    public static func nowMs() -> Int64 {
        Int64(Date().timeIntervalSince1970 * 1000)
    }

    public static func millis(_ date: Date, fallback: Int64) -> Int64 {
        let value = Int64(date.timeIntervalSince1970 * 1000)
        return value > 0 ? value : fallback
    }

    // MARK: - Helpers

    private static func normalize(_ raw: [String: Any], nowMs: Int64) -> ExtensionSyncRecord? {
        guard let rawID = (raw["id"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              !rawID.isEmpty else { return nil }

        let rawName = (raw["name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let name = rawName.isEmpty ? rawID : rawName
        let rawVersion = (raw["version"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let version = rawVersion.isEmpty ? "0" : rawVersion
        let installedAt = normalizeTimestampMs(int64Value(raw["installedAt"]) ?? nowMs, fallback: nowMs)
        let updatedAt = normalizeTimestampMs(int64Value(raw["updatedAt"]) ?? installedAt, fallback: installedAt)
        let rawFingerprint = (raw["fingerprint"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let fingerprint = rawFingerprint.isEmpty ? fingerprint(name: name, version: version) : rawFingerprint

        return ExtensionSyncRecord(
            id: rawID,
            name: name,
            version: version,
            source: ExtensionSourceKind(rawValue: (raw["source"] as? String) ?? "") ?? .unpacked,
            enabled: (raw["enabled"] as? Bool) ?? true,
            pinnedToToolbar: (raw["pinnedToToolbar"] as? Bool) ?? true,
            allowInPrivate: (raw["allowInPrivate"] as? Bool) ?? false,
            hostAccess: ExtensionHostAccessMode(rawValue: (raw["hostAccess"] as? String) ?? "") ?? .onAllSites,
            allowedHosts: normalizeHosts(raw["allowedHosts"] as? [String] ?? []),
            blockedHosts: normalizeHosts(raw["blockedHosts"] as? [String] ?? []),
            fingerprint: fingerprint,
            installedAtMs: installedAt,
            updatedAtMs: updatedAt
        )
    }

    private static func normalizeHosts(_ hosts: [String]) -> [String] {
        var seen = Set<String>()
        var result: [String] = []
        for host in hosts {
            let clean = host.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            guard !clean.isEmpty, seen.insert(clean).inserted else { continue }
            result.append(clean)
        }
        return result.sorted()
    }

    private static func collapseWhitespace(_ value: String) -> String {
        value
            .components(separatedBy: .whitespacesAndNewlines)
            .filter { !$0.isEmpty }
            .joined(separator: " ")
    }

    private static func int64Value(_ value: Any?) -> Int64? {
        switch value {
        case let number as NSNumber:
            return number.int64Value
        case let int as Int:
            return Int64(int)
        case let int64 as Int64:
            return int64
        case let double as Double:
            return Int64(double)
        case let string as String:
            return Int64(string)
        default:
            return nil
        }
    }
}
