import Foundation

enum DownloadPolicyReason: String, Codable, Identifiable {
    case wifiRequired
    case largeFile

    var id: String { rawValue }
}

enum DownloadNoticeKind: String, Equatable {
    case started
    case completed
    case failed

    var label: String {
        switch self {
        case .started: return "已开始下载"
        case .completed: return "下载完成"
        case .failed: return "下载失败"
        }
    }

    var autoDismissDelaySeconds: TimeInterval? {
        switch self {
        case .started: return nil
        case .completed, .failed: return 4
        }
    }
}

struct DownloadNotice: Identifiable, Equatable {
    let id: UUID
    let taskID: String?
    let fileName: String
    let kind: DownloadNoticeKind

    init(id: UUID = UUID(), taskID: String? = nil, fileName: String, kind: DownloadNoticeKind) {
        self.id = id
        self.taskID = taskID
        self.fileName = fileName
        self.kind = kind
    }
}

enum DownloadPolicy {
    static func shouldShowNotice(isPrivateTab: Bool, showsDownloads: Bool) -> Bool {
        !isPrivateTab && !showsDownloads
    }

    static func reason(
        wifiOnly: Bool,
        isWifiConnected: Bool,
        isApproved: Bool,
        totalBytes: Int64,
        largeFileThresholdMB: Int
    ) -> DownloadPolicyReason? {
        if wifiOnly && !isWifiConnected {
            return .wifiRequired
        }
        if isWifiConnected || isApproved || totalBytes <= 0 {
            return nil
        }
        let threshold = Int64(BrowserSettings.clampedLargeDownloadThresholdMB(largeFileThresholdMB))
            * 1_024 * 1_024
        return totalBytes >= threshold ? .largeFile : nil
    }

    static func restoredStatus(
        _ status: DownloadStatus,
        path: String,
        fileExists: (String) -> Bool
    ) -> (status: DownloadStatus, error: String) {
        if status == .completed && (path.isEmpty || !fileExists(path)) {
            return (.failed, "missing")
        }
        if status == .pending || status == .downloading || status == .paused {
            return (.failed, "interrupted")
        }
        return (status, "")
    }
}
