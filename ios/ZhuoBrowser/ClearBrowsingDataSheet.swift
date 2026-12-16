import SwiftUI

struct ClearBrowsingDataSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var selection = BrowsingDataSelection()

    var body: some View {
        HarmonySheetScaffold(
            title: "清除浏览数据",
            subtitle: "选择需要清除的本地浏览数据",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "clear-data-close",
            closeAccessibilityLabel: "关闭",
            onClose: { dismiss() }
        ) {
            ScrollView {
                VStack(spacing: 0) {
                    HarmonyGroupLabel("要清除的内容", topPadding: 16)
                    HarmonySectionCard {
                        Toggle("浏览历史", isOn: $selection.history)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("clear-data-history")
                        HarmonyRowDivider()
                        Toggle("Cookie 与网站存储", isOn: $selection.cookies)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("clear-data-cookies")
                        HarmonyRowDivider()
                        Toggle("网页缓存", isOn: $selection.cache)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("clear-data-cache")
                        HarmonyRowDivider()
                        Toggle("站点权限与拦截例外", isOn: $selection.permissions)
                            .toggleStyle(.harmony)
                            .accessibilityIdentifier("clear-data-permissions")
                    }

                    HarmonyGroupLabel("时间范围", topPadding: 18)
                    HarmonySectionCard {
                        HarmonyMenuRow(
                            title: "历史时间范围",
                            value: selection.range.label
                        ) {
                            ForEach(BrowsingDataRange.allCases) { range in
                                Button {
                                    selection.range = range
                                } label: {
                                    if selection.range == range {
                                        Label(range.label, systemImage: "checkmark")
                                    } else {
                                        Text(range.label)
                                    }
                                }
                            }
                        }
                        .accessibilityIdentifier("clear-data-range")
                    }

                    HarmonySectionFooter("时间范围仅应用于浏览历史；Cookie、网站存储、缓存和站点权限会全部清除。书签、下载与离线文章不会受影响。")

                    HStack(spacing: 12) {
                        HarmonySecondaryButton(
                            title: "取消",
                            role: .standard,
                            height: 48,
                            cornerRadius: 14
                        ) {
                            dismiss()
                        }

                        HarmonyPrimaryButton(
                            title: "清除",
                            isDisabled: !selection.hasSelection,
                            height: 48,
                            cornerRadius: 14
                        ) {
                            session.clearBrowsingData(selection)
                            dismiss()
                        }
                        .accessibilityIdentifier("clear-data-confirm")
                    }
                    .padding(.top, 22)
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 32)
            }
        }
        .presentationDetents([.large])
        .accessibilityIdentifier("clear-data-sheet")
    }
}
