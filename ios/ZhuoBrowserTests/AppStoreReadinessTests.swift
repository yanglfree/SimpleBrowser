import CoreGraphics
import ImageIO
import XCTest
@testable import ZhuoBrowser

final class AppStoreReadinessTests: XCTestCase {
    private var iosDirectory: URL {
        URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent()
            .deletingLastPathComponent()
    }

    private func loadPlist(at relativePath: String) throws -> [String: Any] {
        let url = iosDirectory.appendingPathComponent(relativePath)
        let data = try Data(contentsOf: url)
        return try XCTUnwrap(
            PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
            "Expected dictionary plist at \(relativePath)"
        )
    }

    func testPrivacyManifestsExistAndDeclareRequiredReasonAPIs() throws {
        let mainManifest = try loadPlist(at: "ZhuoBrowser/PrivacyInfo.xcprivacy")
        XCTAssertEqual(mainManifest["NSPrivacyTracking"] as? Bool, false)
        XCTAssertEqual((mainManifest["NSPrivacyTrackingDomains"] as? [String]) ?? [], [])

        let accessed = try XCTUnwrap(mainManifest["NSPrivacyAccessedAPITypes"] as? [[String: Any]])
        var reasonsByCategory: [String: Set<String>] = [:]
        for entry in accessed {
            guard let category = entry["NSPrivacyAccessedAPIType"] as? String,
                  let reasons = entry["NSPrivacyAccessedAPITypeReasons"] as? [String] else {
                XCTFail("Malformed NSPrivacyAccessedAPITypes entry: \(entry)")
                continue
            }
            reasonsByCategory[category] = Set(reasons)
        }

        XCTAssertEqual(reasonsByCategory["NSPrivacyAccessedAPICategoryUserDefaults"], ["CA92.1"])
        XCTAssertEqual(reasonsByCategory["NSPrivacyAccessedAPICategorySystemBootTime"], ["35F9.1"])
        XCTAssertEqual(reasonsByCategory["NSPrivacyAccessedAPICategoryFileTimestamp"], ["C617.1"])

        let collected = try XCTUnwrap(mainManifest["NSPrivacyCollectedDataTypes"] as? [[String: Any]])
        XCTAssertFalse(collected.isEmpty)
        for item in collected {
            XCTAssertEqual(item["NSPrivacyCollectedDataTypeTracking"] as? Bool, false)
        }

        let extensionManifest = try loadPlist(at: "ZhuoBrowserShareExtension/PrivacyInfo.xcprivacy")
        XCTAssertEqual(extensionManifest["NSPrivacyTracking"] as? Bool, false)
        XCTAssertEqual((extensionManifest["NSPrivacyTrackingDomains"] as? [String]) ?? [], [])
        XCTAssertEqual((extensionManifest["NSPrivacyAccessedAPITypes"] as? [[String: Any]])?.count, 0)
        XCTAssertEqual((extensionManifest["NSPrivacyCollectedDataTypes"] as? [[String: Any]])?.count, 0)
    }

    func testInfoPlistHasRequiredAppStoreKeysAndScopedATS() throws {
        let info = try loadPlist(at: "ZhuoBrowser/Info.plist")
        XCTAssertEqual(info["ITSAppUsesNonExemptEncryption"] as? Bool, false)

        for key in [
            "NSPhotoLibraryAddUsageDescription",
            "NSCameraUsageDescription",
            "NSMicrophoneUsageDescription",
            "NSLocationWhenInUseUsageDescription"
        ] {
            let description = try XCTUnwrap(info[key] as? String, "Missing \(key)")
            XCTAssertFalse(description.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, "Empty \(key)")
        }

        let ats = try XCTUnwrap(info["NSAppTransportSecurity"] as? [String: Any])
        XCTAssertEqual(ats["NSAllowsArbitraryLoads"] as? Bool, false)
        XCTAssertEqual(ats["NSAllowsArbitraryLoadsInWebContent"] as? Bool, true)
    }

    func testAppIconIsOpaque1024SquarePNG() throws {
        let iconSetDir = iosDirectory.appendingPathComponent("ZhuoBrowser/Assets.xcassets/AppIcon.appiconset")
        let contentsData = try Data(contentsOf: iconSetDir.appendingPathComponent("Contents.json"))
        let contents = try XCTUnwrap(JSONSerialization.jsonObject(with: contentsData) as? [String: Any])
        let images = try XCTUnwrap(contents["images"] as? [[String: Any]])
        let entry = try XCTUnwrap(images.first(where: { $0["size"] as? String == "1024x1024" }))
        let filename = try XCTUnwrap(entry["filename"] as? String)
        let imageURL = iconSetDir.appendingPathComponent(filename)

        let source = try XCTUnwrap(CGImageSourceCreateWithURL(imageURL as CFURL, nil))
        let image = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        XCTAssertEqual(image.width, 1024)
        XCTAssertEqual(image.height, 1024)

        let opaqueInfos: Set<CGImageAlphaInfo> = [.none, .noneSkipFirst, .noneSkipLast]
        XCTAssertTrue(
            opaqueInfos.contains(image.alphaInfo),
            "App Store icon must be opaque (no alpha channel), got alphaInfo=\(image.alphaInfo.rawValue)"
        )
    }

    func testPrivacyConsentCopyDisclosesCloudSyncAnalyticsAndIAPGateway() {
        let combined = PrivacyConsentCopy.privacySections
            .map { "\($0.heading) \($0.body)" }
            .joined(separator: "\n")

        XCTAssertTrue(combined.contains("账号中心"))
        XCTAssertTrue(combined.contains("永久注销"))
        XCTAssertTrue(combined.contains("trending.youdroid.top"))
        XCTAssertTrue(combined.contains("gateway.youdroid.top"))
    }
}
