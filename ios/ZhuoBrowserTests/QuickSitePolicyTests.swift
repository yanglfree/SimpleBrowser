import XCTest
@testable import ZhuoBrowser

final class QuickSitePolicyTests: XCTestCase {
    func testNormalizesValidSiteAndRejectsDuplicateHost() {
        let first = QuickSitePolicy.normalized(title: "Example", url: "example.com", in: [])
        XCTAssertEqual(first?.url, "https://example.com")
        XCTAssertEqual(first?.badge, "E")

        let duplicate = QuickSitePolicy.normalized(title: "Again", url: "https://example.com/path", in: [first!])
        XCTAssertNil(duplicate)
    }

    func testRejectsSearchPhraseAndEmptyTitle() {
        XCTAssertNil(QuickSitePolicy.normalized(title: "Search", url: "two words", in: []))
        XCTAssertNil(QuickSitePolicy.normalized(title: "  ", url: "example.com", in: []))
    }

    func testMovePreservesAllSitesInExpectedOrder() {
        let sites = Array(QuickSite.defaults.prefix(4))
        let moved = QuickSitePolicy.move(sites, from: IndexSet(integer: 0), to: 3)

        XCTAssertEqual(moved.map(\.id), [sites[1].id, sites[2].id, sites[0].id, sites[3].id])
    }

    func testVisibleDragReordersVisiblePrefixAndPreservesHiddenTail() {
        let sites = QuickSite.defaults
        let moved = QuickSitePolicy.moveVisible(
            sites,
            fromID: sites[0].id,
            toID: sites[3].id,
            visibleLimit: 4
        )

        XCTAssertEqual(
            moved.map(\.id),
            [sites[1].id, sites[2].id, sites[3].id, sites[0].id, sites[4].id, sites[5].id]
        )
        XCTAssertEqual(
            QuickSitePolicy.moveVisible(
                sites,
                fromID: sites[5].id,
                toID: sites[0].id,
                visibleLimit: 4
            ),
            sites
        )
    }

    func testNewSiteIsVisibleWithinDefaultHomeLimit() {
        let site = QuickSite(id: "new", title: "New", url: "https://new.example", badge: "N", colorIndex: 0)
        let updated = QuickSitePolicy.upsert(QuickSite.defaults, site: site)

        XCTAssertEqual(updated.first?.id, "new")
        XCTAssertTrue(updated.prefix(6).contains(where: { $0.id == "new" }))
    }

    func testWideScreenHomeLayoutScalesTilesAndHidesPageSettings() {
        XCTAssertFalse(QuickSitePolicy.hidesPageSettings(width: 599))
        XCTAssertTrue(QuickSitePolicy.hidesPageSettings(width: 600))

        XCTAssertEqual(QuickSitePolicy.gridColumnCount(width: 390, height: 844), 4)
        XCTAssertEqual(QuickSitePolicy.gridColumnCount(width: 768, height: 1024), 5)
        XCTAssertEqual(QuickSitePolicy.gridColumnCount(width: 1024, height: 768), 6)

        XCTAssertEqual(QuickSitePolicy.tileSize(width: 390), 48)
        XCTAssertEqual(QuickSitePolicy.tileSize(width: 768), 62.4, accuracy: 0.001)
        XCTAssertEqual(QuickSitePolicy.tileCornerRadius(width: 390), 14)
        XCTAssertEqual(QuickSitePolicy.tileCornerRadius(width: 768), 18)
    }

    func testEditModeWiggleRespectsEditingStateAndReduceMotion() {
        XCTAssertEqual(
            QuickSitePolicy.wiggleAngle(index: 0, phase: 1.0, isEditing: false, reduceMotion: false),
            0
        )
        XCTAssertEqual(
            QuickSitePolicy.wiggleAngle(index: 0, phase: 1.0, isEditing: true, reduceMotion: true),
            0
        )
        let first = QuickSitePolicy.wiggleAngle(index: 0, phase: 1.0, isEditing: true, reduceMotion: false)
        let second = QuickSitePolicy.wiggleAngle(index: 1, phase: 1.0, isEditing: true, reduceMotion: false)
        XCTAssertNotEqual(first, 0)
        XCTAssertNotEqual(first, second)
    }
}
