import SwiftUI

enum BrowserSidebarPanel: String, CaseIterable, Identifiable {
    case tabs
    case bookmarks
    case history
    case downloads
    case articles
    case blocking

    var id: String { rawValue }

    var title: String {
        switch self {
        case .tabs: return "标签页"
        case .bookmarks: return "书签"
        case .history: return "历史"
        case .downloads: return "下载"
        case .articles: return "文章"
        case .blocking: return "拦截"
        }
    }

    var symbol: String {
        switch self {
        case .tabs: return "square.on.square"
        case .bookmarks: return "bookmark"
        case .history: return "clock"
        case .downloads: return "arrow.down.circle"
        case .articles: return "doc.richtext"
        case .blocking: return "shield.lefthalf.filled"
        }
    }
}

struct BrowserWorkspaceSidebar: View {
    @EnvironmentObject private var session: BrowserSession
    @Binding var panel: BrowserSidebarPanel
    let onDismiss: () -> Void
    var onOpenBeside: (String) -> Void = { _ in }
    var onOpenWindow: (String) -> Void = { _ in }

    @State private var bookmarkQuery = ""
    @State private var historyQuery = ""
    @State private var selectedBookmarkFolderID: String? = nil
    @State private var editingSavedItem: SavedItem?
    @State private var historyHostDeletion: HistoryHostDeletionRequest?

