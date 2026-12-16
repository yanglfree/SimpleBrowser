import SwiftUI

// MARK: - Sheet Scaffold & Header

/// Shared HarmonyOS-aligned sheet and full-page container that suppresses stock iOS navigation chrome.
struct HarmonySheetScaffold<HeaderTrailing: View, Content: View>: View {
    let title: String
    let subtitle: String?
    let titleSize: CGFloat
    let showsHandle: Bool
    let showsBackArrow: Bool
    let showsBottomDivider: Bool
    let background: Color
    let headerHorizontalPadding: CGFloat
    let closeAccessibilityIdentifier: String?
    let closeAccessibilityLabel: String?
    let onClose: (() -> Void)?
    @ViewBuilder let headerTrailing: () -> HeaderTrailing
    @ViewBuilder let content: () -> Content

    init(
        title: String,
        subtitle: String? = nil,
        titleSize: CGFloat = 20,
        showsHandle: Bool = false,
        showsBackArrow: Bool = false,
        showsBottomDivider: Bool = false,
        background: Color = DesignTokens.pageBackground,
        headerHorizontalPadding: CGFloat = 20,
        closeAccessibilityIdentifier: String? = nil,
        closeAccessibilityLabel: String? = nil,
        onClose: (() -> Void)? = nil,
        @ViewBuilder headerTrailing: @escaping () -> HeaderTrailing,
        @ViewBuilder content: @escaping () -> Content
    ) {
        self.title = title
        self.subtitle = subtitle
        self.titleSize = titleSize
        self.showsHandle = showsHandle
        self.showsBackArrow = showsBackArrow
        self.showsBottomDivider = showsBottomDivider
        self.background = background
        self.headerHorizontalPadding = headerHorizontalPadding
        self.closeAccessibilityIdentifier = closeAccessibilityIdentifier
        self.closeAccessibilityLabel = closeAccessibilityLabel
        self.onClose = onClose
        self.headerTrailing = headerTrailing
        self.content = content
    }

    var body: some View {
        VStack(spacing: 0) {
            if showsHandle {
                Capsule()
                    .fill(DesignTokens.handle)
                    .frame(width: 36, height: 4)
                    .padding(.top, 10)
                    .padding(.bottom, 4)
                    .accessibilityHidden(true)
            }

            HarmonySheetHeader(
                title: title,
                subtitle: subtitle,
                titleSize: titleSize,
                showsBackArrow: showsBackArrow,
                showsBottomDivider: showsBottomDivider,
                horizontalPadding: headerHorizontalPadding,
                topPadding: showsHandle ? 8 : 16,
                closeAccessibilityIdentifier: closeAccessibilityIdentifier,
                closeAccessibilityLabel: closeAccessibilityLabel,
                onClose: onClose,
                trailing: headerTrailing
            )

            content()
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(background.ignoresSafeArea())
        .toolbar(.hidden, for: .navigationBar)
    }
}

extension HarmonySheetScaffold where HeaderTrailing == EmptyView {
    init(
        title: String,
        subtitle: String? = nil,
        titleSize: CGFloat = 20,
        showsHandle: Bool = false,
        showsBackArrow: Bool = false,
        showsBottomDivider: Bool = false,
        background: Color = DesignTokens.pageBackground,
        headerHorizontalPadding: CGFloat = 20,
        closeAccessibilityIdentifier: String? = nil,
        closeAccessibilityLabel: String? = nil,
        onClose: (() -> Void)? = nil,
        @ViewBuilder content: @escaping () -> Content
    ) {
        self.init(
            title: title,
            subtitle: subtitle,
            titleSize: titleSize,
            showsHandle: showsHandle,
            showsBackArrow: showsBackArrow,
            showsBottomDivider: showsBottomDivider,
            background: background,
            headerHorizontalPadding: headerHorizontalPadding,
            closeAccessibilityIdentifier: closeAccessibilityIdentifier,
            closeAccessibilityLabel: closeAccessibilityLabel,
            onClose: onClose,
            headerTrailing: { EmptyView() },
            content: content
        )
    }
}

/// Shared sheet/page header matching HarmonyOS 20pt sheet / 24pt page hierarchy.
struct HarmonySheetHeader<Trailing: View>: View {
    let title: String
    let subtitle: String?
    let titleSize: CGFloat
    let showsBackArrow: Bool
    let showsBottomDivider: Bool
    let horizontalPadding: CGFloat
    let topPadding: CGFloat
    let bottomPadding: CGFloat
    let closeAccessibilityIdentifier: String?
    let closeAccessibilityLabel: String?
    let onClose: (() -> Void)?
    @ViewBuilder let trailing: () -> Trailing

