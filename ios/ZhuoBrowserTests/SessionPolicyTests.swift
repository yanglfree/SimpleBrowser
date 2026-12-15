import XCTest
@testable import ZhuoBrowser

final class SessionPolicyTests: XCTestCase {
    func testRecentTabsKeepActiveFirstWithinItsPrivacyMode() {
        var privateTab = makeTab(id: "private", visitedAt: 100)
        privateTab.isPrivate = true
        let tabs = [
            makeTab(id: "old", visitedAt: 10),
            makeTab(id: "active", visitedAt: 20),
            privateTab,
            makeTab(id: "recent", visitedAt: 90)
        ]

        XCTAssertEqual(
            SessionPolicy.recentTabs(tabs, activeTabID: "active").map(\.id),
            ["active", "recent", "old"]
        )
    }

    func testRecentTabsRespectLimitAndMissingActiveTab() {
        let tabs = (0..<8).map { makeTab(id: "tab-\($0)", visitedAt: TimeInterval($0)) }

        XCTAssertEqual(
            SessionPolicy.recentTabs(tabs, activeTabID: "tab-0", limit: 3).map(\.id),
            ["tab-0", "tab-7", "tab-6"]
        )
        XCTAssertTrue(SessionPolicy.recentTabs(tabs, activeTabID: "missing").isEmpty)
        XCTAssertTrue(SessionPolicy.recentTabs(tabs, activeTabID: "tab-0", limit: 0).isEmpty)
    }

    func testLiveTabsUseActiveThenMostRecentNonHomeTabs() {
        let tabs = [
            makeTab(id: "old", url: "https://old.example", visitedAt: 10),
            makeTab(id: "home", url: URLPolicy.homeURL, visitedAt: 50),
            makeTab(id: "recent", url: "https://recent.example", visitedAt: 40),
            makeTab(id: "active", url: "https://active.example", visitedAt: 20)
        ]

        XCTAssertEqual(
            SessionPolicy.liveTabIDs(tabs: tabs, activeTabID: "active", limit: 3),
            ["active", "recent", "old"]
        )
    }

    func testLiveTabsKeepBothRequiredSplitPanes() {
        let tabs = [
            makeTab(id: "primary", visitedAt: 1),
            makeTab(id: "secondary", visitedAt: 2),
            makeTab(id: "active", visitedAt: 3)
        ]

        XCTAssertEqual(
            SessionPolicy.liveTabIDs(
                tabs: tabs,
                activeTabID: "active",
                limit: 1,
                requiredTabIDs: ["primary", "secondary"]
            ),
            ["primary", "secondary", "active"]
        )
    }

    func testMemoryPressureLimitKeepsOnlyActiveWebTabWithoutSplit() {
        let tabs = [
            makeTab(id: "old", visitedAt: 1),
            makeTab(id: "recent", visitedAt: 3),
            makeTab(id: "active", visitedAt: 2)
        ]

        XCTAssertEqual(
            SessionPolicy.liveTabIDs(tabs: tabs, activeTabID: "active", limit: 1),
            ["active"]
        )
    }

    func testExpiredTabsArePartitionedByConfiguredAge() {
        let now: TimeInterval = 1_000_000
        let tabs = [
            makeTab(id: "fresh", visitedAt: now - 60),
            makeTab(id: "expired", visitedAt: now - (8 * 24 * 60 * 60))
        ]

        let partition = SessionPolicy.partitionExpiredTabs(tabs, expiry: .sevenDays, now: now)

        XCTAssertEqual(partition.active.map(\.id), ["fresh"])
        XCTAssertEqual(partition.expired.map(\.id), ["expired"])
        XCTAssertEqual(SessionPolicy.partitionExpiredTabs(tabs, expiry: .never, now: now).active.count, 2)
    }

    func testSoftLimitCleanupPrefersStaleHomeAndLoadingTabs() {
        var tabs = (0..<12).map { index in
            makeTab(id: "tab-\(index)", visitedAt: TimeInterval(index + 1))
        }
        tabs[4].url = URLPolicy.homeURL
        tabs[7].isLoading = true

        let ids = SessionPolicy.softLimitCleanupCandidates(tabs: tabs, activeTabID: "tab-0", limit: 12)

        XCTAssertEqual(ids, ["tab-4"])
        XCTAssertFalse(ids.contains("tab-0"))
    }

