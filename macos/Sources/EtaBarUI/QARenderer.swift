import AppKit
import EtaBarCore
import SwiftUI

/// Renders real SwiftUI HUD views at `@2x` Retina resolution to PNG files for visual QA inspection.
@MainActor
public enum QARenderer {
    public static func renderAllStates(to directoryPath: String) throws -> [String] {
        let dirURL = URL(fileURLWithPath: directoryPath, isDirectory: true)
        try FileManager.default.createDirectory(at: dirURL, withIntermediateDirectories: true)

        var outputPaths: [String] = []

        // 1. Expanded Floating HUD + Compact Pills showcase (matching concept-a-floating-hud.png)
        let primaryStore = HudStore(
            snapshot: DemoFixtures.primaryShowcase(),
            presentationMode: .expanded,
            placementMode: .floating,
            appLanguage: .english,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: ["task-build-cache": 68]
        )

        let floatingShowcase = qaBackdrop {
            VStack(alignment: .trailing, spacing: 20) {
                ExpandedFloatingHudView(store: primaryStore, useSystemBackdrop: false)

                if let urgentRep = primaryStore.compactRepresentative {
                    CompactFloatingPillView(
                        task: urgentRep,
                        additionalCount: primaryStore.additionalTaskCount,
                        attentionCount: primaryStore.attentionCount,
                        useSystemBackdrop: false
                    )
                }

                let workingSnapshot = DemoFixtures.workingOnly()
                if let workingRep = TaskOrdering.compactRepresentative(from: workingSnapshot.tasks) {
                    CompactFloatingPillView(
                        task: workingRep,
                        additionalCount: max(0, workingSnapshot.tasks.count - 1),
                        attentionCount: 0,
                        useSystemBackdrop: false
                    )
                }
            }
            .padding(32)
        }
        let floatingPath = dirURL.appendingPathComponent("eta-bar-qa-floating-hud.png").path
        try writePNG(view: floatingShowcase, to: floatingPath)
        outputPaths.append(floatingPath)

        // 2. Terminal Notices (unviewed done + failed) & Quiet Resting Idle Pill
        let terminalStore = HudStore(
            snapshot: DemoFixtures.terminalNotices(),
            presentationMode: .expanded,
            placementMode: .floating,
            appLanguage: .english,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true
        )
        let noticesShowcase = qaBackdrop {
            VStack(alignment: .trailing, spacing: 20) {
                ExpandedFloatingHudView(store: terminalStore, useSystemBackdrop: false)

                if let failedRep = terminalStore.compactRepresentative {
                    CompactFloatingPillView(
                        task: failedRep,
                        additionalCount: terminalStore.additionalTaskCount,
                        attentionCount: terminalStore.attentionCount,
                        useSystemBackdrop: false
                    )
                }

                RestingIdlePillView(useSystemBackdrop: false)
            }
            .padding(32)
        }
        let noticesPath = dirURL.appendingPathComponent("eta-bar-qa-notices-idle.png").path
        try writePNG(view: noticesShowcase, to: noticesPath)
        outputPaths.append(noticesPath)

        // 3. Optional Top Notch / Screen-Edge Dock + Popover Tray (matching concept-a-notch-ceramic.png)
        let notchStore = HudStore(
            snapshot: DemoFixtures.primaryShowcase(),
            presentationMode: .expanded,
            placementMode: .topNotch,
            appLanguage: .english,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: ["task-build-cache": 68]
        )
        notchStore.isNotchPopoverExpanded = true

        let notchShowcase = qaBackdrop {
            VStack(spacing: 0) {
                NotchHudRootView(
                    store: notchStore,
                    notchGapWidth: 112,
                    notchHeight: 34,
                    useSystemBackdrop: false
                )
            }
            .padding(.horizontal, 28)
            .padding(.bottom, 28)
        }
        let notchPath = dirURL.appendingPathComponent("eta-bar-qa-notch-dock.png").path
        try writePNG(view: notchShowcase, to: notchPath)
        outputPaths.append(notchPath)

        // 4. Light-background shadow-edge & indeterminate shimmer check (simulating T3 Code light UI)
        let lightBgSnapshot = EtaSnapshot(
            schemaVersion: 1,
            generatedAt: DemoFixtures.referenceNowISO,
            tasks: [
                TaskSnapshot(
                    id: "task-light-estimating",
                    source: .t3,
                    title: "indexing-workspace",
                    agent: "codex",
                    status: .working,
                    percent: nil,
                    percentSource: .none,
                    stage: "Working",
                    eta: EtaEstimate(label: "estimating"),
                    updatedAt: DemoFixtures.referenceNowISO
                ),
                TaskSnapshot(
                    id: "task-light-determinate",
                    source: .merged,
                    title: "auth-refactor",
                    agent: "antigravity",
                    status: .working,
                    percent: 55,
                    percentSource: .mcp,
                    stage: "Running unit tests",
                    eta: EtaEstimate(label: "~3-6m", minMinutes: 3, maxMinutes: 6, confidence: .medium),
                    updatedAt: DemoFixtures.referenceNowISO
                ),
            ]
        )
        let lightStore = HudStore(
            snapshot: lightBgSnapshot,
            presentationMode: .expanded,
            placementMode: .floating,
            appLanguage: .english,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true
        )
        let lightBgShowcase = ZStack {
            Color(hex: 0xF8FAFC)
            FloatingHudRootView(store: lightStore, useSystemBackdrop: false)
                .padding(8)
        }
        .environment(\.colorScheme, .dark)
        let lightPath = dirURL.appendingPathComponent("eta-bar-qa-light-bg.png").path
        try writePNG(view: lightBgShowcase, to: lightPath)
        outputPaths.append(lightPath)

        // 5. Settings Window showcase (all 3 tabs side by side for contrast & spacing QA)
        let qaLoginItem = LoginItemManager()
        let qaDiagnostics = IntegrationDiagnostics(
            cliDetected: true,
            cliCommandSummary: "Bundled core/src/cli.mjs",
            nodePathSummary: "/usr/local/bin/node",
            t3DataDirSummary: "~/.t3/userdata",
            t3SqliteDetected: true,
            t3EnvironmentIdDetected: true,
            t3DeepLinkRegistered: true
        )
        let qaCommand = CliCommand(executablePath: "/usr/local/bin/node", baseArguments: ["/Applications/eta-bar.app/Contents/Resources/core/src/cli.mjs"])
        let settingsShowcase = HStack(alignment: .top, spacing: 20) {
            SettingsView(
                store: primaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .general
            )
            SettingsView(
                store: primaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .appearance
            )
            SettingsView(
                store: primaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .integrations
            )
        }
        .padding(24)
        .background(Color(hex: 0x0D1524))
        .environment(\.colorScheme, .dark)
        let settingsPath = dirURL.appendingPathComponent("eta-bar-qa-settings.png").path
        try writeHostedPNG(view: settingsShowcase, size: CGSize(width: 1876, height: 648), to: settingsPath)
        outputPaths.append(settingsPath)

        // 6. Simplified Chinese Settings Window + Chinese HUD showcase
        let zhPrimaryStore = HudStore(
            snapshot: DemoFixtures.primaryShowcase(),
            presentationMode: .expanded,
            placementMode: .floating,
            appLanguage: .simplifiedChinese,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true,
            initialPeaks: ["task-build-cache": 68]
        )
        let zhSettingsShowcase = HStack(alignment: .top, spacing: 20) {
            SettingsView(
                store: zhPrimaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .general
            )
            SettingsView(
                store: zhPrimaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .appearance
            )
            SettingsView(
                store: zhPrimaryStore,
                loginItem: qaLoginItem,
                diagnostics: qaDiagnostics,
                resolvedCommand: qaCommand,
                initialTab: .integrations
            )
        }
        .padding(24)
        .background(Color(hex: 0x0D1524))
        .environment(\.colorScheme, .dark)
        let zhSettingsPath = dirURL.appendingPathComponent("eta-bar-qa-settings-zh.png").path
        try writeHostedPNG(view: zhSettingsShowcase, size: CGSize(width: 1876, height: 648), to: zhSettingsPath)
        outputPaths.append(zhSettingsPath)

        let zhTerminalStore = HudStore(
            snapshot: DemoFixtures.terminalNotices(),
            presentationMode: .expanded,
            placementMode: .floating,
            appLanguage: .simplifiedChinese,
            userDefaults: nil,
            useSnapshotTimestampForExpiry: true
        )
        let zhFloatingShowcase = qaBackdrop {
            VStack(alignment: .trailing, spacing: 20) {
                ExpandedFloatingHudView(store: zhPrimaryStore, useSystemBackdrop: false)
                ExpandedFloatingHudView(store: zhTerminalStore, useSystemBackdrop: false)

                if let urgentRep = zhPrimaryStore.compactRepresentative {
                    CompactFloatingPillView(
                        task: urgentRep,
                        additionalCount: zhPrimaryStore.additionalTaskCount,
                        attentionCount: zhPrimaryStore.attentionCount,
                        useSystemBackdrop: false,
                        language: .simplifiedChinese
                    )
                }

                RestingIdlePillView(useSystemBackdrop: false, language: .simplifiedChinese)
            }
            .padding(32)
        }
        let zhFloatingPath = dirURL.appendingPathComponent("eta-bar-qa-floating-zh.png").path
        try writePNG(view: zhFloatingShowcase, to: zhFloatingPath)
        outputPaths.append(zhFloatingPath)

        return outputPaths
    }

