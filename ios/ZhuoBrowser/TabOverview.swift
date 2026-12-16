import SwiftUI

struct TabOverview: View {
    @EnvironmentObject private var session: BrowserSession
    let allowsWorkspaceActions: Bool
    let onOpenBeside: (String) -> Void
    let onMoveToWindow: (String) -> Void

    var body: some View {
        GeometryReader { proxy in
            let colCount = AdaptiveWorkspacePolicy.tabColumnCount(width: Double(proxy.size.width))
            let horizontalPadding: CGFloat = 20
            let gridSpacing: CGFloat = 14
            let cardWidth = max(140, (proxy.size.width - horizontalPadding * 2 - gridSpacing * CGFloat(colCount - 1)) / CGFloat(max(1, colCount)))
            let thumbHeight = max(172, min(250, floor(cardWidth * 1.18)))

            ZStack(alignment: .bottom) {
                VStack(spacing: 0) {
                    HStack(spacing: 10) {
                        Text("\(session.tabs.count) 个标签页")
                            .font(.system(size: 20, weight: .semibold))
                            .monospacedDigit()
                            .foregroundStyle(DesignTokens.textPrimary)
                        Spacer()
                        if !session.archivedTabs.isEmpty {
                            Button {
                                session.showsExpiredTabsPrompt = true
                            } label: {
                                Label("\(session.archivedTabs.count)", systemImage: "archivebox")
                                    .font(.system(size: 12.5, weight: .medium))
                                    .foregroundStyle(DesignTokens.textSecondary)
                                    .padding(.horizontal, 10)
                                    .frame(height: 30)
                                    .background(DesignTokens.surfaceSubtle, in: Capsule())
                                    .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("\(session.archivedTabs.count) 个已过期标签页")
                            .accessibilityIdentifier("expired-tabs")
                        }
                        if session.canReopenRecentlyClosedTab {
                            Button {
                                session.reopenRecentlyClosedTab()
                            } label: {
                                Image(systemName: "arrow.uturn.backward")
                                    .font(.system(size: 13, weight: .medium))
                                    .foregroundStyle(DesignTokens.textPrimary)
                                    .frame(width: 30, height: 30)
                                    .background(DesignTokens.surfaceSubtle, in: Circle())
                                    .overlay(Circle().stroke(DesignTokens.border, lineWidth: 1))
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("恢复关闭的标签页")
                            .accessibilityIdentifier("reopen-closed-tab")
                        }
                        Button("全部关闭") {
                            session.closeAll()
                            session.showsOverview = false
                        }
                        .font(.system(size: 14))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .accessibilityIdentifier("close-all-tabs")
                    }
                    .padding(.horizontal, 20)
                    .padding(.vertical, 16)

                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 14) {
                            tabGrid(normalTabs, width: proxy.size.width, thumbHeight: thumbHeight)

                            if !privateTabs.isEmpty {
                                Text("无痕")
                                    .font(.system(size: 18, weight: .semibold))
                                    .foregroundStyle(DesignTokens.textSecondary)
                                    .padding(.top, 8)
                                    .accessibilityIdentifier("private-tabs-heading")
                                tabGrid(privateTabs, width: proxy.size.width, thumbHeight: thumbHeight)
                            }
                        }
                        .padding(.horizontal, 20)
                        .padding(.bottom, 96)
                    }
                }

                HStack(spacing: 10) {
                    Button {
                        session.createTab(isPrivate: false)
                        session.showsOverview = false
                    } label: {
                        floatingPillLabel(title: "新建标签页", systemImage: "plus", foreground: DesignTokens.textPrimary)
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("new-tab")

                    Button {
                        session.createTab(isPrivate: true)
                        session.showsOverview = false
                    } label: {
                        floatingPillLabel(title: "无痕标签页", systemImage: "eyeglasses", foreground: DesignTokens.textSecondary)
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("new-private-tab")
                }
                .padding(.horizontal, 20)
                .padding(.bottom, 22)
            }
        }
        .background(DesignTokens.pageBackground)
        .accessibilityIdentifier("tab-overview")
    }

    private func columns(for width: CGFloat) -> [GridItem] {
        Array(
            repeating: GridItem(.flexible(minimum: 0), spacing: 14),
            count: AdaptiveWorkspacePolicy.tabColumnCount(width: Double(width))
        )
    }

    private var normalTabs: [BrowserTab] {
        session.tabs.filter { !$0.isPrivate }
    }

    private var privateTabs: [BrowserTab] {
        session.tabs.filter(\.isPrivate)
    }

    private func tabGrid(_ tabs: [BrowserTab], width: CGFloat, thumbHeight: CGFloat) -> some View {
        LazyVGrid(columns: columns(for: width), spacing: 14) {
            ForEach(tabs) { tab in
                tabCard(tab, thumbHeight: thumbHeight)
            }
        }
    }

    private func tabCard(_ tab: BrowserTab, thumbHeight: CGFloat) -> some View {
        let selected = tab.id == session.activeTabID
        return ZStack(alignment: .topTrailing) {
            Button {
                session.selectTab(tab.id)
            } label: {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 6) {
                        if let image = session.siteIcon(for: tab) {
                            SiteIconThumbnail(image: image, size: 16, cornerRadius: 4)
                        } else if !URLPolicy.isHomeURL(tab.url) {
                            Image(systemName: tab.isPrivate ? "eyeglasses" : "globe")
                                .font(.system(size: 12))
                                .foregroundStyle(DesignTokens.textSecondary)
                        }
                        Text(cardTitle(tab))
                            .font(.system(size: 12.5, weight: .medium))
                            .foregroundStyle(selected ? DesignTokens.textPrimary : DesignTokens.textSecondary)
                            .lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.trailing, 28)
                    .padding(.horizontal, 10)
                    .frame(height: 40)

                    tabThumbnail(tab, height: thumbHeight)
                }
                .frame(minWidth: 0, maxWidth: .infinity, alignment: .topLeading)
                .background(DesignTokens.surfacePanel)
                .clipShape(RoundedRectangle(cornerRadius: 20, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 20, style: .continuous)
                        .stroke(selected ? DesignTokens.accent : DesignTokens.border, lineWidth: selected ? 2 : 1)
                )
                .shadow(color: DesignTokens.shadowSoft, radius: 12, y: 2)
            }
            .buttonStyle(.plain)
            .contentShape(RoundedRectangle(cornerRadius: 20, style: .continuous))
            .accessibilityIdentifier("tab-card-\(tab.id)")
            .contextMenu {
                Button("关闭标签页", systemImage: "xmark", role: .destructive) {
                    session.closeTab(tab.id)
                }
                Button("关闭其他标签页", systemImage: "rectangle.stack.badge.minus") {
                    session.closeOtherTabs(keeping: tab.id)
                }
                .disabled(!session.canCloseOtherTabs(keeping: tab.id))
                Button("复制链接", systemImage: "doc.on.doc") {
                    session.copyTabLink(tab.id)
                }
                .disabled(URLPolicy.isHomeURL(tab.url))
                if allowsWorkspaceActions {
                    Button("在右侧打开", systemImage: "rectangle.split.2x1") {
                        onOpenBeside(tab.id)
                    }
                    .disabled(!session.canOpenTabBeside(tab.id))
                    Button("移到新窗口", systemImage: "macwindow.badge.plus") {
                        onMoveToWindow(tab.id)
                    }
                }
                if !tab.isPrivate {
                    Button(tab.isPinned ? "取消固定" : "固定标签页", systemImage: tab.isPinned ? "pin.slash" : "pin") {
                        session.toggleTabPinned(tab.id)
                    }
                }
                Divider()
                Button("向前移动", systemImage: "arrow.left") {
                    session.reorderTab(tab.id, direction: -1)
                }
                .disabled(!session.canReorderTab(tab.id, direction: -1))
                Button("向后移动", systemImage: "arrow.right") {
                    session.reorderTab(tab.id, direction: 1)
                }
                .disabled(!session.canReorderTab(tab.id, direction: 1))
            }
            .simultaneousGesture(tabSwitchGesture)
            .accessibilityAction(named: "上一个标签页") {
                session.switchAdjacentTab(-1)
            }
            .accessibilityAction(named: "下一个标签页") {
                session.switchAdjacentTab(1)
            }
            .accessibilityAction(named: "向前移动") {
                session.reorderTab(tab.id, direction: -1)
            }
            .accessibilityAction(named: "向后移动") {
                session.reorderTab(tab.id, direction: 1)
            }
            .accessibilityAction(named: "复制链接") {
                session.copyTabLink(tab.id)
            }
            .accessibilityAction(named: "关闭其他标签页") {
                session.closeOtherTabs(keeping: tab.id)
            }

            Button {
                session.closeTab(tab.id)
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .frame(width: 28, height: 28)
            }
            .accessibilityIdentifier("close-tab-\(tab.id)")
            .padding(4)

            if !tab.isPrivate {
                Button {
                    session.toggleTabPinned(tab.id)
                } label: {
                    Image(systemName: tab.isPinned ? "pin.fill" : "pin")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(tab.isPinned ? DesignTokens.accent : DesignTokens.textSecondary)
                        .frame(width: 28, height: 28)
                }
                .accessibilityLabel(tab.isPinned ? "取消固定" : "固定标签页")
                .accessibilityIdentifier("pin-tab-\(tab.id)")
                .padding(4)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
            }

            Image(systemName: "line.3.horizontal")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(DesignTokens.textSecondary)
                .frame(width: 28, height: 28)
                .padding(4)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomLeading)
                .draggable(tab.id) {
                    Label(tab.displayTitle, systemImage: "rectangle.on.rectangle")
                        .padding(10)
                        .background(DesignTokens.surfacePanel, in: RoundedRectangle(cornerRadius: 10))
                }
                .accessibilityHidden(true)
        }
        .dropDestination(for: String.self) { ids, _ in
            guard let id = ids.first else {
                return false
            }
            return session.moveTab(id, to: tab.id)
        }
    }

    @ViewBuilder
    private func tabThumbnail(_ tab: BrowserTab, height: CGFloat) -> some View {
        TabOverviewThumbnail(
            image: session.tabThumbnail(for: tab),
            isHome: URLPolicy.isHomeURL(tab.url),
            isPrivate: tab.isPrivate,
            height: height,
            quickSites: session.quickSites,
            settings: session.settings,
            backgroundImage: session.homeBackgroundImage,
            siteIcons: session.siteIcons
        )
    }

    private func cardTitle(_ tab: BrowserTab) -> String {
        guard !URLPolicy.isHomeURL(tab.url) else { return "新标签页" }
        let host = URLPolicy.displayHost(tab.url)
        return host.isEmpty ? tab.displayTitle : host
    }

    private var tabSwitchGesture: some Gesture {
        DragGesture(minimumDistance: 24)
            .onEnded { value in
                guard session.settings.gesturesEnabled,
                      session.settings.gestureTabSwitchEnabled,
                      abs(value.translation.width) > abs(value.translation.height) * 1.5,
                      abs(value.translation.width) >= 56 else {
                    return
                }
                session.switchAdjacentTab(value.translation.width < 0 ? 1 : -1)
            }
    }

    private func floatingPillLabel(title: String, systemImage: String, foreground: Color) -> some View {
        HStack(spacing: 8) {
            Image(systemName: systemImage)
                .font(.system(size: 15, weight: .medium))
            Text(title)
                .font(.system(size: 14, weight: .medium))
                .lineLimit(1)
        }
        .foregroundStyle(foreground)
        .padding(.horizontal, 18)
        .frame(height: 48)
        .background(DesignTokens.surfacePanel, in: Capsule())
        .overlay(Capsule().stroke(DesignTokens.border, lineWidth: 1))
        .shadow(color: DesignTokens.shadowSoft, radius: 12, y: 2)
    }
}

