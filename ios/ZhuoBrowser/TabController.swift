import Foundation
import UIKit
import WebKit

final class TabController: NSObject, WKNavigationDelegate, WKUIDelegate {
    let id: String
    let isPrivate: Bool
    let webView: WKWebView
    weak var session: BrowserSession?
    /// Popup tabs receive the opener's `WKUserContentController`, so only the tab that
    /// created it may add/remove handlers, scripts or content rule lists on it.
    private let ownsUserContentController: Bool
    private var installedRuleLists: Set<String>
    private var navigationStartedAt: TimeInterval?
    private var kvoObservations: [NSKeyValueObservation] = []
    var networkAvailabilityProvider: (() -> Bool?)?

    init(
        tab: BrowserTab,
        session: BrowserSession,
        dataStore: WKWebsiteDataStore,
        popupConfiguration: WKWebViewConfiguration? = nil
    ) {
        self.id = tab.id
        self.isPrivate = tab.isPrivate
        let configuration: WKWebViewConfiguration
        let isPopup = popupConfiguration != nil
        self.ownsUserContentController = !isPopup
        if let popupConfiguration {
            WebKernel.configure(
                popupConfiguration,
                blockAds: session.adsBlockEnabled(for: tab.url),
                minimumFontSize: session.settings.minimumFontSize,
                inheritsUserContent: true
            )
            configuration = popupConfiguration
        } else {
            configuration = WebKernel.makeConfiguration(
                isPrivate: tab.isPrivate,
                dataStore: dataStore,
                blockAds: session.adsBlockEnabled(for: tab.url),
                minimumFontSize: session.settings.minimumFontSize
            )
        }
        var pageStateMessageHandler: WeakScriptMessageHandler?
        var securityMessageHandler: WeakScriptMessageHandler?
        if !isPopup {
            let stateHandler = WeakScriptMessageHandler()
            let securityHandler = WeakScriptMessageHandler()
            configuration.userContentController.add(
                stateHandler,
                contentWorld: .defaultClient,
                name: PageStatePolicy.messageHandlerName
            )
            configuration.userContentController.addUserScript(
                WKUserScript(
                    source: PageStatePolicy.formDraftWatcherScript,
                    injectionTime: .atDocumentStart,
                    forMainFrameOnly: true,
                    in: .defaultClient
                )
            )
            configuration.userContentController.add(
                securityHandler,
                name: SiteSecurityPolicy.messageHandlerName
            )
            pageStateMessageHandler = stateHandler
            securityMessageHandler = securityHandler
        }
        self.installedRuleLists = WebKernel.installedRuleLists(from: configuration)
        self.webView = WKWebView(frame: .zero, configuration: configuration)
        self.session = session
        super.init()
        pageStateMessageHandler?.delegate = self
        securityMessageHandler?.delegate = self
        TabControllerRegistry.shared.register(self, for: webView)
        webView.navigationDelegate = self
        webView.uiDelegate = self
        webView.allowsBackForwardNavigationGestures = true
        setupObservers()
        applyUserAgent(isDesktop: tab.isDesktop)
        applyWebAppearance(for: tab.url)
        if !isPopup && !URLPolicy.isHomeURL(tab.url) {
            let target = tab.isDesktop ? URLPolicy.desktopURL(for: tab.url) : tab.url
            load(target, rewriteDesktop: false)
        }
    }

    deinit {
        kvoObservations.forEach { $0.invalidate() }
        kvoObservations.removeAll()
        // Handlers are deliberately left in place: a popup shares this controller, and
        // its handler wrappers only hold weak references, so removing them here would
        // silently blind a popup whose opener was closed first.
        TabControllerRegistry.shared.remove(webView)
    }

