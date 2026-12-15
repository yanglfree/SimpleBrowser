import CryptoKit
import Foundation

@MainActor
final class ArticleStore: ObservableObject {
    @Published private(set) var articles: [SavedArticle] = []
    @Published private(set) var tombstones: [ArticleTombstone] = []
    @Published private(set) var capturingURLs: Set<String> = []

    var allTags: [String] { articles.allTags }
    var allTopics: [String] { articles.allTopics }

    private let rootDirectory: URL
    private let manifestURL: URL
    private let tombstonesURL: URL
    private let ephemeralSession: URLSession
    private var mutationTail: Task<Void, Never>?

    init(rootDirectory: URL? = nil, session: URLSession? = nil) {
        let base = rootDirectory ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Articles", isDirectory: true)
        self.rootDirectory = base
        self.manifestURL = base.appendingPathComponent("manifest.json")
        self.tombstonesURL = base.appendingPathComponent("tombstones.json")
        if let session {
            self.ephemeralSession = session
        } else {
            let config = URLSessionConfiguration.ephemeral
            config.httpCookieAcceptPolicy = .never
            config.httpShouldSetCookies = false
            config.urlCredentialStorage = nil
            config.timeoutIntervalForRequest = 5.0
            config.timeoutIntervalForResource = 5.0
            config.httpAdditionalHeaders = ["Accept": "image/*"]
            self.ephemeralSession = URLSession(configuration: config)
        }
        try? FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        restore()
    }

    func articleDirectory(_ id: String) -> URL {
        let component = safeID(id)
        return rootDirectory.appendingPathComponent(component.isEmpty ? "_invalid" : component, isDirectory: true)
    }

    func htmlURL(for article: SavedArticle) -> URL? {
        let url = articleDirectory(article.id).appendingPathComponent("article.html")
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }

    func hasContent(for article: SavedArticle) -> Bool {
        htmlURL(for: article) != nil
    }

    func isReadable(_ article: SavedArticle) -> Bool {
        !article.isFailed && htmlURL(for: article) != nil
    }

    func exportURL(for article: SavedArticle, format: ArticleExportFormat) throws -> URL {
        let source = articleDirectory(article.id).appendingPathComponent(format.fileName)
        guard FileManager.default.fileExists(atPath: source.path) else {
            throw CocoaError(.fileNoSuchFile)
        }
        let title = sanitizedFileName(article.title.isEmpty ? "Article" : article.title)
        let finalURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("\(title).\(format.fileExtension)")
        try? FileManager.default.removeItem(at: finalURL)
        var content = try String(contentsOf: source, encoding: .utf8)
        let imagesDirectory = articleDirectory(article.id).appendingPathComponent("images", isDirectory: true)
        let images = (try? FileManager.default.contentsOfDirectory(at: imagesDirectory, includingPropertiesForKeys: nil)) ?? []
        for image in images {
            guard let data = try? Data(contentsOf: image), data.count <= ArticlePolicy.maximumImageBytes else { continue }
            let encoded = "data:\(mimeType(for: image.pathExtension));base64,\(data.base64EncodedString())"
            content = content.replacingOccurrences(of: "images/\(image.lastPathComponent)", with: encoded)
        }
        content = ArticleExportFormatter.replaceUnresolvedImagePaths(in: content)
        let exported: String
        switch format {
        case .markdown:
            exported = ArticleExportFormatter.markdownDocument(article: article, markdown: content)
        case .html:
            exported = ArticleExportFormatter.standaloneHtmlDocument(article: article, html: content)
        }
        try Data(exported.utf8).write(to: finalURL, options: .atomic)
        return finalURL
    }