    init(
        title: String,
        subtitle: String? = nil,
        titleSize: CGFloat = 20,
        showsBackArrow: Bool = false,
        showsBottomDivider: Bool = false,
        horizontalPadding: CGFloat = 20,
        topPadding: CGFloat = 14,
        bottomPadding: CGFloat = 12,
        closeAccessibilityIdentifier: String? = nil,
        closeAccessibilityLabel: String? = nil,
        onClose: (() -> Void)? = nil,
        @ViewBuilder trailing: @escaping () -> Trailing
    ) {
        self.title = title
        self.subtitle = subtitle
        self.titleSize = titleSize
        self.showsBackArrow = showsBackArrow
        self.showsBottomDivider = showsBottomDivider
        self.horizontalPadding = horizontalPadding
        self.topPadding = topPadding
        self.bottomPadding = bottomPadding
        self.closeAccessibilityIdentifier = closeAccessibilityIdentifier
        self.closeAccessibilityLabel = closeAccessibilityLabel
        self.onClose = onClose
        self.trailing = trailing
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                if showsBackArrow, let onClose {
                    Button(action: onClose) {
                        Image(systemName: "arrow.left")
                            .font(.system(size: 19, weight: .medium))
                            .foregroundStyle(DesignTokens.textPrimary)
                            .frame(width: 36, height: 36)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(closeAccessibilityLabel ?? "返回")
                    .harmonyAccessibilityIdentifier(closeAccessibilityIdentifier)
                }

                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.system(size: titleSize, weight: .semibold))
                        .foregroundStyle(DesignTokens.textPrimary)
                        .lineLimit(1)
                    if let subtitle, !subtitle.isEmpty {
                        Text(subtitle)
                            .font(.system(size: 12.5))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .lineLimit(1)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                trailing()

                if !showsBackArrow, let onClose {
                    Button(action: onClose) {
                        Image(systemName: "xmark")
                            .font(.system(size: 13, weight: .semibold))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .frame(width: 34, height: 34)
                            .background(DesignTokens.surfaceSubtle, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(closeAccessibilityLabel ?? "关闭")
                    .harmonyAccessibilityIdentifier(closeAccessibilityIdentifier)
                }
            }
            .padding(.horizontal, horizontalPadding)
            .padding(.top, topPadding)
            .padding(.bottom, bottomPadding)

            if showsBottomDivider {
                HarmonyRowDivider()
            }
        }
    }
}

extension HarmonySheetHeader where Trailing == EmptyView {
    init(
        title: String,
        subtitle: String? = nil,
        titleSize: CGFloat = 20,
        showsBackArrow: Bool = false,
        showsBottomDivider: Bool = false,
        horizontalPadding: CGFloat = 20,
        topPadding: CGFloat = 14,
        bottomPadding: CGFloat = 12,
        closeAccessibilityIdentifier: String? = nil,
        closeAccessibilityLabel: String? = nil,
        onClose: (() -> Void)? = nil
    ) {
        self.init(
            title: title,
            subtitle: subtitle,
            titleSize: titleSize,
            showsBackArrow: showsBackArrow,
            showsBottomDivider: showsBottomDivider,
            horizontalPadding: horizontalPadding,
            topPadding: topPadding,
            bottomPadding: bottomPadding,
            closeAccessibilityIdentifier: closeAccessibilityIdentifier,
            closeAccessibilityLabel: closeAccessibilityLabel,
            onClose: onClose,
            trailing: { EmptyView() }
        )
    }
}

// MARK: - Section Cards, Labels & Dividers

struct HarmonyGroupLabel: View {
    let text: String
    let topPadding: CGFloat

