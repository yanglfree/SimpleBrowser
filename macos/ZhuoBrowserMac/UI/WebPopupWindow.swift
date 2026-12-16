import AppKit
import Foundation
import SwiftUI
import WebKit

/// Dedicated auxiliary window controller hosting a single popup or third-party OAuth login page.
///
/// Contains ONLY the target web view with a subtle top progress bar and native titlebar.
/// Does not contain tab bars, duplicate session tabs, or extraneous chrome.
/// Automatically closes itself when the login flow completes (`window.close()` / `webViewDidClose`).
@MainActor
public final class WebPopupWindowController: NSWindowController, NSWindowDelegate, WKUIDelegate, WKNavigationDelegate {

    public let webView: WKWebView
    private let progressBar: NSProgressIndicator
    public private(set) var lastTargetURL: URL?
    public private(set) var currentLoadError: PageLoadError?
    public var networkAvailabilityProvider: (() -> Bool?)?
    private var errorOverlayHostingView: NSHostingView<PopupLoadErrorView>?

    private var titleObservation: NSKeyValueObservation?
    private var progressObservation: NSKeyValueObservation?
    private var loadingObservation: NSKeyValueObservation?
    private var isTornDown: Bool = false

    public init(window: NSWindow, webView: WKWebView) {
        self.webView = webView
        self.progressBar = NSProgressIndicator(frame: .zero)
        super.init(window: window)

        setupUI()
        setupObservers()
    }

    public required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    deinit {
        // Observers automatically invalidate on deinit in Swift 5.0+
    }

    private func setupUI() {
        guard let window = self.window else { return }

        window.titleVisibility = .visible
        window.titlebarAppearsTransparent = false
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.title = "登录"

        let container = NSView(frame: window.contentView?.bounds ?? .zero)
        container.autoresizingMask = [.width, .height]

        webView.translatesAutoresizingMaskIntoConstraints = false
        webView.uiDelegate = self
        webView.navigationDelegate = self
        container.addSubview(webView)

        progressBar.translatesAutoresizingMaskIntoConstraints = false
        progressBar.style = .bar
        progressBar.isIndeterminate = false
        progressBar.minValue = 0.0
        progressBar.maxValue = 1.0
        progressBar.doubleValue = 0.05
        progressBar.isHidden = true
        container.addSubview(progressBar)

        NSLayoutConstraint.activate([
            webView.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            webView.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            webView.topAnchor.constraint(equalTo: container.topAnchor),
            webView.bottomAnchor.constraint(equalTo: container.bottomAnchor),

            progressBar.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            progressBar.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            progressBar.topAnchor.constraint(equalTo: container.topAnchor),
            progressBar.heightAnchor.constraint(equalToConstant: 2)
        ])

        window.contentView = container
    }

    private func setupObservers() {
        titleObservation = webView.observe(\.title, options: [.new]) { [weak self] _, _ in
            DispatchQueue.main.async {
                self?.updateTitle()
            }
        }

        progressObservation = webView.observe(\.estimatedProgress, options: [.new]) { [weak self] wv, _ in
            DispatchQueue.main.async {
                self?.updateProgress(wv.estimatedProgress)
            }
        }

        loadingObservation = webView.observe(\.isLoading, options: [.new]) { [weak self] wv, _ in
            DispatchQueue.main.async {
                self?.updateLoading(wv.isLoading)
            }
        }
    }

    private func updateTitle() {
        if let title = webView.title, !title.isEmpty {
            window?.title = title
        } else if let host = webView.url?.host, !host.isEmpty {
            window?.title = host
        } else {
            window?.title = "第三方登录"
        }
    }

    private func updateProgress(_ progress: Double) {
        progressBar.doubleValue = max(0.05, progress)
    }

    private func updateLoading(_ isLoading: Bool) {
        progressBar.isHidden = !isLoading
        if !isLoading {
            updateTitle()
        }
    }

