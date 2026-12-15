import Foundation

struct ArticleImageAsset: Codable, Equatable {
    var index: Int
    var url: String
    var fileName: String
}

struct ArticleReaderMetrics: Codable, Equatable {
    var result: String
    var strategy: String
    var candidateChars: Int
    var outputChars: Int
    var retainedRatio: Double
    var paragraphCount: Int
    var imageCount: Int
    var durationMs: Int
}

struct ArticleCaptureSnapshot: Codable, Equatable {
    var title: String
    var author: String
    var canonicalUrl: String
    var sourceUrl: String
    var html: String
    var text: String
    var markdown: String
    var images: [ArticleImageAsset]
    var readerMetrics: ArticleReaderMetrics
}

enum ArticleQuality: String, Codable, CaseIterable {
    case complete
    case partial
    case failed
}

enum ArticleSaveFailure: String, Codable, CaseIterable {
    case none
    case extractionUnavailable
    case storageUnavailable
    case pageChanged
    case captureInvalid
    case loadFailed
    case stalled

    init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        if let stringValue = try? container.decode(String.self) {
            self = ArticleSaveFailure(rawValue: stringValue) ?? .none
        } else if let intValue = try? container.decode(Int.self) {
            switch intValue {
            case 0: self = .none
            case 1: self = .extractionUnavailable
            case 2: self = .storageUnavailable
            case 3: self = .pageChanged
            case 4: self = .captureInvalid
            case 5: self = .loadFailed
            case 6: self = .stalled
            default: self = .none
            }
        } else {
            self = .none
        }
    }

    var displayName: String {
        switch self {
        case .none: return "正常"
        case .extractionUnavailable: return "文章提取组件不可用"
        case .storageUnavailable: return "存储空间不足或不可用"
        case .pageChanged: return "网页在保存时发生跳转"
        case .captureInvalid: return "正文内容不足或提取失败"
        case .loadFailed: return "网页载入失败"
        case .stalled: return "保存处理超时"
        }
    }
}

struct ArticleNote: Identifiable, Codable, Equatable {
    var id: String
    var text: String
    var createdAt: TimeInterval
    var updatedAt: TimeInterval
}

struct ArticleHighlight: Identifiable, Codable, Equatable {
    var id: String
    var quote: String
    var prefix: String
    var suffix: String
    var createdAt: TimeInterval
}

struct SavedArticle: Identifiable, Codable, Equatable {
    var id: String
    var sourceUrl: String
    var canonicalUrl: String
    var title: String
    var author: String
    var excerpt: String
    var searchText: String
    var createdAt: TimeInterval
    var updatedAt: TimeInterval
    var readingPosition: Double
    var tags: [String]
    var topics: [String]
    var notes: [ArticleNote]
    var highlights: [ArticleHighlight]
    var archived: Bool
    var quality: ArticleQuality
    var savedImageCount: Int
    var failedImageCount: Int
    var failure: ArticleSaveFailure
    var failureMessage: String
    var bundleSha256: String?

    var isFailed: Bool {
        quality == .failed || failure != .none
    }

    enum CodingKeys: String, CodingKey {
        case id, sourceUrl, canonicalUrl, title, author, excerpt, searchText
        case createdAt, updatedAt, readingPosition, tags, topics, notes, highlights
        case archived, quality, savedImageCount, failedImageCount
        case failure, failureMessage, bundleSha256
    }

