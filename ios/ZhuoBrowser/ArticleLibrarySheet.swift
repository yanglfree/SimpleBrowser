import SwiftUI

struct ArticleLibrarySheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var query = ""
    @State private var scope: ArticleFilterScope = .all
    @State private var selectedTag: String = ""
    @State private var selectedTopic: String = ""
    @State private var isImportExpanded = false
    @State private var importURL = ""
    @State private var importErrorMessage: String?
    @State private var deletion: SavedArticle?
    @State private var path: [String] = []

    var body: some View {
        NavigationStack(path: $path) {
            VStack(spacing: 0) {
                HarmonySheetHeader(
                    title: "离线文章",
                    showsBackArrow: true,
                    showsBottomDivider: true,
                    closeAccessibilityLabel: "完成",
                    onClose: { dismiss() }
                ) {
                    HStack(spacing: 10) {
                        Text("\(articles.count)")
                            .font(.system(size: 14))
                            .monospacedDigit()
                            .foregroundStyle(DesignTokens.textSecondary)

                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) {
                                isImportExpanded.toggle()
                                if isImportExpanded {
                                    importErrorMessage = nil
                                }
                            }
                        } label: {
                            Image(systemName: isImportExpanded ? "link.badge.plus" : "plus")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(isImportExpanded ? DesignTokens.accentForeground : DesignTokens.textPrimary)
                                .frame(width: 34, height: 34)
                                .background(
                                    isImportExpanded ? DesignTokens.accentFill : DesignTokens.surfaceSubtle,
                                    in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                                )
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("导入网址")
                        .accessibilityIdentifier("article-add-link")
                    }
                }

                if isImportExpanded {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(spacing: 8) {
                            TextField("输入文章网址 (http/https)", text: $importURL)
                                .keyboardType(.URL)
                                .autocorrectionDisabled()
                                .textInputAutocapitalization(.never)
                                .harmonyInputField(height: 42, cornerRadius: 12)
                                .accessibilityIdentifier("article-import-url-input")

                            HarmonyPrimaryButton(
                                title: "导入",
                                isDisabled: importURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                                height: 42,
                                cornerRadius: 12,
                                maxWidth: nil
                            ) {
                                submitImport()
                            }
                            .accessibilityIdentifier("article-import-submit-button")
                        }
                        if let error = importErrorMessage {
                            Text(error)
                                .font(.system(size: 12))
                                .foregroundStyle(DesignTokens.danger)
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.vertical, 10)
                    .background(DesignTokens.surfacePanel)
                    .transition(.move(edge: .top).combined(with: .opacity))

                    HarmonyRowDivider()
                }

                HarmonySearchField(
                    text: $query,
                    placeholder: "搜索正文、笔记或标签",
                    height: 42,
                    cornerRadius: 12
                )
                .padding(.horizontal, 20)
                .padding(.top, 12)
                .padding(.bottom, 8)

                HarmonySegmentedControl(
                    selection: $scope,
                    options: ArticleFilterScope.allCases.map {
                        HarmonySegmentedOption(value: $0, title: $0.label)
                    },
                    style: .accent,
                    height: 40
                )
                .padding(.horizontal, 20)
                .padding(.bottom, 8)
                .accessibilityIdentifier("article-scope-filter")

                if !allTags.isEmpty || !allTopics.isEmpty {
                    HStack(spacing: 8) {
                        if !allTags.isEmpty {
                            Menu {
                                Button("所有标签") { selectedTag = "" }
                                ForEach(allTags, id: \.self) { tag in
                                    Button(tag) { selectedTag = tag }
                                }
                            } label: {
                                filterMenuPill(
                                    title: selectedTag.isEmpty ? "标签" : selectedTag,
                                    isActive: !selectedTag.isEmpty
                                )
                            }
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("article-tag-filter")
                        }

                        if !allTopics.isEmpty {
                            Menu {
                                Button("所有主题") { selectedTopic = "" }
                                ForEach(allTopics, id: \.self) { topic in
                                    Button(topic) { selectedTopic = topic }
                                }
                            } label: {
                                filterMenuPill(
                                    title: selectedTopic.isEmpty ? "主题" : selectedTopic,
                                    isActive: !selectedTopic.isEmpty
                                )
                            }
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("article-topic-filter")
                        }

                        Spacer()

                        if !selectedTag.isEmpty || !selectedTopic.isEmpty {
                            Button("重置") {
                                selectedTag = ""
                                selectedTopic = ""
                            }
                            .font(.system(size: 12.5, weight: .medium))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.horizontal, 20)
                    .padding(.bottom, 8)
                }

                if !session.pro.isPro {
                    Text("已保存内容可继续阅读和导出，新增或更新文章需要 Pro。")
                        .font(.system(size: 12))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.horizontal, 20)
                        .padding(.bottom, 8)
                        .accessibilityIdentifier("article-non-pro-retention")
                }

                HarmonyRowDivider()

                Group {
                    if articles.isEmpty {
                        let empty = emptyStateInfo
                        HarmonyEmptyState(
                            title: empty.title,
                            systemImage: empty.systemImage,
                            message: empty.description
                        )
                    } else {
                        List {
                            ForEach(Array(articles.enumerated()), id: \.element.id) { index, article in
                                NavigationLink(value: article.id) {
                                    ArticleRow(article: article)
                                }
                                .accessibilityIdentifier("article-row-\(article.id)")
                                .harmonyListRow(
                                    isLast: index == articles.count - 1,
                                    background: DesignTokens.pageBackground,
                                    horizontalInset: 20
                                )
                                .swipeActions(edge: .trailing) {
                                    Button("删除", role: .destructive) { deletion = article }
                                    if article.isFailed {
                                        Button("重试") {
                                            session.retryArticleCapture(article)
                                        }
                                        .tint(DesignTokens.accent)
                                        Button("原网页") {
                                            session.openArticleSource(article)
                                        }
                                        .tint(DesignTokens.textSecondary)
                                    } else {
                                        Button(article.archived ? "恢复" : "归档") {
                                            session.articles.setArchived(article.id, archived: !article.archived)
                                        }
                                        .tint(DesignTokens.accent)
                                        Button("原网页") {
                                            session.openArticleSource(article)
                                        }
                                        .tint(DesignTokens.textSecondary)
                                        if article.quality == .partial {
                                            Button("重试图片") {
                                                session.retryArticleCapture(article)
                                            }
                                            .tint(DesignTokens.accent)
                                        }
                                    }
                                }
                            }
                        }
                        .harmonyThemedList()
                    }
                }
            }
            .frame(maxWidth: 720, maxHeight: .infinity)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(DesignTokens.pageBackground.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .navigationDestination(for: String.self) { id in
                ArticleDetailView(articleID: id)
            }
        }
        .alert("删除离线文章？", isPresented: Binding(
            get: { deletion != nil },
            set: { if !$0 { deletion = nil } }
        )) {
            Button("取消", role: .cancel) { deletion = nil }
            Button("删除", role: .destructive) {
                if let deletion { deleteArticle(deletion) }
                deletion = nil
            }
        } message: {
            Text("正文、图片、笔记和高亮将一并删除。")
        }
        .onAppear { consumePendingSelection() }
        .onChange(of: session.pendingArticleSelectionID) { _, _ in
            consumePendingSelection()
        }
        .accessibilityIdentifier("article-library-sheet")
    }

    private func filterMenuPill(title: String, isActive: Bool) -> some View {
        HStack(spacing: 4) {
            Text(title)
                .font(.system(size: 13, weight: .medium))
                .lineLimit(1)
            Image(systemName: "chevron.down")
                .font(.system(size: 10, weight: .semibold))
        }
        .foregroundStyle(isActive ? DesignTokens.accentForeground : DesignTokens.textPrimary)
        .padding(.horizontal, 12)
        .frame(height: 32)
        .background(
            isActive ? DesignTokens.accentFill : DesignTokens.surfaceSubtle,
            in: Capsule()
        )
        .overlay {
            if !isActive {
                Capsule()
                    .stroke(DesignTokens.border, lineWidth: 1)
            }
        }
    }

    private var allTags: [String] {
        session.articles.allTags
    }

    private var allTopics: [String] {
        session.articles.allTopics
    }

    private var articles: [SavedArticle] {
        ArticlePolicy.filtered(
            session.articles.articles,
            query: query,
            scope: scope,
            tag: selectedTag,
            topic: selectedTopic
        )
    }

    private var emptyStateInfo: (title: String, systemImage: String, description: String) {
        if !query.isEmpty || !selectedTag.isEmpty || !selectedTopic.isEmpty {
            return ("没有匹配的文章", "magnifyingglass", "请尝试调整搜索词或标签筛选条件。")
        }
        switch scope {
        case .all:
            return ("还没有离线文章", "doc.richtext", "在网页菜单中选择“保存离线文章”，或点击右上角“+”导入网址。")
        case .active:
            return ("没有未归档文章", "tray", "已保存的所有文章均处于归档状态。")
        case .archived:
            return ("没有归档文章", "archivebox", "在文章列表中左滑即可归档文章。")
        case .failed:
            return ("没有保存失败的记录", "checkmark.circle", "所有文章提取与离线保存均已顺利完成。")
        }
    }

    private func submitImport() {
        let trimmed = importURL.trimmingCharacters(in: .whitespacesAndNewlines)
        guard URLPolicy.looksLikeURL(trimmed) else {
            importErrorMessage = "请输入有效的网址"
            return
        }
        let normalized = URLPolicy.normalizeAddress(trimmed, engine: session.settings.searchEngine)
        guard let url = URL(string: normalized), ["http", "https"].contains(url.scheme?.lowercased() ?? "") else {
            importErrorMessage = "仅支持导入 http 或 https 网页"
            return
        }
        importErrorMessage = nil
        session.importArticleURL(trimmed)
        importURL = ""
        withAnimation(.easeInOut(duration: 0.2)) {
            isImportExpanded = false
        }
    }

    private func consumePendingSelection() {
        guard let id = session.pendingArticleSelectionID,
              session.articles.articles.contains(where: { $0.id == id }) else { return }
        path = [id]
        session.pendingArticleSelectionID = nil
    }

    private func deleteArticle(_ article: SavedArticle) {
        session.articleTombstones = ArticlePolicy.recordingTombstone(
            for: article,
            in: session.articleTombstones,
            retentionSeconds: CloudSyncEngine.tombstoneRetentionSeconds
        )
        session.persistLibrary()
        session.articles.remove(article.id)
    }
}

