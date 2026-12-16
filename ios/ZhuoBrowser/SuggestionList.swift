import SwiftUI

struct SuggestionList: View {
    let suggestions: [AddressSuggestion]
    let onSelect: (AddressSuggestion) -> Void
    let onComplete: (AddressSuggestion) -> Void

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(Array(suggestions.enumerated()), id: \.element.id) { index, item in
                    VStack(spacing: 0) {
                        HStack(spacing: 12) {
                            Button {
                                onSelect(item)
                            } label: {
                                HStack(spacing: 14) {
                                    Image(systemName: icon(for: item.kind))
                                        .font(.system(size: 15, weight: .regular))
                                        .foregroundStyle(item.kind == .bookmark ? DesignTokens.accent : DesignTokens.textSecondary)
                                        .frame(width: 22)
                                    Text(rowAttributedTitle(item))
                                        .lineLimit(1)
                                        .truncationMode(.tail)
                                    Spacer(minLength: 4)
                                }
                                .frame(minHeight: 50)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("suggestion-\(item.id)")

                            if index == 0 {
                                Button {
                                    onComplete(item)
                                } label: {
                                    Image(systemName: "arrow.up.left")
                                        .font(.system(size: 15, weight: .medium))
                                        .foregroundStyle(DesignTokens.textSecondary)
                                        .frame(width: 44, height: 44)
                                        .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("补全为 \(item.url)")
                                .accessibilityIdentifier("suggestion-complete")
                            }
                        }
                        .padding(.leading, 20)
                        .padding(.trailing, 8)

                        HarmonyRowDivider(inset: 52)
                    }
                }
            }
        }
        .background(DesignTokens.pageBackground)
        .accessibilityIdentifier("suggestion-list")
    }

    private func rowAttributedTitle(_ item: AddressSuggestion) -> AttributedString {
        var result = AttributedString(item.title)
        result.font = .system(size: 15)
        result.foregroundColor = DesignTokens.textPrimary
        if !item.subtitle.isEmpty {
            var subtitle = AttributedString("  \(item.subtitle)")
            subtitle.font = .system(size: 12.5)
            subtitle.foregroundColor = DesignTokens.textSecondary
            result.append(subtitle)
        }
        return result
    }

    private func icon(for kind: SuggestionKind) -> String {
        switch kind {
        case .history: return "clock"
        case .bookmark: return "bookmark"
        case .search: return "magnifyingglass"
        }
    }
}
