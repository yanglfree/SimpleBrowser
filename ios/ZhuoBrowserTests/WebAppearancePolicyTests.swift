import XCTest
@testable import ZhuoBrowser

final class WebAppearancePolicyTests: XCTestCase {
    func testHostExtractionNormalizesCase() {
        XCTAssertEqual(WebAppearancePolicy.host(for: "https://Docs.Swift.org/guide"), "docs.swift.org")
        XCTAssertEqual(WebAppearancePolicy.host(for: URLPolicy.homeURL), "")
        XCTAssertEqual(WebAppearancePolicy.host(for: ""), "")
    }

    func testCurrentSiteDarkModeExclusionMatchesNormalizedHosts() {
        let settings = BrowserSettings(
            webDarkMode: .system,
            webDarkModeExcludedHosts: ["EXAMPLE.COM", "  "]
        )
        XCTAssertTrue(WebAppearancePolicy.isDarkModeExcluded(for: "https://example.com/article", settings: settings))
        XCTAssertFalse(WebAppearancePolicy.isDarkModeExcluded(for: "https://other.example/article", settings: settings))
        XCTAssertEqual(settings.webDarkModeExcludedHosts, ["example.com"])
    }

    func testSupportedLargeDownloadThresholdsRoundTrip() throws {
        for threshold in [50, 100, 500, 1000] {
            let settings = BrowserSettings(largeDownloadThresholdMB: threshold)
            let decoded = try JSONDecoder().decode(BrowserSettings.self, from: JSONEncoder().encode(settings))
            XCTAssertEqual(decoded.largeDownloadThresholdMB, threshold)
        }
    }

    func testZoomPercentClampsAndNormalizesSiteRatios() {
        XCTAssertEqual(WebAppearancePolicy.clampedZoomPercent(112), 110)
        let normalized = WebAppearancePolicy.normalizedZoomRatios([
            SiteZoomRatio(host: "Example.com", percent: 100),
            SiteZoomRatio(host: "Swift.org", percent: 125)
        ])
        XCTAssertEqual(normalized, [SiteZoomRatio(host: "swift.org", percent: 125)])
    }
}