    private func setupObservers() {
        kvoObservations = [
            webView.observe(\.estimatedProgress, options: [.new]) { [weak self] webView, _ in
                let rawProgress = webView.estimatedProgress
                DispatchQueue.main.async {
                    guard let self, let session = self.session,
                          let current = session.tab(self.id),
                          !URLPolicy.isHomeURL(current.url),
                          Self.shouldApplyObservedProgress(rawProgress, isLoading: current.isLoading) else {
                        return
                    }
                    let nextProgress = Self.clampedProgress(rawProgress)
                    if current.progress != nextProgress {
                        session.update(tabID: self.id) { tab in
                            tab.progress = nextProgress
                        }
                    }
                }
            },
            webView.observe(\.url, options: [.new]) { [weak self] webView, _ in
                let rawURL = webView.url?.absoluteString
                let hasOnlySecureContent = webView.hasOnlySecureContent
                DispatchQueue.main.async {
                    guard let self, let session = self.session,
                          let current = session.tab(self.id),
                          Self.shouldSyncObservedURL(rawURL, currentTabURL: current.url),
                          let observedURL = rawURL?.trimmingCharacters(in: .whitespacesAndNewlines) else {
                        return
                    }
                    let nextSecurity = SiteSecurityPolicy.state(
                        for: observedURL,
                        hasOnlySecureContent: hasOnlySecureContent
                    )
                    if current.url != observedURL || current.securityState != nextSecurity {
                        session.update(tabID: self.id) { tab in
                            tab.url = observedURL
                            tab.securityState = nextSecurity
                        }
                    }
                }
            },
            webView.observe(\.title, options: [.new]) { [weak self] webView, _ in
                let rawTitle = webView.title
                DispatchQueue.main.async {
                    guard let self, let session = self.session,
                          let current = session.tab(self.id),
                          !URLPolicy.isHomeURL(current.url),
                          let title = rawTitle?.trimmingCharacters(in: .whitespacesAndNewlines),
                          !title.isEmpty,
                          current.title != title else {
                        return
                    }
                    session.update(tabID: self.id) { tab in
                        tab.title = title
                    }
                }
            },
            webView.observe(\.canGoBack, options: [.new]) { [weak self] webView, _ in
                let nextCanGoBack = webView.canGoBack
                DispatchQueue.main.async {
                    guard let self, let session = self.session,
                          let current = session.tab(self.id),
                          !URLPolicy.isHomeURL(current.url),
                          current.canGoBack != nextCanGoBack else {
                        return
                    }
                    session.update(tabID: self.id) { tab in
                        tab.canGoBack = nextCanGoBack
                    }
                }
            },
            webView.observe(\.canGoForward, options: [.new]) { [weak self] webView, _ in
                let nextCanGoForward = webView.canGoForward
                DispatchQueue.main.async {
                    guard let self, let session = self.session,
                          let current = session.tab(self.id),
                          !URLPolicy.isHomeURL(current.url),
                          current.canGoForward != nextCanGoForward else {
                        return
                    }
                    session.update(tabID: self.id) { tab in
                        tab.canGoForward = nextCanGoForward
                    }
                }
            }
        ]
    }

    static func clampedProgress(_ value: Double) -> Double {
        guard value.isFinite else { return 0 }
        return min(1, max(0, value))
    }

    static func shouldApplyObservedProgress(_ value: Double, isLoading: Bool) -> Bool {
        guard isLoading else { return false }
        return value.isFinite
    }

    static func shouldSyncObservedURL(_ rawURL: String?, currentTabURL: String) -> Bool {
        guard let trimmed = rawURL?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty,
              trimmed.lowercased() != "about:blank",
              !URLPolicy.isHomeURL(trimmed),
              !URLPolicy.isHomeURL(currentTabURL) else {
            return false
        }
        return true
    }

    func load(_ raw: String, rewriteDesktop: Bool = true) {
        var address = URLPolicy.normalizeAddress(
            raw,
            engine: session?.settings.searchEngine ?? .bing,
            customTemplate: session?.settings.customSearchTemplate ?? ""
        )
        let desktop = session?.tab(id)?.isDesktop == true
        if rewriteDesktop && desktop {
            address = URLPolicy.desktopURL(for: address)
        }
        session?.update(tabID: id) { tab in
            tab.url = address
            tab.failedURL = ""
            tab.loadError = .none
            tab.lastVisitedAt = Date().timeIntervalSince1970
            tab.isReader = false
        }
        if URLPolicy.isHomeURL(address) {
            if let session {
                session.returnTabToHome(id)
            } else {
                webView.stopLoading()
            }
            return
        }
        guard let url = URL(string: address) else {
            return
        }
        applyUserAgent(isDesktop: desktop)
        webView.load(URLRequest(url: url))
    }

