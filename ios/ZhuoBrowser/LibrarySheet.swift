import SwiftUI

enum LibraryTab: String, CaseIterable, Identifiable {
    case bookmarks = "书签"
    case history = "历史"

    var id: String { rawValue }
}

struct HistoryHostDeletionRequest: Identifiable {
    let host: String

    var id: String { host }
}

struct LibrarySheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @ObservedObject private var account = AccountService.shared
    @State private var query = ""
    @State private var selectedFolderID: String? = nil
    @State private var editingSavedItem: SavedItem?
    @State private var historyHostDeletion: HistoryHostDeletionRequest?

    var body: some View {
        HarmonySheetScaffold(
            title: "书签与历史",
            showsBottomDivider: false,
            closeAccessibilityIdentifier: "library-done",
            closeAccessibilityLabel: "完成",
            onClose: { dismiss() }
        ) {
            Text("\(session.libraryTab == .bookmarks ? session.savedItems.count : session.history.count)")
                .font(.system(size: 14))
                .monospacedDigit()
                .foregroundStyle(DesignTokens.textSecondary)
        } content: {
            VStack(spacing: 0) {
                VStack(spacing: 10) {
                    HarmonySegmentedControl(
                        selection: $session.libraryTab,
                        options: LibraryTab.allCases.map {
                            HarmonySegmentedOption(value: $0, title: $0.rawValue)
                        },
                        height: 42
                    )
                    .accessibilityIdentifier("library-tab")

                    HarmonySearchField(
                        text: $query,
                        placeholder: "搜索标题或网址",
                        identifier: "library-search-input",
                        height: 42,
                        cornerRadius: 12
                    )
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 12)

                HarmonyRowDivider()

                if session.libraryTab == .bookmarks {
                    bookmarkList
                } else {
                    LibraryHistoryListView(
                        history: session.history,
                        savedItems: session.savedItems,
                        query: query,
                        rowIDPrefix: "",
                        onOpen: open,
                        onEditBookmark: { editingSavedItem = $0 },
                        onRequestDeleteHost: { historyHostDeletion = HistoryHostDeletionRequest(host: $0) }
                    )
                }
            }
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
        .onChange(of: session.libraryTab) { _, _ in
            query = ""
        }
        .accessibilityIdentifier("library-sheet")
    }

    @ViewBuilder
    private var bookmarkList: some View {
        let items = LibraryPolicy.filteredSavedItems(
            session.savedItems,
            folderID: selectedFolderID,
            query: query
        )
        let emptyMessage = LibraryPolicy.bookmarkEmptyMessage(
            totalBookmarkCount: session.savedItems.count,
            folderID: selectedFolderID,
            query: query
        )
        let showsRemoteTabs = !account.remoteDeviceTabs.isEmpty && query.isEmpty
        if items.isEmpty && !showsRemoteTabs && session.bookmarkFolders.isEmpty {
            HarmonyEmptyState(title: emptyMessage, systemImage: "bookmark")
        } else {
            List {
                if !session.bookmarkFolders.isEmpty {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            HarmonyCapsuleButton(
                                title: "全部",
                                isActive: selectedFolderID == nil
                            ) {
                                selectedFolderID = nil
                            }

                            ForEach(session.bookmarkFolders) { folder in
                                HarmonyCapsuleButton(
                                    title: folder.name,
                                    isActive: selectedFolderID == folder.id
                                ) {
                                    selectedFolderID = selectedFolderID == folder.id ? nil : folder.id
                                }
                            }
                        }
                        .padding(.vertical, 10)
                    }
                    .listRowSeparator(.hidden)
                    .listRowBackground(DesignTokens.pageBackground)
                    .listRowInsets(EdgeInsets(top: 0, leading: 20, bottom: 0, trailing: 20))
                }

                if items.isEmpty {
                    HarmonyEmptyState(
                        title: emptyMessage,
                        systemImage: "bookmark",
                        topPadding: 36
                    )
                    .frame(maxWidth: .infinity, minHeight: 220)
                    .listRowSeparator(.hidden)
                    .listRowBackground(DesignTokens.pageBackground)
                    .accessibilityIdentifier("library-bookmarks-empty")
                } else {
                    ForEach(items) { item in
                        LibraryBookmarkRow(
                            item: item,
                            identifier: "bookmark-row-\(item.id)",
                            onOpen: { open(item.url) },
                            onEdit: { editingSavedItem = item },
                            onDelete: { session.removeSavedItem(item.id) }
                        )
                        .harmonyListRow(
                            isLast: item.id == items.last?.id && !showsRemoteTabs,
                            background: DesignTokens.pageBackground
                        )
                    }
                }

                if showsRemoteTabs {
                    ForEach(account.remoteDeviceTabs) { device in
                        Section {
                            ForEach(device.tabs.prefix(8)) { tab in
                                Button {
                                    open(tab.url)
                                } label: {
                                    LibraryRow(
                                        title: tab.title,
                                        subtitle: URLPolicy.displayHost(tab.url),
                                        trailing: device.platform.uppercased()
                                    )
                                }
                                .buttonStyle(.plain)
                                .harmonyListRow(
                                    isLast: tab.id == device.tabs.prefix(8).last?.id,
                                    background: DesignTokens.pageBackground
                                )
                            }
                        } header: {
                            Text("来自 \(device.deviceName) 的标签页")
                                .font(.system(size: 13, weight: .medium))
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                }
            }
            .harmonyThemedList(background: DesignTokens.pageBackground)
        }
    }

    private func open(_ url: String) {
        session.openInActiveTab(url)
        dismiss()
    }
}