    @MainActor
    private static var rememberedHistoryQueries: [ObjectIdentifier: String] = [:]

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 3) {
                ForEach(BrowserSidebarPanel.allCases) { item in
                    Button {
                        panel = item
                    } label: {
                        Image(systemName: item.symbol)
                            .font(.system(size: 15, weight: .medium))
                            .foregroundStyle(item == panel ? DesignTokens.accent : DesignTokens.textSecondary)
                            .frame(maxWidth: .infinity, minHeight: 36)
                            .background(item == panel ? DesignTokens.surfaceSubtle : Color.clear, in: RoundedRectangle(cornerRadius: 10))
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(item.title)
                    .accessibilityIdentifier("sidebar-\(item.rawValue)")
                }

                Button(action: onDismiss) {
                    Image(systemName: "xmark")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .frame(width: 34, height: 36)
                }
                .accessibilityLabel("关闭侧栏")
                .accessibilityIdentifier("sidebar-close")
            }
            .padding(10)

            Divider()

            panelContent
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(DesignTokens.pageBackground)
        .overlay(alignment: .leading) {
            Rectangle().fill(DesignTokens.border).frame(width: 1)
        }
        .sheet(item: $editingSavedItem) { item in
            SavedItemEditSheet(item: item)
                .environmentObject(session)
                .presentationDetents([.medium])
        }
        .alert(item: $historyHostDeletion) { request in
            historyHostDeletionAlert(for: request.host) {
                session.removeHistory(forHost: request.host)
            }
        }
        .onAppear {
            historyQuery = Self.rememberedHistoryQueries[ObjectIdentifier(session)] ?? ""
        }
        .onChange(of: historyQuery) { _, next in
            Self.rememberedHistoryQueries[ObjectIdentifier(session)] = next
        }
        .accessibilityIdentifier("browser-sidebar")
    }

    @ViewBuilder
    private var panelContent: some View {
        switch panel {
        case .tabs:
            tabsPanel
        case .bookmarks:
            bookmarksPanel
        case .history:
            historyPanel
        case .downloads:
            downloadsPanel
        case .articles:
            articlesPanel
        case .blocking:
            blockingPanel
        }
    }

    private var tabsPanel: some View {
        VStack(spacing: 0) {
            sidebarHeader("标签页", count: visibleTabs.count) {
                session.createTab(isPrivate: session.activeTab?.isPrivate == true)
            }
            List {
                ForEach(visibleTabs) { tab in
                    HStack(spacing: 10) {
                        Button {
                            session.selectTab(tab.id)
                        } label: {
                            HStack(spacing: 10) {
                                if let image = session.siteIcon(for: tab) {
                                    SiteIconThumbnail(image: image, size: 18, cornerRadius: 4)
                                } else {
                                    Image(systemName: tab.isPrivate ? "eyeglasses" : "globe")
                                        .foregroundStyle(tab.id == session.activeTabID ? DesignTokens.accent : DesignTokens.textSecondary)
                                }
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(tab.displayTitle).lineLimit(1)
                                    Text(URLPolicy.isHomeURL(tab.url) ? "起始页" : URLPolicy.displayHost(tab.url))
                                        .font(.caption)
                                        .foregroundStyle(DesignTokens.textSecondary)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 4)
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("sidebar-tab-\(tab.id)")
                        .contextMenu {
                            Button("在右侧打开", systemImage: "rectangle.split.2x1") {
                                onOpenBeside(tab.id)
                            }
                            .disabled(!session.canOpenTabBeside(tab.id))
                            Button("移到新窗口", systemImage: "macwindow.badge.plus") {
                                onOpenWindow(tab.id)
                            }
                        }
                        .accessibilityAction(named: "在右侧打开") {
                            if session.canOpenTabBeside(tab.id) { onOpenBeside(tab.id) }
                        }
                        .accessibilityAction(named: "移到新窗口") {
                            onOpenWindow(tab.id)
                        }

                        Button {
                            session.closeTab(tab.id)
                        } label: {
                            Image(systemName: "xmark").frame(width: 28, height: 28)
                        }
                        .buttonStyle(.borderless)
                        .accessibilityLabel("关闭 \(tab.displayTitle)")
                    }
                    .listRowBackground(tab.id == session.activeTabID ? DesignTokens.surfaceSubtle : Color.clear)
                }
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
        }
    }

    private var bookmarksPanel: some View {
        let baseItems = session.activeTab?.isPrivate == true ? [] : session.savedItems
        let items = LibraryPolicy.filteredSavedItems(
            baseItems,
            folderID: selectedBookmarkFolderID,
            query: bookmarkQuery
        )
        let emptyMessage = LibraryPolicy.bookmarkEmptyMessage(
            totalBookmarkCount: baseItems.count,
            folderID: selectedBookmarkFolderID,
            query: bookmarkQuery
        )
        return VStack(spacing: 0) {
            sidebarHeader("书签", count: baseItems.count)
            LibrarySearchBar(
                text: $bookmarkQuery,
                placeholder: "搜索书签标题或网址",
                identifier: "sidebar-bookmarks-search"
            )
            .padding(.horizontal, 12)
            .padding(.bottom, 8)

            if !baseItems.isEmpty && !session.bookmarkFolders.isEmpty {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        Button("全部") { selectedBookmarkFolderID = nil }
                            .buttonStyle(.borderedProminent)
                            .tint(selectedBookmarkFolderID == nil ? DesignTokens.accent : DesignTokens.surfaceSubtle)
                        ForEach(session.bookmarkFolders) { folder in
                            Button(folder.name) {
                                selectedBookmarkFolderID = selectedBookmarkFolderID == folder.id ? nil : folder.id
                            }
                            .buttonStyle(.bordered)
                            .tint(selectedBookmarkFolderID == folder.id ? DesignTokens.accent : DesignTokens.textSecondary)
                        }
                    }
                    .padding(.horizontal, 12)
                    .padding(.bottom, 8)
                }
            }

            if items.isEmpty {
                emptyState(emptyMessage, symbol: "bookmark")
            } else {
                List(items) { item in
                    LibraryBookmarkRow(
                        item: item,
                        identifier: "sidebar-bookmark-\(item.id)",
                        onOpen: { session.openInActiveTab(item.url) },
                        onEdit: { editingSavedItem = item },
                        onDelete: { session.removeSavedItem(item.id) }
                    )
                }
                .listStyle(.plain)
                .scrollContentBackground(.hidden)
            }
        }
    }

    private var historyPanel: some View {
        let entries = session.activeTab?.isPrivate == true ? [] : session.history
        let saved = session.activeTab?.isPrivate == true ? [] : session.savedItems
        return VStack(spacing: 0) {
            sidebarHeader("历史", count: entries.count)
            LibrarySearchBar(
                text: $historyQuery,
                placeholder: "搜索历史或书签",
                identifier: "sidebar-history-search"
            )
            .padding(.horizontal, 12)
            .padding(.bottom, 8)

            LibraryHistoryListView(
                history: entries,
                savedItems: saved,
                query: historyQuery,
                rowIDPrefix: "sidebar",
                onOpen: { url in
                    session.openInActiveTab(url)
                },
                onEditBookmark: { editingSavedItem = $0 },
                onRequestDeleteHost: { historyHostDeletion = HistoryHostDeletionRequest(host: $0) }
            )
        }
    }

    private var articlesPanel: some View {
        VStack(spacing: 0) {
            sidebarHeader("离线文章", count: session.articles.articles.count)
            if session.articles.articles.isEmpty {
                emptyState("还没有离线文章", symbol: "doc.richtext")
            } else {
                List(session.articles.articles.prefix(30)) { article in
                    Button {
                        session.openArticleLibrary(selecting: article.id)
                    } label: {
                        sidebarRow(
                            article.title.isEmpty ? URLPolicy.displayHost(article.sourceUrl) : article.title,
                            subtitle: URLPolicy.displayHost(article.sourceUrl),
                            symbol: "doc.richtext"
                        )
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("sidebar-article-\(article.id)")
                }
                .listStyle(.plain)
                .scrollContentBackground(.hidden)
            }

            Button("打开文章工作台") { session.openArticleLibrary() }
                .buttonStyle(.borderedProminent)
                .tint(DesignTokens.accent)
                .padding(14)
                .accessibilityIdentifier("sidebar-open-articles")
        }
    }

    private var blockingPanel: some View {
        let page = session.observedStatsForActiveTab()
        let cumulative = session.observedCumulativeStats()
        return VStack(alignment: .leading, spacing: 14) {
            Text(URLPolicy.displayHost(session.activeTab?.url ?? ""))
                .font(.subheadline)
                .foregroundStyle(DesignTokens.textSecondary)
            Text("\(page.total)")
                .font(.system(size: 48, weight: .medium, design: .rounded))
            Text("本页可观察清理")
                .foregroundStyle(DesignTokens.textSecondary)
            Divider()
            Text("\(cumulative.total)")
                .font(.system(size: 24, weight: .medium, design: .rounded))
            Text("全局累计可观察清理")
                .font(.caption)
                .foregroundStyle(DesignTokens.textSecondary)
                .accessibilityIdentifier("sidebar-block-cumulative-total")
            Divider()
            Button("查看详细控制") { session.showsBlockPanel = true }
                .buttonStyle(.borderedProminent)
                .tint(DesignTokens.accent)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .padding(24)
    }

    private var visibleTabs: [BrowserTab] {
        guard let isPrivate = session.activeTab?.isPrivate else { return session.tabs }
        return session.tabs.filter { $0.isPrivate == isPrivate }
    }

    private func sidebarHeader(_ title: String, count: Int, action: (() -> Void)? = nil) -> some View {
        HStack {
            Text(title).font(.headline)
            Spacer()
            Text("\(count)").font(.caption).foregroundStyle(DesignTokens.textSecondary)
            if let action {
                Button(action: action) { Image(systemName: "plus") }
                    .accessibilityLabel("新建标签页")
            }
        }
        .padding(.horizontal, 16)
        .frame(height: 48)
    }

    private func sidebarHeader(_ title: String, count: Int) -> some View {
        sidebarHeader(title, count: count, action: nil)
    }

    private func sidebarRow(_ title: String, subtitle: String, symbol: String) -> some View {
        HStack(spacing: 10) {
            Image(systemName: symbol).foregroundStyle(DesignTokens.textSecondary)
            VStack(alignment: .leading, spacing: 3) {
                Text(title).lineLimit(1)
                Text(subtitle).font(.caption).foregroundStyle(DesignTokens.textSecondary).lineLimit(1)
            }
        }
        .contentShape(Rectangle())
    }

    private var downloadsPanel: some View {
        VStack(spacing: 0) {
            sidebarHeader("下载", count: session.downloads.tasks.count)
            DownloadListContent()
        }
        .accessibilityIdentifier("sidebar-downloads-panel")
    }

    private func emptyState(_ title: String, symbol: String) -> some View {
        ContentUnavailableView(title, systemImage: symbol)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