    func testClosingActiveTabSelectsItsNextNeighbour() {
        let tabs = [makeTab(id: "a"), makeTab(id: "b"), makeTab(id: "c")]

        XCTAssertEqual(SessionPolicy.selectedTabAfterClosing(tabs, closing: "b"), "c")
        XCTAssertEqual(SessionPolicy.selectedTabAfterClosing(tabs, closing: "c"), "b")
    }

    func testCloseOthersStaysInsidePrivacyGroup() {
        let normalA = makeTab(id: "normal-a")
        let normalB = makeTab(id: "normal-b")
        var privateA = makeTab(id: "private-a")
        privateA.isPrivate = true
        var privateB = makeTab(id: "private-b")
        privateB.isPrivate = true
        let tabs = [normalA, normalB, privateA, privateB]

        XCTAssertEqual(SessionPolicy.otherTabIDs(in: tabs, keeping: "normal-a"), ["normal-b"])
        XCTAssertEqual(SessionPolicy.otherTabIDs(in: tabs, keeping: "private-a"), ["private-b"])
        XCTAssertEqual(SessionPolicy.otherTabIDs(in: tabs, keeping: "missing"), [])
    }

    func testAdjacentTabSelectionWrapsInBothDirections() {
        let tabs = [makeTab(id: "a"), makeTab(id: "b"), makeTab(id: "c")]

        XCTAssertEqual(SessionPolicy.adjacentTabID(tabs, activeTabID: "c", direction: 1), "a")
        XCTAssertEqual(SessionPolicy.adjacentTabID(tabs, activeTabID: "a", direction: -1), "c")
    }

    func testSwipeNavigationIsBoundedAndCreatesTabOnFinalTab() {
        let tabs = [makeTab(id: "a"), makeTab(id: "b"), makeTab(id: "c")]

        // Backward from first tab stays put
        XCTAssertNil(SessionPolicy.swipeTargetTabID(tabs, activeTabID: "a", direction: -1))
        // Backward from middle tab goes to previous
        XCTAssertEqual(SessionPolicy.swipeTargetTabID(tabs, activeTabID: "b", direction: -1), "a")
        // Forward from first tab goes to next
        XCTAssertEqual(SessionPolicy.swipeTargetTabID(tabs, activeTabID: "a", direction: 1), "b")
        // Forward from last tab stays put (no next tab, triggers canCreateTabOnSwipe)
        XCTAssertNil(SessionPolicy.swipeTargetTabID(tabs, activeTabID: "c", direction: 1))
        XCTAssertTrue(SessionPolicy.canCreateTabOnSwipe(tabs, activeTabID: "c", direction: 1))
        XCTAssertFalse(SessionPolicy.canCreateTabOnSwipe(tabs, activeTabID: "a", direction: 1))
        XCTAssertFalse(SessionPolicy.canCreateTabOnSwipe(tabs, activeTabID: "c", direction: -1))

        // Single-tab session
        let singleTab = [makeTab(id: "only")]
        XCTAssertNil(SessionPolicy.swipeTargetTabID(singleTab, activeTabID: "only", direction: 1))
        XCTAssertNil(SessionPolicy.swipeTargetTabID(singleTab, activeTabID: "only", direction: -1))
        XCTAssertTrue(SessionPolicy.canCreateTabOnSwipe(singleTab, activeTabID: "only", direction: 1))
        XCTAssertFalse(SessionPolicy.canCreateTabOnSwipe(singleTab, activeTabID: "only", direction: -1))
    }