private struct ArticleRow: View {
    let article: SavedArticle

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 6) {
                if article.isFailed {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .foregroundStyle(DesignTokens.danger)
                        .font(.system(size: 14))
                }
                Text(article.title.isEmpty ? URLPolicy.displayHost(article.sourceUrl) : article.title)
                    .font(.system(size: 16, weight: .medium))
                    .foregroundStyle(article.isFailed ? DesignTokens.textSecondary : DesignTokens.textPrimary)
                    .lineLimit(2)
                Spacer(minLength: 8)
                if article.quality == .partial {
                    Image(systemName: "exclamationmark.circle")
                        .font(.system(size: 14))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .accessibilityLabel("部分内容")
                }
            }
            if article.isFailed {
                Text(article.failureMessage.isEmpty ? article.failure.displayName : article.failureMessage)
                    .font(.system(size: 13))
                    .foregroundStyle(DesignTokens.danger)
                    .lineLimit(2)
            } else {
                Text(article.excerpt)
                    .font(.system(size: 13.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(2)
            }
            HStack(spacing: 8) {
                Text(URLPolicy.displayHost(article.sourceUrl))
                if !article.tags.isEmpty { Text(article.tags.prefix(2).joined(separator: " · ")) }
                if !article.topics.isEmpty { Text(article.topics.prefix(2).joined(separator: " · ")) }
                if article.archived {
                    Text("已归档")
                        .padding(.horizontal, 5)
                        .padding(.vertical, 1.5)
                        .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 4, style: .continuous))
                }
                Spacer()
                Text(article.updatedAt.formattedRelative)
            }
            .font(.system(size: 12))
            .foregroundStyle(DesignTokens.textSecondary)
        }
        .padding(.vertical, 12)
    }
}

