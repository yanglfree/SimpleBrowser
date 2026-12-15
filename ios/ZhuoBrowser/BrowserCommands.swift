import SwiftUI

enum BrowserShortcutZoomPolicy {
    static func steppedZoomPercent(current: Int, deltaSteps: Int) -> Int {
        let levels = WebAppearancePolicy.supportedZoomPercents
        guard !levels.isEmpty else { return 100 }
        let clampedCurrent = WebAppearancePolicy.clampedZoomPercent(current)
        guard let index = levels.firstIndex(of: clampedCurrent) else { return 100 }
        let targetIndex = min(levels.count - 1, max(0, index + deltaSteps))
        return levels[targetIndex]
    }
}

struct BrowserCommandActions {
    let canReopenTab: Bool
    let canReload: Bool
    let canFind: Bool
    let canGoBack: Bool
    let canGoForward: Bool
    let canBookmark: Bool
    let canSaveArticle: Bool
    let canZoom: Bool
    let focusAddress: () -> Void
    let newTab: () -> Void
    let newPrivateTab: () -> Void
    let closeTab: () -> Void
    let reopenTab: () -> Void
    let nextTab: () -> Void
    let previousTab: () -> Void
    let reload: () -> Void
    let find: () -> Void
    let goBack: () -> Void
    let goForward: () -> Void
    let toggleBookmark: () -> Void
    let openHistory: () -> Void
    let openDownloads: () -> Void
    let saveArticle: () -> Void
    let zoomIn: () -> Void
    let zoomOut: () -> Void
    let zoomReset: () -> Void

    init(
        canReopenTab: Bool,
        canReload: Bool,
        canFind: Bool,
        focusAddress: @escaping () -> Void,
        newTab: @escaping () -> Void,
        closeTab: @escaping () -> Void,
        reopenTab: @escaping () -> Void,
        nextTab: @escaping () -> Void,
        previousTab: @escaping () -> Void,
        reload: @escaping () -> Void,
        find: @escaping () -> Void,
        canGoBack: Bool = false,
        canGoForward: Bool = false,
        canBookmark: Bool = false,
        canSaveArticle: Bool = false,
        canZoom: Bool = false,
        newPrivateTab: @escaping () -> Void = {},
        goBack: @escaping () -> Void = {},
        goForward: @escaping () -> Void = {},
        toggleBookmark: @escaping () -> Void = {},
        openHistory: @escaping () -> Void = {},
        openDownloads: @escaping () -> Void = {},
        saveArticle: @escaping () -> Void = {},
        zoomIn: @escaping () -> Void = {},
        zoomOut: @escaping () -> Void = {},
        zoomReset: @escaping () -> Void = {}
    ) {
        self.canReopenTab = canReopenTab
        self.canReload = canReload
        self.canFind = canFind
        self.canGoBack = canGoBack
        self.canGoForward = canGoForward
        self.canBookmark = canBookmark
        self.canSaveArticle = canSaveArticle
        self.canZoom = canZoom
        self.focusAddress = focusAddress
        self.newTab = newTab
        self.newPrivateTab = newPrivateTab
        self.closeTab = closeTab
        self.reopenTab = reopenTab
        self.nextTab = nextTab
        self.previousTab = previousTab
        self.reload = reload
        self.find = find
        self.goBack = goBack
        self.goForward = goForward
        self.toggleBookmark = toggleBookmark
        self.openHistory = openHistory
        self.openDownloads = openDownloads
        self.saveArticle = saveArticle
        self.zoomIn = zoomIn
        self.zoomOut = zoomOut
        self.zoomReset = zoomReset
    }

