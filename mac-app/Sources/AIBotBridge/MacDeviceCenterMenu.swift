import AppKit

/// Keep the tray contract aligned with Windows DeviceCenterMenu.
enum MacDeviceCenterMenu {
    static func build(devices: [MacRegisteredDevice], deviceAction: @escaping (MacRegisteredDevice, String) -> Void, common: @escaping (String) -> Void) -> NSMenu {
        let menu = NSMenu(); menu.autoenablesItems = false
        menu.addItem(MacDeviceMenuItem(textKey: "nav.device_center", key: "devices") { common("devices") })
        let previews = devices.filter(\.enabled).sorted { $0.kind < $1.kind }
        if previews.count == 1, let device = previews.first {
            menu.addItem(MacDeviceMenuItem(textKey: "preview.title", key: "mirror") { deviceAction(device, "mirror") })
        } else if previews.count > 1 {
            let group = NSMenuItem(title:UiText.get("preview.title"),action:nil,keyEquivalent:"")
            group.identifier = .init("mirror")
            UiText.bind(group) { $0.title = UiText.get("preview.title") }
            let choices = NSMenu(); choices.autoenablesItems = false
            for device in previews {
                choices.addItem(MacDeviceMenuItem(device.name,key:"preview:"+device.id) { deviceAction(device,"mirror") })
            }
            group.submenu = choices; menu.addItem(group)
        }
        if !devices.isEmpty { menu.addItem(.separator()) }
        for device in devices.sorted(by: { $0.kind < $1.kind }) {
            let name = device.name.count > 24 ? String(device.name.prefix(23)) + "…" : device.name
            let group = NSMenuItem(title: name + (device.enabled ? "" : UiText.get("desktop.disabled")), action: nil, keyEquivalent: "")
            UiText.bind(group) { $0.title = name + (device.enabled ? "" : UiText.get("desktop.disabled")) }
            group.identifier = .init("device:" + device.id); group.isEnabled = device.enabled
            let submenu = NSMenu(); submenu.autoenablesItems = false
            let actions = device.kind == "esp8266"
                ? [("cycle", UiText.get("desktop.display_settings")), ("appearance", UiText.get("desktop.appearance")), ("data", UiText.get("desktop.data_settings")), ("legacy-settings", UiText.get("desktop.connection_settings"))]
                : [("gallery-browser", UiText.get("desktop.screensaver_gallery")), ("voice", UiText.get("desktop.voice_settings")), ("birthday-settings", UiText.get("desktop.calendar_and_birthdays")), ("computer-control", UiText.get("desktop.computer_control")), ("data", UiText.get("desktop.data_settings")), ("tab5", UiText.get("desktop.connection_settings"))]
            for (key, label) in actions {
                let textKey = ["cycle":"desktop.display_settings", "appearance":"desktop.appearance", "data":"desktop.data_settings", "legacy-settings":"desktop.connection_settings", "gallery-browser":"desktop.screensaver_gallery", "voice":"desktop.voice_settings", "birthday-settings":"desktop.calendar_and_birthdays", "computer-control":"desktop.computer_control", "tab5":"desktop.connection_settings"][key] ?? "desktop.data_settings"
                let entry = MacDeviceMenuItem(textKey: textKey, key: key) { deviceAction(device, key) }
                entry.isEnabled = device.enabled; submenu.addItem(entry)
            }
            group.submenu = submenu; menu.addItem(group)
        }
        menu.addItem(.separator())
        menu.addItem(MacDeviceMenuItem(textKey: "antigravity.session.title", key: "antigravity-session") { common("antigravity-session") })
        menu.addItem(MacDeviceMenuItem(textKey: "common.quit", key: "exit", shortcut: "q") { common("exit") })
        return menu
    }
}

private final class MacDeviceMenuItem: NSMenuItem {
    private let handler: () -> Void
    init(_ title: String, key: String, shortcut: String = "", action: @escaping () -> Void) {
        handler = action
        super.init(title: title, action: #selector(invoke), keyEquivalent: shortcut)
        identifier = .init(key); target = self
    }
    convenience init(textKey: String, key: String, shortcut: String = "", action: @escaping () -> Void) {
        self.init(UiText.get(textKey), key: key, shortcut: shortcut, action: action)
        UiText.bind(self) { $0.title = UiText.get(textKey) }
    }
    required init(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func invoke() {
        guard isEnabled else { return }
        menu?.cancelTrackingWithoutAnimation()
        DispatchQueue.main.async(execute: handler)
    }
}