    func goBack() {
        if webView.canGoBack {
            webView.goBack()
            return
        }
        if let session {
            session.returnTabToHome(id)
        } else {
            load(URLPolicy.homeURL)
        }
    }

    func goForward() {
        guard webView.canGoForward else {
            return
        }
        webView.goForward()
    }

    func navigationHistory() -> [NavigationHistoryEntry] {
        let back = webView.backForwardList.backList.reversed().enumerated().map { index, item in
            NavigationHistoryEntry(
                title: item.title ?? URLPolicy.displayHost(item.url.absoluteString),
                url: item.url.absoluteString,
                offset: -(index + 1),
                direction: .back
            )
        }
        let forward = webView.backForwardList.forwardList.enumerated().map { index, item in
            NavigationHistoryEntry(
                title: item.title ?? URLPolicy.displayHost(item.url.absoluteString),
                url: item.url.absoluteString,
                offset: index + 1,
                direction: .forward
            )
        }
        return back + forward
    }

    func navigateHistory(to offset: Int) {
        guard offset != 0, let item = webView.backForwardList.item(at: offset) else {
            return
        }
        webView.go(to: item)
    }

    @discardableResult
    func reload() -> Bool {
        if URLPolicy.isHomeURL(session?.tab(id)?.url ?? "") {
            return false
        }
        return webView.reload() != nil
    }

    func stop() {
        webView.stopLoading()
        session?.update(tabID: id) { tab in
            tab.isLoading = false
            tab.canGoBack = webView.canGoBack
            tab.canGoForward = webView.canGoForward
        }
    }

    func applyUserAgent(isDesktop: Bool) {
        webView.customUserAgent = isDesktop ? WebKernel.desktopUserAgent : nil
    }

    func applyWebAppearance(for rawURL: String? = nil) {
        guard let session else {
            return
        }
        let url = rawURL ?? session.tab(id)?.url ?? ""
        webView.configuration.preferences.minimumFontSize = CGFloat(session.settings.minimumFontSize)
        webView.pageZoom = CGFloat(session.zoomPercent(for: url)) / 100
        let siteControl = BlockingPolicy.siteControl(for: url, controls: session.settings.siteControls)
        if siteControl.darkMode == .inherit, session.isWebDarkModeExcluded(for: url) {
            webView.overrideUserInterfaceStyle = .light
            return
        }
        switch session.effectiveSiteControl(for: url).webDarkMode {
        case .system:
            webView.overrideUserInterfaceStyle = .unspecified
        case .light:
            webView.overrideUserInterfaceStyle = .light
        case .dark:
            webView.overrideUserInterfaceStyle = .dark
        }
    }

    func applyDesktopViewportIfNeeded() {
        guard session?.tab(id)?.isDesktop == true,
              let script = WebKernel.loadScript(named: "desktop-viewport") else {
            return
        }
        webView.evaluateJavaScript(script, completionHandler: nil)
    }

    func applyReader(
        settings: ReaderSettings,
        reportTelemetry: Bool = true,
        completion: @escaping (Bool) -> Void
    ) {
        let theme = ReaderTheme.theme(for: settings.paper)
        let script = ReaderScripts.apply(
            fontSize: settings.fontSize,
            lineHeightCSS: settings.lineHeightCSS,
            paperBackground: theme.background,
            bodyColor: theme.body,
            titleColor: theme.title,
            accentColor: theme.accent
        )
        webView.evaluateJavaScript(script) { [weak self] result, _ in
            let payload = Self.jsonObject(from: result)
            let status = payload?["status"] as? String
            let report = ReaderExtractionReport.parse(from: result)
            DispatchQueue.main.async {
                if reportTelemetry, let self, let session = self.session {
                    TelemetryService.shared.reportReaderExtraction(
                        report,
                        context: session.telemetryContextForTab(self.id)
                    )
                }
                completion(status == "reader")
            }
        }
    }

    func exitReader(completion: (() -> Void)? = nil) {
        webView.evaluateJavaScript(ReaderScripts.exit) { _, _ in
            DispatchQueue.main.async {
                completion?()
            }
        }
    }