    @discardableResult
    func save(_ snapshot: ArticleCaptureSnapshot, replacingID: String? = nil) async throws -> SavedArticle {
        let key = snapshot.canonicalUrl.isEmpty ? snapshot.sourceUrl : snapshot.canonicalUrl
        guard !capturingURLs.contains(key), !capturingURLs.contains(snapshot.sourceUrl) else {
            throw ArticleStoreError.captureInProgress
        }
        capturingURLs.insert(key)
        capturingURLs.insert(snapshot.sourceUrl)
        defer {
            capturingURLs.remove(key)
            capturingURLs.remove(snapshot.sourceUrl)
        }

        return try await withMutation {
            let existing = replacingID.flatMap { targetID in
                self.articles.first { $0.id == targetID }
            } ?? self.articles.first { $0.canonicalUrl == key || $0.sourceUrl == snapshot.sourceUrl }
            let id = existing?.id ?? replacingID ?? UUID().uuidString
            let directory = self.articleDirectory(id)
            let staging = self.rootDirectory.appendingPathComponent(".staging-\(UUID().uuidString)", isDirectory: true)
            let stagingImages = staging.appendingPathComponent("images", isDirectory: true)
            try FileManager.default.createDirectory(at: stagingImages, withIntermediateDirectories: true)

            do {
                let imageResult = await self.downloadImages(snapshot.images, to: stagingImages)
                let html = Self.documentHTML(title: snapshot.title, author: snapshot.author, body: snapshot.html)
                try Data(html.utf8).write(to: staging.appendingPathComponent("article.html"), options: .atomic)
                try Data(snapshot.markdown.utf8).write(to: staging.appendingPathComponent("article.md"), options: .atomic)
                try Data(snapshot.text.utf8).write(to: staging.appendingPathComponent("article.txt"), options: .atomic)

                let now = Date().timeIntervalSince1970
                let quality: ArticleQuality = imageResult.failed == 0 && snapshot.readerMetrics.result == "complete" ? .complete : .partial
                let article = SavedArticle(
                    id: id,
                    sourceUrl: snapshot.sourceUrl,
                    canonicalUrl: key,
                    title: snapshot.title.trimmingCharacters(in: .whitespacesAndNewlines),
                    author: snapshot.author.trimmingCharacters(in: .whitespacesAndNewlines),
                    excerpt: String(snapshot.text.prefix(220)),
                    searchText: snapshot.text,
                    createdAt: existing?.createdAt ?? now,
                    updatedAt: now,
                    readingPosition: existing?.readingPosition ?? 0,
                    tags: existing?.tags ?? [],
                    topics: existing?.topics ?? [],
                    notes: existing?.notes ?? [],
                    highlights: existing?.highlights ?? [],
                    archived: existing?.archived ?? false,
                    quality: quality,
                    savedImageCount: imageResult.saved,
                    failedImageCount: imageResult.failed,
                    failure: .none,
                    failureMessage: "",
                    bundleSha256: nil
                )

                let backup = self.rootDirectory.appendingPathComponent(".backup-\(UUID().uuidString)", isDirectory: true)
                let directoryExists = FileManager.default.fileExists(atPath: directory.path)
                if directoryExists {
                    try FileManager.default.moveItem(at: directory, to: backup)
                }

                do {
                    try FileManager.default.moveItem(at: staging, to: directory)
                } catch {
                    if directoryExists {
                        try? FileManager.default.moveItem(at: backup, to: directory)
                    }
                    throw error
                }

                let previousArticles = self.articles
                self.upsertInMemory(article)

                do {
                    try self.persistManifest()
                    if directoryExists {
                        try? FileManager.default.removeItem(at: backup)
                    }
                    return article
                } catch {
                    self.articles = previousArticles
                    try? FileManager.default.removeItem(at: directory)
                    if directoryExists {
                        try? FileManager.default.moveItem(at: backup, to: directory)
                    }
                    throw error
                }
            } catch {
                try? FileManager.default.removeItem(at: staging)
                throw error
            }
        }
    }

