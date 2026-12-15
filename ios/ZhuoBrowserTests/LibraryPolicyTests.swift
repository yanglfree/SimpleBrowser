import XCTest
@testable import ZhuoBrowser

final class LibraryPolicyTests: XCTestCase {
    func testLegacySavedItemDefaultsToReadWithoutTags() throws {
        let data = #"{"id":"saved-1","title":"Example","url":"https://example.com","createdAt":1,"updatedAt":2}"#
            .data(using: .utf8)!

        let item = try JSONDecoder().decode(SavedItem.self, from: data)

        XCTAssertTrue(item.isRead)
        XCTAssertEqual(item.tags, [])
    }

    func testSavedItemReadStateAndTagsRoundTrip() throws {
        let expected = makeSavedItem(isRead: false)

        let restored = try JSONDecoder().decode(
            SavedItem.self,
            from: JSONEncoder().encode(expected)
        )

        XCTAssertEqual(restored, expected)
    }

    func testSaveForLaterAndVisitShareOneSavedItem() {
        let original = makeSavedItem(isRead: true)

        let unread = LibraryPolicy.saveForLater(
            [original],
            url: original.url,
            title: "Ignored",
            updatedAt: 20
        )
        let read = LibraryPolicy.markSavedItemRead(unread, url: original.url, updatedAt: 30)

        XCTAssertEqual(unread.count, 1)
        XCTAssertFalse(unread[0].isRead)
        XCTAssertEqual(unread[0].title, original.title)
        XCTAssertTrue(read[0].isRead)
        XCTAssertEqual(read[0].updatedAt, 30)
    }

    func testRenameRejectsWhitespaceAndPreservesMetadata() {
        let original = makeSavedItem(isRead: false)

        XCTAssertEqual(LibraryPolicy.renameSavedItem([original], id: original.id, title: "   "), [original])

        let renamed = LibraryPolicy.renameSavedItem(
            [original],
            id: original.id,
            title: "  Renamed  ",
            updatedAt: 50
        )[0]
        XCTAssertEqual(renamed.title, "Renamed")
        XCTAssertFalse(renamed.isRead)
        XCTAssertEqual(renamed.tags, original.tags)
        XCTAssertEqual(renamed.updatedAt, 50)
    }

    func testHistoryRetentionAndHostDeletionUseRealHosts() {
        let now: TimeInterval = 1_000_000
        let recent = makeHistory(id: "recent", url: "https://example.com/new", visitedAt: now - 60)
        let old = makeHistory(id: "old", url: "https://example.com/old", visitedAt: now - 8 * 86_400)
        let other = makeHistory(id: "other", url: "https://example.org", visitedAt: now - 120)

        XCTAssertEqual(
            LibraryPolicy.applyingHistoryRetention([recent, old, other], retentionDays: 7, now: now).map(\.id),
            ["recent", "other"]
        )
        XCTAssertEqual(
            LibraryPolicy.removeHistoryForHost([recent, other], host: "EXAMPLE.COM").map(\.id),
            ["other"]
        )
    }

    func testHistorySearchMergesBookmarksAndDeduplicatesURLs() {
        let bookmark = makeSavedItem(title: "Swift Guide")
        let duplicate = makeHistory(id: "duplicate", url: bookmark.url, visitedAt: 20)
        let history = makeHistory(id: "history", url: "https://swift.org", visitedAt: 30)

        let results = LibraryPolicy.searchHistoryAndBookmarks(
            query: "swift",
            history: [duplicate, history],
            savedItems: [bookmark]
        )

        XCTAssertEqual(results.map(\.kind), [.bookmark, .history])
        XCTAssertEqual(Set(results.map(\.url)).count, 2)
    }