    init(_ text: String, topPadding: CGFloat = 20) {
        self.text = text
        self.topPadding = topPadding
    }

    var body: some View {
        Text(text)
            .font(.system(size: 12.5))
            .foregroundStyle(DesignTokens.textSecondary)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 4)
            .padding(.top, topPadding)
            .padding(.bottom, 8)
    }
}

struct HarmonySectionCard<Content: View>: View {
    let cornerRadius: CGFloat
    let horizontalPadding: CGFloat
    let verticalPadding: CGFloat
    let background: Color
    @ViewBuilder let content: () -> Content

    init(
        cornerRadius: CGFloat = 20,
        horizontalPadding: CGFloat = 18,
        verticalPadding: CGFloat = 0,
        background: Color = DesignTokens.surfacePanel,
        @ViewBuilder content: @escaping () -> Content
    ) {
        self.cornerRadius = cornerRadius
        self.horizontalPadding = horizontalPadding
        self.verticalPadding = verticalPadding
        self.background = background
        self.content = content
    }

    var body: some View {
        VStack(spacing: 0) {
            content()
        }
        .padding(.horizontal, horizontalPadding)
        .padding(.vertical, verticalPadding)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            background,
            in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        )
        .overlay(
            RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                .stroke(DesignTokens.border, lineWidth: 1)
        )
    }
}

struct HarmonySectionFooter: View {
    let text: String

    init(_ text: String) {
        self.text = text
    }

    var body: some View {
        Text(text)
            .font(.system(size: 12))
            .foregroundStyle(DesignTokens.textSecondary)
            .lineSpacing(3)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 4)
            .padding(.top, 6)
    }
}

struct HarmonyRowDivider: View {
    let inset: CGFloat
    let color: Color

    init(inset: CGFloat = 0, color: Color = DesignTokens.border) {
        self.inset = inset
        self.color = color
    }

    var body: some View {
        Rectangle()
            .fill(color)
            .frame(height: 1)
            .padding(.leading, inset)
    }
}

// MARK: - Buttons

enum HarmonySecondaryButtonRole {
    case standard
    case destructive
    case outline
}

struct HarmonyPrimaryButton: View {
    let title: String
    let isLoading: Bool
    let isDisabled: Bool
    let height: CGFloat
    let cornerRadius: CGFloat
    let maxWidth: CGFloat?
    let action: () -> Void

    init(
        title: String,
        isLoading: Bool = false,
        isDisabled: Bool = false,
        height: CGFloat = 48,
        cornerRadius: CGFloat = 14,
        maxWidth: CGFloat? = .infinity,
        action: @escaping () -> Void
    ) {
        self.title = title
        self.isLoading = isLoading
        self.isDisabled = isDisabled
        self.height = height
        self.cornerRadius = cornerRadius
        self.maxWidth = maxWidth
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                if isLoading {
                    ProgressView()
                        .controlSize(.small)
                        .tint(isDisabled ? DesignTokens.textSecondary : DesignTokens.accentForeground)
                }
                Text(title)
                    .font(.system(size: 15, weight: .semibold))
                    .lineLimit(1)
            }
            .foregroundStyle(isDisabled ? DesignTokens.textSecondary : DesignTokens.accentForeground)
            .frame(maxWidth: maxWidth)
            .frame(height: height)
            .padding(.horizontal, maxWidth == nil ? 18 : 0)
            .background(
                isDisabled ? DesignTokens.surfaceSubtle : DesignTokens.accentFill,
                in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
            )
            .contentShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(isDisabled || isLoading)
    }
}

struct HarmonySecondaryButton: View {
    let title: String
    let role: HarmonySecondaryButtonRole
    let isDisabled: Bool
    let height: CGFloat
    let cornerRadius: CGFloat
    let maxWidth: CGFloat?
    let action: () -> Void

