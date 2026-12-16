import SwiftUI

struct PageDisplaySettingsSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss

    private var url: String {
        session.activeTab?.url ?? ""
    }

    private var host: String {
        WebAppearancePolicy.host(for: url)
    }

    var body: some View {
        HarmonySheetScaffold(
            title: host.isEmpty ? "网页显示" : host,
            subtitle: host.isEmpty ? nil : "网页显示与缩放",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "page-display-done",
            closeAccessibilityLabel: "完成",
            onClose: { dismiss() }
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    HarmonyGroupLabel("仅本次", topPadding: 16)
                    HStack(spacing: 8) {
                        onceButton("移动版") {
                            session.applyUserAgentOnce(.mobile)
                            dismiss()
                        }
                        onceButton("桌面版") {
                            session.applyUserAgentOnce(.desktop)
                            dismiss()
                        }
                    }
                    .accessibilityIdentifier("page-display-ua-once")

                    HarmonyGroupLabel("始终用于此网站", topPadding: 18)
                    preferenceRow(
                        selection: siteUserAgentBinding,
                        identifier: "page-display-site-ua"
                    )

                    HarmonySectionCard {
                        HarmonyMenuRow(
                            title: "页面缩放",
                            value: "\(siteZoomBinding.wrappedValue)%"
                        ) {
                            ForEach(WebAppearancePolicy.supportedZoomPercents, id: \.self) { percent in
                                Button {
                                    siteZoomBinding.wrappedValue = percent
                                } label: {
                                    if siteZoomBinding.wrappedValue == percent {
                                        Label("\(percent)%", systemImage: "checkmark")
                                    } else {
                                        Text("\(percent)%")
                                    }
                                }
                            }
                        }
                        .accessibilityIdentifier("page-display-zoom")

                        HarmonyRowDivider()

                        Toggle("此网站不使用网页深色模式", isOn: darkModeExclusionBinding)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("page-display-dark-exclusion")
                    }
                    .padding(.top, 12)

                    HarmonyGroupLabel("所有网站默认版本", topPadding: 18)
                    preferenceRow(
                        selection: globalUserAgentBinding,
                        identifier: "page-display-global-ua"
                    )

                    HarmonySecondaryButton(
                        title: "重置网站版本设置",
                        role: .outline,
                        height: 46,
                        cornerRadius: 12
                    ) {
                        session.resetUserAgentPreferences()
                    }
                    .padding(.top, 18)
                    .accessibilityIdentifier("page-display-reset-ua")
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 32)
            }
        }
        .accessibilityIdentifier("page-display-sheet")
    }

    private func onceButton(_ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 14, weight: .medium))
                .foregroundStyle(DesignTokens.textPrimary)
                .frame(maxWidth: .infinity)
                .frame(height: 42)
                .background(
                    DesignTokens.surfaceSubtle,
                    in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(DesignTokens.border, lineWidth: 1)
                )
                .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
    }

    private func preferenceRow(
        selection: Binding<UserAgentPreference>,
        identifier: String
    ) -> some View {
        HStack(spacing: 8) {
            ForEach(UserAgentPreference.allCases) { preference in
                let isSelected = selection.wrappedValue == preference
                Button {
                    selection.wrappedValue = preference
                } label: {
                    Text(preference.label)
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(isSelected ? DesignTokens.accentForeground : DesignTokens.textPrimary)
                        .frame(maxWidth: .infinity)
                        .frame(height: 42)
                        .background(
                            isSelected ? DesignTokens.accentFill : DesignTokens.surfaceSubtle,
                            in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                        )
                        .overlay {
                            if !isSelected {
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .stroke(DesignTokens.border, lineWidth: 1)
                            }
                        }
                        .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .buttonStyle(.plain)
            }
        }
        .accessibilityIdentifier(identifier)
    }

    private var siteUserAgentBinding: Binding<UserAgentPreference> {
        Binding(
            get: { session.siteUserAgentPreference(for: url) },
            set: { session.setSiteUserAgentPreference($0) }
        )
    }

    private var globalUserAgentBinding: Binding<UserAgentPreference> {
        Binding(
            get: { session.settings.defaultUserAgentPreference },
            set: { session.setDefaultUserAgentPreference($0) }
        )
    }

    private var siteZoomBinding: Binding<Int> {
        Binding(
            get: { session.zoomPercent(for: url) },
            set: { session.setCurrentSiteZoom($0) }
        )
    }

    private var darkModeExclusionBinding: Binding<Bool> {
        Binding(
            get: { session.isWebDarkModeExcluded(for: url) },
            set: { session.setCurrentSiteDarkModeExcluded($0) }
        )
    }
}
