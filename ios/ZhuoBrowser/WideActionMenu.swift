import SwiftUI

private struct WideMenuActionItem: Identifiable {
    let id: String
    let title: String
    let symbol: String
    let telemetryKey: String
    let isActive: Bool
    let isDisabled: Bool
    let accessibilityID: String
    let action: () -> Void
}

/// Anchored, non-dimming action menu for medium/expanded/desktop layouts (`width >= 600`).
struct WideActionMenu: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var environmentDismiss
    var onDismiss: (() -> Void)? = nil

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            header
            actionGrid(pageActions)
            Divider()
                .overlay(DesignTokens.border)
            actionGrid(browserActions)
            if isBrowsing {
                blockingSummaryRow
            }
        }
        .padding(14)
        .frame(width: 440)
        .background(
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .fill(DesignTokens.surfacePanel)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .stroke(DesignTokens.border, lineWidth: 1)
        )
        .shadow(color: Color.black.opacity(0.14), radius: 18, y: 6)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("wide-action-menu")
    }

    private var header: some View {
        HStack {
            Text("页面工具")
                .font(.system(size: 16, weight: .medium))
                .foregroundStyle(DesignTokens.textPrimary)
            Spacer()
            Button {
                closeMenu()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .frame(width: 32, height: 32)
                    .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 9, style: .continuous))
            }
            .buttonStyle(.plain)
            .accessibilityLabel("关闭")
            .accessibilityIdentifier("wide-action-menu-close")
        }
        .padding(.horizontal, 4)
    }

    private func actionGrid(_ items: [WideMenuActionItem]) -> some View {
        let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 2)
        return LazyVGrid(columns: columns, spacing: 4) {
            ForEach(items) { item in
                Button {
                    session.recordActionUsage(item.telemetryKey)
                    closeMenu()
                    DispatchQueue.main.async(execute: item.action)
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: item.symbol)
                            .font(.system(size: 15, weight: .medium))
                            .foregroundStyle(item.isActive ? DesignTokens.accentStrong : DesignTokens.textSecondary)
                            .frame(width: 30, height: 30)
                            .background(
                                item.isActive ? DesignTokens.surfaceSubtle : Color.clear,
                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                            )
                        Text(item.title)
                            .font(.system(size: 13.5, weight: item.isActive ? .medium : .regular))
                            .foregroundStyle(item.isActive ? DesignTokens.accentStrong : DesignTokens.textPrimary)
                            .lineLimit(1)
                        Spacer(minLength: 4)
                    }
                    .padding(.horizontal, 8)
                    .frame(height: 44)
                    .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(item.isDisabled)
                .opacity(item.isDisabled ? 0.42 : 1)
                .accessibilityIdentifier(item.accessibilityID)
            }
        }
    }

    private var blockingSummaryRow: some View {
        let tabTotal = session.tabBlockStats[session.activeTabID]?.total ?? 0
        let cumulative = session.observedCumulativeStats().total
        return Button {
            session.recordActionUsage("blocking")
            closeMenu()
            DispatchQueue.main.async {
                session.showsBlockPanel = true
            }
        } label: {
            HStack(spacing: 10) {
                Image(systemName: "shield.lefthook.filled")
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(DesignTokens.accent)
                Text("本页清理 \(tabTotal) 次 · 累计 \(cumulative) 次")
                    .font(.system(size: 13))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
                Spacer()
                Image(systemName: "chevron.right")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            .padding(.horizontal, 12)
            .frame(height: 42)
            .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("wide-action-menu-blocking")
    }

    private var pageActions: [WideMenuActionItem] {
        [
            WideMenuActionItem(
                id: "bookmark",
                title: session.isCurrentPageSaved() ? "已加书签" : "加入书签",
                symbol: session.isCurrentPageSaved() ? "star.fill" : "star",
                telemetryKey: "bookmark",
                isActive: session.isCurrentPageSaved(),
                isDisabled: !isBrowsing,
                accessibilityID: "page-toggle-bookmark",
                action: { session.toggleSaved() }
            ),
            WideMenuActionItem(
                id: "home",
                title: "首页",
                symbol: "house",
                telemetryKey: "home",
                isActive: context.isHome,
                isDisabled: context.isHome,
                accessibilityID: "page-go-home",
                action: { session.openInActiveTab(URLPolicy.homeURL) }
            ),
            WideMenuActionItem(
                id: "private",
                title: "无痕标签",
                symbol: "eye.slash",
                telemetryKey: "private_tab",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-new-private-tab",
                action: { session.createTab(isPrivate: true) }
            ),
            WideMenuActionItem(
                id: "desktop",
                title: context.isDesktop ? "移动版" : "桌面版",
                symbol: context.isDesktop ? "iphone" : "desktopcomputer",
                telemetryKey: "desktop",
                isActive: context.isDesktop,
                isDisabled: context.isHome,
                accessibilityID: "page-toggle-desktop",
                action: { session.applyUserAgentOnce(context.isDesktop ? .mobile : .desktop) }
            ),
            WideMenuActionItem(
                id: "find",
                title: "页内查找",
                symbol: "magnifyingglass",
                telemetryKey: "find",
                isActive: false,
                isDisabled: !isBrowsing,
                accessibilityID: "page-find",
                action: { session.beginFind() }
            ),
            WideMenuActionItem(
                id: "reader",
                title: session.activeTab?.isReader == true ? "退出阅读" : "阅读模式",
                symbol: "doc.plaintext",
                telemetryKey: "reader",
                isActive: session.activeTab?.isReader == true,
                isDisabled: !isBrowsing,
                accessibilityID: "page-toggle-reader",
                action: { session.toggleReader() }
            ),
            WideMenuActionItem(
                id: "read_later",
                title: session.isCurrentPageSavedForLater() ? "已稍后读" : "稍后阅读",
                symbol: session.isCurrentPageSavedForLater() ? "bookmark.fill" : "bookmark",
                telemetryKey: "read_later",
                isActive: session.isCurrentPageSavedForLater(),
                isDisabled: !isBrowsing || isPrivate,
                accessibilityID: "page-read-later",
                action: { session.saveCurrentPageForLater() }
            ),
            WideMenuActionItem(
                id: "article_save",
                title: isSavingArticle ? "保存中…" : "离线保存",
                symbol: "arrow.down.doc",
                telemetryKey: "article_save",
                isActive: false,
                isDisabled: !isBrowsing || isPrivate || isSavingArticle,
                accessibilityID: "page-save-article",
                action: { session.captureCurrentArticle() }
            ),
            WideMenuActionItem(
                id: "page_settings",
                title: "网页显示",
                symbol: "textformat.size",
                telemetryKey: "page_settings",
                isActive: false,
                isDisabled: !isBrowsing,
                accessibilityID: "page-display-settings",
                action: { session.showsPageSettings = true }
            ),
            WideMenuActionItem(
                id: "long_screenshot",
                title: session.isGeneratingScreenshot ? "生成中…" : "页面长截图",
                symbol: "camera.viewfinder",
                telemetryKey: "long_screenshot",
                isActive: false,
                isDisabled: !isBrowsing || session.isGeneratingScreenshot,
                accessibilityID: "page-share-screenshot",
                action: { Task { await session.shareCurrentScreenshot() } }
            )
        ]
    }

    private var browserActions: [WideMenuActionItem] {
        [
            WideMenuActionItem(
                id: "bookmarks",
                title: "书签",
                symbol: "books.vertical",
                telemetryKey: "library",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-library",
                action: { session.openLibrary(.bookmarks) }
            ),
            WideMenuActionItem(
                id: "history",
                title: "历史",
                symbol: "clock",
                telemetryKey: "history",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-history",
                action: { session.openLibrary(.history) }
            ),
            WideMenuActionItem(
                id: "downloads",
                title: "下载管理",
                symbol: "arrow.down.circle",
                telemetryKey: "downloads",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-downloads",
                action: { session.showsDownloads = true }
            ),
            WideMenuActionItem(
                id: "recent_tabs",
                title: "最近标签",
                symbol: "square.stack",
                telemetryKey: "recent_tabs",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-recent-tabs",
                action: { session.showsRecentTabs = true }
            ),
            WideMenuActionItem(
                id: "article_library",
                title: "文章库",
                symbol: "tray.full",
                telemetryKey: "article_library",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-article-library",
                action: { session.openArticleLibrary() }
            ),
            WideMenuActionItem(
                id: "settings",
                title: "设置",
                symbol: "gearshape",
                telemetryKey: "settings",
                isActive: false,
                isDisabled: false,
                accessibilityID: "page-settings",
                action: { session.openSettings() }
            ),
            WideMenuActionItem(
                id: "share",
                title: "分享",
                symbol: "square.and.arrow.up",
                telemetryKey: "share",
                isActive: false,
                isDisabled: !isBrowsing,
                accessibilityID: "page-share",
                action: { session.shareCurrentPage() }
            ),
            WideMenuActionItem(
                id: "security",
                title: "网站安全",
                symbol: "lock.shield",
                telemetryKey: "security",
                isActive: false,
                isDisabled: !isBrowsing,
                accessibilityID: "page-security",
                action: { session.openSecurityPanel() }
            )
        ]
    }

    private func closeMenu() {
        if let onDismiss {
            onDismiss()
        } else {
            environmentDismiss()
        }
    }

    private var context: PageActionContext {
        PageActionContext(
            url: session.activeTab?.url ?? URLPolicy.homeURL,
            isPrivate: session.activeTab?.isPrivate == true,
            isDesktop: session.activeTab?.isDesktop == true
        )
    }

    private var isBrowsing: Bool { context.isBrowsing }
    private var isPrivate: Bool { context.isPrivate }
    private var isSavingArticle: Bool {
        session.activeTab.map { session.articles.capturingURLs.contains($0.url) } ?? false
    }
}
