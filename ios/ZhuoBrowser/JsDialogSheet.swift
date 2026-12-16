import SwiftUI

struct JsDialogSheet: View {
    let dialog: PendingJsDialog
    let onFinish: () -> Void

    @State private var inputText = ""
    @FocusState private var isInputFocused: Bool

    var body: some View {
        ZStack {
            DesignTokens.scrim
                .ignoresSafeArea()
                .onTapGesture {
                    dialog.cancel()
                    onFinish()
                }

            VStack(alignment: .leading, spacing: 14) {
                Text("\(dialog.titleHost) 显示")
                    .font(.system(size: 17, weight: .semibold))
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(2)

                if !dialog.message.isEmpty {
                    ScrollView {
                        Text(dialog.message)
                            .font(.system(size: 14))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(maxHeight: 180)
                }

                if dialog.kind == .prompt {
                    TextField("请输入内容", text: $inputText)
                        .textFieldStyle(.plain)
                        .focused($isInputFocused)
                        .harmonyInputField(height: 46, cornerRadius: 12, horizontalPadding: 12)
                        .accessibilityIdentifier("js-dialog-input")
                }

                HStack(spacing: 10) {
                    if dialog.kind != .alert {
                        HarmonySecondaryButton(
                            title: "取消",
                            role: .standard,
                            height: 48,
                            cornerRadius: 16
                        ) {
                            dialog.cancel()
                            onFinish()
                        }
                        .accessibilityIdentifier("js-dialog-cancel")
                    }

                    HarmonyPrimaryButton(
                        title: "确定",
                        height: 48,
                        cornerRadius: 16,
                        action: submit
                    )
                    .accessibilityIdentifier("js-dialog-confirm")
                }
            }
            .padding(20)
            .frame(maxWidth: 360)
            .background(
                DesignTokens.surfacePanel,
                in: RoundedRectangle(cornerRadius: 22, style: .continuous)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .stroke(DesignTokens.border, lineWidth: 1)
            )
            .shadow(color: DesignTokens.shadowSoft, radius: 16, y: 6)
            .padding(.horizontal, 24)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("js-dialog-sheet")
        .onAppear {
            inputText = dialog.defaultText
            if dialog.kind == .prompt {
                isInputFocused = true
            }
        }
    }

    private func submit() {
        switch dialog.kind {
        case .alert:
            dialog.completeAlert()
        case .confirm:
            dialog.completeConfirm(true)
        case .prompt:
            dialog.completePrompt(inputText)
        }
        onFinish()
    }
}
