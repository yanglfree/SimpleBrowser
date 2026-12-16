import SwiftUI
import UIKit

/// Semantic tokens aligned with `core/tokens/color.json` and HarmonyOS `color.json`.
enum DesignTokens {
    static let pageBackground = dynamic(light: 0xFAF9F7, dark: 0x131311)
    static let startWindowBackground = pageBackground
    static let contentBackground = dynamic(light: 0xFFFFFF, dark: 0x131311)
    static let surfacePanel = dynamic(light: 0xFFFFFF, dark: 0x1D1D1A)
    static let surfaceSubtle = dynamic(light: 0xF1EFEA, dark: 0x26251F)
    static let textPrimary = dynamic(light: 0x1A1A18, dark: 0xF5F3EE)
    static let textSecondary = dynamic(light: 0x8B877F, dark: 0x8B877F)
    static let border = dynamic(light: 0xE5E2DB, dark: 0x26251F)
    static let dockIcon = dynamic(light: 0x6E6A62, dark: 0xC2BDB3)
    static let accent = dynamic(light: 0x2E6B5C, dark: 0x84A794)
    static let accentFill = dynamic(light: 0x2E6B5C, dark: 0x2E6B5C)
    static let accentStrong = dynamic(light: 0x2E6B5C, dark: 0x84A794)
    static let accentForeground = dynamic(light: 0xFFFFFF, dark: 0xF5F3EE)
    static let danger = dynamic(light: 0xB3483B, dark: 0xB3483B)
    static let capsuleBackground = dynamicARGB(light: 0xB8FFFFFF, dark: 0xB81D1D1A)
    static let handle = dynamic(light: 0xE5E2DB, dark: 0x3A382F)
    static let scrim = dynamicARGB(light: 0x2E1A1A18, dark: 0x6B000000)
    static let shadowSoft = dynamicARGB(light: 0x0F000000, dark: 0x00000000)
    static let homeScrim = dynamicARGB(light: 0x24000000, dark: 0x32000000)
    static let homeBackgroundFallback = dynamic(light: 0x20352B, dark: 0x20352B)
    static let homeChromeBackground = dynamicARGB(light: 0xC7293029, dark: 0xC7293029)
    static let homePanelBackground = dynamicARGB(light: 0xEC202320, dark: 0xF0202320)
    static let homeTileBackground = dynamicARGB(light: 0xD62A3327, dark: 0xD62A3327)
    static let homeTextPrimary = dynamicARGB(light: 0xFFFFFFFF, dark: 0xFFFFFFFF)
    static let homeTextSecondary = dynamicARGB(light: 0xD9FFFFFF, dark: 0xD9FFFFFF)
    static let homeControlBorder = dynamicARGB(light: 0x33FFFFFF, dark: 0x33FFFFFF)
    static let homePanelSubtle = dynamicARGB(light: 0x18FFFFFF, dark: 0x18FFFFFF)
    static let homePanelDivider = dynamicARGB(light: 0x24FFFFFF, dark: 0x24FFFFFF)
    static let homePanelBorder = dynamicARGB(light: 0x52FFFFFF, dark: 0x52FFFFFF)
    static let homePanelShadow = dynamicARGB(light: 0x52000000, dark: 0x52000000)
    static let homeMenuScrim = dynamicARGB(light: 0x72000000, dark: 0x72000000)
    static let homeMenuBackground = dynamic(light: 0x202320, dark: 0x202320)
    static let barTrack = dynamic(light: 0xF1EFEA, dark: 0x26251F)
    static let barFill = dynamic(light: 0xC9C5BC, dark: 0x5C594F)
    static let switchTrackOff = dynamic(light: 0xE5E2DB, dark: 0x33322C)
    static let switchKnob = dynamic(light: 0xFFFFFF, dark: 0xF5F3EE)
    static let switchKnobOff = dynamic(light: 0xFFFFFF, dark: 0x8B877F)
    static let skeletonStrong = dynamic(light: 0xC9C5BC, dark: 0x4A483F)
    static let skeletonWeak = dynamic(light: 0xDCD9D1, dark: 0x33322C)
    static let readerPaperWhite = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let readerPaperSepia = dynamic(light: 0xF1EFEA, dark: 0xF1EFEA)
    static let readerPaperNight = dynamic(light: 0x26251F, dark: 0x26251F)
    static let siteTileBg1 = dynamic(light: 0x2563EB, dark: 0x2563EB)
    static let siteTileFg1 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let siteTileBg2 = dynamic(light: 0xE11D48, dark: 0xE11D48)
    static let siteTileFg2 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let siteTileBg3 = dynamic(light: 0x059669, dark: 0x059669)
    static let siteTileFg3 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let siteTileBg4 = dynamic(light: 0xD97706, dark: 0xD97706)
    static let siteTileFg4 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let siteTileBg5 = dynamic(light: 0x7C3AED, dark: 0x7C3AED)
    static let siteTileFg5 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
    static let siteTileBg6 = dynamic(light: 0x0891B2, dark: 0x0891B2)
    static let siteTileFg6 = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)

    static let siteTileColors: [Color] = [
        siteTileBg1,
        siteTileBg2,
        siteTileBg3,
        siteTileBg4,
        siteTileBg5,
        siteTileBg6
    ]

    static let siteTileForegroundColors: [Color] = [
        siteTileFg1,
        siteTileFg2,
        siteTileFg3,
        siteTileFg4,
        siteTileFg5,
        siteTileFg6
    ]

    private static func dynamic(light: UInt32, dark: UInt32) -> Color {
        Color(UIColor { traits in
            UIColor(rgb: traits.userInterfaceStyle == .dark ? dark : light)
        })
    }

    private static func dynamicARGB(light: UInt32, dark: UInt32) -> Color {
        Color(UIColor { traits in
            UIColor(argb: traits.userInterfaceStyle == .dark ? dark : light)
        })
    }
}

private extension UIColor {
    convenience init(rgb: UInt32) {
        self.init(
            red: CGFloat((rgb >> 16) & 0xFF) / 255,
            green: CGFloat((rgb >> 8) & 0xFF) / 255,
            blue: CGFloat(rgb & 0xFF) / 255,
            alpha: 1
        )
    }

    convenience init(argb: UInt32) {
        self.init(
            red: CGFloat((argb >> 16) & 0xFF) / 255,
            green: CGFloat((argb >> 8) & 0xFF) / 255,
            blue: CGFloat(argb & 0xFF) / 255,
            alpha: CGFloat((argb >> 24) & 0xFF) / 255
        )
    }
}
