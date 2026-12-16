import Foundation
import Network

/// Semantic category for main-frame navigation failures on macOS.
public enum PageLoadErrorKind: String, Codable, Equatable {
    case offline
    case networkConnection
    case proxy
    case dns
    case timeout
    case secureConnection
    case certificate
    case clientCertificate
    case redirectLoop
    case invalidURL
    case serverResponse
    case crash
    case fileError
    case authRequired
    case blocked
    case unsupportedContent
    case unknown

    public var symbolName: String {
        switch self {
        case .offline:
            return "wifi.slash"
        case .networkConnection, .secureConnection:
            return "wifi.exclamationmark"
        case .proxy:
            return "network.slash"
        case .dns:
            return "globe"
        case .timeout:
            return "clock.badge.exclamationmark"
        case .certificate:
            return "exclamationmark.shield"
        case .clientCertificate:
            return "person.badge.key"
        case .redirectLoop:
            return "arrow.triangle.2.circlepath"
        case .invalidURL:
            return "link"
        case .serverResponse:
            return "exclamationmark.icloud"
        case .crash:
            return "exclamationmark.triangle"
        case .fileError:
            return "questionmark.folder"
        case .authRequired:
            return "person.crop.circle.badge.exclamationmark"
        case .blocked:
            return "hand.raised"
        case .unsupportedContent:
            return "doc.plaintext"
        case .unknown:
            return "exclamationmark.triangle"
        }
    }

    public var isSecurityWarning: Bool {
        self == .certificate
    }
}

/// Structured user-facing presentation and diagnostic metadata for a page load failure.
public struct PageLoadError: Codable, Equatable {
    public let kind: PageLoadErrorKind
    public let title: String
    public let message: String
    public let diagnosticCode: String?
    public let httpFallbackURL: String?

    public init(
        kind: PageLoadErrorKind,
        title: String,
        message: String,
        diagnosticCode: String? = nil,
        httpFallbackURL: String? = nil
    ) {
        self.kind = kind
        self.title = title
        self.message = message
        self.diagnosticCode = diagnosticCode
        self.httpFallbackURL = httpFallbackURL
    }

    public static func webContentProcessTerminated() -> PageLoadError {
        PageLoadError(
            kind: .crash,
            title: "网页已停止运行",
            message: "页面渲染进程意外退出，请重新加载。",
            diagnosticCode: "WebContentProcessTerminated"
        )
    }

    public func withHTTPUpgradeFallback(_ fallbackURLString: String) -> PageLoadError {
        PageLoadError(
            kind: .secureConnection,
            title: "此网站可能不支持安全连接 (HTTPS)",
            message: "浏览器已自动尝试通过 HTTPS 访问此网站但未能连接，该网站可能仅支持 HTTP。你可以返回主页，或手动以非加密 HTTP 继续访问。",
            diagnosticCode: diagnosticCode,
            httpFallbackURL: fallbackURLString
        )
    }

    public static func conciseMessage(
        for error: Error,
        isNetworkAvailable: Bool? = NetworkReachabilityMonitor.shared.isNetworkAvailable
    ) -> String {
        let nsError = error as NSError
        if (nsError.domain == "com.apple.AuthenticationServices.AuthorizationError" && nsError.code == 1001)
            || (nsError.domain == "com.apple.AuthenticationServices.WebAuthenticationSession" && nsError.code == 1) {
            return "已取消登录"
        }

        let networkDomains: Set<String> = [
            NSURLErrorDomain,
            cfNetworkDomain,
            webKitErrorDomain,
            NSPOSIXErrorDomain,
            NSOSStatusErrorDomain
        ]
        if networkDomains.contains(nsError.domain) {
            if isIgnorableNavigationError(error) {
                return "已取消操作"
            }
            if let classified = from(error, isNetworkAvailable: isNetworkAvailable),
               classified.kind != .unknown {
                return classified.message
            }
        }

        return nsError.localizedDescription.isEmpty ? "操作失败，请稍后重试。" : nsError.localizedDescription
    }

    private static let cfNetworkDomain = "kCFErrorDomainCFNetwork"
    private static let webKitErrorDomain = "WebKitErrorDomain"
    private static let cfStreamErrorDomainKey = "_kCFStreamErrorDomainKey"
    private static let cfStreamErrorCodeKey = "_kCFStreamErrorCodeKey"

