import SwiftUI

struct DesktopBookmarkBar: View {
    @EnvironmentObject private var session: BrowserSession

    var onSelect: ((String) -> Void)? = nil
    var onOpenBackground: ((String) -> Void)? = nil
    var onDelete: ((String) -> Void)? = nil

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            LazyHStack(spacing: 4) {
                ForEach(session.savedItems) { item in
                    bookmarkChip(item)
                }
            }
            .padding(.horizontal, 10)
        }
        .frame(height: CGFloat(AdaptiveWorkspacePolicy.desktopBookmarkBarHeight))
        .background(DesignTokens.pageBackground)
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(DesignTokens.border)
                .frame(height: 1)
        }
        .accessibilityIdentifier("desktop-bookmark-bar")
    }

    private func bookmarkChip(_ item: SavedItem) -> some View {
        Button {
            if let onSelect {
                onSelect(item.url)
            } else {
                session.openInActiveTab(item.url)
            }
        } label: {
            HStack(spacing: 6) {
                if let icon = session.siteIcon(for: item.url) {
                    SiteIconThumbnail(image: icon, size: 14, cornerRadius: 3)
                } else {
                    Image(systemName: "bookmark")
                        .font(.system(size: 11.5, weight: .medium))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
                Text(label(for: item))
                    .font(.system(size: 12.5))
                    .foregroundStyle(DesignTokens.textPrimary)
                    .lineLimit(1)
                    .frame(maxWidth: 160, alignment: .leading)
            }
            .padding(.horizontal, 9)
            .frame(height: 26)
            .background(DesignTokens.surfaceSubtle.opacity(0.6), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("desktop-bookmark-\(item.id)")
        .contextMenu {
            Button("在后台标签页打开", systemImage: "plus.rectangle.on.rectangle") {
                openInBackground(item.url)
            }
            Button("删除书签", systemImage: "trash", role: .destructive) {
                if let onDelete {
                    onDelete(item.id)
                } else {
                    session.removeSavedItem(item.id)
                }
            }
        }
    }

    private func openInBackground(_ rawURL: String) {
        if let onOpenBackground {
            onOpenBackground(rawURL)
            return
        }
        guard let url = URL(string: rawURL) else { return }
        session.openLinkInBackground(url, sourceTabID: session.activeTabID)
    }

    private func label(for item: SavedItem) -> String {
        let trimmed = item.title.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? URLPolicy.displayHost(item.url) : trimmed
    }
}