    func testReorderingStaysInsidePinAndPrivacyGroups() {
        var pinnedA = makeTab(id: "pinned-a")
        pinnedA.isPinned = true
        var pinnedB = makeTab(id: "pinned-b")
        pinnedB.isPinned = true
        let normalA = makeTab(id: "normal-a")
        let normalB = makeTab(id: "normal-b")
        var privateTab = makeTab(id: "private")
        privateTab.isPrivate = true
        let tabs = [pinnedA, pinnedB, normalA, normalB, privateTab]

        XCTAssertEqual(
            SessionPolicy.reorderedTabs(tabs, moving: "pinned-a", direction: 1)?.map(\.id),
            ["pinned-b", "pinned-a", "normal-a", "normal-b", "private"]
        )
        XCTAssertNil(SessionPolicy.reorderedTabs(tabs, moving: "pinned-b", direction: 1))
        XCTAssertEqual(
            SessionPolicy.reorderedTabs(tabs, moving: "normal-a", targetID: "private")?.map(\.id),
            ["pinned-a", "pinned-b", "normal-b", "normal-a", "private"]
        )
        XCTAssertNil(SessionPolicy.reorderedTabs(tabs, moving: "normal-b", targetID: "private"))
    }

    func testLegacyTabDecodesNavigationAndPinDefaults() throws {
        let data = #"{"id":"old","url":"https://example.com","title":"Example","isPrivate":false,"isLoading":false,"progress":0,"canGoBack":true,"lastVisitedAt":1,"isReader":false,"isDesktop":false}"#.data(using: .utf8)!

        let tab = try JSONDecoder().decode(BrowserTab.self, from: data)

        XCTAssertFalse(tab.canGoForward)
        XCTAssertFalse(tab.isPinned)
        XCTAssertEqual(tab.scrollY, 0)
        XCTAssertEqual(tab.readerScrollY, 0)
        XCTAssertEqual(tab.scrollSavedAt, 0)
        XCTAssertEqual(tab.readerScrollSavedAt, 0)
        XCTAssertEqual(tab.formDraft, "")
        XCTAssertEqual(tab.loadError, .none)
    }

    func testTabPageStateRoundTrips() throws {
        var tab = makeTab(id: "stateful")
        tab.scrollY = 320
        tab.readerScrollY = 640
        tab.scrollSavedAt = 1_000
        tab.readerScrollSavedAt = 2_000
        tab.formDraft = #"[{"key":"note","value":"draft"}]"#
        tab.loadError = .timeout

        let decoded = try JSONDecoder().decode(BrowserTab.self, from: JSONEncoder().encode(tab))

        XCTAssertEqual(decoded, tab)
    }

    func testWindowRequestCarriesAValidatedTabSnapshot() throws {
        var tab = makeTab(id: "window-tab", url: "https://example.com/article")
        tab.scrollY = 240
        tab.formDraft = #"[{"key":"note","value":"draft"}]"#

        let request = try XCTUnwrap(BrowserWindowRequest(sourceSessionID: "source", tab: tab))

        XCTAssertEqual(request.sourceSessionID, "source")
        XCTAssertEqual(request.sourceTabID, tab.id)
        XCTAssertEqual(request.tab, tab)
    }

    func testLiveTabsRetainsPopupOpenerEvenWhenLimitIsOne() {
        let tabs = [
            makeTab(id: "opener", url: "https://opener.example", visitedAt: 1),
            makeTab(id: "popup", url: "https://popup.example", visitedAt: 2),
            makeTab(id: "other", url: "https://other.example", visitedAt: 3)
        ]

        let keepingOpener = SessionPolicy.liveTabIDs(
            tabs: tabs,
            activeTabID: "popup",
            limit: 1,
            popupOpeners: ["popup": "opener"]
        )
        XCTAssertEqual(keepingOpener, ["popup", "opener"])

        let switchedAway = SessionPolicy.liveTabIDs(
            tabs: tabs,
            activeTabID: "other",
            limit: 1,
            popupOpeners: ["popup": "opener"]
        )
        XCTAssertEqual(switchedAway, ["other"])
    }

