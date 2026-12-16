import SwiftUI

struct NavigationHistorySheet: View {
    @EnvironmentObject private var session: BrowserSession

    var body: some View {
        HarmonySheetScaffold(
            title: "导航历史",
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "navigation-history-done",
            closeAccessibilityLabel: "完成",
            onClose: { session.showsNavigationHistory = false }
        ) {
            if session.navigationHistoryEntries.isEmpty {
                HarmonyEmptyState(
                    title: "暂无导航历史",
                    systemImage: "clock.arrow.circlepath"
                )
            } else {
                List {
                    historySection(title: "返回", direction: .back)
                    historySection(title: "前进", direction: .forward)
                }
                .harmonyThemedList(background: DesignTokens.pageBackground)
            }
        }
    }

    @ViewBuilder
    private func historySection(title: String, direction: NavigationHistoryDirection) -> some View {
        let entries = session.navigationHistoryEntries.filter { $0.direction == direction }
        if !entries.isEmpty {
            Section {
                ForEach(entries) { entry in
                    Button {
                        session.navigateHistory(to: entry.offset)
                    } label: {
                        VStack(alignment: .leading, spacing: 4) {
                            Text(entry.title)
                                .font(.system(size: 15))
                                .foregroundStyle(DesignTokens.textPrimary)
                                .lineLimit(1)
                            Text(entry.url)
                                .font(.system(size: 12))
                                .foregroundStyle(DesignTokens.textSecondary)
                                .lineLimit(1)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(.vertical, 12)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .harmonyListRow(
                        isLast: entry.id == entries.last?.id,
                        background: DesignTokens.pageBackground
                    )
                    .accessibilityIdentifier("navigation-history-\(entry.direction.rawValue)-\(abs(entry.offset))")
                }
            } header: {
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
        }
    }
}
