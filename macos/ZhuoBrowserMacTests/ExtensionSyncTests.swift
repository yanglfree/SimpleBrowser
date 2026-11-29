import XCTest
@testable import ZhuoBrowserMac

/// Contract tests for the `extensions` sync scope. The vectors must match the shared policy in
/// `core/src/sync-policy.mjs` and the Windows `ExtensionSyncPolicy` tests.
final class ExtensionSyncTests: XCTestCase {
    func testFingerprintMatchesSharedPolicy() {
        XCTAssertEqual(
            ExtensionSyncPolicy.fingerprint(name: "Dark Reader", version: "4.9.1"),
            "6de57237a53d1341"
        )
        XCTAssertEqual(
            ExtensionSyncPolicy.fingerprint(name: "  dark   reader ", version: " 4.9.1 "),
            "6de57237a53d1341"
        )
        XCTAssertEqual(
            ExtensionSyncPolicy.fingerprint(name: "沉浸翻译", version: "1.2.0"),
            "e05e1b0b85de8c20"
        )
        XCTAssertEqual(
            ExtensionSyncPolicy.fingerprint(name: "", version: ""),
            "db3426e878068d28"
        )
        XCTAssertEqual(
            ExtensionSyncPolicy.fingerprint(name: "Dark Reader", version: "4.9.2"),
            ExtensionSyncPolicy.fingerprint(name: "dark reader", version: "4.9.2")
        )
    }

    func testMergeCollapsesTheSameExtensionFromTwoDevices() {
        let now: Int64 = 1_765_000_000_000
        let fingerprint = ExtensionSyncPolicy.fingerprint(name: "Dark Reader", version: "4.9.1")
        let macID = String(repeating: "a", count: 32)
        let winID = String(repeating: "b", count: 32)
        let removedID = String(repeating: "c", count: 32)

        let local = ExtensionSyncPayload(
            extensions: [
                ExtensionSyncRecord(
                    id: macID,
                    name: "Dark Reader",
                    version: "4.9.1",
                    source: .unpacked,
                    enabled: true,
                    pinnedToToolbar: true,
                    allowInPrivate: false,
                    hostAccess: .onAllSites,
                    allowedHosts: [],
                    blockedHosts: [],
                    fingerprint: fingerprint,
                    installedAtMs: 1_760_000_000_000,
                    updatedAtMs: 1_760_000_100_000
                )
            ],
            tombstones: [ExtensionSyncTombstone(id: removedID, deletedAtMs: 1_760_000_200_000)],
            updatedAtMs: 1_760_000_100_000
        )

        let remote = ExtensionSyncPayload(
            extensions: [
                ExtensionSyncRecord(
                    id: winID,
                    name: "dark reader",
                    version: "4.9.1",
                    source: .unpacked,
                    enabled: false,
                    pinnedToToolbar: false,
                    allowInPrivate: true,
                    hostAccess: .onSpecificSites,
                    allowedHosts: ["Example.com", "example.com"],
                    blockedHosts: [],
                    fingerprint: fingerprint,
                    installedAtMs: 1_760_000_000_000,
                    updatedAtMs: 1_760_000_300_000
                )
            ],
            tombstones: [],
            updatedAtMs: 1_760_000_300_000
        )

        let merged = ExtensionSyncPolicy.merge(local: local, remote: remote, nowMs: now)
        XCTAssertEqual(merged.extensions.count, 1)
        let winner = merged.extensions.first
        XCTAssertEqual(winner?.id, winID)
        XCTAssertEqual(winner?.enabled, false)
        XCTAssertEqual(winner?.hostAccess, .onSpecificSites)
        XCTAssertEqual(winner?.allowedHosts, ["example.com"])
        XCTAssertEqual(merged.tombstones.map(\.id), [removedID])
        XCTAssertGreaterThanOrEqual(merged.updatedAtMs, now)
    }

    func testExpiredTombstonesNoLongerSuppressRecords() {
        let now: Int64 = 1_765_000_000_000
        let staleID = String(repeating: "d", count: 32)
        let expired = ExtensionSyncTombstone(
            id: staleID,
            deletedAtMs: now - ExtensionSyncPolicy.tombstoneRetentionMs - 1
        )
        let record = ExtensionSyncRecord(
            id: staleID,
            name: "Stale",
            version: "1.0.0",
            source: .packaged,
            enabled: true,
            pinnedToToolbar: true,
            allowInPrivate: false,
            hostAccess: .onAllSites,
            allowedHosts: [],
            blockedHosts: [],
            fingerprint: ExtensionSyncPolicy.fingerprint(name: "Stale", version: "1.0.0"),
            installedAtMs: 1_760_000_000_000,
            updatedAtMs: 1_760_000_000_000
        )

        let merged = ExtensionSyncPolicy.merge(
            local: ExtensionSyncPayload(extensions: [record], tombstones: [expired]),
            remote: ExtensionSyncPayload(),
            nowMs: now
        )
        XCTAssertEqual(merged.extensions.count, 1)
        XCTAssertTrue(merged.tombstones.isEmpty)
    }