    @discardableResult
    func saveFailure(
        id: String? = nil,
        url: String,
        title: String? = nil,
        failure: ArticleSaveFailure,
        message: String
    ) async throws -> SavedArticle {
        try await withMutation {
            let key = url
            let existing = self.articles.first { $0.canonicalUrl == key || $0.sourceUrl == key || (id != nil && $0.id == id) }
            let recordID = existing?.id ?? id ?? UUID().uuidString
            let now = Date().timeIntervalSince1970
            let resolvedTitle: String
            if let title = title?.trimmingCharacters(in: .whitespacesAndNewlines), !title.isEmpty {
                resolvedTitle = title
            } else if let existingTitle = existing?.title, !existingTitle.isEmpty {
                resolvedTitle = existingTitle
            } else {
                resolvedTitle = URLPolicy.displayHost(url)
            }

            let article = SavedArticle(
                id: recordID,
                sourceUrl: existing?.sourceUrl ?? url,
                canonicalUrl: existing?.canonicalUrl ?? url,
                title: resolvedTitle,
                author: existing?.author ?? "",
                excerpt: existing?.excerpt ?? "",
                searchText: existing?.searchText ?? "",
                createdAt: existing?.createdAt ?? now,
                updatedAt: now,
                readingPosition: existing?.readingPosition ?? 0,
                tags: existing?.tags ?? [],
                topics: existing?.topics ?? [],
                notes: existing?.notes ?? [],
                highlights: existing?.highlights ?? [],
                archived: existing?.archived ?? false,
                quality: .failed,
                savedImageCount: 0,
                failedImageCount: 0,
                failure: failure,
                failureMessage: message
            )

            let previousArticles = self.articles
            self.upsertInMemory(article)
            do {
                try self.persistManifest()
                return article
            } catch {
                self.articles = previousArticles
                throw error
            }
        }
    }

    func updateMetadata(_ id: String, tags: [String], topics: [String], note: String? = nil) {
        mutate(id) { article in
            article.tags = ArticlePolicy.normalizedLabels(tags)
            article.topics = ArticlePolicy.normalizedLabels(topics)
            let now = Date().timeIntervalSince1970
            if let note {
                let trimmed = note.trimmingCharacters(in: .whitespacesAndNewlines)
                if trimmed.isEmpty {
                    if article.notes.count <= 1 {
                        article.notes = []
                    }
                } else if article.notes.isEmpty {
                    article.notes = [ArticleNote(id: UUID().uuidString, text: trimmed, createdAt: now, updatedAt: now)]
                } else {
                    article.notes[0].text = trimmed
                    article.notes[0].updatedAt = now
                }
            }
            article.updatedAt = now
        }
    }

