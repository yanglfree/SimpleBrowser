import SwiftUI

struct SiteControlSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss

    private var host: String {
        URLPolicy.displayHost(session.activeTab?.url ?? "")
    }

    var body: some View {
        HarmonySheetScaffold(
            title: "本站网页控制",
            subtitle: host.isEmpty ? nil : host,
            showsBackArrow: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "site-control-back",
            closeAccessibilityLabel: "返回",
            onClose: { dismiss() }
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    Text("为当前站点单独覆盖全局拦截、阅读与显示策略；选择“跟随全局”时使用设置页中的默认配置。")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .lineSpacing(3)
                        .padding(.horizontal, 4)
                        .padding(.top, 16)
                        .padding(.bottom, 12)

                    HarmonySectionCard {
                        controlMenu("网络规则", keyPath: \.networkBlocking)
                        HarmonyRowDivider()
                        controlMenu("跟踪器清理", keyPath: \.trackerBlocking)
                        HarmonyRowDivider()
                        controlMenu("页面元素清理", keyPath: \.cosmeticCleanup)
                        HarmonyRowDivider()
                        controlMenu("自动阅读模式", keyPath: \.autoReader)
                        HarmonyRowDivider()
                        controlMenu("深色网页", keyPath: \.darkMode)
                        HarmonyRowDivider()
                        controlMenu("桌面版网站", keyPath: \.desktopUserAgent)
                    }

                    HarmonySectionFooter("WebKit 使用合并的网络规则；关闭网络规则或跟踪器清理时，本站的原生规则列表会一并停用。")
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 32)
            }
        }
        .accessibilityIdentifier("site-control-sheet")
    }

    private func controlMenu(
        _ title: String,
        keyPath: WritableKeyPath<SiteControl, SiteControlMode>
    ) -> some View {
        let modeBinding = binding(keyPath)
        let currentMode = modeBinding.wrappedValue
        return HarmonyMenuRow(
            title: title,
            value: currentMode.label,
            valueColor: currentMode == .inherit ? DesignTokens.textSecondary : DesignTokens.accent,
            minHeight: 58
        ) {
            ForEach(SiteControlMode.allCases) { mode in
                Button {
                    modeBinding.wrappedValue = mode
                } label: {
                    if currentMode == mode {
                        Label(mode.label, systemImage: "checkmark")
                    } else {
                        Text(mode.label)
                    }
                }
            }
        }
    }

    private func binding(_ keyPath: WritableKeyPath<SiteControl, SiteControlMode>) -> Binding<SiteControlMode> {
        Binding(
            get: { session.currentSiteControl()[keyPath: keyPath] },
            set: { value in
                var control = session.currentSiteControl()
                control[keyPath: keyPath] = value
                session.setCurrentSiteControl(control)
            }
        )
    }
}