    func currentScrollPosition() -> Double {
        max(0, webView.scrollView.contentOffset.y)
    }

    func captureLongScreenshot() async throws -> LongScreenshotResult {
        try await LongScreenshotService.capture(webView, isReader: session?.tab(id)?.isReader == true)
    }

    func captureFormDraft(completion: @escaping (String) -> Void) {
        webView.evaluateJavaScript(
            PageStatePolicy.captureFormDraftScript,
            in: nil,
            in: .defaultClient
        ) { result in
            let raw = (try? result.get()) as? String ?? ""
            DispatchQueue.main.async {
                completion(raw)
            }
        }
    }

    func restoreScrollPosition(_ position: Double) {
        let offset = CGPoint(x: 0, y: max(0, position))
        webView.scrollView.setContentOffset(offset, animated: false)
        webView.evaluateJavaScript(PageStatePolicy.restoreScrollScript(position: position), completionHandler: nil)
    }

    func restoreFormDraft(_ draft: String) {
        guard let script = PageStatePolicy.restoreFormDraftScript(draft) else {
            return
        }
        webView.evaluateJavaScript(script, completionHandler: nil)
    }

    func countMatches(_ query: String, completion: @escaping (Int) -> Void) {
        webView.evaluateJavaScript(ReaderScripts.findCount(query)) { result, _ in
            if let value = result as? String, let count = Int(value) {
                completion(count)
                return
            }
            if let value = result as? Int {
                completion(value)
                return
            }
            completion(0)
        }
    }

    func find(_ query: String, backwards: Bool, completion: @escaping (Bool) -> Void) {
        let configuration = WKFindConfiguration()
        configuration.backwards = backwards
        configuration.wraps = true
        configuration.caseSensitive = false
        webView.find(query, configuration: configuration) { result in
            completion(result.matchFound)
        }
    }

    func applyContentBlocker(for url: String? = nil) {
        // The popup shares the opener's rule lists; mutating them here would strip the
        // opener's blocking (or duplicate lists) for the opener's whole tab.
        guard ownsUserContentController else { return }
        let controller = webView.configuration.userContentController
        let target = url ?? session?.tab(id)?.url ?? ""
        if session?.adsBlockEnabled(for: target) != true {
            controller.removeAllContentRuleLists()
            installedRuleLists = []
            WebKernel.storeInstalledRuleLists([], on: webView.configuration)
            return
        }
        var installed = installedRuleLists
        ContentBlocker.shared.install(on: controller, installed: &installed)
        installedRuleLists = installed
        WebKernel.storeInstalledRuleLists(installed, on: webView.configuration)
    }

    func replaceContentBlockerLists() {
        guard ownsUserContentController else { return }
        let controller = webView.configuration.userContentController
        controller.removeAllContentRuleLists()
        installedRuleLists = []
        WebKernel.storeInstalledRuleLists([], on: webView.configuration)
        applyContentBlocker()
    }

    func runObservableBlockingPass(for rawURL: String) {
        guard let session, !session.isBlockingAllowListed(for: rawURL) else { return }
        let control = session.effectiveSiteControl(for: rawURL)
        if control.trackerBlockingEnabled, let script = WebKernel.loadScript(named: "tracker-block") {
            webView.evaluateJavaScript(script) { [weak self] result, _ in
                guard let self, let payload = Self.jsonObject(from: result) else { return }
                let stats = BlockStats(
                    trackers: Self.integer(payload["trackers"]),
                    malicious: Self.integer(payload["malicious"])
                )
                let resources = BlockObservationPolicy.resources(from: payload["resources"])
                DispatchQueue.main.async {
                    self.session?.recordObservedBlocking(
                        tabID: self.id,
                        url: rawURL,
                        stats: stats,
                        resources: resources
                    )
                }
            }
        }
        if control.cosmeticCleanupEnabled {
            let name = session.settings.ruleStrength == .strict
                ? "content-cleanup-strict"
                : "content-cleanup-standard"
            if let script = WebKernel.loadScript(named: name) {
                webView.evaluateJavaScript(script) { [weak self] result, _ in
                    guard let self, let payload = Self.jsonObject(from: result) else { return }
                    let stats = BlockStats(
                        ads: Self.integer(payload["ads"]),
                        popups: Self.integer(payload["popups"]),
                        cookieBanners: Self.integer(payload["cookieBanners"])
                    )
                    DispatchQueue.main.async {
                        self.session?.recordObservedBlocking(tabID: self.id, url: rawURL, stats: stats)
                    }
                }
            }
            if let shadowScript = ContentBlocker.shared.shadowCosmeticScript(for: rawURL) {
                webView.evaluateJavaScript(shadowScript) { [weak self] result, _ in
                    guard let self, let payload = Self.jsonObject(from: result) else { return }
                    let hidden = Self.integer(payload["hidden"])
                    guard hidden > 0 else { return }
                    let stats = BlockStats(ads: hidden)
                    DispatchQueue.main.async {
                        self.session?.recordObservedBlocking(tabID: self.id, url: rawURL, stats: stats)
                    }
                }
            }
        }
    }