    init(
        title: String,
        role: HarmonySecondaryButtonRole = .standard,
        isDisabled: Bool = false,
        height: CGFloat = 46,
        cornerRadius: CGFloat = 14,
        maxWidth: CGFloat? = .infinity,
        action: @escaping () -> Void
    ) {
        self.title = title
        self.role = role
        self.isDisabled = isDisabled
        self.height = height
        self.cornerRadius = cornerRadius
        self.maxWidth = maxWidth
        self.action = action
    }

    private var foregroundColor: Color {
        if isDisabled {
            return DesignTokens.textSecondary
        }
        switch role {
        case .standard, .outline:
            return DesignTokens.textPrimary
        case .destructive:
            return DesignTokens.danger
        }
    }

    private var backgroundColor: Color {
        role == .outline ? DesignTokens.surfacePanel : DesignTokens.surfaceSubtle
    }

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 15, weight: .medium))
                .foregroundStyle(foregroundColor)
                .lineLimit(1)
                .frame(maxWidth: maxWidth)
                .frame(height: height)
                .padding(.horizontal, maxWidth == nil ? 16 : 0)
                .background(
                    backgroundColor,
                    in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                )
                .overlay {
                    if role == .outline {
                        RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                            .stroke(DesignTokens.border, lineWidth: 1)
                    }
                }
                .contentShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(isDisabled)
        .opacity(isDisabled ? 0.55 : 1)
    }
}

struct HarmonyCapsuleButton: View {
    let title: String
    let systemImage: String?
    let isActive: Bool
    let height: CGFloat
    let action: () -> Void

    init(
        title: String,
        systemImage: String? = nil,
        isActive: Bool = false,
        height: CGFloat = 34,
        action: @escaping () -> Void
    ) {
        self.title = title
        self.systemImage = systemImage
        self.isActive = isActive
        self.height = height
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                if let systemImage {
                    Image(systemName: systemImage)
                        .font(.system(size: 12, weight: .medium))
                }
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .lineLimit(1)
            }
            .foregroundStyle(isActive ? DesignTokens.accentForeground : DesignTokens.textPrimary)
            .padding(.horizontal, 12)
            .frame(height: height)
            .background(
                isActive ? DesignTokens.accentFill : DesignTokens.surfaceSubtle,
                in: Capsule()
            )
            .overlay {
                if !isActive {
                    Capsule()
                        .stroke(DesignTokens.border, lineWidth: 1)
                }
            }
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
    }
}

// MARK: - Segmented Control

struct HarmonySegmentedOption<Selection: Hashable>: Identifiable {
    let value: Selection
    let title: String
    let accessibilityIdentifier: String?

    var id: Selection { value }

    init(
        value: Selection,
        title: String,
        accessibilityIdentifier: String? = nil
    ) {
        self.value = value
        self.title = title
        self.accessibilityIdentifier = accessibilityIdentifier
    }
}

enum HarmonySegmentedStyle {
    case standard
    case accent
}

struct HarmonySegmentedControl<Selection: Hashable>: View {
    @Binding var selection: Selection
    let options: [HarmonySegmentedOption<Selection>]
    let style: HarmonySegmentedStyle
    let height: CGFloat

    init(
        selection: Binding<Selection>,
        options: [HarmonySegmentedOption<Selection>],
        style: HarmonySegmentedStyle = .standard,
        height: CGFloat = 44
    ) {
        self._selection = selection
        self.options = options
        self.style = style
        self.height = height
    }

    init(
        selection: Binding<Selection>,
        options: [(Selection, String)],
        style: HarmonySegmentedStyle = .standard,
        height: CGFloat = 44
    ) {
        self.init(
            selection: selection,
            options: options.map { HarmonySegmentedOption(value: $0.0, title: $0.1) },
            style: style,
            height: height
        )
    }