func historyHostDeletionAlert(for host: String, onConfirm: @escaping () -> Void) -> Alert {
    Alert(
        title: Text("删除该站点的历史记录？"),
        message: Text("将删除 \(host) 的全部历史记录。"),
        primaryButton: .cancel(Text("取消")),
        secondaryButton: .destructive(Text("删除"), action: onConfirm)
    )
}

struct LibrarySearchBar: View {
    @Binding var text: String
    let placeholder: String
    let identifier: String

    var body: some View {
        HarmonySearchField(
            text: $text,
            placeholder: placeholder,
            identifier: identifier,
            height: 40,
            cornerRadius: 12
        )
    }
}

struct LibraryBookmarkRow: View {
    let item: SavedItem
    let identifier: String
    let onOpen: () -> Void
    let onEdit: () -> Void
    let onDelete: () -> Void

    var body: some View {
        Button(action: onOpen) {
            LibraryRow(
                title: item.title,
                subtitle: URLPolicy.displayHost(item.url),
                trailing: item.isRead ? nil : "稍后读"
            )
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier(identifier)
        .swipeActions(edge: .trailing) {
            Button("删除", role: .destructive, action: onDelete)
            Button("编辑", action: onEdit)
                .tint(DesignTokens.accent)
        }
        .contextMenu {
            Button("编辑书签", action: onEdit)
            Button("删除书签", role: .destructive, action: onDelete)
        }
    }
}

struct LibraryHistoryListView: View {
    @EnvironmentObject private var session: BrowserSession
    let history: [HistoryEntry]
    let savedItems: [SavedItem]
    let query: String
    let rowIDPrefix: String
    let onOpen: (String) -> Void
    let onEditBookmark: (SavedItem) -> Void
    let onRequestDeleteHost: (String) -> Void

