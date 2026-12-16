import SwiftUI
import UIKit

struct NativeHomeView: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let sites: [QuickSite]
    let settings: BrowserSettings
    let backgroundImage: UIImage?
    let siteIcons: [String: UIImage]
    let onOpen: (String) -> Void
    var hidePageSettings: Bool = false
    var onAdd: () -> Void = {}
    var onEdit: (QuickSite) -> Void = { _ in }
    var onRemove: (QuickSite) -> Void = { _ in }
    var onMove: (String, String) -> Void = { _, _ in }
    var onSettings: () -> Void = {}
    var onOpenBackgroundPicker: () -> Void = {}
    var onBookmarks: () -> Void = {}
    var onHistory: () -> Void = {}
    @State private var isEditingQuickSites = false

    private var tileColors: [Color] {
        DesignTokens.siteTileColors
    }

    var body: some View {
        ZStack {
            GeometryReader { proxy in
                background(isLandscape: proxy.size.width > proxy.size.height)
                    .frame(width: proxy.size.width, height: proxy.size.height)
            }
            .ignoresSafeArea()
            if settings.homeBackgroundEnabled {
                DesignTokens.homeScrim
                    .ignoresSafeArea()
                    .allowsHitTesting(false)
            }
            GeometryReader { layoutProxy in
                let size = layoutProxy.size
                let isWide = Double(size.width) >= AdaptiveWorkspacePolicy.mediumMinimumWidth
                let columnsCount = QuickSitePolicy.gridColumnCount(
                    width: Double(size.width),
                    height: Double(size.height)
                )
                let tileSize = CGFloat(QuickSitePolicy.tileSize(width: Double(size.width)))
                let tileCornerRadius = CGFloat(QuickSitePolicy.tileCornerRadius(width: Double(size.width)))
                ZStack(alignment: .top) {
                    ScrollView {
                        VStack(spacing: 24) {
                            if settings.quickSitesEnabled {
                                siteGrid(
                                    columnsCount: columnsCount,
                                    isWide: isWide,
                                    tileSize: tileSize,
                                    tileCornerRadius: tileCornerRadius
                                )
                            }
                        }
                        .frame(maxWidth: isWide ? 680 : 460)
                        .frame(maxWidth: .infinity)
                        .padding(.top, hidePageSettings ? 28 : 84)
                        .padding(.bottom, 108)
                        .frame(minHeight: size.height, alignment: .center)
                    }

                    if !hidePageSettings {
                        header
                    }
                }
            }
        }
        .onLongPressGesture(minimumDuration: 0.5) {
            guard !isEditingQuickSites else { return }
            onOpenBackgroundPicker()
        }
        .onChange(of: settings.quickSitesEnabled) { _, enabled in
            if !enabled {
                isEditingQuickSites = false
            }
        }
        .accessibilityIdentifier("native-home")
    }

    private var header: some View {
        HStack {
            Spacer()
            Button(action: onSettings) {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 22, weight: .regular))
                    .foregroundStyle(primaryText)
                    .frame(width: 44, height: 44)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("home-settings")
            .accessibilityLabel("主页设置")
        }
        .padding(.horizontal, 16)
        .padding(.top, 10)
    }

    private func siteGrid(
        columnsCount: Int,
        isWide: Bool,
        tileSize: CGFloat,
        tileCornerRadius: CGFloat
    ) -> some View {
        let columnSpacing: CGFloat = isWide ? 16 : 12
        let rowSpacing: CGFloat = isWide ? 22 : 18
        let columns = Array(repeating: GridItem(.flexible(), spacing: columnSpacing), count: columnsCount)
        return VStack(alignment: .trailing, spacing: 10) {
            if isEditingQuickSites {
                Button("完成") {
                    withAnimation(.easeInOut(duration: 0.18)) {
                        isEditingQuickSites = false
                    }
                }
                .font(.system(size: 14, weight: .medium))
                .foregroundStyle(DesignTokens.accentStrong)
                .frame(width: 76, height: 40)
                .background(
                    settings.homeBackgroundEnabled
                        ? AnyShapeStyle(DesignTokens.homeTileBackground)
                        : AnyShapeStyle(DesignTokens.surfacePanel),
                    in: RoundedRectangle(cornerRadius: 14, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .stroke(
                            settings.homeBackgroundEnabled ? DesignTokens.homeControlBorder : DesignTokens.border,
                            lineWidth: 1
                        )
                )
                .accessibilityIdentifier("quick-site-edit-done")
            }

            TimelineView(.animation(minimumInterval: 1.0 / 30.0, paused: !isEditingQuickSites || reduceMotion)) { timeline in
                let phase = timeline.date.timeIntervalSinceReferenceDate * 16.0
                LazyVGrid(columns: columns, spacing: rowSpacing) {
                    ForEach(Array(visibleSites.enumerated()), id: \.element.id) { index, site in
                        let angle = QuickSitePolicy.wiggleAngle(
                            index: index,
                            phase: phase,
                            isEditing: isEditingQuickSites,
                            reduceMotion: reduceMotion
                        )
                        quickSiteTile(site, isWide: isWide, tileSize: tileSize, cornerRadius: tileCornerRadius)
                            .rotationEffect(.degrees(angle))
                    }

                    if sites.count < QuickSitePolicy.maximumCount {
                        Button(action: onAdd) {
                            VStack(spacing: isWide ? 10 : 8) {
                                Image(systemName: "plus")
                                    .font(.system(size: isWide ? 23 : 18, weight: .semibold))
                                    .foregroundStyle(primaryText)
                                    .frame(width: tileSize, height: tileSize)
                                    .background(
                                        settings.homeBackgroundEnabled
                                            ? AnyShapeStyle(DesignTokens.homeTileBackground)
                                            : AnyShapeStyle(DesignTokens.surfaceSubtle),
                                        in: RoundedRectangle(cornerRadius: tileCornerRadius, style: .continuous)
                                    )
                                Text("添加")
                                    .font(.system(size: isWide ? 13.5 : 12))
                                    .foregroundStyle(primaryText)
                            }
                        }
                        .buttonStyle(.plain)
                        .disabled(isEditingQuickSites)
                        .opacity(isEditingQuickSites ? 0.45 : 1)
                        .accessibilityIdentifier("quick-site-add")
                    }
                }
            }
        }
        .padding(.horizontal, 20)
    }

    private var visibleSites: [QuickSite] {
        Array(sites.prefix(settings.quickSiteLimit))
    }

    @ViewBuilder
    private func quickSiteTile(
        _ site: QuickSite,
        isWide: Bool,
        tileSize: CGFloat,
        cornerRadius: CGFloat
    ) -> some View {
        if isEditingQuickSites {
            quickSiteTileContent(site, isWide: isWide, tileSize: tileSize, cornerRadius: cornerRadius)
                .draggable(site.id) {
                    siteLabel(site, isWide: isWide, tileSize: tileSize, cornerRadius: cornerRadius)
                        .frame(width: isWide ? 108 : 88)
                        .padding(10)
                        .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 16))
                }
                .dropDestination(for: String.self) { ids, _ in
                    guard let sourceID = ids.first, sourceID != site.id else { return false }
                    onMove(sourceID, site.id)
                    return true
                }
        } else {
            quickSiteTileContent(site, isWide: isWide, tileSize: tileSize, cornerRadius: cornerRadius)
                .highPriorityGesture(
                    LongPressGesture(minimumDuration: 0.45).onEnded { _ in
                        withAnimation(.easeInOut(duration: 0.18)) {
                            isEditingQuickSites = true
                        }
                    }
                )
        }
    }

    private func quickSiteTileContent(
        _ site: QuickSite,
        isWide: Bool,
        tileSize: CGFloat,
        cornerRadius: CGFloat
    ) -> some View {
        ZStack(alignment: .topTrailing) {
            Button {
                if isEditingQuickSites {
                    onEdit(site)
                } else {
                    onOpen(site.url)
                }
            } label: {
                siteLabel(site, isWide: isWide, tileSize: tileSize, cornerRadius: cornerRadius)
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("quick-site-\(site.id)")

            if isEditingQuickSites {
                Button(role: .destructive) {
                    onRemove(site)
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundStyle(DesignTokens.contentBackground)
                        .frame(width: 24, height: 24)
                        .background(DesignTokens.danger, in: Circle())
                }
                .offset(x: 4, y: -4)
                .accessibilityLabel("移除 \(site.title)")
                .accessibilityIdentifier("quick-site-remove-\(site.id)")
            }
        }
        .accessibilityAction(named: "编辑") { onEdit(site) }
        .accessibilityAction(named: "移除") { onRemove(site) }
    }

    private func siteLabel(
        _ site: QuickSite,
        isWide: Bool,
        tileSize: CGFloat,
        cornerRadius: CGFloat
    ) -> some View {
        let colorIndex = ((site.colorIndex % tileColors.count) + tileColors.count) % tileColors.count
        return VStack(spacing: isWide ? 10 : 8) {
            if let image = siteIcons[URLPolicy.rawHost(site.url)] {
                SiteIconThumbnail(
                    image: image,
                    size: tileSize,
                    cornerRadius: cornerRadius,
                    background: settings.homeBackgroundEnabled ? DesignTokens.homeTileBackground : DesignTokens.surfacePanel,
                    contentMode: .fill
                )
            } else if let theme = QuickSiteSemanticPolicy.theme(title: site.title, url: site.url) {
                Image(systemName: theme.systemImageName)
                    .font(.system(size: isWide ? 24 : 19, weight: .semibold))
                    .foregroundStyle(DesignTokens.homeTextPrimary)
                    .frame(width: tileSize, height: tileSize)
                    .background(
                        Color(hex: theme.backgroundHex),
                        in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    )
            } else {
                Text(site.badge)
                    .font(.system(size: isWide ? 23 : 18, weight: .semibold))
                    .foregroundStyle(DesignTokens.siteTileForegroundColors[colorIndex])
                    .frame(width: tileSize, height: tileSize)
                    .background(tileColors[colorIndex], in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            }
            Text(site.title)
                .font(.system(size: isWide ? 14 : 13))
                .foregroundStyle(primaryText)
                .lineLimit(1)
        }
    }

    @ViewBuilder
    private func background(isLandscape: Bool) -> some View {
        if !settings.homeBackgroundEnabled {
            DesignTokens.pageBackground
        } else {
            enabledBackground(isLandscape: isLandscape)
        }
    }

    @ViewBuilder
    private func enabledBackground(isLandscape: Bool) -> some View {
        switch settings.homeBackgroundStyle {
        case .plain:
            DesignTokens.pageBackground
        case .forest, .dusk, .ocean:
            if let image = HomeBackgroundPresetImageStore.image(
                portrait: settings.homePortraitPreset,
                landscape: settings.homeLandscapePreset,
                isLandscape: isLandscape
            ) {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFill()
                    .clipped()
            } else {
                DesignTokens.homeBackgroundFallback
            }
        case .daily, .custom:
            if let backgroundImage {
                Image(uiImage: backgroundImage)
                    .resizable()
                    .scaledToFill()
            } else {
                DesignTokens.homeBackgroundFallback
            }
        }
    }

    private var primaryText: Color {
        settings.homeBackgroundEnabled ? DesignTokens.homeTextPrimary : DesignTokens.textPrimary
    }
}
