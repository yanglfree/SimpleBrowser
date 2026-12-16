import SwiftUI

struct ReaderBar: View {
    @EnvironmentObject private var session: BrowserSession
    var onSaveOffline: (() -> Void)? = nil
    var isSavingOffline: Bool = false

    private var isSavingActiveArticle: Bool {
        if isSavingOffline {
            return true
        }
        guard let url = session.activeTab?.url, !url.isEmpty else {
            return false
        }
        return session.articles.capturingURLs.contains(url)
    }

    var body: some View {
        let theme = ReaderTheme.theme(for: session.readerSettings.paper)
        let primaryColor = Color(hex: theme.textPrimary)
        let secondaryColor = Color(hex: theme.textSecondary)
        HStack(spacing: 0) {
            HStack(spacing: 4) {
                Button {
                    session.readerSettings.shrink()
                    session.refreshReader()
                } label: {
                    Text("A−")
                        .font(.system(size: 13))
                        .foregroundStyle(secondaryColor)
                        .frame(minWidth: 44, minHeight: 44)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(!session.readerSettings.canShrink)
                .opacity(session.readerSettings.canShrink ? 1 : 0.35)
                .accessibilityIdentifier("reader-shrink")

                Button {
                    session.readerSettings.grow()
                    session.refreshReader()
                } label: {
                    Text("A+")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(primaryColor)
                        .frame(minWidth: 44, minHeight: 44)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(!session.readerSettings.canGrow)
                .opacity(session.readerSettings.canGrow ? 1 : 0.35)
                .accessibilityIdentifier("reader-grow")
            }

            Spacer(minLength: 8)

            Button {
                session.readerSettings.cycleLineHeight()
                session.refreshReader()
            } label: {
                HStack(spacing: 4) {
                    Image(systemName: "arrow.up.and.down.text.horizontal")
                        .font(.system(size: 12))
                    Text("行距")
                        .font(.system(size: 12))
                }
                .foregroundStyle(secondaryColor)
                .frame(minWidth: 44, minHeight: 44)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("reader-line-height")

            Spacer(minLength: 8)

            HStack(spacing: 6) {
                ForEach(ReaderPaper.allCases, id: \.rawValue) { paper in
                    Button {
                        session.readerSettings.paper = paper
                        session.refreshReader()
                    } label: {
                        Circle()
                            .fill(Color(hex: ReaderTheme.theme(for: paper).background))
                            .frame(width: 18, height: 18)
                            .overlay(
                                Circle().stroke(
                                    session.readerSettings.paper == paper ? Color(hex: theme.accent) : Color(hex: theme.border),
                                    lineWidth: session.readerSettings.paper == paper ? 1.5 : 1
                                )
                            )
                            .frame(minWidth: 28, minHeight: 44)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("reader-paper-\(paper.rawValue)")
                }
            }

            Spacer(minLength: 8)

            HStack(spacing: 4) {
                Button {
                    if let onSaveOffline {
                        onSaveOffline()
                    } else {
                        session.captureCurrentArticle()
                    }
                } label: {
                    Text("保存")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(primaryColor)
                        .frame(minWidth: 44, minHeight: 44)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(isSavingActiveArticle)
                .opacity(isSavingActiveArticle ? 0.4 : 1)
                .accessibilityIdentifier("reader-save-offline")

                Button {
                    session.toggleReader()
                } label: {
                    Text("完成")
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(primaryColor)
                        .frame(minWidth: 44, minHeight: 44)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityIdentifier("reader-done")
            }
        }
        .font(.system(size: 13))
        .foregroundStyle(primaryColor)
        .padding(.horizontal, 12)
        .frame(minHeight: 46)
        .background(Color(hex: theme.background))
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(Color(hex: theme.border))
                .frame(height: 1)
        }
        .accessibilityIdentifier("reader-bar")
    }
}