    var body: some View {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty {
            let results = LibraryPolicy.searchHistoryAndBookmarks(
                query: trimmed,
                history: history,
                savedItems: savedItems
            )
            if results.isEmpty {
                HarmonyEmptyState(title: "没有匹配的记录", systemImage: "clock")
            } else {
                List(results) { entry in
                    searchResultRow(entry)
                        .harmonyListRow(
                            isLast: entry.id == results.last?.id,
                            background: DesignTokens.pageBackground
                        )
                }
                .harmonyThemedList(background: DesignTokens.pageBackground)
            }
        } else if history.isEmpty {
            HarmonyEmptyState(title: "还没有历史记录", systemImage: "clock")
        } else {
            let groups = LibraryPolicy.groupedHistoryEntries(history)
            List {
                ForEach(groups) { group in
                    Section {
                        ForEach(group.entries) { entry in
                            historyRow(entry)
                                .harmonyListRow(
                                    isLast: entry.id == group.entries.last?.id,
                                    background: DesignTokens.pageBackground
                                )
                        }
                    } header: {
                        Text(group.title)
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                }
            }
            .harmonyThemedList(background: DesignTokens.pageBackground)
        }
    }

    @ViewBuilder
    private func searchResultRow(_ entry: LibrarySearchEntry) -> some View {
        let rowID = rowIDPrefix.isEmpty
            ? "library-search-row-\(entry.id)"
            : "\(rowIDPrefix)-search-\(entry.id)"
        let matchedBookmark = entry.kind == .bookmark
            ? savedItems.first(where: { $0.id == entry.sourceID || $0.url == entry.url })
            : nil
        Button {
            onOpen(entry.url)
        } label: {
            LibraryRow(
                title: entry.title,
                subtitle: URLPolicy.displayHost(entry.url),
                trailing: entry.kind == .bookmark ? "书签" : nil
            )
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier(rowID)
        .swipeActions(edge: .trailing) {
            if entry.kind == .bookmark {
                Button("删除", role: .destructive) {
                    session.removeSavedItem(matchedBookmark?.id ?? entry.sourceID)
                }
                if let matchedBookmark {
                    Button("编辑") {
                        onEditBookmark(matchedBookmark)
                    }
                    .tint(DesignTokens.accent)
                }
            } else {
                Button("删除", role: .destructive) {
                    session.removeHistoryEntry(entry.sourceID)
                }
            }
        }
        .contextMenu {
            if entry.kind == .bookmark {
                if let matchedBookmark {
                    Button("编辑书签") {
                        onEditBookmark(matchedBookmark)
                    }
                }
                Button("删除书签", role: .destructive) {
                    session.removeSavedItem(matchedBookmark?.id ?? entry.sourceID)
                }
            } else {
                Button("删除这条记录", role: .destructive) {
                    session.removeHistoryEntry(entry.sourceID)
                }
                if let host = LibraryPolicy.deletionHost(for: entry) {
                    Button("删除此站点的历史记录", role: .destructive) {
                        onRequestDeleteHost(host)
                    }
                }
            }
        }
    }

    private func historyRow(_ entry: HistoryEntry) -> some View {
        let rowID = rowIDPrefix.isEmpty
            ? "history-row-\(entry.id)"
            : "\(rowIDPrefix)-history-\(entry.id)"
        return Button {
            onOpen(entry.url)
        } label: {
            LibraryRow(
                title: entry.title,
                subtitle: URLPolicy.displayHost(entry.url),
                trailing: timeLabel(entry.visitedAt)
            )
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier(rowID)
        .swipeActions(edge: .trailing) {
            Button("删除", role: .destructive) {
                session.removeHistoryEntry(entry.id)
            }
        }
        .contextMenu {
            Button("删除这条记录", role: .destructive) {
                session.removeHistoryEntry(entry.id)
            }
            let host = URLPolicy.rawHost(entry.url)
            if !host.isEmpty {
                Button("删除此站点的历史记录", role: .destructive) {
                    onRequestDeleteHost(host)
                }
            }
        }
    }

    private func timeLabel(_ timestamp: TimeInterval) -> String {
        Date(timeIntervalSince1970: timestamp).formatted(date: .omitted, time: .shortened)
    }
}

struct LibraryRow: View {
    let title: String
    let subtitle: String
    let trailing: String?

    var body: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text(title.isEmpty ? subtitle : title)
                    .font(.system(size: 15))
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(1)
                Text(subtitle)
                    .font(.system(size: 12))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 8)
            if let trailing {
                Text(trailing)
                    .font(.system(size: 11.5, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
        }
        .padding(.vertical, 12)
        .contentShape(Rectangle())
    }
}
