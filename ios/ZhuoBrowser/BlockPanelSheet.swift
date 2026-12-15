import SwiftUI

struct BlockPanelSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            List {
                Section {
                    HStack(alignment: .firstTextBaseline) {
                        VStack(alignment: .leading, spacing: 4) {
                            Text("本页可观察清理")
                                .font(.headline)
                            Text(URLPolicy.displayHost(session.activeTab?.url ?? ""))
                                .font(.caption)
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                        Spacer()
                        Text("\(pageStats.total)")
                            .font(.system(size: 34, weight: .semibold, design: .rounded))
                            .foregroundStyle(DesignTokens.accent)
                    }
                    statRow("广告元素", value: pageStats.ads, icon: "rectangle.slash")
                    statRow("跟踪器", value: pageStats.trackers, icon: "scope")
                    statRow("恶意内容", value: pageStats.malicious, icon: "exclamationmark.shield")
                    statRow("弹窗", value: pageStats.popups, icon: "macwindow.badge.plus")
                    statRow("Cookie 提示", value: pageStats.cookieBanners, icon: "hand.raised")
                } footer: {
                    Text("这里仅统计 WebKit 页面脚本实际清理到的元素，不包含原生网络规则在请求层拦截的数量。")
                }

                Section("当前站点") {
                    Toggle("启用本站拦截", isOn: siteBlockingBinding)
                    .tint(DesignTokens.accent)
                    NavigationLink("详细控制") {
                        SiteControlSheet()
                            .environmentObject(session)
                    }
                    HStack {
                        Text("本站累计可观察清理")
                        Spacer()
                        Text("\(siteStats.total)")
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                    HStack {
                        Text("全局累计可观察清理")
                        Spacer()
                        Text("\(cumulativeStats.total)")
                            .foregroundStyle(DesignTokens.textSecondary)
                    }
                    .accessibilityIdentifier("block-cumulative-total")
                    NavigationLink {
                        BlockEventSheet(events: events)
                    } label: {
                        HStack {
                            Text("清理事件")
                            Spacer()
                            Text("\(events.count)")
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                    }
                    .accessibilityIdentifier("block-events")
                    Button("报告页面问题") {
                        dismissThen {
                            session.reportPageIssue()
                        }
                    }
                    .accessibilityIdentifier("block-report-issue")
                    Button("全局拦截设置") {
                        dismissThen {
                            session.openSettings(.blocking)
                        }
                    }
                    .accessibilityIdentifier("block-global-settings")
                }
            }
            .navigationTitle("内容拦截")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("完成") { dismiss() }
                }
            }
            .accessibilityIdentifier("block-panel-sheet")
        }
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

    private func statRow(_ title: String, value: Int, icon: String) -> some View {
        let ratio = Self.barRatio(value: value, in: pageStats)
        return HStack(spacing: 12) {
            Label(title, systemImage: icon)
                .frame(width: 112, alignment: .leading)
                .lineLimit(1)
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(DesignTokens.surfaceSubtle)
                    Capsule()
                        .fill(DesignTokens.textSecondary.opacity(0.6))
                        .frame(width: proxy.size.width * CGFloat(ratio))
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