    func testImportedBookmarksAppendWithoutReplacingExistingURLs() {
        let existing = makeSavedItem()
        let duplicate = makeSavedItem(id: "duplicate")
        let imported = makeSavedItem(id: "imported", title: "Imported", url: "https://imported.example")

        let result = LibraryPolicy.mergeSavedItems([existing], imported: [duplicate, imported])

        XCTAssertEqual(result.importedCount, 1)
        XCTAssertEqual(result.items.map(\.id), [existing.id, imported.id])
    }

    func testSearchResultsCarrySourceIDsAndDeletionHostForHistory() {
        let bookmark = makeSavedItem(id: "bm-1", title: "Swift Guide", url: "https://swift.org/guide")
        let history = makeHistory(id: "h-1", url: "https://developer.apple.com/swift", visitedAt: 30)

        let results = LibraryPolicy.searchHistoryAndBookmarks(
            query: "swift",
            history: [history],
            savedItems: [bookmark]
        )

        let bookmarkEntry = results.first { $0.kind == .bookmark }
        let historyEntry = results.first { $0.kind == .history }
        XCTAssertEqual(bookmarkEntry?.sourceID, "bm-1")
        XCTAssertNil(bookmarkEntry.flatMap(LibraryPolicy.deletionHost))
        XCTAssertEqual(historyEntry?.sourceID, "h-1")
        XCTAssertEqual(historyEntry.flatMap(LibraryPolicy.deletionHost), "developer.apple.com")
    }

    func testBookmarkFolderFilterAndEmptyMessage() {
        var inFolderA = makeSavedItem(id: "a", title: "A", url: "https://a.example")
        inFolderA.folderID = "folder-a"

        XCTAssertEqual(
            LibraryPolicy.filteredSavedItems([inFolderA], folderID: "folder-b", query: ""),
            []
        )
        XCTAssertEqual(
            LibraryPolicy.bookmarkEmptyMessage(totalBookmarkCount: 1, folderID: "folder-b", query: ""),
            "此文件夹中没有书签"
        )
        XCTAssertEqual(
            LibraryPolicy.bookmarkEmptyMessage(totalBookmarkCount: 1, folderID: nil, query: "zzz"),
            "没有匹配的书签"
        )
        XCTAssertEqual(
            LibraryPolicy.bookmarkEmptyMessage(totalBookmarkCount: 0, folderID: nil, query: ""),
            "还没有书签"
        )
    }

    func testHistoryDateGroupingBucketsTodayYesterdayAndEarlier() {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 8 * 3_600)!
        let now = Date()
        let today = makeHistory(id: "today", url: "https://today.example", visitedAt: now.timeIntervalSince1970)
        let yesterdayDate = calendar.date(byAdding: .day, value: -1, to: now)!
        let yesterday = makeHistory(
            id: "yesterday",
            url: "https://yesterday.example",
            visitedAt: yesterdayDate.timeIntervalSince1970
        )
        let olderDate = calendar.date(byAdding: .day, value: -5, to: now)!
        let earlier = makeHistory(id: "earlier", url: "https://earlier.example", visitedAt: olderDate.timeIntervalSince1970)

        let groups = LibraryPolicy.groupedHistoryEntries([earlier, today, yesterday], calendar: calendar)

        XCTAssertEqual(groups.map(\.id), ["today", "yesterday", "earlier"])
        XCTAssertEqual(groups[0].entries.map(\.id), ["today"])
        XCTAssertEqual(groups[1].entries.map(\.id), ["yesterday"])
        XCTAssertEqual(groups[2].entries.map(\.id), ["earlier"])
    }

    private func makeSavedItem(
        id: String = "saved-1",
        title: String = "Example",
        url: String = "https://example.com",
        isRead: Bool = true
    ) -> SavedItem {
        SavedItem(
            id: id,
            title: title,
            url: url,
            createdAt: 1,
            updatedAt: 2,
            isRead: isRead,
            tags: ["reference"]
        )
    }

    private func makeHistory(id: String, url: String, visitedAt: TimeInterval) -> HistoryEntry {
        HistoryEntry(id: id, title: url, url: url, visitedAt: visitedAt, visitCount: 1)
    }
}
