import SwiftUI

struct RecentTabsSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        HarmonySheetScaffold(
            title: "最近标签页",
            titleSize: 17,
            showsHandle: true,
            background: DesignTokens.surfacePanel,
            headerHorizontalPadding: 16,
            headerTrailing: {
                Button("全部标签页") {
                    dismiss()
                    DispatchQueue.main.async {
                        session.presentTabOverview()
                    }
                }
                .font(.system(size: 13.5, weight: .medium))
                .foregroundStyle(DesignTokens.accent)
                .buttonStyle(.plain)
                .frame(minHeight: 36)
                .accessibilityIdentifier("recent-tabs-all")
            }
        ) {
            VStack(alignment: .leading, spacing: 14) {
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(spacing: 10) {
                        ForEach(session.recentTabs) { tab in
                            recentTabButton(tab)
                        }
                        newTabButton
                    }
                    .padding(.horizontal, 16)
                }
                .frame(height: 92)

                Spacer(minLength: 0)
            }
            .padding(.top, 6)
        }
        .accessibilityIdentifier("recent-tabs-sheet")
    }

    private func recentTabButton(_ tab: BrowserTab) -> some View {
        let isActive = tab.id == session.activeTabID
        return Button {
            session.selectTab(tab.id)
            dismiss()
        } label: {
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 6) {
                    if isActive {
                        Circle()
                            .fill(DesignTokens.accent)
                            .frame(width: 6, height: 6)
                    }
                    if let image = session.siteIcon(for: tab) {
                        SiteIconThumbnail(image: image, size: 16, cornerRadius: 4)
                    }
                    Text(tabTitle(tab))
                        .font(.system(size: 13.5, weight: .medium))
                        .foregroundStyle(DesignTokens.textPrimary)
                        .lineLimit(1)
                }
                Text(tab.isPrivate ? "无痕" : tabHost(tab))
                    .font(.system(size: 11.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
            .padding(.horizontal, 14)
            .frame(width: 172, height: 80, alignment: .leading)
            .background(
                isActive ? DesignTokens.surfaceSubtle : DesignTokens.pageBackground,
                in: RoundedRectangle(cornerRadius: 16, style: .continuous)
            )
            .overlay {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .stroke(isActive ? DesignTokens.accent : DesignTokens.border, lineWidth: isActive ? 1.5 : 1)
            }
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("recent-tab-\(tab.id)")
    }

    private var newTabButton: some View {
        Button {
            session.createTab(isPrivate: session.activeTab?.isPrivate == true)
            dismiss()
        } label: {
            VStack(spacing: 6) {
                Image(systemName: "plus")
                    .font(.system(size: 19, weight: .semibold))
                    .foregroundStyle(DesignTokens.accentStrong)
                Text("新建标签页")
                    .font(.system(size: 11.5))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .lineLimit(1)
            }
            .frame(width: 96, height: 80)
            .background(DesignTokens.pageBackground, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .stroke(DesignTokens.border, lineWidth: 1)
            }
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("recent-tabs-new")
    }

    private func tabTitle(_ tab: BrowserTab) -> String {
        URLPolicy.isHomeURL(tab.url) ? "新建标签页" : tab.displayTitle
    }

    private func tabHost(_ tab: BrowserTab) -> String {
        let host = URLPolicy.displayHost(tab.url)
        return host.isEmpty ? "新建标签页" : host
    }
}
