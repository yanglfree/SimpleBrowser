import XCTest
@testable import ZhuoBrowser

final class PageLoadErrorPresentationTests: XCTestCase {
    func testNoneHasNoPresentation() {
        XCTAssertNil(PageLoadErrorPresentation(kind: .none))
    }

    func testNetworkErrorsHaveRecoverableVisualPresentations() {
        let offline = PageLoadErrorPresentation(kind: .offline)
        let timeout = PageLoadErrorPresentation(kind: .timeout)
        let dns = PageLoadErrorPresentation(kind: .dns)

        XCTAssertEqual(offline?.title, "没有网络连接")
        XCTAssertEqual(timeout?.title, "连接超时")
        XCTAssertEqual(dns?.title, "找不到该网站")
        XCTAssertNotNil(offline?.symbolName)
        XCTAssertNotNil(timeout?.symbolName)
        XCTAssertNotNil(dns?.symbolName)
    }

    func testOnlyCertificateErrorOffersSecurityDetails() {
        XCTAssertEqual(PageLoadErrorPresentation(kind: .certificate)?.showsSecurityDetails, true)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .secureConnection)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .offline)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .timeout)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .dns)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .unknown)?.showsSecurityDetails, false)
    }

    func testSecureConnectionFailedDoesNotMisleadAsCertificateError() {
        let presentation = PageLoadErrorPresentation(kind: .secureConnection)
        XCTAssertEqual(presentation?.title, "无法建立安全连接")
        XCTAssertEqual(presentation?.symbolName, "wifi.exclamationmark")
        XCTAssertEqual(presentation?.showsSecurityDetails, false)

        let bare = NSError(domain: NSURLErrorDomain, code: NSURLErrorSecureConnectionFailed)
        XCTAssertEqual(PageLoadErrorKind.classify(bare), .secureConnection)

        let transportReset = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 3, "_kCFStreamErrorCodeKey": -9806]
        )
        XCTAssertEqual(PageLoadErrorKind.classify(transportReset), .offline)

        let posixTimeout = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 1, "_kCFStreamErrorCodeKey": 60]
        )
        XCTAssertEqual(PageLoadErrorKind.classify(posixTimeout), .timeout)

        let sslExpired = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: ["_kCFStreamErrorDomainKey": 3, "_kCFStreamErrorCodeKey": -9814]
        )
        XCTAssertEqual(PageLoadErrorKind.classify(sslExpired), .certificate)

        let peerTrust = NSError(
            domain: NSURLErrorDomain,
            code: NSURLErrorSecureConnectionFailed,
            userInfo: [NSURLErrorFailingURLPeerTrustErrorKey: "mock-trust"]
        )
        XCTAssertEqual(PageLoadErrorKind.classify(peerTrust), .certificate)
        XCTAssertEqual(PageLoadErrorKind.classify(peerTrust, isNetworkAvailable: false), .certificate)
    }

    func testWholeMachineOfflineOverrideAndNewErrorKinds() {
        let remoteURL = URL(string: "https://youdroid.top/")!
        let localURL = URL(string: "http://localhost:3000/app")!

        // Offline overrides -1200 / -1001 / -1003 on remote URLs, but never loopback or genuine certificates.
        XCTAssertEqual(
            PageLoadErrorKind.classify(
                NSError(domain: NSURLErrorDomain, code: NSURLErrorSecureConnectionFailed),
                failingURL: remoteURL,
                isNetworkAvailable: false
            ),
            .offline
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(
                NSError(domain: NSURLErrorDomain, code: NSURLErrorTimedOut),
                failingURL: remoteURL,
                isNetworkAvailable: false
            ),
            .offline
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(
                NSError(domain: NSURLErrorDomain, code: NSURLErrorCannotFindHost),
                failingURL: remoteURL,
                isNetworkAvailable: false
            ),
            .offline
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(
                NSError(domain: NSURLErrorDomain, code: NSURLErrorTimedOut),
                failingURL: localURL,
                isNetworkAvailable: false
            ),
            .timeout
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(
                NSError(domain: NSURLErrorDomain, code: NSURLErrorServerCertificateUntrusted),
                failingURL: remoteURL,
                isNetworkAvailable: false
            ),
            .certificate
        )

        // New error kinds are not masked by offline state.
        let redirectErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorHTTPTooManyRedirects)
        let invalidURLErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorUnsupportedURL)
        let authErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorUserCancelledAuthentication)
        let blockedErr = NSError(domain: "WebKitErrorDomain", code: 104)
        let proxyErr = NSError(domain: "kCFErrorDomainCFNetwork", code: 310)

        XCTAssertEqual(PageLoadErrorKind.classify(redirectErr, failingURL: remoteURL, isNetworkAvailable: false), .redirectLoop)
        XCTAssertEqual(PageLoadErrorKind.classify(invalidURLErr, failingURL: remoteURL, isNetworkAvailable: false), .invalidURL)
        XCTAssertEqual(PageLoadErrorKind.classify(authErr, failingURL: remoteURL, isNetworkAvailable: false), .authRequired)
        XCTAssertEqual(PageLoadErrorKind.classify(blockedErr, failingURL: remoteURL, isNetworkAvailable: false), .blocked)
        XCTAssertEqual(PageLoadErrorKind.classify(proxyErr, failingURL: remoteURL, isNetworkAvailable: true), .offline)

        XCTAssertEqual(PageLoadErrorPresentation(kind: .redirectLoop)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .invalidURL)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .blocked)?.showsSecurityDetails, false)
        XCTAssertEqual(PageLoadErrorPresentation(kind: .authRequired)?.showsSecurityDetails, false)

        // Concise business-layer error messages.
        let sslErr = NSError(domain: NSURLErrorDomain, code: NSURLErrorSecureConnectionFailed)
        XCTAssertTrue(PageLoadErrorKind.conciseMessage(for: sslErr, isNetworkAvailable: false).contains("未连接到互联网"))
        XCTAssertTrue(PageLoadErrorKind.conciseMessage(for: sslErr, isNetworkAvailable: true).contains("HTTPS"))
        XCTAssertEqual(
            PageLoadErrorKind.conciseMessage(for: NSError(domain: "com.apple.AuthenticationServices.AuthorizationError", code: 1001)),
            "已取消登录"
        )
    }

    func testCertificateCopyDoesNotOfferBypass() {
        let presentation = PageLoadErrorPresentation(kind: .certificate)

        XCTAssertEqual(presentation?.title, "连接证书异常")
        XCTAssertEqual(presentation?.message, "为保护你的隐私，浏览器不会自动绕过证书错误。")
        XCTAssertNil(presentation?.symbolName)
    }

    func testClassifyIgnoresCancelledAndWebKitPolicyInterruptionErrors() {
        XCTAssertEqual(PageLoadErrorKind.classify(URLError(.cancelled)), .none)
        XCTAssertEqual(
            PageLoadErrorKind.classify(NSError(domain: NSURLErrorDomain, code: NSURLErrorCancelled)),
            .none
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(NSError(domain: "WebKitErrorDomain", code: 102)),
            .none
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(NSError(domain: "WebKitErrorDomain", code: 204)),
            .none
        )
        XCTAssertEqual(
            PageLoadErrorKind.classify(NSError(domain: "WebKitErrorDomain", code: 999)),
            .unknown
        )
    }

    func testCrashPresentationHasDedicatedCopyAndIcon() {
        let presentation = PageLoadErrorPresentation(kind: .crash)

        XCTAssertEqual(presentation?.title, "网页已停止运行")
        XCTAssertEqual(presentation?.message, "页面渲染进程意外退出，请重新加载")
        XCTAssertEqual(presentation?.symbolName, "icloud.slash")
        XCTAssertEqual(presentation?.showsSecurityDetails, false)
    }
}