struct TabOverviewThumbnail: View {
    let image: UIImage?
    var isHome: Bool = false
    let isPrivate: Bool
    var height: CGFloat = 172
    var quickSites: [QuickSite] = []
    var settings: BrowserSettings = BrowserSettings()
    var backgroundImage: UIImage? = nil
    var siteIcons: [String: UIImage] = [:]

    var body: some View {
        GeometryReader { proxy in
            if let image {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
                    .frame(width: proxy.size.width, height: proxy.size.height, alignment: .top)
                    .clipped()
            } else if isHome && !isPrivate {
                HomeTabThumbnailPreview(
                    sites: Array(quickSites.prefix(settings.quickSiteLimit)),
                    settings: settings,
                    backgroundImage: backgroundImage,
                    siteIcons: siteIcons
                )
                .frame(width: proxy.size.width, height: proxy.size.height)
            } else {
                TabThumbnailPlaceholder(isPrivate: isPrivate)
            }
        }
        .frame(maxWidth: .infinity)
        .frame(height: height)
        .clipped()
        .background(DesignTokens.pageBackground)
        .overlay(alignment: .top) {
            Rectangle()
                .fill(DesignTokens.border)
                .frame(height: 1)
        }
        .accessibilityHidden(true)
    }
}

private struct HomeTabThumbnailPreview: View {
    let sites: [QuickSite]
    let settings: BrowserSettings
    let backgroundImage: UIImage?
    let siteIcons: [String: UIImage]

