import AppKit
import AVFoundation
import CoreAudio
import Speech

struct MacVoiceSettings: Equatable {
    var provider: String, source: MacVoiceCaptureSource?, input: String
    var microphone: MacVoiceMicrophone? = nil
    static func read(_ defaults: UserDefaults) -> Self {
        let stored = defaults.string(forKey: MacVoiceMicrophone.preferenceKey)
        let legacy = [MacSpeechProvider.key, MacVoiceCaptureSource.preferenceKey, MacAudioInputs.preference, MacTab5Voice.enabledKey].contains { defaults.object(forKey: $0) != nil }
        let microphone = stored.map(MacVoiceMicrophone.init(stored:)) ?? (legacy ? nil : .automatic)
        return .init(provider: defaults.string(forKey: MacSpeechProvider.key) == "doubao" ? "doubao" : "local",
              source: !legacy && stored == nil ? .tab5 : MacVoiceCaptureSource.saved(in: defaults),
              input: defaults.string(forKey: MacAudioInputs.preference) ?? "", microphone: microphone)
    }
    func save(_ defaults: UserDefaults) {
        defaults.set(provider, forKey: MacSpeechProvider.key)
        defaults.set(source?.rawValue, forKey: MacVoiceCaptureSource.preferenceKey)
        defaults.set(input, forKey: MacAudioInputs.preference)
        defaults.set(microphone?.stored, forKey: MacVoiceMicrophone.preferenceKey)
    }
}

struct MacVoiceEnvironment {
    var inputs: [MacAudioInput], defaultInput: AudioDeviceID?
    var doubaoInstalled: Bool, doubaoEnabled: Bool, doubaoRunning: Bool, cable: Bool
    var speechPermission: Bool, microphonePermission: Bool, localRecognition: Bool
    static func capture() -> Self {
        let inputs = MacAudioInputs.devices()
        let installed = MacDoubaoSpeech.installed()
        let state = MacTab5ComputerPlatform.main {
            (installed && MacDoubaoSpeech.inputSourceEnabled(), NSWorkspace.shared.runningApplications.contains { $0.bundleIdentifier == "com.bytedance.inputmethod.doubaoime" })
        }
        let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "zh-CN"))
        return .init(inputs: inputs, defaultInput: MacAudioInputs.defaultInputID(),
                     doubaoInstalled: installed, doubaoEnabled: state.0, doubaoRunning: state.1,
                     cable: (try? MacDoubaoAudio.device()) != nil,
                     speechPermission: SFSpeechRecognizer.authorizationStatus() == .authorized,
                     microphonePermission: AVCaptureDevice.authorizationStatus(for: .audio) == .authorized,
                     localRecognition: recognizer?.isAvailable == true && recognizer?.supportsOnDeviceRecognition == true)
    }
    var doubaoStatus: String {
        if !doubaoInstalled { return UiText.get("voice.doubao_not_installed_mac") }
        if !doubaoEnabled { return UiText.get("voice.doubao_not_enabled") }
        if !doubaoRunning { return UiText.get("voice.doubao_not_running_mac") }
        return UiText.get("voice.doubao_running_mac")
    }
    func issue(for value: MacVoiceSettings) -> String? {
        guard ["local", "doubao"].contains(value.provider), value.input.utf8.count <= 512,
              !value.input.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains) else { return UiText.get("voice.invalid_settings") }
        if value.provider == "doubao" {
            guard doubaoInstalled, doubaoEnabled else { return doubaoStatus }
        } else {
            guard speechPermission else { return UiText.get("voice.speech_permission_mac") }
            guard localRecognition else { return UiText.get("voice.chinese_unavailable") }
        }
        do {
            let route = try value.route(requested: value.source?.rawValue ?? "tab5", inputs: inputs, defaultInput: defaultInput)
            if route.source == .tab5 {
                return value.provider == "doubao" && !cable ? UiText.get("voice.cable_missing") : nil
            }
            return value.provider == "local" && !microphonePermission ? UiText.get("voice.mic_permission_mac") : nil
        } catch let failure as MacVoiceRouteFailure { return UiText.get(failure.uiKey) }
        catch { return error.localizedDescription }
    }
    func expectedInput(for value: MacVoiceSettings) -> String {
        if value.microphone == nil, value.source == nil { return UiText.get("voice.legacy_route") }
        do {
            let route = try value.route(requested: value.source?.rawValue ?? "tab5", inputs: inputs, defaultInput: defaultInput)
            guard route.source != .tab5 else { return UiText.get("voice.tab5_mic") }
            guard let input = route.input else { return UiText.get("voice.mac_mic") }
            return UiText.format(MacVoiceMicrophone.isDJI(input) ? "voice.route_dji" : "voice.route_mac", String(input.name.prefix(48)))
        } catch {
            return UiText.get("voice.input_unavailable")
        }
    }
}