    @MainActor
    func testOpenInActiveTabHomeCleansUpControllerPromptsAndResetsState() throws {
        let session = try makeTestSession()
        session.openInActiveTab("https://example.com/article")
        let tabID = session.activeTabID
        XCTAssertNotNil(session.controller(for: tabID))

        var jsCancelled = false
        var authCancelled = false
        session.presentJsDialog(PendingJsDialog(tabID: tabID, titleHost: "example.com", message: "hi") {
            jsCancelled = true
        })
        session.presentHttpAuth(PendingHttpAuth(tabID: tabID, host: "example.com", realm: "r", isRetry: false) { disposition, _ in
            if disposition == .cancelAuthenticationChallenge {
                authCancelled = true
            }
        })
        session.update(tabID: tabID) { tab in
            tab.isLoading = true
            tab.progress = 0.6
            tab.canGoBack = true
            tab.canGoForward = true
            tab.securityState = .secure
        }

        session.openInActiveTab(URLPolicy.homeURL)

        let active = try XCTUnwrap(session.activeTab)
        XCTAssertNil(session.controller(for: tabID))
        XCTAssertEqual(active.url, URLPolicy.homeURL)
        XCTAssertFalse(active.isLoading)
        XCTAssertEqual(active.progress, 0)
        XCTAssertFalse(active.canGoBack)
        XCTAssertFalse(active.canGoForward)
        XCTAssertEqual(active.securityState, .unknown)
        XCTAssertEqual(active.title, "新标签页")
        XCTAssertTrue(jsCancelled)
        XCTAssertTrue(authCancelled)
        XCTAssertNil(session.activeJsDialog)
        XCTAssertNil(session.activeHttpAuth)
    }

    @MainActor
    func testTabControllerGoBackReturnsToHomeWhenNoHistory() throws {
        let session = try makeTestSession()
        session.openInActiveTab("https://example.com/page")
        let tabID = session.activeTabID
        let controller = try XCTUnwrap(session.controller(for: tabID))

        controller.goBack()

        XCTAssertNil(session.controller(for: tabID))
        XCTAssertEqual(session.activeTab?.url, URLPolicy.homeURL)
        XCTAssertFalse(session.activeTab?.isLoading == true)
        XCTAssertEqual(session.activeTab?.title, "新标签页")
    }

    @MainActor
    func testOpenInActiveTabCancelsPendingPrompts() throws {
        let session = try makeTestSession()
        let tabID = session.activeTabID
        var jsCancelled = false
        session.presentJsDialog(PendingJsDialog(tabID: tabID, titleHost: "example.com", message: "wait") {
            jsCancelled = true
        })

        session.openInActiveTab("https://example.org")

        XCTAssertTrue(jsCancelled)
        XCTAssertNil(session.activeJsDialog)
    }

    @MainActor
    func testReopenAndRestoreExpiredTabsRecomputeIsDesktopFromSiteControl() throws {
        let session = try makeTestSession()
        session.settings.siteControls = [
            SiteControl(host: "desktop.example", desktopUserAgent: .enabled)
        ]
        var closed = makeTab(id: "closed", url: "https://desktop.example/news")
        closed.isDesktop = false
        session.recentlyClosedTabs = [closed]

        XCTAssertTrue(session.reopenRecentlyClosedTab())
        XCTAssertEqual(session.activeTab?.isDesktop, true)

        var expired = makeTab(id: "expired", url: "https://desktop.example/old")
        expired.isDesktop = false
        session.archivedTabs = [expired]
        session.restoreExpiredTabs()
        XCTAssertEqual(session.tabs.last?.isDesktop, true)
    }

    @MainActor
    func testCleanupSoftLimitTabsRecordsRecentlyClosedAndRepairsSplitPane() throws {
        let session = try makeTestSession()
        session.settings.tabSoftLimit = 8
        for index in 0..<10 {
            var tab = makeTab(id: "t-\(index)", url: "https://example.com/\(index)", visitedAt: TimeInterval(index + 1))
            tab.title = "Tab \(index)"
            session.tabs.append(tab)
        }
        session.activeTabID = "t-9"
        session.paneState.beginSplit(primaryTabID: "t-9", secondaryTabID: "t-0")

        session.cleanupSoftLimitTabs()

        XCTAssertFalse(session.isSplitActive)
        XCTAssertFalse(session.recentlyClosedTabs.isEmpty)
        XCTAssertEqual(session.paneState.primaryTabID, "t-9")
    }

