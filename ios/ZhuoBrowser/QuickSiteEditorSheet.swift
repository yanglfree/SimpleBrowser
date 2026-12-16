import SwiftUI

enum QuickSiteEditorRequest: Identifiable {
    case add
    case edit(QuickSite)

    var id: String {
        switch self {
        case .add: return "add"
        case let .edit(site): return site.id
        }
    }

    var site: QuickSite? {
        guard case let .edit(site) = self else { return nil }
        return site
    }
}

struct QuickSiteEditorSheet: View {
    @Environment(\.dismiss) private var dismiss
    let request: QuickSiteEditorRequest
    let savedItems: [SavedItem]
    let history: [HistoryEntry]
    let onSave: (String, String, QuickSite?) -> Bool

    @State private var source: QuickSiteEditorSource = .custom
    @State private var title = ""
    @State private var url = ""
    @State private var showsValidationError = false

    var body: some View {
        HarmonySheetScaffold(
            title: request.site == nil ? "添加快捷站点" : "编辑快捷站点",
            showsHandle: true,
            showsBottomDivider: false,
            closeAccessibilityIdentifier: "quick-site-editor-close",
            closeAccessibilityLabel: "关闭",
            onClose: { dismiss() }
        ) {
            VStack(spacing: 16) {
                HarmonySegmentedControl(
                    selection: $source,
                    options: QuickSiteEditorSource.allCases.map {
                        HarmonySegmentedOption(value: $0, title: $0.label)
                    },
                    height: 48
                )
                .padding(.horizontal, 20)
                .accessibilityIdentifier("quick-site-source")

                if source == .custom {
                    customSection
                } else {
                    sourceSection
                }
            }
            .padding(.top, 4)
            .onAppear {
                title = request.site?.title ?? ""
                url = request.site?.url ?? ""
                source = .custom
            }
        }
        .presentationDetents([.medium, .large])
    }

    private var customSection: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    Text("名称")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)

                    TextField("名称", text: $title)
                        .textInputAutocapitalization(.never)
                        .harmonyInputField(height: 48, cornerRadius: 13)
                        .accessibilityIdentifier("quick-site-title")

                    Text("网址")
                        .font(.system(size: 13))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .padding(.top, 6)

                    TextField("网址", text: $url)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .keyboardType(.URL)
                        .harmonyInputField(height: 48, cornerRadius: 13)
                        .accessibilityIdentifier("quick-site-url")

                    Text(showsValidationError ? "请输入有效且未重复的网址。" : "同一站点只能添加一次。")
                        .font(.system(size: 12.5))
                        .foregroundStyle(showsValidationError ? DesignTokens.danger : DesignTokens.textSecondary)
                        .padding(.top, 2)
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 16)
            }

            HStack(spacing: 12) {
                HarmonySecondaryButton(
                    title: "取消",
                    role: .standard,
                    height: 48,
                    cornerRadius: 14
                ) {
                    dismiss()
                }

                HarmonyPrimaryButton(
                    title: "保存",
                    height: 48,
                    cornerRadius: 14,
                    action: saveCustom
                )
                .accessibilityIdentifier("quick-site-save")
            }
            .padding(.horizontal, 20)
            .padding(.bottom, 20)
        }
    }

    @ViewBuilder
    private var sourceSection: some View {
        let entries = QuickSiteSourcePolicy.entries(
            for: source,
            savedItems: savedItems,
            history: history
        )
        if entries.isEmpty {
            HarmonyEmptyState(
                title: source == .favorites ? "暂无收藏" : "暂无历史记录",
                systemImage: source.systemImage
            )
            .accessibilityIdentifier("quick-site-source-empty")
        } else {
            ScrollView {
                HarmonySectionCard {
                    ForEach(Array(entries.enumerated()), id: \.element.id) { index, entry in
                        if index > 0 {
                            HarmonyRowDivider()
                        }
                        Button {
                            select(entry)
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: source.systemImage)
                                    .font(.system(size: 15))
                                    .foregroundStyle(DesignTokens.textSecondary)
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(entry.displayTitle)
                                        .font(.system(size: 15))
                                        .foregroundStyle(DesignTokens.textPrimary)
                                        .lineLimit(1)
                                    Text(URLPolicy.displayHost(entry.url))
                                        .font(.system(size: 12))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                        .lineLimit(1)
                                }
                                Spacer(minLength: 8)
                                Image(systemName: "plus")
                                    .font(.system(size: 14, weight: .semibold))
                                    .foregroundStyle(DesignTokens.accent)
                            }
                            .frame(minHeight: 62)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("quick-site-source-\(entry.id)")
                    }
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 28)
            }
        }
    }

    private func saveCustom() {
        if onSave(title, url, request.site) {
            dismiss()
        } else {
            showsValidationError = true
        }
    }

    private func select(_ entry: QuickSiteSourceEntry) {
        if onSave(entry.title, entry.url, request.site) {
            dismiss()
            return
        }
        title = entry.title
        url = entry.url
        showsValidationError = true
        source = .custom
    }
}
