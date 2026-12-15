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
        HStack(spacing: 0) {
            HStack(spacing: 10) {
                Button("A−") {
                    session.readerSettings.shrink()
                    session.refreshReader()
                }
                .disabled(!session.readerSettings.canShrink)
                .opacity(session.readerSettings.canShrink ? 1 : 0.35)
                .accessibilityIdentifier("reader-shrink")

                Button("A+") {
                    session.readerSettings.grow()
                    session.refreshReader()
                }
                .font(.system(size: 16, weight: .medium))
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
                .foregroundStyle(Color(hex: theme.textSecondary))
            }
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
                    }
                    .accessibilityIdentifier("reader-paper-\(paper.rawValue)")
                }
            }

            Spacer(minLength: 8)

            HStack(spacing: 12) {
                Button("保存") {
                    if let onSaveOffline {
                        onSaveOffline()
                    } else {
                        session.captureCurrentArticle()
                    }
                }
                .font(.system(size: 12, weight: .medium))
                .disabled(isSavingActiveArticle)
                .opacity(isSavingActiveArticle ? 0.4 : 1)
                .accessibilityIdentifier("reader-save-offline")

                Button("完成") {
                    session.toggleReader()
                }
                .font(.system(size: 14, weight: .medium))
                .accessibilityIdentifier("reader-done")
            }
        }
        .font(.system(size: 13))
        .foregroundStyle(Color(hex: theme.textPrimary))
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .background(Color(hex: theme.background))
        .overlay(alignment: .bottom) {
            Rectangle()
                .fill(Color(hex: theme.border))
                .frame(height: 1)
        }
        .accessibilityIdentifier("reader-bar")
    }
}
