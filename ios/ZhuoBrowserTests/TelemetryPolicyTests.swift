import XCTest
@testable import ZhuoBrowser

final class TelemetryPolicyTests: XCTestCase {
    func testTelemetryRequiresConsentOptInAndNonPrivateContext() {
        XCTAssertFalse(TelemetryPolicy.allowsWrite(context(consent: false, enabled: true, isPrivate: false)))
        XCTAssertFalse(TelemetryPolicy.allowsWrite(context(consent: true, enabled: false, isPrivate: false)))
        XCTAssertFalse(TelemetryPolicy.allowsWrite(context(consent: true, enabled: true, isPrivate: true)))
        XCTAssertTrue(TelemetryPolicy.allowsWrite(context(consent: true, enabled: true, isPrivate: false)))
    }

    func testTelemetryOnlyAcceptsBoundedActionKeys() {
        XCTAssertEqual(TelemetryPolicy.sanitizedAction(" article_exported "), "article_exported")
        XCTAssertEqual(TelemetryPolicy.sanitizedAction(String(repeating: "a", count: 50))?.count, 40)
        XCTAssertNil(TelemetryPolicy.sanitizedAction(""))
        XCTAssertNil(TelemetryPolicy.sanitizedAction("https://example.com/private"))
        XCTAssertNil(TelemetryPolicy.sanitizedAction("search terms"))
    }

    func testTelemetryDurationsAreFiniteAndBounded() {
        XCTAssertEqual(TelemetryPolicy.clampedMilliseconds(-1), 0)
        XCTAssertEqual(TelemetryPolicy.clampedMilliseconds(.infinity), 0)
        XCTAssertEqual(TelemetryPolicy.clampedMilliseconds(12.6), 13)
        XCTAssertEqual(TelemetryPolicy.clampedMilliseconds(100_000_000), 86_400_000)
    }

    func testShuYiShuSuppressesPrivateAndUnconsentedWritesAndFlushesAllowedEvents() async throws {
        let storage = InMemoryShuYiShuStorage()
        let transport = MockShuYiShuTransport()
        let service = TelemetryService.makeForTesting(storage: storage, transport: transport)

        service.recordActionUsage("tab_created", context: context(consent: false, enabled: true, isPrivate: false))
        service.recordActionUsage("tab_created", context: context(consent: true, enabled: false, isPrivate: false))
        service.recordActionUsage("tab_created", context: context(consent: true, enabled: true, isPrivate: true))
        XCTAssertEqual(service.pendingEventCount, 0)

        service.recordActionUsage(" article_exported ", context: context(consent: true, enabled: true, isPrivate: false))
        XCTAssertEqual(service.pendingEventCount, 1)

        try await service.flush()
        XCTAssertEqual(service.pendingEventCount, 0)
        XCTAssertEqual(transport.requests.count, 1)
        let body = transport.requests[0].body
        XCTAssertTrue(body.contains("\"product_id\":\"product-zhuobrowser\""))
        XCTAssertTrue(body.contains("\"action\":\"article_exported\""))
    }

    func testReaderExtractionReportParsingAndBuckets() {
        let json = """
        {"status":"reader","result":"partial","strategy":"heuristic","candidateChars":2500,"outputChars":2000,"retainedRatio":0.8,"paragraphCount":12,"imageCount":3,"durationMs":42.6}
        """
        let report = ReaderExtractionReport.parse(from: json)
        XCTAssertEqual(report.result, "partial")
        XCTAssertEqual(report.strategy, "heuristic")
        XCTAssertEqual(report.candidateChars, 2500)
        XCTAssertEqual(report.outputChars, 2000)
        XCTAssertEqual(report.retainedRatio, 0.8, accuracy: 0.001)
        XCTAssertEqual(report.paragraphCount, 12)
        XCTAssertEqual(report.imageCount, 3)
        XCTAssertEqual(report.durationMs, 43)

        let buckets = report.buckets
        XCTAssertEqual(buckets.candidateChars, "1000-4999")
        XCTAssertEqual(buckets.outputRatio, "70-89")
        XCTAssertEqual(buckets.paragraphs, "5-19")

        XCTAssertEqual(ReaderExtractionReport.parse(from: "no-article"), .unavailable)
        XCTAssertEqual(ReaderExtractionReport.parse(from: "reader").result, "complete")
        XCTAssertEqual(ReaderExtractionReport.parse(from: "reader").strategy, "unknown")
    }

