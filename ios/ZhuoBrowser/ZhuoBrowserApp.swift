import SwiftUI

@main
struct ZhuoBrowserApp: App {
    init() {
        NetworkReachabilityMonitor.shared.startIfNeeded()
    }

    var body: some Scene {
        WindowGroup {
            RootView()
                .tint(DesignTokens.accent)
        }
        .commands {
            BrowserCommands()
        }

        WindowGroup("浏览窗口", id: "browser-window", for: BrowserWindowRequest.self) { request in
            RootView(windowRequest: request.wrappedValue, isPrimaryWindow: false)
                .tint(DesignTokens.accent)
        }
        .commands {
            BrowserCommands()
        }
    }
}
