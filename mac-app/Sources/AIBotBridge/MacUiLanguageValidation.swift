import AppKit

enum MacUiLanguageValidation {
    static func persistedEditorPreferences(_ defaults: UserDefaults, suite: String) -> [String:Any] {
        (defaults.persistentDomain(forName: suite) ?? [:]).filter { $0.key != UiText.settingKey }
    }
    // Same production device center and controls; no AppDelegate, listeners, device I/O or credentials.
    @MainActor static func run(_ output: URL) throws {
        _ = NSApplication.shared; NSApp.setActivationPolicy(.prohibited)
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        let suite = "AI-bot-language-ui-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite); UiText.apply("zh-CN") }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        UiText.initialize("zh-CN")
        let codex = MacTab5Codex(store: .init(root: root, key: { Data(repeating: 1, count: 32) }), enabled: { false }, call: { _, _ in [:] })
        let computer = MacTab5Computer(defaults: defaults, backend: .init(read: { [:] }, perform: { _, _, _ in false }))
        let voice = MacTab5Voice(enabled: { false }, backend: .init(start: { _, _ in }, feed: { _ in }, finish: {}, cancel: {}))
        let service = MacTab5Service(port: 8765, host: { "192.168.1.10" }, gallery: .init(directory: root), computer: computer, codex: codex, voice: voice, birthdays: MacBirthdays(directory: root), agenda: MacAgenda(directory: root), load: { nil }, save: { _ in })
        let usb = MacTab5USB(service: service)
        let registry = MacDeviceRegistry(directory: root); try registry.add("tab5")
        let center = MacTab5Window(service: service, usb: usb, registry: registry, uiDefaults: defaults)
        guard let window = center.window, let content = window.contentView else { throw MacTab5LocalError.invalid("Device center window missing") }
        window.appearance = NSAppearance(named: .aqua)
        defer { window.close() }
        func require<T>(_ value: T?, _ message: String) throws -> T { guard let value else { throw MacTab5LocalError.invalid(message) }; return value }
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        guard let pages = descendants(content).compactMap({ $0 as? NSTabView }).first,
              let navigation = descendants(content).compactMap({ $0 as? MacBridgeNavigationButton }).first(where: { $0.tag == 2 })
        else { throw MacTab5LocalError.invalid("Bridge settings navigation missing") }
        navigation.performClick(nil); content.layoutSubtreeIfNeeded()
        guard let selected = pages.selectedTabViewItem, selected.identifier as? String == "bridge-settings",
              let page = selected.view,
              let language = descendants(page).compactMap({ $0 as? MacUiLanguageControl }).first
        else { throw MacTab5LocalError.invalid("Bridge language control missing after navigation") }
        let birthdayStore = MacBirthdays(directory: root)
        let birthdaysBefore = try birthdayStore.file.read()
        var cancelled = false
        let editor = MacBirthdayWindow(store: birthdayStore, confirmDiscard: { cancelled = true; return true })
        editor.open()
        guard let editorWindow = editor.window, let editorContent = editorWindow.contentView,
              let draft = descendants(editorContent).compactMap({ $0 as? NSTextField }).first(where: { $0.identifier?.rawValue == "birthday-name" }) else { throw MacTab5LocalError.invalid("Real birthday editor field missing") }
        defer { editorWindow.close() }
        draft.stringValue = "草稿 Draft {0}{1}"; let original = draft.stringValue
        let editorNumber = editorWindow.windowNumber
        guard editor.hasUnsavedChanges else { throw MacTab5LocalError.invalid("Real birthday editor did not track its draft") }
        let menu = MacDeviceCenterMenu.build(devices: [], deviceAction: { _, _ in }, common: { _ in })
        func capture(_ name: String) throws {
            try MacTab5UIValidation.render(content, to: output.appendingPathComponent(name + ".png"))
        }
        // Actual advanced editors, isolated defaults/stores and synthetic microphone metadata.
        // No service refresh, credentials, account access, microphone capture or message send.
        let agendaStore = MacAgenda(directory: root)
        try agendaStore.file.update { $0.items = [] }
        let agendaBefore = try agendaStore.file.read()
        var discarded = 0, unexpectedSaves = 0
        let agenda = MacAgendaWindow(store: agendaStore, confirmDiscard: { discarded += 1; return true })
        let stocks = MacStocksWindow(defaults: defaults, confirmDiscard: { discarded += 1; return true }, lookup: { _ in [] }) { unexpectedSaves += 1 }
        let weather = MacDataSettingsForm(.init(city: "原城市 City {0}", latitude: 1, longitude: 2, symbols: ["usAAPL"]))
        weather.form.prepare(confirmDiscard: { discarded += 1; return true })
        let environment = MacVoiceEnvironment(inputs: [.init(id: 1, uid: "mic", name: "麦克风 mic {0}{1}")], defaultInput: 1,
            doubaoInstalled: true, doubaoEnabled: true, doubaoRunning: true, cable: true, speechPermission: true, microphonePermission: true, localRecognition: true)
        let voiceEditor = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: { environment }, confirmDiscard: { discarded += 1; return true })
        let pinStore = MacTaskPins(directory: root), pinID = "00112233-4455-6677-8899-aabbccddeeff"
        try pinStore.save([pinID]); let pinsBefore = try pinStore.read()
        let pins = MacTaskPinsWindow(codex: codex, store: pinStore, confirmDiscard: { discarded += 1; return true }, permissions: {})
        let controllers: [NSWindowController] = [agenda, stocks, weather.form, voiceEditor, pins]
        let extraWindows = try controllers.map { try require($0.window, "Advanced editor window missing") }
        defer { extraWindows.forEach { $0.close() } }
        guard let agendaDraft = agenda.window?.contentView.flatMap({ descendants($0).compactMap { $0 as? NSTextField }.first { $0.identifier?.rawValue == "agenda-name" } }),
              let stockDraft = stocks.window?.contentView.flatMap({ descendants($0).compactMap { $0 as? NSTextField }.first { $0.identifier?.rawValue == "stock-query" } }),
              let voiceContent = voiceEditor.window?.contentView,
              let input = descendants(voiceContent).compactMap({ $0 as? NSPopUpButton }).first(where: { $0.identifier?.rawValue == "voice-recording-microphone" }) else { throw MacTab5LocalError.invalid("Advanced editor input missing") }
        guard let pinContent = pins.window?.contentView,
              let pinButton = descendants(pinContent).compactMap({ $0 as? NSButton }).first(where: { $0.identifier?.rawValue == "task-pin-" + pinID }),
              let pinLabel = descendants(pinContent).compactMap({ $0 as? NSTextField }).first(where: { $0.identifier?.rawValue == "task-pin-title" }) else { throw MacTab5LocalError.invalid("Actual task pin input missing") }
        pinButton.performClick(nil)
        let limit = Date().addingTimeInterval(5)
        while input.numberOfItems < 4 && Date() < limit { RunLoop.current.run(until: Date().addingTimeInterval(0.01)) }
        guard input.numberOfItems == 4 else { throw MacTab5LocalError.invalid("Synthetic voice environment did not load") }
        agendaDraft.stringValue = original; stockDraft.stringValue = original; weather.city.stringValue = original
        input.selectItem(at: 3); input.sendAction(input.action, to: input.target)
        let extraContents = try extraWindows.map { try require($0.contentView, "Advanced editor body missing") }
        let rawDrafts = extraContents.map { MacSettingsDraft.editableValues(in: $0) }
        let defaultsBefore = persistedEditorPreferences(defaults,suite:suite)
        func checkAdvanced() throws {
            guard agendaDraft.stringValue == original, stockDraft.stringValue == original, weather.city.stringValue == original,
                  agenda.hasUnsavedChanges, stocks.hasUnsavedChanges, weather.form.hasUnsavedChanges, voiceEditor.hasUnsavedChanges, pins.hasUnsavedChanges,
                  pinLabel.stringValue == UiText.format("pins.not_loaded", pinID),
                  input.indexOfSelectedItem == 3, input.titleOfSelectedItem == "麦克风 mic {0}{1}",
                  controllers.enumerated().allSatisfy({ $0.element.window === extraWindows[$0.offset] && $0.element.window?.contentView === extraContents[$0.offset] }),
                  extraContents.map({ MacSettingsDraft.editableValues(in: $0) }) == rawDrafts else { throw MacTab5LocalError.invalid("Language changed actual advanced editor identity/body/options/dirty state") }
        }
        func captureAdvanced(_ prefix: String) throws {
            for (index, body) in extraContents.enumerated() {
                extraWindows[index].appearance = NSAppearance(named: .aqua)
                try MacTab5UIValidation.render(body, to: output.appendingPathComponent(prefix + "-advanced-" + String(index) + ".png"))
            }
            try MacTab5UIValidation.render(editorContent, to: output.appendingPathComponent(prefix + "-birthday.png"))
        }
        let services = try MacUiServicesValidation(root:root,output:output,service:service,registry:registry)
        defer { services.dispose() }
        let support=try MacUiSupportValidation(output:output)
        defer { support.dispose() }
        let remaining=try MacUiRemainingValidation(root:root,output:output,service:service)
        defer { remaining.dispose() }
        let tools=try MacUiToolsValidation(root:root,output:output,service:service,usb:usb)
        defer { tools.dispose() }
        try checkAdvanced(); try captureAdvanced("zh"); try services.capture("zh");try support.capture("zh");try remaining.capture("zh");try tools.capture("zh")