    var body: some View {
        HStack(spacing: 4) {
            ForEach(options) { option in
                let isSelected = selection == option.value
                Button {
                    withAnimation(.easeInOut(duration: 0.16)) {
                        selection = option.value
                    }
                } label: {
                    Text(option.title)
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(textColor(isSelected: isSelected))
                        .lineLimit(1)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background {
                            if isSelected {
                                RoundedRectangle(cornerRadius: 11, style: .continuous)
                                    .fill(selectedFill)
                                    .overlay {
                                        if style == .standard {
                                            RoundedRectangle(cornerRadius: 11, style: .continuous)
                                                .stroke(DesignTokens.border, lineWidth: 1)
                                        }
                                    }
                                    .shadow(
                                        color: style == .standard ? DesignTokens.shadowSoft : .clear,
                                        radius: 4,
                                        x: 0,
                                        y: 1
                                    )
                            }
                        }
                        .contentShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(isSelected ? .isSelected : [])
                .harmonyAccessibilityIdentifier(option.accessibilityIdentifier)
            }
        }
        .padding(3)
        .frame(height: height)
        .background(
            DesignTokens.surfaceSubtle,
            in: RoundedRectangle(cornerRadius: 14, style: .continuous)
        )
    }

    private var selectedFill: Color {
        style == .accent ? DesignTokens.accentFill : DesignTokens.surfacePanel
    }

    private func textColor(isSelected: Bool) -> Color {
        guard isSelected else {
            return DesignTokens.textSecondary
        }
        return style == .accent ? DesignTokens.accentForeground : DesignTokens.textPrimary
    }
}

// MARK: - Themed List Modifier

struct HarmonyThemedListModifier: ViewModifier {
    let background: Color

    func body(content: Content) -> some View {
        content
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
            .background(background)
    }
}

extension View {
    func harmonyThemedList(background: Color = DesignTokens.pageBackground) -> some View {
        modifier(HarmonyThemedListModifier(background: background))
    }

    func harmonyListRow(
        isLast: Bool = false,
        background: Color = DesignTokens.surfacePanel,
        horizontalInset: CGFloat = 20,
        dividerInset: CGFloat = 0
    ) -> some View {
        self
            .listRowBackground(background)
            .listRowSeparator(.hidden)
            .listRowInsets(EdgeInsets(top: 0, leading: horizontalInset, bottom: 0, trailing: horizontalInset))
            .overlay(alignment: .bottom) {
                if !isLast {
                    HarmonyRowDivider(inset: dividerInset)
                }
            }
    }

    func harmonyInputField(
        height: CGFloat = 46,
        cornerRadius: CGFloat = 12,
        horizontalPadding: CGFloat = 14
    ) -> some View {
        self
            .font(.system(size: 15))
            .foregroundStyle(DesignTokens.textPrimary)
            .tint(DesignTokens.accent)
            .padding(.horizontal, horizontalPadding)
            .frame(height: height)
            .background(
                DesignTokens.surfaceSubtle,
                in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
            )
    }
}

// MARK: - Toggles

/// Replica of HarmonyOS `AppSwitch` (46x28 track, 24x24 knob, 180ms transition).
struct HarmonyToggleStyle: ToggleStyle {
    @Environment(\.isEnabled) private var isEnabled
    let labelColor: Color
    let minHeight: CGFloat

    init(labelColor: Color = DesignTokens.textPrimary, minHeight: CGFloat = 48) {
        self.labelColor = labelColor
        self.minHeight = minHeight
    }

    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 12) {
            configuration.label
                .font(.system(size: 15))
                .foregroundStyle(labelColor)
                .frame(maxWidth: .infinity, alignment: .leading)

            ZStack(alignment: configuration.isOn ? .trailing : .leading) {
                Capsule()
                    .fill(configuration.isOn ? DesignTokens.accentFill : DesignTokens.switchTrackOff)
                    .frame(width: 46, height: 28)

                Circle()
                    .fill(configuration.isOn ? DesignTokens.switchKnob : DesignTokens.switchKnobOff)
                    .frame(width: 24, height: 24)
                    .shadow(
                        color: configuration.isOn ? .clear : DesignTokens.shadowSoft,
                        radius: 3,
                        x: 0,
                        y: 1
                    )
                    .padding(2)
            }
            .animation(.easeInOut(duration: 0.18), value: configuration.isOn)
            .frame(width: 48, height: 44)
        }
        .frame(minHeight: minHeight)
        .contentShape(Rectangle())
        .opacity(isEnabled ? 1 : 0.45)
        .onTapGesture {
            configuration.isOn.toggle()
        }
    }
}

