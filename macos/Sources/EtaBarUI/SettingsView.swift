import AppKit
import EtaBarCore
import SwiftUI

/// Clean Obsidian Ceramic-compatible Settings window covering Login Item, Dock management,
/// interface language, HUD placement/timing preferences, live diagnostics, and MCP setup snippets.
public struct SettingsView: View {
    @Bindable public var store: HudStore
    @Bindable public var loginItem: LoginItemManager
    public let diagnostics: IntegrationDiagnostics
    public let resolvedCommand: CliCommand?
    public let onRefreshDiagnostics: () -> Void

    @State private var selectedTab: SettingsTab
    @State private var selectedClient: McpClientTarget = .claudeCode
    @State private var copiedClient: McpClientTarget?

    private static let stallMinuteOptions = [1, 2, 3, 5, 10, 15, 30]
    private static let noticeSecondOptions = [3.0, 5.0, 8.0, 10.0]

    private var lang: ResolvedLanguage {
        store.resolvedLanguage
    }

    private var isZh: Bool {
        lang == .simplifiedChinese
    }

    public init(
        store: HudStore,
        loginItem: LoginItemManager,
        diagnostics: IntegrationDiagnostics,
        resolvedCommand: CliCommand? = nil,
        initialTab: SettingsTab = .general,
        onRefreshDiagnostics: @escaping () -> Void = {}
    ) {
        self.store = store
        self.loginItem = loginItem
        self.diagnostics = diagnostics
        self.resolvedCommand = resolvedCommand
        self._selectedTab = State(initialValue: initialTab)
        self.onRefreshDiagnostics = onRefreshDiagnostics
    }

