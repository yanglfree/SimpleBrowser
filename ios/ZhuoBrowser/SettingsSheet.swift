import SwiftUI
import PhotosUI
import UniformTypeIdentifiers

private struct BookmarkTransferMessage: Identifiable {
    let id = UUID()
    let title: String
    let message: String
}

private struct SettingsCardRow: Identifiable {
    let id: String
    let view: AnyView

    init<V: View>(id: String, @ViewBuilder content: () -> V) {
        self.id = id
        self.view = AnyView(content())
    }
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
    @State private var showsQuickSiteManager = false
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
            HarmonySheetScaffold(
                title: "设置",
                titleSize: 22,
                showsBottomDivider: false,
                closeAccessibilityIdentifier: "settings-done",
                closeAccessibilityLabel: "完成",
                onClose: { dismiss() }
            ) {
                VStack(spacing: 0) {
                    HarmonySearchField(
                        text: $searchQuery,
                        placeholder: "搜索设置",
                        identifier: "settings-search-input",
                        height: 44,
                        cornerRadius: 12
                    )
                    .padding(.horizontal, 20)
                    .padding(.bottom, 12)

                    HarmonyRowDivider()

                    ScrollView {
                        VStack(spacing: 0) {
                            accountSection
                            proSection
                            appearanceSection
                            searchSection
                            gesturesSection
                            blockingSection
                            addressBarSection
                            startPageSection
                            tabsSection
                            librarySection
                            downloadsSection
                            privacySection
                            aboutSection

                            if visibleSections.isEmpty {
                                HarmonyEmptyState(
                                    title: "没有匹配的设置",
                                    systemImage: "magnifyingglass",
                                    message: "试试搜索其他关键词，例如“外观”、“拦截”或“下载”。"
                                )
                            }
                        }
                        .padding(.horizontal, 20)
                        .padding(.bottom, 32)
                    }
                    .scrollDismissesKeyboard(.interactively)
                }
            }
            .navigationDestination(isPresented: $showsQuickSiteManager) {
                QuickSiteManagerView()
                    .environmentObject(session)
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

    // MARK: - Sections

    @ViewBuilder
    private var accountSection: some View {
        if isVisible(.account) {
            let rows = buildRows { items in
                if isRowVisible(.account, label: "账号与云同步") {
                    items.append(SettingsCardRow(id: "account") {
                        HarmonyDisclosureRow(
                            title: account.isLoggedIn ? (account.currentUser?.displayName ?? "已登录账号") : "登录账号开启多端同步",
                            value: account.isLoggedIn ? "已连接" : "未登录",
                            systemImage: "person.crop.circle.fill"
                        ) {
                            showsAccount = true
                        }
                        .accessibilityIdentifier("settings-account")
                    })
                }
            }
            sectionCard(title: "账号与云同步", topPadding: 16, rows: rows)
        }
    }

    @ViewBuilder
    private var proSection: some View {
        if isVisible(.pro) {
            let rows = buildRows { items in
                if isRowVisible(.pro, label: "卓阅 Pro") {
                    items.append(SettingsCardRow(id: "pro") {
                        Button {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.showsProPaywall = true
                            }
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: "crown.fill")
                                    .font(.system(size: 16, weight: .medium))
                                    .foregroundStyle(DesignTokens.accent)
                                Text(session.pro.isPro ? "Pro 已激活" : "升级卓阅 Pro")
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                    .lineLimit(1)
                                Spacer()
                                if session.pro.isPro {
                                    Image(systemName: "checkmark.seal.fill")
                                        .foregroundStyle(DesignTokens.accent)
                                } else {
                                    Image(systemName: "chevron.right")
                                        .font(.system(size: 12, weight: .semibold))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                }
                            }
                            .frame(minHeight: 56)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("settings-pro")
                    })

                    items.append(SettingsCardRow(id: "support") {
                        Link(destination: AppInformation.supportURL) {
                            HStack(spacing: 12) {
                                Text("联系支持")
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                Spacer()
                                Image(systemName: "arrow.up.right")
                                    .font(.system(size: 12, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .frame(minHeight: 56)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("settings-support")
                    })
                }
            }
            sectionCard(title: "卓阅 Pro", rows: rows)
        }
    }

    @ViewBuilder
    private var appearanceSection: some View {
        if isVisible(.appearance) {
            let rows = buildRows { items in
                if isRowVisible(.appearance, label: "应用外观") {
                    items.append(SettingsCardRow(id: "appearance") {
                        HarmonyMenuRow(title: "应用外观", value: session.settings.appearance.label) {
                            ForEach(AppearanceMode.allCases) { appearance in
                                Button {
                                    appearanceBinding.wrappedValue = appearance
                                } label: {
                                    menuOptionLabel(appearance.label, selected: session.settings.appearance == appearance)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-appearance")
                    })
                }

                if isRowVisible(.appearance, label: "网页外观") {
                    items.append(SettingsCardRow(id: "web-appearance") {
                        HarmonyMenuRow(title: "网页外观", value: session.settings.webDarkMode.label) {
                            ForEach(WebDarkModePreference.allCases) { preference in
                                Button {
                                    webDarkModeBinding.wrappedValue = preference
                                } label: {
                                    menuOptionLabel(preference.label, selected: session.settings.webDarkMode == preference)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-web-appearance")
                    })

                    if showsCurrentSiteDarkModeToggle {
                        items.append(SettingsCardRow(id: "web-dark-mode-current-site") {
                            Toggle("当前网站不使用网页深色模式", isOn: currentSiteDarkModeExcludedBinding)
                                .toggleStyle(.harmony)
                                .accessibilityIdentifier("settings-web-dark-mode-current-site")
                        })
                    }
                }

                if isRowVisible(.appearance, label: "网页最小字号") {
                    items.append(SettingsCardRow(id: "minimum-font-size") {
                        HarmonyMenuRow(title: "网页最小字号", value: "\(session.settings.minimumFontSize) pt") {
                            ForEach([12, 14, 16, 18], id: \.self) { size in
                                Button {
                                    minimumFontSizeBinding.wrappedValue = size
                                } label: {
                                    menuOptionLabel("\(size) pt", selected: session.settings.minimumFontSize == size)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-minimum-font-size")
                    })
                }
            }
            sectionCard(title: "外观", rows: rows)
        }
    }

    @ViewBuilder
    private var searchSection: some View {
        if isVisible(.search) {
            let showTemplate = isRowVisible(.search, label: "自定义搜索模板")
            let rows = buildRows { items in
                if isRowVisible(.search, label: "搜索引擎") {
                    for engine in SearchEngine.allCases {
                        items.append(SettingsCardRow(id: "engine-\(engine.rawValue)") {
                            Button {
                                session.setSearchEngine(engine)
                            } label: {
                                HStack(spacing: 12) {
                                    Text(engine.label)
                                        .font(.system(size: 15))
                                        .foregroundStyle(DesignTokens.textPrimary)
                                    Spacer()
                                    if session.settings.searchEngine == engine {
                                        Image(systemName: "checkmark")
                                            .font(.system(size: 14, weight: .semibold))
                                            .foregroundStyle(DesignTokens.accent)
                                    }
                                }
                                .frame(minHeight: 52)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("search-engine-\(engine.rawValue)")
                        })
                    }
                }

                if showTemplate {
                    items.append(SettingsCardRow(id: "custom-search-template") {
                        VStack(alignment: .leading, spacing: 10) {
                            TextField("https://example.com/search?q=%s", text: $customSearchTemplate)
                                .textInputAutocapitalization(.never)
                                .autocorrectionDisabled()
                                .keyboardType(.URL)
                                .harmonyInputField()
                                .accessibilityIdentifier("settings-custom-search-template")

                            HarmonySecondaryButton(
                                title: "保存自定义搜索模板",
                                role: .standard,
                                height: 42,
                                cornerRadius: 12
                            ) {
                                saveCustomSearchTemplate()
                            }
                            .accessibilityIdentifier("settings-save-search-template")
                        }
                        .padding(.vertical, 12)
                    })
                }
            }
            sectionCard(
                title: "搜索引擎",
                rows: rows,
                footer: showTemplate
                    ? (searchTemplateError ?? "留空使用所选引擎；自定义地址必须包含 %s。g、b、ddg、bing 前缀仍可临时指定引擎。")
                    : nil,
                footerColor: searchTemplateError != nil ? DesignTokens.danger : DesignTokens.textSecondary
            )
        }
    }

    @ViewBuilder
    private var gesturesSection: some View {
        if isVisible(.gestures) {
            let rows = buildRows { items in
                if isRowVisible(.gestures, label: "启用手势") {
                    items.append(SettingsCardRow(id: "gestures-enabled") {
                        Toggle("启用手势", isOn: gesturesEnabledBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-gestures-enabled")
                    })
                }
                if isRowVisible(.gestures, label: "上滑打开页面工具") {
                    items.append(SettingsCardRow(id: "actions-gesture") {
                        Toggle("上滑打开页面工具", isOn: gestureActionsBinding)
                            .toggleStyle(.harmony)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-actions-gesture")
                    })
                }
                if isRowVisible(.gestures, label: "横滑切换标签页") {
                    items.append(SettingsCardRow(id: "tab-switch-gesture") {
                        Toggle("横滑切换标签页", isOn: gestureTabSwitchBinding)
                            .toggleStyle(.harmony)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-tab-switch-gesture")
                    })
                }
                if isRowVisible(.gestures, label: "长按打开内容拦截") {
                    items.append(SettingsCardRow(id: "blocking-gesture") {
                        Toggle("长按打开内容拦截", isOn: gestureBlockingBinding)
                            .toggleStyle(.harmony)
                            .disabled(!session.settings.gesturesEnabled)
                            .accessibilityIdentifier("settings-blocking-gesture")
                    })
                }
                if isRowVisible(.gestures, label: "滚动时自动隐藏工具栏") {
                    items.append(SettingsCardRow(id: "auto-hide-toolbar") {
                        Toggle("滚动时自动隐藏工具栏", isOn: autoHideToolbarBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-auto-hide-toolbar")
                    })
                }
                if isRowVisible(.gestures, label: "恢复手势默认设置") {
                    items.append(SettingsCardRow(id: "reset-gestures") {
                        HarmonyDisclosureRow(
                            title: "恢复手势默认设置",
                            titleColor: DesignTokens.accent,
                            showsChevron: false
                        ) {
                            session.setGesturesEnabled(true)
                            session.setGestureActionsEnabled(true)
                            session.setGestureTabSwitchEnabled(true)
                            session.setGestureBlockingEnabled(true)
                            session.setAutoHideToolbarEnabled(true)
                        }
                        .accessibilityIdentifier("settings-reset-gestures")
                    })
                }
            }
            sectionCard(title: "手势与工具栏", rows: rows)
        }
    }

    @ViewBuilder
    private var blockingSection: some View {
        if isVisible(.blocking) {
            let showReload = isRowVisible(.blocking, label: "更新拦截规则")
            let rows = buildRows { items in
                if isRowVisible(.blocking, label: "拦截广告与跟踪器") {
                    items.append(SettingsCardRow(id: "block-ads") {
                        Toggle("拦截广告与跟踪器", isOn: blockAdsBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-block-ads")
                    })
                }
                if isRowVisible(.blocking, label: "规则强度") {
                    items.append(SettingsCardRow(id: "rule-strength") {
                        HarmonyMenuRow(title: "规则强度", value: session.settings.ruleStrength.label) {
                            ForEach(RuleStrength.allCases) { strength in
                                Button {
                                    ruleStrengthBinding.wrappedValue = strength
                                } label: {
                                    menuOptionLabel(strength.label, selected: session.settings.ruleStrength == strength)
                                }
                            }
                        }
                        .disabled(!session.settings.blockAds)
                        .opacity(session.settings.blockAds ? 1 : 0.45)
                        .accessibilityIdentifier("settings-rule-strength")
                    })
                }
                if showReload {
                    items.append(SettingsCardRow(id: "reload-rules") {
                        Button {
                            session.updateRemoteRules()
                        } label: {
                            HStack(spacing: 12) {
                                Text("更新拦截规则")
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                Spacer()
                                if session.isRulesUpdating {
                                    ProgressView()
                                        .tint(DesignTokens.accent)
                                } else {
                                    Image(systemName: "chevron.right")
                                        .font(.system(size: 12, weight: .semibold))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                }
                            }
                            .frame(minHeight: 56)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .disabled(session.isRulesUpdating)
                        .accessibilityIdentifier("settings-reload-rules")
                    })
                }
                if isRowVisible(.blocking, label: "网站权限与允许列表") {
                    for entry in session.sitePermissions {
                        items.append(SettingsCardRow(id: "perm-\(entry.origin)") {
                            sitePermissionRow(entry)
                                .accessibilityIdentifier("site-permission-\(entry.origin)")
                        })
                    }
                    for host in session.allowedHosts {
                        items.append(SettingsCardRow(id: "allowed-\(host)") {
                            HStack(spacing: 12) {
                                Text(host)
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                    .lineLimit(1)
                                Spacer()
                                Button {
                                    session.removeAllowedHost(host)
                                } label: {
                                    Text("恢复拦截")
                                        .font(.system(size: 13, weight: .medium))
                                        .foregroundStyle(DesignTokens.accent)
                                        .padding(.horizontal, 10)
                                        .padding(.vertical, 6)
                                        .background(DesignTokens.surfaceSubtle, in: Capsule())
                                }
                                .buttonStyle(.plain)
                            }
                            .frame(minHeight: 52)
                            .accessibilityIdentifier("allowed-host-\(host)")
                        })
                    }
                }
            }
            let footer: String? = (showReload && session.settings.rulesLastUpdatedAt > 0)
                ? "上次加载：\(Self.ruleDateFormatter.string(from: Date(timeIntervalSince1970: session.settings.rulesLastUpdatedAt)))"
                : nil
            sectionCard(title: "内容拦截", rows: rows, footer: footer)
        }
    }

    @ViewBuilder
    private var addressBarSection: some View {
        if isVisible(.addressBar) {
            let rows = buildRows { items in
                if isRowVisible(.addressBar, label: "显示搜索建议") {
                    items.append(SettingsCardRow(id: "search-suggestions") {
                        Toggle("显示搜索建议", isOn: searchSuggestionsBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-search-suggestions")
                    })
                }
            }
            sectionCard(title: "地址栏", rows: rows)
        }
    }

    @ViewBuilder
    private var startPageSection: some View {
        if isVisible(.startPage) {
            let showBackgroundSection = isRowVisible(.startPage, label: "首页背景")
            let isCustomHomeBackground = session.settings.homeBackgroundStyle == .custom
            let rows = buildRows { items in
                if isRowVisible(.startPage, label: "显示快捷站点") {
                    items.append(SettingsCardRow(id: "quick-sites") {
                        Toggle("显示快捷站点", isOn: quickSitesEnabledBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-quick-sites")
                    })
                    items.append(SettingsCardRow(id: "quick-site-limit") {
                        HarmonyCountStepperRow(
                            title: "显示数量",
                            value: quickSiteLimitBinding,
                            range: 4...8,
                            step: 1,
                            style: .plusMinus
                        )
                        .disabled(!session.settings.quickSitesEnabled)
                        .opacity(session.settings.quickSitesEnabled ? 1 : 0.45)
                        .accessibilityIdentifier("settings-quick-site-limit")
                    })
                    items.append(SettingsCardRow(id: "manage-quick-sites") {
                        HarmonyDisclosureRow(title: "管理快捷站点") {
                            showsQuickSiteManager = true
                        }
                        .accessibilityIdentifier("settings-manage-quick-sites")
                    })
                }

                if isRowVisible(.startPage, label: "显示首页背景") {
                    items.append(SettingsCardRow(id: "home-background-enabled") {
                        Toggle("显示首页背景", isOn: homeBackgroundEnabledBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-home-background-enabled")
                    })
                }

                if showBackgroundSection {
                    items.append(SettingsCardRow(id: "home-background") {
                        HarmonyMenuRow(title: "首页背景", value: session.settings.homeBackgroundStyle.label) {
                            ForEach(HomeBackgroundStyle.selectableCases) { style in
                                Button {
                                    homeBackgroundBinding.wrappedValue = style
                                } label: {
                                    menuOptionLabel(style.label, selected: session.settings.homeBackgroundStyle == style)
                                }
                            }
                        }
                        .disabled(!session.settings.homeBackgroundEnabled)
                        .opacity(session.settings.homeBackgroundEnabled ? 1 : 0.45)
                        .accessibilityIdentifier("settings-home-background")
                    })

                    if session.settings.homeBackgroundEnabled && session.settings.homeBackgroundStyle.isBuiltIn {
                        items.append(SettingsCardRow(id: "home-portrait-preset") {
                            HarmonyMenuRow(title: "竖屏图片", value: session.settings.homePortraitPreset.label) {
                                ForEach(HomePortraitBackgroundPreset.allCases) { preset in
                                    Button {
                                        homePortraitPresetBinding.wrappedValue = preset
                                    } label: {
                                        menuOptionLabel(preset.label, selected: session.settings.homePortraitPreset == preset)
                                    }
                                }
                            }
                            .accessibilityIdentifier("settings-home-portrait-preset")
                        })

                        items.append(SettingsCardRow(id: "home-landscape-preset") {
                            HarmonyMenuRow(title: "横屏图片", value: session.settings.homeLandscapePreset.label) {
                                ForEach(HomeLandscapeBackgroundPreset.allCases) { preset in
                                    Button {
                                        homeLandscapePresetBinding.wrappedValue = preset
                                    } label: {
                                        menuOptionLabel(preset.label, selected: session.settings.homeLandscapePreset == preset)
                                    }
                                }
                            }
                            .accessibilityIdentifier("settings-home-landscape-preset")
                        })
                    }

                    items.append(SettingsCardRow(id: "home-background-photo") {
                        PhotosPicker(selection: $selectedHomePhoto, matching: .images) {
                            HStack(spacing: 12) {
                                Image(systemName: "photo")
                                    .font(.system(size: 16, weight: .medium))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                Text(isCustomHomeBackground ? "更换自定义照片" : "选择自定义照片")
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                Spacer()
                                Image(systemName: "chevron.right")
                                    .font(.system(size: 12, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .frame(minHeight: 56)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("settings-home-background-photo")
                    })

                    if session.settings.homeBackgroundStyle == .daily && session.isHomeBackgroundLoading {
                        items.append(SettingsCardRow(id: "home-background-loading") {
                            HStack(spacing: 10) {
                                ProgressView()
                                    .tint(DesignTokens.accent)
                                Text("正在更新每日美图…")
                                    .font(.system(size: 14))
                                    .foregroundStyle(DesignTokens.textSecondary)
                                Spacer()
                            }
                            .frame(minHeight: 48)
                            .accessibilityIdentifier("settings-home-background-loading")
                        })
                    }
                }
            }
            let footer: String? = (showBackgroundSection && isCustomHomeBackground && session.homeBackgroundImage == nil)
                ? "请选择一张照片；图片会保存到应用私有目录。"
                : nil
            sectionCard(title: "起始页", rows: rows, footer: footer)
        }
    }

    @ViewBuilder
    private var tabsSection: some View {
        if isVisible(.tabs) {
            let rows = buildRows { items in
                if isRowVisible(.tabs, label: "自动归档") {
                    items.append(SettingsCardRow(id: "tab-expiry") {
                        HarmonyMenuRow(title: "自动归档", value: session.settings.tabExpiry.label) {
                            ForEach(TabExpiry.allCases) { expiry in
                                Button {
                                    tabExpiryBinding.wrappedValue = expiry
                                } label: {
                                    menuOptionLabel(expiry.label, selected: session.settings.tabExpiry == expiry)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-tab-expiry")
                    })
                }
                if isRowVisible(.tabs, label: "活动网页数量") {
                    items.append(SettingsCardRow(id: "live-webview-limit") {
                        HarmonyMenuRow(title: "活动网页数量", value: "\(session.settings.liveWebViewLimit) 个") {
                            ForEach([1, 2, 4, 6], id: \.self) { value in
                                Button {
                                    liveWebViewLimitBinding.wrappedValue = value
                                } label: {
                                    menuOptionLabel("\(value) 个", selected: session.settings.liveWebViewLimit == value)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-live-webview-limit")
                    })
                }
                if isRowVisible(.tabs, label: "标签页提醒") {
                    items.append(SettingsCardRow(id: "tab-soft-limit") {
                        HarmonyMenuRow(title: "标签页提醒", value: "\(session.settings.tabSoftLimit) 个") {
                            ForEach([8, 12, 20, 40], id: \.self) { value in
                                Button {
                                    tabSoftLimitBinding.wrappedValue = value
                                } label: {
                                    menuOptionLabel("\(value) 个", selected: session.settings.tabSoftLimit == value)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-tab-soft-limit")
                    })
                }
            }
            sectionCard(title: "标签页", rows: rows)
        }
    }

    @ViewBuilder
    private var librarySection: some View {
        if isVisible(.library) {
            let rows = buildRows { items in
                if isRowVisible(.library, label: "书签与历史") {
                    items.append(SettingsCardRow(id: "library") {
                        HarmonyDisclosureRow(title: "书签与历史") {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.openLibrary(.bookmarks)
                            }
                        }
                        .accessibilityIdentifier("settings-library")
                    })
                }
                if isRowVisible(.library, label: "历史保留时长") {
                    items.append(SettingsCardRow(id: "history-retention") {
                        HarmonyMenuRow(title: "历史保留时长", value: session.settings.historyRetention.label) {
                            ForEach(HistoryRetention.allCases) { retention in
                                Button {
                                    historyRetentionBinding.wrappedValue = retention
                                } label: {
                                    menuOptionLabel(retention.label, selected: session.settings.historyRetention == retention)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-history-retention")
                    })
                }
                if isRowVisible(.library, label: "导入导出 HTML 书签") {
                    items.append(SettingsCardRow(id: "import-bookmarks") {
                        HarmonyDisclosureRow(title: "导入 HTML 书签") {
                            isImportingBookmarks = true
                        }
                        .accessibilityIdentifier("settings-import-bookmarks")
                    })
                    items.append(SettingsCardRow(id: "export-bookmarks") {
                        HarmonyDisclosureRow(title: "导出 HTML 书签") {
                            exportDocument = BookmarkHTMLDocument(html: session.bookmarkExportHTML())
                            isExportingBookmarks = true
                        }
                        .accessibilityIdentifier("settings-export-bookmarks")
                    })
                }
            }
            sectionCard(title: "书签与历史", rows: rows)
        }
    }

    @ViewBuilder
    private var downloadsSection: some View {
        if isVisible(.downloads) {
            let rows = buildRows { items in
                if isRowVisible(.downloads, label: "下载内容") {
                    items.append(SettingsCardRow(id: "downloads") {
                        HarmonyDisclosureRow(title: "下载内容") {
                            session.showsSettings = false
                            DispatchQueue.main.async {
                                session.showsDownloads = true
                            }
                        }
                        .accessibilityIdentifier("settings-downloads")
                    })
                }
                if isRowVisible(.downloads, label: "同时下载") {
                    items.append(SettingsCardRow(id: "download-concurrency") {
                        HarmonyCountStepperRow(
                            title: "同时下载",
                            value: downloadConcurrencyBinding,
                            range: 1...4,
                            step: 1,
                            unit: " 个",
                            style: .plusMinus
                        )
                        .accessibilityIdentifier("settings-download-concurrency")
                    })
                }
                if isRowVisible(.downloads, label: "大文件提醒") {
                    items.append(SettingsCardRow(id: "large-download-threshold") {
                        HarmonyMenuRow(title: "大文件提醒", value: "\(largeDownloadThresholdBinding.wrappedValue) MB") {
                            ForEach([50, 100, 500, 1000], id: \.self) { value in
                                Button {
                                    largeDownloadThresholdBinding.wrappedValue = value
                                } label: {
                                    menuOptionLabel("\(value) MB", selected: largeDownloadThresholdBinding.wrappedValue == value)
                                }
                            }
                        }
                        .accessibilityIdentifier("settings-large-download-threshold")
                    })
                }
                if isRowVisible(.downloads, label: "仅 Wi-Fi 下载") {
                    items.append(SettingsCardRow(id: "wifi-only-downloads") {
                        Toggle("仅 Wi-Fi 下载", isOn: wifiOnlyDownloadsBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-wifi-only-downloads")
                    })
                }
                if isRowVisible(.downloads, label: "下载完成提醒") {
                    items.append(SettingsCardRow(id: "download-notifications") {
                        Toggle("下载完成提醒", isOn: downloadNotificationsBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-download-notifications")
                    })
                }
            }
            sectionCard(title: "下载", rows: rows)
        }
    }

    @ViewBuilder
    private var privacySection: some View {
        if isVisible(.privacy) {
            let showTelemetry = isRowVisible(.privacy, label: "本机性能与使用统计")
            let rows = buildRows { items in
                if isRowVisible(.privacy, label: "关闭标签时清除 Cookie") {
                    items.append(SettingsCardRow(id: "clear-cookies-on-close") {
                        Toggle("关闭标签时清除 Cookie", isOn: clearCookiesOnTabCloseBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-clear-cookies-on-close")
                    })
                }
                if showTelemetry {
                    items.append(SettingsCardRow(id: "telemetry") {
                        Toggle("本机性能与使用统计", isOn: telemetryBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("settings-telemetry")
                    })
                }
                if isRowVisible(.privacy, label: "清除浏览数据") {
                    items.append(SettingsCardRow(id: "clear-data") {
                        HarmonyDisclosureRow(
                            title: "清除浏览数据",
                            titleColor: DesignTokens.danger
                        ) {
                            showsClearBrowsingData = true
                        }
                        .accessibilityIdentifier("settings-clear-data")
                    })
                }
            }
            let footer: String? = showTelemetry
                ? "默认关闭。开启后向 Apple Unified Logging 写入诊断，并将匿名统计事件同步至 ShuYiShu（https://trending.youdroid.top），包含启动、页面耗时、内存告警和操作名称；不记录网址、标题、查询或文章内容，无痕标签始终不记录或上传。"
                : nil
            sectionCard(title: "隐私", rows: rows, footer: footer)
        }
    }

    @ViewBuilder
    private var aboutSection: some View {
        if isVisible(.about) {
            let rows = buildRows { items in
                if isRowVisible(.about, label: "关于卓阅") {
                    items.append(SettingsCardRow(id: "about") {
                        HarmonyDisclosureRow(
                            title: "关于卓阅",
                            value: AppInformation.versionLabel()
                        ) {
                            showsAbout = true
                        }
                        .accessibilityIdentifier("settings-about")
                    })
                }
                if isRowVisible(.about, label: "意见反馈") {
                    items.append(SettingsCardRow(id: "feedback") {
                        HarmonyDisclosureRow(title: "意见反馈") {
                            showsFeedback = true
                        }
                        .accessibilityIdentifier("settings-feedback")
                    })
                }
            }
            sectionCard(title: "关于", rows: rows)
        }
    }

    // MARK: - Section & Row Helpers

    private func buildRows(_ build: (inout [SettingsCardRow]) -> Void) -> [SettingsCardRow] {
        var rows: [SettingsCardRow] = []
        build(&rows)
        return rows
    }

    @ViewBuilder
    private func sectionCard(
        title: String,
        topPadding: CGFloat = 20,
        rows: [SettingsCardRow],
        footer: String? = nil,
        footerColor: Color = DesignTokens.textSecondary
    ) -> some View {
        if !rows.isEmpty {
            HarmonyGroupLabel(title, topPadding: topPadding)
            HarmonySectionCard {
                ForEach(Array(rows.enumerated()), id: \.element.id) { index, row in
                    if index > 0 {
                        HarmonyRowDivider()
                    }
                    row.view
                }
            }
            if let footer, !footer.isEmpty {
                Text(footer)
                    .font(.system(size: 12))
                    .foregroundStyle(footerColor)
                    .lineSpacing(3)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 4)
                    .padding(.top, 6)
            }
        }
    }

    @ViewBuilder
    private func menuOptionLabel(_ text: String, selected: Bool) -> some View {
        if selected {
            Label(text, systemImage: "checkmark")
        } else {
            Text(text)
        }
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
                    .font(.system(size: 15, weight: .medium))
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(1)
                Spacer()
                Button {
                    session.removeSitePermission(entry.origin)
                } label: {
                    Image(systemName: "trash")
                        .font(.system(size: 14))
                        .foregroundStyle(DesignTokens.danger)
                        .frame(width: 32, height: 32)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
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
                    .frame(minHeight: 32)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("\(entry.origin) \(kind.label)")
                .accessibilityValue(decision.label)
                .accessibilityHint("双击切换允许或拒绝")
                .accessibilityIdentifier("site-permission-\(entry.origin)-\(kind.rawValue)")
            }
        }
        .padding(.vertical, 10)
    }

    private func permissionColor(_ decision: SitePermissionDecision) -> Color {
        switch decision {
        case .prompt: return DesignTokens.textSecondary
        case .allow: return DesignTokens.accent
        case .deny: return DesignTokens.danger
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
