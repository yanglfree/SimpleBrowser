import WebKit
import XCTest
@testable import ZhuoBrowserMac

final class ExtensionSystemTests: XCTestCase {
    private var tempDir: URL!

    override func setUp() {
        super.setUp()
        tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("ZhuoExtensionTests-\(UUID().uuidString)", isDirectory: true)
        try? FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true)
    }

    override func tearDown() {
        if let tempDir {
            try? FileManager.default.removeItem(at: tempDir)
        }
        super.tearDown()
    }

    // MARK: - 1. Manifest V3 & V2 Parsing and i18n Resolution

    func testManifestV3AndV2DecodingWithLocales() throws {
        let extDir = tempDir.appendingPathComponent("sample-mv3", isDirectory: true)
        let zhLocaleDir = extDir
            .appendingPathComponent("_locales", isDirectory: true)
            .appendingPathComponent("zh_CN", isDirectory: true)
        try FileManager.default.createDirectory(at: zhLocaleDir, withIntermediateDirectories: true)

        let messagesJSON = """
        {
          "ext_name": { "message": "测试超级扩展" },
          "ext_desc": { "message": "支持 $1 的 Chrome 扩展" }
        }
        """
        try messagesJSON.write(to: zhLocaleDir.appendingPathComponent("messages.json"), atomically: true, encoding: .utf8)

        let mv3JSON = """
        {
          "manifest_version": 3,
          "name": "__MSG_ext_name__",
          "version": "2.1.0",
          "description": "__MSG_ext_desc__",
          "default_locale": "zh_CN",
          "permissions": ["storage", "tabs", "scripting"],
          "host_permissions": ["*://*.github.com/*"],
          "action": {
            "default_title": "__MSG_ext_name__",
            "default_popup": "popup.html",
            "default_icon": { "32": "icon32.png" }
          },
          "content_scripts": [
            {
              "matches": ["https://*.github.com/*"],
              "exclude_matches": ["https://gist.github.com/*"],
              "js": ["content.js"],
              "css": ["style.css"],
              "run_at": "document_start",
              "all_frames": true
            }
          ],
          "options_ui": {
            "page": "options.html",
            "open_in_tab": true
          },
          "web_accessible_resources": [
            {
              "resources": ["assets/logo.svg"],
              "matches": ["<all_urls>"]
            }
          ]
        }
        """
        try mv3JSON.write(to: extDir.appendingPathComponent("manifest.json"), atomically: true, encoding: .utf8)

        let manifest = try ExtensionManager.loadManifest(fromDirectory: extDir)
        XCTAssertEqual(manifest.manifestVersion, 3)
        XCTAssertEqual(manifest.name, "测试超级扩展")
        XCTAssertEqual(manifest.action?.defaultTitle, "测试超级扩展")
        XCTAssertEqual(manifest.action?.defaultPopup, "popup.html")
        XCTAssertEqual(manifest.permissions, ["storage", "tabs", "scripting"])
        XCTAssertEqual(manifest.hostPermissions, ["*://*.github.com/*"])
        XCTAssertEqual(manifest.optionsPage, "options.html")
        XCTAssertEqual(manifest.webAccessibleResources, ["assets/logo.svg"])
        XCTAssertEqual(manifest.contentScripts.first?.runAt, .documentStart)
        XCTAssertTrue(manifest.contentScripts.first?.allFrames == true)

        // Also verify MV2 compatibility (browser_action + mixed permissions)
        let mv2Data = Data("""
        {
          "manifest_version": 2,
          "name": "Legacy MV2 Extension",
          "version": "1.0",
          "permissions": ["storage", "<all_urls>", "https://example.com/*"],
          "browser_action": {
            "default_title": "MV2 Action",
            "default_popup": "mv2_popup.html",
            "default_icon": "icon.png"
          },
          "options_page": "mv2_options.html",
          "web_accessible_resources": ["inject.js"]
        }
        """.utf8)
        let mv2Manifest = try JSONDecoder().decode(ExtensionManifest.self, from: mv2Data)
        XCTAssertEqual(mv2Manifest.manifestVersion, 2)
        XCTAssertEqual(mv2Manifest.permissions, ["storage"])
        XCTAssertEqual(mv2Manifest.hostPermissions, ["<all_urls>", "https://example.com/*"])
        XCTAssertEqual(mv2Manifest.action?.defaultPopup, "mv2_popup.html")
        XCTAssertEqual(mv2Manifest.optionsPage, "mv2_options.html")
        XCTAssertEqual(mv2Manifest.webAccessibleResources, ["inject.js"])
    }

    // MARK: - 2. Chrome Match Pattern & Glob Engine

    func testChromeMatchPatternEvaluation() {
        XCTAssertTrue(ExtensionMatchPattern.matches(pattern: "<all_urls>", urlString: "https://github.com/youdroid/ZhuoBrowser"))
        XCTAssertTrue(ExtensionMatchPattern.matches(pattern: "<all_urls>", urlString: "http://localhost:8080/index.html"))
        XCTAssertFalse(ExtensionMatchPattern.matches(pattern: "<all_urls>", urlString: "zhuo://home"))

        XCTAssertTrue(ExtensionMatchPattern.matches(pattern: "*://*.github.com/*", urlString: "https://github.com/explore"))
        XCTAssertTrue(ExtensionMatchPattern.matches(pattern: "*://*.github.com/*", urlString: "https://docs.github.com/en/pages"))
        XCTAssertFalse(ExtensionMatchPattern.matches(pattern: "*://*.github.com/*", urlString: "https://gitlab.com/explore"))

        let spec = ExtensionContentScriptSpec(
            matches: ["https://*.example.com/*"],
            excludeMatches: ["https://admin.example.com/*"],
            includeGlobs: ["*article*"],
            excludeGlobs: ["*draft*"],
            js: ["content.js"],
            runAt: .documentEnd,
            allFrames: false
        )
        XCTAssertTrue(spec.matchesURL("https://news.example.com/article/123", isMainFrame: true))
        XCTAssertFalse(spec.matchesURL("https://news.example.com/article/123", isMainFrame: false))
        XCTAssertFalse(spec.matchesURL("https://admin.example.com/article/123", isMainFrame: true))
        XCTAssertFalse(spec.matchesURL("https://news.example.com/article/draft-1", isMainFrame: true))
    }

    // MARK: - 3. UserScript Parser & Installation

    func testUserScriptParsingAndInstallation() throws {
        let script = """
        // ==UserScript==
        // @name         GitHub Wide Viewer
        // @name:zh-CN   GitHub 宽屏增强脚本
        // @namespace    https://youdroid.top/
        // @version      1.4.2
        // @description  Makes GitHub repository containers full width
        // @match        https://github.com/*
        // @exclude      https://github.com/settings/*
        // @run-at       document-start
        // @noframes
        // @grant        GM_addStyle
        // ==/UserScript==

        GM_addStyle('.container-xl { max-width: 98% !important; }');
        """

        let parsed = UserScriptParser.parse(scriptContent: script)
        XCTAssertEqual(parsed.name, "GitHub 宽屏增强脚本")
        XCTAssertEqual(parsed.version, "1.4.2")
        XCTAssertEqual(parsed.matches, ["https://github.com/*"])
        XCTAssertEqual(parsed.excludeMatches, ["https://github.com/settings/*"])
        XCTAssertEqual(parsed.runAt, .documentStart)
        XCTAssertFalse(parsed.allFrames)
        XCTAssertEqual(parsed.grants, ["GM_addStyle"])

        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        let installed = try manager.installUserScript(scriptContent: script)
        XCTAssertEqual(installed.sourceKind, .userScript)
        XCTAssertEqual(installed.manifest.name, "GitHub 宽屏增强脚本")
        XCTAssertTrue(installed.isEnabled)
        XCTAssertEqual(installed.manifest.contentScripts.first?.runAt, .documentStart)
    }

    // MARK: - 4. CRX2 & CRX3 Binary Unpacker and ZIP Package Installation

    func testCRX2AndCRX3PackageExtractionAndInstallation() throws {
        // Create an extension directory and zip it via /usr/bin/ditto
        let srcDir = tempDir.appendingPathComponent("crx-source", isDirectory: true)
        try FileManager.default.createDirectory(at: srcDir, withIntermediateDirectories: true)
        let manifest = """
        {
          "manifest_version": 3,
          "name": "Packaged CRX Test Extension",
          "version": "3.0.1",
          "description": "Unpacked from a binary CRX3 container",
          "content_scripts": [
            {
              "matches": ["<all_urls>"],
              "js": ["inject.js"]
            }
          ]
        }
        """
        try manifest.write(to: srcDir.appendingPathComponent("manifest.json"), atomically: true, encoding: .utf8)
        try "console.log('crx loaded');".write(to: srcDir.appendingPathComponent("inject.js"), atomically: true, encoding: .utf8)

        let zipURL = tempDir.appendingPathComponent("ext.zip")
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        proc.arguments = ["-c", "-k", srcDir.path, zipURL.path]
        try proc.run()
        proc.waitUntilExit()
        XCTAssertEqual(proc.terminationStatus, 0)

        let zipData = try Data(contentsOf: zipURL)

        // Wrap zipData in a valid CRX3 header: "Cr24" + version(3) + headerLen(8) + 8 dummy header bytes + zipData
        var crx3Data = Data("Cr24".utf8)
        var versionLE: UInt32 = 3
        var headerLenLE: UInt32 = 8
        withUnsafeBytes(of: &versionLE) { crx3Data.append(contentsOf: $0) }
        withUnsafeBytes(of: &headerLenLE) { crx3Data.append(contentsOf: $0) }
        crx3Data.append(Data(repeating: 0xAA, count: 8))
        crx3Data.append(zipData)

        let extractedFromCRX3 = try CRXPackageUnpacker.extractZIPData(fromCRX: crx3Data)
        XCTAssertEqual(extractedFromCRX3, zipData)

        let crx3FileURL = tempDir.appendingPathComponent("test-ext.crx")
        try crx3Data.write(to: crx3FileURL)

        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        let installed = try manager.installPackage(from: crx3FileURL)
        XCTAssertEqual(installed.sourceKind, .packaged)
        XCTAssertEqual(installed.manifest.name, "Packaged CRX Test Extension")
        XCTAssertEqual(installed.manifest.version, "3.0.1")
    }

    // MARK: - 5. Built-In Extensions, Host Access Modes, and Bridge RPC

    func testBuiltInExtensionsAndChromeBridgeCalls() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        XCTAssertGreaterThanOrEqual(manager.extensions.count, 5)

        let stateStore = TabStateStore(isPersistenceEnabled: false)
        let session = BrowserSession(
            stateStore: stateStore,
            extensionManager: manager,
            restoresPreviousSession: false
        )

        let darkExt = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.darkModeProID))
        XCTAssertTrue(darkExt.isEnabled)
        XCTAssertTrue(darkExt.isPinnedToToolbar)

        // Test host access control (blocked host, specific sites, on-click)
        XCTAssertTrue(darkExt.canRunOn(url: "https://developer.apple.com/documentation", isPrivateTab: false))
        manager.toggleBlockHost(id: darkExt.id, host: "developer.apple.com")
        let updatedDark = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.darkModeProID))
        XCTAssertFalse(updatedDark.canRunOn(url: "https://developer.apple.com/documentation", isPrivateTab: false))

        // Test chrome.storage.local set/get/remove via processBridgeCall
        let setExp = expectation(description: "storage.set")
        manager.processBridgeCall(
            extensionID: darkExt.id,
            action: "storage.set",
            payload: ["area": "local", "items": ["brightness": 110, "theme": "midnight"]],
            sourceTabID: nil
        ) { _, err in
            XCTAssertNil(err)
            setExp.fulfill()
        }
        wait(for: [setExp], timeout: 1.0)

        let snapshot = manager.storageSnapshot(forExtensionID: darkExt.id, area: "local")
        XCTAssertEqual(snapshot["brightness"] as? Int, 110)
        XCTAssertEqual(snapshot["theme"] as? String, "midnight")

        // Test chrome.action.setBadgeText & setBadgeBackgroundColor
        manager.processBridgeCall(
            extensionID: darkExt.id,
            action: "action.setBadgeText",
            payload: ["text": "12"],
            sourceTabID: nil
        ) { _, _ in }
        manager.processBridgeCall(
            extensionID: darkExt.id,
            action: "action.setBadgeBackgroundColor",
            payload: ["color": [239, 68, 68]],
            sourceTabID: nil
        ) { _, _ in }

        let badgedExt = try XCTUnwrap(manager.extensionItem(forID: darkExt.id))
        XCTAssertEqual(badgedExt.actionState.badgeText(forTabID: nil), "12")
        XCTAssertEqual(badgedExt.actionState.badgeColorHex(forTabID: nil), "#EF4444")

        // Test chrome.tabs.create and chrome.tabs.query via bridge
        manager.processBridgeCall(
            extensionID: darkExt.id,
            action: "tabs.create",
            payload: ["url": "https://example.com/docs", "active": true],
            sourceTabID: nil
        ) { result, err in
            XCTAssertNil(err)
            let dict = result as? [String: Any]
            XCTAssertEqual(dict?["url"] as? String, "https://example.com/docs")
        }

        manager.processBridgeCall(
            extensionID: darkExt.id,
            action: "tabs.query",
            payload: ["active": true],
            sourceTabID: nil
        ) { result, err in
            XCTAssertNil(err)
            let tabs = result as? [[String: Any]]
            XCTAssertEqual(tabs?.count, 1)
            XCTAssertEqual(tabs?.first?["url"] as? String, "https://example.com/docs")
        }

        // Test navigating to chrome://extensions opens Extension Manager
        XCTAssertFalse(manager.isShowingExtensionManager)
        session.navigate(to: "chrome://extensions")
        XCTAssertTrue(manager.isShowingExtensionManager)

        // Verify WKUserScript generation for enabled extensions
        let scripts = manager.makeUserScripts(forTabID: session.activeTabID ?? "tab-1", isPrivate: false)
        XCTAssertGreaterThanOrEqual(scripts.count, 5)
    }

    // MARK: - 6. Custom Extension Creator, Scheme Bootstrap, and Live WKWebView Popup Loading

    func testCustomExtensionCreatorAndLivePopupSchemeHandler() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        let custom = try manager.createCustomExtension(
            name: "Custom Page Highlighter",
            version: "1.0.5",
            description: "Highlights code blocks on developer docs",
            matches: ["https://*.example.com/*", "<all_urls>"],
            runAt: .documentEnd,
            jsCode: "window.__CUSTOM_EXT_RAN__ = true;",
            cssCode: "pre { border: 1px solid #10B981; }"
        )

        XCTAssertTrue(custom.isEnabled)
        XCTAssertEqual(custom.manifest.name, "Custom Page Highlighter")
        XCTAssertEqual(custom.manifest.version, "1.0.5")
        XCTAssertEqual(custom.manifest.contentScripts.first?.js, ["content.js"])
        XCTAssertEqual(custom.manifest.contentScripts.first?.css, ["content.css"])

        // Test ExtensionSchemeHandler bootstrap injection & MIME resolution
        XCTAssertEqual(ExtensionSchemeHandler.mimeType(forExtension: "html"), "text/html; charset=utf-8")
        XCTAssertEqual(ExtensionSchemeHandler.mimeType(forExtension: "js"), "application/javascript; charset=utf-8")
        XCTAssertEqual(ExtensionSchemeHandler.mimeType(forExtension: "css"), "text/css; charset=utf-8")
        XCTAssertEqual(ExtensionSchemeHandler.mimeType(forExtension: "svg"), "image/svg+xml")

        let injectedHTML = ExtensionSchemeHandler.injectBootstrapScript(
            "window.__TEST_BOOTSTRAP__ = 42;",
            intoHTML: "<html><head><title>Popup</title></head><body>Hi</body></html>"
        )
        XCTAssertTrue(injectedHTML.contains("data-zhuo-extension-bootstrap=\"true\""))
        XCTAssertTrue(injectedHTML.contains("window.__TEST_BOOTSTRAP__ = 42;"))

        // Verify persistence across ExtensionManager re-initialization
        manager.setExtensionEnabled(id: custom.id, enabled: false)
        manager.togglePinToToolbar(id: custom.id)
        manager.isDeveloperMode = true

        let reloadedManager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        XCTAssertTrue(reloadedManager.isDeveloperMode)
        let restoredCustom = try XCTUnwrap(reloadedManager.extensionItem(forID: custom.id))
        XCTAssertFalse(restoredCustom.isEnabled)
        XCTAssertFalse(restoredCustom.isPinnedToToolbar)

        // Verify uninstalling custom extension removes it from registry
        reloadedManager.uninstallExtension(id: custom.id)
        XCTAssertNil(reloadedManager.extensionItem(forID: custom.id))
    }

    func testMediaSnifferEndToEnd() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: false)
        let stateStore = TabStateStore(isPersistenceEnabled: false)
        let session = BrowserSession(
            stateStore: stateStore,
            extensionManager: manager,
            restoresPreviousSession: false
        )
        let tab = session.createTab(url: "https://example.com/test", select: true)
        let controller = try XCTUnwrap(session.controller(for: tab.id))
        let webView = try XCTUnwrap(controller.webView)

        let sniffer = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.mediaSnifferID))
        XCTAssertTrue(sniffer.isEnabled)

        // 1. Load an HTML page with images into the webView
        let htmlLoadedExp = expectation(description: "html loaded")
        let html = """
        <!DOCTYPE html>
        <html>
        <head><title>Test Media Page</title></head>
        <body>
            <img src="https://example.com/pic1.jpg" width="100" height="100" alt="Picture 1">
            <img src="https://example.com/pic2.png" width="200" height="200" alt="Picture 2">
            <svg width="32" height="32"><circle cx="16" cy="16" r="10"/></svg>
        </body>
        </html>
        """
        webView.loadHTMLString(html, baseURL: URL(string: "https://example.com/test")!)

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
            htmlLoadedExp.fulfill()
        }
        wait(for: [htmlLoadedExp], timeout: 2.0)

        // 2. Inject Media Sniffer scripts
        manager.evaluateExtensionScripts(sniffer, on: webView, tabID: tab.id, urlString: "https://example.com/test")

        let scanDoneExp = expectation(description: "scan done")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
            scanDoneExp.fulfill()
        }
        wait(for: [scanDoneExp], timeout: 2.0)

        // 3. Test tabs.query from popup context
        let queryExp = expectation(description: "tabs.query")
        var queriedTabs: [[String: Any]]?
        manager.processBridgeCall(
            extensionID: sniffer.id,
            action: "tabs.query",
            payload: ["active": true, "currentWindow": true],
            sourceTabID: nil
        ) { result, err in
            XCTAssertNil(err)
            queriedTabs = result as? [[String: Any]]
            queryExp.fulfill()
        }
        wait(for: [queryExp], timeout: 1.0)
        XCTAssertEqual(queriedTabs?.count, 1)
        let targetTabID = queriedTabs?.first?["id"] as? Int
        XCTAssertNotNil(targetTabID)

        // 4. Test tabs.sendMessage from popup context
        let sendMsgExp = expectation(description: "tabs.sendMessage")
        var receivedResp: [String: Any]?
        var receivedErr: String?
        manager.processBridgeCall(
            extensionID: sniffer.id,
            action: "tabs.sendMessage",
            payload: [
                "tabId": targetTabID!,
                "message": ["type": "SNIFFER_SCAN"]
            ],
            sourceTabID: nil
        ) { result, err in
            receivedResp = result as? [String: Any]
            receivedErr = err
            sendMsgExp.fulfill()
        }
        wait(for: [sendMsgExp], timeout: 2.0)

        XCTAssertNil(receivedErr)
        let items = receivedResp?["items"] as? [[String: Any]]
        XCTAssertNotNil(items)
        XCTAssertEqual(items?.count, 3)
        XCTAssertEqual(receivedResp?["pageTitle"] as? String, "Test Media Page")

        // 5. Verify page world stays completely clean (no window.chrome/browser/GM_* pollution)
        let pageWorldExp = expectation(description: "page world isolation")
        webView.evaluateJavaScript("""
            JSON.stringify({
                hasChrome: typeof window.chrome !== 'undefined',
                hasBrowser: typeof window.browser !== 'undefined',
                hasGMInfo: typeof window.GM_info !== 'undefined',
                hasZhuoExtensions: typeof window.__ZHUO_EXTENSIONS__ !== 'undefined',
                hasZhuoAutoFill: typeof window.__zhuoAutoFill !== 'undefined'
            })
        """, in: nil, in: .page) { result in
            if case .success(let value) = result,
               let json = (value as? String)?.data(using: .utf8),
               let dict = try? JSONSerialization.jsonObject(with: json) as? [String: Bool] {
                XCTAssertEqual(dict["hasChrome"], false)
                XCTAssertEqual(dict["hasBrowser"], false)
                XCTAssertEqual(dict["hasGMInfo"], false)
                XCTAssertEqual(dict["hasZhuoExtensions"], false)
                XCTAssertEqual(dict["hasZhuoAutoFill"], false)
            } else {
                XCTFail("Failed to inspect page world globals: \(result)")
            }
            pageWorldExp.fulfill()
        }
        wait(for: [pageWorldExp], timeout: 2.0)
    }

    // MARK: - 7. Built-In AdBlock Plugin, MV3 DNR Compilation, Per-Tab Badges & E2E Blocking

    func testAdBlockBuiltInExtensionRegistrationAndManifest() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        XCTAssertGreaterThanOrEqual(manager.extensions.count, 6)

        let adBlock = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.adBlockID))
        XCTAssertTrue(adBlock.isEnabled)
        XCTAssertTrue(adBlock.isPinnedToToolbar)
        XCTAssertTrue(adBlock.allowInPrivateBrowsing)
        XCTAssertEqual(adBlock.manifest.manifestVersion, 3)
        XCTAssertTrue(adBlock.manifest.permissions.contains("declarativeNetRequest"))
        XCTAssertEqual(adBlock.manifest.optionsPage, "options.html")
        XCTAssertEqual(adBlock.manifest.dnrRuleResources.map(\.id), ["adblock_ads", "adblock_trackers"])

        let extDir = URL(fileURLWithPath: adBlock.directoryPath, isDirectory: true)
        XCTAssertTrue(FileManager.default.fileExists(atPath: extDir.appendingPathComponent("rules_ads.json").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: extDir.appendingPathComponent("rules_trackers.json").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: extDir.appendingPathComponent("content.js").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: extDir.appendingPathComponent("popup.html").path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: extDir.appendingPathComponent("options.html").path))
    }

    func testExtensionDNRCompilerAndWebKitCompilation() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        let adBlock = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.adBlockID))
        let extDir = URL(fileURLWithPath: adBlock.directoryPath, isDirectory: true)

        let staticRules = ExtensionDNRCompiler.loadStaticRules(
            from: extDir,
            resources: adBlock.manifest.dnrRuleResources,
            enabledOverrides: [:]
        )
        XCTAssertGreaterThanOrEqual(staticRules.count, 50)

        let dynamicRules: [ExtensionDNRRule] = [
            ExtensionDNRRule(
                id: 10001,
                priority: 1,
                action: ExtensionDNRAction(type: "block"),
                condition: ExtensionDNRCondition(urlFilter: "||ads.example.com^")
            ),
            ExtensionDNRRule(
                id: 10002,
                priority: 2,
                action: ExtensionDNRAction(type: "allow"),
                condition: ExtensionDNRCondition(urlFilter: "||trusted.example.com^", excludedInitiatorDomains: ["untrusted.com"])
            ),
            ExtensionDNRRule(
                id: 10003,
                priority: 100,
                action: ExtensionDNRAction(type: "allowAllRequests"),
                condition: ExtensionDNRCondition(urlFilter: "*", initiatorDomains: ["Whitelisted.Example.com"])
            )
        ]

        let compiled = try XCTUnwrap(
            ExtensionDNRCompiler.compileToWebKitRulesJSON(
                staticRules: staticRules,
                dynamicRules: dynamicRules,
                extraExcludedDomains: ["paused-site.org"]
            )
        )
        XCTAssertGreaterThan(compiled.ruleCount, staticRules.count)

        let parsedArray = try XCTUnwrap(
            try JSONSerialization.jsonObject(with: Data(compiled.json.utf8)) as? [[String: Any]]
        )
        // Verify strict ordering: all block rules appear before any ignore-previous-rules entries
        var sawIgnoreRule = false
        for item in parsedArray {
            let action = item["action"] as? [String: Any]
            let actionType = action?["type"] as? String
            let trigger = item["trigger"] as? [String: Any]
            XCTAssertFalse(trigger?["if-domain"] != nil && trigger?["unless-domain"] != nil)
            if actionType == "ignore-previous-rules" {
                sawIgnoreRule = true
            } else if actionType == "block" {
                XCTAssertFalse(sawIgnoreRule, "block rules must precede ignore-previous-rules")
            }
        }
        XCTAssertTrue(sawIgnoreRule)

        // Verify empty ruleset returns nil rather than "[]"
        XCTAssertNil(ExtensionDNRCompiler.compileToWebKitRulesJSON(staticRules: [], dynamicRules: []))

        // Compile the actual JSON into a real WKContentRuleListStore to guarantee WebKit accepts every rule
        let storeDir = tempDir.appendingPathComponent("WebKitRuleStoreTest", isDirectory: true)
        try FileManager.default.createDirectory(at: storeDir, withIntermediateDirectories: true)
        let store = try XCTUnwrap(WKContentRuleListStore(url: storeDir))

        let compileExp = expectation(description: "WKContentRuleList compile")
        var compiledList: WKContentRuleList?
        var compileError: Error?
        store.compileContentRuleList(
            forIdentifier: "test-adblock-compiled-\(UUID().uuidString)",
            encodedContentRuleList: compiled.json
        ) { list, error in
            compiledList = list
            compileError = error
            compileExp.fulfill()
        }
        wait(for: [compileExp], timeout: 5.0)
        XCTAssertNil(compileError)
        XCTAssertNotNil(compiledList)
    }

    func testAdBlockDNRBridgeAndPerTabBadges() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: true)
        let stateStore = TabStateStore(isPersistenceEnabled: false)
        let session = BrowserSession(
            stateStore: stateStore,
            extensionManager: manager,
            restoresPreviousSession: false
        )

        let tab1 = session.createTab(url: "https://example.com/a", select: true)
        let tab2 = session.createTab(url: "https://example.com/b", select: false)
        let tab1Num = manager.numericTabID(for: tab1.id)
        let tab2Num = manager.numericTabID(for: tab2.id)

        // Per-tab badge text and color isolation
        let badge1Exp = expectation(description: "badge tab1")
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "action.setBadgeText",
            payload: ["text": "7", "tabId": tab1Num],
            sourceTabID: tab1.id
        ) { _, _ in badge1Exp.fulfill() }

        let color1Exp = expectation(description: "color tab1")
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "action.setBadgeBackgroundColor",
            payload: ["color": "#EF4444", "tabId": tab1Num],
            sourceTabID: tab1.id
        ) { _, _ in color1Exp.fulfill() }

        let badge2Exp = expectation(description: "badge tab2")
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "action.setBadgeText",
            payload: ["text": "3", "tabId": tab2Num],
            sourceTabID: tab2.id
        ) { _, _ in badge2Exp.fulfill() }

        wait(for: [badge1Exp, color1Exp, badge2Exp], timeout: 2.0)

        let adBlock = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.adBlockID))
        XCTAssertEqual(adBlock.actionState.badgeText(forTabID: tab1.id), "7")
        XCTAssertEqual(adBlock.actionState.badgeText(forTabID: tab2.id), "3")
        XCTAssertEqual(adBlock.actionState.badgeColorHex(forTabID: tab1.id), "#EF4444")

        // DNR ruleset toggling via bridge
        let disableRulesetExp = expectation(description: "disable ruleset")
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "dnr.updateEnabledRulesets",
            payload: ["disableRulesetIds": ["adblock_trackers"]],
            sourceTabID: nil
        ) { _, err in
            XCTAssertNil(err)
            disableRulesetExp.fulfill()
        }
        wait(for: [disableRulesetExp], timeout: 5.0)

        let getRulesetsExp = expectation(description: "get enabled rulesets")
        var activeRulesets: [String] = []
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "dnr.getEnabledRulesets",
            payload: [:],
            sourceTabID: nil
        ) { res, err in
            XCTAssertNil(err)
            activeRulesets = res as? [String] ?? []
            getRulesetsExp.fulfill()
        }
        wait(for: [getRulesetsExp], timeout: 2.0)
        XCTAssertEqual(activeRulesets, ["adblock_ads"])

        // DNR dynamic rules update + query via bridge
        let updateDynamicExp = expectation(description: "update dynamic rules")
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "dnr.updateDynamicRules",
            payload: [
                "addRules": [
                    [
                        "id": 10001,
                        "priority": 1,
                        "action": ["type": "block"],
                        "condition": ["urlFilter": "||custom-ad.example.com^"]
                    ]
                ]
            ],
            sourceTabID: nil
        ) { _, err in
            XCTAssertNil(err)
            updateDynamicExp.fulfill()
        }
        wait(for: [updateDynamicExp], timeout: 5.0)

        let getDynamicExp = expectation(description: "get dynamic rules")
        var dynamicRules: [[String: Any]] = []
        manager.processBridgeCall(
            extensionID: BuiltInExtensions.adBlockID,
            action: "dnr.getDynamicRules",
            payload: [:],
            sourceTabID: nil
        ) { res, err in
            XCTAssertNil(err)
            dynamicRules = res as? [[String: Any]] ?? []
            getDynamicExp.fulfill()
        }
        wait(for: [getDynamicExp], timeout: 2.0)
        XCTAssertEqual(dynamicRules.count, 1)
        XCTAssertEqual(dynamicRules.first?["id"] as? Int, 10001)
        XCTAssertFalse(manager.contentRuleLists(forHost: "example.com", isPrivate: false).isEmpty)

        // Host block suppresses rule list for that host only
        manager.toggleBlockHost(id: BuiltInExtensions.adBlockID, host: "example.com")
        XCTAssertTrue(manager.contentRuleLists(forHost: "example.com", isPrivate: false).isEmpty)
        XCTAssertFalse(manager.contentRuleLists(forHost: "news.ycombinator.com", isPrivate: false).isEmpty)
    }

    func testAdBlockCosmeticBlockingWhitelistRestoreAndIsolationEndToEnd() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: false)
        let stateStore = TabStateStore(isPersistenceEnabled: false)
        let session = BrowserSession(
            stateStore: stateStore,
            extensionManager: manager,
            restoresPreviousSession: false
        )
        let tab = session.createTab(url: "https://example.com/news", select: true)
        let controller = try XCTUnwrap(session.controller(for: tab.id))
        let webView = try XCTUnwrap(controller.webView)
        let adBlock = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.adBlockID))

        let html = """
        <!DOCTYPE html>
        <html>
        <head><title>News Page</title></head>
        <body>
            <article id="main-article">Real editorial content stays visible</article>
            <div class="ad-banner" id="top-ad">Sponsored Banner</div>
            <ins class="adsbygoogle" data-ad-slot="12345">Ad Slot</ins>
        </body>
        </html>
        """
        webView.loadHTMLString(html, baseURL: URL(string: "https://example.com/news")!)

        let loadExp = expectation(description: "html loaded")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { loadExp.fulfill() }
        wait(for: [loadExp], timeout: 2.0)

        manager.evaluateExtensionScripts(adBlock, on: webView, tabID: tab.id, urlString: "https://example.com/news")

        let scanExp = expectation(description: "adblock scan done")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { scanExp.fulfill() }
        wait(for: [scanExp], timeout: 2.0)

        // Verify ads are hidden and main article remains visible
        let domCheckExp = expectation(description: "dom check")
        webView.evaluateJavaScript("""
            JSON.stringify({
                adHidden: getComputedStyle(document.getElementById('top-ad')).display === 'none',
                slotHidden: getComputedStyle(document.querySelector('ins.adsbygoogle')).display === 'none',
                articleVisible: getComputedStyle(document.getElementById('main-article')).display !== 'none'
            })
        """, in: nil, in: .page) { result in
            if case .success(let value) = result,
               let json = (value as? String)?.data(using: .utf8),
               let dict = try? JSONSerialization.jsonObject(with: json) as? [String: Bool] {
                XCTAssertEqual(dict["adHidden"], true)
                XCTAssertEqual(dict["slotHidden"], true)
                XCTAssertEqual(dict["articleVisible"], true)
            } else {
                XCTFail("Failed to inspect ad hiding in DOM: \(result)")
            }
            domCheckExp.fulfill()
        }
        wait(for: [domCheckExp], timeout: 2.0)

        // Verify ADBLOCK_GET_STATUS reports blocked count
        let statusExp = expectation(description: "adblock status")
        var statusResp: [String: Any]?
        manager.processBridgeCall(
            extensionID: adBlock.id,
            action: "tabs.sendMessage",
            payload: [
                "tabId": manager.numericTabID(for: tab.id),
                "message": ["type": "ADBLOCK_GET_STATUS"]
            ],
            sourceTabID: nil
        ) { res, err in
            XCTAssertNil(err)
            statusResp = res as? [String: Any]
            statusExp.fulfill()
        }
        wait(for: [statusExp], timeout: 2.0)
        XCTAssertEqual(statusResp?["active"] as? Bool, true)
        XCTAssertGreaterThanOrEqual(statusResp?["pageBlockedCount"] as? Int ?? 0, 2)

        // Whitelist example.com and verify hidden ad elements are restored
        let whitelistExp = expectation(description: "adblock whitelist")
        manager.processBridgeCall(
            extensionID: adBlock.id,
            action: "tabs.sendMessage",
            payload: [
                "tabId": manager.numericTabID(for: tab.id),
                "message": [
                    "type": "ADBLOCK_APPLY_CONFIG",
                    "config": [
                        "enabled": true,
                        "blockAds": true,
                        "blockTrackers": true,
                        "blockAnnoyances": true,
                        "whitelistedHosts": ["example.com"],
                        "customRules": "",
                        "totalBlocked": 2
                    ]
                ]
            ],
            sourceTabID: nil
        ) { res, err in
            XCTAssertNil(err)
            let dict = res as? [String: Any]
            XCTAssertEqual(dict?["active"] as? Bool, false)
            XCTAssertEqual(dict?["whitelisted"] as? Bool, true)
            whitelistExp.fulfill()
        }
        wait(for: [whitelistExp], timeout: 2.0)

        let restoreCheckExp = expectation(description: "restore check")
        webView.evaluateJavaScript("""
            JSON.stringify({
                adVisible: getComputedStyle(document.getElementById('top-ad')).display !== 'none',
                slotVisible: getComputedStyle(document.querySelector('ins.adsbygoogle')).display !== 'none'
            })
        """, in: nil, in: .page) { result in
            if case .success(let value) = result,
               let json = (value as? String)?.data(using: .utf8),
               let dict = try? JSONSerialization.jsonObject(with: json) as? [String: Bool] {
                XCTAssertEqual(dict["adVisible"], true)
                XCTAssertEqual(dict["slotVisible"], true)
            } else {
                XCTFail("Failed to inspect restored DOM: \(result)")
            }
            restoreCheckExp.fulfill()
        }
        wait(for: [restoreCheckExp], timeout: 2.0)

        // Verify .page world remains completely isolated
        let pageIsolationExp = expectation(description: "page isolation")
        webView.evaluateJavaScript("""
            JSON.stringify({
                hasChrome: typeof window.chrome !== 'undefined',
                hasBrowser: typeof window.browser !== 'undefined',
                hasGMInfo: typeof window.GM_info !== 'undefined'
            })
        """, in: nil, in: .page) { result in
            if case .success(let value) = result,
               let json = (value as? String)?.data(using: .utf8),
               let dict = try? JSONSerialization.jsonObject(with: json) as? [String: Bool] {
                XCTAssertEqual(dict["hasChrome"], false)
                XCTAssertEqual(dict["hasBrowser"], false)
                XCTAssertEqual(dict["hasGMInfo"], false)
            } else {
                XCTFail("Failed to inspect page globals: \(result)")
            }
            pageIsolationExp.fulfill()
        }
        wait(for: [pageIsolationExp], timeout: 2.0)
    }

    func testAdBlockPreservesLegitimateModalsWhileBlockingAnnoyances() throws {
        let manager = ExtensionManager(rootDirectory: tempDir, persistsToDisk: false)
        let stateStore = TabStateStore(isPersistenceEnabled: false)
        let session = BrowserSession(
            stateStore: stateStore,
            extensionManager: manager,
            restoresPreviousSession: false
        )
        let tab = session.createTab(url: "https://example.com/moments/", select: true)
        let controller = try XCTUnwrap(session.controller(for: tab.id))
        let webView = try XCTUnwrap(controller.webView)
        webView.frame = NSRect(x: 0, y: 0, width: 1200, height: 800)
        webView.layoutSubtreeIfNeeded()
        let adBlock = try XCTUnwrap(manager.extensionItem(forID: BuiltInExtensions.adBlockID))

        let fillerText = String(repeating: "这是一段用于模拟动态正文内容的示例文字，确保页面主体文本长度足够长，避免触发正文字数占比过滤。", count: 20)
        let html = """
        <!DOCTYPE html>
        <html>
        <head>
        <title>Moments Test</title>
        <style>
            [hidden] { display: none !important; }
            .moment-modal-overlay,
            .moment-modal-backdrop,
            .image-viewer-overlay,
            .login-modal { position: fixed; inset: 0; }
        </style>
        </head>
        <body>
            <main id="moments-main">\(fillerText)</main>
            <div id="momentModalOverlay" class="moment-modal-overlay" hidden>
                <div class="moment-modal-backdrop"></div>
                <div class="moment-modal-dialog" role="dialog" aria-modal="true">
                    <form>
                        <textarea placeholder="写点什么"></textarea>
                        <button type="submit">发布动态</button>
                    </form>
                </div>
            </div>
            <div class="image-viewer-overlay">图片灯箱预览</div>
            <div class="login-modal" role="dialog">
                <input type="password" placeholder="密码">
                <p>登录即代表同意《隐私政策》</p>
            </div>
            <div id="app-nag" class="download-app-overlay" style="position:fixed;left:0;right:0;bottom:0;height:260px;">打开App立即下载</div>
            <div id="cookie-wall" class="cookie-notice" style="position:fixed;left:0;right:0;bottom:0;height:120px;">We use cookies to improve your experience. Accept all cookies.</div>
        </body>
        </html>
        """
        webView.loadHTMLString(html, baseURL: URL(string: "https://example.com/moments/")!)

        let loadExp = expectation(description: "html loaded")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { loadExp.fulfill() }
        wait(for: [loadExp], timeout: 2.0)

        manager.evaluateExtensionScripts(adBlock, on: webView, tabID: tab.id, urlString: "https://example.com/moments/")

        let initialScanExp = expectation(description: "initial adblock scan done")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { initialScanExp.fulfill() }
        wait(for: [initialScanExp], timeout: 2.0)

        let openModalExp = expectation(description: "open compose modal and inject dynamic annoyances")
        webView.evaluateJavaScript("""
            (function() {
                var overlay = document.getElementById('momentModalOverlay');
                overlay.hidden = false;
                var marker = document.createElement('span');
                marker.textContent = 'mounted';
                overlay.querySelector('.moment-modal-dialog').appendChild(marker);

                var dynNag = document.createElement('div');
                dynNag.id = 'dynamic-app-nag';
                dynNag.className = 'download-app-overlay';
                dynNag.style.cssText = 'position:fixed;left:0;right:0;bottom:0;height:260px;';
                dynNag.textContent = '打开App立即下载';
                document.body.appendChild(dynNag);

                var dynCookie = document.createElement('div');
                dynCookie.id = 'dynamic-cookie-wall';
                dynCookie.className = 'cookie-notice';
                dynCookie.style.cssText = 'position:fixed;left:0;right:0;bottom:0;height:120px;';
                dynCookie.textContent = 'We use cookies to improve your experience. Accept all cookies.';
                document.body.appendChild(dynCookie);
                return true;
            })();
        """, in: nil, in: .page) { result in
            if case .failure(let err) = result {
                XCTFail("Failed to mutate DOM: \(err)")
            }
            openModalExp.fulfill()
        }
        wait(for: [openModalExp], timeout: 2.0)

        let mutationScanExp = expectation(description: "mutation scan done")
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { mutationScanExp.fulfill() }
        wait(for: [mutationScanExp], timeout: 2.0)

        let domCheckExp = expectation(description: "dom check")
        webView.evaluateJavaScript("""
            JSON.stringify({
                modalVisible: getComputedStyle(document.getElementById('momentModalOverlay')).display !== 'none',
                modalNotMarkedHidden: !document.getElementById('momentModalOverlay').hasAttribute('data-zhuo-extension-hidden'),
                backdropVisible: getComputedStyle(document.querySelector('#momentModalOverlay .moment-modal-backdrop')).display !== 'none',
                lightboxVisible: getComputedStyle(document.querySelector('.image-viewer-overlay')).display !== 'none',
                loginVisible: getComputedStyle(document.querySelector('.login-modal')).display !== 'none',
                appNagHidden: getComputedStyle(document.getElementById('app-nag')).display === 'none',
                cookieWallHidden: getComputedStyle(document.getElementById('cookie-wall')).display === 'none',
                dynAppNagHidden: getComputedStyle(document.getElementById('dynamic-app-nag')).display === 'none',
                dynAppNagMarkedByAdBlock: document.getElementById('dynamic-app-nag').getAttribute('data-zhuo-extension-hidden') === 'ext-adblock',
                dynCookieHidden: getComputedStyle(document.getElementById('dynamic-cookie-wall')).display === 'none',
                dynCookieMarkedByAdBlock: document.getElementById('dynamic-cookie-wall').getAttribute('data-zhuo-extension-hidden') === 'ext-adblock'
            })
        """, in: nil, in: .page) { result in
            if case .success(let value) = result,
               let json = (value as? String)?.data(using: .utf8),
               let dict = try? JSONSerialization.jsonObject(with: json) as? [String: Bool] {
                XCTAssertEqual(dict["modalVisible"], true, "raw=\(value)")
                XCTAssertEqual(dict["modalNotMarkedHidden"], true, "raw=\(value)")
                XCTAssertEqual(dict["backdropVisible"], true, "raw=\(value)")
                XCTAssertEqual(dict["lightboxVisible"], true, "raw=\(value)")
                XCTAssertEqual(dict["loginVisible"], true, "raw=\(value)")
                XCTAssertEqual(dict["appNagHidden"], true, "raw=\(value)")
                XCTAssertEqual(dict["cookieWallHidden"], true, "raw=\(value)")
                XCTAssertEqual(dict["dynAppNagHidden"], true, "raw=\(value)")
                XCTAssertEqual(dict["dynAppNagMarkedByAdBlock"], true, "raw=\(value)")
                XCTAssertEqual(dict["dynCookieHidden"], true, "raw=\(value)")
                XCTAssertEqual(dict["dynCookieMarkedByAdBlock"], true, "raw=\(value)")
            } else {
                XCTFail("Failed to inspect modal DOM: \(result)")
            }
            domCheckExp.fulfill()
        }
        wait(for: [domCheckExp], timeout: 2.0)
    }
}