    public var body: some View {
        VStack(spacing: 0) {
            headerBar

            Rectangle()
                .fill(DesignTokens.dividerHairline)
                .frame(height: 1)

            Group {
                switch selectedTab {
                case .general:
                    generalTabContent
                case .appearance:
                    appearanceTabContent
                case .integrations:
                    integrationsTabContent
                }
            }
            .padding(20)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .frame(width: 596, height: 600)
        .background(Color(hex: 0x0B0D11))
        .preferredColorScheme(.dark)
    }

    // MARK: - Header & Tab Bar

    private var headerBar: some View {
        HStack(spacing: 12) {
            SettingsEmblemView()

            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 6) {
                    Text("eta-bar")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(DesignTokens.inkPrimary)

                    Text("v0.2.0")
                        .font(.system(size: 10.5, weight: .medium).monospacedDigit())
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(
                            Capsule(style: .continuous)
                                .fill(Color.white.opacity(0.08))
                        )
                }

                Text(UiStrings.headerSubtitle(lang))
                    .font(.system(size: 11))
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .lineLimit(1)
                    .fixedSize(horizontal: true, vertical: false)
            }

            Spacer(minLength: 8)

            HStack(spacing: 2) {
                ForEach(SettingsTab.allCases) { tab in
                    Button {
                        selectedTab = tab
                    } label: {
                        Text(tab.title(in: lang))
                            .font(.system(size: 11.5, weight: selectedTab == tab ? .semibold : .medium))
                            .foregroundStyle(selectedTab == tab ? DesignTokens.inkPrimary : DesignTokens.inkSecondary)
                            .lineLimit(1)
                            .fixedSize(horizontal: true, vertical: false)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 5)
                            .background(
                                RoundedRectangle(cornerRadius: 6, style: .continuous)
                                    .fill(selectedTab == tab ? Color.white.opacity(0.12) : Color.clear)
                            )
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(3)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(Color.black.opacity(0.55))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.10), lineWidth: 1)
            )
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 13)
        .background(DesignTokens.surfaceHudOpaque)
    }

    // MARK: - Tab 1: General

    private var generalTabContent: some View {
        VStack(alignment: .leading, spacing: 16) {
            settingsGroup(isZh ? "启动与管理" : "Startup & Management") {
                HStack(alignment: .center, spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(isZh ? "开机自动启动" : "Launch at Login")
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(DesignTokens.inkPrimary)
                        Text(loginItem.statusDescription(in: lang))
                            .font(.system(size: 11.5))
                            .foregroundStyle(
                                loginItem.lastError != nil
                                    ? DesignTokens.accentFailed
                                    : (loginItem.status == .requiresApproval ? DesignTokens.accentAttention : DesignTokens.inkSecondary)
                            )
                            .fixedSize(horizontal: false, vertical: true)
                    }

                    Spacer(minLength: 8)

                    if loginItem.status == .requiresApproval {
                        Button(isZh ? "打开系统设置" : "Open System Settings") {
                            loginItem.openSystemLoginSettings()
                        }
                        .controlSize(.small)
                    }

                    Toggle("", isOn: Binding(
                        get: { loginItem.status == .enabled || loginItem.status == .requiresApproval },
                        set: { loginItem.setEnabled($0) }
                    ))
                    .toggleStyle(.switch)
                    .labelsHidden()
                    .disabled(!loginItem.isBundledApp)
                }

                groupDivider

                toggleRow(
                    title: isZh ? "在程序坞中显示" : "Show in Dock",
                    subtitle: isZh
                        ? "在 macOS 程序坞与应用切换器中显示图标，方便打开设置或退出。"
                        : "Display eta-bar in the macOS Dock and App Switcher for quick window & quit management.",
                    isOn: $store.showInDock
                )

                groupDivider

                HStack(alignment: .center, spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(isZh ? "界面语言" : "Language")
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(DesignTokens.inkPrimary)
                        Text(isZh
                            ? "切换浮窗、菜单栏与设置面板的显示语言，支持自动跟随系统。"
                            : "Display language across the HUD, menu bar, and Settings window.")
                            .font(.system(size: 11.5))
                            .foregroundStyle(DesignTokens.inkSecondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }

                    Spacer(minLength: 8)

                    HStack(spacing: 2) {
                        ForEach(AppLanguage.allCases) { option in
                            Button {
                                store.appLanguage = option
                            } label: {
                                Text(option.segmentLabel(in: lang))
                                    .font(.system(size: 11, weight: store.appLanguage == option ? .semibold : .medium))
                                    .foregroundStyle(store.appLanguage == option ? DesignTokens.inkPrimary : DesignTokens.inkSecondary)
                                    .lineLimit(1)
                                    .fixedSize(horizontal: true, vertical: false)
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 4)
                                    .background(
                                        RoundedRectangle(cornerRadius: 5, style: .continuous)
                                            .fill(store.appLanguage == option ? Color.white.opacity(0.12) : Color.clear)
                                    )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(2)
                    .background(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .fill(Color.black.opacity(0.55))
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .strokeBorder(Color.white.opacity(0.10), lineWidth: 1)
                    )
                }
            }

            settingsGroup(isZh ? "计时与跳转" : "Timing & Navigation") {
                pickerRow(
                    title: isZh ? "停滞提醒阈值" : "Stall Alert Threshold",
                    subtitle: isZh
                        ? "进行中任务的进度或阶段停滞超过该时长后，标为停滞并提醒关注。"
                        : "Mark an active task as stalled if progress stays frozen past this limit."
                ) {
                    Picker("", selection: $store.stallThresholdMinutes) {
                        ForEach(Self.stallMinuteOptions, id: \.self) { mins in
                            Text(UiStrings.minutesUnit(mins, lang)).tag(mins)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 110)
                }

                groupDivider

                pickerRow(
                    title: isZh ? "独立完成提示停留" : "Standalone Done Notice",
                    subtitle: isZh
                        ? "仅由 MCP 上报的完成卡片在桌面停留多久后自动收起。"
                        : "How long standalone MCP completion pills linger before auto-clearing."
                ) {
                    Picker("", selection: $store.standaloneNoticeSeconds) {
                        ForEach(Self.noticeSecondOptions, id: \.self) { secs in
                            Text(UiStrings.secondsUnit(Int(secs), lang)).tag(secs)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 110)
                }

                groupDivider

                pickerRow(
                    title: isZh ? "点击任务跳转至" : "Click Task Opens",
                    subtitle: isZh
                        ? "点击任务行或待确认横幅「打开」按钮时优先拉起的目标客户端。"
                        : "Preferred target when clicking a task row or notification Open button."
                ) {
                    Picker("", selection: $store.openTargetPreference) {
                        ForEach(OpenTargetPreference.allCases, id: \.self) { pref in
                            Text(pref.displayName(in: lang)).tag(pref)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 212)
                }
            }
        }
    }

    // MARK: - Tab 2: Appearance

    private var appearanceTabContent: some View {
        VStack(alignment: .leading, spacing: 16) {
            settingsGroup(isZh ? "浮窗布局" : "HUD Layout") {
                pickerRow(
                    title: isZh ? "呈现形态" : "Placement Mode",
                    subtitle: isZh
                        ? "选择可自由贴边拖拽的桌面浮窗，或贴合屏幕顶部刘海/边缘的翼状停靠。"
                        : "Draggable floating ceramic card or Top Notch / screen-edge wing dock."
                ) {
                    Picker("", selection: $store.placementMode) {
                        ForEach(PlacementMode.allCases, id: \.self) { mode in
                            Text(mode.displayName(in: lang)).tag(mode)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 178)
                }

                groupDivider

                pickerRow(
                    title: isZh ? "浮窗风格" : "Floating Style",
                    subtitle: isZh
                        ? "展示多任务完整卡片，或折叠为只聚焦最紧迫任务的单行紧凑胶囊。"
                        : "Full multi-task ceramic stack or compact single-line urgency pill."
                ) {
                    Picker("", selection: $store.presentationMode) {
                        ForEach(HudPresentationMode.allCases, id: \.self) { mode in
                            Text(mode.displayName(in: lang)).tag(mode)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 178)
                    .disabled(store.placementMode != .floating)
                }

                groupDivider

                pickerRow(
                    title: isZh ? "空闲时状态" : "When Idle",
                    subtitle: isZh
                        ? "当前没有运行中任务时自动隐身，或收起为一颗半透明小胶囊。"
                        : "Hide cleanly when nothing is running, or rest as a tiny translucent pill."
                ) {
                    Picker("", selection: $store.idleBehavior) {
                        ForEach(IdleBehavior.allCases, id: \.self) { mode in
                            Text(mode.displayName(in: lang)).tag(mode)
                        }
                    }
                    .labelsHidden()
                    .frame(width: 178)
                }
            }

            settingsGroup(isZh ? "窗口行为与预览" : "Window Behavior & Preview") {
                toggleRow(
                    title: isZh ? "置顶于常规窗口上方" : "Pin Above Windows",
                    subtitle: isZh
                        ? "让浮窗安静悬浮在代码编辑器与浏览器旁，并且永不抢占输入焦点。"
                        : "Keep Floating HUD gently above regular editors without stealing keyboard focus.",
                    isOn: $store.isPinnedOnTop
                )

                groupDivider

                toggleRow(
                    title: isZh ? "跨所有桌面空间显示" : "Join All Spaces",
                    subtitle: isZh
                        ? "切换 macOS 桌面空间或处于全屏应用旁时始终保持可见。"
                        : "Follow across macOS desktop Spaces and remain visible alongside fullscreen apps.",
                    isOn: $store.joinAllSpaces
                )

                groupDivider

                HStack(alignment: .center, spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(isZh ? "位置复位与示例预览" : "Position & Preview")
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(DesignTokens.inkPrimary)
                        Text(isZh
                            ? "将浮窗复位到默认停靠角落，或用内置示例数据预览各类状态效果。"
                            : "Reset parked edge coordinates or inspect every HUD state with sample tasks.")
                            .font(.system(size: 11.5))
                            .foregroundStyle(DesignTokens.inkSecondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }

                    Spacer(minLength: 8)

                    Button(isZh ? "重置位置" : "Reset Position") {
                        store.resetWindowPosition()
                    }
                    .controlSize(.small)

                    Toggle(isZh ? "示例预览" : "Demo Preview", isOn: $store.isDemoPreviewActive)
                        .toggleStyle(.button)
                        .controlSize(.small)
                        .disabled(store.isDemoLaunchMode)
                }
            }
        }
    }

    // MARK: - Tab 3: Integrations

    private var integrationsTabContent: some View {
        VStack(alignment: .leading, spacing: 16) {
            settingsGroup(isZh ? "实时数据源（只读）" : "Live Sources (Read-Only)") {
                diagnosticRow(
                    title: isZh ? "核心引擎 CLI" : "Core Engine CLI",
                    detail: diagnostics.cliCommandSummary(in: lang),
                    active: diagnostics.cliDetected
                )

                groupDivider

                diagnosticRow(
                    title: isZh ? "T3 Code 状态投影" : "T3 Code Projection",
                    detail: diagnostics.t3SummaryText(in: lang),
                    active: diagnostics.t3SqliteDetected
                )

                groupDivider

                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(isZh ? "实时快照订阅" : "Snapshot Feed")
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(DesignTokens.inkPrimary)
                        Text(UiStrings.activeFeedSummary(
                            active: store.visibleTasks.count,
                            attention: store.attentionCount,
                            lang
                        ))
                            .font(.system(size: 11.5).monospacedDigit())
                            .foregroundStyle(DesignTokens.inkSecondary)
                    }

                    Spacer()

                    Button(isZh ? "刷新状态" : "Refresh") {
                        onRefreshDiagnostics()
                    }
                    .controlSize(.small)
                }
            }

            let snippet = IntegrationDiagnostics.snippet(for: selectedClient, resolvedCommand: resolvedCommand, language: lang)

            settingsGroup(isZh ? "接入任意 MCP 智能体" : "Connect Any MCP Agent") {
                HStack(alignment: .center, spacing: 10) {
                    Text(snippet.instruction)
                        .font(.system(size: 11.5))
                        .foregroundStyle(DesignTokens.inkSecondary)
                        .fixedSize(horizontal: false, vertical: true)

                    Spacer(minLength: 8)

                    HStack(spacing: 2) {
                        ForEach(McpClientTarget.allCases) { target in
                            Button {
                                selectedClient = target
                            } label: {
                                Text(target.shortLabel)
                                    .font(.system(size: 11, weight: selectedClient == target ? .semibold : .medium))
                                    .foregroundStyle(selectedClient == target ? DesignTokens.inkPrimary : DesignTokens.inkSecondary)
                                    .lineLimit(1)
                                    .fixedSize(horizontal: true, vertical: false)
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 4)
                                    .background(
                                        RoundedRectangle(cornerRadius: 5, style: .continuous)
                                            .fill(selectedClient == target ? Color.white.opacity(0.12) : Color.clear)
                                    )
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(2)
                    .background(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .fill(Color.black.opacity(0.55))
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 7, style: .continuous)
                            .strokeBorder(Color.white.opacity(0.10), lineWidth: 1)
                    )
                }

                VStack(alignment: .leading, spacing: 0) {
                    HStack {
                        Text(snippet.title)
                            .font(.system(size: 10.5, weight: .medium))
                            .foregroundStyle(DesignTokens.inkSecondary)
                        Spacer()
                        Button {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(snippet.code, forType: .string)
                            let copiedTarget = selectedClient
                            copiedClient = copiedTarget
                            Task { @MainActor in
                                try? await Task.sleep(for: .seconds(1.5))
                                if copiedClient == copiedTarget {
                                    copiedClient = nil
                                }
                            }
                        } label: {
                            Text(copiedClient == selectedClient
                                ? (isZh ? "✓ 已复制" : "✓ Copied")
                                : (isZh ? "复制" : "Copy"))
                                .font(.system(size: 11, weight: .medium))
                                .foregroundStyle(copiedClient == selectedClient ? DesignTokens.accentDone : DesignTokens.inkPrimary)
                                .padding(.horizontal, 10)
                                .padding(.vertical, 3)
                                .background(
                                    Capsule(style: .continuous)
                                        .fill(Color.white.opacity(0.10))
                                )
                                .overlay(
                                    Capsule(style: .continuous)
                                        .strokeBorder(Color.white.opacity(0.16), lineWidth: 1)
                                )
                        }
                        .buttonStyle(.plain)
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                    .background(Color.white.opacity(0.03))

                    Rectangle()
                        .fill(Color.white.opacity(0.07))
                        .frame(height: 1)

                    Text(snippet.code)
                        .font(.system(size: 11.5, design: .monospaced))
                        .foregroundStyle(DesignTokens.inkPrimary)
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(12)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(Color.black.opacity(0.62))
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.11), lineWidth: 1)
                )
            }
        }
    }

    // MARK: - Helpers

    private func settingsGroup<Content: View>(
        _ title: String,
        @ViewBuilder content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(isZh ? title : title.uppercased())
                .font(.system(size: isZh ? 11 : 10.5, weight: .semibold))
                .tracking(isZh ? 0.2 : 0.6)
                .foregroundStyle(DesignTokens.inkSecondary)
                .padding(.horizontal, 4)

            VStack(alignment: .leading, spacing: 11) {
                content()
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.white.opacity(0.04))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .strokeBorder(Color.white.opacity(0.09), lineWidth: 1)
            )
        }
    }

    private var groupDivider: some View {
        Rectangle()
            .fill(DesignTokens.dividerHairline)
            .frame(height: 1)
    }

    private func toggleRow(title: String, subtitle: String, isOn: Binding<Bool>) -> some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(DesignTokens.inkPrimary)
                Text(subtitle)
                    .font(.system(size: 11.5))
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            Spacer(minLength: 8)

            Toggle("", isOn: isOn)
                .toggleStyle(.switch)
                .labelsHidden()
        }
    }

    private func pickerRow<Control: View>(
        title: String,
        subtitle: String,
        @ViewBuilder control: () -> Control
    ) -> some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(DesignTokens.inkPrimary)
                Text(subtitle)
                    .font(.system(size: 11.5))
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            Spacer(minLength: 8)

            control()
        }
    }

    private func diagnosticRow(title: String, detail: String, active: Bool) -> some View {
        HStack(alignment: .center, spacing: 10) {
            StatusDotView(
                color: active ? DesignTokens.accentDone : DesignTokens.inkSecondary.opacity(0.5),
                size: 7,
                glowRadius: active ? 3 : 0
            )

            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(DesignTokens.inkPrimary)
                Text(detail)
                    .font(.system(size: 11.5))
                    .foregroundStyle(DesignTokens.inkSecondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
            }

            Spacer()
        }
    }
}

private struct SettingsEmblemView: View {
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color(hex: 0x050608))
                .frame(width: 28, height: 28)
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.16), lineWidth: 1)
                )

            VStack(spacing: 4) {
                HStack(spacing: 3) {
                    Circle().fill(DesignTokens.accentProgress).frame(width: 4, height: 4)
                    RoundedRectangle(cornerRadius: 1.5).fill(DesignTokens.accentProgress).frame(width: 12, height: 3)
                }
                HStack(spacing: 3) {
                    Circle().fill(DesignTokens.accentDone).frame(width: 4, height: 4)
                    RoundedRectangle(cornerRadius: 1.5).fill(DesignTokens.accentDone.opacity(0.85)).frame(width: 8, height: 3)
                    Spacer(minLength: 0)
                }
                .frame(width: 19)
            }
        }
    }
}