    private static func writeHostedPNG<V: View>(view: V, size: CGSize, to path: String) throws {
        let hosting = NSHostingView(rootView: view)
        hosting.appearance = NSAppearance(named: .darkAqua)
        hosting.frame = NSRect(origin: .zero, size: size)
        hosting.layoutSubtreeIfNeeded()

        let pixelWidth = Int(size.width * 2)
        let pixelHeight = Int(size.height * 2)
        guard let rep = NSBitmapImageRep(
            bitmapDataPlanes: nil,
            pixelsWide: pixelWidth,
            pixelsHigh: pixelHeight,
            bitsPerSample: 8,
            samplesPerPixel: 4,
            hasAlpha: true,
            isPlanar: false,
            colorSpaceName: .deviceRGB,
            bytesPerRow: 0,
            bitsPerPixel: 0
        ) else {
            throw NSError(
                domain: "EtaBarQARenderer",
                code: 3,
                userInfo: [NSLocalizedDescriptionKey: "Failed to allocate hosted QA bitmap"]
            )
        }
        rep.size = size
        hosting.cacheDisplay(in: hosting.bounds, to: rep)
        guard let pngData = rep.representation(using: .png, properties: [:]) else {
            throw NSError(
                domain: "EtaBarQARenderer",
                code: 4,
                userInfo: [NSLocalizedDescriptionKey: "Failed to encode hosted PNG data"]
            )
        }
        try pngData.write(to: URL(fileURLWithPath: path), options: .atomic)
    }

    private static func qaBackdrop<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        ZStack {
            LinearGradient(
                colors: [
                    Color(hex: 0x1A2538),
                    Color(hex: 0x111A2B),
                    Color(hex: 0x0D1524),
                ],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            content()
        }
        .environment(\.colorScheme, .dark)
    }

    private static func writePNG<V: View>(view: V, to path: String) throws {
        let renderer = ImageRenderer(content: view)
        renderer.scale = 2.0
        guard let cgImage = renderer.cgImage else {
            throw NSError(
                domain: "EtaBarQARenderer",
                code: 1,
                userInfo: [NSLocalizedDescriptionKey: "Failed to rasterize SwiftUI view to CGImage"]
            )
        }
        let bitmapRep = NSBitmapImageRep(cgImage: cgImage)
        guard let pngData = bitmapRep.representation(using: .png, properties: [:]) else {
            throw NSError(
                domain: "EtaBarQARenderer",
                code: 2,
                userInfo: [NSLocalizedDescriptionKey: "Failed to encode PNG data"]
            )
        }
        try pngData.write(to: URL(fileURLWithPath: path), options: .atomic)
    }
}
