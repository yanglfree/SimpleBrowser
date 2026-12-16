import Foundation
import Network

final class NetworkReachabilityMonitor {
    static let shared = NetworkReachabilityMonitor()

    private let lock = NSLock()
    private let queue = DispatchQueue(label: "com.youdroid.zhuobrowser.ios.network-reachability", qos: .utility)
    private var monitor: NWPathMonitor?
    private var isStarted = false
    private var latestStatus: NWPath.Status?

    private init() {}

    var isNetworkAvailable: Bool? {
        lock.lock()
        defer { lock.unlock() }
        guard isStarted, let status = latestStatus else { return nil }
        return status == .satisfied
    }

    func startIfNeeded() {
        guard ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] == nil else {
            return
        }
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

enum PageLoadErrorKind: String, Codable, Equatable {
    case none
    case offline
    case timeout
    case dns
    case secureConnection
    case certificate
    case crash
    case redirectLoop
    case invalidURL
    case blocked
    case authRequired
    case unknown

    private static let cfNetworkDomain = "kCFErrorDomainCFNetwork"
    private static let webKitErrorDomain = "WebKitErrorDomain"
    private static let sslCertErrorCodes: Set<Int> = [
        -9807, -9808, -9812, -9813, -9814, -9815, -9825, -9826,
        -9843, -9844, -9845, -9846, -9848, -67818, -67843, -67602, -67820
    ]
    private static let sslTransportResetCodes: Set<Int> = [-9805, -9806, -9816, -9836]
    private static let posixConnectionLostCodes: Set<Int> = [32, 50, 51, 52, 53, 54, 57, 61, 64, 65]
    private static let cfNetworkProxyCodes: Set<Int> = [302, 306, 308, 309, 310]

