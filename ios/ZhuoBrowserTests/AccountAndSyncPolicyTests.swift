import AuthenticationServices
import XCTest
@testable import ZhuoBrowser

final class AccountAndSyncPolicyTests: XCTestCase {

    func testGoogleSignInRegionGating() {
        XCTAssertFalse(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: "CN", timeZoneIdentifier: "Asia/Shanghai"))
        XCTAssertFalse(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: "cn", timeZoneIdentifier: "America/New_York"))
        XCTAssertTrue(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: "HK", timeZoneIdentifier: "Asia/Shanghai"))
        XCTAssertTrue(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: "TW", timeZoneIdentifier: "Asia/Shanghai"))
        XCTAssertTrue(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: "US", timeZoneIdentifier: "America/Los_Angeles"))
        XCTAssertFalse(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: nil, timeZoneIdentifier: "Asia/Shanghai"))
        XCTAssertTrue(RegionAuthPolicy.isGoogleSignInAvailable(regionCode: nil, timeZoneIdentifier: "America/Los_Angeles"))

        let cnProviders = RegionAuthPolicy.availableProviders(regionCode: "CN", timeZoneIdentifier: "Asia/Shanghai")
        XCTAssertTrue(cnProviders.contains(.apple))
        XCTAssertFalse(cnProviders.contains(.google))
    }

    func testSupersetBookmarkMergePreservesFoldersReadLaterTagsAndTombstones() {
        let now: TimeInterval = 1_765_000_000
        let localFolder = BookmarkFolder(id: "f1", name: "阅读", createdAt: 1_760_000_000, updatedAt: 1_760_000_050, sortOrder: 0)
        let localItem = SavedItem(
            id: "i1",
            title: "Local",
            url: "https://example.com/post/",
            folderID: "f1",
            createdAt: 1_760_000_000,
            updatedAt: 1_760_000_100,
            isRead: false,
            tags: ["ios"]
        )
        let deletedItem = SavedItem(
            id: "i-del",
            title: "Deleted",
            url: "https://example.com/del",
            createdAt: 1_760_000_000,
            updatedAt: 1_760_000_050
        )

        let remotePayload: [String: Any] = [
            "version": 3,
            "folders": [[
                "id": "f1",
                "name": "深度阅读",
                "createdAt": Int64(1_760_000_000_000),
                "updatedAt": Int64(1_760_000_200_000),
                "sortOrder": 0,
                "isPinnedToStartPage": true
            ]],
            "items": [[
                "id": "i1",
                "title": "Updated Title",
                "url": "https://example.com/post",
                "folderId": "f1",
                "createdAt": Int64(1_760_000_000_000),
                "updatedAt": Int64(1_760_000_300_000),
                "isRead": false,
                "tags": ["ios", "mac"]
            ]],
            "tombstones": [[
                "id": "i-del",
                "url": "https://example.com/del",
                "isFolder": false,
                "deletedAt": Int64(1_760_000_200_000)
            ]]
        ]

        let parsed = CloudSyncEngine.parseBookmarksPayload(remotePayload)
        let merged = CloudSyncEngine.mergeBookmarks(
            localFolders: [localFolder],
            localItems: [localItem, deletedItem],
            localTombstones: [],
            remoteFolders: parsed.folders,
            remoteItems: parsed.items,
            remoteTombstones: parsed.tombstones,
            now: now
        )

        XCTAssertEqual(merged.folders.count, 1)
        XCTAssertEqual(merged.folders[0].name, "深度阅读")
        XCTAssertEqual(merged.items.count, 1)
        XCTAssertEqual(merged.items[0].title, "Updated Title")
        XCTAssertEqual(merged.items[0].isRead, false)
        XCTAssertEqual(merged.items[0].tags, ["ios", "mac"])
        XCTAssertEqual(merged.tombstones.count, 1)
    }

    func testSanitizeDeviceTabsDropsPrivateAndHome() {
        let home = BrowserTab.home(isPrivate: false)
        var priv = BrowserTab.home(isPrivate: true)
        priv.url = "https://private.test"
        priv.title = "无痕"
        var pub = BrowserTab.home(isPrivate: false)
        pub.url = "https://swift.org"
        pub.title = "Swift"
        let clean = RegionAuthPolicy.sanitizeDeviceTabs([home, priv, pub])
        XCTAssertEqual(clean.count, 1)
        XCTAssertEqual(clean[0]["url"] as? String, "https://swift.org")
    }

    func testMergeArticlesMetaCombinesHighlightsAndReadingPosition() {
        let local = SavedArticle(
            id: "a1",
            sourceUrl: "https://news.test/1",
            canonicalUrl: "https://news.test/1",
            title: "News",
            author: "",
            excerpt: "",
            searchText: "",
            createdAt: 1_760_000_000,
            updatedAt: 1_760_000_100,
            readingPosition: 0.35,
            highlights: [ArticleHighlight(id: "h1", quote: "one", prefix: "", suffix: "", createdAt: 1_760_000_050)],
            quality: .complete
        )
        let remote: [[String: Any]] = [[
            "id": "a1",
            "sourceUrl": "https://news.test/1",
            "canonicalUrl": "https://news.test/1/",
            "title": "News",
            "readingPosition": 0.72,
            "createdAt": Int64(1_760_000_000_000),
            "updatedAt": Int64(1_760_000_250_000),
            "highlights": [[
                "id": "h2",
                "quote": "two",
                "prefixContext": "",
                "suffixContext": "",
                "createdAt": Int64(1_760_000_200_000)
            ]],
            "notes": [[
                "id": "n1",
                "content": "Note 1",
                "createdAt": Int64(1_760_000_200_000),
                "updatedAt": Int64(1_760_000_200_000)
            ]]
        ]]

        let merged = CloudSyncEngine.mergeArticlesMetadata(local: [local], remoteDicts: remote, tombstones: [])
        XCTAssertEqual(merged.count, 1)
        XCTAssertEqual(merged[0].readingPosition, 0.72, accuracy: 0.001)
        XCTAssertEqual(merged[0].highlights.count, 2)
        XCTAssertEqual(merged[0].notes.count, 1)
    }

    func testReaderLineHeightPercentageRoundTrip() {
        XCTAssertEqual(ReaderSettings.lineHeights, [170, 205, 240])
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 170), 0)
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 205), 1)
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 240), 2)
        // Legacy raw index values remain safe
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 0), 0)
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 1), 1)
        XCTAssertEqual(ReaderSettings.lineHeightIndex(forPercent: 2), 2)

        var settings = ReaderSettings()
        settings.lineHeightIndex = 2
        XCTAssertEqual(settings.lineHeightPercent, 240)
        settings.lineHeightIndex = ReaderSettings.lineHeightIndex(forPercent: 170)
        XCTAssertEqual(settings.lineHeightIndex, 0)
        XCTAssertEqual(settings.lineHeightPercent, 170)
    }

    func testCrossPlatformSettingsLWWPreservesNewerLocalAndBlockTrackers() {
        let local: [String: Any] = [
            "blockAds": true,
            "blockTrackers": false,
            "readerLineHeight": 240,
            "updatedAt": Int64(1_765_000_200_000)
        ]
        let staleRemote: [String: Any] = [
            "blockAds": false,
            "blockTrackers": true,
            "readerLineHeight": 170,
            "updatedAt": Int64(1_765_000_100_000)
        ]
        let staleMerge = CloudSyncEngine.mergeCrossPlatformSettings(local: local, remote: staleRemote)
        XCTAssertFalse(staleMerge.appliedRemote)
        XCTAssertEqual(staleMerge.merged["blockAds"] as? Bool, true)
        XCTAssertEqual(staleMerge.merged["blockTrackers"] as? Bool, false)
        XCTAssertEqual(staleMerge.merged["readerLineHeight"] as? Int, 240)

        let newerRemote: [String: Any] = [
            "blockAds": false,
            "readerLineHeight": 170,
            "updatedAt": Int64(1_765_000_300_000)
        ]
        let newerMerge = CloudSyncEngine.mergeCrossPlatformSettings(local: local, remote: newerRemote)
        XCTAssertTrue(newerMerge.appliedRemote)
        XCTAssertEqual(newerMerge.merged["blockAds"] as? Bool, false)
        XCTAssertEqual(newerMerge.merged["blockTrackers"] as? Bool, false)
        XCTAssertEqual(newerMerge.merged["readerLineHeight"] as? Int, 170)
        XCTAssertEqual(newerMerge.updatedAtMs, 1_765_000_300_000)
    }

    func testMergeArticlesMetaHandlesTombstonesNotesLWWAndMetadataLWW() {
        let now: TimeInterval = 1_765_000_500
        let localKept = SavedArticle(
            id: "a1",
            sourceUrl: "https://news.test/1",
            canonicalUrl: "https://news.test/1",
            title: "Old Title",
            author: "Author A",
            excerpt: "Excerpt",
            searchText: "Full local body text longer than excerpt",
            createdAt: 1_765_000_000,
            updatedAt: 1_765_000_100,
            tags: ["old"],
            topics: ["oldTopic"],
            notes: [
                ArticleNote(id: "n1", text: "Original note", createdAt: 1_765_000_010, updatedAt: 1_765_000_020)
            ],
            quality: .complete
        )
        let localDeletedByURL = SavedArticle(
            id: "a-deleted-local",
            sourceUrl: "https://news.test/deleted",
            canonicalUrl: "https://news.test/deleted/",
            title: "Deleted Article",
            author: "",
            excerpt: "",
            searchText: "",
            createdAt: 1_765_000_000,
            updatedAt: 1_765_000_100,
            quality: .complete
        )

        let remotePayload: [String: Any] = [
            "articles": [
                [
                    "id": "a1",
                    "sourceUrl": "https://news.test/1",
                    "canonicalUrl": "https://news.test/1",
                    "title": "New Cross-Platform Title",
                    "author": "Author B",
                    "excerpt": "Excerpt",
                    "createdAt": Int64(1_765_000_000_000),
                    "updatedAt": Int64(1_765_000_250_000),
                    "tags": ["swift", "sync"],
                    "topics": ["Engineering"],
                    "notes": [[
                        "id": "n1",
                        "content": "Edited note from Harmony",
                        "createdAt": Int64(1_765_000_010_000),
                        "updatedAt": Int64(1_765_000_240_000)
                    ]]
                ],
                [
                    "id": "a-resaved",
                    "sourceUrl": "https://news.test/resaved",
                    "canonicalUrl": "https://news.test/resaved",
                    "title": "Resaved After Deletion",
                    "createdAt": Int64(1_765_000_300_000),
                    "updatedAt": Int64(1_765_000_300_000)
                ]
            ],
            "tombstones": [
                [
                    "id": "a-remote-id",
                    "canonicalUrl": "https://news.test/deleted",
                    "deletedAt": Int64(1_765_000_200_000)
                ],
                [
                    "id": "a-resaved",
                    "canonicalUrl": "https://news.test/resaved",
                    "deletedAt": Int64(1_765_000_150_000)
                ]
            ]
        ]

        let parsed = CloudSyncEngine.parseArticlesMetaPayload(remotePayload)
        XCTAssertEqual(parsed.tombstones.count, 2)

        let merged = CloudSyncEngine.mergeArticlesMeta(
            local: [localKept, localDeletedByURL],
            remoteDicts: parsed.articles,
            localTombstones: [],
            remoteTombstones: parsed.tombstones,
            now: now
        )

        XCTAssertEqual(merged.articles.map(\.id), ["a-resaved", "a1"])
        let mergedA1 = merged.articles.first { $0.id == "a1" }
        XCTAssertEqual(mergedA1?.title, "New Cross-Platform Title")
        XCTAssertEqual(mergedA1?.tags, ["swift", "sync"])
        XCTAssertEqual(mergedA1?.topics, ["Engineering"])
        XCTAssertEqual(mergedA1?.notes.first?.text, "Edited note from Harmony")
        XCTAssertEqual(mergedA1?.searchText, "Full local body text longer than excerpt")
        // Tombstone for a-resaved is pruned because updatedAt > deletedAt; deleted URL tombstone remains active
        XCTAssertEqual(merged.tombstones.count, 1)
        XCTAssertEqual(merged.tombstones.first?.canonicalUrl, "https://news.test/deleted")
    }

    func testParseSiteControlsPayloadForConflictResolution() {
        let payload: [String: Any] = [
            "controls": [[
                "host": "Example.COM ",
                "networkBlocking": 1,
                "trackerBlocking": 2,
                "cosmeticCleanup": 1,
                "autoReader": 2,
                "darkMode": 1,
                "desktopUserAgent": 2,
                "updatedAt": Int64(1_765_000_250_000)
            ]]
        ]
        let controls = CloudSyncEngine.parseSiteControlsPayload(payload)
        XCTAssertEqual(controls.count, 1)
        XCTAssertEqual(controls[0].host, "example.com")
        XCTAssertEqual(controls[0].networkBlocking, .enabled)
        XCTAssertEqual(controls[0].autoReader, .disabled)
        XCTAssertEqual(controls[0].desktopUserAgent, .disabled)
        XCTAssertEqual(controls[0].updatedAt, 1_765_000_250_000)

        let newerLocalInherit = SiteControl(host: "example.com", updatedAt: 1_765_000_300_000)
        let mergedLocalWins = CloudSyncEngine.mergeSiteControls(local: [newerLocalInherit], remote: controls)
        XCTAssertEqual(mergedLocalWins.first?.updatedAt, 1_765_000_300_000)
        XCTAssertFalse(mergedLocalWins.first?.hasOverride ?? true)

        let staleLocal = SiteControl(host: "example.com", trackerBlocking: .enabled, updatedAt: 1_765_000_100_000)
        let mergedRemoteWins = CloudSyncEngine.mergeSiteControls(local: [staleLocal], remote: controls)
        XCTAssertEqual(mergedRemoteWins.first?.trackerBlocking, .disabled)
        XCTAssertEqual(mergedRemoteWins.first?.updatedAt, 1_765_000_250_000)
    }

    func testCrossPlatformSettingsLWWWithBrowserSettingsFields() {
        var settings = BrowserSettings(blockAds: true, blockTrackers: false, settingsUpdatedAt: 1_765_000_400_000)
        let localPayload: [String: Any] = [
            "blockAds": settings.blockAds,
            "blockTrackers": settings.blockTrackers,
            "updatedAt": settings.settingsUpdatedAt
        ]
        let staleRemote: [String: Any] = [
            "blockAds": false,
            "blockTrackers": true,
            "updatedAt": Int64(1_765_000_200_000)
        ]
        let staleResult = CloudSyncEngine.mergeCrossPlatformSettings(local: localPayload, remote: staleRemote)
        XCTAssertFalse(staleResult.appliedRemote)
        XCTAssertEqual(staleResult.updatedAtMs, 1_765_000_400_000)

        let newerRemote: [String: Any] = [
            "blockAds": false,
            "blockTrackers": true,
            "updatedAt": Int64(1_765_000_500_000)
        ]
        let newerResult = CloudSyncEngine.mergeCrossPlatformSettings(local: localPayload, remote: newerRemote)
        XCTAssertTrue(newerResult.appliedRemote)
        settings.blockAds = newerResult.merged["blockAds"] as? Bool ?? settings.blockAds
        settings.blockTrackers = newerResult.merged["blockTrackers"] as? Bool ?? settings.blockTrackers
        settings.settingsUpdatedAt = newerResult.updatedAtMs
        XCTAssertFalse(settings.blockAds)
        XCTAssertTrue(settings.blockTrackers)
        XCTAssertEqual(settings.settingsUpdatedAt, 1_765_000_500_000)
    }

    func testAppleSignInCancellationDoesNotFallbackAndKeychainSkipsPlaintextFallback() {
        let cancelled = NSError(domain: ASAuthorizationError.errorDomain, code: ASAuthorizationError.canceled.rawValue)
        XCTAssertEqual(AppleSignInPolicy.classifyNativeError(cancelled), .cancelled)

        let failed = NSError(domain: ASAuthorizationError.errorDomain, code: ASAuthorizationError.failed.rawValue)
        XCTAssertEqual(AppleSignInPolicy.classifyNativeError(failed), .fallbackToWebOAuth)

        let suiteName = "AccountAndSyncPolicyTests.\(UUID().uuidString)"
        let defaults = UserDefaults(suiteName: suiteName)!
        defer { defaults.removePersistentDomain(forName: suiteName) }

        defaults.set("legacy-token", forKey: "tokenFallback")
        XCTAssertTrue(AppleSignInPolicy.persistToken("fresh-token", defaults: defaults, fallbackKey: "tokenFallback") { _ in true })
        XCTAssertNil(defaults.string(forKey: "tokenFallback"))

        XCTAssertFalse(AppleSignInPolicy.persistToken("fallback-token", defaults: defaults, fallbackKey: "tokenFallback") { _ in false })
        XCTAssertEqual(defaults.string(forKey: "tokenFallback"), "fallback-token")
    }

    func testAppleSignInEntitlementDeclaredInProjectAndPlist() throws {
        let iosDirectory = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()

        let entitlementsURL = iosDirectory.appendingPathComponent("ZhuoBrowser/ZhuoBrowser.entitlements")
        let plistData = try Data(contentsOf: entitlementsURL)
        let plist = try XCTUnwrap(
            PropertyListSerialization.propertyList(from: plistData, options: [], format: nil) as? [String: Any]
        )
        XCTAssertEqual(plist["com.apple.developer.applesignin"] as? [String], ["Default"])

        let projectYML = try String(contentsOf: iosDirectory.appendingPathComponent("project.yml"), encoding: .utf8)
        XCTAssertTrue(projectYML.contains("com.apple.developer.applesignin"))
    }
}
