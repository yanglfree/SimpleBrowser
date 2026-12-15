import Foundation

struct TelemetryContext: Equatable {
    let consentAccepted: Bool
    let enabled: Bool
    let isPrivate: Bool
}

enum TelemetryPolicy {
    static func allowsWrite(_ context: TelemetryContext) -> Bool {
        context.consentAccepted && context.enabled && !context.isPrivate
    }

    static func clampedMilliseconds(_ value: Double) -> Int {
        guard value.isFinite, value > 0 else { return 0 }
        return min(86_400_000, Int(value.rounded()))
    }

    static func sanitizedAction(_ value: String) -> String? {
        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "_-"))
        guard trimmed.unicodeScalars.allSatisfy(allowed.contains) else { return nil }
        return String(trimmed.prefix(40))
    }
}

struct ReaderExtractionBuckets: Equatable {
    let candidateChars: String
    let outputRatio: String
    let paragraphs: String
}

struct ReaderExtractionReport: Equatable {
    var result: String
    var strategy: String
    var candidateChars: Int
    var outputChars: Int
    var retainedRatio: Double
    var paragraphCount: Int
    var imageCount: Int
    var durationMs: Int

    static let unavailable = ReaderExtractionReport(
        result: "unavailable",
        strategy: "none",
        candidateChars: 0,
        outputChars: 0,
        retainedRatio: 0,
        paragraphCount: 0,
        imageCount: 0,
        durationMs: 0
    )

    var buckets: ReaderExtractionBuckets {
        ReaderExtractionBuckets(
            candidateChars: Self.countBucket(
                candidateChars,
                thresholds: [240, 1_000, 5_000, 10_000],
                labels: ["0-239", "240-999", "1000-4999", "5000-9999", "10000+"]
            ),
            outputRatio: Self.countBucket(
                Int((retainedRatio * 100).rounded()),
                thresholds: [50, 70, 90, 101],
                labels: ["0-49", "50-69", "70-89", "90-100", "100+"]
            ),
            paragraphs: Self.countBucket(
                paragraphCount,
                thresholds: [1, 5, 20, 50, 100],
                labels: ["0", "1-4", "5-19", "20-49", "50-99", "100+"]
            )
        )
    }

    static func parse(from result: Any?) -> ReaderExtractionReport {
        if let dict = result as? [String: Any] {
            return fromDictionary(dict)
        }
        guard let raw = result as? String else {
            return .unavailable
        }
        var trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed == "reader" || trimmed == "\"reader\"" {
            var legacy = ReaderExtractionReport.unavailable
            legacy.result = "complete"
            legacy.strategy = "unknown"
            return legacy
        }
        if trimmed.isEmpty || trimmed == "no-article" || trimmed == "\"no-article\"" {
            return .unavailable
        }
        if let data = trimmed.data(using: .utf8),
           let unwrapped = try? JSONSerialization.jsonObject(with: data) as? String {
            trimmed = unwrapped
        }
        guard let data = trimmed.data(using: .utf8),
              let dict = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return .unavailable
        }
        return fromDictionary(dict)
    }

    private static func fromDictionary(_ dict: [String: Any]) -> ReaderExtractionReport {
        let status = dict["status"] as? String
        let rawResult = dict["result"] as? String
        let result: String
        if rawResult == "complete" || rawResult == "partial" || rawResult == "unavailable" {
            result = rawResult ?? "unavailable"
        } else {
            result = status == "reader" ? "complete" : "unavailable"
        }

        let rawStrategy = dict["strategy"] as? String
        let allowedStrategies: Set<String> = ["site_adapter", "heuristic", "paragraph_fallback", "none", "unknown"]
        let strategy = (rawStrategy.flatMap { allowedStrategies.contains($0) ? $0 : nil }) ?? "unknown"

        return ReaderExtractionReport(
            result: result,
            strategy: strategy,
            candidateChars: safeCount(dict["candidateChars"]),
            outputChars: safeCount(dict["outputChars"]),
            retainedRatio: safeRatio(dict["retainedRatio"]),
            paragraphCount: safeCount(dict["paragraphCount"]),
            imageCount: safeCount(dict["imageCount"]),
            durationMs: safeCount(dict["durationMs"])
        )
    }

    private static func safeCount(_ value: Any?) -> Int {
        if let number = value as? NSNumber {
            let doubleValue = number.doubleValue
            return doubleValue.isFinite && doubleValue > 0 ? Int(doubleValue.rounded()) : 0
        }
        return 0
    }

    private static func safeRatio(_ value: Any?) -> Double {
        if let number = value as? NSNumber {
            let doubleValue = number.doubleValue
            return doubleValue.isFinite ? min(1, max(0, doubleValue)) : 0
        }
        return 0
    }

    private static func countBucket(_ value: Int, thresholds: [Int], labels: [String]) -> String {
        for (index, threshold) in thresholds.enumerated() where value < threshold {
            return labels[index]
        }
        return labels.last ?? ""
    }
}
