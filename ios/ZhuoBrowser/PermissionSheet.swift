import SwiftUI

struct PermissionPrompt: Identifiable {
    let id = UUID()
    let origin: String
    let kinds: [SitePermissionKind]
    let persist: Bool
}

struct PermissionSheet: View {
    let prompt: PermissionPrompt
    let onAllow: () -> Void
    let onDeny: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Spacer()
                Capsule()
                    .fill(DesignTokens.handle)
                    .frame(width: 36, height: 4)
                    .accessibilityHidden(true)
                Spacer()
            }
            .padding(.bottom, 12)

            Text("网站权限")
                .font(.system(size: 20, weight: .semibold))
                .foregroundStyle(DesignTokens.textPrimary)

            Text(prompt.origin)
                .font(.system(size: 14))
                .foregroundStyle(DesignTokens.accent)
                .lineLimit(1)
                .padding(.top, 8)

            Text("该网站想使用下列功能。允许后才会向系统申请相应权限。")
                .font(.system(size: 14))
                .foregroundStyle(DesignTokens.textSecondary)
                .lineSpacing(3)
                .padding(.top, 12)

            VStack(alignment: .leading, spacing: 0) {
                ForEach(Array(prompt.kinds.enumerated()), id: \.element) { index, kind in
                    if index > 0 {
                        HarmonyRowDivider()
                    }
                    Text(kind.label)
                        .font(.system(size: 15))
                        .foregroundStyle(DesignTokens.textPrimary)
                        .frame(maxWidth: .infinity, minHeight: 46, alignment: .leading)
                }
            }
            .padding(.top, 12)

            HStack(spacing: 12) {
                HarmonySecondaryButton(
                    title: "拒绝",
                    role: .standard,
                    height: 48,
                    cornerRadius: 16,
                    action: onDeny
                )
                .accessibilityIdentifier("permission-deny")

                HarmonyPrimaryButton(
                    title: "允许",
                    height: 48,
                    cornerRadius: 16,
                    action: onAllow
                )
                .accessibilityIdentifier("permission-allow")
            }
            .padding(.top, 20)
        }
        .padding(.horizontal, 20)
        .padding(.top, 10)
        .padding(.bottom, 24)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(DesignTokens.surfacePanel.ignoresSafeArea())
        .presentationBackground(DesignTokens.surfacePanel)
        .accessibilityIdentifier("permission-sheet")
    }
}
