import CryptoKit
import Foundation

// MARK: - Chrome MV3 Declarative Net Request Models

public struct ExtensionDNRAction: Codable, Equatable, Sendable {
    public var type: String

    public init(type: String) {
        self.type = type
    }
}

public struct ExtensionDNRCondition: Codable, Equatable, Sendable {
    public var urlFilter: String?
    public var regexFilter: String?
    public var resourceTypes: [String]?
    public var domainType: String?
    public var domains: [String]?
    public var initiatorDomains: [String]?
    public var excludedDomains: [String]?
    public var excludedInitiatorDomains: [String]?
    public var isUrlFilterCaseSensitive: Bool?

    public init(
        urlFilter: String? = nil,
        regexFilter: String? = nil,
        resourceTypes: [String]? = nil,
        domainType: String? = nil,
        domains: [String]? = nil,
        initiatorDomains: [String]? = nil,
        excludedDomains: [String]? = nil,
        excludedInitiatorDomains: [String]? = nil,
        isUrlFilterCaseSensitive: Bool? = nil
    ) {
        self.urlFilter = urlFilter
        self.regexFilter = regexFilter
        self.resourceTypes = resourceTypes
        self.domainType = domainType
        self.domains = domains
        self.initiatorDomains = initiatorDomains
        self.excludedDomains = excludedDomains
        self.excludedInitiatorDomains = excludedInitiatorDomains
        self.isUrlFilterCaseSensitive = isUrlFilterCaseSensitive
    }
}

public struct ExtensionDNRRule: Codable, Equatable, Sendable {
    public var id: Int
    public var priority: Int?
    public var action: ExtensionDNRAction
    public var condition: ExtensionDNRCondition

    public init(
        id: Int,
        priority: Int? = nil,
        action: ExtensionDNRAction,
        condition: ExtensionDNRCondition
    ) {
        self.id = id
        self.priority = priority
        self.action = action
        self.condition = condition
    }
}

// MARK: - Compiler to WebKit WKContentRuleList JSON

/// Translates Chrome MV3 `declarativeNetRequest` rulesets and dynamic rules into
/// Safari/WebKit `WKContentRuleList` JSON payloads.
public enum ExtensionDNRCompiler {
    public static let defaultResourceTypes: [String] = [
        "document",
        "image",
        "style-sheet",
        "script",
        "font",
        "raw",
        "svg-document",
        "media",
        "popup"
    ]

    /// Loads enabled static DNR rules from an extension's `declarative_net_request.rule_resources`.
    public static func loadStaticRules(
        from extensionDirectory: URL,
        resources: [ExtensionDNRRuleResource],
        enabledOverrides: [String: Bool]
    ) -> [ExtensionDNRRule] {
        var collected: [ExtensionDNRRule] = []
        let decoder = JSONDecoder()

        for resource in resources {
            let isEnabled = enabledOverrides[resource.id] ?? resource.enabled
            guard isEnabled else { continue }

            let cleanedPath = resource.path.hasPrefix("/")
                ? String(resource.path.dropFirst())
                : resource.path
            let fileURL = extensionDirectory.appendingPathComponent(cleanedPath)
            guard let data = try? Data(contentsOf: fileURL),
                  let rules = try? decoder.decode([ExtensionDNRRule].self, from: data) else {
                continue
            }
            collected.append(contentsOf: rules)
        }
        return collected
    }

