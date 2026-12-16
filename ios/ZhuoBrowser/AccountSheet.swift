import SwiftUI

private enum IosAuthMode: String, CaseIterable, Identifiable {
    case otp = "邮箱验证码"
    case password = "密码"
    var id: String { rawValue }
}

struct AccountSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @ObservedObject private var account = AccountService.shared

    @State private var authMode: IosAuthMode = .otp
    @State private var isRegisterMode = false
    @State private var email = ""
    @State private var otpCode = ""
    @State private var otpSent = false
    @State private var otpCooldown = 0
    @State private var password = ""
    @State private var displayName = ""
    @State private var isSubmitting = false
    @State private var showsDeleteAlert = false

    var body: some View {
        HarmonySheetScaffold(
            title: account.isLoggedIn ? "账号中心" : "登录与多端同步",
            showsBackArrow: true,
            closeAccessibilityIdentifier: "account-back-button",
            closeAccessibilityLabel: "关闭",
            onClose: { dismiss() }
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    if account.isLoggedIn {
                        loggedInBody
                    } else {
                        loginBody
                    }
                }
                .padding(.horizontal, 20)
                .padding(.top, 4)
                .padding(.bottom, 32)
            }
        }
        .alert("确定永久注销并删除此账号？", isPresented: $showsDeleteAlert) {
            Button("永久删除", role: .destructive) {
                Task {
                    let ok = await account.deleteAccount()
                    if ok { dismiss() }
                }
            }
            Button("取消", role: .cancel) {}
        } message: {
            Text("此操作将永久删除云端账号、同步书签、离线文章同步副本和头像，且无法恢复。本机浏览数据不会被清空。")
        }
    }

    @ViewBuilder
    private var loggedInBody: some View {
        HarmonySectionCard(cornerRadius: 16, horizontalPadding: 18, verticalPadding: 18) {
            VStack(alignment: .leading, spacing: 6) {
                Text(account.currentUser?.displayName ?? "卓阅用户")
                    .font(.system(size: 20, weight: .medium))
                    .foregroundStyle(DesignTokens.textPrimary)
                if let email = account.currentUser?.email, !email.isEmpty {
                    Text(email)
                        .font(.system(size: 14))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
                if session.pro.isPro || account.cloudProEntitlement?.active == true {
                    Label("卓阅 Pro 跨端权益已激活", systemImage: "crown.fill")
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.top, 2)
                }
            }
        }

        HarmonyGroupLabel("云端同步", topPadding: 4)
        HarmonySectionCard(cornerRadius: 16, horizontalPadding: 18, verticalPadding: 0) {
            HStack {
                Text("上次同步")
                    .font(.system(size: 15))
                    .foregroundStyle(DesignTokens.textPrimary)
                Spacer()
                if let last = account.lastSyncTime {
                    Text(last, style: .time)
                        .font(.system(size: 13.5))
                        .foregroundStyle(DesignTokens.textSecondary)
                } else {
                    Text("尚未同步")
                        .font(.system(size: 13.5))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
            }
            .frame(minHeight: 50)

            if let err = account.syncErrorMessage, !err.isEmpty {
                HarmonyRowDivider()
                Text(err)
                    .font(.system(size: 13))
                    .foregroundStyle(DesignTokens.danger)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.vertical, 10)
            }
        }

        HarmonyPrimaryButton(
            title: account.isSyncing ? "正在同步..." : "立即同步",
            isLoading: account.isSyncing,
            isDisabled: account.isSyncing,
            height: 48,
            cornerRadius: 14
        ) {
            Task { await CloudSyncService.shared.sync(session: session) }
        }
        .accessibilityIdentifier("account-sync-now-button")

        if !account.remoteDeviceTabs.isEmpty {
            HarmonyGroupLabel("其他设备打开的标签页", topPadding: 4)
            HarmonySectionCard(cornerRadius: 16, horizontalPadding: 18, verticalPadding: 10) {
                ForEach(Array(account.remoteDeviceTabs.enumerated()), id: \.element.id) { deviceIndex, device in
                    let visibleTabs = Array(device.tabs.prefix(5))
                    ForEach(Array(visibleTabs.enumerated()), id: \.element.id) { tabIndex, tab in
                        Button {
                            _ = session.createTab(isPrivate: false)
                            session.openInActiveTab(tab.url)
                            dismiss()
                        } label: {
                            HStack(spacing: 10) {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(tab.title)
                                        .font(.system(size: 14.5))
                                        .foregroundStyle(DesignTokens.textPrimary)
                                        .lineLimit(1)
                                    Text("\(device.deviceName) · \(URLPolicy.displayHost(tab.url))")
                                        .font(.system(size: 12))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                        .lineLimit(1)
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)

                                Image(systemName: "chevron.right")
                                    .font(.system(size: 12, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .padding(.vertical, 10)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)

                        let isLastItem = deviceIndex == account.remoteDeviceTabs.count - 1
                            && tabIndex == visibleTabs.count - 1
                        if !isLastItem {
                            HarmonyRowDivider()
                        }
                    }
                }
            }
        }

        if !account.linkedIdentities.isEmpty {
            HarmonyGroupLabel("已关联登录方式", topPadding: 4)
            HarmonySectionCard(cornerRadius: 16, horizontalPadding: 18, verticalPadding: 0) {
                ForEach(Array(account.linkedIdentities.enumerated()), id: \.element.id) { index, identity in
                    HStack {
                        Text(identity.displayLabel)
                            .font(.system(size: 15))
                            .foregroundStyle(DesignTokens.textPrimary)
                        Spacer()
                        if let email = identity.email, !email.isEmpty {
                            Text(email)
                                .font(.system(size: 12.5))
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                    .frame(minHeight: 48)

                    if index < account.linkedIdentities.count - 1 {
                        HarmonyRowDivider()
                    }
                }
            }
        }

        VStack(spacing: 10) {
            HarmonySecondaryButton(
                title: "退出登录",
                role: .standard,
                height: 46,
                cornerRadius: 14
            ) {
                account.logout()
            }
            .accessibilityIdentifier("account-logout-button")

            HarmonySecondaryButton(
                title: "永久注销并删除账号",
                role: .destructive,
                height: 46,
                cornerRadius: 14
            ) {
                showsDeleteAlert = true
            }
            .accessibilityIdentifier("account-delete-button")
        }
        .padding(.top, 4)
    }

    @ViewBuilder
    private var loginBody: some View {
        HarmonySegmentedControl(
            selection: $authMode,
            options: IosAuthMode.allCases.map {
                HarmonySegmentedOption(value: $0, title: $0.rawValue)
            },
            style: .standard,
            height: 44
        )
        .onChange(of: authMode) { _, _ in
            account.errorMessage = nil
        }

        TextField("邮箱地址", text: $email)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .keyboardType(.emailAddress)
            .harmonyInputField(height: 46, cornerRadius: 12)
            .accessibilityIdentifier("account-email-input")

        if authMode == .otp {
            HStack(spacing: 10) {
                TextField("6 位验证码", text: $otpCode)
                    .keyboardType(.numberPad)
                    .harmonyInputField(height: 46, cornerRadius: 12)
                    .accessibilityIdentifier("account-otp-input")

                let otpDisabled = isSubmitting || otpCooldown > 0
                    || email.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                Button {
                    sendOtp()
                } label: {
                    Text(otpCooldown > 0 ? "\(otpCooldown)s" : (otpSent ? "重发" : "获取验证码"))
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(otpDisabled ? DesignTokens.textSecondary : DesignTokens.accent)
                        .padding(.horizontal, 14)
                        .frame(height: 46)
                        .background(
                            DesignTokens.surfacePanel,
                            in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .stroke(DesignTokens.border, lineWidth: 1)
                        )
                }
                .buttonStyle(.plain)
                .disabled(otpDisabled)
                .opacity(otpDisabled ? 0.55 : 1)
                .accessibilityIdentifier("account-send-otp-button")
            }
        } else {
            if isRegisterMode {
                TextField("昵称", text: $displayName)
                    .harmonyInputField(height: 46, cornerRadius: 12)
            }
            SecureField("密码 (至少 6 位)", text: $password)
                .harmonyInputField(height: 46, cornerRadius: 12)
                .accessibilityIdentifier("account-password-input")
        }

        if let err = account.errorMessage, !err.isEmpty {
            Text(err)
                .font(.system(size: 13))
                .foregroundStyle(DesignTokens.danger)
        }

        HarmonyPrimaryButton(
            title: authMode == .otp ? "验证码登录 / 注册" : (isRegisterMode ? "注册并登录" : "登录"),
            isLoading: isSubmitting,
            isDisabled: !canSubmit,
            height: 48,
            cornerRadius: 14
        ) {
            submitAuth()
        }
        .accessibilityIdentifier("account-submit-button")

        if authMode == .password {
            Button {
                isRegisterMode.toggle()
                account.errorMessage = nil
            } label: {
                Text(isRegisterMode ? "已有账号？切换登录" : "没有账号？注册新账号")
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundStyle(DesignTokens.accent)
                    .frame(maxWidth: .infinity, minHeight: 36)
            }
            .buttonStyle(.plain)
        }

        HarmonyGroupLabel("快捷登录", topPadding: 6)

        VStack(spacing: 10) {
            Button {
                isSubmitting = true
                Task {
                    let ok = await account.signInWithApple()
                    isSubmitting = false
                    if ok { await CloudSyncService.shared.sync(session: session) }
                }
            } label: {
                HStack(spacing: 8) {
                    Image(systemName: "apple.logo")
                        .font(.system(size: 16, weight: .medium))
                    Text("通过 Apple 登录")
                        .font(.system(size: 15, weight: .medium))
                }
                .foregroundStyle(DesignTokens.textPrimary)
                .frame(maxWidth: .infinity)
                .frame(height: 46)
                .background(
                    DesignTokens.surfacePanel,
                    in: RoundedRectangle(cornerRadius: 14, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .stroke(DesignTokens.border, lineWidth: 1)
                )
                .contentShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
            }
            .buttonStyle(.plain)
            .disabled(isSubmitting)
            .opacity(isSubmitting ? 0.55 : 1)
            .accessibilityIdentifier("account-apple-button")

            if RegionAuthPolicy.isGoogleSignInAvailable() {
                Button {
                    isSubmitting = true
                    Task {
                        let ok = await account.signInWithGoogle()
                        isSubmitting = false
                        if ok { await CloudSyncService.shared.sync(session: session) }
                    }
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "globe")
                            .font(.system(size: 15, weight: .medium))
                        Text("通过 Google 登录")
                            .font(.system(size: 15, weight: .medium))
                    }
                    .foregroundStyle(DesignTokens.textPrimary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 46)
                    .background(
                        DesignTokens.surfacePanel,
                        in: RoundedRectangle(cornerRadius: 14, style: .continuous)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .stroke(DesignTokens.border, lineWidth: 1)
                    )
                    .contentShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(isSubmitting)
                .opacity(isSubmitting ? 0.55 : 1)
                .accessibilityIdentifier("account-google-button")
            }
        }
    }

    private var canSubmit: Bool {
        guard !isSubmitting else { return false }
        let hasEmail = !email.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        if authMode == .otp {
            return hasEmail && otpCode.trimmingCharacters(in: .whitespacesAndNewlines).count == 6
        }
        return hasEmail && !password.isEmpty
    }

    private func sendOtp() {
        isSubmitting = true
        Task {
            let ok = await account.sendEmailOTP(email: email)
            isSubmitting = false
            if ok {
                otpSent = true
                otpCooldown = 60
                Task {
                    while otpCooldown > 0 {
                        try? await Task.sleep(nanoseconds: 1_000_000_000)
                        if otpCooldown > 0 { otpCooldown -= 1 }
                    }
                }
            }
        }
    }

    private func submitAuth() {
        guard canSubmit else { return }
        isSubmitting = true
        Task {
            let ok: Bool
            if authMode == .otp {
                ok = await account.verifyEmailOTP(email: email, code: otpCode, displayName: displayName)
            } else if isRegisterMode {
                ok = await account.register(email: email, password: password, displayName: displayName)
            } else {
                ok = await account.login(email: email, password: password)
            }
            isSubmitting = false
            if ok {
                await CloudSyncService.shared.sync(session: session)
            }
        }
    }
}
