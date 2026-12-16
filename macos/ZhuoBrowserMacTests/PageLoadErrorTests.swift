import WebKit
import XCTest
@testable import ZhuoBrowserMac

@MainActor
final class PageLoadErrorTests: XCTestCase {
    func testIgnorableNavigationErrorsReturnNil() {
        let cancelled = NSError(domain: NSURLErrorDomain, code: NSURLErrorCancelled)
        let policyInterrupted = NSError(domain: "WebKitErrorDomain", code: 102)
        let pluginHandled = NSError(domain: "WebKitErrorDomain", code: 204)

        XCTAssertNil(PageLoadError.from(cancelled))
        XCTAssertNil(PageLoadError.from(policyInterrupted))
        XCTAssertNil(PageLoadError.from(pluginHandled))
    }

    func testBareSecureConnectionFailedDoesNotBlameCertificate() {
        let error = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [NSURLErrorFailingURLStringErrorKey: "https://youdroid.top/"]
        )

        let loadError = PageLoadError.from(error)
        XCTAssertEqual(loadError?.kind, .secureConnection)
        XCTAssertEqual(loadError?.title, "无法建立安全连接")
        XCTAssertFalse(loadError?.message.contains("证书不受信任") ?? true)
        XCTAssertFalse(loadError?.message.contains("已过期") ?? true)
        XCTAssertEqual(loadError?.diagnosticCode, "NSURLErrorDomain (-1200)")
    }

    func testSecureConnectionFailedWithSSLTransportResetClassifiesAsNetworkConnectionOrOffline() {
        for sslCode in [-9805, -9806, -9816] {
            let error = NSError(
                domain: NSURLErrorDomain,
                code: NSURLErrorSecureConnectionFailed,
                userInfo: [
                    NSURLErrorFailingURLStringErrorKey: "https://youdroid.top/",
                    "_kCFStreamErrorDomainKey": 3,
                    "_kCFStreamErrorCodeKey": sslCode
                ]
            )

            let onlineResult = PageLoadError.from(error, isNetworkAvailable: true)
            XCTAssertEqual(onlineResult?.kind, .networkConnection)
            XCTAssertEqual(onlineResult?.diagnosticCode, "NSURLErrorDomain (-1200) · SSL (\(sslCode))")

            let offlineResult = PageLoadError.from(error, isNetworkAvailable: false)
            XCTAssertEqual(offlineResult?.kind, .offline)
        }
    }

    func testSecureConnectionFailedWithPOSIXErrors() {
        let connReset = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                "_kCFStreamErrorDomainKey": 1,
                "_kCFStreamErrorCodeKey": 54
            ]
        )
        XCTAssertEqual(PageLoadError.from(connReset, isNetworkAvailable: true)?.kind, .networkConnection)
        XCTAssertEqual(PageLoadError.from(connReset, isNetworkAvailable: true)?.diagnosticCode, "NSURLErrorDomain (-1200) · POSIX (54)")

        let netDown = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                "_kCFStreamErrorDomainKey": 1,
                "_kCFStreamErrorCodeKey": 50
            ]
        )
        XCTAssertEqual(PageLoadError.from(netDown, isNetworkAvailable: true)?.kind, .offline)

        let timedOut = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                "_kCFStreamErrorDomainKey": 1,
                "_kCFStreamErrorCodeKey": 60
            ]
        )
        XCTAssertEqual(PageLoadError.from(timedOut, isNetworkAvailable: true)?.kind, .timeout)
    }

    func testSecureConnectionFailedWithCFNetworkProxyFailureClassifiesAsProxy() {
        let underlyingProxyError = NSError(domain: "kCFErrorDomainCFNetwork", code: 310)
        let error = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                NSURLErrorFailingURLStringErrorKey: "https://youdroid.top/",
                NSUnderlyingErrorKey: underlyingProxyError
            ]
        )

        let result = PageLoadError.from(error, isNetworkAvailable: true)
        XCTAssertEqual(result?.kind, .proxy)
        XCTAssertEqual(result?.title, "代理连接失败")
        XCTAssertEqual(result?.diagnosticCode, "NSURLErrorDomain (-1200) · kCFErrorDomainCFNetwork (310)")
    }

    func testSecureConnectionFailedWhileMachineOfflineClassifiesAsOffline() {
        let url = URL(string: "https://youdroid.top/")!
        let error = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [NSURLErrorFailingURLErrorKey: url]
        )

        let result = PageLoadError.from(error, failingURL: url, isNetworkAvailable: false)
        XCTAssertEqual(result?.kind, .offline)
        XCTAssertEqual(result?.title, "网络连接已断开")
        XCTAssertEqual(result?.diagnosticCode, "NSURLErrorDomain (-1200)")
    }

    func testGenuineCertificateErrorsAreNeverOverriddenByOfflineState() {
        let badDate = NSError(domain: NSURLErrorDomain, code: NSURLErrorServerCertificateHasBadDate)
        let notYetValid = NSError(domain: NSURLErrorDomain, code: NSURLErrorServerCertificateNotYetValid)
        let untrusted = NSError(domain: NSURLErrorDomain, code: NSURLErrorServerCertificateUntrusted)
        let unknownRoot = NSError(domain: NSURLErrorDomain, code: NSURLErrorServerCertificateHasUnknownRoot)
        let sslExpired = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 3, "_kCFStreamErrorCodeKey": -9814]
        )
        let sslHostMismatch = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 3, "_kCFStreamErrorCodeKey": -9843]
        )
        let sslBadCert = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 3, "_kCFStreamErrorCodeKey": -9807]
        )
        let peerTrust = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [NSURLErrorFailingURLPeerTrustErrorKey: "mock-trust"]
        )

        XCTAssertEqual(PageLoadError.from(badDate, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(notYetValid, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(untrusted, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(unknownRoot, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(sslExpired, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(sslHostMismatch, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(sslHostMismatch, isNetworkAvailable: false)?.title, "安全证书与域名不匹配")
        XCTAssertEqual(PageLoadError.from(sslBadCert, isNetworkAvailable: false)?.kind, .certificate)
        XCTAssertEqual(PageLoadError.from(peerTrust, isNetworkAvailable: false)?.kind, .certificate)
    }

    func testLoopbackURLIsNotOverriddenToOffline() {
        let localURL = URL(string: "http://localhost:3000/dashboard")!
        let error = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorCannotConnectToHost,
            userInfo: [NSURLErrorFailingURLErrorKey: localURL]
        )

        let result = PageLoadError.from(error, failingURL: localURL, isNetworkAvailable: false)
        XCTAssertEqual(result?.kind, .networkConnection)
    }

    func testCommonNetworkAndHTTPErrors() {
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorNotConnectedToInternet))?.kind, .offline)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorNetworkConnectionLost))?.kind, .networkConnection)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorCannotConnectToHost))?.kind, .networkConnection)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorCannotFindHost))?.kind, .dns)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorDNSLookupFailed))?.kind, .dns)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorTimedOut))?.kind, .timeout)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorHTTPTooManyRedirects))?.kind, .redirectLoop)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorUnsupportedURL))?.kind, .invalidURL)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorBadServerResponse))?.kind, .serverResponse)
        XCTAssertEqual(PageLoadError.from(NSError(domain: NSURLErrorDomain, code: NSURLErrorClientCertificateRejected))?.kind, .clientCertificate)
    }

    func testTabControllerHandleNavigationFailureOfflineAndCancelled() {
        let session = BrowserSession(stateStore: TabStateStore(isPersistenceEnabled: false), restoresPreviousSession: false)
        let targetURL = "https://youdroid.top/"
        session.navigate(to: targetURL)

        guard let activeID = session.activeTabID,
              let controller = session.controller(for: activeID) else {
            XCTFail("Expected active controller")
            return
        }

        // 1. Cancelled navigation must not mark failure, set loadError, or overwrite tab URL.
        let cancelledURL = URL(string: "https://cancelled.example.com/")!
        let cancelled = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorCancelled,
            userInfo: [NSURLErrorFailingURLErrorKey: cancelledURL]
        )
        controller.handleNavigationFailure(cancelled, wasRestoring: false)
        XCTAssertFalse(controller.lastNavigationFailed)
        XCTAssertNil(session.activeTab?.loadError)
        XCTAssertEqual(session.activeTab?.url, targetURL)

        // 2. -1200 with whole-machine offline sets .offline and preserves tab URL.
        controller.networkAvailabilityProvider = { false }
        let secureFailed = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                NSURLErrorFailingURLErrorKey: URL(string: targetURL)!,
                NSURLErrorFailingURLStringErrorKey: targetURL
            ]
        )
        controller.handleNavigationFailure(secureFailed, wasRestoring: false)
        XCTAssertTrue(controller.lastNavigationFailed)
        XCTAssertEqual(session.activeTab?.loadError?.kind, .offline)
        XCTAssertEqual(session.activeTab?.url, targetURL)
    }

    func testWebContentProcessTerminationSetsCrashError() {
        let session = BrowserSession(stateStore: TabStateStore(isPersistenceEnabled: false), restoresPreviousSession: false)
        let targetURL = "https://youdroid.top/app"
        session.navigate(to: targetURL)

        guard let activeID = session.activeTabID,
              let controller = session.controller(for: activeID) else {
            XCTFail("Expected active controller")
            return
        }

        controller.handleWebContentProcessTermination()
        XCTAssertTrue(controller.lastNavigationFailed)
        XCTAssertEqual(session.activeTab?.loadError?.kind, .crash)
        XCTAssertEqual(session.activeTab?.loadError?.title, "网页已停止运行")
        XCTAssertEqual(session.activeTab?.loadError?.diagnosticCode, "WebContentProcessTerminated")
        XCTAssertEqual(session.activeTab?.url, targetURL)
    }

    func testMissingNonNetworkErrorCodesAndOfflineBoundary() {
        let cases: [(NSError, PageLoadErrorKind)] = [
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorFileDoesNotExist), .fileError),
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorFileIsDirectory), .fileError),
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorNoPermissionsToReadFile), .fileError),
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorUserCancelledAuthentication), .authRequired),
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorUserAuthenticationRequired), .authRequired),
            (NSError(domain: NSURLErrorDomain, code: NSURLErrorRedirectToNonExistentLocation), .redirectLoop),
            (NSError(domain: "WebKitErrorDomain", code: 103), .unsupportedContent),
            (NSError(domain: "WebKitErrorDomain", code: 104), .blocked)
        ]

        for (error, expectedKind) in cases {
            let online = PageLoadError.from(error, isNetworkAvailable: true)
            XCTAssertEqual(online?.kind, expectedKind, "Failed online kind for \(error.domain):\(error.code)")
            let offline = PageLoadError.from(error, isNetworkAvailable: false)
            XCTAssertEqual(offline?.kind, expectedKind, "Offline must not override \(error.domain):\(error.code)")
        }
    }

    func testAutoHTTPSUpgradeFallbackRespectsSecurityAndOfflineBoundaries() {
        let session = BrowserSession(stateStore: TabStateStore(isPersistenceEnabled: false), restoresPreviousSession: false)
        let previousSetting = session.settings.alwaysUseSecureConnections
        defer { session.settings.alwaysUseSecureConnections = previousSetting }
        session.settings.alwaysUseSecureConnections = true

        let httpURLString = "http://legacy.example.com/page"
        let httpsURL = URL(string: "https://legacy.example.com/page")!
        session.navigate(to: httpURLString)

        guard let activeID = session.activeTabID,
              let controller = session.controller(for: activeID) else {
            XCTFail("Expected active controller")
            return
        }

        // 1. Auto-upgraded HTTPS failing with -1200 while online offers HTTP fallback.
        controller.networkAvailabilityProvider = { true }
        let secureError = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [
                NSURLErrorFailingURLErrorKey: httpsURL,
                NSURLErrorFailingURLStringErrorKey: httpsURL.absoluteString
            ]
        )
        controller.handleNavigationFailure(secureError, wasRestoring: false)
        XCTAssertEqual(session.activeTab?.loadError?.kind, .secureConnection)
        XCTAssertEqual(session.activeTab?.loadError?.title, "此网站可能不支持安全连接 (HTTPS)")
        XCTAssertEqual(session.activeTab?.loadError?.httpFallbackURL, httpURLString)

        // 2. Certificate error must never attach an HTTP downgrade fallback.
        let untrustedError = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorServerCertificateUntrusted,
            userInfo: [
                NSURLErrorFailingURLErrorKey: httpsURL,
                NSURLErrorFailingURLStringErrorKey: httpsURL.absoluteString
            ]
        )
        controller.handleNavigationFailure(untrustedError, wasRestoring: false)
        XCTAssertEqual(session.activeTab?.loadError?.kind, .certificate)
        XCTAssertNil(session.activeTab?.loadError?.httpFallbackURL)

        // 3. Offline failure must not attach an HTTP downgrade fallback.
        controller.networkAvailabilityProvider = { false }
        controller.handleNavigationFailure(secureError, wasRestoring: false)
        XCTAssertEqual(session.activeTab?.loadError?.kind, .offline)
        XCTAssertNil(session.activeTab?.loadError?.httpFallbackURL)

        // 4. Explicit HTTP fallback allows HTTP for that host without re-upgrading to HTTPS.
        session.openActiveTabWithHTTPFallback(httpURLString)
        XCTAssertEqual(session.activeTab?.url, httpURLString)
        XCTAssertEqual(controller.lastTargetURL?.absoluteString, httpURLString)
        XCTAssertNil(session.activeTab?.loadError)
    }

    func testPopupWindowHandlesNavigationFailureCancellationAndCrash() {
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 480, height: 600),
            styleMask: [.titled, .closable],
            backing: .buffered,
            defer: false
        )
        let webView = WKWebView(frame: NSRect(x: 0, y: 0, width: 480, height: 600))
        let popup = WebPopupWindowController(window: window, webView: webView)
        let targetURL = URL(string: "https://accounts.example.com/oauth")!
        popup.setInitialTargetURL(targetURL)

        // Cancelled navigation is ignored.
        popup.handleNavigationFailure(NSError(domain: NSURLErrorDomain, code: NSURLErrorCancelled))
        XCTAssertNil(popup.currentLoadError)

        // Offline -1200 shows offline error overlay.
        popup.networkAvailabilityProvider = { false }
        let offlineTLS = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [NSURLErrorFailingURLErrorKey: targetURL]
        )
        popup.handleNavigationFailure(offlineTLS)
        XCTAssertEqual(popup.currentLoadError?.kind, .offline)

        // WebContent process termination shows crash overlay.
        popup.handleWebContentProcessTermination()
        XCTAssertEqual(popup.currentLoadError?.kind, .crash)

        popup.teardown()
        XCTAssertNil(popup.currentLoadError)
    }

    func testConciseMessageMapsNetworkAndAuthCancellationErrors() {
        let secureErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorSecureConnectionFailed)
        let offlineMsg = PageLoadError.conciseMessage(for: secureErr, isNetworkAvailable: false)
        XCTAssertEqual(offlineMsg, "当前设备似乎未连接到互联网，请检查 Wi-Fi、网络或代理/VPN 设置后重试。")

        let onlineMsg = PageLoadError.conciseMessage(for: secureErr, isNetworkAvailable: true)
        XCTAssertFalse(onlineMsg.contains("证书不受信任"))
        XCTAssertTrue(onlineMsg.contains("HTTPS"))

        let timeoutErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorTimedOut)
        XCTAssertEqual(
            PageLoadError.conciseMessage(for: timeoutErr, isNetworkAvailable: true),
            "与服务器的连接超时，请检查当前网络状况或稍后重试。"
        )

        let appleCancelled = NSError(domain: "com.apple.AuthenticationServices.AuthorizationError", code: 1001)
        XCTAssertEqual(PageLoadError.conciseMessage(for: appleCancelled), "已取消登录")

        let customAuthErr = NSError(
            domain: "ZhuoBrowserAuth",
            code: -1,
            userInfo: [NSLocalizedDescriptionKey: "登录窗口已关闭"]
        )
        XCTAssertEqual(PageLoadError.conciseMessage(for: customAuthErr), "登录窗口已关闭")
    }
}