    /// Compiles Chrome DNR rules into a WebKit `WKContentRuleList` JSON string.
    /// Returns `nil` when there are zero valid compiled rules (WebKit rejects `"[]"`).
    public static func compileToWebKitRulesJSON(
        staticRules: [ExtensionDNRRule],
        dynamicRules: [ExtensionDNRRule],
        extraExcludedDomains: [String] = []
    ) -> (json: String, ruleCount: Int)? {
        let allRules = staticRules + dynamicRules
        var blockEntries: [[String: Any]] = []
        var allowEntries: [[String: Any]] = []

        for rule in allRules {
            let actionType = rule.action.type.trimmingCharacters(in: .whitespacesAndNewlines)
            let isBlock = (actionType == "block")
            let isAllow = (actionType == "allow" || actionType == "allowAllRequests")
            guard isBlock || isAllow else { continue }

            guard let trigger = buildWebKitTrigger(from: rule.condition) else {
                continue
            }

            let actionObj: [String: Any] = [
                "type": isBlock ? "block" : "ignore-previous-rules"
            ]
            let entry: [String: Any] = [
                "trigger": trigger,
                "action": actionObj
            ]

            if isBlock {
                blockEntries.append(entry)
            } else {
                allowEntries.append(entry)
            }
        }

        // Only emit an allowlist override rule when there are block rules to override
        guard !blockEntries.isEmpty else {
            return nil
        }

        let normalizedExcluded = normalizeWebKitDomains(extraExcludedDomains)
        if !normalizedExcluded.isEmpty {
            allowEntries.append([
                "trigger": [
                    "url-filter": ".*",
                    "if-domain": normalizedExcluded
                ],
                "action": [
                    "type": "ignore-previous-rules"
                ]
            ])
        }

        // Strict ordering: block rules first, allow / ignore-previous-rules last.
        let ordered = blockEntries + allowEntries
        guard JSONSerialization.isValidJSONObject(ordered),
              let data = try? JSONSerialization.data(withJSONObject: ordered, options: []),
              let json = String(data: data, encoding: .utf8) else {
            return nil
        }

        return (json: json, ruleCount: ordered.count)
    }

    public static func digestHex(for json: String) -> String {
        let digest = SHA256.hash(data: Data(json.utf8))
        return digest.prefix(8).map { String(format: "%02x", $0) }.joined()
    }

    // MARK: - Condition & Pattern Translation

    private static func buildWebKitTrigger(from condition: ExtensionDNRCondition) -> [String: Any]? {
        let urlFilter: String
        if let rawRegex = condition.regexFilter?.trimmingCharacters(in: .whitespacesAndNewlines),
           !rawRegex.isEmpty {
            guard isValidWebKitASCIIPattern(rawRegex) else { return nil }
            urlFilter = rawRegex
        } else if let rawURLFilter = condition.urlFilter?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !rawURLFilter.isEmpty {
            guard let translated = translateChromeURLFilterToRegex(rawURLFilter) else {
                return nil
            }
            urlFilter = translated
        } else {
            urlFilter = ".*"
        }

        guard isValidWebKitASCIIPattern(urlFilter) else { return nil }

        var trigger: [String: Any] = [
            "url-filter": urlFilter
        ]

        if condition.isUrlFilterCaseSensitive == true {
            trigger["url-filter-is-case-sensitive"] = true
        }

        let mappedResources = mapResourceTypes(condition.resourceTypes)
        if !mappedResources.isEmpty {
            trigger["resource-type"] = mappedResources
        }

        if let domainType = condition.domainType?.lowercased() {
            if domainType == "thirdparty" {
                trigger["load-type"] = ["third-party"]
            } else if domainType == "firstparty" {
                trigger["load-type"] = ["first-party"]
            }
        }

        // WebKit forbids combining `if-domain` and `unless-domain` in a single trigger.
        let positiveDomains = normalizeWebKitDomains(
            (condition.initiatorDomains ?? []) + (condition.domains ?? [])
        )
        let negativeDomains = normalizeWebKitDomains(
            (condition.excludedInitiatorDomains ?? []) + (condition.excludedDomains ?? [])
        )

        if !positiveDomains.isEmpty {
            trigger["if-domain"] = positiveDomains
        } else if !negativeDomains.isEmpty {
            trigger["unless-domain"] = negativeDomains
        }

        return trigger
    }