        try capture("zh-device-center")
        language.selector.selectItem(at: 1); language.selector.sendAction(language.selector.action, to: language.selector.target)
        guard UiText.language == "en", window.title == "AI-bot · Device Center",
              pages.selectedTabViewItem === selected, draft.stringValue == original,
              editor.window === editorWindow, editorWindow.contentView === editorContent, editorWindow.windowNumber == editorNumber, editor.hasUnsavedChanges,
              descendants(editorContent).first(where: { $0.identifier?.rawValue == "birthday-name" }) === draft,
              defaults.string(forKey: UiText.settingKey) == "en", menu.items.first?.title == "Device Center"
        else { throw MacTab5LocalError.invalid("Immediate UI language switch or content preservation failed") }
        try checkAdvanced(); try services.check();try support.check();try remaining.check();try tools.check(); try captureAdvanced("en"); try services.capture("en");try support.capture("en");try remaining.capture("en");try tools.capture("en")
        try capture("en-device-center")
        language.selector.selectItem(at: 0); language.selector.sendAction(language.selector.action, to: language.selector.target)
        guard window.title == "AI-bot · 设备中心", draft.stringValue == original else { throw MacTab5LocalError.invalid("Switching back changed editor content or missed window title") }
        guard editor.window === editorWindow, editorWindow.contentView === editorContent, editorWindow.windowNumber == editorNumber, editor.hasUnsavedChanges,
              descendants(editorContent).first(where: { $0.identifier?.rawValue == "birthday-name" }) === draft,
              let cancel = descendants(editorContent).compactMap({ $0 as? NSButton }).first(where: { $0.keyEquivalent == "\u{1b}" }) else { throw MacTab5LocalError.invalid("Switching back changed real editor identity/dirty state or cancel action") }
        try checkAdvanced(); try services.check();try support.check();try remaining.check();try tools.check(); try services.cancel();try support.complete();try remaining.complete();try tools.complete()
        for window in extraWindows { window.performClose(nil) }
        guard discarded == extraWindows.count, unexpectedSaves == 0, extraWindows.allSatisfy({ !$0.isVisible }),
              try agendaStore.file.read() == agendaBefore, try pinStore.read() == pinsBefore,
              NSDictionary(dictionary: persistedEditorPreferences(defaults,suite:suite)).isEqual(to: defaultsBefore)
        else { throw MacTab5LocalError.invalid("Cancelling advanced editors changed storage or skipped dirty guards") }
        print("DESKTOP_UI_ADVANCED_OK birthday agenda stocks weather voice pins real_windows opaque_drafts stable_options dirty_cancel_no_save")
        cancel.performClick(nil)
        guard cancelled, !editorWindow.isVisible, try birthdayStore.file.read() == birthdaysBefore else { throw MacTab5LocalError.invalid("Cancelling the real editor changed its store") }
        print("DESKTOP_UI_NATIVE_OK immediate_selection persistence real_editor_identity_body_dirty_cancel_unchanged_store menu current_page")
    }
}
