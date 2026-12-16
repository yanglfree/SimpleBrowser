import SwiftUI

struct QuickSiteManagerView: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    @State private var editor: QuickSiteEditorRequest?
    @State private var editMode: EditMode = .inactive

    var body: some View {
        HarmonySheetScaffold(
            title: "快捷站点",
            showsBackArrow: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "manage-quick-site-back",
            closeAccessibilityLabel: "返回",
            onClose: { dismiss() }
        ) {
            HStack(spacing: 8) {
                HarmonyCapsuleButton(
                    title: editMode.isEditing ? "完成" : "编辑",
                    isActive: editMode.isEditing,
                    height: 32
                ) {
                    withAnimation(.easeInOut(duration: 0.16)) {
                        editMode = editMode.isEditing ? .inactive : .active
                    }
                }

                HarmonyCapsuleButton(
                    title: "添加",
                    systemImage: "plus",
                    isActive: false,
                    height: 32
                ) {
                    editor = .add
                }
                .disabled(session.quickSites.count >= QuickSitePolicy.maximumCount)
                .opacity(session.quickSites.count >= QuickSitePolicy.maximumCount ? 0.45 : 1)
                .accessibilityIdentifier("manage-quick-site-add")
            }
        } content: {
            if session.quickSites.isEmpty {
                HarmonyEmptyState(
                    title: "暂无快捷站点",
                    systemImage: "square.grid.2x2",
                    message: "点击右上角“添加”将常用网站固定到起始页。"
                )
            } else {
                List {
                    ForEach(session.quickSites) { site in
                        Button {
                            editor = .edit(site)
                        } label: {
                            HStack(spacing: 12) {
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(site.title)
                                        .font(.system(size: 15))
                                        .foregroundStyle(DesignTokens.textPrimary)
                                        .lineLimit(1)
                                    Text(site.url)
                                        .font(.system(size: 12))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 8)
                                Image(systemName: "chevron.right")
                                    .font(.system(size: 12, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textSecondary)
                            }
                            .padding(.vertical, 12)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .harmonyListRow(
                            isLast: site.id == session.quickSites.last?.id,
                            background: DesignTokens.pageBackground
                        )
                        .accessibilityIdentifier("manage-quick-site-\(site.id)")
                    }
                    .onDelete { offsets in
                        offsets.compactMap { session.quickSites.indices.contains($0) ? session.quickSites[$0].id : nil }
                            .forEach(session.removeQuickSite)
                    }
                    .onMove(perform: session.moveQuickSites)
                }
                .harmonyThemedList(background: DesignTokens.pageBackground)
                .environment(\.editMode, $editMode)
            }
        }
        .sheet(item: $editor) { request in
            QuickSiteEditorSheet(
                request: request,
                savedItems: session.savedItems,
                history: session.history,
                onSave: session.saveQuickSite
            )
        }
    }
}
