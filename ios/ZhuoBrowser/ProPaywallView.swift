import SwiftUI

struct ProPaywallView: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var selection = ProPaywallSelection(products: [])

    var body: some View {
        VStack(spacing: 0) {
            header
            HarmonyRowDivider()

            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    hero
                    plans
                    purchaseArea
                    benefits
                    legalFooter
                }
                .padding(.horizontal, 20)
                .padding(.top, 18)
                .padding(.bottom, 32)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(DesignTokens.pageBackground.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
        .task {
            await session.pro.fetchProducts()
            selection.updateProducts(session.pro.products)
        }
        .onChange(of: session.pro.products) { _, products in
            selection.updateProducts(products)
        }
        .accessibilityIdentifier("pro-paywall")
    }

    private var header: some View {
        HStack(spacing: 12) {
            ZStack {
                Circle()
                    .fill(DesignTokens.surfacePanel)
                    .frame(width: 42, height: 42)
                    .overlay(
                        Circle()
                            .stroke(DesignTokens.accent, lineWidth: 1.5)
                    )
                Text("Pro")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(DesignTokens.accent)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text("会员中心")
                    .font(.system(size: 20, weight: .bold))
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(1)
                Text("卓阅 Pro")
                    .font(.system(size: 12.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            Button {
                dismiss()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .frame(width: 34, height: 34)
                    .background(
                        DesignTokens.surfaceSubtle,
                        in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                    )
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("关闭")
            .accessibilityIdentifier("pro-close")
        }
        .padding(.horizontal, 20)
        .padding(.top, 16)
        .padding(.bottom, 12)
    }

    @ViewBuilder
    private var hero: some View {
        if session.pro.isPro {
            HarmonySectionCard(cornerRadius: 16, horizontalPadding: 16, verticalPadding: 16) {
                HStack(spacing: 12) {
                    Image(systemName: "crown.fill")
                        .font(.system(size: 22, weight: .semibold))
                        .foregroundStyle(DesignTokens.accent)
                        .frame(width: 40, height: 40)
                        .background(
                            DesignTokens.surfaceSubtle,
                            in: RoundedRectangle(cornerRadius: 12, style: .continuous)
                        )
                    VStack(alignment: .leading, spacing: 3) {
                        Text("Pro 已激活")
                            .font(.system(size: 18, weight: .bold))
                            .foregroundStyle(DesignTokens.textPrimary)
                        Text(activeDetail)
                            .font(.system(size: 13))
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                    Spacer()
                }
            }
        } else {
            VStack(alignment: .leading, spacing: 6) {
                Text("把重要网页真正留在身边")
                    .font(.system(size: 22, weight: .bold))
                    .foregroundStyle(DesignTokens.textPrimary)
                Text("离线文章、批注整理与可迁移导出，一次保存，长期可读。")
                    .font(.system(size: 13.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineSpacing(3)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private var plans: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("选择方案")
                    .font(.system(size: 17, weight: .semibold))
                    .foregroundStyle(DesignTokens.textPrimary)
                Spacer()
                if session.pro.isLoadingProducts {
                    ProgressView()
                        .tint(DesignTokens.accent)
                }
            }

            ForEach(session.pro.products) { product in
                let isSelected = selection.productID == product.id
                Button {
                    selection.select(product.id, products: session.pro.products)
                } label: {
                    HStack(spacing: 12) {
                        ZStack {
                            Circle()
                                .fill(isSelected ? DesignTokens.accentFill : Color.clear)
                                .frame(width: 22, height: 22)
                                .overlay(
                                    Circle()
                                        .stroke(isSelected ? DesignTokens.accentFill : DesignTokens.border, lineWidth: 1.5)
                                )
                            if isSelected {
                                Image(systemName: "checkmark")
                                    .font(.system(size: 11, weight: .bold))
                                    .foregroundStyle(DesignTokens.accentForeground)
                            }
                        }

                        VStack(alignment: .leading, spacing: 3) {
                            HStack(spacing: 6) {
                                Text(product.plan.title)
                                    .font(.system(size: 16, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                if product.plan == .yearly {
                                    Text("推荐")
                                        .font(.system(size: 11, weight: .bold))
                                        .foregroundStyle(DesignTokens.accentForeground)
                                        .padding(.horizontal, 7)
                                        .padding(.vertical, 2)
                                        .background(DesignTokens.accentFill, in: Capsule())
                                }
                            }
                            Text(product.plan.detail)
                                .font(.system(size: 12.5))
                                .foregroundStyle(DesignTokens.textSecondary)
                        }

                        Spacer()

                        Text(product.displayPrice)
                            .font(.system(size: 17, weight: .bold))
                            .monospacedDigit()
                            .foregroundStyle(DesignTokens.textPrimary)
                    }
                    .padding(16)
                    .background(
                        DesignTokens.surfacePanel,
                        in: RoundedRectangle(cornerRadius: 16, style: .continuous)
                    )
                    .overlay {
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .stroke(isSelected ? DesignTokens.accent : DesignTokens.border, lineWidth: isSelected ? 2 : 1)
                    }
                    .contentShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(session.pro.isPurchasing)
                .accessibilityIdentifier("pro-plan-\(product.plan.rawValue)")
            }

            if session.pro.products.isEmpty && !session.pro.isLoadingProducts {
                HarmonySectionCard(cornerRadius: 16, horizontalPadding: 18, verticalPadding: 18) {
                    VStack(spacing: 10) {
                        Text(session.pro.statusMessage ?? "App Store 商品暂不可用。")
                            .font(.system(size: 13))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .multilineTextAlignment(.center)
                            .frame(maxWidth: .infinity)
                        Button {
                            Task { await session.pro.fetchProducts() }
                        } label: {
                            Text("重新加载")
                                .font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(DesignTokens.accent)
                                .padding(.horizontal, 14)
                                .padding(.vertical, 6)
                        }
                        .buttonStyle(.plain)
                        .disabled(session.pro.isPurchasing || session.pro.isLoadingProducts)
                        .accessibilityIdentifier("pro-retry-products")
                    }
                }
            }
        }
    }

    private var purchaseArea: some View {
        VStack(spacing: 12) {
            if !session.pro.isPro {
                HStack(alignment: .top, spacing: 10) {
                    Image(systemName: "info.circle")
                        .font(.system(size: 15, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.top, 1)
                    Text(legalText)
                        .font(.system(size: 12.5))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .lineSpacing(3)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(14)
                .background(
                    DesignTokens.surfacePanel,
                    in: RoundedRectangle(cornerRadius: 14, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .stroke(DesignTokens.border, lineWidth: 1)
                )

                Toggle(isOn: acceptedTermsBinding) {
                    Text("我已阅读并同意会员方案、自动续订说明、用户协议与隐私政策")
                        .font(.system(size: 12.5))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
                .toggleStyle(.harmonyCheckbox(labelColor: DesignTokens.textSecondary))
                .padding(.horizontal, 14)
                .padding(.vertical, 6)
                .background(
                    DesignTokens.surfacePanel,
                    in: RoundedRectangle(cornerRadius: 14, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .stroke(DesignTokens.border, lineWidth: 1)
                )
                .accessibilityIdentifier("pro-terms-toggle")

                HarmonyPrimaryButton(
                    title: session.pro.isPurchasing ? "处理中…" : purchaseButtonTitle,
                    isLoading: session.pro.isPurchasing,
                    isDisabled: !selection.canPurchase || session.pro.isPurchasing,
                    height: 48,
                    cornerRadius: 24
                ) {
                    guard let productID = selection.productID else { return }
                    Task {
                        if await session.pro.purchase(productID: productID) {
                            dismiss()
                        }
                    }
                }
                .accessibilityIdentifier("pro-purchase")
            }

            HStack(spacing: 20) {
                Button {
                    Task { _ = await session.pro.restorePurchases() }
                } label: {
                    Text("恢复购买")
                        .font(.system(size: 13.5, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.vertical, 4)
                }
                .buttonStyle(.plain)
                .disabled(session.pro.isPurchasing)
                .accessibilityIdentifier("pro-restore")

                Button {
                    Task { await session.pro.manageSubscriptions() }
                } label: {
                    Text("管理订阅")
                        .font(.system(size: 13.5, weight: .medium))
                        .foregroundStyle(DesignTokens.accent)
                        .padding(.vertical, 4)
                }
                .buttonStyle(.plain)
                .disabled(session.pro.isPurchasing)
                .accessibilityIdentifier("pro-manage-subscription")
            }

            if let status = session.pro.statusMessage, !status.isEmpty {
                Text(status)
                    .font(.system(size: 12.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .multilineTextAlignment(.center)
                    .accessibilityIdentifier("pro-status")
            }
        }
    }

    private var benefits: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Pro 权益")
                .font(.system(size: 17, weight: .semibold))
                .foregroundStyle(DesignTokens.textPrimary)

            benefit(icon: "arrow.down.doc.fill", title: "离线保存", detail: "正文与页面资源保存在本机，断网仍可阅读")
            benefit(icon: "highlighter", title: "批注整理", detail: "标签、主题、笔记与高亮集中管理")
            benefit(icon: "square.and.arrow.up", title: "开放导出", detail: "随时导出 Markdown 或 HTML，内容可自由迁移")
        }
    }

    private var legalFooter: some View {
        VStack(spacing: 8) {
            HStack(spacing: 16) {
                Link("用户协议", destination: AppInformation.termsURL)
                Link("隐私政策", destination: AppInformation.privacyURL)
                Link("联系支持", destination: AppInformation.supportURL)
            }
            .font(.system(size: 12, weight: .medium))
            .foregroundStyle(DesignTokens.textSecondary)
            .tint(DesignTokens.textSecondary)
        }
        .frame(maxWidth: .infinity)
        .padding(.top, 4)
    }

    private func benefit(icon: String, title: String, detail: String) -> some View {
        HStack(spacing: 12) {
            Image(systemName: icon)
                .font(.system(size: 16, weight: .medium))
                .foregroundStyle(DesignTokens.accent)
                .frame(width: 36, height: 36)
                .background(
                    DesignTokens.surfaceSubtle,
                    in: RoundedRectangle(cornerRadius: 10, style: .continuous)
                )
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(DesignTokens.textPrimary)
                Text(detail)
                    .font(.system(size: 12.5))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            Spacer()
        }
        .padding(14)
        .background(
            DesignTokens.surfacePanel,
            in: RoundedRectangle(cornerRadius: 14, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
                .stroke(DesignTokens.border, lineWidth: 1)
        )
    }

    private var acceptedTermsBinding: Binding<Bool> {
        Binding(
            get: { selection.hasAcceptedTerms },
            set: { selection.setAcceptedTerms($0) }
        )
    }

    private var selectedPlan: ProPlan? {
        session.pro.products.first(where: { $0.id == selection.productID })?.plan
    }

    private var purchaseButtonTitle: String {
        selectedPlan == .lifetime ? "立即购买" : "立即订阅"
    }

    private var legalText: String {
        selectedPlan == .lifetime
            ? "终身会员为一次性购买，可在同一 Apple 账户下恢复。"
            : "订阅将由 Apple 账户确认付款并自动续订，可在系统订阅管理中随时取消。"
    }

    private var activeDetail: String {
        guard let entitlement = session.pro.entitlement else { return "会员权益已生效。" }
        if entitlement.plan == .lifetime { return "终身会员权益已生效。" }
        guard entitlement.expiresAt > 0 else { return "会员权益已生效。" }
        return "有效期至 \(Date(timeIntervalSince1970: entitlement.expiresAt / 1_000).formatted(date: .abbreviated, time: .omitted))"
    }
}