    static func isLoopbackOrLocalURL(_ url: URL?) -> Bool {
        guard let url else { return false }
        if url.isFileURL {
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

    static func classify(
        _ error: Error,
        failingURL: URL? = nil,
        isNetworkAvailable: Bool? = nil
    ) -> PageLoadErrorKind {
        let nsError = error as NSError
        if nsError.domain == NSURLErrorDomain && nsError.code == NSURLErrorCancelled {
            return .none
        }
        if nsError.domain == webKitErrorDomain && (nsError.code == 102 || nsError.code == 204) {
            return .none
        }

        let effectiveURL = failingURL ?? extractFailingURL(from: nsError)
        let offline = (isNetworkAvailable == false) && !isLoopbackOrLocalURL(effectiveURL)

        // 1. Explicit certificate errors must never be masked by offline state.
        if nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain {
            switch nsError.code {
            case NSURLErrorServerCertificateHasBadDate,
                 NSURLErrorServerCertificateUntrusted,
                 NSURLErrorServerCertificateHasUnknownRoot,
                 NSURLErrorServerCertificateNotYetValid,
                 NSURLErrorClientCertificateRejected,
                 NSURLErrorClientCertificateRequired:
                return .certificate
            default:
                break
            }
        }

        // 2. Ambiguous TLS handshake failures (-1200) inspect underlying stream/OSStatus/network clues.
        if (nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain),
           nsError.code == NSURLErrorSecureConnectionFailed {
            return classifySecureConnectionFailure(nsError, isOffline: offline)
        }

        // 3. Non-network URL / redirect / auth / blocked errors (never overridden by offline state).
        if nsError.domain == NSURLErrorDomain {
            switch nsError.code {
            case NSURLErrorBadURL, NSURLErrorUnsupportedURL:
                return .invalidURL
            case NSURLErrorHTTPTooManyRedirects, NSURLErrorRedirectToNonExistentLocation:
                return .redirectLoop
            case NSURLErrorUserCancelledAuthentication, NSURLErrorUserAuthenticationRequired:
                return .authRequired
            default:
                break
            }
        } else if nsError.domain == webKitErrorDomain {
            switch nsError.code {
            case 101:
                return .invalidURL
            case 104:
                return .blocked
            default:
                break
            }
        }

        // 4. Whole-machine offline override for network-dependent errors.
        if offline {
            return .offline
        }

        // 5. Remaining domain/code mappings.
        if nsError.domain == NSURLErrorDomain || nsError.domain == cfNetworkDomain {
            switch nsError.code {
            case NSURLErrorNotConnectedToInternet,
                 NSURLErrorNetworkConnectionLost,
                 NSURLErrorCannotConnectToHost,
                 NSURLErrorInternationalRoamingOff,
                 NSURLErrorCallIsActive,
                 NSURLErrorDataNotAllowed:
                return .offline
            case let code where nsError.domain == cfNetworkDomain && (cfNetworkProxyCodes.contains(code) || (120...129).contains(code)):
                return .offline
            case NSURLErrorTimedOut:
                return .timeout
            case NSURLErrorCannotFindHost, NSURLErrorDNSLookupFailed:
                return .dns
            case 1, 2 where nsError.domain == cfNetworkDomain:
                return .dns
            default:
                break
            }
        }

        return .unknown
    }

    static func conciseMessage(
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
            let kind = classify(error, isNetworkAvailable: isNetworkAvailable)
            switch kind {
            case .none:
                return "已取消操作"
            case .offline:
                return "当前设备似乎未连接到互联网，请检查网络或代理设置后重试。"
            case .timeout:
                return "请求超时，请检查当前网络状况后重试。"
            case .dns:
                return "无法解析服务器域名，请检查网络连接或 DNS 设置。"
            case .secureConnection:
                return "无法建立安全连接 (HTTPS)，请检查网络或代理/VPN 设置后重试。"
            case .certificate:
                return "安全证书验证失败，请检查网络环境或系统时间。"
            case .redirectLoop:
                return "重定向次数过多，无法完成请求。"
            case .invalidURL:
                return "无效的请求地址。"
            case .blocked:
                return "请求已被安全策略阻止。"
            case .authRequired:
                return "需要有效的身份验证凭据。"
            case .crash, .unknown:
                break
            }
        }

        return nsError.localizedDescription.isEmpty ? "操作失败，请稍后重试。" : nsError.localizedDescription
    }

    private static func classifySecureConnectionFailure(_ nsError: NSError, isOffline: Bool) -> PageLoadErrorKind {
        var current: NSError? = nsError
        var depth = 0
        while let candidate = current, depth < 5 {
            if let domainNum = candidate.userInfo["_kCFStreamErrorDomainKey"] as? NSNumber,
               let codeNum = candidate.userInfo["_kCFStreamErrorCodeKey"] as? NSNumber,
               codeNum.intValue != 0 {
                let streamDomain = domainNum.intValue
                let streamCode = codeNum.intValue
                if streamDomain == 3 {
                    if sslCertErrorCodes.contains(streamCode) {
                        return .certificate
                    }
                    if streamCode == -9847 {
                        return isOffline ? .offline : .timeout
                    }
                    if sslTransportResetCodes.contains(streamCode) {
                        return .offline
                    }
                } else if streamDomain == 1 {
                    if streamCode == 60 {
                        return isOffline ? .offline : .timeout
                    }
                    if posixConnectionLostCodes.contains(streamCode) {
                        return .offline
                    }
                }
            }

            if candidate.domain == NSOSStatusErrorDomain && sslCertErrorCodes.contains(candidate.code) {
                return .certificate
            }
            if candidate.domain == NSPOSIXErrorDomain {
                if candidate.code == 60 {
                    return isOffline ? .offline : .timeout
                }
                if posixConnectionLostCodes.contains(candidate.code) {
                    return .offline
                }
            }
            if candidate.domain == cfNetworkDomain {
                if candidate.code == 1 || candidate.code == 2 {
                    return isOffline ? .offline : .dns
                }
                if cfNetworkProxyCodes.contains(candidate.code) || (120...129).contains(candidate.code) {
                    return .offline
                }
            }
            if candidate.domain == NSURLErrorDomain && candidate !== nsError {
                switch candidate.code {
                case NSURLErrorNotConnectedToInternet,
                     NSURLErrorNetworkConnectionLost,
                     NSURLErrorCannotConnectToHost,
                     NSURLErrorInternationalRoamingOff,
                     NSURLErrorCallIsActive,
                     NSURLErrorDataNotAllowed:
                    return .offline
                case NSURLErrorTimedOut:
                    return isOffline ? .offline : .timeout
                case NSURLErrorCannotFindHost, NSURLErrorDNSLookupFailed:
                    return isOffline ? .offline : .dns
                default:
                    break
                }
            }

            current = candidate.userInfo[NSUnderlyingErrorKey] as? NSError
            depth += 1
        }

        if nsError.userInfo[NSURLErrorFailingURLPeerTrustErrorKey] != nil {
            return .certificate
        }

        if isOffline {
            return .offline
        }

        return .secureConnection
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

    static func failingURLString(from error: Error, fallback: String) -> String {
        if let url = (error as? URLError)?.failingURL?.absoluteString,
           !url.isEmpty,
           !url.hasPrefix("about:") {
            return url
        }
        if let raw = (error as NSError).userInfo[NSURLErrorFailingURLStringErrorKey] as? String,
           !raw.isEmpty,
           !raw.hasPrefix("about:") {
            return raw
        }
        return fallback
    }
}

struct BrowserTab: Identifiable, Equatable, Codable {
    var id: String
    var url: String
    var failedURL: String = ""
    var title: String
    var isPrivate: Bool
    var isLoading: Bool
    var progress: Double
    var canGoBack: Bool
    var canGoForward: Bool
    var lastVisitedAt: TimeInterval
    var isReader: Bool
    var isDesktop: Bool
    var isPinned: Bool
    var scrollY: Double
    var readerScrollY: Double
    var scrollSavedAt: TimeInterval
    var readerScrollSavedAt: TimeInterval
    var formDraft: String
    var securityState: SiteSecurityState
    var loadError: PageLoadErrorKind

    static func home(isPrivate: Bool) -> BrowserTab {
        BrowserTab(
            id: UUID().uuidString,
            url: URLPolicy.homeURL,
            failedURL: "",
            title: isPrivate ? "无痕" : "新标签页",
            isPrivate: isPrivate,
            isLoading: false,
            progress: 0,
            canGoBack: false,
            canGoForward: false,
            lastVisitedAt: Date().timeIntervalSince1970,
            isReader: false,
            isDesktop: false,
            isPinned: false,
            scrollY: 0,
            readerScrollY: 0,
            scrollSavedAt: 0,
            readerScrollSavedAt: 0,
            formDraft: "",
            securityState: .unknown,
            loadError: .none
        )
    }

    var displayAddressURL: String {
        if loadError != .none, !failedURL.isEmpty {
            return failedURL
        }
        return url
    }

    var displayTitle: String {
        if !title.isEmpty && title != url {
            return title
        }
        let host = URLPolicy.displayHost(displayAddressURL)
        return host.isEmpty ? (isPrivate ? "无痕" : "新标签页") : host
    }

    init(
        id: String,
        url: String,
        failedURL: String = "",
        title: String,
        isPrivate: Bool,
        isLoading: Bool,
        progress: Double,
        canGoBack: Bool,
        canGoForward: Bool = false,
        lastVisitedAt: TimeInterval,
        isReader: Bool,
        isDesktop: Bool,
        isPinned: Bool = false,
        scrollY: Double = 0,
        readerScrollY: Double = 0,
        scrollSavedAt: TimeInterval = 0,
        readerScrollSavedAt: TimeInterval = 0,
        formDraft: String = "",
        securityState: SiteSecurityState = .unknown,
        loadError: PageLoadErrorKind = .none
    ) {
        self.id = id
        self.url = url
        self.failedURL = failedURL
        self.title = title
        self.isPrivate = isPrivate
        self.isLoading = isLoading
        self.progress = progress
        self.canGoBack = canGoBack
        self.canGoForward = canGoForward
        self.lastVisitedAt = lastVisitedAt
        self.isReader = isReader
        self.isDesktop = isDesktop
        self.isPinned = isPinned
        self.scrollY = scrollY
        self.readerScrollY = readerScrollY
        self.scrollSavedAt = scrollSavedAt
        self.readerScrollSavedAt = readerScrollSavedAt
        self.formDraft = formDraft
        self.securityState = securityState
        self.loadError = loadError
    }

    enum CodingKeys: String, CodingKey {
        case id, url, failedURL, title, isPrivate, isLoading, progress, canGoBack, canGoForward
        case lastVisitedAt, isReader, isDesktop, isPinned
        case scrollY, readerScrollY, scrollSavedAt, readerScrollSavedAt, formDraft, securityState, loadError
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(String.self, forKey: .id)
        url = try container.decode(String.self, forKey: .url)
        failedURL = try container.decodeIfPresent(String.self, forKey: .failedURL) ?? ""
        title = try container.decode(String.self, forKey: .title)
        isPrivate = try container.decode(Bool.self, forKey: .isPrivate)
        isLoading = try container.decodeIfPresent(Bool.self, forKey: .isLoading) ?? false
        progress = try container.decodeIfPresent(Double.self, forKey: .progress) ?? 0
        canGoBack = try container.decodeIfPresent(Bool.self, forKey: .canGoBack) ?? false
        canGoForward = try container.decodeIfPresent(Bool.self, forKey: .canGoForward) ?? false
        lastVisitedAt = try container.decode(TimeInterval.self, forKey: .lastVisitedAt)
        isReader = try container.decodeIfPresent(Bool.self, forKey: .isReader) ?? false
        isDesktop = try container.decodeIfPresent(Bool.self, forKey: .isDesktop) ?? false
        isPinned = try container.decodeIfPresent(Bool.self, forKey: .isPinned) ?? false
        scrollY = try container.decodeIfPresent(Double.self, forKey: .scrollY) ?? 0
        readerScrollY = try container.decodeIfPresent(Double.self, forKey: .readerScrollY) ?? 0
        scrollSavedAt = try container.decodeIfPresent(TimeInterval.self, forKey: .scrollSavedAt) ?? 0
        readerScrollSavedAt = try container.decodeIfPresent(TimeInterval.self, forKey: .readerScrollSavedAt) ?? 0
        formDraft = try container.decodeIfPresent(String.self, forKey: .formDraft) ?? ""
        securityState = try container.decodeIfPresent(SiteSecurityState.self, forKey: .securityState) ?? .unknown
        loadError = try container.decodeIfPresent(PageLoadErrorKind.self, forKey: .loadError) ?? .none
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(id, forKey: .id)
        try container.encode(url, forKey: .url)
        try container.encode(failedURL, forKey: .failedURL)
        try container.encode(title, forKey: .title)
        try container.encode(isPrivate, forKey: .isPrivate)
        try container.encode(isLoading, forKey: .isLoading)
        try container.encode(progress, forKey: .progress)
        try container.encode(canGoBack, forKey: .canGoBack)
        try container.encode(canGoForward, forKey: .canGoForward)
        try container.encode(lastVisitedAt, forKey: .lastVisitedAt)
        try container.encode(isReader, forKey: .isReader)
        try container.encode(isDesktop, forKey: .isDesktop)
        try container.encode(isPinned, forKey: .isPinned)
        try container.encode(scrollY, forKey: .scrollY)
        try container.encode(readerScrollY, forKey: .readerScrollY)
        try container.encode(scrollSavedAt, forKey: .scrollSavedAt)
        try container.encode(readerScrollSavedAt, forKey: .readerScrollSavedAt)
        try container.encode(formDraft, forKey: .formDraft)
        try container.encode(securityState, forKey: .securityState)
        try container.encode(loadError, forKey: .loadError)
    }
}

struct PersistedSession: Codable {
    var tabs: [BrowserTab]
    var activeTabID: String
}