struct ArticleDetailView: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    let articleID: String
    @State private var targetHighlightID: String?
    @State private var highlightLocateNonce = 0
    @State private var highlightLocateNotice = ""
    @State private var selection: ArticleHighlightSelection?
    @State private var editorArticle: SavedArticle?
    @State private var shareFile: ArticleShareFile?
    @State private var exportError = ""
    @State private var inspectorRequested = false

    var body: some View {
        GeometryReader { proxy in
            VStack(spacing: 0) {
                detailHeader(width: proxy.size.width)

                Group {
                    if let article, !article.isFailed, let fileURL = session.articles.htmlURL(for: article) {
                        detailSurface(article: article, fileURL: fileURL, width: proxy.size.width)
                    } else if let article {
                        failedSurface(article: article)
                    } else {
                        HarmonyEmptyState(title: "文章文件不可用", systemImage: "doc.badge.ellipsis")
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .background(DesignTokens.pageBackground.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
        .sheet(item: $editorArticle) { article in
            ArticleEditorSheet(
                article: article,
                onLocateHighlight: { highlightID in
                    locateHighlight(highlightID)
                }
            )
            .environmentObject(session)
        }
        .sheet(item: $shareFile) { file in
            ShareSheet(items: [file.url])
        }
        .alert("无法导出", isPresented: Binding(
            get: { !exportError.isEmpty },
            set: { if !$0 { exportError = "" } }
        )) { Button("好", role: .cancel) {} } message: { Text(exportError) }
        .alert("未找到高亮位置", isPresented: Binding(
            get: { !highlightLocateNotice.isEmpty },
            set: { if !$0 { highlightLocateNotice = "" } }
        )) { Button("好", role: .cancel) {} } message: { Text(highlightLocateNotice) }
    }

    private func detailHeader(width: CGFloat) -> some View {
        let headerTitle: String
        if let article {
            if article.isFailed {
                headerTitle = article.title.isEmpty ? URLPolicy.displayHost(article.sourceUrl) : article.title
            } else {
                headerTitle = article.title.isEmpty ? "离线文章" : article.title
            }
        } else {
            headerTitle = "离线文章"
        }

        return HarmonySheetHeader(
            title: headerTitle,
            titleSize: 18,
            showsBackArrow: true,
            showsBottomDivider: true,
            closeAccessibilityLabel: "返回",
            onClose: { dismiss() }
        ) {
            if let article, !article.isFailed {
                HStack(spacing: 8) {
                    if AdaptiveWorkspacePolicy.articleWorkbenchMode(width: Double(width)) == .switchableInspector {
                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) { inspectorRequested.toggle() }
                        } label: {
                            Image(systemName: "sidebar.trailing")
                                .font(.system(size: 14, weight: .medium))
                                .foregroundStyle(inspectorRequested ? DesignTokens.accentForeground : DesignTokens.accent)
                                .frame(width: 32, height: 32)
                                .background(
                                    inspectorRequested ? DesignTokens.accentFill : DesignTokens.surfaceSubtle,
                                    in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                                )
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(inspectorRequested ? "隐藏文章检查器" : "显示文章检查器")
                        .accessibilityIdentifier("article-inspector-toggle")
                    }

                    Button {
                        editorArticle = article
                    } label: {
                        Image(systemName: "square.and.pencil")
                            .font(.system(size: 14, weight: .medium))
                            .foregroundStyle(DesignTokens.accent)
                            .frame(width: 32, height: 32)
                            .background(
                                DesignTokens.surfaceSubtle,
                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                            )
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("编辑文章信息")
                    .accessibilityIdentifier("article-edit")

                    Menu {
                        ForEach(ArticleExportFormat.allCases) { format in
                            Button("导出 \(format.rawValue)") { export(article, format: format) }
                        }
                        if !session.pro.isPro {
                            Text("已保存内容可继续阅读和导出，新增或更新文章需要 Pro。")
                                .accessibilityIdentifier("article-non-pro-retention")
                        }

                        Divider()
                        Button("打开原网页") {
                            session.openArticleSource(article)
                        }
                        Button(article.archived ? "移出归档" : "归档") {
                            session.articles.setArchived(article.id, archived: !article.archived)
                            if !article.archived { dismiss() }
                        }
                    } label: {
                        Image(systemName: "ellipsis")
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundStyle(DesignTokens.textPrimary)
                            .frame(width: 32, height: 32)
                            .background(
                                DesignTokens.surfaceSubtle,
                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                            )
                            .contentShape(Rectangle())
                    }
                    .tint(DesignTokens.accent)
                    .accessibilityLabel("更多操作")
                }
            } else if let article {
                Button(role: .destructive) {
                    session.articleTombstones = ArticlePolicy.recordingTombstone(
                        for: article,
                        in: session.articleTombstones,
                        retentionSeconds: CloudSyncEngine.tombstoneRetentionSeconds
                    )
                    session.persistLibrary()
                    session.articles.remove(article.id)
                    dismiss()
                } label: {
                    Image(systemName: "trash")
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(DesignTokens.danger)
                        .frame(width: 32, height: 32)
                        .background(
                            DesignTokens.surfaceSubtle,
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                        )
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("删除")
            }
        }
    }

    private func detailSurface(article: SavedArticle, fileURL: URL, width: CGFloat) -> some View {
        let showsInspector = AdaptiveWorkspacePolicy.showsArticleInspector(
            width: Double(width),
            requested: inspectorRequested
        )
        let readerMaximum = AdaptiveWorkspacePolicy.articleReaderMaximumWidth(
            availableWidth: Double(width),
            inspectorVisible: showsInspector
        )
        return HStack(spacing: 0) {
            OfflineArticleReader(
                article: article,
                fileURL: fileURL,
                targetHighlightID: targetHighlightID,
                highlightLocateNonce: highlightLocateNonce,
                onSelection: { selection = $0 },
                onPositionChange: { session.articles.updateReadingPosition(article.id, position: $0) },
                onOpenExternal: {
                    session.openInActiveTab($0)
                    session.showsArticles = false
                },
                onHighlightLocateFailed: {
                    highlightLocateNotice = "未能在正文中定位该高亮，可能是页面排版或文本已发生变化。"
                }
            )
            .frame(maxWidth: CGFloat(readerMaximum))
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .ignoresSafeArea(edges: .bottom)
            .safeAreaInset(edge: .bottom) {
                if selection != nil {
                    VStack(spacing: 0) {
                        HarmonyRowDivider()
                        Button {
                            guard let selection else { return }
                            session.articles.addHighlight(article.id, selection: selection)
                            self.selection = nil
                        } label: {
                            Label("高亮所选内容", systemImage: "highlighter")
                                .font(.system(size: 15, weight: .semibold))
                                .foregroundStyle(DesignTokens.accentForeground)
                                .frame(maxWidth: .infinity)
                                .frame(height: 44)
                                .background(
                                    DesignTokens.accentFill,
                                    in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                                )
                                .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                        }
                        .buttonStyle(.plain)
                        .padding(.horizontal, 16)
                        .padding(.vertical, 10)
                        .accessibilityIdentifier("article-add-highlight")
                    }
                    .background(DesignTokens.surfacePanel)
                    .shadow(color: DesignTokens.shadowSoft, radius: 8, y: -2)
                }
            }

            if showsInspector {
                Rectangle()
                    .fill(DesignTokens.border)
                    .frame(width: 1)

                VStack(spacing: 0) {
                    if !session.pro.isPro {
                        Text("已保存内容可继续阅读和导出，新增或更新文章需要 Pro。")
                            .font(.system(size: 12))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(.horizontal, 18)
                            .padding(.top, 12)
                            .accessibilityIdentifier("article-non-pro-retention")
                    }

                    ArticleInspectorPane(
                        article: article,
                        onEdit: { editorArticle = article },
                        onLocateHighlight: { id in
                            locateHighlight(id)
                        }
                    )
                }
                .frame(width: CGFloat(AdaptiveWorkspacePolicy.articleInspectorWidth))
                .background(DesignTokens.surfacePanel)
                .transition(.move(edge: .trailing).combined(with: .opacity))
            }
        }
        .background(DesignTokens.pageBackground)
        .accessibilityIdentifier("article-workbench")
    }

    private func failedSurface(article: SavedArticle) -> some View {
        VStack(spacing: 16) {
            Spacer()
            Image(systemName: "exclamationmark.triangle")
                .font(.system(size: 44))
                .foregroundStyle(DesignTokens.danger)
            Text(article.title.isEmpty ? URLPolicy.displayHost(article.sourceUrl) : article.title)
                .font(.system(size: 19, weight: .medium))
                .multilineTextAlignment(.center)
                .foregroundStyle(DesignTokens.textPrimary)
            Text(article.failureMessage.isEmpty ? article.failure.displayName : article.failureMessage)
                .font(.system(size: 14))
                .foregroundStyle(DesignTokens.textSecondary)
                .multilineTextAlignment(.center)
            Text(article.sourceUrl)
                .font(.system(size: 12))
                .foregroundStyle(DesignTokens.textSecondary)
                .lineLimit(2)
                .multilineTextAlignment(.center)
            HStack(spacing: 12) {
                HarmonyPrimaryButton(title: "重试保存", height: 42, cornerRadius: 12, maxWidth: nil) {
                    session.retryArticleCapture(article)
                }
                .accessibilityIdentifier("article-failed-retry")

                HarmonySecondaryButton(title: "打开原网页", role: .outline, height: 42, cornerRadius: 12, maxWidth: nil) {
                    session.openArticleSource(article)
                }
                .accessibilityIdentifier("article-failed-open-source")
            }
            .padding(.top, 8)
            Spacer()
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(DesignTokens.pageBackground)
    }

    private var article: SavedArticle? {
        session.articles.articles.first { $0.id == articleID }
    }

    private func locateHighlight(_ id: String) {
        targetHighlightID = id
        highlightLocateNonce &+= 1
    }

    private func export(_ article: SavedArticle, format: ArticleExportFormat) {
        do {
            shareFile = ArticleShareFile(url: try session.articles.exportURL(for: article, format: format))
        } catch {
            exportError = error.localizedDescription
        }
    }
}

private struct ArticleInspectorPane: View {
    @EnvironmentObject private var session: BrowserSession
    let article: SavedArticle
    let onEdit: () -> Void
    let onLocateHighlight: (String) -> Void
    @State private var newNoteText = ""
    @State private var editingNoteID: String?
    @State private var editingNoteText = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    Text("文章检查器")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(DesignTokens.textPrimary)
                    Spacer()
                    Button("编辑", action: onEdit)
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("article-inspector-edit")
                }

                inspectorSection("来源") {
                    Text(URLPolicy.displayHost(article.sourceUrl))
                    if !article.author.isEmpty { Text(article.author) }
                    Text(article.updatedAt.formattedRelative)
                        .foregroundStyle(DesignTokens.textSecondary)
                }

                inspectorSection("标签") {
                    labelFlow(article.tags, emptyText: "尚未添加标签")
                }

                inspectorSection("主题") {
                    labelFlow(article.topics, emptyText: "尚未添加主题")
                }

                inspectorSection("笔记") {
                    HStack(spacing: 8) {
                        TextField("添加笔记…", text: $newNoteText)
                            .harmonyInputField(height: 40, cornerRadius: 10, horizontalPadding: 12)
                            .accessibilityIdentifier("article-inspector-add-note-input")

                        HarmonyPrimaryButton(
                            title: "添加",
                            isDisabled: newNoteText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                            height: 40,
                            cornerRadius: 10,
                            maxWidth: nil
                        ) {
                            let trimmed = newNoteText.trimmingCharacters(in: .whitespacesAndNewlines)
                            guard !trimmed.isEmpty else { return }
                            session.articles.addNote(article.id, text: trimmed)
                            newNoteText = ""
                        }
                        .accessibilityIdentifier("article-inspector-add-note-button")
                    }

                    if currentArticle.notes.isEmpty {
                        Text("尚未添加笔记")
                            .font(.system(size: 12.5))
                            .foregroundStyle(DesignTokens.textSecondary)
                    } else {
                        VStack(spacing: 8) {
                            ForEach(currentArticle.notes) { note in
                                VStack(alignment: .leading, spacing: 6) {
                                    if editingNoteID == note.id {
                                        TextEditor(text: $editingNoteText)
                                            .font(.system(size: 14))
                                            .foregroundStyle(DesignTokens.textPrimary)
                                            .scrollContentBackground(.hidden)
                                            .frame(minHeight: 60)
                                            .padding(6)
                                            .background(
                                                DesignTokens.pageBackground,
                                                in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                                            )
                                        HStack(spacing: 8) {
                                            HarmonySecondaryButton(
                                                title: "取消",
                                                role: .standard,
                                                height: 32,
                                                cornerRadius: 8,
                                                maxWidth: nil
                                            ) {
                                                editingNoteID = nil
                                                editingNoteText = ""
                                            }
                                            Spacer()
                                            HarmonyPrimaryButton(
                                                title: "保存",
                                                isDisabled: editingNoteText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                                                height: 32,
                                                cornerRadius: 8,
                                                maxWidth: nil
                                            ) {
                                                session.articles.updateNote(article.id, noteID: note.id, text: editingNoteText)
                                                editingNoteID = nil
                                                editingNoteText = ""
                                            }
                                        }
                                    } else {
                                        HStack(alignment: .top) {
                                            Text(note.text)
                                                .font(.system(size: 14))
                                                .foregroundStyle(DesignTokens.textPrimary)
                                                .textSelection(.enabled)
                                                .frame(maxWidth: .infinity, alignment: .leading)
                                            Menu {
                                                Button("编辑") {
                                                    editingNoteID = note.id
                                                    editingNoteText = note.text
                                                }
                                                Button("删除", role: .destructive) {
                                                    session.articles.removeNote(article.id, noteID: note.id)
                                                }
                                            } label: {
                                                Image(systemName: "ellipsis")
                                                    .padding(4)
                                                    .foregroundStyle(DesignTokens.textSecondary)
                                            }
                                            .tint(DesignTokens.accent)
                                        }
                                        Text(note.updatedAt.formattedRelative)
                                            .font(.system(size: 11.5))
                                            .foregroundStyle(DesignTokens.textSecondary)
                                    }
                                }
                                .padding(10)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(
                                    DesignTokens.surfaceSubtle,
                                    in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                                )
                            }
                        }
                    }
                }

                inspectorSection("高亮") {
                    if currentArticle.highlights.isEmpty {
                        Text("在正文中长按划选文字以添加高亮")
                            .font(.system(size: 12.5))
                            .foregroundStyle(DesignTokens.textSecondary)
                    } else {
                        VStack(spacing: 8) {
                            ForEach(currentArticle.highlights) { highlight in
                                HStack(alignment: .top) {
                                    Button {
                                        onLocateHighlight(highlight.id)
                                    } label: {
                                        Text("“\(highlight.quote)”")
                                            .font(.system(size: 14))
                                            .multilineTextAlignment(.leading)
                                            .foregroundStyle(DesignTokens.textPrimary)
                                            .frame(maxWidth: .infinity, alignment: .leading)
                                    }
                                    .buttonStyle(.plain)

                                    Button(role: .destructive) {
                                        session.articles.removeHighlight(article.id, highlightID: highlight.id)
                                    } label: {
                                        Image(systemName: "trash")
                                            .font(.system(size: 12))
                                            .foregroundStyle(DesignTokens.danger)
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel("删除高亮")
                                }
                                .padding(10)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(
                                    DesignTokens.surfaceSubtle,
                                    in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                                )
                            }
                        }
                    }
                }
            }
            .padding(18)
        }
        .background(DesignTokens.surfacePanel)
        .accessibilityIdentifier("article-inspector")
    }

    private var currentArticle: SavedArticle {
        session.articles.articles.first { $0.id == article.id } ?? article
    }

    private func inspectorSection<Content: View>(
        _ title: String,
        @ViewBuilder content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(DesignTokens.textSecondary)
            content()
                .font(.system(size: 14))
                .foregroundStyle(DesignTokens.textPrimary)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    @ViewBuilder
    private func labelFlow(_ labels: [String], emptyText: String) -> some View {
        if labels.isEmpty {
            Text(emptyText)
                .font(.system(size: 13))
                .foregroundStyle(DesignTokens.textSecondary)
        } else {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(labels, id: \.self) { label in
                    Text(label)
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(DesignTokens.surfaceSubtle, in: Capsule())
                }
            }
        }
    }
}

private struct ArticleShareFile: Identifiable {
    let id = UUID()
    let url: URL
}

struct ArticleEditorSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    let article: SavedArticle
    var onLocateHighlight: ((String) -> Void)? = nil
    @State private var tags: String
    @State private var topics: String
    @State private var newNoteText: String = ""
    @State private var editingNoteID: String?
    @State private var editingNoteText: String = ""

    init(article: SavedArticle, onLocateHighlight: ((String) -> Void)? = nil) {
        self.article = article
        self.onLocateHighlight = onLocateHighlight
        _tags = State(initialValue: article.tags.joined(separator: ", "))
        _topics = State(initialValue: article.topics.joined(separator: ", "))
    }

    var body: some View {
        HarmonySheetScaffold(
            title: "文章信息",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityLabel: "完成",
            onClose: { dismiss() },
            headerTrailing: {
                Button {
                    session.articles.updateMetadata(
                        article.id,
                        tags: split(tags),
                        topics: split(topics)
                    )
                    dismiss()
                } label: {
                    Text("保存")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.horizontal, 4)
                        .padding(.vertical, 6)
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("article-editor-save")
            }
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    HarmonyGroupLabel("整理", topPadding: 14)
                    HarmonySectionCard(cornerRadius: 16, horizontalPadding: 14, verticalPadding: 14) {
                        VStack(spacing: 10) {
                            TextField("标签，用逗号分隔", text: $tags)
                                .harmonyInputField(height: 42, cornerRadius: 10)
                                .accessibilityIdentifier("article-tags")

                            TextField("主题，用逗号分隔", text: $topics)
                                .harmonyInputField(height: 42, cornerRadius: 10)
                                .accessibilityIdentifier("article-topics")
                        }
                    }

                    HarmonyGroupLabel("添加笔记")
                    HarmonySectionCard(cornerRadius: 16, horizontalPadding: 14, verticalPadding: 14) {
                        HStack(spacing: 8) {
                            TextField("新笔记内容…", text: $newNoteText)
                                .harmonyInputField(height: 42, cornerRadius: 10)
                                .accessibilityIdentifier("article-new-note")

                            HarmonyPrimaryButton(
                                title: "添加",
                                isDisabled: newNoteText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                                height: 42,
                                cornerRadius: 10,
                                maxWidth: nil
                            ) {
                                let trimmed = newNoteText.trimmingCharacters(in: .whitespacesAndNewlines)
                                guard !trimmed.isEmpty else { return }
                                session.articles.addNote(article.id, text: trimmed)
                                newNoteText = ""
                            }
                        }
                    }

                    if !currentArticle.notes.isEmpty {
                        HarmonyGroupLabel("笔记列表")
                        HarmonySectionCard(cornerRadius: 16, horizontalPadding: 14, verticalPadding: 6) {
                            ForEach(Array(currentArticle.notes.enumerated()), id: \.element.id) { index, note in
                                if editingNoteID == note.id {
                                    VStack(alignment: .leading, spacing: 10) {
                                        TextEditor(text: $editingNoteText)
                                            .font(.system(size: 14))
                                            .foregroundStyle(DesignTokens.textPrimary)
                                            .scrollContentBackground(.hidden)
                                            .frame(minHeight: 72)
                                            .padding(8)
                                            .background(
                                                DesignTokens.surfaceSubtle,
                                                in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                                            )
                                            .accessibilityIdentifier("article-editor-note-input-\(note.id)")

                                        HStack(spacing: 10) {
                                            HarmonySecondaryButton(
                                                title: "取消",
                                                role: .standard,
                                                height: 36,
                                                cornerRadius: 10,
                                                maxWidth: nil
                                            ) {
                                                editingNoteID = nil
                                                editingNoteText = ""
                                            }
                                            Spacer()
                                            HarmonyPrimaryButton(
                                                title: "保存",
                                                isDisabled: editingNoteText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                                                height: 36,
                                                cornerRadius: 10,
                                                maxWidth: nil
                                            ) {
                                                session.articles.updateNote(article.id, noteID: note.id, text: editingNoteText)
                                                editingNoteID = nil
                                                editingNoteText = ""
                                            }
                                            .accessibilityIdentifier("article-editor-note-save-\(note.id)")
                                        }
                                    }
                                    .padding(.vertical, 10)
                                } else {
                                    HStack(alignment: .top, spacing: 10) {
                                        VStack(alignment: .leading, spacing: 4) {
                                            Text(note.text)
                                                .font(.system(size: 14.5))
                                                .foregroundStyle(DesignTokens.textPrimary)
                                            Text(note.updatedAt.formattedRelative)
                                                .font(.system(size: 11.5))
                                                .foregroundStyle(DesignTokens.textSecondary)
                                        }
                                        .frame(maxWidth: .infinity, alignment: .leading)

                                        HStack(spacing: 8) {
                                            Button("编辑") {
                                                editingNoteID = note.id
                                                editingNoteText = note.text
                                            }
                                            .font(.system(size: 12.5, weight: .medium))
                                            .foregroundStyle(DesignTokens.accent)
                                            .buttonStyle(.plain)
                                            .accessibilityIdentifier("article-editor-edit-note-\(note.id)")

                                            Button("删除") {
                                                session.articles.removeNote(article.id, noteID: note.id)
                                            }
                                            .font(.system(size: 12.5, weight: .medium))
                                            .foregroundStyle(DesignTokens.danger)
                                            .buttonStyle(.plain)
                                        }
                                    }
                                    .padding(.vertical, 10)
                                }

                                if index < currentArticle.notes.count - 1 {
                                    HarmonyRowDivider()
                                }
                            }
                        }
                    }

                    if !currentArticle.highlights.isEmpty {
                        HarmonyGroupLabel("高亮列表")
                        HarmonySectionCard(cornerRadius: 16, horizontalPadding: 14, verticalPadding: 6) {
                            ForEach(Array(currentArticle.highlights.enumerated()), id: \.element.id) { index, highlight in
                                HStack(alignment: .center, spacing: 10) {
                                    Button {
                                        onLocateHighlight?(highlight.id)
                                        dismiss()
                                    } label: {
                                        HStack(spacing: 8) {
                                            Text("“\(highlight.quote)”")
                                                .font(.system(size: 14))
                                                .foregroundStyle(DesignTokens.textPrimary)
                                                .multilineTextAlignment(.leading)
                                                .frame(maxWidth: .infinity, alignment: .leading)
                                            if onLocateHighlight != nil {
                                                Image(systemName: "arrow.up.right.circle")
                                                    .font(.system(size: 15))
                                                    .foregroundStyle(DesignTokens.accent)
                                            }
                                        }
                                        .contentShape(Rectangle())
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityIdentifier("article-editor-locate-highlight-\(highlight.id)")

                                    Button(role: .destructive) {
                                        session.articles.removeHighlight(article.id, highlightID: highlight.id)
                                    } label: {
                                        Image(systemName: "trash")
                                            .font(.system(size: 13))
                                            .foregroundStyle(DesignTokens.danger)
                                            .padding(6)
                                    }
                                    .buttonStyle(.plain)
                                    .accessibilityLabel("删除高亮")
                                }
                                .padding(.vertical, 10)

                                if index < currentArticle.highlights.count - 1 {
                                    HarmonyRowDivider()
                                }
                            }
                        }
                    }
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 32)
            }
        }
    }

    private func split(_ value: String) -> [String] {
        value.components(separatedBy: CharacterSet(charactersIn: ",，"))
    }

    private var currentArticle: SavedArticle {
        session.articles.articles.first { $0.id == article.id } ?? article
    }
}

private extension TimeInterval {
    var formattedRelative: String {
        Date(timeIntervalSince1970: self).formatted(.relative(presentation: .numeric))
    }
}
