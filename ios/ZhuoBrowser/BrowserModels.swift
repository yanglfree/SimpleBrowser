import Foundation

enum PageLoadErrorKind: String, Codable, Equatable {
    case none
    case offline
    case timeout
    case dns
    case certificate
    case crash
    case unknown

    static func classify(_ error: Error) -> PageLoadErrorKind {
        let nsError = error as NSError
        if nsError.domain == NSURLErrorDomain && nsError.code == NSURLErrorCancelled {
            return .none
        }
        if nsError.domain == "WebKitErrorDomain" && (nsError.code == 102 || nsError.code == 204) {
            return .none
        }
        let code = (error as? URLError)?.code
        switch code {
        case .cancelled:
            return .none
        case .notConnectedToInternet, .networkConnectionLost, .cannotConnectToHost,
             .internationalRoamingOff, .dataNotAllowed:
            return .offline
        case .timedOut:
            return .timeout
        case .cannotFindHost, .dnsLookupFailed:
            return .dns
        case .secureConnectionFailed, .serverCertificateHasBadDate,
             .serverCertificateUntrusted, .serverCertificateHasUnknownRoot,
             .serverCertificateNotYetValid, .clientCertificateRejected,
             .clientCertificateRequired:
            return .certificate
        default:
            return .unknown
        }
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