    /// Handles page-state and security messages for this tab. Popup tabs reuse their
    /// opener's handlers, so `WeakScriptMessageHandler` resolves the owner by web view
    /// before calling in here instead of trusting the handler's tab.
    fileprivate func handleScriptMessage(_ message: WKScriptMessage) {
        if message.name == SiteSecurityPolicy.messageHandlerName {
            guard message.frameInfo.isMainFrame,
                  let payload = message.body as? [String: Any],
                  payload["type"] as? String == "password-focus",
                  let url = payload["url"] as? String else {
                return
            }
            session?.handlePasswordFocus(tabID: id, url: url)
            return
        }
        guard message.name == PageStatePolicy.messageHandlerName,
              message.frameInfo.isMainFrame,
              let payload = message.body as? [String: Any],
              let url = payload["url"] as? String,
              let rawDraft = payload["draft"] as? String else {
            return
        }
        session?.updateCapturedFormDraft(tabID: id, url: url, rawDraft: rawDraft)
    }

    func webView(
        _ webView: WKWebView,
        requestMediaCapturePermissionFor origin: WKSecurityOrigin,
        initiatedByFrame frame: WKFrameInfo,
        type: WKMediaCaptureType,
        decisionHandler: @escaping (WKPermissionDecision) -> Void
    ) {
        var kinds: [SitePermissionKind] = []
        switch type {
        case .camera:
            kinds = [.camera]
        case .microphone:
            kinds = [.microphone]
        case .cameraAndMicrophone:
            kinds = [.camera, .microphone]
        @unknown default:
            decisionHandler(.deny)
            return
        }
        session?.requestSitePermission(origin: Self.originString(origin), kinds: kinds, persist: !isPrivate) { allowed in
            decisionHandler(allowed ? .grant : .deny)
        }
    }

