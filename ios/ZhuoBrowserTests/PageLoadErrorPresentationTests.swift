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