extension ToggleStyle where Self == HarmonyToggleStyle {
    static var harmony: HarmonyToggleStyle {
        HarmonyToggleStyle()
    }

    static func harmony(labelColor: Color, minHeight: CGFloat = 48) -> HarmonyToggleStyle {
        HarmonyToggleStyle(labelColor: labelColor, minHeight: minHeight)
    }
}

/// 20x20 rounded-5 checkbox style for consent/agreement flows.
struct HarmonyCheckboxToggleStyle: ToggleStyle {
    @Environment(\.isEnabled) private var isEnabled
    let labelColor: Color

    init(labelColor: Color = DesignTokens.textPrimary) {
        self.labelColor = labelColor
    }

    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 10) {
            ZStack {
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .fill(configuration.isOn ? DesignTokens.accentFill : Color.clear)
                    .frame(width: 20, height: 20)
                    .overlay(
                        RoundedRectangle(cornerRadius: 5, style: .continuous)
                            .stroke(
                                configuration.isOn ? DesignTokens.accentFill : DesignTokens.border,
                                lineWidth: 1.5
                            )
                    )

                if configuration.isOn {
                    Image(systemName: "checkmark")
                        .font(.system(size: 11, weight: .bold))
                        .foregroundStyle(DesignTokens.accentForeground)
                }
            }
            .animation(.easeInOut(duration: 0.14), value: configuration.isOn)

            configuration.label
                .font(.system(size: 13))
                .foregroundStyle(labelColor)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
        .frame(minHeight: 44)
        .contentShape(Rectangle())
        .opacity(isEnabled ? 1 : 0.45)
        .onTapGesture {
            configuration.isOn.toggle()
        }
    }
}

extension ToggleStyle where Self == HarmonyCheckboxToggleStyle {
    static var harmonyCheckbox: HarmonyCheckboxToggleStyle {
        HarmonyCheckboxToggleStyle()
    }

    static func harmonyCheckbox(labelColor: Color) -> HarmonyCheckboxToggleStyle {
        HarmonyCheckboxToggleStyle(labelColor: labelColor)
    }
}

// MARK: - Search, Rows & Empty State

struct HarmonySearchField: View {
    @Binding var text: String
    let placeholder: String
    let identifier: String?
    let height: CGFloat
    let cornerRadius: CGFloat
    let background: Color

    init(
        text: Binding<String>,
        placeholder: String = "搜索",
        identifier: String? = nil,
        height: CGFloat = 44,
        cornerRadius: CGFloat = 12,
        background: Color = DesignTokens.surfaceSubtle
    ) {
        self._text = text
        self.placeholder = placeholder
        self.identifier = identifier
        self.height = height
        self.cornerRadius = cornerRadius
        self.background = background
    }

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 14))
                .foregroundStyle(DesignTokens.textSecondary)

            TextField(placeholder, text: $text)
                .font(.system(size: 15))
                .foregroundStyle(DesignTokens.textPrimary)
                .tint(DesignTokens.accent)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .harmonyAccessibilityIdentifier(identifier)

            if !text.isEmpty {
                Button {
                    text = ""
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 14))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("清除搜索")
            }
        }
        .padding(.horizontal, 12)
        .frame(height: height)
        .background(background, in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
    }
}

struct HarmonyDisclosureRow: View {
    let title: String
    let subtitle: String?
    let value: String?
    let systemImage: String?
    let titleColor: Color
    let valueColor: Color
    let showsChevron: Bool
    let minHeight: CGFloat
    let action: () -> Void

