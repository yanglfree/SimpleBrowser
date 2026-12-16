import SwiftUI

struct HomePageSettingsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @EnvironmentObject private var session: BrowserSession
    let onOpenBackgroundPicker: () -> Void
    let onOpenSettings: (SettingsSection?) -> Void

    private var usesDarkGlass: Bool {
        session.settings.homeBackgroundEnabled
    }

    private var sheetBackground: Color {
        usesDarkGlass ? DesignTokens.homeMenuBackground : DesignTokens.pageBackground
    }

    private var cardBackground: Color {
        usesDarkGlass ? DesignTokens.homePanelSubtle : DesignTokens.surfacePanel
    }

    private var cardBorder: Color {
        usesDarkGlass ? DesignTokens.homeControlBorder : DesignTokens.border
    }

    private var dividerColor: Color {
        usesDarkGlass ? DesignTokens.homePanelDivider : DesignTokens.border
    }

    private var primaryText: Color {
        usesDarkGlass ? DesignTokens.homeTextPrimary : DesignTokens.textPrimary
    }

    private var secondaryText: Color {
        usesDarkGlass ? DesignTokens.homeTextSecondary : DesignTokens.textSecondary
    }

    private var controlBackground: Color {
        usesDarkGlass ? DesignTokens.homePanelSubtle : DesignTokens.surfaceSubtle
    }

    var body: some View {
        VStack(spacing: 0) {
            Capsule()
                .fill(usesDarkGlass ? DesignTokens.homePanelBorder : DesignTokens.handle)
                .frame(width: 36, height: 4)
                .padding(.top, 10)
                .padding(.bottom, 6)
                .accessibilityHidden(true)

            HStack(spacing: 12) {
                Text("页面设置")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(primaryText)
                Spacer()
                Button {
                    dismiss()
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(secondaryText)
                        .frame(width: 34, height: 34)
                        .background(controlBackground, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("完成")
            }
            .padding(.horizontal, 20)
            .padding(.top, 6)
            .padding(.bottom, 14)

            ScrollView {
                VStack(spacing: 12) {
                    VStack(spacing: 0) {
                        Toggle("显示快捷站点", isOn: quickSitesEnabledBinding)
                            .toggleStyle(.harmony(labelColor: primaryText, minHeight: 50))
                            .accessibilityIdentifier("home-settings-quick-sites")

                        HarmonyRowDivider(color: dividerColor)

                        Toggle("显示首页背景", isOn: homeBackgroundEnabledBinding)
                            .toggleStyle(.harmony(labelColor: primaryText, minHeight: 50))
                            .accessibilityIdentifier("home-settings-background-enabled")

                        HarmonyRowDivider(color: dividerColor)

                        HarmonyCountStepperRow(
                            title: "快捷站点数量",
                            value: quickSiteLimitBinding,
                            range: 4...8,
                            step: 2,
                            style: .chevrons,
                            foregroundColor: primaryText,
                            buttonBackground: controlBackground,
                            minHeight: 50
                        )
                        .disabled(!session.settings.quickSitesEnabled)
                        .opacity(session.settings.quickSitesEnabled ? 1 : 0.45)
                        .accessibilityIdentifier("home-settings-quick-site-limit")

                        HarmonyRowDivider(color: dividerColor)

                        HarmonyDisclosureRow(
                            title: "选择首页背景",
                            value: backgroundLabel,
                            titleColor: primaryText,
                            valueColor: secondaryText,
                            minHeight: 50
                        ) {
                            route(to: onOpenBackgroundPicker)
                        }
                        .accessibilityIdentifier("home-settings-background-picker")
                    }
                    .padding(.horizontal, 16)
                    .background(cardBackground, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .stroke(cardBorder, lineWidth: 1)
                    )

                    HarmonyDisclosureRow(
                        title: "页面主题",
                        value: session.settings.appearance.label,
                        titleColor: primaryText,
                        valueColor: secondaryText,
                        minHeight: 52
                    ) {
                        route { onOpenSettings(.appearance) }
                    }
                    .padding(.horizontal, 16)
                    .background(cardBackground, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .stroke(cardBorder, lineWidth: 1)
                    )
                    .accessibilityIdentifier("home-settings-appearance")

                    Button {
                        route { onOpenSettings(nil) }
                    } label: {
                        Text("更多设置")
                            .font(.system(size: 14.5, weight: .medium))
                            .foregroundStyle(primaryText)
                            .frame(maxWidth: .infinity)
                            .frame(height: 44)
                            .background(
                                Color.clear,
                                in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .stroke(usesDarkGlass ? DesignTokens.homePanelBorder : DesignTokens.border, lineWidth: 1)
                            )
                            .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("home-settings-more")
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 24)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(sheetBackground.ignoresSafeArea())
        .presentationBackground(sheetBackground)
        .accessibilityIdentifier("home-page-settings")
    }

    private var backgroundLabel: String {
        session.settings.homeBackgroundEnabled
            ? session.settings.homeBackgroundStyle.label
            : "关闭"
    }

    private var quickSitesEnabledBinding: Binding<Bool> {
        Binding(
            get: { session.settings.quickSitesEnabled },
            set: { session.setQuickSitesEnabled($0) }
        )
    }

    private var quickSiteLimitBinding: Binding<Int> {
        Binding(
            get: { session.settings.quickSiteLimit },
            set: { session.setQuickSiteLimit($0) }
        )
    }

    private var homeBackgroundEnabledBinding: Binding<Bool> {
        Binding(
            get: { session.settings.homeBackgroundEnabled },
            set: { session.setHomeBackgroundEnabled($0) }
        )
    }

    private func route(to action: @escaping () -> Void) {
        dismiss()
        DispatchQueue.main.async(execute: action)
    }
}
