import SwiftUI

struct BlockEventSheet: View {
    @Environment(\.dismiss) private var dismiss
    let events: [BlockEvent]

    var body: some View {
        HarmonySheetScaffold(
            title: "清理事件",
            showsBackArrow: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "block-event-back",
            closeAccessibilityLabel: "返回",
            onClose: { dismiss() }
        ) {
            if events.isEmpty {
                HarmonyEmptyState(
                    title: "暂无清理事件",
                    systemImage: "checkmark.shield",
                    message: "打开网页并触发页面内容清理后，事件会显示在这里。"
                )
                .accessibilityIdentifier("block-events-empty")
            } else {
                List(events) { event in
                    eventRow(event)
                        .harmonyListRow(
                            isLast: event.id == events.last?.id,
                            background: DesignTokens.pageBackground
                        )
                }
                .harmonyThemedList(background: DesignTokens.pageBackground)
                .safeAreaInset(edge: .bottom) {
                    VStack(spacing: 0) {
                        HarmonyRowDivider()
                        Text("仅列出 WebKit 页面脚本实际观察到的清理；原生网络规则不会向应用回传请求级命中详情。")
                            .font(.system(size: 12))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .lineSpacing(3)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(.horizontal, 20)
                            .padding(.vertical, 12)
                            .background(DesignTokens.surfaceSubtle)
                    }
                }
            }
        }
        .accessibilityIdentifier("block-event-sheet")
    }

    private func eventRow(_ event: BlockEvent) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(event.category.label)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(DesignTokens.accent)
                Text(event.engine.label)
                    .font(.system(size: 12))
                    .foregroundStyle(DesignTokens.textSecondary)
                Spacer()
                Text(event.occurredAt, style: .time)
                    .font(.system(size: 12, design: .monospaced))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            Text(event.resourceHost ?? eventHost(event))
                .font(.system(size: 15, weight: .medium))
                .foregroundStyle(DesignTokens.textPrimary)
                .lineLimit(1)
            Text(event.resourceHost == nil ? "已清理 \(event.count) 个页面元素" : "已清理页面资源")
                .font(.system(size: 12))
                .foregroundStyle(DesignTokens.textSecondary)
        }
        .padding(.vertical, 14)
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("block-event-\(event.id)")
    }

    private func eventHost(_ event: BlockEvent) -> String {
        let host = URLPolicy.displayHost(event.pageURL)
        return host.isEmpty ? "当前页面" : host
    }
}
