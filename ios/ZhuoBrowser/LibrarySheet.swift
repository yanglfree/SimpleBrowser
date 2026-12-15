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
        NavigationStack {
            VStack(spacing: 0) {
                Picker("资料库", selection: $session.libraryTab) {
                    ForEach(LibraryTab.allCases) { item in
                        Text(item.rawValue).tag(item)
                    }
                }
                .pickerStyle(.segmented)
                .padding(16)
                .accessibilityIdentifier("library-tab")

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
            .background(DesignTokens.pageBackground)
            .navigationTitle("书签与历史")
            .navigationBarTitleDisplayMode(.inline)
            .searchable(text: $query, prompt: "搜索标题或网址")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("完成") { dismiss() }
                        .accessibilityIdentifier("library-done")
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
            emptyState(emptyMessage)
        } else {
            List {
                if !session.bookmarkFolders.isEmpty {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            Button("全部") { selectedFolderID = nil }
                                .buttonStyle(.borderedProminent)
                                .tint(selectedFolderID == nil ? DesignTokens.accent : DesignTokens.surfaceSubtle)
                            ForEach(session.bookmarkFolders) { folder in
                                Button(folder.name) {
                                    selectedFolderID = selectedFolderID == folder.id ? nil : folder.id
                                }
                                .buttonStyle(.bordered)
                                .tint(selectedFolderID == folder.id ? DesignTokens.accent : DesignTokens.textSecondary)
                            }
                        }
                        .padding(.vertical, 4)
                    }
                    .listRowSeparator(.hidden)
                    .listRowBackground(Color.clear)
                }

                if items.isEmpty {
                    ContentUnavailableView(emptyMessage, systemImage: "bookmark")
                        .frame(maxWidth: .infinity, minHeight: 220)
                        .listRowSeparator(.hidden)
                        .listRowBackground(Color.clear)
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
                    }
                }

                if showsRemoteTabs {
                    ForEach(account.remoteDeviceTabs) { device in
                        Section("来自 \(device.deviceName) 的标签页") {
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
                            }
                        }
                    }
                }
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
        }
    }

    private func open(_ url: String) {
        session.openInActiveTab(url)
        dismiss()
    }

    private func emptyState(_ text: String) -> some View {
        ContentUnavailableView(
            text,
            systemImage: session.libraryTab == .bookmarks ? "bookmark" : "clock"
        )
        .frame(maxWidth: .infinity, maxHeight: .infinity)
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
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 13))
                .foregroundStyle(DesignTokens.textSecondary)
            TextField(placeholder, text: $text)
                .font(.system(size: 14))
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier(identifier)
            if !text.isEmpty {
                Button {
                    text = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("清除搜索")
            }
        }
        .padding(.horizontal, 10)
        .frame(height: 36)
        .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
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
                ContentUnavailableView("没有匹配的记录", systemImage: "clock")
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(results) { entry in
                    searchResultRow(entry)
                }
                .listStyle(.plain)
                .scrollContentBackground(.hidden)
            }
        } else if history.isEmpty {
            ContentUnavailableView("还没有历史记录", systemImage: "clock")
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            let groups = LibraryPolicy.groupedHistoryEntries(history)
            List {
                ForEach(groups) { group in
                    Section(group.title) {
                        ForEach(group.entries) { entry in
                            historyRow(entry)
                        }
                    }
                }
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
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
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
        }
        .contentShape(Rectangle())
    }
}