    /// Translates Chrome `urlFilter` syntax (`||host^`, `||host/path*`, `|https://...`, `*`, `^`)
    /// into WebKit-compatible regex without lookbehind, `\b`, or non-capturing `(?:...)`.
    public static func translateChromeURLFilterToRegex(_ rawFilter: String) -> String? {
        let filter = rawFilter.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !filter.isEmpty, isASCII(filter) else { return nil }

        if filter == "*" {
            return ".*"
        }

        var working = filter
        var regex = ""

        if working.hasPrefix("||") {
            regex = "^https?://([^/]*\\.)?"
            working.removeFirst(2)
        } else if working.hasPrefix("|") {
            regex = "^"
            working.removeFirst(1)
        }

        let endsWithPipe = working.hasSuffix("|")
        if endsWithPipe {
            working.removeLast(1)
        }

        // Special-case `||host^` (domain root match)
        if regex == "^https?://([^/]*\\.)?",
           working.hasSuffix("^"),
           working.dropLast().allSatisfy({ isValidHostnameChar($0) }) {
            let host = String(working.dropLast()).lowercased()
            guard !host.isEmpty, !host.contains("..") else { return nil }
            return "^https?://([^/]*\\.)?" + escapeRegex(host) + "([:/].*)?"
        }

        for ch in working {
            switch ch {
            case "*":
                regex += ".*"
            case "^":
                regex += "([/:?#].*)?"
            default:
                regex += escapeRegex(String(ch))
            }
        }

        if endsWithPipe {
            regex += "$"
        }

        guard !regex.isEmpty, isValidWebKitASCIIPattern(regex) else { return nil }
        return regex
    }

    private static func mapResourceTypes(_ rawTypes: [String]?) -> [String] {
        guard let rawTypes, !rawTypes.isEmpty else {
            return defaultResourceTypes
        }
        var mapped: [String] = []
        var seen = Set<String>()

        func appendUnique(_ value: String) {
            if seen.insert(value).inserted {
                mapped.append(value)
            }
        }

        for raw in rawTypes {
            switch raw.lowercased() {
            case "main_frame", "sub_frame", "document":
                appendUnique("document")
            case "stylesheet", "style-sheet":
                appendUnique("style-sheet")
            case "script":
                appendUnique("script")
            case "image":
                appendUnique("image")
            case "font":
                appendUnique("font")
            case "media":
                appendUnique("media")
            case "svg-document":
                appendUnique("svg-document")
            case "popup":
                appendUnique("popup")
            case "xmlhttprequest", "ping", "other", "fetch", "beacon", "websocket", "csp_report", "raw":
                appendUnique("raw")
            default:
                break
            }
        }

        return mapped.isEmpty ? defaultResourceTypes : mapped
    }

    private static func normalizeWebKitDomains(_ domains: [String]) -> [String] {
        var seen = Set<String>()
        var result: [String] = []

        for raw in domains {
            var clean = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if clean.hasPrefix("*.") {
                clean = String(clean.dropFirst(2))
            } else if clean.hasPrefix("*") {
                clean = String(clean.dropFirst(1))
            }
            if clean.hasPrefix(".") {
                clean = String(clean.dropFirst(1))
            }
            guard !clean.isEmpty,
                  isASCII(clean),
                  !clean.contains(".."),
                  clean.allSatisfy({ isValidHostnameChar($0) }) else {
                continue
            }
            let prefixed = "*\(clean)"
            if seen.insert(prefixed).inserted {
                result.append(prefixed)
            }
        }

        return result.sorted()
    }

    private static func isASCII(_ text: String) -> Bool {
        text.unicodeScalars.allSatisfy { $0.isASCII }
    }

    private static func isValidWebKitASCIIPattern(_ pattern: String) -> Bool {
        guard !pattern.isEmpty, isASCII(pattern) else { return false }
        // WebKit content blockers reject backreferences, lookarounds, word boundaries, and non-capturing groups.
        let unsupportedTokens = ["(?=", "(?!", "(?<=", "(?<!", "(?:", "\\b", "\\B", "\\1"]
        if unsupportedTokens.contains(where: { pattern.contains($0) }) {
            return false
        }
        return (try? NSRegularExpression(pattern: pattern)) != nil
    }

    private static func isValidHostnameChar(_ ch: Character) -> Bool {
        (ch >= "a" && ch <= "z")
            || (ch >= "A" && ch <= "Z")
            || (ch >= "0" && ch <= "9")
            || ch == "."
            || ch == "-"
    }

    private static func escapeRegex(_ text: String) -> String {
        let specials = Set("\\.*+?^${}()|[]")
        var out = ""
        out.reserveCapacity(text.count)
        for ch in text {
            if specials.contains(ch) {
                out.append("\\")
            }
            out.append(ch)
        }
        return out
    }
}