    @discardableResult
    func addNote(_ articleID: String, text: String) -> ArticleNote? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let now = Date().timeIntervalSince1970
        let note = ArticleNote(id: UUID().uuidString, text: trimmed, createdAt: now, updatedAt: now)
        mutate(articleID) { article in
            article.notes.append(note)
            article.updatedAt = now
        }
        return note
    }

    func updateNote(_ articleID: String, noteID: String, text: String) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        let now = Date().timeIntervalSince1970
        mutate(articleID) { article in
            guard let index = article.notes.firstIndex(where: { $0.id == noteID }) else { return }
            article.notes[index].text = trimmed
            article.notes[index].updatedAt = now
            article.updatedAt = now
        }
    }

    func removeNote(_ articleID: String, noteID: String) {
        mutate(articleID) { article in
            article.notes.removeAll { $0.id == noteID }
            article.updatedAt = Date().timeIntervalSince1970
        }
    }

    func addHighlight(_ id: String, selection: ArticleHighlightSelection) {
        let quote = selection.quote.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !quote.isEmpty else { return }
        mutate(id) { article in
            guard !article.highlights.contains(where: { $0.quote == quote && $0.prefix == selection.prefix }) else { return }
            article.highlights.append(ArticleHighlight(
                id: UUID().uuidString,
                quote: String(quote.prefix(500)),
                prefix: String(selection.prefix.suffix(80)),
                suffix: String(selection.suffix.prefix(80)),
                createdAt: Date().timeIntervalSince1970
            ))
            article.updatedAt = Date().timeIntervalSince1970
        }
    }

    func removeHighlight(_ articleID: String, highlightID: String) {
        mutate(articleID) { article in
            article.highlights.removeAll { $0.id == highlightID }
            article.updatedAt = Date().timeIntervalSince1970
        }
    }

    func updateReadingPosition(_ id: String, position: Double) {
        guard let index = articles.firstIndex(where: { $0.id == id }) else { return }
        let clamped = min(max(position.isFinite ? position : 0, 0), 1)
        guard abs(articles[index].readingPosition - clamped) >= 0.01 else { return }
        articles[index].readingPosition = clamped
        try? persistManifest()
    }

    func setArchived(_ id: String, archived: Bool) {
        mutate(id) { article in
            article.archived = archived
            article.updatedAt = Date().timeIntervalSince1970
        }
    }

    func remove(_ id: String) {
        Task { [weak self] in
            try? await self?.delete(id)
        }
    }

    func delete(_ id: String) async throws {
        try await withMutation {
            guard let index = self.articles.firstIndex(where: { $0.id == id }) else { return }
            let deletedArticle = self.articles[index]
            let directory = self.articleDirectory(id)
            let trash = self.rootDirectory.appendingPathComponent(".trash-\(UUID().uuidString)", isDirectory: true)
            let dirExists = FileManager.default.fileExists(atPath: directory.path)
            if dirExists {
                try? FileManager.default.moveItem(at: directory, to: trash)
            }
            let previousArticles = self.articles
            let previousTombstones = self.tombstones
            self.articles.remove(at: index)
            self.recordTombstone(for: deletedArticle)
            do {
                try self.persistManifest()
                try self.persistTombstones()
                if dirExists {
                    try? FileManager.default.removeItem(at: trash)
                }
            } catch {
                self.articles = previousArticles
                self.tombstones = previousTombstones
                if dirExists {
                    try? FileManager.default.moveItem(at: trash, to: directory)
                }
                throw error
            }
        }
    }

    private func withMutation<T>(_ operation: @escaping () async throws -> T) async throws -> T {
        let previous = mutationTail
        let currentTask = Task { () throws -> T in
            _ = await previous?.result
            return try await operation()
        }
        mutationTail = Task {
            _ = await currentTask.result
        }
        return try await currentTask.value
    }

    private func upsertInMemory(_ article: SavedArticle) {
        articles.removeAll { $0.id == article.id }
        articles.insert(article, at: 0)
    }

    private func mutate(_ id: String, body: (inout SavedArticle) -> Void) {
        guard let index = articles.firstIndex(where: { $0.id == id }) else { return }
        let previous = articles
        body(&articles[index])
        do {
            try persistManifest()
        } catch {
            articles = previous
        }
    }

    private func restore() {
        if FileManager.default.fileExists(atPath: manifestURL.path),
           let data = try? Data(contentsOf: manifestURL),
           let decoded = try? JSONDecoder().decode([SavedArticle].self, from: data) {
            articles = decoded
        }
        if FileManager.default.fileExists(atPath: tombstonesURL.path),
           let data = try? Data(contentsOf: tombstonesURL),
           let decoded = try? JSONDecoder().decode([ArticleTombstone].self, from: data) {
            tombstones = decoded
        }
    }

    func replaceArticlesFromSync(_ synced: [SavedArticle]) {
        articles = synced
        try? persistManifest()
    }

    func replaceTombstonesFromSync(_ synced: [ArticleTombstone]) {
        tombstones = synced
        try? persistTombstones()
    }

    func markBundleSynced(for articleID: String, sha256: String) {
        guard let index = articles.firstIndex(where: { $0.id == articleID }) else { return }
        guard articles[index].bundleSha256 != sha256 else { return }
        articles[index].bundleSha256 = sha256
        try? persistManifest()
    }

    func readLocalBundle(for article: SavedArticle) -> (html: String, markdown: String, text: String)? {
        let dir = articleDirectory(article.id)
        let htmlPath = dir.appendingPathComponent("article.html")
        guard let html = try? String(contentsOf: htmlPath, encoding: .utf8) else {
            return nil
        }
        let markdown = (try? String(contentsOf: dir.appendingPathComponent("article.md"), encoding: .utf8)) ?? ""
        let text = (try? String(contentsOf: dir.appendingPathComponent("article.txt"), encoding: .utf8)) ?? article.searchText
        return (html, markdown, text)
    }

    func writeSyncedBundle(
        for articleID: String,
        html: String,
        markdown: String,
        text: String,
        sha256: String? = nil
    ) {
        let dir = articleDirectory(articleID)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let existingIndex = articles.firstIndex(where: { $0.id == articleID })
        let title = existingIndex.map { articles[$0].title } ?? ""
        let author = existingIndex.map { articles[$0].author } ?? ""
        let normalizedHTML = Self.normalizedSyncedDocumentHTML(html: html, title: title, author: author)
        let trimmedText = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let resolvedText = trimmedText.isEmpty ? Self.plainTextFallback(from: html) : trimmedText
        try? Data(normalizedHTML.utf8).write(to: dir.appendingPathComponent("article.html"), options: .atomic)
        try? Data(markdown.utf8).write(to: dir.appendingPathComponent("article.md"), options: .atomic)
        try? Data(resolvedText.utf8).write(to: dir.appendingPathComponent("article.txt"), options: .atomic)
        if let existingIndex {
            if !resolvedText.isEmpty {
                articles[existingIndex].searchText = resolvedText
            }
            let bodyFragment = Self.extractedBodyHTMLForSync(from: normalizedHTML)
            articles[existingIndex].bundleSha256 = sha256 ?? Self.bundleDigest(
                html: bodyFragment,
                markdown: markdown,
                text: resolvedText
            )
            try? persistManifest()
        }
    }

    func persistManifest() throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        let data = try encoder.encode(articles)
        try data.write(to: manifestURL, options: .atomic)
    }

    private func recordTombstone(for article: SavedArticle, now: TimeInterval = Date().timeIntervalSince1970) {
        let cutoff = now - CloudSyncEngine.tombstoneRetentionSeconds
        let canonical = article.canonicalUrl.isEmpty ? article.sourceUrl : article.canonicalUrl
        tombstones = tombstones.filter {
            $0.deletedAt >= cutoff && $0.id != article.id
        } + [ArticleTombstone(id: article.id, canonicalUrl: canonical, deletedAt: now)]
    }

    private func persistTombstones() throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        let data = try encoder.encode(tombstones)
        try data.write(to: tombstonesURL, options: .atomic)
    }

    nonisolated static func bundleDigest(html: String, markdown: String, text: String) -> String {
        let combined = "\(html)\n---\n\(markdown)\n---\n\(text)"
        let digest = SHA256.hash(data: Data(combined.utf8))
        return digest.map { String(format: "%02x", Int($0)) }.joined()
    }

    nonisolated static func normalizedSyncedDocumentHTML(html: String, title: String, author: String) -> String {
        let trimmed = html.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return html }
        let hasDoctype = trimmed.range(of: #"<!doctype\b"#, options: [.regularExpression, .caseInsensitive]) != nil
        let hasHtmlTag = trimmed.range(of: #"<html\b"#, options: [.regularExpression, .caseInsensitive]) != nil
        if hasDoctype || hasHtmlTag {
            return html
        }
        return documentHTML(title: title, author: author, body: trimmed)
    }

    nonisolated static func extractedBodyHTMLForSync(from html: String) -> String {
        let trimmed = html.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "" }
        let hasDocumentWrapper = trimmed.range(of: #"<!doctype\b|<html\b|<body\b"#, options: [.regularExpression, .caseInsensitive]) != nil
        guard hasDocumentWrapper else {
            return trimmed
        }
        if let mainStart = trimmed.range(of: #"<main\b[^>]*>"#, options: [.regularExpression, .caseInsensitive]),
           let mainEnd = trimmed.range(of: "</main>", options: [.backwards, .caseInsensitive]),
           mainStart.upperBound <= mainEnd.lowerBound {
            return String(trimmed[mainStart.upperBound..<mainEnd.lowerBound])
                .trimmingCharacters(in: .whitespacesAndNewlines)
        }
        if let bodyStart = trimmed.range(of: #"<body\b[^>]*>"#, options: [.regularExpression, .caseInsensitive]),
           let bodyEnd = trimmed.range(of: "</body>", options: [.backwards, .caseInsensitive]),
           bodyStart.upperBound <= bodyEnd.lowerBound {
            return String(trimmed[bodyStart.upperBound..<bodyEnd.lowerBound])
                .trimmingCharacters(in: .whitespacesAndNewlines)
        }
        return trimmed
            .replacingOccurrences(of: #"(?is)<!doctype[^>]*>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?is)<head\b[^>]*>[\s\S]*?</head>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?is)</?(?:html|body|head)\b[^>]*>"#, with: "", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    nonisolated static func plainTextFallback(from html: String) -> String {
        let stripped = html
            .replacingOccurrences(of: #"(?is)<(script|style)\b[^>]*>[\s\S]*?</\1>"#, with: " ", options: .regularExpression)
            .replacingOccurrences(of: #"<[^>]+>"#, with: " ", options: .regularExpression)
            .replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
        return stripped.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    nonisolated static func isPersistableArticleImage(_ asset: ArticleImageAsset) -> Bool {
        guard let url = URL(string: asset.url),
              let scheme = url.scheme?.lowercased(),
              ["http", "https"].contains(scheme) else {
            return false
        }
        let clean = asset.fileName.lowercased()
        let extensions = ["jpg", "jpeg", "png", "gif", "webp", "avif", "svg"]
        guard let ext = clean.components(separatedBy: ".").last,
              extensions.contains(ext) else {
            return false
        }
        return true
    }

    private func downloadImages(_ images: [ArticleImageAsset], to directory: URL) async -> (saved: Int, failed: Int) {
        var saved = 0
        var failed = 0
        var totalBytes = 0
        let startTime = Date()
        let deadline = startTime.addingTimeInterval(ArticlePolicy.imageTimeBudgetSeconds)

        for image in images.prefix(ArticlePolicy.maximumImages) {
            guard Self.isPersistableArticleImage(image) else {
                failed += 1
                continue
            }
            guard Date() < deadline, totalBytes < ArticlePolicy.maximumTotalImageBytes else {
                failed += 1
                continue
            }
            guard let url = URL(string: image.url) else {
                failed += 1
                continue
            }

            var request = URLRequest(url: url)
            let remaining = max(1.0, deadline.timeIntervalSinceNow)
            request.timeoutInterval = min(5.0, remaining)
            request.setValue("image/*", forHTTPHeaderField: "Accept")

            do {
                let (asyncBytes, response) = try await ephemeralSession.bytes(for: request)
                guard let http = response as? HTTPURLResponse,
                      (200..<300).contains(http.statusCode) else {
                    failed += 1
                    continue
                }

                if http.expectedContentLength > Int64(ArticlePolicy.maximumImageBytes) ||
                    (http.expectedContentLength > 0 && Int64(totalBytes) + http.expectedContentLength > Int64(ArticlePolicy.maximumTotalImageBytes)) {
                    failed += 1
                    continue
                }

                var data = Data()
                var exceeded = false

                for try await byte in asyncBytes {
                    if data.count >= ArticlePolicy.maximumImageBytes || totalBytes + data.count >= ArticlePolicy.maximumTotalImageBytes {
                        exceeded = true
                        break
                    }
                    data.append(byte)
                }

                guard !exceeded, !data.isEmpty else {
                    failed += 1
                    continue
                }

                let target = directory.appendingPathComponent(sanitizedFileName(image.fileName))
                try data.write(to: target, options: .atomic)
                totalBytes += data.count
                saved += 1
            } catch {
                failed += 1
            }
        }
        failed += max(0, images.count - ArticlePolicy.maximumImages)
        return (saved, failed)
    }

    private func safeID(_ id: String) -> String {
        id.filter { $0.isLetter || $0.isNumber || $0 == "-" || $0 == "_" }
    }

    private func sanitizedFileName(_ value: String) -> String {
        let invalid = CharacterSet(charactersIn: "/\\:\0")
        let clean = value.components(separatedBy: invalid).joined(separator: "-")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        return String((clean.isEmpty ? "Article" : clean).prefix(100))
    }

    private func mimeType(for pathExtension: String) -> String {
        switch pathExtension.lowercased() {
        case "png": return "image/png"
        case "gif": return "image/gif"
        case "webp": return "image/webp"
        case "svg": return "image/svg+xml"
        case "avif": return "image/avif"
        default: return "image/jpeg"
        }
    }

    nonisolated static func documentHTML(title: String, author: String, body: String) -> String {
        let escapedTitle = escapeHTML(title)
        let escapedAuthor = escapeHTML(author)
        let bodyContainsHeading = body.range(of: #"<h1(?:\s|>)"#, options: [.regularExpression, .caseInsensitive]) != nil
        let heading = bodyContainsHeading ? "" : "<h1>\(escapedTitle)</h1>"
        let byline = escapedAuthor.isEmpty || bodyContainsHeading ? "" : "<p class=\"byline\">\(escapedAuthor)</p>"
        return """
        <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src file: data:; style-src 'unsafe-inline'">
        <style>:root{color-scheme:light dark}body{max-width:760px;margin:0 auto;padding:28px 22px 80px;font:18px/1.75 -apple-system,BlinkMacSystemFont,sans-serif;color:#242522;background:#faf9f7}h1{font-size:2em;line-height:1.2}.byline{color:#777;font-size:.85em}img{max-width:100%;height:auto;border-radius:10px}pre{overflow:auto;padding:12px;background:#eee}mark[data-article-highlight]{background:#ffe783}@media(prefers-color-scheme:dark){body{color:#eee;background:#171816}pre{background:#292b27}mark[data-article-highlight]{color:#222}}</style>
        </head><body>\(heading)\(byline)<main>\(body)</main></body></html>
        """
    }

    nonisolated static func escapeHTML(_ value: String) -> String {
        value.replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }
}

enum ArticleExportFormatter {
    static let missingImageDataURL = "data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=="

    static func replaceUnresolvedImagePaths(in content: String) -> String {
        content.replacingOccurrences(
            of: #"images/image-\d+\.(?:jpg|jpeg|png|gif|webp|avif|svg)"#,
            with: missingImageDataURL,
            options: [.regularExpression, .caseInsensitive]
        )
    }

    static func markdownDocument(article: SavedArticle, markdown: String) -> String {
        let source = article.canonicalUrl.isEmpty ? article.sourceUrl : article.canonicalUrl
        var metadata = ["Source: \(source)"]
        if !article.author.isEmpty {
            metadata.append("Author: \(article.author)")
        }
        if !article.tags.isEmpty {
            metadata.append("Tags: \(article.tags.joined(separator: ", "))")
        }
        if !article.topics.isEmpty {
            metadata.append("Topics: \(article.topics.joined(separator: ", "))")
        }
        let sections = [
            "# \(article.title)",
            metadata.joined(separator: "\n"),
            markdown.trimmingCharacters(in: .whitespacesAndNewlines),
            markdownAnnotations(article: article)
        ].filter { !$0.isEmpty }
        return sections.joined(separator: "\n\n") + "\n"
    }

    static func standaloneHtmlDocument(article: SavedArticle, html: String) -> String {
        let rawSource = article.canonicalUrl.isEmpty ? article.sourceUrl : article.canonicalUrl
        let baseURL = ArticleStore.escapeHTML(rawSource)
        let title = ArticleStore.escapeHTML(article.title)
        let annotations = htmlAnnotations(article: article)
        let extracted = ArticleStore.extractedBodyHTMLForSync(from: html)
        let cleanedHTML = extracted
            .replacingOccurrences(of: #"(?is)<head\b[^>]*>[\s\S]*?</head>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?is)<(script|style|iframe|object|embed|form)\b[^>]*>[\s\S]*?</\1>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?is)</?(?:html|body|head|meta|base|link|script|iframe|object|embed)\b[^>]*>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?is)<!doctype[^>]*>"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: #"(?i)\s+on[\w-]+\s*=\s*(?:"[^"]*"|'[^']*'|[^\s>]+)"#, with: "", options: .regularExpression)
        let policy = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; " +
            "script-src 'none'; frame-src 'none'; object-src 'none'; form-action 'none'; base-uri https: http:; sandbox allow-same-origin"
        let style = "html{color-scheme:light dark}body{margin:0;padding:22px;font:17px/1.8 system-ui;" +
            "overflow-wrap:anywhere}main{max-width:720px;margin:auto}img{max-width:100%;height:auto}" +
            "h1{font-size:26px;line-height:1.4}pre{overflow:auto;white-space:pre-wrap}table{max-width:100%;border-collapse:collapse}" +
            "td,th{border:1px solid #888;padding:6px}blockquote{margin-left:0;border-left:3px solid #2e6b5c;padding-left:16px}" +
            "a{color:#438c79}mark{background:#f2d479;color:#222}"
        return "<!doctype html>\n<html><head><meta charset=\"utf-8\">" +
            "<meta http-equiv=\"Content-Security-Policy\" content=\"\(policy)\">" +
            "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><base href=\"\(baseURL)\">" +
            "<title>\(title)</title><style>\(style)</style></head><body><main>" +
            "<h1>\(title)</h1><p><a href=\"\(baseURL)\">\(baseURL)</a></p>" +
            "<div id=\"article-content\">\(cleanedHTML)</div>\(annotations)</main></body></html>"
    }

    private static func markdownAnnotations(article: SavedArticle) -> String {
        var sections: [String] = []
        if !article.notes.isEmpty {
            let lines = article.notes.map { "- \($0.text)" }.joined(separator: "\n")
            sections.append("## Notes\n\n\(lines)")
        }
        if !article.highlights.isEmpty {
            let lines = article.highlights.map { "> \($0.quote)" }.joined(separator: "\n\n")
            sections.append("## Highlights\n\n\(lines)")
        }
        if article.failedImageCount > 0 {
            sections.append("> \(article.failedImageCount) image(s) could not be saved for offline export.")
        }
        return sections.joined(separator: "\n\n")
    }

    private static func htmlAnnotations(article: SavedArticle) -> String {
        var sections: [String] = []
        if !article.notes.isEmpty {
            let items = article.notes.map { "<li>\(ArticleStore.escapeHTML($0.text))</li>" }.joined()
            sections.append("<section><h2>Notes</h2><ul>\(items)</ul></section>")
        }
        if !article.highlights.isEmpty {
            let items = article.highlights.map { "<blockquote>\(ArticleStore.escapeHTML($0.quote))</blockquote>" }.joined()
            sections.append("<section><h2>Highlights</h2>\(items)</section>")
        }
        if article.failedImageCount > 0 {
            sections.append("<p>\(article.failedImageCount) image(s) could not be saved for offline export.</p>")
        }
        return sections.isEmpty ? "" : "<aside data-zhuoyue-annotations>\(sections.joined())</aside>"
    }
}

enum ArticleStoreError: LocalizedError {
    case captureInProgress
    case persistenceFailed(String)
    case transactionFailed

    var errorDescription: String? {
        switch self {
        case .captureInProgress:
            return "文章正在保存"
        case .persistenceFailed(let message):
            return "存储失败: \(message)"
        case .transactionFailed:
            return "文章存储事务失败"
        }
    }
}

enum ArticleExportFormat: String, CaseIterable, Identifiable {
    case markdown = "Markdown"
    case html = "HTML"

    var id: String { rawValue }
    var fileName: String { self == .markdown ? "article.md" : "article.html" }
    var fileExtension: String { self == .markdown ? "md" : "html" }
}
