import SwiftUI

struct FeedbackSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var message = ""
    @State private var contact = ""
    @State private var isSubmitting = false
    @State private var isSubmitted = false
    @State private var errorMessage: String?

    var body: some View {
        HarmonySheetScaffold(
            title: "意见反馈",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "feedback-close",
            closeAccessibilityLabel: "关闭",
            onClose: {
                if !isSubmitting {
                    dismiss()
                }
            }
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    Text("反馈内容")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)

                    ZStack(alignment: .topLeading) {
                        if message.isEmpty {
                            Text("请描述遇到的问题或改进建议")
                                .font(.system(size: 15))
                                .foregroundStyle(DesignTokens.textSecondary)
                                .padding(.horizontal, 14)
                                .padding(.vertical, 14)
                                .allowsHitTesting(false)
                        }

                        TextEditor(text: $message)
                            .font(.system(size: 15))
                            .foregroundStyle(DesignTokens.textPrimary)
                            .tint(DesignTokens.accent)
                            .scrollContentBackground(.hidden)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 8)
                            .frame(minHeight: 130)
                            .disabled(isSubmitting || isSubmitted)
                            .accessibilityIdentifier("feedback-message")
                    }
                    .background(
                        DesignTokens.surfaceSubtle,
                        in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                    )

                    HStack(spacing: 8) {
                        Text("请勿填写密码、验证码或网页正文。")
                            .font(.system(size: 12))
                            .foregroundStyle(DesignTokens.textSecondary)
                        Spacer()
                        Text("\(message.count)/\(FeedbackPolicy.maximumMessageLength)")
                            .font(.system(size: 12))
                            .monospacedDigit()
                            .foregroundStyle(
                                message.count > FeedbackPolicy.maximumMessageLength
                                    ? DesignTokens.danger
                                    : DesignTokens.textSecondary
                            )
                    }

                    Text("联系方式（可选）")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .padding(.top, 4)

                    TextField("邮箱或其他联系方式", text: $contact)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .disabled(isSubmitting || isSubmitted)
                        .harmonyInputField()
                        .accessibilityIdentifier("feedback-contact")

                    if let errorMessage {
                        Text(errorMessage)
                            .font(.system(size: 13))
                            .foregroundStyle(DesignTokens.danger)
                            .accessibilityIdentifier("feedback-error")
                    }

                    HStack(spacing: 12) {
                        HarmonySecondaryButton(
                            title: "取消",
                            role: .standard,
                            isDisabled: isSubmitting || isSubmitted,
                            height: 48,
                            cornerRadius: 14
                        ) {
                            dismiss()
                        }

                        HarmonyPrimaryButton(
                            title: isSubmitting ? "提交中..." : "提交",
                            isLoading: isSubmitting,
                            isDisabled: isSubmitting || isSubmitted,
                            height: 48,
                            cornerRadius: 14
                        ) {
                            Task { await submit() }
                        }
                        .accessibilityIdentifier("feedback-submit")
                    }
                    .padding(.top, 8)
                }
                .padding(20)
            }
            .scrollDismissesKeyboard(.interactively)
            .overlay(alignment: .top) {
                if isSubmitted {
                    HStack(spacing: 8) {
                        Image(systemName: "checkmark.circle.fill")
                            .foregroundStyle(DesignTokens.accent)
                        Text("反馈已提交，感谢您的建议")
                            .font(.system(size: 14, weight: .medium))
                            .foregroundStyle(DesignTokens.textPrimary)
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                    .background(DesignTokens.surfacePanel, in: Capsule())
                    .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
                    .shadow(color: DesignTokens.shadowSoft, radius: 8, y: 2)
                    .padding(.top, 12)
                    .accessibilityIdentifier("feedback-submitted-toast")
                    .transition(.move(edge: .top).combined(with: .opacity))
                }
            }
        }
        .onChange(of: message) { _, _ in
            if errorMessage != nil {
                errorMessage = nil
            }
        }
    }

    @MainActor
    private func submit() async {
        if let validation = FeedbackPolicy.validate(message) {
            errorMessage = FeedbackServiceError.invalidMessage(validation).localizedDescription
            return
        }
        errorMessage = nil
        isSubmitting = true
        defer { isSubmitting = false }

        let shortVersion = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "unknown"
        let build = Int(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "") ?? 0
        do {
            _ = try await FeedbackService().submit(
                message: message,
                contact: contact,
                appVersion: shortVersion,
                build: build
            )
            withAnimation(.easeInOut(duration: 0.2)) {
                isSubmitted = true
            }
            try? await Task.sleep(nanoseconds: 900_000_000)
            dismiss()
        } catch {
            errorMessage = (error as? LocalizedError)?.errorDescription ?? "提交失败，请稍后重试。"
        }
    }
}