    init(
        title: String,
        subtitle: String? = nil,
        value: String? = nil,
        systemImage: String? = nil,
        titleColor: Color = DesignTokens.textPrimary,
        valueColor: Color = DesignTokens.textSecondary,
        showsChevron: Bool = true,
        minHeight: CGFloat = 56,
        action: @escaping () -> Void
    ) {
        self.title = title
        self.subtitle = subtitle
        self.value = value
        self.systemImage = systemImage
        self.titleColor = titleColor
        self.valueColor = valueColor
        self.showsChevron = showsChevron
        self.minHeight = minHeight
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: 12) {
                if let systemImage {
                    Image(systemName: systemImage)
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(titleColor)
                }

                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.system(size: 15))
                        .foregroundStyle(titleColor)
                        .lineLimit(1)
                    if let subtitle, !subtitle.isEmpty {
                        Text(subtitle)
                            .font(.system(size: 12))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .lineLimit(2)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                if let value, !value.isEmpty {
                    Text(value)
                        .font(.system(size: 13.5))
                        .foregroundStyle(valueColor)
                        .lineLimit(1)
                }

                if showsChevron {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(DesignTokens.textSecondary)
                }
            }
            .frame(minHeight: minHeight)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

struct HarmonyMenuRow<MenuContent: View>: View {
    let title: String
    let subtitle: String?
    let value: String
    let titleColor: Color
    let valueColor: Color
    let minHeight: CGFloat
    @ViewBuilder let menuContent: () -> MenuContent

    init(
        title: String,
        subtitle: String? = nil,
        value: String,
        titleColor: Color = DesignTokens.textPrimary,
        valueColor: Color = DesignTokens.textSecondary,
        minHeight: CGFloat = 56,
        @ViewBuilder menuContent: @escaping () -> MenuContent
    ) {
        self.title = title
        self.subtitle = subtitle
        self.value = value
        self.titleColor = titleColor
        self.valueColor = valueColor
        self.minHeight = minHeight
        self.menuContent = menuContent
    }

    var body: some View {
        Menu {
            menuContent()
        } label: {
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title)
                        .font(.system(size: 15))
                        .foregroundStyle(titleColor)
                        .lineLimit(1)
                    if let subtitle, !subtitle.isEmpty {
                        Text(subtitle)
                            .font(.system(size: 12))
                            .foregroundStyle(DesignTokens.textSecondary)
                            .lineLimit(2)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                Text(value)
                    .font(.system(size: 13.5))
                    .foregroundStyle(valueColor)
                    .lineLimit(1)

                Image(systemName: "chevron.right")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(DesignTokens.textSecondary)
            }
            .frame(minHeight: minHeight)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .tint(DesignTokens.accent)
    }
}

enum HarmonyStepperStyle {
    case plusMinus
    case chevrons
}

struct HarmonyCountStepperRow: View {
    let title: String
    let subtitle: String?
    let valueText: String
    let canDecrement: Bool
    let canIncrement: Bool
    let style: HarmonyStepperStyle
    let foregroundColor: Color
    let buttonBackground: Color
    let minHeight: CGFloat
    let decrementIdentifier: String?
    let incrementIdentifier: String?
    let onDecrement: () -> Void
    let onIncrement: () -> Void

    init(
        title: String,
        subtitle: String? = nil,
        valueText: String,
        canDecrement: Bool,
        canIncrement: Bool,
        style: HarmonyStepperStyle = .plusMinus,
        foregroundColor: Color = DesignTokens.textPrimary,
        buttonBackground: Color = DesignTokens.surfaceSubtle,
        minHeight: CGFloat = 56,
        decrementIdentifier: String? = nil,
        incrementIdentifier: String? = nil,
        onDecrement: @escaping () -> Void,
        onIncrement: @escaping () -> Void
    ) {
        self.title = title
        self.subtitle = subtitle
        self.valueText = valueText
        self.canDecrement = canDecrement
        self.canIncrement = canIncrement
        self.style = style
        self.foregroundColor = foregroundColor
        self.buttonBackground = buttonBackground
        self.minHeight = minHeight
        self.decrementIdentifier = decrementIdentifier
        self.incrementIdentifier = incrementIdentifier
        self.onDecrement = onDecrement
        self.onIncrement = onIncrement
    }