    init(
        id: String,
        sourceUrl: String,
        canonicalUrl: String,
        title: String,
        author: String,
        excerpt: String,
        searchText: String,
        createdAt: TimeInterval,
        updatedAt: TimeInterval,
        readingPosition: Double = 0,
        tags: [String] = [],
        topics: [String] = [],
        notes: [ArticleNote] = [],
        highlights: [ArticleHighlight] = [],
        archived: Bool = false,
        quality: ArticleQuality,
        savedImageCount: Int = 0,
        failedImageCount: Int = 0,
        failure: ArticleSaveFailure = .none,
        failureMessage: String = "",
        bundleSha256: String? = nil
    ) {
        self.id = id
        self.sourceUrl = sourceUrl
        self.canonicalUrl = canonicalUrl
        self.title = title
        self.author = author
        self.excerpt = excerpt
        self.searchText = searchText
        self.createdAt = createdAt
        self.updatedAt = updatedAt
        self.readingPosition = readingPosition
        self.tags = tags
        self.topics = topics
        self.notes = notes
        self.highlights = highlights
        self.archived = archived
        self.quality = quality
        self.savedImageCount = savedImageCount
        self.failedImageCount = failedImageCount
        self.failure = failure
        self.failureMessage = failureMessage
        self.bundleSha256 = bundleSha256
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(String.self, forKey: .id)
        sourceUrl = try container.decode(String.self, forKey: .sourceUrl)
        canonicalUrl = try container.decodeIfPresent(String.self, forKey: .canonicalUrl) ?? sourceUrl
        title = try container.decode(String.self, forKey: .title)
        author = try container.decodeIfPresent(String.self, forKey: .author) ?? ""
        excerpt = try container.decodeIfPresent(String.self, forKey: .excerpt) ?? ""
        searchText = try container.decodeIfPresent(String.self, forKey: .searchText) ?? excerpt
        createdAt = try container.decode(TimeInterval.self, forKey: .createdAt)
        updatedAt = try container.decodeIfPresent(TimeInterval.self, forKey: .updatedAt) ?? createdAt
        readingPosition = try container.decodeIfPresent(Double.self, forKey: .readingPosition) ?? 0
        tags = try container.decodeIfPresent([String].self, forKey: .tags) ?? []
        topics = try container.decodeIfPresent([String].self, forKey: .topics) ?? []
        notes = try container.decodeIfPresent([ArticleNote].self, forKey: .notes) ?? []
        highlights = try container.decodeIfPresent([ArticleHighlight].self, forKey: .highlights) ?? []
        archived = try container.decodeIfPresent(Bool.self, forKey: .archived) ?? false
        quality = try container.decodeIfPresent(ArticleQuality.self, forKey: .quality) ?? .complete
        savedImageCount = try container.decodeIfPresent(Int.self, forKey: .savedImageCount) ?? 0
        failedImageCount = try container.decodeIfPresent(Int.self, forKey: .failedImageCount) ?? 0
        failure = try container.decodeIfPresent(ArticleSaveFailure.self, forKey: .failure) ?? .none
        failureMessage = try container.decodeIfPresent(String.self, forKey: .failureMessage) ?? ""
        bundleSha256 = try container.decodeIfPresent(String.self, forKey: .bundleSha256)
    }
}

struct ArticleHighlightSelection: Equatable {
    var quote: String
    var prefix: String
    var suffix: String
}

enum ArticleFilterScope: Int, CaseIterable, Identifiable {
    case all = 0
    case active = 1
    case archived = 2
    case failed = 3

    var id: Int { rawValue }
    var label: String {
        switch self {
        case .all: return "全部"
        case .active: return "未归档"
        case .archived: return "已归档"
        case .failed: return "保存失败"
        }
    }
}

enum ArticlePolicy {
    static let maximumImages = 30
    static let maximumImageBytes = 5 * 1_024 * 1_024
    static let maximumTotalImageBytes = 20 * 1_024 * 1_024
    static let imageTimeBudgetSeconds: TimeInterval = 15.0

    static func validate(_ snapshot: ArticleCaptureSnapshot) -> Bool {
        guard let url = URL(string: snapshot.sourceUrl),
              ["http", "https"].contains(url.scheme?.lowercased() ?? "") else {
            return false
        }
        return snapshot.text.trimmingCharacters(in: .whitespacesAndNewlines).count >= 40
            && !snapshot.html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    static func normalizedLabels(_ values: [String]) -> [String] {
        var seen: Set<String> = []
        return values.compactMap { value in
            let label = value.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !label.isEmpty else { return nil }
            let key = label.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: .current)
            guard seen.insert(key).inserted else { return nil }
            return String(label.prefix(40))
        }
        .prefix(20)
        .map { $0 }
    }

    static func allTags(_ articles: [SavedArticle]) -> [String] {
        var seen = Set<String>()
        var result: [String] = []
        for article in articles {
            for tag in article.tags {
                if seen.insert(tag).inserted {
                    result.append(tag)
                }
            }
        }
        return result.sorted()
    }

    static func allTopics(_ articles: [SavedArticle]) -> [String] {
        var seen = Set<String>()
        var result: [String] = []
        for article in articles {
            for topic in article.topics {
                if seen.insert(topic).inserted {
                    result.append(topic)
                }
            }
        }
        return result.sorted()
    }

