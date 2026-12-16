import SwiftUI

struct BlockPanelSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var showsSiteControl = false
    @State private var showsBlockEvents = false

    var body: some View {
        NavigationStack {
            HarmonySheetScaffold(
                title: "内容拦截",
                showsHandle: true,
                showsBottomDivider: false,
                closeAccessibilityIdentifier: "block-panel-done",
                closeAccessibilityLabel: "完成",
                onClose: { dismiss() }
            ) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        HStack(spacing: 8) {
                            Image(systemName: "checkmark.shield.fill")
                                .font(.system(size: 16, weight: .medium))
                                .foregroundStyle(DesignTokens.accent)
                            Text("\(displayHost) · 本页可观察清理")
                                .font(.system(size: 13.5))
                                .foregroundStyle(DesignTokens.textSecondary)
                                .lineLimit(1)
                        }
                        .padding(.top, 8)

                        Text("\(pageStats.total)")
                            .font(.system(size: 54, weight: .medium))
                            .monospacedDigit()
                            .foregroundStyle(DesignTokens.textPrimary)
                            .padding(.top, 8)

                        Text("全局累计可观察清理 \(cumulativeStats.total) 次")
                            .font(.system(size: 13))
                            .monospacedDigit()
                            .foregroundStyle(DesignTokens.textSecondary)
                            .padding(.top, 2)

                        VStack(spacing: 14) {
                            statRow("广告元素", value: pageStats.ads)
                            statRow("跟踪器", value: pageStats.trackers)
                            statRow("恶意内容", value: pageStats.malicious)
                            statRow("弹窗", value: pageStats.popups)
                            statRow("Cookie 横幅", value: pageStats.cookieBanners)
                        }
                        .padding(.top, 22)
                        .padding(.bottom, 22)

                        HarmonySectionCard {
                            Toggle("启用本站拦截", isOn: siteBlockingBinding)
                                .toggleStyle(.harmony)

                            HarmonyRowDivider()

                            HarmonyDisclosureRow(title: "详细控制") {
                                showsSiteControl = true
                            }

                            HarmonyRowDivider()

                            statSummaryRow("本站累计可观察清理", value: siteStats.total)

                            HarmonyRowDivider()

                            statSummaryRow("全局累计可观察清理", value: cumulativeStats.total)
                                .accessibilityIdentifier("block-cumulative-total")

                            HarmonyRowDivider()

                            HarmonyDisclosureRow(title: "清理事件", value: "\(events.count)") {
                                showsBlockEvents = true
                            }
                            .accessibilityIdentifier("block-events")

                            HarmonyRowDivider()

                            HarmonyDisclosureRow(title: "报告页面问题") {
                                dismissThen {
                                    session.reportPageIssue()
                                }
                            }
                            .accessibilityIdentifier("block-report-issue")

                            HarmonyRowDivider()

                            HarmonyDisclosureRow(title: "全局拦截设置") {
                                dismissThen {
                                    session.openSettings(.blocking)
                                }
                            }
                            .accessibilityIdentifier("block-global-settings")
                        }

                        HarmonySectionFooter("这里仅统计 WebKit 页面脚本实际清理到的元素，不包含原生网络规则在请求层拦截的数量。")
                    }
                    .padding(.horizontal, 20)
                    .padding(.bottom, 32)
                }
            }
            .navigationDestination(isPresented: $showsSiteControl) {
                SiteControlSheet()
                    .environmentObject(session)
            }
            .navigationDestination(isPresented: $showsBlockEvents) {
                BlockEventSheet(events: events)
            }
        }
        .accessibilityIdentifier("block-panel-sheet")
    }

    private var displayHost: String {
        let host = URLPolicy.displayHost(session.activeTab?.url ?? "")
        return host.isEmpty ? "当前页面" : host
    }

    private var pageStats: BlockStats { session.observedStatsForActiveTab() }
    private var siteStats: BlockStats { session.observedStatsForCurrentSite() }
    private var cumulativeStats: BlockStats { session.observedCumulativeStats() }
    private var events: [BlockEvent] { session.observedEventsForActiveTab() }

    private var siteBlockingBinding: Binding<Bool> {
        Binding(
            get: { !session.isCurrentHostAllowed() },
            set: { enabled in
                if enabled == session.isCurrentHostAllowed() {
                    session.toggleCurrentHostAllowed()
                }
            }
        )
    }

    private func statRow(_ title: String, value: Int) -> some View {
        let ratio = Self.barRatio(value: value, in: pageStats)
        return HStack(spacing: 12) {
            Text(title)
                .font(.system(size: 13))
                .foregroundStyle(DesignTokens.textSecondary)
                .frame(width: 80, alignment: .leading)
                .lineLimit(1)
                .minimumScaleFactor(0.85)

            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(DesignTokens.barTrack)
                    if ratio > 0 {
                        Capsule()
                            .fill(DesignTokens.barFill)
                            .frame(width: max(8, proxy.size.width * CGFloat(ratio)))
                    }
                }
            }
            .frame(height: 8)

            Text("\(value)")
                .font(.system(size: 13, weight: .medium))
                .monospacedDigit()
                .foregroundStyle(DesignTokens.textPrimary)
                .frame(minWidth: 32, alignment: .trailing)
        }
    }

    private func statSummaryRow(_ title: String, value: Int) -> some View {
        HStack(spacing: 12) {
            Text(title)
                .font(.system(size: 15))
                .foregroundStyle(DesignTokens.textPrimary)
            Spacer()
            Text("\(value)")
                .font(.system(size: 13.5))
                .monospacedDigit()
                .foregroundStyle(DesignTokens.textSecondary)
        }
        .frame(minHeight: 54)
    }

    static func barRatio(value: Int, in stats: BlockStats) -> Double {
        let peak = max(stats.ads, stats.trackers, stats.malicious, stats.popups, stats.cookieBanners)
        guard peak > 0, value > 0 else { return 0 }
        return min(1, Double(value) / Double(peak))
    }

    private func dismissThen(_ action: @escaping () -> Void) {
        dismiss()
        DispatchQueue.main.async(execute: action)
    }
}
