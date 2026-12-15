import AppKit
import ApplicationServices
import UniformTypeIdentifiers

final class MacTab5FeaturesWindow: NSWindowController, NSWindowDelegate {
    private let service: MacTab5Service
    private let computer = UiText.checkbox("features.allow_computer",target: nil, action: nil)
    private let music = UiText.checkbox("features.collect_music",target: nil, action: nil)
    private let musicControl = UiText.checkbox("features.allow_music",target: nil, action: nil)
    private let codex = UiText.checkbox("features.allow_codex",target: nil, action: nil)
    private let send = UiText.checkbox("features.allow_send",target: nil, action: nil)
    private let desktop = UiText.checkbox("features.allow_desktop",target: nil, action: nil)
    private let launchers = NSPopUpButton()
    private let result = NSTextField(wrappingLabelWithString: "")
    private let codexState = NSTextField(wrappingLabelWithString: "")
    private let musicState = NSTextField(wrappingLabelWithString: "")
    private let desktopState = NSTextField(wrappingLabelWithString: "")
    private let accessibilityState = NSTextField(wrappingLabelWithString: "")
    private let terminalPermissions = NSTextField(wrappingLabelWithString: "")
    private let terminalSetup = UiText.button("features.terminal_setup",target: nil,action: nil)
    private let accessibilityTrusted: () -> Bool
    private let permissionSummary: () -> String
    private let preferences: UserDefaults
    private var timer: Timer?
    private var deliveryRecoveryBusy = false
    enum Section: Int { case computer, music, codex }
    private var sections: MacBridgeSettingsTabs!
    init(service: MacTab5Service, focusSection: Section? = nil, accessibilityTrusted: @escaping () -> Bool = { AXIsProcessTrusted() }, permissionSummary:@escaping ()->String = MacClaudeWindowPermissions.summary, preferences:UserDefaults = .standard, watch:Bool = true) {
        self.service = service
        self.accessibilityTrusted = accessibilityTrusted;self.permissionSummary=permissionSummary;self.preferences=preferences
        let window = MacBridgeSettingsStyle.window(UiText.text("features.title"), height: 640)
        super.init(window: window); window.delegate = self
        let computerPage = MacBridgeSettingsPage(), musicPage = MacBridgeSettingsPage()
        let codexPage = MacBridgeSettingsPage()
        sections = MacBridgeSettingsTabs(keys:[("features.computer", computerPage), ("features.music", musicPage), ("features.codex", codexPage)])
        UiText.set(result,UiText.text("features.default"))
        let sectionKeys = ["features.computer", "features.music", "features.codex"]
        if let focusSection { UiText.bind(window) { $0.title="AI-bot · "+UiText.get(sectionKeys[focusSection.rawValue]) }; sections.select(focusSection.rawValue) }
        window.contentView = MacBridgeSettingsShell(body: focusSection.map { sections.pages[$0.rawValue] } ?? sections, status: result,
            actions: [UiText.button("features.settings",target: self,action: #selector(openSettings))])

        computerPage.heading(UiText.text("features.computer"), subtitle: UiText.text("features.computer_help"))
        UiText.set(computer,UiText.text("features.computer_enable"))
        computer.state = service.computer.isEnabled ? .on : .off; computer.target = self; computer.action = #selector(toggleComputer)
        computerPage.add(computer)
        computerPage.add(MacBridgeSettingsStyle.note(UiText.text("features.lock_help")))
        computerPage.section(UiText.text("features.shortcuts"))
        computerPage.field(UiText.text("features.shortcut_field"), launchers)
        computerPage.add(MacBridgeSettingsStyle.row([
            UiText.button("features.add_shortcut",target: self,action: #selector(addLauncher)),
            UiText.button("features.remove_shortcut",target: self,action: #selector(removeLauncher))]))
        computerPage.add(MacBridgeSettingsStyle.note(UiText.text("features.shortcut_help")))
        computerPage.section(UiText.text("features.permissions"))
        computerPage.add(MacBridgeSettingsStyle.note(UiText.text("features.permissions_help")))

        musicPage.heading(UiText.text("features.music"), subtitle: UiText.text("features.music_help"))
        UiText.set(musicControl,UiText.text("features.music_enable"))
        music.state = preferences.bool(forKey: MacMusicService.enabledKey) ? .on : .off; music.target = self; music.action = #selector(toggleMusic)
        musicControl.state = MacFeaturePreferences.musicControlEnabled(preferences) ? .on : .off; musicControl.target = self; musicControl.action = #selector(toggleMusicControl)
        musicPage.add(music); musicPage.add(musicControl)
        musicPage.add(MacBridgeSettingsStyle.note(UiText.text("features.music_supported")))
        musicPage.add(MacBridgeSettingsStyle.note(UiText.text("features.music_artwork")))
        musicPage.section(UiText.text("features.playback")); musicPage.add(musicState)

        codexPage.heading(UiText.text("features.codex"), subtitle: UiText.text("features.codex_help"))
        UiText.set(codex,UiText.text("features.codex_enable"))
        UiText.set(send,UiText.text("features.send_enable"))
        UiText.set(desktop,UiText.text("features.desktop_enable"))
        codex.state = service.codex.isEnabled ? .on : .off; codex.target = self; codex.action = #selector(toggleCodex)
        send.state = preferences.bool(forKey: MacTab5Codex.sendKey) ? .on : .off; send.target = self; send.action = #selector(toggleSend)
        codexPage.add(codex); codexPage.add(send)
        codexPage.add(MacBridgeSettingsStyle.note(UiText.text("features.codex_safety")))
        codexPage.add(MacBridgeSettingsStyle.row([
            UiText.button("features.choose_cli",target: self,action: #selector(chooseCLI)),
            UiText.button("features.recover",target: self,action: #selector(recoverDelivery))]))
        codexPage.section(UiText.text("features.claude"))
        codexPage.add(MacBridgeSettingsStyle.note(UiText.text("features.claude_help")))
        terminalSetup.target = self; terminalSetup.action = #selector(configureTerminalPermissions)
        codexPage.add(MacBridgeSettingsStyle.row([terminalSetup]))
        codexPage.add(terminalPermissions)
        codexPage.section(UiText.text("features.desktop_section"))
        desktop.state = preferences.bool(forKey: MacTab5Desktop.enabledKey) ? .on : .off; desktop.target = self; desktop.action = #selector(toggleDesktop)
        codexPage.add(desktop)
        codexPage.add(MacBridgeSettingsStyle.note(UiText.text("features.desktop_help")))
        codexPage.add(accessibilityState)
        codexPage.add(MacBridgeSettingsStyle.row([UiText.button("features.access_settings",target: self,action: #selector(openAccessibilitySettings))]))
        codexPage.section(UiText.text("features.diagnostics")); codexPage.add(codexState); codexPage.add(desktopState)

        for label in [codexState, desktopState, musicState, accessibilityState, terminalPermissions] { label.font = .systemFont(ofSize: 12); label.textColor = .secondaryLabelColor }
        reload()
        resizeDocument()
        refreshCodexState()
        if watch { timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.refreshCodexState() } }
    }
    deinit { timer?.invalidate() }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    func windowDidResize(_ notification: Notification) { resizeDocument() }
    private func resizeDocument() { window?.contentView?.layoutSubtreeIfNeeded(); sections.pages.forEach { $0.fitDocument() } }
    private func refreshCodexState() {
        let requests = service.interactionDiagnostics.summary
        let codexSummary=service.codex.summary, desktopSummary=service.desktop.summary
        let musicEnabled=preferences.bool(forKey:MacMusicService.enabledKey)
        let playback=musicEnabled ? service.musicDiagnostics : ""
        let access=accessibilityTrusted(),terminal=permissionSummary()
        UiText.set(codexState,UiText.text("features.codex_diagnostics",codexSummary,requests))
        UiText.set(desktopState,UiText.text("features.desktop_diagnostics",desktopSummary))
        UiText.set(musicState,musicEnabled ? UiText.text("features.music_diagnostics",playback) : UiText.text("features.music_disabled"))
        UiText.set(accessibilityState,UiText.text(access ? "features.access_ready" : "features.access_missing"))
        UiText.set(terminalPermissions,UiText.text("features.permission_diagnostics",terminal));resizeDocument()
    }
    func open(section: Section? = nil) { if let section { sections.select(section.rawValue) }; reload(); showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true) }
    @objc private func configureTerminalPermissions() {
        guard terminalSetup.isEnabled else { return }
        terminalSetup.isEnabled = false
        UiText.set(result,UiText.text("features.configure"))
        MacClaudeWindowPermissions.configure { [weak self] in
            self?.terminalSetup.isEnabled = true
            self?.refreshCodexState()
        }
    }
    @objc private func toggleComputer() { preferences.set(computer.state == .on, forKey: MacTab5Computer.enabledKey) }
    @objc private func toggleMusic() {
        preferences.set(music.state == .on, forKey: MacMusicService.enabledKey)
        musicControl.state = MacFeaturePreferences.musicControlEnabled(preferences) ? .on : .off
    }
    @objc private func toggleMusicControl() {
        if music.state != .on { musicControl.state = .off; UiText.set(result,UiText.text("features.music_first")) }
        preferences.set(musicControl.state == .on, forKey: MacMusicService.controlKey)
    }
    @objc private func toggleCodex() { preferences.set(codex.state == .on, forKey: MacTab5Codex.enabledKey); if codex.state == .off { preferences.set(false, forKey: MacTab5Codex.sendKey); send.state = .off } }
    @objc private func toggleSend() {
        if codex.state != .on || !service.codex.canConfigureSend {
            send.state = .off
            UiText.set(result,UiText.text("features.read_only"))
        }
        preferences.set(send.state == .on, forKey: MacTab5Codex.sendKey)
    }
    @objc private func toggleDesktop() {
        if codex.state != .on { desktop.state = .off; UiText.set(result,UiText.text("features.codex_first")) }
        let enabled = desktop.state == .on
        preferences.set(enabled, forKey: MacTab5Desktop.enabledKey)
        if enabled && !accessibilityTrusted() {
            UiText.set(result,UiText.text("features.desktop_denied"))
        }
        refreshCodexState()
    }
    @objc private func recoverDelivery() {
        guard !deliveryRecoveryBusy else { return }
        deliveryRecoveryBusy = true; UiText.set(result,UiText.text("features.recover_loading"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            let pending = Result { try self.service.codex.pendingDeliveries() }
            DispatchQueue.main.async {
                switch pending {
                case .failure:
                    self.deliveryRecoveryBusy = false
                    UiText.set(self.result,UiText.text("features.recover_failed"))
                case .success(let items):
                    guard !items.isEmpty else {
                        self.deliveryRecoveryBusy = false
                        UiText.set(self.result,UiText.text("features.recover_empty"))
                        return
                    }
                    let dialog = MacTab5DeliveryRecoveryAlert(items: items)
                    guard dialog.alert.runModal() == .alertSecondButtonReturn,
                          let selected = dialog.selected else {
                        self.deliveryRecoveryBusy = false
                        UiText.set(self.result,UiText.text("features.recover_cancelled")); return
                    }
                    DispatchQueue.global(qos: .userInitiated).async {
                        let result = Result { try self.service.codex.confirmDelivered(selected) }
                        DispatchQueue.main.async {
                            self.deliveryRecoveryBusy = false
                            switch result {
                            case .success: UiText.set(self.result,UiText.text("features.recover_ok"))
                            case .failure(let error): UiText.raw(self.result,error.localizedDescription)
                            }
                        }
                    }
                }
            }
        }
    }
    @objc private func chooseCLI() {
        let panel = NSOpenPanel(); panel.canChooseDirectories = false; panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url, FileManager.default.isExecutableFile(atPath: url.path) else { return }
        preferences.set(url.resolvingSymlinksInPath().path, forKey: MacTab5CodexRPC.pathKey); UiText.set(result,UiText.text("features.cli_saved"))
    }
    @objc private func openSettings() { _ = NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Applications/System Settings.app")) }
    @objc private func openAccessibilitySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            _ = NSWorkspace.shared.open(url)
        }
    }
    private func reload() {
        do { launchers.removeAllItems(); launchers.addItems(withTitles: try service.computer.launchers.load().map(\.name)) }
        catch { UiText.raw(result,error.localizedDescription) }
    }
    @objc private func addLauncher() {
        do {
            var values = try service.computer.launchers.load()
            guard values.count < 4 else { UiText.set(result,UiText.text("features.shortcut_limit")); return }
            let panel = NSOpenPanel(); panel.canChooseDirectories = true; panel.canChooseFiles = true; panel.allowsMultipleSelection = false
            panel.allowedContentTypes = [.application, .folder]
            guard panel.runModal() == .OK, let url = panel.url else { return }
            let name = String(FileManager.default.displayName(atPath: url.path).prefix(16))
            values.append(.init(id: UUID().uuidString.lowercased(), name: name, path: url.resolvingSymlinksInPath().path))
            try service.computer.launchers.save(values); reload(); UiText.set(result,UiText.text("features.shortcut_saved"))
        } catch { UiText.raw(result,error.localizedDescription) }
    }
    @objc private func removeLauncher() {
        do {
            var values = try service.computer.launchers.load(); let index = launchers.indexOfSelectedItem
            guard values.indices.contains(index) else { return }; values.remove(at: index)
            try service.computer.launchers.save(values); reload(); UiText.set(result,UiText.text("features.shortcut_removed"))
        } catch { UiText.raw(result,error.localizedDescription) }
    }
}
