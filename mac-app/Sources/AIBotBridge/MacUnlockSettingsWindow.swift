import AppKit

/// Mirrors the Windows enable/credential/component layout. The test window is
/// a separate diagnostic, not the saved device feature's main entry point.
final class MacUnlockSettingsWindow:NSWindowController,NSWindowDelegate {
    private let service:MacTab5Service
    private let diagnostics:() -> (String,String)
    private let enabled = UiText.checkbox("unlock.mac_wifi",target:nil,action:nil)
    private let localEnabled = UiText.checkbox("unlock.mac_local",target:nil,action:nil)
    private let password = NSSecureTextField(), repeated = NSSecureTextField()
    private let status = MacBridgeSettingsStyle.note("")
    private let observations = MacBridgeSettingsStyle.note("")
    private var verification:MacUnlockConnectionWindow?
    private var draftGuard: MacSettingsDraft?
    init(service:MacTab5Service, initialPermissions:(Bool,Bool)?=nil, diagnostics:(() -> (String,String))?=nil, confirmDiscard:(() -> Bool)?=nil) {
        self.service = service
        self.diagnostics=diagnostics ?? { (service.unlock.diagnostic+"\n"+service.unlock.powerDiagnostic,MacScreenLockObservation.shared.diagnostic+"\n"+service.computer.diagnostic+"\n"+service.unlock.timingDiagnostic+"\n"+service.interactionDiagnostics.summary) }
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("unlock.title"),width:620,height:620,minimumHeight:460))
        window?.delegate = self
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("unlock.title"),subtitle:UiText.text("unlock.mac_note"))
        enabled.state = (initialPermissions?.0 ?? service.unlock.enabled) ? .on:.off; page.add(enabled)
        localEnabled.state = (initialPermissions?.1 ?? service.unlock.localSettingsPreference(for: service.currentPairing)) ? .on:.off; page.add(localEnabled)
        page.section(UiText.text("unlock.mac_password"))
        password.identifier = .init("unlock-new-password");repeated.identifier = .init("unlock-repeat-password");page.field(UiText.text("unlock.new_password"),password); page.field(UiText.text("unlock.repeat"),repeated)
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.mac_credential_note")))
        page.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("unlock.verify_save")) { [weak self] in self?.verify() },MacSettingsButton(UiText.text("unlock.delete_password")) { [weak self] in self?.remove() }]))
        page.section(UiText.text("unlock.local_component"))
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.component_note")))
        page.add(MacSettingsButton(UiText.text("unlock.sharing")) { _ = NSWorkspace.shared.open(URL(string:"x-apple.systempreferences:com.apple.Sharing-Settings.extension")!) })
        page.section(UiText.text("unlock.connection_tests"))
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.transport_note")))
        page.add(MacSettingsButton(UiText.text("unlock.temporary_test")) { [weak self] in
            guard let self else { return }; self.verification = MacUnlockConnectionWindow(); self.verification?.open()
        })
        page.add(MacSettingsButton(UiText.text("unlock.character_probe")) { [weak self] in
            guard let self else { return }
            do { try self.service.unlock.armPreparationProbe(pair:self.service.currentPairing); self.refreshDiagnostic() }
            catch { UiText.raw(self.status,error.localizedDescription) }
        })
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.probe_note")))
        page.add(MacSettingsButton(UiText.text("unlock.refresh_diagnostics")) { [weak self] in self?.refreshDiagnostic() })
        page.add(observations)
        refreshDiagnostic()
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[MacSettingsButton(UiText.text("unlock.check_config")) { [weak self] in self?.check() },MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() },MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        draftGuard = MacSettingsDraft(window) { [weak self] in
            guard let self else { return "" }; return MacSettingsDraft.values([self.enabled, self.localEnabled, self.password, self.repeated])
        }; draftGuard?.confirmDiscard=confirmDiscard;window?.delegate = self
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool { draftGuard?.windowShouldClose(sender) ?? true }
    required init?(coder:NSCoder) { fatalError() }
    private func refreshDiagnostic() {
        let value=diagnostics();UiText.raw(status,value.0);UiText.raw(observations,value.1)
    }
    func open() { refreshDiagnostic(); MacSettingsControls.open(self) }
    private func clear() { password.stringValue = ""; repeated.stringValue = "" }
    private func verify() {
        guard let pair = service.currentPairing,pair.confirmed else { clear(); UiText.set(status,UiText.text("unlock.pair_first_sentence")); return }
        guard !password.stringValue.isEmpty,password.stringValue == repeated.stringValue else { clear(); UiText.set(status,UiText.text("unlock.password_mismatch")); return }
        var bytes = Data(password.stringValue.utf8); clear()
        defer { bytes.resetBytes(in:0..<bytes.count) }
        do { try MacARDConnection.validate(username:Data(NSUserName().utf8),password:bytes); try MacVNCUnlockTest.validate(bytes) }
        catch { UiText.raw(status,error.localizedDescription); return }
        verification = MacUnlockConnectionWindow(enrollment:true)
        verification?.beginEnrollment(bytes) { [weak self] secret in
            guard let self,self.service.currentPairing == pair else { throw MacTab5Error.identity }
            try self.service.unlock.saveVerified(secret,pair:pair)
            UiText.set(self.status,UiText.text("unlock.verified_saved"))
        }
    }
    private func save() {
        guard password.stringValue.isEmpty,repeated.stringValue.isEmpty else { clear(); UiText.set(status,UiText.text("unlock.unverified_password")); return }
        do { try service.unlock.setPermissions(wifi:enabled.state == .on,local:localEnabled.state == .on,pair:service.currentPairing); UiText.raw(status,service.unlock.diagnostic); draftGuard?.markSaved() }
        catch { UiText.raw(status,error.localizedDescription) }
    }
    private func remove() {
        let alert = NSAlert(); alert.messageText = UiText.get("unlock.delete_password_prompt"); alert.informativeText = UiText.get("unlock.delete_password_note"); alert.addButton(withTitle:UiText.get("common.delete")); alert.addButton(withTitle:UiText.get("common.cancel"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        clear(); enabled.state = .off; localEnabled.state = .off
        do { try service.unlock.delete(); UiText.raw(status,service.unlock.diagnostic) } catch { UiText.set(status,UiText.text("unlock.keychain_delete_pending")) }
    }
    private func check() {
        UiText.set(status,UiText.text("unlock.checking_keychain"))
        DispatchQueue.global(qos:.utility).async { [weak self] in
            self?.service.unlock.load(force:true)
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                let configured = self.service.unlock.configured(self.service.currentPairing) || self.service.unlock.configured(self.service.currentPairing,transport:"USB")
                UiText.set(self.status,UiText.text(configured ? "unlock.configured_diagnostic":"unlock.needs_password",self.service.unlock.diagnostic))
            }
        }
    }
    override func close() { clear(); super.close() }
    func windowWillClose(_ notification:Notification) { clear(); verification?.window?.performClose(nil) }
}