    var body: some View {
        ZStack {
            if settings.quickSitesEnabled {
                let columns = Array(repeating: GridItem(.flexible(), spacing: 8), count: 4)
                LazyVGrid(columns: columns, spacing: 10) {
                    ForEach(sites) { site in
                        miniTile(site)
                    }
                    if sites.count < QuickSitePolicy.maximumCount {
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .fill(settings.homeBackgroundEnabled ? DesignTokens.homeTileBackground : DesignTokens.surfaceSubtle)
                            .frame(width: 24, height: 24)
                            .overlay {
                                Image(systemName: "plus")
                                    .font(.system(size: 10, weight: .semibold))
                                    .foregroundStyle(settings.homeBackgroundEnabled ? DesignTokens.homeTextPrimary : DesignTokens.textPrimary)
                            }
                    }
                }
                .padding(.horizontal, 12)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background {
            GeometryReader { bgProxy in
                ZStack {
                    previewBackground
                        .frame(width: bgProxy.size.width, height: bgProxy.size.height)
                        .clipped()
                    if settings.homeBackgroundEnabled {
                        DesignTokens.homeScrim
                    }
                }
            }
        }
        .clipped()
    }

    @ViewBuilder
    private var previewBackground: some View {
        if !settings.homeBackgroundEnabled || settings.homeBackgroundStyle == .plain {
            DesignTokens.pageBackground
        } else if let image = resolvedBackgroundImage {
            Image(uiImage: image)
                .resizable()
                .scaledToFill()
        } else {
            DesignTokens.homeBackgroundFallback
        }
    }

    private var resolvedBackgroundImage: UIImage? {
        switch settings.homeBackgroundStyle {
        case .plain:
            return nil
        case .forest, .dusk, .ocean:
            return HomeBackgroundPresetImageStore.image(
                portrait: settings.homePortraitPreset,
                landscape: settings.homeLandscapePreset,
                isLandscape: false
            )
        case .daily, .custom:
            return backgroundImage
        }
    }

    @ViewBuilder
    private func miniTile(_ site: QuickSite) -> some View {
        let palette = DesignTokens.siteTileColors
        let colorIndex = ((site.colorIndex % palette.count) + palette.count) % palette.count
        if let image = siteIcons[URLPolicy.rawHost(site.url)] {
            SiteIconThumbnail(
                image: image,
                size: 24,
                cornerRadius: 7,
                background: settings.homeBackgroundEnabled ? DesignTokens.homeTileBackground : DesignTokens.surfacePanel,
                contentMode: .fill
            )
        } else if let theme = QuickSiteSemanticPolicy.theme(title: site.title, url: site.url) {
            Image(systemName: theme.systemImageName)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(DesignTokens.homeTextPrimary)
                .frame(width: 24, height: 24)
                .background(Color(hex: theme.backgroundHex), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
        } else {
            Text(site.badge)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(DesignTokens.siteTileForegroundColors[colorIndex])
                .frame(width: 24, height: 24)
                .background(palette[colorIndex], in: RoundedRectangle(cornerRadius: 7, style: .continuous))
        }
    }
}

private struct TabThumbnailPlaceholder: View {
    let isPrivate: Bool

    var body: some View {
        GeometryReader { proxy in
            VStack(alignment: .leading, spacing: 8) {
                Capsule()
                    .fill(DesignTokens.skeletonWeak)
                    .frame(width: proxy.size.width * 0.4, height: 6)
                Capsule()
                    .fill(DesignTokens.skeletonStrong)
                    .frame(width: proxy.size.width * 0.92, height: 9)
                Capsule()
                    .fill(DesignTokens.skeletonStrong)
                    .frame(width: proxy.size.width * 0.7, height: 9)
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(DesignTokens.surfaceSubtle)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .padding(.top, 2)
                Capsule()
                    .fill(DesignTokens.skeletonWeak)
                    .frame(width: proxy.size.width * 0.88, height: 6)
            }
            .padding(12)
        }
        .opacity(isPrivate ? 0.5 : 1)
    }
}
