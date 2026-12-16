import SwiftUI

/// One of the alerts RootView can present. SwiftUI honours only one presentation per
/// view, so every alert has to come through a single `.alert(item:)`; separate modifiers
/// on the same view shadow each other.
private enum RootAlert: Identifiable {
    case expiredTabs
    case tabSoftLimit
    case download(DownloadPolicyRequest)
    case insecureSite(SiteSecurityWarning)
    case externalProtocol(ExternalProtocolRequest)
    case pageIssue(PageIssueDiagnostic)

    var id: String {
        switch self {
        case .expiredTabs: return "expired-tabs"
        case .tabSoftLimit: return "tab-soft-limit"
        case let .download(request): return "download-\(request.taskID)"
        case let .insecureSite(warning): return "insecure-site-\(warning.id.uuidString)"
        case let .externalProtocol(request): return "external-protocol-\(request.id)"
        case .pageIssue: return "page-issue"
        }
    }
}

struct RootView: View {
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.openWindow) private var openWindow
    @StateObject private var session: BrowserSession
    private let windowRequest: BrowserWindowRequest?
    @State private var addressText = ""
    @State private var addressSelection = OmniboxSelection.zero
    @State private var addressFocused = false
    @State private var quickSiteEditor: QuickSiteEditorRequest?
    @State private var sidebarPanel: BrowserSidebarPanel = .tabs
    @State private var sidebarVisible = false
    @State private var sidebarPresentation: SidebarPresentation = .unavailable
    @State private var workspaceWidth: CGFloat = 0
    @State private var splitDragStartRatio = 0.5
    @State private var isDraggingSplit = false
    @State private var toolbarHidden = false
    @State private var pageScrollOffsets: [String: CGFloat] = [:]
    @State private var showsPageActions = false
    @State private var showsWideActionMenu = false
    @State private var showsHomeBackgroundPicker = false
    @State private var showsHomePageSettings = false
    @State private var toolbarDragOffset: CGFloat = 0
    @State private var cloudSyncTask: Task<Void, Never>?

    init(windowRequest: BrowserWindowRequest? = nil, isPrimaryWindow: Bool = true) {
        self.windowRequest = windowRequest
        _session = StateObject(
            wrappedValue: BrowserSession(
                windowRequest: windowRequest,
                isPrimaryWindow: isPrimaryWindow
            )
        )
    }

    var body: some View {
        GeometryReader { proxy in
            adaptiveWorkspace(width: proxy.size.width)
                .onAppear { updateLayout(width: proxy.size.width) }
                .onChange(of: proxy.size.width) { _, width in
                    updateLayout(width: width)
                }
        }
        .background(pageBackground)
        .environmentObject(session)
        .preferredColorScheme(preferredColorScheme)
        .fullScreenCover(isPresented: setupRequired) {
            SetupFlowView()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
        }
        .sheet(isPresented: $session.showsSettings, onDismiss: {
            session.settingsInitialSection = nil
        }) {
            SettingsSheet(initialSection: session.settingsInitialSection)
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsDownloads) {
            DownloadSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .fullScreenCover(isPresented: $session.showsArticles) {
            ArticleLibrarySheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
        }
        .sheet(isPresented: $session.showsProPaywall) {
            ProPaywallView()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsSecurityPanel) {
            SiteSecuritySheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsPageSettings) {
            PageDisplaySettingsSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium, .large])
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsBlockPanel) {
            BlockPanelSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium, .large])
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $showsPageActions) {
            PageActionsSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium, .large])
                .presentationDragIndicator(.hidden)
                .presentationBackground(
                    (!isBrowsing && session.settings.homeBackgroundEnabled)
                        ? DesignTokens.homeMenuBackground
                        : DesignTokens.surfacePanel
                )
        }
        .sheet(isPresented: $showsHomeBackgroundPicker) {
            HomeBackgroundPickerSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium])
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.homeMenuBackground)
        }
        .sheet(isPresented: $showsHomePageSettings) {
            HomePageSettingsSheet(
                onOpenBackgroundPicker: {
                    showsHomeBackgroundPicker = true
                },
                onOpenSettings: { section in
                    session.openSettings(section)
                }
            )
            .environmentObject(session)
            .preferredColorScheme(preferredColorScheme)
            .presentationDetents([.medium])
            .presentationDragIndicator(.hidden)
            .presentationBackground(
                session.settings.homeBackgroundEnabled
                    ? DesignTokens.homeMenuBackground
                    : DesignTokens.pageBackground
            )
        }
        .sheet(isPresented: $session.showsShare) {
            ShareSheet(items: session.shareItems)
                .preferredColorScheme(preferredColorScheme)
        }
        .sheet(isPresented: $session.showsLibrary) {
            LibrarySheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsNavigationHistory) {
            NavigationHistorySheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium, .large])
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.pageBackground)
        }
        .sheet(isPresented: $session.showsRecentTabs) {
            RecentTabsSheet()
                .environmentObject(session)
                .preferredColorScheme(preferredColorScheme)
                .presentationDetents([.medium])
                .presentationDragIndicator(.hidden)
                .presentationBackground(DesignTokens.surfacePanel)
        }
        .sheet(item: $session.permissionPrompt, onDismiss: {
            session.denyPermissionIfPending()
        }) { prompt in
            PermissionSheet(
                prompt: prompt,
                onAllow: { session.allowPermission() },
                onDeny: { session.denyPermission() }
            )
            .preferredColorScheme(preferredColorScheme)
            .presentationDetents([.medium])
            .presentationDragIndicator(.hidden)
            .presentationBackground(DesignTokens.surfacePanel)
        }
        .sheet(item: $quickSiteEditor) { request in
            QuickSiteEditorSheet(
                request: request,
                savedItems: session.savedItems,
                history: session.history,
                onSave: session.saveQuickSite
            )
            .preferredColorScheme(preferredColorScheme)
            .presentationDragIndicator(.hidden)
            .presentationBackground(DesignTokens.pageBackground)
        }
        // SwiftUI keeps only one presentation per view, so stacking several `.alert`
        // modifiers here silently disabled every alert but the last of each kind
        // (external protocols, HTTP password warnings, download policy, expired tabs).
        // Funnel them through a single alert instead.
        .alert(item: rootAlertBinding) { alert in
            switch alert {
            case .expiredTabs:
                return Alert(
                    title: Text("恢复过期标签页？"),
                    message: Text("有 \(session.archivedTabs.count) 个标签页超过保留期限。"),
                    primaryButton: .default(Text("恢复")) {
                        session.showsExpiredTabsPrompt = false
                        session.restoreExpiredTabs()
                    },
                    secondaryButton: .cancel(Text("稍后处理")) {
                        session.showsExpiredTabsPrompt = false
                    }
                )
            case .tabSoftLimit:
                return Alert(
                    title: Text("标签页较多"),
                    message: Text("已达到 \(session.settings.tabSoftLimit) 个标签页。可以清理较旧的标签页，也可以继续新建。"),
                    primaryButton: .default(Text("清理旧标签页")) {
                        session.showsTabSoftLimitPrompt = false
                        session.cleanupSoftLimitTabs()
                    },
                    secondaryButton: .cancel(Text("继续新建")) {
                        session.showsTabSoftLimitPrompt = false
                    }
                )
            case let .download(request):
                switch request.reason {
                case .wifiRequired:
                    return Alert(
                        title: Text("需要 Wi-Fi"),
                        message: Text("“\(request.fileName)”将在连接 Wi-Fi 后才能下载。"),
                        dismissButton: .cancel(Text("取消下载")) {
                            session.downloads.cancelPolicy(request.taskID)
                        }
                    )
                case .largeFile:
                    return Alert(
                        title: Text("使用移动网络下载？"),
                        message: Text("“\(request.fileName)”超过大文件提醒阈值。"),
                        primaryButton: .default(Text("继续下载")) {
                            session.downloads.approvePolicy(request.taskID)
                        },
                        secondaryButton: .cancel(Text("取消")) {
                            session.downloads.cancelPolicy(request.taskID)
                        }
                    )
                }
            case let .insecureSite(warning):
                return Alert(
                    title: Text("此页面连接不安全"),
                    message: Text("\(warning.host) 使用未加密的 HTTP 连接。请勿在此页面输入密码或其他敏感信息。"),
                    dismissButton: .default(Text("知道了")) {
                        session.securityWarning = nil
                    }
                )
            case let .externalProtocol(request):
                return Alert(
                    title: Text(request.promptTitle),
                    message: Text(request.promptMessage),
                    primaryButton: .default(Text("打开")) {
                        session.openExternalProtocol(request)
                    },
                    secondaryButton: .cancel(Text("取消")) {
                        session.cancelPendingExternalProtocol()
                    }
                )
            case let .pageIssue(diagnostic):
                return Alert(
                    title: Text("页面问题诊断"),
                    message: Text(diagnostic.summary),
                    primaryButton: .default(Text("复制诊断信息")) {
                        session.copyPageIssueDiagnostic(diagnostic)
                    },
                    secondaryButton: .cancel(Text("取消")) {
                        session.pageIssueDiagnostic = nil
                    }
                )
            }
        }
        .onAppear {
            addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
            session.consumeInboundShares()
            if let windowRequest, session.acceptedWindowRequestID == windowRequest.id {
                BrowserWindowTransfer.acknowledge(windowRequest)
            }
        }
        .task {
            await session.activateConsentedServices()
            triggerConsentedCloudSync()
        }
        .onChange(of: session.activeTabID) { _, _ in
            addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
            toolbarHidden = false
        }
        .onChange(of: session.settings.autoHideToolbarEnabled) { _, enabled in
            if !enabled { toolbarHidden = false }
        }
        .onChange(of: session.activeTab?.url) { _, _ in
            if !addressFocused {
                addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
            }
        }
        .onChange(of: session.activeTab?.failedURL) { _, _ in
            if !addressFocused {
                addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
            }
        }
        .overlay {
            if let jsDialog = session.activeJsDialog {
                JsDialogSheet(dialog: jsDialog) {
                    session.activeJsDialog = nil
                }
            } else if let httpAuth = session.activeHttpAuth {
                HttpAuthSheet(challenge: httpAuth) {
                    session.activeHttpAuth = nil
                }
            }
        }
        .onChange(of: scenePhase) { _, newValue in
            if newValue != .active {
                session.captureActivePageState()
                TelemetryService.shared.handleAppBackgrounded(context: session.telemetryContextForLifecycle())
            } else {
                Task {
                    await session.refreshConsentedForegroundServices()
                    triggerConsentedCloudSync()
                }
                session.consumeInboundShares()
                TelemetryService.shared.handleAppForegrounded(context: session.telemetryContextForLifecycle())
            }
        }
        .onChange(of: session.settings.onboardingCompleted) { _, completed in
            if completed {
                session.consumeInboundShares()
                triggerConsentedCloudSync()
            }
        }
        .focusedSceneValue(\.browserCommandActions, browserCommandActions)
    }

    @ViewBuilder
    private func adaptiveWorkspace(width: CGFloat) -> some View {
        let presentation = AdaptiveWorkspacePolicy.sidebarPresentation(width: Double(width))
        switch presentation {
        case .unavailable:
            browserSurface(workspaceWidth: width)
        case .overlay:
            ZStack(alignment: .trailing) {
                browserSurface(workspaceWidth: width)
                if sidebarVisible {
                    DesignTokens.scrim
                        .ignoresSafeArea()
                        .onTapGesture { sidebarVisible = false }
                    sidebar(width: width)
                        .shadow(color: DesignTokens.shadowSoft, radius: 16, x: -3)
                        .transition(.move(edge: .trailing).combined(with: .opacity))
                }
            }
        case .inline:
            HStack(spacing: 0) {
                browserSurface(workspaceWidth: width)
                if sidebarVisible {
                    sidebar(width: width)
                        .transition(.move(edge: .trailing).combined(with: .opacity))
                }
            }
        }
    }

    private func browserSurface(workspaceWidth: CGFloat) -> some View {
        let isCompact = AdaptiveWorkspacePolicy.sidebarPresentation(width: Double(workspaceWidth)) == .unavailable
        let isCollapsedDock = isCompact && toolbarHidden && session.settings.autoHideToolbarEnabled && isBrowsing
        let isToolbarAutoHidden = toolbarHidden && session.settings.autoHideToolbarEnabled
        let showsCompactDock = isCompact && !addressFocused && !session.showsOverview && !isCollapsedDock
        let floatsHomeDock = showsCompactDock && !isBrowsing
        return GeometryReader { proxy in
            VStack(spacing: 0) {
                if AdaptiveWorkspacePolicy.showsDesktopTabStrip(width: Double(workspaceWidth)) {
                    DesktopTabStrip(
                        availableWidth: proxy.size.width,
                        onOpenBeside: { tabID in
                            withAnimation(.easeInOut(duration: 0.2)) {
                                _ = session.openTabBeside(tabID)
                            }
                        },
                        onMoveToWindow: { tabID in
                            guard let request = session.makeWindowRequest(for: tabID) else { return }
                            openWindow(id: "browser-window", value: request)
                        }
                    )
                }
                if !isCompact {
                    if !isToolbarAutoHidden {
                        addressBar(width: proxy.size.width)
                            .transition(.move(edge: .top).combined(with: .opacity))
                    }
                    if AdaptiveWorkspacePolicy.showsDesktopBookmarkBar(
                        width: Double(workspaceWidth),
                        isFullscreen: isToolbarAutoHidden,
                        bookmarkCount: session.savedItems.count
                    ) {
                        DesktopBookmarkBar()
                    }
                } else if addressFocused && !session.showsOverview {
                    compactAddressEditorBar
                        .transition(.move(edge: .top).combined(with: .opacity))
                }
                if session.showsFind {
                    FindBar()
                }
                if session.activeTab?.isReader == true && !session.showsOverview {
                    ReaderBar(
                        onSaveOffline: { session.captureCurrentArticle() },
                        isSavingOffline: session.activeTab.map { session.articles.capturingURLs.contains($0.url) } ?? false
                    )
                }
                ZStack {
                    pageArea(width: proxy.size.width, workspaceWidth: workspaceWidth)
                    if addressFocused && !session.showsOverview {
                        VStack(spacing: 0) {
                            SuggestionList(
                                suggestions: session.suggestions(for: addressText),
                                onSelect: { item in
                                    addressFocused = false
                                    addressText = displayAddress(item.url)
                                    session.openInActiveTab(item.url)
                                },
                                onComplete: { item in
                                    addressText = item.url
                                    let caret = (item.url as NSString).length
                                    addressSelection = OmniboxSelection(start: caret, end: caret)
                                }
                            )
                            OmniboxShortcutBar(
                                shortcuts: OmniboxShortcutPolicy.shortcuts(
                                    currentHost: URLPolicy.rawHost(session.activeTab?.url ?? "")
                                ),
                                onSelect: applyOmniboxShortcut
                            )
                        }
                    }
                    if session.showsOverview {
                        TabOverview(
                            allowsWorkspaceActions: proxy.size.width >= CGFloat(
                                AdaptiveWorkspacePolicy.mediumMinimumWidth
                            ),
                            onOpenBeside: { tabID in
                                withAnimation(.easeInOut(duration: 0.2)) {
                                    _ = session.openTabBeside(tabID)
                                }
                            },
                            onMoveToWindow: { tabID in
                                guard let request = session.makeWindowRequest(for: tabID) else { return }
                                openWindow(id: "browser-window", value: request)
                            }
                        )
                    }
                    pageOverlays
                    if isCollapsedDock && !addressFocused && !session.showsOverview {
                        VStack {
                            Spacer()
                            CollapsedDockPill(tab: session.activeTab) {
                                withAnimation(.easeOut(duration: 0.2)) {
                                    toolbarHidden = false
                                }
                            }
                            .padding(.bottom, 12)
                        }
                        .transition(.move(edge: .bottom).combined(with: .opacity))
                    }
                    if floatsHomeDock {
                        VStack {
                            Spacer()
                            BrowserDockView(
                                toolbarDragOffset: $toolbarDragOffset,
                                onBeginEditAddress: beginAddressEditing,
                                onOpenActions: { showsPageActions = true },
                                onSwipeGestureEnded: handleToolbarSwipe
                            )
                        }
                        .transition(.move(edge: .bottom).combined(with: .opacity))
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                if showsCompactDock && !floatsHomeDock {
                    BrowserDockView(
                        toolbarDragOffset: $toolbarDragOffset,
                        onBeginEditAddress: beginAddressEditing,
                        onOpenActions: { showsPageActions = true },
                        onSwipeGestureEnded: handleToolbarSwipe
                    )
                    .transition(.move(edge: .bottom).combined(with: .opacity))
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private var pageOverlays: some View {
        ZStack {
            if session.notice != nil || session.visibleDownloadNotice != nil {
                VStack(spacing: 8) {
                    if let notice = session.notice {
                        Text(notice)
                            .font(.system(size: 14))
                            .foregroundStyle(DesignTokens.textPrimary)
                            .padding(.horizontal, 16)
                            .padding(.vertical, 10)
                            .background(DesignTokens.surfacePanel, in: Capsule())
                            .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
                            .shadow(color: DesignTokens.shadowSoft, radius: 8, y: 2)
                            .accessibilityIdentifier("page-notice")
                    }
                    if let downloadNotice = session.visibleDownloadNotice {
                        downloadNoticeBanner(downloadNotice)
                    }
                    Spacer()
                }
                .padding(.top, 16)
                .padding(.horizontal, 16)
            }
            if session.isGeneratingScreenshot {
                ZStack {
                    DesignTokens.scrim
                    VStack(spacing: 10) {
                        ProgressView()
                            .tint(DesignTokens.accent)
                        Text("正在生成长截图…")
                            .font(.subheadline)
                            .foregroundStyle(DesignTokens.textPrimary)
                    }
                    .padding(.horizontal, 22)
                    .padding(.vertical, 18)
                    .background(DesignTokens.surfacePanel, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .stroke(DesignTokens.border, lineWidth: 1)
                    )
                    .shadow(color: DesignTokens.shadowSoft, radius: 12, y: 4)
                }
                .contentShape(Rectangle())
                .accessibilityIdentifier("screenshot-progress")
            }
            if session.pageResumeRequest?.tabID == session.activeTabID && !session.showsOverview {
                VStack {
                    Spacer()
                    PageResumePrompt(
                        onContinue: session.continuePageResume,
                        onStartOver: session.startPageResumeFromTop
                    )
                    .padding(.horizontal, 14)
                    .padding(.bottom, 12)
                }
                .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func sidebar(width: CGFloat) -> some View {
        BrowserWorkspaceSidebar(
            panel: $sidebarPanel,
            onDismiss: {
                withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible = false }
            },
            onOpenBeside: { tabID in
                withAnimation(.easeInOut(duration: 0.2)) { _ = session.openTabBeside(tabID) }
            },
            onOpenWindow: { tabID in
                guard let request = session.makeWindowRequest(for: tabID) else { return }
                openWindow(id: "browser-window", value: request)
            }
        )
        .environmentObject(session)
        .frame(width: CGFloat(AdaptiveWorkspacePolicy.sidebarWidth(width: Double(width))))
    }

    private func updateLayout(width: CGFloat) {
        workspaceWidth = width
        let next = AdaptiveWorkspacePolicy.sidebarPresentation(width: Double(width))
        if next == .unavailable && sidebarPresentation != .unavailable {
            sidebarVisible = false
            session.showsOverview = false
        } else if next == .inline && sidebarPresentation != .inline {
            sidebarVisible = true
        }
        sidebarPresentation = next
    }

    private var pageBackground: Color {
        if session.activeTab?.isReader == true {
            return Color(hex: ReaderTheme.theme(for: session.readerSettings.paper).background)
        }
        return DesignTokens.pageBackground
    }

    @ViewBuilder
    private func pageArea(width: CGFloat, workspaceWidth: CGFloat) -> some View {
        if width >= CGFloat(AdaptiveWorkspacePolicy.mediumMinimumWidth),
           let split = session.splitTabIDs {
            ZStack(alignment: .leading) {
                HStack(spacing: 0) {
                    pageBody(tabID: split.primary, workspaceWidth: workspaceWidth)
                        .frame(width: width * CGFloat(session.paneState.primaryRatio))
                    pageBody(tabID: split.secondary, workspaceWidth: workspaceWidth)
                        .frame(width: width * CGFloat(1 - session.paneState.primaryRatio))
                }
                splitDivider(totalWidth: width)
                    .offset(x: width * CGFloat(session.paneState.primaryRatio) - 14)
            }
            .clipped()
            .accessibilityIdentifier("browser-split-view")
        } else {
            pageBody(tabID: session.activeTabID, workspaceWidth: workspaceWidth)
        }
    }

    @ViewBuilder
    private func pageBody(tabID: String, workspaceWidth: CGFloat) -> some View {
        let tab = session.tab(tabID)
        if URLPolicy.isHomeURL(tab?.url ?? URLPolicy.homeURL) {
            NativeHomeView(
                sites: session.quickSites,
                settings: session.settings,
                backgroundImage: session.homeBackgroundImage,
                siteIcons: session.siteIcons,
                onOpen: { url in
                    session.focusPane(tabID)
                    session.openInActiveTab(url)
                },
                hidePageSettings: QuickSitePolicy.hidesPageSettings(width: Double(workspaceWidth)),
                onAdd: {
                    session.focusPane(tabID)
                    quickSiteEditor = .add
                },
                onEdit: { site in
                    session.focusPane(tabID)
                    quickSiteEditor = .edit(site)
                },
                onRemove: { site in
                    session.focusPane(tabID)
                    session.removeQuickSite(site.id)
                },
                onMove: { sourceID, targetID in
                    session.focusPane(tabID)
                    session.moveVisibleQuickSite(sourceID, to: targetID)
                },
                onSettings: {
                    session.focusPane(tabID)
                    showsHomePageSettings = true
                },
                onOpenBackgroundPicker: {
                    session.focusPane(tabID)
                    showsHomeBackgroundPicker = true
                },
                onBookmarks: {
                    session.focusPane(tabID)
                    session.openLibrary(.bookmarks)
                },
                onHistory: {
                    session.focusPane(tabID)
                    session.openLibrary(.history)
                }
            )
            .overlay {
                paneFocusBorder(tabID: tabID)
                    .allowsHitTesting(false)
            }
        } else if let controller = session.controller(for: tabID) {
            BrowserWebView(
                webView: controller.webView,
                isPageLoading: tab?.isLoading == true,
                isRefreshEnabled: PageRefreshPolicy.isEnabled(
                    isBrowsing: !URLPolicy.isHomeURL(tab?.url ?? URLPolicy.homeURL),
                    isReader: tab?.isReader == true,
                    isLoading: tab?.isLoading == true,
                    hasLoadError: (tab?.loadError ?? .none) != .none
                ),
                onFocus: { session.focusPane(tabID) },
                onScroll: { offset in handlePageScroll(tabID: tabID, offset: offset) },
                onRefresh: { session.refreshPage(tabID: tabID) }
            )
            .id(tabID)
            .overlay {
                ZStack {
                    if let tab, tab.loadError != .none {
                        PageLoadErrorView(
                            kind: tab.loadError,
                            onRetry: {
                                session.focusPane(tabID)
                                session.retryPage(tabID: tabID)
                            },
                            onShowSecurity: {
                                session.focusPane(tabID)
                                session.openSecurityPanel()
                            }
                        )
                    }
                    paneFocusBorder(tabID: tabID)
                        .allowsHitTesting(false)
                }
            }
        } else {
            pageBackground
        }
    }

    private func handlePageScroll(tabID: String, offset: CGFloat) {
        let previous = pageScrollOffsets[tabID] ?? offset
        pageScrollOffsets[tabID] = offset
        guard tabID == session.activeTabID,
              session.settings.autoHideToolbarEnabled,
              !session.showsOverview,
              !URLPolicy.isHomeURL(session.tab(tabID)?.url ?? URLPolicy.homeURL) else {
            return
        }
        let delta = offset - previous
        if offset <= 8 || delta < -4 {
            withAnimation(.easeOut(duration: 0.18)) { toolbarHidden = false }
        } else if offset > 36 && delta > 4 {
            addressFocused = false
            withAnimation(.easeOut(duration: 0.18)) { toolbarHidden = true }
        }
    }

    @ViewBuilder
    private func paneFocusBorder(tabID: String) -> some View {
        if session.isSplitActive && tabID == session.activeTabID {
            Rectangle()
                .stroke(DesignTokens.accent.opacity(0.55), lineWidth: 2)
                .accessibilityHidden(true)
        }
    }

    private func splitDivider(totalWidth: CGFloat) -> some View {
        VStack(spacing: 8) {
            ForEach([0.3, 0.5, 0.7], id: \.self) { ratio in
                Button("\(Int(ratio * 100))") {
                    withAnimation(.easeInOut(duration: 0.2)) { session.setSplitRatio(ratio) }
                }
                .font(.system(size: 10, weight: .medium, design: .rounded))
                .foregroundStyle(DesignTokens.textSecondary)
            }
            Button {
                withAnimation(.easeInOut(duration: 0.2)) { session.closeSplit() }
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            .accessibilityLabel("关闭双栏")
        }
        .frame(width: 28)
        .padding(.vertical, 10)
        .background(DesignTokens.surfacePanel, in: Capsule())
        .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
        .shadow(color: DesignTokens.shadowSoft, radius: 8, y: 2)
        .gesture(
            DragGesture(minimumDistance: 4)
                .onChanged { value in
                    if !isDraggingSplit {
                        splitDragStartRatio = session.paneState.primaryRatio
                        isDraggingSplit = true
                    }
                    session.setSplitRatio(splitDragStartRatio + Double(value.translation.width / max(1, totalWidth)))
                }
                .onEnded { _ in isDraggingSplit = false }
        )
        .accessibilityIdentifier("browser-split-divider")
    }

    private var compactAddressEditorBar: some View {
        HStack(spacing: 10) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 15, weight: .regular))
                    .foregroundStyle(DesignTokens.textSecondary)

                OmniboxTextField(
                    text: $addressText,
                    isFocused: $addressFocused,
                    selection: $addressSelection,
                    placeholder: session.activeTab?.isPrivate == true ? "无痕搜索或输入网址" : "搜索或输入网址",
                    onVisitClipboard: { session.visitClipboardLink() },
                    onCopyLink: { session.copyCurrentLink() },
                    onCloseTab: { session.closeTab(session.activeTabID) },
                    onSubmit: {
                        addressFocused = false
                        session.openInActiveTab(addressText)
                    }
                )
            }
            .padding(.horizontal, 14)
            .frame(height: 44)
            .background(
                DesignTokens.surfaceSubtle,
                in: RoundedRectangle(cornerRadius: 16, style: .continuous)
            )

            Button("取消") {
                cancelAddressEditing()
            }
            .font(.system(size: 15))
            .foregroundStyle(DesignTokens.textSecondary)
            .frame(minHeight: 44)
            .accessibilityIdentifier("omni-cancel")
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .background(session.activeTab?.isPrivate == true ? DesignTokens.surfaceSubtle : DesignTokens.pageBackground)
    }

    private func addressBar(width: CGFloat) -> some View {
        HStack(spacing: 6) {
            if !addressFocused {
                Button {
                    session.goBack()
                } label: {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(canGoBack ? DesignTokens.dockIcon : DesignTokens.textSecondary.opacity(0.45))
                        .frame(width: 32, height: 36)
                }
                .disabled(!canGoBack)
                .accessibilityIdentifier("nav-back")
                .onLongPressGesture {
                    session.openNavigationHistory()
                }

                Button {
                    session.goForward()
                } label: {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 16, weight: .semibold))
                        .foregroundStyle(canGoForward ? DesignTokens.dockIcon : DesignTokens.textSecondary.opacity(0.45))
                        .frame(width: 30, height: 36)
                }
                .disabled(!canGoForward)
                .accessibilityIdentifier("nav-forward")
                .onLongPressGesture {
                    session.openNavigationHistory()
                }
            }

            HStack(spacing: 6) {
                if !addressFocused && isBrowsing {
                    Button {
                        session.openSecurityPanel()
                    } label: {
                        Image(systemName: wideSecuritySymbol)
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(wideSecurityTint)
                    }
                    .accessibilityIdentifier("wide-security-badge")

                    let blocked = session.tabBlockStats[session.activeTabID]?.total ?? 0
                    if blocked > 0 {
                        Button {
                            session.recordActionUsage("blocking")
                            session.showsBlockPanel = true
                        } label: {
                            HStack(spacing: 2) {
                                Image(systemName: "shield.lefthalf.filled")
                                    .font(.system(size: 10, weight: .semibold))
                                Text("\(blocked)")
                                    .font(.system(size: 11, weight: .semibold, design: .rounded))
                                    .monospacedDigit()
                            }
                            .foregroundStyle(DesignTokens.accent)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                        }
                        .accessibilityIdentifier("wide-block-badge")
                    }
                }

                OmniboxTextField(
                    text: $addressText,
                    isFocused: $addressFocused,
                    selection: $addressSelection,
                    placeholder: session.activeTab?.isPrivate == true ? "无痕搜索或输入网址" : "搜索或输入网址",
                    onVisitClipboard: { session.visitClipboardLink() },
                    onCopyLink: { session.copyCurrentLink() },
                    onCloseTab: { session.closeTab(session.activeTabID) },
                    onSubmit: {
                        addressFocused = false
                        session.openInActiveTab(addressText)
                    }
                )
            }
            .padding(.horizontal, 12)
            .frame(height: 36)
            .background(DesignTokens.surfacePanel, in: Capsule())
            .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
            .contextMenu(!addressFocused ? ContextMenu {
                Button {
                    session.visitClipboardLink()
                } label: {
                    Label("访问剪贴板", systemImage: "arrow.right.doc.on.clipboard")
                }
                .accessibilityIdentifier("address-menu-visit-clipboard")

                Button {
                    session.copyCurrentLink()
                } label: {
                    Label("复制链接", systemImage: "doc.on.doc")
                }
                .accessibilityIdentifier("address-menu-copy-link")

                Button(role: .destructive) {
                    session.closeTab(session.activeTabID)
                } label: {
                    Label("关闭当前标签页", systemImage: "xmark")
                }
                .accessibilityIdentifier("address-menu-close-tab")
            } : nil)

            if addressFocused {
                Button("取消") {
                    cancelAddressEditing()
                }
                .font(.system(size: 15))
                .foregroundStyle(DesignTokens.textSecondary)
                .accessibilityIdentifier("omni-cancel")
            } else {
                pageActions(isWide: AdaptiveWorkspacePolicy.usesWideActionMenu(width: Double(width)))

                Button {
                    session.reloadOrStop()
                } label: {
                    Image(systemName: session.activeTab?.isLoading == true ? "xmark" : "arrow.clockwise")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(DesignTokens.dockIcon)
                        .frame(width: 32, height: 36)
                }
                .accessibilityIdentifier("nav-reload")

                Button {
                    session.showsOverview = false
                    if sidebarVisible && sidebarPanel == .history {
                        withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible = false }
                    } else {
                        sidebarPanel = .history
                        withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible = true }
                    }
                } label: {
                    Image(systemName: "clock")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(sidebarVisible && sidebarPanel == .history ? DesignTokens.accent : DesignTokens.dockIcon)
                        .frame(width: 32, height: 36)
                }
                .accessibilityIdentifier("wide-history-button")
                .accessibilityLabel("历史记录")

                Button {
                    if AdaptiveWorkspacePolicy.sidebarPresentation(width: Double(width)) == .unavailable {
                        session.toggleTabOverview()
                    } else {
                        session.showsOverview = false
                        sidebarPanel = .tabs
                        withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible.toggle() }
                    }
                } label: {
                    Text(session.tabs.count > 99 ? ":)" : "\(session.tabs.count)")
                        .font(.system(size: session.tabs.count > 9 ? 11 : 12, weight: .medium, design: .rounded))
                        .monospacedDigit()
                        .foregroundStyle(DesignTokens.dockIcon)
                        .frame(width: 24, height: 24)
                        .overlay(
                            RoundedRectangle(cornerRadius: 7, style: .continuous)
                                .stroke(DesignTokens.dockIcon, lineWidth: 1.6)
                        )
                        .frame(width: 34, height: 36)
                }
                .accessibilityIdentifier("tab-launcher")
                .accessibilityLabel("\(session.tabs.count) 个标签页")
                .onLongPressGesture {
                    session.showsRecentTabs = true
                }
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .offset(x: toolbarDragOffset)
        .background(session.activeTab?.isPrivate == true ? DesignTokens.surfaceSubtle : DesignTokens.pageBackground)
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(DesignTokens.border)
                .frame(height: 1)
        }
        .highPriorityGesture(toolbarSwipeGesture)
    }

    private func pageActions(isWide: Bool) -> some View {
        Button {
            if isWide {
                if sidebarVisible {
                    withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible = false }
                }
                showsWideActionMenu.toggle()
            } else {
                showsPageActions = true
            }
        } label: {
            Image(systemName: "line.3.horizontal")
                .font(.system(size: 16, weight: .medium))
                .foregroundStyle(DesignTokens.dockIcon)
                .frame(width: 32, height: 36)
        }
        .accessibilityIdentifier("page-actions")
        .accessibilityLabel("页面工具")
        .popover(isPresented: $showsWideActionMenu, arrowEdge: .top) {
            WideActionMenu {
                showsWideActionMenu = false
            }
            .environmentObject(session)
            .preferredColorScheme(preferredColorScheme)
            .presentationBackground(DesignTokens.surfacePanel)
        }
        .onLongPressGesture(minimumDuration: 0.45) {
            guard BrowserGesturePolicy.canOpenBlocking(
                settings: session.settings,
                isBrowsing: isBrowsing
            ) else {
                return
            }
            session.recordActionUsage("blocking")
            session.showsBlockPanel = true
        }
    }

    private var toolbarSwipeGesture: some Gesture {
        DragGesture(minimumDistance: (!addressFocused && session.settings.gesturesEnabled) ? 12 : 100_000)
            .onChanged { value in
                guard !addressFocused, session.settings.gesturesEnabled else { return }
                if abs(value.translation.width) > abs(value.translation.height) {
                    toolbarDragOffset = value.translation.width * 0.15
                }
            }
            .onEnded { value in
                withAnimation(.spring(response: 0.25, dampingFraction: 0.8)) {
                    toolbarDragOffset = 0
                }
                handleToolbarSwipe(value)
            }
    }

    private func handleToolbarSwipe(_ value: DragGesture.Value) {
        let activeIndex = session.tabs.firstIndex(where: { $0.id == session.activeTabID }) ?? 0
        let action = BrowserGesturePolicy.toolbarAction(
            translationX: Double(value.translation.width),
            translationY: Double(value.translation.height),
            settings: session.settings,
            isBrowsing: isBrowsing,
            tabCount: session.tabs.count,
            activeTabIndex: activeIndex,
            isEditingAddress: addressFocused
        )
        switch action {
        case .openActions:
            if AdaptiveWorkspacePolicy.usesWideActionMenu(width: Double(workspaceWidth)) {
                if sidebarVisible {
                    withAnimation(.easeInOut(duration: 0.2)) { sidebarVisible = false }
                }
                showsWideActionMenu = true
            } else {
                showsPageActions = true
            }
        case .hideToolbar:
            withAnimation(.easeOut(duration: 0.18)) { toolbarHidden = true }
        case .previousTab:
            if let targetID = SessionPolicy.swipeTargetTabID(session.tabs, activeTabID: session.activeTabID, direction: -1) {
                session.selectTab(targetID)
            }
        case .nextTab:
            if let targetID = SessionPolicy.swipeTargetTabID(session.tabs, activeTabID: session.activeTabID, direction: 1) {
                session.selectTab(targetID)
            }
        case .createTab:
            session.createTab(isPrivate: session.activeTab?.isPrivate ?? false)
        case .none:
            break
        }
    }

    private var wideSecuritySymbol: String {
        switch session.activeTab?.securityState ?? .unknown {
        case .secure: return "lock.fill"
        case .certificateError: return "exclamationmark.triangle.fill"
        case .insecure: return "lock.open.fill"
        case .unknown: return "globe"
        }
    }

    private var wideSecurityTint: Color {
        switch session.activeTab?.securityState ?? .unknown {
        case .secure: return DesignTokens.accentStrong
        case .certificateError: return DesignTokens.danger
        case .insecure: return DesignTokens.danger
        case .unknown: return DesignTokens.dockIcon
        }
    }

    private var isBrowsing: Bool {
        !(session.activeTab.map { URLPolicy.isHomeURL($0.url) } ?? true)
    }

    private var canGoBack: Bool {
        guard let tab = session.activeTab else {
            return false
        }
        return !URLPolicy.isHomeURL(tab.url)
    }

    private var canGoForward: Bool {
        session.activeTab?.canGoForward == true
    }

    private var setupRequired: Binding<Bool> {
        Binding(
            get: { !session.settings.privacyConsentAccepted || !session.settings.onboardingCompleted },
            set: { _ in }
        )
    }

    private var preferredColorScheme: ColorScheme? {
        switch session.settings.appearance {
        case .system: return nil
        case .light: return .light
        case .dark: return .dark
        }
    }

    /// The single alert presentation RootView owns. Sources keep their existing state
    /// properties; this only picks the first pending one and hands it to `.alert(item:)`.
    /// Each alert action clears its own state, because a computed binding cannot rely on
    /// SwiftUI dismissing (and resetting) an `isPresented` flag for us.
    private var rootAlertBinding: Binding<RootAlert?> {
        Binding(
            get: {
                if let request = session.externalProtocolRequest {
                    return .externalProtocol(request)
                }
                if let warning = session.securityWarning {
                    return .insecureSite(warning)
                }
                if let request = session.downloads.policyRequest {
                    return .download(request)
                }
                if session.showsExpiredTabsPrompt {
                    return .expiredTabs
                }
                if session.showsTabSoftLimitPrompt {
                    return .tabSoftLimit
                }
                if let diagnostic = session.pageIssueDiagnostic {
                    return .pageIssue(diagnostic)
                }
                return nil
            },
            set: { _ in }
        )
    }

    private var browserCommandActions: BrowserCommandActions {
        BrowserCommandActions.from(session: session) {
            beginAddressEditing()
        }
    }

    private func triggerConsentedCloudSync() {
        guard AccountService.shared.isLoggedIn,
              session.canActivateConsentedServices,
              cloudSyncTask == nil else {
            return
        }
        cloudSyncTask = Task {
            await CloudSyncService.shared.sync(session: session)
            cloudSyncTask = nil
        }
    }

    private func downloadNoticeBanner(_ notice: DownloadNotice) -> some View {
        let iconName: String = switch notice.kind {
        case .started: "arrow.down.circle.fill"
        case .completed: "checkmark.circle.fill"
        case .failed: "exclamationmark.triangle.fill"
        }
        let iconTint: Color = switch notice.kind {
        case .started, .completed: DesignTokens.accent
        case .failed: DesignTokens.danger
        }
        return HStack(spacing: 10) {
            Image(systemName: iconName)
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(iconTint)
            VStack(alignment: .leading, spacing: 2) {
                Text(notice.kind.label)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(DesignTokens.textPrimary)
                Text(notice.fileName)
                    .font(.system(size: 12))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 6)
            Button("查看") {
                session.openDownloadsFromNotice()
            }
            .font(.system(size: 13, weight: .semibold))
            .foregroundStyle(DesignTokens.accent)
            .accessibilityIdentifier("download-notice-open")
            Button {
                session.dismissDownloadNotice()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .frame(width: 24, height: 24)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("关闭下载提醒")
            .accessibilityIdentifier("download-notice-dismiss")
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .frame(maxWidth: 420)
        .background(DesignTokens.surfacePanel, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .stroke(DesignTokens.border, lineWidth: 1)
        )
        .shadow(color: DesignTokens.shadowSoft, radius: 10, y: 3)
        .accessibilityIdentifier("download-notice-banner")
    }

    private func applyOmniboxShortcut(_ shortcut: OmniboxShortcut) {
        let result = OmniboxShortcutPolicy.apply(
            text: addressText,
            selection: addressSelection,
            shortcut: shortcut
        )
        addressText = result.text
        addressSelection = result.selection
        addressFocused = true
    }

    private func beginAddressEditing() {
        session.showsOverview = false
        addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
        let end = (addressText as NSString).length
        addressSelection = OmniboxSelection(start: 0, end: end)
        addressFocused = true
    }

    private func cancelAddressEditing() {
        addressText = displayAddress(session.activeTab?.displayAddressURL ?? "")
        let caret = (addressText as NSString).length
        addressSelection = OmniboxSelection(start: caret, end: caret)
        addressFocused = false
    }

    private func displayAddress(_ url: String) -> String {
        URLPolicy.isHomeURL(url) ? "" : url
    }
}
