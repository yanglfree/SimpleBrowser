import SwiftUI
import UIKit

struct AboutSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var showsCopiedConfirmation = false

    let versionLabel: String

    var body: some View {
        HarmonySheetScaffold(
            title: "关于卓阅",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "about-done",
            closeAccessibilityLabel: "完成",
            onClose: { dismiss() }
        ) {
            ScrollView {
                VStack(spacing: 0) {
                    HarmonySectionCard(verticalPadding: 18) {
                        VStack(spacing: 8) {
                            Image(systemName: "book.pages.fill")
                                .font(.system(size: 40, weight: .medium))
                                .foregroundStyle(DesignTokens.accent)
                                .accessibilityHidden(true)
                            Text("卓阅")
                                .font(.system(size: 22, weight: .semibold))
                                .foregroundStyle(DesignTokens.textPrimary)
                            Text(versionLabel)
                                .font(.system(size: 14))
                                .monospacedDigit()
                                .foregroundStyle(DesignTokens.textSecondary)
                            Text(AppInformation.tagline)
                                .font(.system(size: 13.5))
                                .foregroundStyle(DesignTokens.textSecondary)
                                .multilineTextAlignment(.center)
                        }
                        .frame(maxWidth: .infinity)
                    }
                    .padding(.top, 18)

                    HarmonyGroupLabel("法律与支持")
                    HarmonySectionCard {
                        externalLinkRow("用户协议", destination: AppInformation.termsURL)
                        HarmonyRowDivider()
                        externalLinkRow("隐私政策", destination: AppInformation.privacyURL)
                        HarmonyRowDivider()
                        externalLinkRow("联系支持", destination: AppInformation.supportURL)
                    }

                    HarmonyGroupLabel("备案信息")
                    HarmonySectionCard {
                        Button {
                            UIPasteboard.general.string = AppInformation.filingNumber
                            showsCopiedConfirmation = true
                        } label: {
                            HStack(spacing: 12) {
                                Text("备案号")
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                Spacer()
                                Text(AppInformation.filingNumber)
                                    .font(.system(size: 13.5))
                                    .foregroundStyle(DesignTokens.textSecondary)
                                Image(systemName: "doc.on.doc")
                                    .font(.system(size: 12, weight: .medium))
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .frame(minHeight: 54)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityHint("双击复制备案号")
                        .accessibilityIdentifier("about-copy-filing-number")
                    }
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 32)
            }
        }
        .alert("已复制备案号", isPresented: $showsCopiedConfirmation) {
            Button("好", role: .cancel) {}
        }
        .presentationDetents([.medium, .large])
        .accessibilityIdentifier("about-sheet")
    }

    private func externalLinkRow(_ title: String, destination: URL) -> some View {
        Link(destination: destination) {
            HStack(spacing: 12) {
                Text(title)
                    .font(.system(size: 15))
                    .foregroundStyle(DesignTokens.textPrimary)
                Spacer()
                Image(systemName: "arrow.up.right")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            .frame(minHeight: 54)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}