    static func filtered(
        _ articles: [SavedArticle],
        query: String,
        scope: ArticleFilterScope = .all,
        tag: String = "",
        topic: String = ""
    ) -> [SavedArticle] {
        let terms = query
            .folding(options: [.caseInsensitive, .diacriticInsensitive], locale: .current)
            .components(separatedBy: .whitespacesAndNewlines)
            .filter { !$0.isEmpty }
        return articles.filter { article in
            switch scope {
            case .all:
                break
            case .active:
                guard !article.archived, !article.isFailed else { return false }
            case .archived:
                guard article.archived else { return false }
            case .failed:
                guard article.isFailed else { return false }
            }

            if !tag.isEmpty {
                guard article.tags.contains(tag) else { return false }
            }

            if !topic.isEmpty {
                guard article.topics.contains(topic) else { return false }
            }

            guard !terms.isEmpty else { return true }
            let haystack = ([
                article.title,
                article.author,
                article.sourceUrl,
                article.canonicalUrl,
                article.searchText
            ]
                + article.tags
                + article.topics
                + article.notes.map(\.text)
                + article.highlights.map(\.quote))
                .joined(separator: "\n")
                .folding(options: [.caseInsensitive, .diacriticInsensitive], locale: .current)
            return terms.allSatisfy { haystack.contains($0) }
        }
        .sorted { $0.updatedAt > $1.updatedAt }
    }

    static func normalizedReadingPosition(_ raw: Double) -> Double {
        guard raw.isFinite, raw > 0 else { return 0 }
        return raw
    }

    static func resolvedReadingScrollOffset(position raw: Double, scrollableHeight: Double) -> Double {
        let normalized = normalizedReadingPosition(raw)
        let boundedHeight = max(0, scrollableHeight.isFinite ? scrollableHeight : 0)
        if normalized > 1.0 {
            return min(boundedHeight, normalized)
        }
        return boundedHeight * min(normalized, 1.0)
    }

    static func recordingTombstone(
        for article: SavedArticle,
        in existing: [ArticleTombstone],
        retentionSeconds: TimeInterval = 60 * 24 * 3600,
        now: TimeInterval = Date().timeIntervalSince1970
    ) -> [ArticleTombstone] {
        let cutoff = now - retentionSeconds
        let canonical = article.canonicalUrl.isEmpty ? article.sourceUrl : article.canonicalUrl
        return existing.filter {
            $0.deletedAt >= cutoff && $0.id != article.id
        } + [ArticleTombstone(id: article.id, canonicalUrl: canonical, deletedAt: now)]
    }

    static func filtered(_ articles: [SavedArticle], query: String, archived: Bool) -> [SavedArticle] {
        filtered(articles, query: query, scope: archived ? .archived : .active)
    }

    static func relocatedRange(for highlight: ArticleHighlight, in text: String) -> Range<String.Index>? {
        let matches = text.ranges(of: highlight.quote)
        guard !matches.isEmpty else { return nil }
        return matches.max { left, right in
            contextScore(left, highlight: highlight, text: text) < contextScore(right, highlight: highlight, text: text)
        }
    }

    private static func contextScore(_ range: Range<String.Index>, highlight: ArticleHighlight, text: String) -> Int {
        let before = String(text[..<range.lowerBound].suffix(highlight.prefix.count))
        let after = String(text[range.upperBound...].prefix(highlight.suffix.count))
        return commonSuffix(before, highlight.prefix) + commonPrefix(after, highlight.suffix)
    }

    private static func commonPrefix(_ lhs: String, _ rhs: String) -> Int {
        zip(lhs, rhs).prefix { $0 == $1 }.count
    }

    private static func commonSuffix(_ lhs: String, _ rhs: String) -> Int {
        commonPrefix(String(lhs.reversed()), String(rhs.reversed()))
    }
}

extension Sequence where Element == SavedArticle {
    var allTags: [String] {
        ArticlePolicy.allTags(Array(self))
    }

    var allTopics: [String] {
        ArticlePolicy.allTopics(Array(self))
    }
}

private extension String {
    func ranges(of value: String) -> [Range<String.Index>] {
        guard !value.isEmpty else { return [] }
        var result: [Range<String.Index>] = []
        var start = startIndex
        while start < endIndex, let range = range(of: value, range: start..<endIndex) {
            result.append(range)
            start = range.upperBound
        }
        return result
    }
}