    init(
        title: String,
        subtitle: String? = nil,
        value: Binding<Int>,
        range: ClosedRange<Int>,
        step: Int = 1,
        unit: String = "",
        style: HarmonyStepperStyle = .plusMinus,
        foregroundColor: Color = DesignTokens.textPrimary,
        buttonBackground: Color = DesignTokens.surfaceSubtle,
        minHeight: CGFloat = 56,
        decrementIdentifier: String? = nil,
        incrementIdentifier: String? = nil
    ) {
        let clampedStep = max(1, step)
        self.init(
            title: title,
            subtitle: subtitle,
            valueText: "\(value.wrappedValue)\(unit)",
            canDecrement: value.wrappedValue > range.lowerBound,
            canIncrement: value.wrappedValue < range.upperBound,
            style: style,
            foregroundColor: foregroundColor,
            buttonBackground: buttonBackground,
            minHeight: minHeight,
            decrementIdentifier: decrementIdentifier,
            incrementIdentifier: incrementIdentifier,
            onDecrement: {
                value.wrappedValue = max(range.lowerBound, value.wrappedValue - clampedStep)
            },
            onIncrement: {
                value.wrappedValue = min(range.upperBound, value.wrappedValue + clampedStep)
            }
        )
    }

    var body: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 15))
                    .foregroundStyle(foregroundColor)
                    .lineLimit(1)
                if let subtitle, !subtitle.isEmpty {
                    Text(subtitle)
                        .font(.system(size: 12))
                        .foregroundStyle(DesignTokens.textSecondary)
                        .lineLimit(2)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            HStack(spacing: 6) {
                stepButton(
                    systemName: style == .chevrons ? "chevron.left" : "minus",
                    enabled: canDecrement,
                    accessibilityLabel: "减少\(title)",
                    identifier: decrementIdentifier,
                    action: onDecrement
                )

                Text(valueText)
                    .font(.system(size: 14, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(foregroundColor)
                    .frame(minWidth: 32)
                    .multilineTextAlignment(.center)

                stepButton(
                    systemName: style == .chevrons ? "chevron.right" : "plus",
                    enabled: canIncrement,
                    accessibilityLabel: "增加\(title)",
                    identifier: incrementIdentifier,
                    action: onIncrement
                )
            }
        }
        .frame(minHeight: minHeight)
    }

    private func stepButton(
        systemName: String,
        enabled: Bool,
        accessibilityLabel: String,
        identifier: String?,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            Image(systemName: systemName)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(foregroundColor)
                .frame(width: 30, height: 30)
                .background(buttonBackground, in: Circle())
                .frame(width: 36, height: 44)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(!enabled)
        .opacity(enabled ? 1 : 0.35)
        .accessibilityLabel(accessibilityLabel)
        .harmonyAccessibilityIdentifier(identifier)
    }
}

struct HarmonyEmptyState: View {
    let title: String
    let systemImage: String
    let message: String?
    let topPadding: CGFloat
    let actionTitle: String?
    let action: (() -> Void)?

    init(
        title: String,
        systemImage: String,
        message: String? = nil,
        topPadding: CGFloat = 48,
        actionTitle: String? = nil,
        action: (() -> Void)? = nil
    ) {
        self.title = title
        self.systemImage = systemImage
        self.message = message
        self.topPadding = topPadding
        self.actionTitle = actionTitle
        self.action = action
    }

    var body: some View {
        VStack(spacing: 10) {
            Image(systemName: systemImage)
                .font(.system(size: 28, weight: .regular))
                .foregroundStyle(DesignTokens.textSecondary)

            Text(title)
                .font(.system(size: 15, weight: .medium))
                .foregroundStyle(DesignTokens.textSecondary)
                .multilineTextAlignment(.center)

            if let message, !message.isEmpty {
                Text(message)
                    .font(.system(size: 13))
                    .foregroundStyle(DesignTokens.textSecondary)
                    .multilineTextAlignment(.center)
                    .lineSpacing(2)
            }

            if let actionTitle, let action {
                HarmonyCapsuleButton(title: actionTitle, isActive: false, action: action)
                    .padding(.top, 4)
            }
        }
        .padding(.horizontal, 24)
        .padding(.top, topPadding)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
    }
}

// MARK: - Helpers

private extension View {
    @ViewBuilder
    func harmonyAccessibilityIdentifier(_ identifier: String?) -> some View {
        if let identifier, !identifier.isEmpty {
            self.accessibilityIdentifier(identifier)
        } else {
            self
        }
    }
}