    func testReportReaderExtractionAndWebProcessCrashRespectConsentAndPrivacy() async throws {
        let storage = InMemoryShuYiShuStorage()
        let transport = MockShuYiShuTransport()
        let service = TelemetryService.makeForTesting(storage: storage, transport: transport)
        let report = ReaderExtractionReport(
            result: "complete",
            strategy: "site_adapter",
            candidateChars: 1200,
            outputChars: 1100,
            retainedRatio: 0.92,
            paragraphCount: 8,
            imageCount: 2,
            durationMs: 18
        )

        service.reportReaderExtraction(report, context: context(consent: true, enabled: true, isPrivate: true))
        service.reportWebProcessCrash(context: context(consent: false, enabled: true, isPrivate: false))
        XCTAssertEqual(service.pendingEventCount, 0)

        service.reportReaderExtraction(report, context: context(consent: true, enabled: true, isPrivate: false))
        service.reportWebProcessCrash(context: context(consent: true, enabled: true, isPrivate: false))
        XCTAssertEqual(service.pendingEventCount, 2)

        try await service.flush()
        XCTAssertEqual(transport.requests.count, 1)
        let body = transport.requests[0].body
        XCTAssertTrue(body.contains("\"event_name\":\"reader_extraction\""))
        XCTAssertTrue(body.contains("\"candidate_chars\":\"1000-4999\""))
        XCTAssertTrue(body.contains("\"event_name\":\"crash\""))
        XCTAssertTrue(body.contains("\"error_category\":\"web_process_crash\""))
    }

    func testShuYiShuScreenAddsContextWithoutMutatingCallerProperties() async throws {
        let transport = MockShuYiShuTransport()
        let client = makeAnalyticsClient(transport: transport)

        client.screen("start")
        let callerProperties: [String: Any] = ["name": "detail"]
        client.screen("detail", properties: callerProperties)
        try await client.flush()

        XCTAssertNil(callerProperties["previous_screen"])
        XCTAssertNil(callerProperties["screen"])
        XCTAssertEqual(transport.requests.count, 1)
        let body = transport.requests[0].body
        XCTAssertTrue(body.contains("\"previous_screen\":\"start\""))
        XCTAssertTrue(body.contains("\"screen\":\"detail\""))
    }

    func testShuYiShuEndSessionLetsCallerCountsOverrideComputedOnes() async throws {
        let transport = MockShuYiShuTransport()
        let client = makeAnalyticsClient(transport: transport)

        client.startSession()
        client.track("tab_open")
        client.endSession(properties: ["event_count": 99, "end_reason": "manual"])
        try await client.flush()

        XCTAssertEqual(transport.requests.count, 1)
        let body = transport.requests[0].body
        XCTAssertTrue(body.contains("\"event_count\":99"))
        XCTAssertFalse(body.contains("\"event_count\":1"))
        XCTAssertTrue(body.contains("\"screen_count\":0"))
        XCTAssertTrue(body.contains("\"end_reason\":\"manual\""))
    }

    func testShuYiShuFlushRestoresBatchAndRethrowsOnPersistentFailure() async {
        let transport = MockShuYiShuTransport(statusCode: 500)
        let client = makeAnalyticsClient(transport: transport, retryAttempts: 1)

        client.track("tab_open")
        var didThrow = false
        do {
            try await client.flush()
        } catch {
            didThrow = true
        }

        XCTAssertTrue(didThrow)
        XCTAssertEqual(transport.requests.count, 2)
        XCTAssertEqual(client.pendingCount, 1)
    }

    func testShuYiShuSetConsentDeniedDropsQueue() async throws {
        let transport = MockShuYiShuTransport()
        let client = makeAnalyticsClient(transport: transport)

        client.track("tab_open")
        XCTAssertEqual(client.pendingCount, 1)
        client.setConsent(.denied)
        XCTAssertEqual(client.pendingCount, 0)

        try await client.flush()
        XCTAssertEqual(transport.requests.count, 0)
    }

    private func makeAnalyticsClient(
        transport: ShuYiShuTransport,
        retryAttempts: Int = 0
    ) -> ShuYiShuAnalytics {
        ShuYiShuAnalytics(
            baseURL: URL(string: "https://collect.example.test")!,
            appKey: "test-app-key",
            productId: "test-product",
            platform: "ios",
            appVersion: "1.0.0",
            buildNumber: "1",
            installationId: "install-test",
            transport: transport,
            locale: "zh-CN",
            timezone: "Asia/Shanghai",
            retryAttempts: retryAttempts,
            delay: { _ in },
            consentState: .granted
        )
    }

    private func context(consent: Bool, enabled: Bool, isPrivate: Bool) -> TelemetryContext {
        TelemetryContext(consentAccepted: consent, enabled: enabled, isPrivate: isPrivate)
    }
}

private final class InMemoryShuYiShuStorage: ShuYiShuStorage {
    private var values: [String: String] = [:]

    func readString(forKey key: String) -> String? {
        values[key]
    }

    func writeString(_ value: String, forKey key: String) {
        values[key] = value
    }
}

private final class MockShuYiShuTransport: ShuYiShuTransport, @unchecked Sendable {
    var requests: [TransportRequest] = []
    private let statusCode: Int

    init(statusCode: Int = 200) {
        self.statusCode = statusCode
    }

    func postJson(_ request: TransportRequest) async throws -> TransportResponse {
        requests.append(request)
        return TransportResponse(
            statusCode: statusCode,
            body: statusCode == 200 ? "{\"accepted\":1,\"duplicates\":0,\"rejected\":0}" : ""
        )
    }
}
