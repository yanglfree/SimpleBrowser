import SwiftUI

struct SavedItemEditSheet: View {
    @EnvironmentObject private var session: BrowserSession
    @Environment(\.dismiss) private var dismiss
    let item: SavedItem
    @State private var title: String

    init(item: SavedItem) {
        self.item = item
        _title = State(initialValue: item.title)
    }

    var body: some View {
        HarmonySheetScaffold(
            title: "编辑书签",
            subtitle: URLPolicy.displayHost(item.url),
            showsHandle: true,
            showsBottomDivider: true,
            closeAccessibilityIdentifier: "bookmark-edit-close",
            closeAccessibilityLabel: "关闭",
            onClose: { dismiss() }
        ) {
            VStack(alignment: .leading, spacing: 14) {
                Text("书签名称")
                    .font(.system(size: 13))
                    .foregroundStyle(DesignTokens.textSecondary)

                TextField("书签名称", text: $title)
                    .harmonyInputField()
                    .accessibilityIdentifier("bookmark-name-input")

                HStack(spacing: 12) {
                    HarmonySecondaryButton(
                        title: "删除书签",
                        role: .destructive,
                        height: 46,
                        cornerRadius: 12
                    ) {
                        session.removeSavedItem(item.id)
                        dismiss()
                    }
                    .accessibilityIdentifier("bookmark-delete")

                    HarmonyPrimaryButton(
                        title: "保存",
                        isDisabled: title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                        height: 46,
                        cornerRadius: 12
                    ) {
                        session.renameSavedItem(item.id, title: title)
                        dismiss()
                    }
                    .accessibilityIdentifier("bookmark-save")
                }
                .padding(.top, 6)

                Spacer(minLength: 0)
            }
            .padding(20)
        }
        .accessibilityIdentifier("bookmark-edit-sheet")
    }
}