    func testWirePayloadRoundTrips() {
        let now: Int64 = 1_765_000_000_000
        let payload: [String: Any] = [
            "extensions": [
                [
                    "id": String(repeating: "e", count: 32),
                    "name": "Reader",
                    "version": "1.2.0",
                    "source": "user_script",
                    "enabled": true,
                    "pinnedToToolbar": false,
                    "allowInPrivate": true,
                    "hostAccess": "on_click",
                    "allowedHosts": [" Example.com "],
                    "blockedHosts": [],
                    "installedAt": 1_760_000_000,
                    "updatedAt": 1_760_000_100
                ]
            ],
            "tombstones": [["id": String(repeating: "f", count: 32), "deletedAt": 1_760_000_200]],
            "updatedAt": 1_760_000_300
        ]

        let parsed = ExtensionSyncPolicy.parse(payload, nowMs: now)
        let record = parsed.extensions.first
        XCTAssertEqual(record?.source, .userScript)
        XCTAssertEqual(record?.hostAccess, .onClick)
        XCTAssertEqual(record?.allowInPrivate, true)
        XCTAssertEqual(record?.pinnedToToolbar, false)
        XCTAssertEqual(record?.allowedHosts, ["example.com"])
        // Seconds-precision timestamps are lifted to milliseconds.
        XCTAssertEqual(record?.installedAtMs, 1_760_000_000_000)
        XCTAssertEqual(parsed.tombstones.first?.deletedAtMs, 1_760_000_200_000)

        let encoded = ExtensionSyncPolicy.encode(parsed)
        XCTAssertNotNil(encoded["extensions"])
        XCTAssertNotNil(encoded["updatedAt"])
    }

    /// The same golden fixtures are verified by `core/test/sync-policy.test.mjs` and the Windows
    /// `ExtensionSyncTests`; all three clients must merge them to the identical payload.
    func testGoldenFixturesMergeLikeTheSharedPolicy() throws {
        let fixtures = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .appendingPathComponent("core/spec/fixtures/extension-sync")

        func load(_ name: String) throws -> Any {
            let data = try Data(contentsOf: fixtures.appendingPathComponent(name))
            return try JSONSerialization.jsonObject(with: data)
        }

        let now: Int64 = 1_765_000_000_000
        let local = ExtensionSyncPolicy.parse(try load("local.json"), nowMs: now)
        let remote = ExtensionSyncPolicy.parse(try load("remote.json"), nowMs: now)
        let golden = try load("merged.json") as? [String: Any]

        let merged = ExtensionSyncPolicy.merge(local: local, remote: remote, nowMs: now)
        let encoded = ExtensionSyncPolicy.encode(merged) as NSDictionary

        XCTAssertEqual(encoded, golden as NSDictionary?)
    }

    /// The generated case table is asserted by the JS and Windows suites as well; it covers
    /// overlapping ids, fingerprint collisions, equal timestamps, tombstone edges and host
    /// normalization, so a merge divergence fails on every client.
    func testGeneratedCasesMatchTheSharedPolicy() throws {
        let fixtures = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .deletingLastPathComponent()
            .appendingPathComponent("core/spec/fixtures/extension-sync")

        let data = try Data(contentsOf: fixtures.appendingPathComponent("cases.json"))
        let table = try JSONSerialization.jsonObject(with: data) as? [String: Any]
        let cases = table?["cases"] as? [[String: Any]] ?? []
        XCTAssertGreaterThanOrEqual(cases.count, 20)

        for entry in cases {
            let name = entry["name"] as? String ?? "?"
            let now = (entry["now"] as? NSNumber)?.int64Value ?? 0
            let local = ExtensionSyncPolicy.parse(entry["local"], nowMs: now)
            let remote = ExtensionSyncPolicy.parse(entry["remote"], nowMs: now)
            let merged = ExtensionSyncPolicy.merge(local: local, remote: remote, nowMs: now)
            let encoded = ExtensionSyncPolicy.encode(merged) as NSDictionary
            XCTAssertEqual(encoded, entry["merged"] as? NSDictionary, "case \(name) diverged")
        }
    }
}