    private static let sslCertErrorCodes: Set<Int> = [
        -9807, -9808, -9812, -9813, -9814, -9815, -9825, -9826,
        -9843, -9844, -9845, -9846, -9848, -67818, -67843, -67602, -67820
    ]
    private static let sslDateErrorCodes: Set<Int> = [-9814, -9815, -67818]
    private static let sslHostnameMismatchCodes: Set<Int> = [-9843, -67602]
    private static let sslTransportResetCodes: Set<Int> = [-9805, -9806, -9816, -9836]
    private static let posixConnectionLostCodes: Set<Int> = [32, 52, 53, 54, 57, 61, 64, 65]
    private static let cfNetworkProxyCodes: Set<Int> = [306, 308, 309, 310]

    public static func isIgnorableNavigationError(_ error: Error) -> Bool {
        let nsError = error as NSError
        if nsError.domain == NSURLErrorDomain && nsError.code == NSURLErrorCancelled {
            return true
        }
        if nsError.domain == webKitErrorDomain && (nsError.code == 102 || nsError.code == 204) {
            return true
        }
        return false
    }

    public static func isLoopbackOrLocalURL(_ url: URL?) -> Bool {
        guard let url else { return false }
        if url.isFileURL || url.scheme?.lowercased() == "zhuo-extension" {
            return true
        }
        guard let host = url.host?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased(),
              !host.isEmpty else {
            return false
        }
        return host == "localhost"
            || host == "127.0.0.1"
            || host == "0.0.0.0"
            || host == "::1"
            || host == "[::1]"
    }