    public func teardown() {
        guard !isTornDown else { return }
        isTornDown = true

        clearLoadError()

        if let window = self.window, let parent = window.parent {
            parent.removeChildWindow(window)
        }

        titleObservation?.invalidate()
        titleObservation = nil
        progressObservation?.invalidate()
        progressObservation = nil
        loadingObservation?.invalidate()
        loadingObservation = nil

        webView.uiDelegate = nil
        webView.navigationDelegate = nil
        webView.stopLoading()

        WebPopupWindowManager.shared.remove(self)
    }

    // MARK: - NSWindowDelegate

    public func windowWillClose(_ notification: Notification) {
        teardown()
    }

    // MARK: - WKUIDelegate

    public func webViewDidClose(_ webView: WKWebView) {
        window?.close()
        teardown()
    }

    public func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        if OAuthPolicy.shouldOpenAsPopup(features: windowFeatures, url: navigationAction.request.url) {
            return WebPopupWindowManager.shared.presentPopup(
                configuration: configuration,
                features: windowFeatures,
                initialURL: navigationAction.request.url,
                parentWindow: self.window
            )
        }
        if let url = navigationAction.request.url, !URLPolicy.isBlankURL(url.absoluteString) {
            webView.load(URLRequest(url: url))
        }
        return nil
    }

    public func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = frame.request.url?.host ?? webView.url?.host ?? "提示"
        alert.informativeText = message
        alert.alertStyle = .informational
        alert.addButton(withTitle: "确定")

        if let window = self.window {
            alert.beginSheetModal(for: window) { _ in
                completionHandler()
            }
        } else {
            alert.runModal()
            completionHandler()
        }
    }

    public func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = frame.request.url?.host ?? webView.url?.host ?? "提示"
        alert.informativeText = message
        alert.alertStyle = .informational
        alert.addButton(withTitle: "确定")
        alert.addButton(withTitle: "取消")

        if let window = self.window {
            alert.beginSheetModal(for: window) { response in
                completionHandler(response == .alertFirstButtonReturn)
            }
        } else {
            let response = alert.runModal()
            completionHandler(response == .alertFirstButtonReturn)
        }
    }

    // MARK: - WKNavigationDelegate

    public func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        clearLoadError()
    }

    public func webView(_ webView: WKWebView, didCommit navigation: WKNavigation!) {
        clearLoadError()
    }

    public func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        clearLoadError()
        if let url = webView.url, !URLPolicy.isBlankURL(url.absoluteString) {
            lastTargetURL = url
        }
        updateTitle()
    }

    public func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        handleNavigationFailure(error)
    }

    public func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        handleNavigationFailure(error)
    }

    public func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        handleWebContentProcessTermination()
    }

    public func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        if navigationAction.shouldPerformDownload {
            decisionHandler(.download)
            return
        }
        if navigationAction.targetFrame?.isMainFrame == true,
           let url = navigationAction.request.url,
           !URLPolicy.isBlankURL(url.absoluteString) {
            lastTargetURL = url
        }
        decisionHandler(.allow)
    }

    // MARK: - Error Presentation

    public func setInitialTargetURL(_ url: URL?) {
        if let url, !URLPolicy.isBlankURL(url.absoluteString) {
            lastTargetURL = url
        }
    }

    public func handleNavigationFailure(_ error: Error) {
        if PageLoadError.isIgnorableNavigationError(error) {
            return
        }
        let failingURL = TabController.extractFailingURL(from: error)
        if let failingURL {
            lastTargetURL = failingURL
        }
        let networkAvailable = networkAvailabilityProvider?() ?? NetworkReachabilityMonitor.shared.isNetworkAvailable
        guard let loadError = PageLoadError.from(
            error,
            failingURL: failingURL ?? lastTargetURL,
            isNetworkAvailable: networkAvailable
        ) else {
            return
        }
        showLoadError(loadError)
    }

    public func handleWebContentProcessTermination() {
        if let liveURL = webView.url, !URLPolicy.isBlankURL(liveURL.absoluteString) {
            lastTargetURL = liveURL
        }
        showLoadError(.webContentProcessTerminated())
    }

    public func retryLoad() {
        clearLoadError()
        if let target = lastTargetURL {
            webView.load(URLRequest(url: target))
        } else {
            webView.reload()
        }
    }

    private func showLoadError(_ error: PageLoadError) {
        currentLoadError = error
        progressBar.isHidden = true

        guard let contentView = window?.contentView else { return }
        let urlText = lastTargetURL?.absoluteString ?? webView.url?.absoluteString ?? ""
        let overlayView = PopupLoadErrorView(
            urlString: URLPolicy.isBlankURL(urlText) ? "" : urlText,
            error: error,
            onRetry: { [weak self] in
                self?.retryLoad()
            },
            onClose: { [weak self] in
                self?.window?.close()
            }
        )

        if let hosting = errorOverlayHostingView {
            hosting.rootView = overlayView
            hosting.isHidden = false
            return
        }

        let hosting = NSHostingView(rootView: overlayView)
        hosting.translatesAutoresizingMaskIntoConstraints = false
        contentView.addSubview(hosting)
        NSLayoutConstraint.activate([
            hosting.leadingAnchor.constraint(equalTo: contentView.leadingAnchor),
            hosting.trailingAnchor.constraint(equalTo: contentView.trailingAnchor),
            hosting.topAnchor.constraint(equalTo: contentView.topAnchor),
            hosting.bottomAnchor.constraint(equalTo: contentView.bottomAnchor)
        ])
        errorOverlayHostingView = hosting
    }

    private func clearLoadError() {
        currentLoadError = nil
        errorOverlayHostingView?.removeFromSuperview()
        errorOverlayHostingView = nil
    }
}

