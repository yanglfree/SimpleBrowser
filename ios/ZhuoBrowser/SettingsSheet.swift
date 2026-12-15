import SwiftUI
import PhotosUI
import UniformTypeIdentifiers

private struct BookmarkTransferMessage: Identifiable {
    let id = UUID()
    let title: String
    let message: String
}

struct SettingsSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var isImportingBookmarks = false
    @State private var isExportingBookmarks = false
    @State private var exportDocument: BookmarkHTMLDocument?
    @State private var transferMessage: BookmarkTransferMessage?
    @State private var showsClearBrowsingData = false
    @State private var showsFeedback = false
    @State private var showsAbout = false
    @State private var showsAccount = false
    @ObservedObject private var account = AccountService.shared
    @State private var selectedHomePhoto: PhotosPickerItem?
    @State private var customSearchTemplate = ""
    @State private var searchTemplateError: String?
    @State private var searchQuery = ""
    private let initialSection: SettingsSection?
    private let initialSectionQuery: String

    init(initialSection: SettingsSection? = nil) {
        let initialQuery = initialSection.map(SettingsSearchPolicy.initialQuery(for:)) ?? ""
        self.initialSection = initialSection
        self.initialSectionQuery = initialQuery
        _searchQuery = State(initialValue: initialQuery)
    }

    var body: some View {
        NavigationStack {
            List {
                Section("账号与云同步") {
                    if isRowVisible(.account, label: "账号与云同步") {
                        Button {
                            showsAccount = true
                        } label: {
                            HStack {
                                Label(
                                    account.isLoggedIn ? (account.currentUser?.displayName ?? "已登录账号") : "登录账号开启多端同步",
                                    systemImage: "person.crop.circle.fill"
                                )
                                Spacer()
                                Text(account.isLoggedIn ? "已连接" : "未登录")
                                    .font(.caption)
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                        }
                        .accessibilityIdentifier("settings-account")
                    }
                }
                .settingsSearchVisible(isVisible(.account))

                Section("卓阅 Pro") {
                    if isRowVisible(.pro, label: "卓阅 Pro") {
                        Button {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.showsProPaywall = true
                            }
                        } label: {
                            HStack {
                                Label(session.pro.isPro ? "Pro 已激活" : "升级卓阅 Pro", systemImage: "crown.fill")
                                Spacer()
                                if session.pro.isPro {
                                    Image(systemName: "checkmark.seal.fill")
                                        .foregroundStyle(DesignTokens.accent)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-pro")
                        Link("联系支持", destination: AppInformation.supportURL)
                            .accessibilityIdentifier("settings-support")
                    }
                }
                .settingsSearchVisible(isVisible(.pro))

                Section("外观") {
                    if isRowVisible(.appearance, label: "应用外观") {
                        Picker("应用外观", selection: appearanceBinding) {
                            ForEach(AppearanceMode.allCases) { appearance in
                                Text(appearance.label).tag(appearance)
                            }
                        }
                        .accessibilityIdentifier("settings-appearance")
                    }
                    if isRowVisible(.appearance, label: "网页外观") {
                        Picker("网页外观", selection: webDarkModeBinding) {
                            ForEach(WebDarkModePreference.allCases) { preference in
                                Text(preference.label).tag(preference)
                            }
                        }
                        .accessibilityIdentifier("settings-web-appearance")
                        if showsCurrentSiteDarkModeToggle {
                            Toggle("当前网站不使用网页深色模式", isOn: currentSiteDarkModeExcludedBinding)
                                .tint(DesignTokens.accent)
                                .accessibilityIdentifier("settings-web-dark-mode-current-site")
                        }
                    }
                    if isRowVisible(.appearance, label: "网页最小字号") {
                        Picker("网页最小字号", selection: minimumFontSizeBinding) {
                            ForEach([12, 14, 16, 18], id: \.self) { size in
                                Text("\(size) pt").tag(size)
                            }
                        }
                        .accessibilityIdentifier("settings-minimum-font-size")
                    }
                }
                .settingsSearchVisible(isVisible(.appearance))

                Section("搜索引擎") {
                    if isRowVisible(.search, label: "搜索引擎") {
                        ForEach(SearchEngine.allCases) { engine in
                            Button {
                                session.setSearchEngine(engine)
                            } label: {
                                HStack {
                                    Text(engine.label)
                                        .foregroundStyle(DesignTokens.textPrimary)
                                    Spacer()
                                    if session.settings.searchEngine == engine {
                                        Image(systemName: "checkmark")
                                            .foregroundStyle(DesignTokens.accent)
                                    }
                                }
                            }
                            .accessibilityIdentifier("search-engine-\(engine.rawValue)")
                        }
                    }
                    if isRowVisible(.search, label: "自定义搜索模板") {
                        TextField("https://example.com/search?q=%s", text: $customSearchTemplate)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                            .keyboardType(.URL)
                            .accessibilityIdentifier("settings-custom-search-template")
                        Button("保存自定义搜索模板") {
                            saveCustomSearchTemplate()
                        }
                        .accessibilityIdentifier("settings-save-search-template")
                        if let searchTemplateError {
                            Text(searchTemplateError)
                                .font(.caption)
                                .foregroundStyle(.red)
                        } else {
                            Text("留空使用所选引擎；自定义地址必须包含 %s。g、b、ddg、bing 前缀仍可临时指定引擎。")
                                .font(.caption)
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                }
                .settingsSearchVisible(isVisible(.search))

                Section("手势与工具栏") {
                    if isRowVisible(.gestures, label: "启用手势") {
                        Toggle("启用手势", isOn: gesturesEnabledBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-gestures-enabled")
                    }
                    if isRowVisible(.gestures, label: "上滑打开页面工具") {
                        Toggle("上滑打开页面工具", isOn: gestureActionsBinding)
                            .tint(DesignTokens.accent)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-actions-gesture")
                    }
                    if isRowVisible(.gestures, label: "横滑切换标签页") {
                        Toggle("横滑切换标签页", isOn: gestureTabSwitchBinding)
                            .tint(DesignTokens.accent)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-tab-switch-gesture")
                    }
                    if isRowVisible(.gestures, label: "长按打开内容拦截") {
                        Toggle("长按打开内容拦截", isOn: gestureBlockingBinding)
                            .tint(DesignTokens.accent)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-blocking-gesture")
                    }
                    if isRowVisible(.gestures, label: "滚动时自动隐藏工具栏") {
                        Toggle("滚动时自动隐藏工具栏", isOn: autoHideToolbarBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-auto-hide-toolbar")
                    }
                    if isRowVisible(.gestures, label: "恢复手势默认设置") {
                        Button("恢复手势默认设置") {
                            session.setGesturesEnabled(true)
                            session.setGestureActionsEnabled(true)
                            session.setGestureTabSwitchEnabled(true)
                            session.setGestureBlockingEnabled(true)
                            session.setAutoHideToolbarEnabled(true)
                        }
                        .accessibilityIdentifier("settings-reset-gestures")
                    }
                }
                .settingsSearchVisible(isVisible(.gestures))

                Section("内容拦截") {
                    if isRowVisible(.blocking, label: "拦截广告与跟踪器") {
                        Toggle(isOn: blockAdsBinding) {
                            Text("拦截广告与跟踪器")
                        }
                        .tint(DesignTokens.accent)
                        .accessibilityIdentifier("settings-block-ads")
                    }
                    if isRowVisible(.blocking, label: "规则强度") {
                        Picker("规则强度", selection: ruleStrengthBinding) {
                            ForEach(RuleStrength.allCases) { strength in
                                Text(strength.label).tag(strength)
                            }
                        }
                        .disabled(!session.settings.blockAds)
                        .accessibilityIdentifier("settings-rule-strength")
                    }
                    if isRowVisible(.blocking, label: "更新拦截规则") {
                        Button {
                            session.updateRemoteRules()
                        } label: {
                            HStack {
                                Text("更新拦截规则")
                                Spacer()
                                if session.isRulesUpdating {
                                    ProgressView()
                                }
                            }
                        }
                        .disabled(session.isRulesUpdating)
                        .accessibilityIdentifier("settings-reload-rules")
                        if session.settings.rulesLastUpdatedAt > 0 {
                            Text("上次加载：\(Self.ruleDateFormatter.string(from: Date(timeIntervalSince1970: session.settings.rulesLastUpdatedAt)))")
                                .font(.caption)
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                    if isRowVisible(.blocking, label: "网站权限与允许列表") {
                        if !session.sitePermissions.isEmpty {
                            ForEach(session.sitePermissions) { entry in
                                sitePermissionRow(entry)
                                    .accessibilityIdentifier("site-permission-\(entry.origin)")
                            }
                            .onDelete { offsets in
                                let origins = offsets.compactMap {
                                    session.sitePermissions.indices.contains($0) ? session.sitePermissions[$0].origin : nil
                                }
                                origins.forEach { session.removeSitePermission($0) }
                            }
                        }
                        if !session.allowedHosts.isEmpty {
                            ForEach(session.allowedHosts, id: \.self) { host in
                                HStack {
                                    Text(host)
                                        .foregroundStyle(DesignTokens.textPrimary)
                                    Spacer()
                                    Button("恢复拦截") {
                                        session.removeAllowedHost(host)
                                    }
                                    .font(.system(size: 13))
                                    .foregroundStyle(DesignTokens.accent)
                                }
                                .accessibilityIdentifier("allowed-host-\(host)")
                            }
                        }
                    }
                }
                .settingsSearchVisible(isVisible(.blocking))

                Section("地址栏") {
                    if isRowVisible(.addressBar, label: "显示搜索建议") {
                        Toggle(isOn: searchSuggestionsBinding) {
                            Text("显示搜索建议")
                        }
                        .tint(DesignTokens.accent)
                        .accessibilityIdentifier("settings-search-suggestions")
                    }
                }
                .settingsSearchVisible(isVisible(.addressBar))

                Section("起始页") {
                    if isRowVisible(.startPage, label: "显示快捷站点") {
                        Toggle("显示快捷站点", isOn: quickSitesEnabledBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-quick-sites")
                        Stepper(value: quickSiteLimitBinding, in: 4...8) {
                            Text("显示数量：\(session.settings.quickSiteLimit)")
                        }
                        .disabled(!session.settings.quickSitesEnabled)
                        .accessibilityIdentifier("settings-quick-site-limit")
                        NavigationLink("管理快捷站点") {
                            QuickSiteManagerView()
                                .environmentObject(session)
                        }
                        .accessibilityIdentifier("settings-manage-quick-sites")
                    }
                    if isRowVisible(.startPage, label: "显示首页背景") {
                        Toggle("显示首页背景", isOn: homeBackgroundEnabledBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-home-background-enabled")
                    }
                    if isRowVisible(.startPage, label: "首页背景") {
                        let isCustomHomeBackground = session.settings.homeBackgroundStyle == .custom
                        Picker("首页背景", selection: homeBackgroundBinding) {
                            ForEach(HomeBackgroundStyle.selectableCases) { style in
                                Text(style.label).tag(style)
                            }
                        }
                        .disabled(!session.settings.homeBackgroundEnabled)
                        .accessibilityIdentifier("settings-home-background")
                        if session.settings.homeBackgroundEnabled && session.settings.homeBackgroundStyle.isBuiltIn {
                            Picker("竖屏图片", selection: homePortraitPresetBinding) {
                                ForEach(HomePortraitBackgroundPreset.allCases) { preset in
                                    Text(preset.label).tag(preset)
                                }
                            }
                            .accessibilityIdentifier("settings-home-portrait-preset")
                            Picker("横屏图片", selection: homeLandscapePresetBinding) {
                                ForEach(HomeLandscapeBackgroundPreset.allCases) { preset in
                                    Text(preset.label).tag(preset)
                                }
                            }
                            .accessibilityIdentifier("settings-home-landscape-preset")
                        }
                        PhotosPicker(selection: $selectedHomePhoto, matching: .images) {
                            Label(
                                isCustomHomeBackground ? "更换自定义照片" : "选择自定义照片",
                                systemImage: "photo"
                            )
                        }
                        .accessibilityIdentifier("settings-home-background-photo")
                        if session.settings.homeBackgroundStyle == .daily && session.isHomeBackgroundLoading {
                            HStack(spacing: 8) {
                                ProgressView()
                                Text("正在更新每日美图…")
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .accessibilityIdentifier("settings-home-background-loading")
                        } else if isCustomHomeBackground && session.homeBackgroundImage == nil {
                            Text("请选择一张照片；图片会保存到应用私有目录。")
                                .font(.caption)
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                }
                .settingsSearchVisible(isVisible(.startPage))

                Section("标签页") {
                    if isRowVisible(.tabs, label: "自动归档") {
                        Picker("自动归档", selection: tabExpiryBinding) {
                            ForEach(TabExpiry.allCases) { expiry in
                                Text(expiry.label).tag(expiry)
                            }
                        }
                        .accessibilityIdentifier("settings-tab-expiry")
                    }
                    if isRowVisible(.tabs, label: "活动网页数量") {
                        Picker("活动网页数量", selection: liveWebViewLimitBinding) {
                            ForEach([1, 2, 4, 6], id: \.self) { value in
                                Text("\(value) 个").tag(value)
                            }
                        }
                        .accessibilityIdentifier("settings-live-webview-limit")
                    }
                    if isRowVisible(.tabs, label: "标签页提醒") {
                        Picker("标签页提醒", selection: tabSoftLimitBinding) {
                            ForEach([8, 12, 20, 40], id: \.self) { value in
                                Text("\(value) 个").tag(value)
                            }
                        }
                        .accessibilityIdentifier("settings-tab-soft-limit")
                    }
                }
                .settingsSearchVisible(isVisible(.tabs))

                Section("书签与历史") {
                    if isRowVisible(.library, label: "书签与历史") {
                        Button("书签与历史") {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.openLibrary(.bookmarks)
                            }
                        }
                        .accessibilityIdentifier("settings-library")
                    }
                    if isRowVisible(.library, label: "历史保留时长") {
                        Picker("历史保留时长", selection: historyRetentionBinding) {
                            ForEach(HistoryRetention.allCases) { retention in
                                Text(retention.label).tag(retention)
                            }
                        }
                        .accessibilityIdentifier("settings-history-retention")
                    }
                    if isRowVisible(.library, label: "导入导出 HTML 书签") {
                        Button("导入 HTML 书签") {
                            isImportingBookmarks = true
                        }
                        .accessibilityIdentifier("settings-import-bookmarks")
                        Button("导出 HTML 书签") {
                            exportDocument = BookmarkHTMLDocument(html: session.bookmarkExportHTML())
                            isExportingBookmarks = true
                        }
                        .accessibilityIdentifier("settings-export-bookmarks")
                    }
                }
                .settingsSearchVisible(isVisible(.library))

                Section("下载") {
                    if isRowVisible(.downloads, label: "下载内容") {
                        Button("下载内容") {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.showsDownloads = true
                            }
                        }
                        .accessibilityIdentifier("settings-downloads")
                    }
                    if isRowVisible(.downloads, label: "同时下载") {
                        Stepper(value: downloadConcurrencyBinding, in: 1...4) {
                            Text("同时下载：\(min(4, max(1, session.settings.downloadConcurrency))) 个")
                        }
                        .accessibilityIdentifier("settings-download-concurrency")
                    }
                    if isRowVisible(.downloads, label: "大文件提醒") {
                        Picker("大文件提醒", selection: largeDownloadThresholdBinding) {
                            ForEach([50, 100, 500, 1000], id: \.self) { value in
                                Text("\(value) MB").tag(value)
                            }
                        }
                        .accessibilityIdentifier("settings-large-download-threshold")
                    }
                    if isRowVisible(.downloads, label: "仅 Wi-Fi 下载") {
                        Toggle("仅 Wi-Fi 下载", isOn: wifiOnlyDownloadsBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-wifi-only-downloads")
                    }
                    if isRowVisible(.downloads, label: "下载完成提醒") {
                        Toggle("下载完成提醒", isOn: downloadNotificationsBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-download-notifications")
                    }
                }
                .settingsSearchVisible(isVisible(.downloads))

                Section("隐私") {
                    if isRowVisible(.privacy, label: "关闭标签时清除 Cookie") {
                        Toggle("关闭标签时清除 Cookie", isOn: clearCookiesOnTabCloseBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-clear-cookies-on-close")
                    }
                    if isRowVisible(.privacy, label: "本机性能与使用统计") {
                        Toggle("本机性能与使用统计", isOn: telemetryBinding)
                            .tint(DesignTokens.accent)
                            .accessibilityIdentifier("settings-telemetry")
                        Text("默认关闭。开启后向 Apple Unified Logging 写入诊断，并将匿名统计事件同步至 ShuYiShu（https://trending.youdroid.top），包含启动、页面耗时、内存告警和操作名称；不记录网址、标题、查询或文章内容，无痕标签始终不记录或上传。")
                            .font(.caption)
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                    if isRowVisible(.privacy, label: "清除浏览数据") {
                        Button("清除浏览数据", role: .destructive) {
                            showsClearBrowsingData = true
                        }
                        .accessibilityIdentifier("settings-clear-data")
                    }
                }
                .settingsSearchVisible(isVisible(.privacy))

                Section("关于") {
                    if isRowVisible(.about, label: "关于卓阅") {
                        Button {
                            showsAbout = true
                        } label: {
                            HStack {
                                Text("关于卓阅")
                                Spacer()
                                Text(AppInformation.versionLabel())
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                        }
                        .accessibilityIdentifier("settings-about")
                    }
                    if isRowVisible(.about, label: "意见反馈") {
                        Button("意见反馈") {
                            showsFeedback = true
                        }
                        .accessibilityIdentifier("settings-feedback")
                    }
                }
                .settingsSearchVisible(isVisible(.about))

                if visibleSections.isEmpty {
                    ContentUnavailableView.search(text: searchQuery)
                        .listRowBackground(Color.clear)
                }
            }
            .searchable(
                text: $searchQuery,
                placement: .navigationBarDrawer(displayMode: .always),
                prompt: "搜索设置"
            )
            .scrollContentBackground(.hidden)
            .background(DesignTokens.pageBackground)
            .navigationTitle("设置")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("完成") { dismiss() }
                        .accessibilityIdentifier("settings-done")
                }
            }
        }
        .fileImporter(
            isPresented: $isImportingBookmarks,
            allowedContentTypes: [.html]
        ) { result in
            handleBookmarkImport(result)
        }
        .fileExporter(
            isPresented: $isExportingBookmarks,
            document: exportDocument,
            contentType: .html,
            defaultFilename: "browser-bookmarks"
        ) { result in
            switch result {
            case .success:
                transferMessage = BookmarkTransferMessage(title: "书签已导出", message: "HTML 文件已保存。")
            case .failure(let error):
                transferMessage = BookmarkTransferMessage(title: "无法导出书签", message: error.localizedDescription)
            }
        }
        .alert(item: $transferMessage) { message in
            Alert(title: Text(message.title), message: Text(message.message), dismissButton: .default(Text("好")))
        }
        .sheet(isPresented: $showsAccount) {
            AccountSheet()
                .environmentObject(session)
        }
        .sheet(isPresented: $showsClearBrowsingData) {
            ClearBrowsingDataSheet()
                .environmentObject(session)
        }
        .sheet(isPresented: $showsFeedback) {
            FeedbackSheet()
        }
        .sheet(isPresented: $showsAbout) {
            AboutSheet(versionLabel: AppInformation.versionLabel())
        }
        .onChange(of: selectedHomePhoto) { _, item in
            guard let item else { return }
            Task {
                defer { selectedHomePhoto = nil }
                guard let data = try? await item.loadTransferable(type: Data.self) else {
                    session.flash("无法读取这张图片")
                    return
                }
                await session.importCustomHomeBackground(data)
            }
        }
        .onAppear {
            customSearchTemplate = session.settings.customSearchTemplate
        }
        .accessibilityIdentifier("settings-sheet")
    }

    private func handleBookmarkImport(_ result: Result<URL, Error>) {
        do {
            let url = try result.get()
            let accessed = url.startAccessingSecurityScopedResource()
            defer {
                if accessed {
                    url.stopAccessingSecurityScopedResource()
                }
            }
            let count = try session.importBookmarks(BookmarkTransfer.readImportData(from: url))
            transferMessage = BookmarkTransferMessage(
                title: "导入完成",
                message: "已导入 \(count) 个新书签。"
            )
        } catch let error as CocoaError where error.code == .userCancelled {
            return
        } catch {
            transferMessage = BookmarkTransferMessage(title: "无法导入书签", message: error.localizedDescription)
        }
    }

    private var visibleSections: Set<SettingsSection> {
        SettingsSearchPolicy.visibleSections(for: searchQuery)
    }

    private func isVisible(_ section: SettingsSection) -> Bool {
        visibleSections.contains(section)
    }

    private func isRowVisible(_ section: SettingsSection, label: String) -> Bool {
        let trimmed = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return true }
        if let initialSection, initialSection == section, trimmed == initialSectionQuery {
            return true
        }
        return SettingsSearchPolicy.entries
            .filter { $0.section == section && $0.label == label }
            .contains { SettingsSearchPolicy.matches($0, query: trimmed) }
    }

    private var showsCurrentSiteDarkModeToggle: Bool {
        let host = WebAppearancePolicy.host(for: session.activeTab?.url ?? "")
        return !host.isEmpty && session.settings.webDarkMode != .light
    }

    private var currentSiteDarkModeExcludedBinding: Binding<Bool> {
        Binding(
            get: { session.isWebDarkModeExcluded(for: session.activeTab?.url ?? "") },
            set: { session.setCurrentSiteDarkModeExcluded($0) }
        )
    }

    private func sitePermissionRow(_ entry: SitePermission) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 12) {
                Text(entry.origin)
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(1)
                Spacer()
                Button(role: .destructive) {
                    session.removeSitePermission(entry.origin)
                } label: {
                    Image(systemName: "trash")
                }
                .buttonStyle(.borderless)
                .accessibilityLabel("移除 \(entry.origin) 的权限设置")
            }

            ForEach(SitePermissionKind.allCases, id: \.self) { kind in
                let decision = entry.decision(for: kind)
                Button {
                    session.toggleSitePermissionDecision(origin: entry.origin, kind: kind)
                } label: {
                    HStack(spacing: 8) {
                        Text(kind.label)
                            .foregroundStyle(DesignTokens.textSecondary)
                        Spacer()
                        Text(decision.label)
                            .foregroundStyle(permissionColor(decision))
                        Image(systemName: "chevron.right")
                            .font(.caption2)
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                    .font(.system(size: 13))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("\(entry.origin) \(kind.label)")
                .accessibilityValue(decision.label)
                .accessibilityHint("双击切换允许或拒绝")
                .accessibilityIdentifier("site-permission-\(entry.origin)-\(kind.rawValue)")
            }
        }
        .padding(.vertical, 4)
    }

    private func permissionColor(_ decision: SitePermissionDecision) -> Color {
        switch decision {
        case .prompt: return DesignTokens.textSecondary
        case .allow: return DesignTokens.accent
        case .deny: return .red
        }
    }

    private func saveCustomSearchTemplate() {
        let trimmed = customSearchTemplate.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.isEmpty || trimmed.contains("%s") else {
            searchTemplateError = "自定义搜索模板必须包含 %s。"
            return
        }
        session.setCustomSearchTemplate(trimmed)
        customSearchTemplate = session.settings.customSearchTemplate
        searchTemplateError = nil
    }

    private var searchSuggestionsBinding: Binding<Bool> {
        Binding(
            get: { session.settings.searchSuggestionsEnabled },
            set: { session.setSearchSuggestionsEnabled($0) }
        )
    }

    private var gesturesEnabledBinding: Binding<Bool> {
        Binding(
            get: { session.settings.gesturesEnabled },
            set: { session.setGesturesEnabled($0) }
        )
    }

    private var gestureTabSwitchBinding: Binding<Bool> {
        Binding(
            get: { session.settings.gestureTabSwitchEnabled },
            set: { session.setGestureTabSwitchEnabled($0) }
        )
    }

    private var gestureActionsBinding: Binding<Bool> {
        Binding(
            get: { session.settings.gestureActionsEnabled },
            set: { session.setGestureActionsEnabled($0) }
        )
    }

    private var gestureBlockingBinding: Binding<Bool> {
        Binding(
            get: { session.settings.gestureBlockingEnabled },
            set: { session.setGestureBlockingEnabled($0) }
        )
    }

    private var autoHideToolbarBinding: Binding<Bool> {
        Binding(
            get: { session.settings.autoHideToolbarEnabled },
            set: { session.setAutoHideToolbarEnabled($0) }
        )
    }

    private var blockAdsBinding: Binding<Bool> {
        Binding(
            get: { session.settings.blockAds },
            set: { session.setBlockAds($0) }
        )
    }

    private var ruleStrengthBinding: Binding<RuleStrength> {
        Binding(
            get: { session.settings.ruleStrength },
            set: { session.setRuleStrength($0) }
        )
    }

    private static let ruleDateFormatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateStyle = .short
        formatter.timeStyle = .short
        return formatter
    }()

    private var appearanceBinding: Binding<AppearanceMode> {
        Binding(
            get: { session.settings.appearance },
            set: { session.setAppearance($0) }
        )
    }

    private var webDarkModeBinding: Binding<WebDarkModePreference> {
        Binding(
            get: { session.settings.webDarkMode },
            set: { session.setWebDarkMode($0) }
        )
    }

    private var minimumFontSizeBinding: Binding<Int> {
        Binding(
            get: { session.settings.minimumFontSize },
            set: { session.setMinimumFontSize($0) }
        )
    }

    private var quickSitesEnabledBinding: Binding<Bool> {
        Binding(
            get: { session.settings.quickSitesEnabled },
            set: { session.setQuickSitesEnabled($0) }
        )
    }

    private var quickSiteLimitBinding: Binding<Int> {
        Binding(
            get: { session.settings.quickSiteLimit },
            set: { session.setQuickSiteLimit($0) }
        )
    }

    private var homeBackgroundBinding: Binding<HomeBackgroundStyle> {
        Binding(
            get: { session.settings.homeBackgroundStyle },
            set: { session.setHomeBackgroundStyle($0) }
        )
    }

    private var homeBackgroundEnabledBinding: Binding<Bool> {
        Binding(
            get: { session.settings.homeBackgroundEnabled },
            set: { session.setHomeBackgroundEnabled($0) }
        )
    }

    private var homePortraitPresetBinding: Binding<HomePortraitBackgroundPreset> {
        Binding(
            get: { session.settings.homePortraitPreset },
            set: { session.setHomePortraitPreset($0) }
        )
    }

    private var homeLandscapePresetBinding: Binding<HomeLandscapeBackgroundPreset> {
        Binding(
            get: { session.settings.homeLandscapePreset },
            set: { session.setHomeLandscapePreset($0) }
        )
    }

    private var tabExpiryBinding: Binding<TabExpiry> {
        Binding(
            get: { session.settings.tabExpiry },
            set: { session.setTabExpiry($0) }
        )
    }

    private var liveWebViewLimitBinding: Binding<Int> {
        Binding(
            get: { session.settings.liveWebViewLimit },
            set: { session.setLiveWebViewLimit($0) }
        )
    }

    private var tabSoftLimitBinding: Binding<Int> {
        Binding(
            get: { session.settings.tabSoftLimit },
            set: { session.setTabSoftLimit($0) }
        )
    }

    private var historyRetentionBinding: Binding<HistoryRetention> {
        Binding(
            get: { session.settings.historyRetention },
            set: { session.setHistoryRetention($0) }
        )
    }

    private var downloadConcurrencyBinding: Binding<Int> {
        Binding(
            get: { min(4, max(1, session.settings.downloadConcurrency)) },
            set: { session.setDownloadConcurrency($0) }
        )
    }

    private var largeDownloadThresholdBinding: Binding<Int> {
        let supported = [50, 100, 500, 1000]
        return Binding(
            get: {
                let current = session.settings.largeDownloadThresholdMB
                return supported.min(by: { abs($0 - current) < abs($1 - current) }) ?? 50
            },
            set: { session.setLargeDownloadThresholdMB($0) }
        )
    }

    private var wifiOnlyDownloadsBinding: Binding<Bool> {
        Binding(
            get: { session.settings.wifiOnlyDownloads },
            set: { session.setWifiOnlyDownloads($0) }
        )
    }

    private var downloadNotificationsBinding: Binding<Bool> {
        Binding(
            get: { session.settings.downloadNotificationsEnabled },
            set: { session.setDownloadNotificationsEnabled($0) }
        )
    }

    private var clearCookiesOnTabCloseBinding: Binding<Bool> {
        Binding(
            get: { session.settings.clearCookiesOnTabClose },
            set: { session.setClearCookiesOnTabClose($0) }
        )
    }

    private var telemetryBinding: Binding<Bool> {
        Binding(
            get: { session.settings.telemetryEnabled },
            set: { session.setTelemetryEnabled($0) }
        )
    }
}

fileprivate extension View {
    @ViewBuilder
    func settingsSearchVisible(_ isVisible: Bool) -> some View {
        if isVisible {
            self
        }
    }
}