    func webView(
        _ webView: WKWebView,
        requestGeolocationPermissionFor origin: WKSecurityOrigin,
        initiatedByFrame frame: WKFrameInfo,
        decisionHandler: @escaping (WKPermissionDecision) -> Void
    ) {
        session?.requestSitePermission(origin: Self.originString(origin), kinds: [.location], persist: !isPrivate) { allowed in
            decisionHandler(allowed ? .grant : .deny)
        }
    }

    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        if let rawURL = navigationAction.request.url?.absoluteString {
            let sourceURL = session?.tab(id)?.url ?? webView.url?.absoluteString ?? ""
            let externalDecision = ExternalProtocolPolicy.decision(for: rawURL, sourceURL: sourceURL)
            if externalDecision != .allow {
                if navigationAction.targetFrame?.isMainFrame != false {
                    _ = session?.handleExternalNavigation(rawURL, sourceURL: sourceURL)
                }
                decisionHandler(.cancel)
                return
            }
        }
        if navigationAction.targetFrame?.isMainFrame == true {
            if let url = navigationAction.request.url?.absoluteString {
                applyContentBlocker(for: url)
                applyWebAppearance(for: url)
                session?.prepareNavigation(tabID: id, to: url)
            }
            if navigationAction.navigationType != .reload {
                switch navigationAction.navigationType {
                case .other:
                    break
                default:
                    session?.update(tabID: id) { tab in
                        tab.isReader = false
                    }
                }
            }
        }
        decisionHandler(.allow)
    }

    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        guard navigationAction.targetFrame == nil else {
            return nil
        }
        let rawURL = navigationAction.request.url?.absoluteString ?? ""
        let sourceURL = session?.tab(id)?.url ?? webView.url?.absoluteString ?? ""
        if !rawURL.isEmpty && ExternalProtocolPolicy.decision(for: rawURL, sourceURL: sourceURL) != .allow {
            _ = session?.handleExternalNavigation(rawURL, sourceURL: sourceURL)
            return nil
        }
        return session?.openPopupTab(from: id, configuration: configuration, initialURL: rawURL)
    }

    func webViewDidClose(_ webView: WKWebView) {
        session?.closePopupTab(id)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        session?.handleWebProcessTerminated(tabID: id)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        guard let session else {
            completionHandler()
            return
        }
        let urlString = frame.request.url?.absoluteString ?? webView.url?.absoluteString ?? ""
        let dialog = PendingJsDialog(
            tabID: id,
            titleHost: WebPromptPolicy.hostTitle(for: urlString),
            message: message,
            completion: completionHandler
        )
        session.presentJsDialog(dialog)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        guard let session else {
            completionHandler(false)
            return
        }
        let urlString = frame.request.url?.absoluteString ?? webView.url?.absoluteString ?? ""
        let dialog = PendingJsDialog(
            tabID: id,
            titleHost: WebPromptPolicy.hostTitle(for: urlString),
            message: message,
            confirmCompletion: completionHandler
        )
        session.presentJsDialog(dialog)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptTextInputPanelWithPrompt prompt: String,
        defaultText: String?,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (String?) -> Void
    ) {
        guard let session else {
            completionHandler(nil)
            return
        }
        let urlString = frame.request.url?.absoluteString ?? webView.url?.absoluteString ?? ""
        let dialog = PendingJsDialog(
            tabID: id,
            titleHost: WebPromptPolicy.hostTitle(for: urlString),
            message: prompt,
            defaultText: defaultText ?? "",
            promptCompletion: completionHandler
        )
        session.presentJsDialog(dialog)
    }

    func webView(
        _ webView: WKWebView,
        didReceive challenge: URLAuthenticationChallenge,
        completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void
    ) {
        let method = challenge.protectionSpace.authenticationMethod
        guard method == NSURLAuthenticationMethodHTTPBasic || method == NSURLAuthenticationMethodHTTPDigest else {
            completionHandler(.performDefaultHandling, nil)
            return
        }
        guard let session else {
            completionHandler(.cancelAuthenticationChallenge, nil)
            return
        }
        let auth = PendingHttpAuth(
            tabID: id,
            host: challenge.protectionSpace.host,
            realm: challenge.protectionSpace.realm ?? "",
            isRetry: challenge.previousFailureCount > 0,
            isPrivate: isPrivate,
            completion: completionHandler
        )
        session.presentHttpAuth(auth)
    }

    func webView(
        _ webView: WKWebView,
        contextMenuConfigurationForElement elementInfo: WKContextMenuElementInfo,
        completionHandler: @escaping (UIContextMenuConfiguration?) -> Void
    ) {
        let linkURL = WebLinkActionPolicy.webURL(elementInfo.linkURL)
        let configuration = UIContextMenuConfiguration(
            identifier: nil,
            previewProvider: nil
        ) { [weak self, weak webView] suggestedActions in
            guard let self, let linkURL else {
                return UIMenu(children: suggestedActions)
            }
            var productActions: [UIMenuElement] = [
                UIAction(
                    title: "在后台标签页打开",
                    image: UIImage(systemName: "plus.square.on.square")
                ) { [weak self] _ in
                    guard let self else { return }
                    self.session?.openLinkInBackground(linkURL, sourceTabID: self.id)
                }
            ]
            if self.canOpenLinkBeside(in: webView) {
                productActions.append(
                    UIAction(
                        title: "在右侧打开",
                        image: UIImage(systemName: "rectangle.split.2x1")
                    ) { [weak self] _ in
                        guard let self else { return }
                        self.session?.openLinkBeside(linkURL, sourceTabID: self.id)
                    }
                )
            }
            if WebLinkActionPolicy.canSaveForLater(isPrivate: self.isPrivate) {
                productActions.append(
                    UIAction(
                        title: "加入稍后读",
                        image: UIImage(systemName: "text.badge.plus")
                    ) { [weak self] _ in
                        guard let self else { return }
                        self.session?.saveLinkForLater(linkURL, sourceTabID: self.id)
                    }
                )
            }
            let productMenu = UIMenu(options: .displayInline, children: productActions)
            return UIMenu(children: [productMenu] + suggestedActions)
        }
        completionHandler(configuration)
    }

    private func canOpenLinkBeside(in webView: WKWebView?) -> Bool {
        guard session?.isSplitActive != true else { return false }
        let width = webView?.window?.bounds.width ?? webView?.bounds.width ?? 0
        return width >= CGFloat(AdaptiveWorkspacePolicy.mediumMinimumWidth)
    }

    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationResponse: WKNavigationResponse,
        decisionHandler: @escaping (WKNavigationResponsePolicy) -> Void
    ) {
        if Self.shouldDownload(navigationResponse) {
            decisionHandler(.download)
            return
        }
        decisionHandler(.allow)
    }

    func webView(_ webView: WKWebView, navigationResponse: WKNavigationResponse, didBecome download: WKDownload) {
        session?.beginDownload(
            download,
            sourceURL: navigationResponse.response.url?.absoluteString ?? "",
            isPrivate: isPrivate
        )
    }

    func webView(_ webView: WKWebView, navigationAction: WKNavigationAction, didBecome download: WKDownload) {
        session?.beginDownload(
            download,
            sourceURL: navigationAction.request.url?.absoluteString ?? "",
            isPrivate: isPrivate
        )
    }

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        navigationStartedAt = ProcessInfo.processInfo.systemUptime
        session?.cancelPrompts(forTabID: id)
        session?.invalidateTabThumbnail(tabID: id)
        session?.resetObservedBlocking(tabID: id)
        session?.update(tabID: id) { tab in
            tab.isLoading = true
            if let url = webView.url?.absoluteString, !url.isEmpty {
                tab.url = url
            }
            tab.failedURL = ""
            tab.canGoBack = webView.canGoBack
            tab.canGoForward = webView.canGoForward
            tab.lastVisitedAt = Date().timeIntervalSince1970
            tab.loadError = .none
            tab.securityState = SiteSecurityPolicy.provisionalState(
                for: webView.url?.absoluteString ?? tab.url
            )
        }
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        if let startedAt = navigationStartedAt {
            session?.recordPageLoad(
                milliseconds: (ProcessInfo.processInfo.systemUptime - startedAt) * 1_000,
                tabID: id
            )
        }
        navigationStartedAt = nil
        session?.update(tabID: id) { tab in
            tab.isLoading = false
            if let url = webView.url?.absoluteString, !url.isEmpty {
                tab.url = url
            }
            tab.failedURL = ""
            if let title = webView.title, !title.isEmpty {
                tab.title = title
            }
            tab.canGoBack = webView.canGoBack
            tab.canGoForward = webView.canGoForward
            tab.loadError = .none
            tab.securityState = SiteSecurityPolicy.state(
                for: webView.url?.absoluteString ?? tab.url,
                hasOnlySecureContent: webView.hasOnlySecureContent
            )
        }
        applyDesktopViewportIfNeeded()
        let finishedURL = webView.url?.absoluteString ?? session?.tab(id)?.url ?? ""
        runObservableBlockingPass(for: finishedURL)
        if session?.tab(id)?.isReader == true {
            let settings = session?.readerSettings ?? ReaderSettings()
            applyReader(settings: settings) { [weak self] ok in
                guard let self else {
                    return
                }
                if !ok {
                    self.session?.update(tabID: self.id) { tab in
                        tab.isReader = false
                    }
                }
                self.session?.restorePageStateAfterLoad(tabID: self.id)
            }
        } else {
            session?.restorePageStateAfterLoad(tabID: id)
        }
        if let tab = session?.tab(id) {
            session?.recordVisit(of: tab)
        }
        session?.handleFinishedPageLoad(tabID: id)
        resolveSiteIcon()
        session?.captureTabThumbnail(tabID: id)
        session?.persist()
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        recordLoadFailure(webView, error: error)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        recordLoadFailure(webView, error: error)
    }

    private func recordLoadFailure(_ webView: WKWebView, error: Error) {
        let currentURL = session?.tab(id)?.url ?? webView.url?.absoluteString ?? ""
        let failingURLString = PageLoadErrorKind.failingURLString(from: error, fallback: currentURL)
        let networkAvailable = networkAvailabilityProvider?() ?? NetworkReachabilityMonitor.shared.isNetworkAvailable
        let loadError = PageLoadErrorKind.classify(
            error,
            failingURL: URL(string: failingURLString),
            isNetworkAvailable: networkAvailable
        )
        if loadError == .none {
            if !webView.isLoading {
                session?.update(tabID: id) { tab in
                    tab.isLoading = false
                }
            }
            return
        }

        navigationStartedAt = nil
        session?.update(tabID: id) { tab in
            tab.isLoading = false
            tab.canGoBack = webView.canGoBack
            tab.canGoForward = webView.canGoForward
            tab.loadError = loadError
            if !failingURLString.isEmpty {
                tab.failedURL = failingURLString
            }
            if loadError == .certificate || SiteSecurityPolicy.isCertificateError(error) {
                tab.securityState = .certificateError
            }
        }
    }

    private static func originString(_ origin: WKSecurityOrigin) -> String {
        SitePermissionPolicy.origin(protocol: origin.protocol, host: origin.host, port: Int(origin.port))
    }

    private func resolveSiteIcon() {
        guard !isPrivate, let script = WebKernel.loadScript(named: "read-favicon") else { return }
        webView.evaluateJavaScript(script) { [weak self] result, _ in
            guard let self else { return }
            self.session?.refreshSiteIcon(tabID: self.id, declaredURL: result as? String ?? "")
        }
    }

    private static func shouldDownload(_ response: WKNavigationResponse) -> Bool {
        if !response.canShowMIMEType {
            return true
        }
        guard let http = response.response as? HTTPURLResponse else {
            return false
        }
        let disposition = http.value(forHTTPHeaderField: "Content-Disposition")?.lowercased() ?? ""
        return disposition.contains("attachment")
    }

    private static func jsonObject(from result: Any?) -> [String: Any]? {
        if let object = result as? [String: Any] {
            return object
        }
        guard let text = result as? String, let data = text.data(using: .utf8) else {
            return nil
        }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    private static func integer(_ value: Any?) -> Int {
        if let value = value as? Int { return max(0, value) }
        if let value = value as? NSNumber { return max(0, value.intValue) }
        if let value = value as? String, let parsed = Int(value) { return max(0, parsed) }
        return 0
    }
}