/// One transactional voice entry. Opening only enumerates metadata in the
/// background; it never records, selects an input method or changes preferences.
final class MacVoiceSettingsWindow: NSWindowController, NSWindowDelegate {
    private let service: MacTab5Service, defaults: UserDefaults
    private let inspect: () throws -> MacVoiceEnvironment
    private let page = MacBridgeSettingsPage(), status = MacBridgeSettingsStyle.note(UiText.text("voice.loading"))
    private let availability = MacBridgeSettingsStyle.note("")
    private let guidance = MacBridgeSettingsStyle.note("")
    private let provider = MacSettingsControls.popup(keys: ["voice.mac_local", "voice.doubao"])
    private let input = NSPopUpButton()
    private var install: NSButton!, authorize: NSButton!, restore: NSButton!, saveButton: NSButton!
    private var choices: [(MacVoiceMicrophone, String)] = [], environment: MacVoiceEnvironment?
    private var baseline: MacVoiceSettings, selectedMicrophone: MacVoiceMicrophone
    private var generation = UUID(), saving = false, closed = false
    private var draftGuard: MacSettingsDraft?, timer: Timer?
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    init(service: MacTab5Service, defaults: UserDefaults = .standard,
         inspect: @escaping () throws -> MacVoiceEnvironment = MacVoiceEnvironment.capture, confirmDiscard: (() -> Bool)? = nil) {
        self.service = service; self.defaults = defaults; self.inspect = inspect
        baseline = .read(defaults); selectedMicrophone = baseline.displayedMicrophone
        super.init(window: MacBridgeSettingsStyle.window(UiText.text("voice.title"), width: 560, height: 480, minimumHeight: 420))
        window?.contentMinSize = NSSize(width: 520, height: 420)
        page.heading(UiText.text("voice.input"), subtitle: UiText.text("voice.next_recording"))
        provider.identifier = .init("voice-speech-provider"); provider.menu?.autoenablesItems = false
        provider.selectItem(at: baseline.provider == "doubao" ? 1 : 0)
        input.identifier = .init("voice-recording-microphone"); input.addItem(withTitle: UiText.get("voice.loading")); input.isEnabled = false
        input.cell?.lineBreakMode = .byTruncatingTail
        input.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        for control in [provider, input] { control.target = self; control.action = #selector(changed(_:)) }
        for (title, control) in [(UiText.text("voice.provider"), provider), (UiText.text("voice.microphone"), input)] {
            let label = MacBridgeSettingsStyle.label(title), spacer = NSView()
            label.widthAnchor.constraint(equalToConstant: 90).isActive = true
            control.widthAnchor.constraint(equalToConstant: 340).isActive = true
            spacer.setContentHuggingPriority(.defaultLow, for: .horizontal)
            page.add(MacBridgeSettingsStyle.row([label, control, spacer]))
        }
        guidance.isHidden = true; page.add(guidance)
        page.section(UiText.text("voice.capture_status"))
        availability.identifier = .init("voice-speech-availability"); page.add(availability)
        install = MacSettingsButton(UiText.text("voice.install_doubao")) { _ = NSWorkspace.shared.open(URL(string: "https://srf.doubao.com/pc")!) }
        install.identifier = .init("voice-install-doubao"); install.isHidden = true; page.add(install)
        authorize = MacSettingsButton(UiText.text("voice.authorize_mac")) { [weak self] in
            guard let self, !self.saving else { return }
            MacTab5Speech.authorize { [weak self] _ in self?.reload() }
        }
        authorize.isHidden = true; page.add(authorize)
        restore = MacSettingsButton(UiText.text("voice.restore_doubao")) { [weak self] in
            guard let self, !self.service.voice.busy, !self.saving else { return }
            MacDoubaoMicrophone().release { [weak self] result in
                guard let self else { return }
                if (try? result.get()) != nil { UiText.set(self.status, UiText.text("voice.restored")) }
                else { UiText.raw(self.status, MacDoubaoMicrophone.restorationStatus) }
            }
        }
        restore.isHidden = MacDoubaoMicrophone.restorationStatus.isEmpty; page.add(restore)
        saveButton = MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() }; saveButton.isEnabled = false
        window?.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [
            MacSettingsButton(UiText.text("voice.refresh")) { [weak self] in self?.reload() },
            MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }, saveButton])
        draftGuard = MacSettingsDraft(window) { [weak self] in self?.fingerprint ?? "" }; draftGuard?.confirmDiscard = confirmDiscard; window?.delegate = self
        UiText.bind(self, slot: "voice-readouts") { $0.relabelInputs(); $0.updateAvailability() }
        reload()
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            guard let self, self.window?.isVisible == true else { return }; self.updateAvailability()
        }
    }
    required init?(coder: NSCoder) { fatalError() }
    deinit { timer?.invalidate() }
    private var draft: MacVoiceSettings {
        var value = baseline.selecting(selectedMicrophone)
        value.provider = provider.indexOfSelectedItem == 1 ? "doubao" : "local"
        return value
    }
    private var fingerprint: String { let d = draft; return d.provider + "|" + (d.source?.rawValue ?? "") + "|" + d.input + "|" + (d.microphone?.stored ?? "legacy") }
    func open() { MacSettingsControls.open(self) }
    func windowShouldClose(_ sender: NSWindow) -> Bool { draftGuard?.windowShouldClose(sender) ?? true }
    func windowWillClose(_ notification: Notification) { closed = true; generation = UUID(); timer?.invalidate() }
    @objc private func changed(_ sender: NSPopUpButton) {
        if sender === input {
            let index = input.indexOfSelectedItem
            if choices.indices.contains(index) { selectedMicrophone = choices[index].0 }
        }
        updateAvailability(); if draft == baseline { UiText.raw(status, "") } else { UiText.set(status, UiText.text("voice.unsaved")) }
    }
    private func relabelInputs() {
        for (index, choice) in choices.enumerated() {
            let key: String?
            switch choice.0 {
            case .automatic: key = "voice.automatic"
            case .tab5: key = "voice.tab5_mic"
            case .systemDefault: key = "voice.mac_mic"
            case .legacy: key = baseline.source == nil ? "voice.legacy_tab5" : "voice.legacy_dji"
            case .device, .invalid: key = nil
            }
            if let key { input.item(at: index)?.title = UiText.get(key) }
        }
    }
    private func updateAvailability() {
        guard let environment else { return }
        let value = draft
        input.isEnabled = !saving
        provider.item(at: 1)?.isEnabled = environment.doubaoInstalled
        provider.item(at: 1)?.title = environment.doubaoInstalled ? UiText.get("voice.doubao") : UiText.get("voice.doubao_missing_option")
        install.isHidden = environment.doubaoInstalled
        authorize.isHidden = value.provider != "local" || (environment.speechPermission && environment.microphonePermission)
        let expected = value == baseline ? UiText.get("voice.next") : UiText.get("voice.after_save")
        var lines = [expected + environment.expectedInput(for: value), service.voice.microphoneUiStatus]
        if let issue = environment.issue(for: value) { lines.append(issue) }
        else if value.provider == "doubao", !environment.doubaoRunning { lines.append(UiText.get("voice.doubao_prepare")) }
        availability.stringValue = lines.joined(separator: "\n")
        guidance.stringValue = selectedMicrophone == .legacy ? UiText.get("voice.keep_legacy") : {
            if case .device = selectedMicrophone { return UiText.get("voice.no_fallback") }; return ""
        }()
        guidance.isHidden = guidance.stringValue.isEmpty
        input.toolTip = input.titleOfSelectedItem
    }
    private func reload() {
        guard !closed, !saving else { return }
        let owner = UUID(); generation = owner; environment = nil
        input.isEnabled = false; saveButton.isEnabled = false; UiText.set(status, UiText.text("voice.loading_mac"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self, inspect] in
            let result = Result { try inspect() }
            DispatchQueue.main.async {
                guard let self, !self.closed, self.generation == owner else { return }
                switch result {
                case .failure: UiText.set(self.status, UiText.text("voice.load_failed"))
                case .success(let env):
                    self.environment = env
                    self.choices = [(.automatic, UiText.get("voice.automatic")), (.tab5, UiText.get("voice.tab5_mic")), (.systemDefault, UiText.get("voice.mac_mic"))]
                    self.choices += env.inputs.filter(MacVoiceMicrophone.isPhysical).map { (.device($0.uid), $0.name) }
                    if !self.choices.contains(where: { $0.0 == self.selectedMicrophone }) {
                        let label = self.selectedMicrophone == .legacy ? (self.baseline.source == nil ? UiText.get("voice.legacy_tab5") : UiText.get("voice.legacy_dji")) : UiText.get("voice.input_missing")
                        self.choices.append((self.selectedMicrophone, label))
                    }
                    self.input.removeAllItems(); self.input.addItems(withTitles: self.choices.map { $0.1 })
                    self.input.selectItem(at: self.choices.firstIndex(where: { $0.0 == self.selectedMicrophone }) ?? 0)
                    self.saveButton.isEnabled = true; UiText.raw(self.status, ""); self.updateAvailability()
                }
            }
        }
    }
    private func save() {
        guard !saving, environment != nil, !service.voice.busy else { UiText.set(status, UiText.text("voice.wait_devices")); return }
        let value = draft, owner = UUID(); generation = owner; saving = true
        provider.isEnabled = false; input.isEnabled = false; saveButton.isEnabled = false
        UiText.set(status, UiText.text("voice.checking_mac"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self, inspect] in
            let result = Result { try inspect() }
            DispatchQueue.main.async {
                guard let self, !self.closed, self.generation == owner else { return }
                self.saving = false; self.provider.isEnabled = true; self.saveButton.isEnabled = true
                defer { self.updateAvailability() }
                guard !self.service.voice.busy, self.draft == value, MacVoiceSettings.read(self.defaults) == self.baseline else {
                    UiText.set(self.status, UiText.text("voice.changed")); return
                }
                switch result {
                case .failure: UiText.set(self.status, UiText.text("voice.check_failed"))
                case .success(let env):
                    self.environment = env
                    if let issue = env.issue(for: value) { UiText.raw(self.status, issue); return }
                    value.save(self.defaults); self.baseline = value; self.draftGuard?.markSaved(); self.close()
                }
            }
        }
    }
}