    public static func from(
        _ error: Error,
        failingURL: URL? = nil,
        isNetworkAvailable: Bool? = nil
    ) -> PageLoadError? {
        if isIgnorableNavigationError(error) {
            return nil
        }

        let nsError = error as NSError
        let effectiveURL = failingURL ?? extractFailingURL(from: nsError)
        let isLocal = isLoopbackOrLocalURL(effectiveURL)
        let diagnostic = buildDiagnosticCode(from: nsError)
        let offline = (isNetworkAvailable == false) && !isLocal

        // 1. Explicit certificate / client-certificate errors must never be overridden by offline state.
        if nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain {
            switch nsError.code {
            case NSURLErrorServerCertificateHasBadDate, NSURLErrorServerCertificateNotYetValid:
                return PageLoadError(
                    kind: .certificate,
                    title: "安全证书已过期或尚未生效",
                    message: "此网站的安全证书不在有效期内，请检查设备系统日期与时间是否正确，或确认网站安全性。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorServerCertificateUntrusted, NSURLErrorServerCertificateHasUnknownRoot:
                return PageLoadError(
                    kind: .certificate,
                    title: "安全证书不受信任",
                    message: "无法验证此网站的安全证书，证书可能不受信任、配置异常或被中间网络拦截。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorClientCertificateRejected, NSURLErrorClientCertificateRequired:
                return PageLoadError(
                    kind: .clientCertificate,
                    title: "需要客户端证书",
                    message: "目标服务器需要有效的客户端证书才能完成身份验证。",
                    diagnosticCode: diagnostic
                )
            default:
                break
            }
        }

        // 2. Ambiguous TLS handshake failures (-1200) must inspect underlying stream/OSStatus/network clues.
        if (nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain),
           nsError.code == NSURLErrorSecureConnectionFailed {
            if let classified = classifySecureConnectionFailure(
                nsError: nsError,
                diagnostic: diagnostic,
                isOffline: offline
            ) {
                return classified
            }
        }

        // 3. Non-network URL / file / auth / redirect / WebKit policy errors (never overridden by offline state).
        if nsError.domain == NSURLErrorDomain {
            switch nsError.code {
            case NSURLErrorBadURL, NSURLErrorUnsupportedURL:
                return PageLoadError(
                    kind: .invalidURL,
                    title: "网址无效",
                    message: "无法识别该网址格式，请检查地址拼写后重试。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorFileDoesNotExist:
                return PageLoadError(
                    kind: .fileError,
                    title: "找不到文件",
                    message: "找不到目标本地文件或扩展资源，可能已被移动或删除。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorFileIsDirectory:
                return PageLoadError(
                    kind: .fileError,
                    title: "无法打开文件夹",
                    message: "目标地址指向一个文件夹，无法直接作为网页打开。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorNoPermissionsToReadFile:
                return PageLoadError(
                    kind: .fileError,
                    title: "没有访问权限",
                    message: "没有权限读取该本地文件，请检查文件访问权限。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorUserCancelledAuthentication:
                return PageLoadError(
                    kind: .authRequired,
                    title: "已取消身份验证",
                    message: "你已取消该网站的身份验证，重新加载后可再次输入凭据。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorUserAuthenticationRequired:
                return PageLoadError(
                    kind: .authRequired,
                    title: "需要身份验证",
                    message: "访问此页面需要有效的身份验证凭据，重新加载并登录。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorRedirectToNonExistentLocation:
                return PageLoadError(
                    kind: .redirectLoop,
                    title: "重定向目标无效",
                    message: "服务器返回了无效的重定向地址，无法继续加载。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorHTTPTooManyRedirects:
                return PageLoadError(
                    kind: .redirectLoop,
                    title: "重定向次数过多",
                    message: "该网页重定向次数过多，无法完成加载，可尝试清除该站点 Cookie 后重试。",
                    diagnosticCode: diagnostic
                )
            case NSURLErrorAppTransportSecurityRequiresSecureConnection:
                return PageLoadError(
                    kind: .secureConnection,
                    title: "需要安全连接",
                    message: "该页面需要通过 HTTPS 安全连接访问。",
                    diagnosticCode: diagnostic
                )
            default:
                break
            }
        } else if nsError.domain == webKitErrorDomain {
            switch nsError.code {
            case 101:
                return PageLoadError(
                    kind: .invalidURL,
                    title: "网址无效",
                    message: "无法显示该网址，请检查地址是否受支持。",
                    diagnosticCode: diagnostic
                )
            case 103:
                return PageLoadError(
                    kind: .unsupportedContent,
                    title: "无法直接显示此内容",
                    message: "当前内容类型无法在网页中直接预览，可尝试下载后查看。",
                    diagnosticCode: diagnostic
                )
            case 104:
                return PageLoadError(
                    kind: .blocked,
                    title: "页面加载已被阻止",
                    message: "此页面已被内容拦截器或安全策略阻止加载。",
                    diagnosticCode: diagnostic
                )
            default:
                break
            }
        }

        // 4. Whole-machine offline override for network-dependent errors.
        if offline {
            return makeOfflineError(diagnosticCode: diagnostic)
        }

        // 5. Remaining domain/code mappings.
        if nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain {
            switch nsError.code {
            case NSURLErrorNotConnectedToInternet,
                 NSURLErrorInternationalRoamingOff,
                 NSURLErrorCallIsActive,
                 NSURLErrorDataNotAllowed:
                return makeOfflineError(diagnosticCode: diagnostic)
            case let code where nsError.domain == cfNetworkDomain && (cfNetworkProxyCodes.contains(code) || (120...129).contains(code)):
                return makeProxyError(diagnosticCode: diagnostic)
            case NSURLErrorCannotFindHost, NSURLErrorDNSLookupFailed:
                return makeDNSError(diagnosticCode: diagnostic)
            case 1, 2 where nsError.domain == cfNetworkDomain:
                return makeDNSError(diagnosticCode: diagnostic)
            case NSURLErrorTimedOut:
                return makeTimeoutError(diagnosticCode: diagnostic)
            case NSURLErrorCannotConnectToHost, NSURLErrorNetworkConnectionLost:
                return makeNetworkConnectionError(diagnosticCode: diagnostic)
            case 302 where nsError.domain == cfNetworkDomain:
                return makeNetworkConnectionError(diagnosticCode: diagnostic)
            case NSURLErrorResourceUnavailable,
                 NSURLErrorBadServerResponse,
                 NSURLErrorZeroByteResource,
                 NSURLErrorCannotDecodeRawData,
                 NSURLErrorCannotDecodeContentData,
                 NSURLErrorCannotParseResponse:
                return PageLoadError(
                    kind: .serverResponse,
                    title: "服务器响应异常",
                    message: "服务器返回了无效响应，请稍后重新加载。",
                    diagnosticCode: diagnostic
                )
            default:
                break
            }
        }

        let fallbackMessage = nsError.localizedDescription.isEmpty
            ? "无法打开该网页，请检查网络后重试。"
            : nsError.localizedDescription
        return PageLoadError(
            kind: .unknown,
            title: "无法打开此页面",
            message: fallbackMessage,
            diagnosticCode: diagnostic
        )
    }

    // MARK: - Private Helpers

    private static func classifySecureConnectionFailure(
        nsError: NSError,
        diagnostic: String,
        isOffline: Bool
    ) -> PageLoadError? {
        for candidate in errorChain(from: nsError, maxDepth: 5) {
            if let streamInfo = extractCFStreamError(from: candidate) {
                if streamInfo.domain == 3 {
                    if sslCertErrorCodes.contains(streamInfo.code) {
                        return makeCertificateError(forOSStatus: streamInfo.code, diagnosticCode: diagnostic)
                    }
                    if streamInfo.code == -9847 {
                        return isOffline
                            ? makeOfflineError(diagnosticCode: diagnostic)
                            : makeTimeoutError(diagnosticCode: diagnostic)
                    }
                    if sslTransportResetCodes.contains(streamInfo.code) {
                        return isOffline
                            ? makeOfflineError(diagnosticCode: diagnostic)
                            : makeNetworkConnectionError(diagnosticCode: diagnostic)
                    }
                } else if streamInfo.domain == 1 {
                    if streamInfo.code == 50 || streamInfo.code == 51 {
                        return makeOfflineError(diagnosticCode: diagnostic)
                    }
                    if streamInfo.code == 60 {
                        return isOffline
                            ? makeOfflineError(diagnosticCode: diagnostic)
                            : makeTimeoutError(diagnosticCode: diagnostic)
                    }
                    if posixConnectionLostCodes.contains(streamInfo.code) {
                        return isOffline
                            ? makeOfflineError(diagnosticCode: diagnostic)
                            : makeNetworkConnectionError(diagnosticCode: diagnostic)
                    }
                }
            }

            if candidate.domain == NSOSStatusErrorDomain && sslCertErrorCodes.contains(candidate.code) {
                return makeCertificateError(forOSStatus: candidate.code, diagnosticCode: diagnostic)
            }
            if candidate.domain == NSPOSIXErrorDomain {
                if candidate.code == 50 || candidate.code == 51 {
                    return makeOfflineError(diagnosticCode: diagnostic)
                }
                if candidate.code == 60 {
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeTimeoutError(diagnosticCode: diagnostic)
                }
                if posixConnectionLostCodes.contains(candidate.code) {
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeNetworkConnectionError(diagnosticCode: diagnostic)
                }
            }
            if candidate.domain == cfNetworkDomain {
                if cfNetworkProxyCodes.contains(candidate.code) || (120...129).contains(candidate.code) {
                    return makeProxyError(diagnosticCode: diagnostic)
                }
                if candidate.code == 1 || candidate.code == 2 {
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeDNSError(diagnosticCode: diagnostic)
                }
                if candidate.code == 302 {
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeNetworkConnectionError(diagnosticCode: diagnostic)
                }
            }
            if candidate.domain == NSURLErrorDomain && candidate !== nsError {
                switch candidate.code {
                case NSURLErrorNotConnectedToInternet,
                     NSURLErrorInternationalRoamingOff,
                     NSURLErrorCallIsActive,
                     NSURLErrorDataNotAllowed:
                    return makeOfflineError(diagnosticCode: diagnostic)
                case NSURLErrorCannotFindHost, NSURLErrorDNSLookupFailed:
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeDNSError(diagnosticCode: diagnostic)
                case NSURLErrorTimedOut:
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeTimeoutError(diagnosticCode: diagnostic)
                case NSURLErrorNetworkConnectionLost, NSURLErrorCannotConnectToHost:
                    return isOffline
                        ? makeOfflineError(diagnosticCode: diagnostic)
                        : makeNetworkConnectionError(diagnosticCode: diagnostic)
                default:
                    break
                }
            }
        }

        if nsError.userInfo[NSURLErrorFailingURLPeerTrustErrorKey] != nil {
            return PageLoadError(
                kind: .certificate,
                title: "安全证书验证失败",
                message: "无法验证此网站的安全证书，证书可能不受信任、已过期或存在安全风险。",
                diagnosticCode: diagnostic
            )
        }

        if isOffline {
            return makeOfflineError(diagnosticCode: diagnostic)
        }

        return PageLoadError(
            kind: .secureConnection,
            title: "无法建立安全连接",
            message: "无法与服务器建立安全连接 (HTTPS)，可能是当前网络异常、代理/VPN 配置问题或服务器暂不可达，请检查网络后重试。",
            diagnosticCode: diagnostic
        )
    }

    private static func makeCertificateError(forOSStatus code: Int, diagnosticCode: String) -> PageLoadError {
        if sslDateErrorCodes.contains(code) {
            return PageLoadError(
                kind: .certificate,
                title: "安全证书已过期或尚未生效",
                message: "此网站的安全证书不在有效期内，请检查设备系统日期与时间是否正确，或确认网站安全性。",
                diagnosticCode: diagnosticCode
            )
        }
        if sslHostnameMismatchCodes.contains(code) {
            return PageLoadError(
                kind: .certificate,
                title: "安全证书与域名不匹配",
                message: "此网站的安全证书与当前访问的域名不一致，可能存在配置错误或安全风险。",
                diagnosticCode: diagnosticCode
            )
        }
        return PageLoadError(
            kind: .certificate,
            title: "安全证书验证失败",
            message: "无法验证此网站的安全证书，证书可能不受信任、已过期或存在安全风险。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func makeOfflineError(diagnosticCode: String) -> PageLoadError {
        PageLoadError(
            kind: .offline,
            title: "网络连接已断开",
            message: "当前设备似乎未连接到互联网，请检查 Wi-Fi、网络或代理/VPN 设置后重试。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func makeProxyError(diagnosticCode: String) -> PageLoadError {
        PageLoadError(
            kind: .proxy,
            title: "代理连接失败",
            message: "无法通过当前系统代理或 VPN 连接到网络，请检查代理/VPN 设置后重试。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func makeDNSError(diagnosticCode: String) -> PageLoadError {
        PageLoadError(
            kind: .dns,
            title: "找不到该网站",
            message: "无法解析该服务器域名，请检查网址拼写、网络连接或 DNS 设置后重试。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func makeTimeoutError(diagnosticCode: String) -> PageLoadError {
        PageLoadError(
            kind: .timeout,
            title: "连接超时",
            message: "与服务器的连接超时，请检查当前网络状况或稍后重试。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func makeNetworkConnectionError(diagnosticCode: String) -> PageLoadError {
        PageLoadError(
            kind: .networkConnection,
            title: "网络连接异常",
            message: "无法连接到该服务器或连接意外中断，请检查网络连接、代理/VPN 设置后重试。",
            diagnosticCode: diagnosticCode
        )
    }

    private static func extractFailingURL(from nsError: NSError) -> URL? {
        if let failingURL = nsError.userInfo[NSURLErrorFailingURLErrorKey] as? URL {
            return failingURL
        }
        if let failingString = nsError.userInfo[NSURLErrorFailingURLStringErrorKey] as? String {
            return URL(string: failingString)
        }
        return nil
    }

    private static func errorChain(from nsError: NSError, maxDepth: Int) -> [NSError] {
        var result: [NSError] = []
        var current: NSError? = nsError
        var depth = 0
        while let error = current, depth < maxDepth {
            result.append(error)
            current = error.userInfo[NSUnderlyingErrorKey] as? NSError
            depth += 1
        }
        return result
    }

    private static func extractCFStreamError(from nsError: NSError) -> (domain: Int, code: Int)? {
        guard let domainNum = nsError.userInfo[cfStreamErrorDomainKey] as? NSNumber,
              let codeNum = nsError.userInfo[cfStreamErrorCodeKey] as? NSNumber else {
            return nil
        }
        let code = codeNum.intValue
        guard code != 0 else { return nil }
        return (domainNum.intValue, code)
    }

    private static func buildDiagnosticCode(from nsError: NSError) -> String {
        let base = "\(nsError.domain) (\(nsError.code))"
        for candidate in errorChain(from: nsError, maxDepth: 5) {
            if let streamInfo = extractCFStreamError(from: candidate) {
                switch streamInfo.domain {
                case 1:
                    return "\(base) · POSIX (\(streamInfo.code))"
                case 3:
                    return "\(base) · SSL (\(streamInfo.code))"
                default:
                    return "\(base) · CFStream \(streamInfo.domain) (\(streamInfo.code))"
                }
            }
        }
        if let underlying = nsError.userInfo[NSUnderlyingErrorKey] as? NSError,
           underlying.domain != nsError.domain || underlying.code != nsError.code {
            return "\(base) · \(underlying.domain) (\(underlying.code))"
        }
        return base
    }
}

/// Thread-safe process-wide network reachability monitor backed by `NWPathMonitor`.
public final class NetworkReachabilityMonitor {
    public static let shared = NetworkReachabilityMonitor()

    private let lock = NSLock()
    private let queue = DispatchQueue(label: "com.youdroid.zhuobrowser.network-reachability", qos: .utility)
    private var monitor: NWPathMonitor?
    private var isStarted = false
    private var latestStatus: NWPath.Status?

    private init() {}

    /// Returns `nil` if the monitor has not been started or has not yet received an initial path update.
    public var isNetworkAvailable: Bool? {
        lock.lock()
        defer { lock.unlock() }
        guard isStarted, let status = latestStatus else { return nil }
        return status == .satisfied
    }

    public func startIfNeeded() {
        guard !RuntimeEnvironment.isRunningUnitTests else { return }
        lock.lock()
        if isStarted {
            lock.unlock()
            return
        }
        isStarted = true
        let newMonitor = NWPathMonitor()
        newMonitor.pathUpdateHandler = { [weak self] path in
            guard let self else { return }
            self.lock.lock()
            self.latestStatus = path.status
            self.lock.unlock()
        }
        self.monitor = newMonitor
        lock.unlock()
        newMonitor.start(queue: queue)
    }
}