private final class WeakScriptMessageHandler: NSObject, WKScriptMessageHandler {
    weak var delegate: TabController?

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        // A popup inherits the opener's handlers, so the tab that owns this handler is
        // not necessarily the tab that sent the message: resolve it by web view.
        let owner = message.webView.flatMap { TabControllerRegistry.shared.controller(for: $0) }
        (owner ?? delegate)?.handleScriptMessage(message)
    }
}

/// Maps web views to their tab controllers. Popup tabs share the opener's user content
/// controller, so script messages have to be routed by source web view; the map keeps
/// weak references on both sides and never extends a tab's lifetime.
private final class TabControllerRegistry {
    static let shared = TabControllerRegistry()

    private let lock = NSLock()
    private let controllers = NSMapTable<WKWebView, TabController>(
        keyOptions: .weakMemory,
        valueOptions: .weakMemory
    )

    func register(_ controller: TabController, for webView: WKWebView) {
        lock.lock()
        defer { lock.unlock() }
        controllers.setObject(controller, forKey: webView)
    }

    func controller(for webView: WKWebView) -> TabController? {
        lock.lock()
        defer { lock.unlock() }
        return controllers.object(forKey: webView)
    }

    func remove(_ webView: WKWebView) {
        lock.lock()
        defer { lock.unlock() }
        controllers.removeObject(forKey: webView)
    }
}
