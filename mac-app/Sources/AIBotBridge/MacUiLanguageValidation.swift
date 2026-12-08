import AppKit

enum MacUiLanguageValidation {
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
        defer { window.close() }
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
            content.layoutSubtreeIfNeeded(); content.displayIfNeeded()
            guard let bitmap = content.bitmapImageRepForCachingDisplay(in: content.bounds) else { throw MacTab5LocalError.invalid("Device center bitmap allocation failed") }
            content.cacheDisplay(in: content.bounds, to: bitmap)
            guard let data = bitmap.representation(using: .png, properties: [:]) else { throw MacTab5LocalError.invalid("Device center PNG encoding failed") }
            try data.write(to: output.appendingPathComponent(name + ".png"))
        }
        try capture("zh-device-center")
        language.selector.selectItem(at: 1); language.selector.sendAction(language.selector.action, to: language.selector.target)
        guard UiText.language == "en", window.title == "AI-bot · Device Center",
              pages.selectedTabViewItem === selected, draft.stringValue == original,
              editor.window === editorWindow, editorWindow.contentView === editorContent, editorWindow.windowNumber == editorNumber, editor.hasUnsavedChanges,
              descendants(editorContent).first(where: { $0.identifier?.rawValue == "birthday-name" }) === draft,
              defaults.string(forKey: UiText.settingKey) == "en", menu.items.first?.title == "Device Center"
        else { throw MacTab5LocalError.invalid("Immediate UI language switch or content preservation failed") }
        try capture("en-device-center")
        language.selector.selectItem(at: 0); language.selector.sendAction(language.selector.action, to: language.selector.target)
        guard window.title == "AI-bot · 设备中心", draft.stringValue == original else { throw MacTab5LocalError.invalid("Switching back changed editor content or missed window title") }
        guard editor.window === editorWindow, editorWindow.contentView === editorContent, editorWindow.windowNumber == editorNumber, editor.hasUnsavedChanges,
              descendants(editorContent).first(where: { $0.identifier?.rawValue == "birthday-name" }) === draft,
              let cancel = descendants(editorContent).compactMap({ $0 as? NSButton }).first(where: { $0.keyEquivalent == "\u{1b}" }) else { throw MacTab5LocalError.invalid("Switching back changed real editor identity/dirty state or cancel action") }
        cancel.performClick(nil)
        guard cancelled, !editorWindow.isVisible, try birthdayStore.file.read() == birthdaysBefore else { throw MacTab5LocalError.invalid("Cancelling the real editor changed its store") }
        print("DESKTOP_UI_NATIVE_OK immediate_selection persistence real_editor_identity_body_dirty_cancel_unchanged_store menu current_page")
    }
}
