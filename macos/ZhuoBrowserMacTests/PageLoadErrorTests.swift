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
}