    @MainActor
    static func from(session: BrowserSession, focusAddress: @escaping () -> Void) -> BrowserCommandActions {
        let activeTab = session.activeTab
        let isBrowsing = activeTab.map { !URLPolicy.isHomeURL($0.url) } ?? false
        let isPrivate = activeTab?.isPrivate == true
        return BrowserCommandActions(
            canReopenTab: session.canReopenRecentlyClosedTab,
            canReload: isBrowsing,
            canFind: isBrowsing,
            focusAddress: focusAddress,
            newTab: { session.createTab(isPrivate: isPrivate) },
            closeTab: { session.closeTab(session.activeTabID) },
            reopenTab: { _ = session.reopenRecentlyClosedTab() },
            nextTab: { session.switchAdjacentTab(1) },
            previousTab: { session.switchAdjacentTab(-1) },
            reload: { session.reloadOrStop() },
            find: { session.beginFind() },
            canGoBack: activeTab?.canGoBack == true,
            canGoForward: activeTab?.canGoForward == true,
            canBookmark: isBrowsing,
            canSaveArticle: isBrowsing && !isPrivate,
            canZoom: isBrowsing,
            newPrivateTab: { session.createTab(isPrivate: true) },
            goBack: { session.goBack() },
            goForward: { session.goForward() },
            toggleBookmark: { session.toggleSaved() },
            openHistory: { session.openLibrary(.history) },
            openDownloads: { session.showsDownloads = true },
            saveArticle: { session.captureCurrentArticle() },
            zoomIn: {
                guard let url = session.activeTab?.url else { return }
                let next = BrowserShortcutZoomPolicy.steppedZoomPercent(
                    current: session.zoomPercent(for: url),
                    deltaSteps: 1
                )
                session.setCurrentSiteZoom(next)
            },
            zoomOut: {
                guard let url = session.activeTab?.url else { return }
                let next = BrowserShortcutZoomPolicy.steppedZoomPercent(
                    current: session.zoomPercent(for: url),
                    deltaSteps: -1
                )
                session.setCurrentSiteZoom(next)
            },
            zoomReset: {
                session.setCurrentSiteZoom(100)
            }
        )
    }
}

private struct BrowserCommandActionsKey: FocusedValueKey {
    typealias Value = BrowserCommandActions
}

extension FocusedValues {
    var browserCommandActions: BrowserCommandActions? {
        get { self[BrowserCommandActionsKey.self] }
        set { self[BrowserCommandActionsKey.self] = newValue }
    }
}

struct BrowserCommands: Commands {
    @FocusedValue(\.browserCommandActions) private var actions

    var body: some Commands {
        CommandMenu("浏览器") {
            Button("聚焦地址栏") { actions?.focusAddress() }
                .keyboardShortcut("l", modifiers: .command)
                .disabled(actions == nil)
            Button("新建标签页") { actions?.newTab() }
                .keyboardShortcut("t", modifiers: .command)
                .disabled(actions == nil)
            Button("新建无痕标签页") { actions?.newPrivateTab() }
                .keyboardShortcut("n", modifiers: [.command, .shift])
                .disabled(actions == nil)
            Button("关闭标签页") { actions?.closeTab() }
                .keyboardShortcut("w", modifiers: .command)
                .disabled(actions == nil)
            Button("恢复关闭的标签页") { actions?.reopenTab() }
                .keyboardShortcut("t", modifiers: [.command, .shift])
                .disabled(actions?.canReopenTab != true)
            Divider()
            Button("后退") { actions?.goBack() }
                .keyboardShortcut("[", modifiers: .command)
                .disabled(actions?.canGoBack != true)
            Button("前进") { actions?.goForward() }
                .keyboardShortcut("]", modifiers: .command)
                .disabled(actions?.canGoForward != true)
            Button("重新载入") { actions?.reload() }
                .keyboardShortcut("r", modifiers: .command)
                .disabled(actions?.canReload != true)
            Divider()
            Button("下一个标签页") { actions?.nextTab() }
                .keyboardShortcut(.tab, modifiers: .control)
                .disabled(actions == nil)
            Button("上一个标签页") { actions?.previousTab() }
                .keyboardShortcut(.tab, modifiers: [.control, .shift])
                .disabled(actions == nil)
            Divider()
            Button("在页面中查找") { actions?.find() }
                .keyboardShortcut("f", modifiers: .command)
                .disabled(actions?.canFind != true)
            Button("加入或取消书签") { actions?.toggleBookmark() }
                .keyboardShortcut("d", modifiers: .command)
                .disabled(actions?.canBookmark != true)
            Button("保存离线文章") { actions?.saveArticle() }
                .keyboardShortcut("s", modifiers: .command)
                .disabled(actions?.canSaveArticle != true)
            Button("历史记录") { actions?.openHistory() }
                .keyboardShortcut("y", modifiers: .command)
                .disabled(actions == nil)
            Button("下载管理") { actions?.openDownloads() }
                .keyboardShortcut("j", modifiers: .command)
                .disabled(actions == nil)
            Divider()
            Button("放大页面") { actions?.zoomIn() }
                .keyboardShortcut("=", modifiers: .command)
                .disabled(actions?.canZoom != true)
            Button("缩小页面") { actions?.zoomOut() }
                .keyboardShortcut("-", modifiers: .command)
                .disabled(actions?.canZoom != true)
            Button("实际大小") { actions?.zoomReset() }
                .keyboardShortcut("0", modifiers: .command)
                .disabled(actions?.canZoom != true)
        }
    }
}