private struct PopupLoadErrorView: View {
    let urlString: String
    let error: PageLoadError
    let onRetry: () -> Void
    let onClose: () -> Void

    var body: some View {
        ZStack {
            Color(nsColor: .windowBackgroundColor)

            VStack(spacing: 14) {
                Image(systemName: error.kind.symbolName)
                    .font(.system(size: 36))
                    .foregroundColor(error.kind.isSecurityWarning ? .orange : .secondary)

                Text(error.title)
                    .font(.system(size: 18, weight: .bold))
                    .multilineTextAlignment(.center)

                Text(error.message)
                    .font(.system(size: 12.5))
                    .foregroundColor(.secondary)
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: 360)

                if !urlString.isEmpty {
                    Text(urlString)
                        .font(.system(size: 11, design: .monospaced))
                        .foregroundColor(.secondary.opacity(0.85))
                        .lineLimit(2)
                        .truncationMode(.middle)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(Color.secondary.opacity(0.08))
                        .cornerRadius(6)
                        .frame(maxWidth: 380)
                }

                if let diagnosticCode = error.diagnosticCode, !diagnosticCode.isEmpty {
                    Text(diagnosticCode)
                        .font(.system(size: 10, design: .monospaced))
                        .foregroundColor(.secondary.opacity(0.65))
                        .textSelection(.enabled)
                }

                HStack(spacing: 10) {
                    Button("关闭窗口") {
                        onClose()
                    }
                    .controlSize(.large)

                    Button("重新加载") {
                        onRetry()
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.large)
                }
                .padding(.top, 4)
            }
            .padding(24)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

/// Central manager tracking and displaying popup windows and third-party login flows.
@MainActor
public final class WebPopupWindowManager: NSObject {
    public static let shared = WebPopupWindowManager()

    public static let defaultPopupWidth: CGFloat = 520
    public static let defaultPopupHeight: CGFloat = 640

    public private(set) var activeControllers: [WebPopupWindowController] = []

    public var openPopupCount: Int {
        activeControllers.count
    }

    private override init() {
        super.init()
    }

    /// Presents a popup `WKWebView` in a dedicated standalone window matching the requested window features.
    /// Returns the created `WKWebView` so WebKit can bind `window.opener` and target frame navigation.
    @discardableResult
    public func presentPopup(
        configuration: WKWebViewConfiguration,
        features: WKWindowFeatures,
        initialURL: URL? = nil,
        parentWindow: NSWindow? = nil
    ) -> WKWebView {
        let rawWidth = features.width.map { CGFloat($0.doubleValue) } ?? Self.defaultPopupWidth
        let rawHeight = features.height.map { CGFloat($0.doubleValue) } ?? Self.defaultPopupHeight

        let clampedWidth = min(max(rawWidth, 380), 1200)
        let clampedHeight = min(max(rawHeight, 400), 1000)

        var frameOrigin: NSPoint?
        if let x = features.x?.doubleValue, let y = features.y?.doubleValue {
            frameOrigin = NSPoint(x: CGFloat(x), y: CGFloat(y))
        }

        let contentRect = NSRect(x: 0, y: 0, width: clampedWidth, height: clampedHeight)
        let window = NSWindow(
            contentRect: contentRect,
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.collectionBehavior = [.fullScreenAuxiliary, .participatesInCycle]
        window.isReleasedWhenClosed = false

        if let origin = frameOrigin {
            window.setFrameOrigin(origin)
        } else if let parent = parentWindow {
            let parentFrame = parent.frame
            let x = parentFrame.midX - clampedWidth / 2
            let y = parentFrame.midY - clampedHeight / 2
            window.setFrameOrigin(NSPoint(x: max(0, x), y: max(0, y)))
            parent.addChildWindow(window, ordered: .above)
        } else {
            window.center()
        }

        let webView = WKWebView(frame: contentRect, configuration: configuration)
        let controller = WebPopupWindowController(window: window, webView: webView)
        controller.setInitialTargetURL(initialURL)
        activeControllers.append(controller)

        // WebKit loads the navigationAction into the returned WKWebView automatically
        // and wires up window.opener. Do NOT call webView.load(...) here.

        controller.showWindow(self)
        window.makeKeyAndOrderFront(self)

        return webView
    }

    /// Opens a third-party login or OAuth URL in a dedicated popup window.
    @discardableResult
    public func openPopup(
        url: URL,
        parentWindow: NSWindow? = nil,
        websiteDataStore: WKWebsiteDataStore = .default()
    ) -> WebPopupWindowController {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = websiteDataStore
        config.applicationNameForUserAgent = TabController.safariApplicationNameForUserAgent

        let contentRect = NSRect(x: 0, y: 0, width: Self.defaultPopupWidth, height: Self.defaultPopupHeight)
        let window = NSWindow(
            contentRect: contentRect,
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.collectionBehavior = [.fullScreenAuxiliary, .participatesInCycle]
        window.isReleasedWhenClosed = false

        if let parent = parentWindow {
            let parentFrame = parent.frame
            let x = parentFrame.midX - Self.defaultPopupWidth / 2
            let y = parentFrame.midY - Self.defaultPopupHeight / 2
            window.setFrameOrigin(NSPoint(x: max(0, x), y: max(0, y)))
            parent.addChildWindow(window, ordered: .above)
        } else {
            window.center()
        }

        let webView = WKWebView(frame: contentRect, configuration: config)
        let controller = WebPopupWindowController(window: window, webView: webView)
        controller.setInitialTargetURL(url)
        activeControllers.append(controller)

        webView.load(URLRequest(url: url))
        controller.showWindow(self)
        window.makeKeyAndOrderFront(self)

        return controller
    }

    public func closeAllPopups() {
        let controllers = activeControllers
        activeControllers.removeAll()
        for controller in controllers {
            controller.window?.close()
            controller.teardown()
        }
    }

    fileprivate func remove(_ controller: WebPopupWindowController) {
        activeControllers.removeAll { $0 === controller }
    }
}