    @MainActor
    func testSetCurrentSiteControlSkipsUserAgentReloadWhenDesktopUnchanged() throws {
        let session = try makeTestSession()
        session.openInActiveTab("https://example.com/article")
        session.update(tabID: session.activeTabID) { $0.isReader = true }

        session.setCurrentSiteControl(SiteControl(host: "example.com", darkMode: .enabled))

        // applyUserAgentOnce sets isReader = false; keeping isReader = true confirms UA reload was skipped.
        XCTAssertEqual(session.activeTab?.isReader, true)
    }

    func testObservedProgressClampingAndUrlSyncHelpers() {
        XCTAssertEqual(TabController.clampedProgress(-0.5), 0)
        XCTAssertEqual(TabController.clampedProgress(1.5), 1)
        XCTAssertEqual(TabController.clampedProgress(.nan), 0)
        XCTAssertFalse(TabController.shouldApplyObservedProgress(0.4, isLoading: false))
        XCTAssertTrue(TabController.shouldApplyObservedProgress(0.4, isLoading: true))

        XCTAssertFalse(TabController.shouldSyncObservedURL("", currentTabURL: "https://example.com"))
        XCTAssertFalse(TabController.shouldSyncObservedURL("about:blank", currentTabURL: "https://example.com"))
        XCTAssertFalse(TabController.shouldSyncObservedURL(URLPolicy.homeURL, currentTabURL: "https://example.com"))
        XCTAssertFalse(TabController.shouldSyncObservedURL("https://example.com/a", currentTabURL: URLPolicy.homeURL))
        XCTAssertTrue(TabController.shouldSyncObservedURL("https://example.com/a#section", currentTabURL: "https://example.com/a"))
    }

    @MainActor
    func testConsentAndOnboardingGateForConsentedServices() throws {
        let session = try makeTestSession()
        XCTAssertFalse(session.canActivateConsentedServices)

        session.acceptPrivacyConsent()
        XCTAssertFalse(session.canActivateConsentedServices)

        session.finishOnboarding()
        XCTAssertTrue(session.settings.onboardingCompleted)
        XCTAssertTrue(session.canActivateConsentedServices)
    }

    func testArticleImportFailureClassification() {
        XCTAssertEqual(
            ArticleImportFailurePolicy.classify(ArticleImportLoadError.timedOut),
            .loadFailed
        )
        XCTAssertEqual(
            ArticleImportFailurePolicy.classify(ArticleImportLoadError.processTerminated),
            .loadFailed
        )
        XCTAssertEqual(
            ArticleImportFailurePolicy.classify(ArticleCaptureError.unreadable),
            .captureInvalid
        )
    }

    @MainActor
    func testEffectiveSiteControlAndIsCapturingArticleDefaults() throws {
        let session = try makeTestSession()
        XCTAssertFalse(session.isCapturingArticle)
        XCTAssertTrue(session.effectiveSiteControl(for: "https://example.com").trackerBlockingEnabled)

        session.setBlockTrackers(false)
        XCTAssertFalse(session.effectiveSiteControl(for: "https://example.com").trackerBlockingEnabled)
        XCTAssertFalse(session.adsBlockEnabled(for: "https://example.com"))
    }

    @MainActor
    private func makeTestSession() throws -> BrowserSession {
        let defaults = try XCTUnwrap(UserDefaults(suiteName: UUID().uuidString))
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
        return BrowserSession(
            persistence: BrowserPersistenceStore(directoryURL: directory, defaults: defaults)
        )
    }

    private func makeTab(
        id: String,
        url: String = "https://example.com",
        visitedAt: TimeInterval = 1
    ) -> BrowserTab {
        BrowserTab(
            id: id,
            url: url,
            title: id,
            isPrivate: false,
            isLoading: false,
            progress: 0,
            canGoBack: false,
            lastVisitedAt: visitedAt,
            isReader: false,
            isDesktop: false
        )
    }
}
