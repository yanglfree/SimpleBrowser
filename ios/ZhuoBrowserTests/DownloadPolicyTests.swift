import XCTest
@testable import ZhuoBrowser

final class DownloadPolicyTests: XCTestCase {
    func testWifiOnlyBlocksNonWifiEvenAfterLargeFileApproval() {
        XCTAssertEqual(
            DownloadPolicy.reason(
                wifiOnly: true,
                isWifiConnected: false,
                isApproved: true,
                totalBytes: 100 * 1_024 * 1_024,
                largeFileThresholdMB: 50
            ),
            .wifiRequired
        )
    }

    func testLargeFilePromptsOnCellularAndApprovalBypassesIt() {
        XCTAssertEqual(
            DownloadPolicy.reason(
                wifiOnly: false,
                isWifiConnected: false,
                isApproved: false,
                totalBytes: 50 * 1_024 * 1_024,
                largeFileThresholdMB: 50
            ),
            .largeFile
        )
        XCTAssertNil(
            DownloadPolicy.reason(
                wifiOnly: false,
                isWifiConnected: false,
                isApproved: true,
                totalBytes: 50 * 1_024 * 1_024,
                largeFileThresholdMB: 50
            )
        )
    }

    func testUnknownLengthDoesNotTriggerLargeFilePrompt() {
        XCTAssertNil(
            DownloadPolicy.reason(
                wifiOnly: false,
                isWifiConnected: false,
                isApproved: false,
                totalBytes: -1,
                largeFileThresholdMB: 50
            )
        )
    }

    func testRestoreReconcilesInterruptedAndMissingTasks() {
        XCTAssertEqual(
            DownloadPolicy.restoredStatus(.downloading, path: "", fileExists: { _ in false }).status,
            .failed
        )
        let missing = DownloadPolicy.restoredStatus(.completed, path: "/missing", fileExists: { _ in false })
        XCTAssertEqual(missing.status, .failed)
        XCTAssertEqual(missing.error, "missing")
        XCTAssertEqual(
            DownloadPolicy.restoredStatus(.completed, path: "/exists", fileExists: { _ in true }).status,
            .completed
        )
    }

    func testLegacyDownloadTaskDecodesNewProgressFieldsSafely() throws {
        let data = #"{"id":"1","fileName":"file.pdf","url":"https://example.com/file.pdf","status":"failed","error":"interrupted","path":""}"#.data(using: .utf8)!

        let task = try JSONDecoder().decode(DownloadTask.self, from: data)

        XCTAssertEqual(task.progress, 0)
        XCTAssertEqual(task.receivedBytes, 0)
        XCTAssertEqual(task.totalBytes, -1)
        XCTAssertEqual(task.attempts, 0)
        XCTAssertNil(task.resumeData)
    }

    func testDownloadNoticeVisibilityGatingAndAutoDismiss() {
        XCTAssertTrue(DownloadPolicy.shouldShowNotice(isPrivateTab: false, showsDownloads: false))
        XCTAssertFalse(DownloadPolicy.shouldShowNotice(isPrivateTab: true, showsDownloads: false))
        XCTAssertFalse(DownloadPolicy.shouldShowNotice(isPrivateTab: false, showsDownloads: true))
        XCTAssertFalse(DownloadPolicy.shouldShowNotice(isPrivateTab: true, showsDownloads: true))

        XCTAssertNil(DownloadNoticeKind.started.autoDismissDelaySeconds)
        XCTAssertEqual(DownloadNoticeKind.completed.autoDismissDelaySeconds, 4)
        XCTAssertEqual(DownloadNoticeKind.failed.autoDismissDelaySeconds, 4)
    }

    @MainActor
    func testBrowserSessionDownloadNoticeRespectsPrivacyAndDownloadsSheet() throws {
        let defaults = try XCTUnwrap(UserDefaults(suiteName: UUID().uuidString))
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent(UUID().uuidString, isDirectory: true)
        let session = BrowserSession(
            persistence: BrowserPersistenceStore(directoryURL: directory, defaults: defaults)
        )
        let task = DownloadTask(
            id: "d1",
            fileName: "report.pdf",
            url: "https://example.com/report.pdf",
            status: .completed,
            error: "",
            path: "/tmp/report.pdf"
        )

        session.presentDownloadNotice(task: task, kind: .completed, isPrivateTab: true)
        XCTAssertNil(session.downloadNotice)

        session.showsDownloads = true
        session.presentDownloadNotice(task: task, kind: .completed, isPrivateTab: false)
        XCTAssertNil(session.downloadNotice)

        session.showsDownloads = false
        session.presentDownloadNotice(task: task, kind: .completed, isPrivateTab: false)
        XCTAssertEqual(session.visibleDownloadNotice?.fileName, "report.pdf")
        XCTAssertEqual(session.visibleDownloadNotice?.kind, .completed)

        session.openDownloadsFromNotice()
        XCTAssertNil(session.downloadNotice)
        XCTAssertTrue(session.showsDownloads)
    }
}
