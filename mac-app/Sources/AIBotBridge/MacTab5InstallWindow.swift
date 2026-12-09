import AppKit
import UniformTypeIdentifiers

final class MacTab5InstallWindow: NSWindowController, NSWindowDelegate {
    private let ports = NSPopUpButton(), status = NSTextField(wrappingLabelWithString: "")
    private var actions: [NSButton] = []
    private let begin: () -> Bool, suspend: () -> Void, finish: (Bool) -> Void
    private let discover: () -> [String]
    private(set) var busy = false
    init(begin: @escaping () -> Bool = { false }, suspend: @escaping () -> Void = {}, finish: @escaping (Bool) -> Void = { _ in }, discover: @escaping () -> [String] = { let names=(try? FileManager.default.contentsOfDirectory(atPath:"/dev")) ?? [];return names.filter { $0.hasPrefix("cu.usbmodem") || $0.hasPrefix("cu.usbserial") }.sorted().map { "/dev/" + $0 } }) {
        self.begin = begin; self.suspend = suspend; self.finish = finish; self.discover = discover
        let window = MacBridgeSettingsStyle.window(UiText.text("install.mac.title"))
        super.init(window: window); window.delegate = self
        let page = MacBridgeSettingsPage()
        window.contentView = MacBridgeSettingsShell(body: page, status: status)
        func button(_ key: String, _ selector: Selector) { let button = NSButton(title: UiText.get(key), target: self, action: selector);UiText.set(button,UiText.text(key)); actions.append(button); page.add(button) }
        page.heading(UiText.text("install.mac.title"), subtitle: UiText.text("install.mac.subtitle"))
        page.section(UiText.text("install.mac.port_section"))
        page.add(MacBridgeSettingsStyle.note(UiText.text("install.mac.port_help")))
        page.field(UiText.text("install.mac.port"), ports); button("install.mac.refresh", #selector(refresh))
        page.section(UiText.text("install.mac.first"))
        button("install.mac.install", #selector(install))
        page.add(MacBridgeSettingsStyle.note(UiText.text("install.mac.after")))
        page.section(UiText.text("install.mac.backup_section"))
        button("install.mac.backup", #selector(backup))
        button("install.mac.restore", #selector(restore))
        button("install.mac.backups", #selector(openBackups))
        page.add(MacBridgeSettingsStyle.note(UiText.text("install.mac.private")))
        refresh()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    func open() { showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true) }
    func windowShouldClose(_ sender: NSWindow) -> Bool { !busy }
    @objc private func refresh() {
        guard !busy else { return }; ports.removeAllItems()
        ports.addItems(withTitles: discover())
        ports.selectItem(at: -1); UiText.set(status,UiText.text(ports.numberOfItems == 0 ? "install.mac.no_ports" : "install.mac.select_port"))
    }
    @objc private func openBackups() { _ = NSWorkspace.shared.open(MacFirmwareFlasher.backupDirectory) }
    @objc private func install() { let panel = NSOpenPanel(); panel.allowedContentTypes = [.zip]; guard panel.runModal() == .OK, let url = panel.url else { return }; execute(packageURL: url) }
    @objc private func backup() { execute() }
    @objc private func restore() { let panel = NSOpenPanel(); panel.allowedContentTypes = [.json]; guard panel.runModal() == .OK, let url = panel.url else { return }; execute(restoring: url) }
    private func execute(packageURL: URL? = nil, restoring: URL? = nil) {
        guard !busy, let port = ports.titleOfSelectedItem else { UiText.set(status,UiText.text("install.mac.port_first")); return }
        let alert = NSAlert(); alert.messageText = packageURL != nil ? UiText.get("install.mac.confirm_install") : restoring != nil ? UiText.get("install.mac.confirm_restore") : UiText.get("install.mac.confirm_backup")
        alert.informativeText = UiText.text("install.mac.confirm_body",port).text; alert.addButton(withTitle: UiText.get("install.mac.confirm")); alert.addButton(withTitle: UiText.get("install.mac.cancel"))
        guard alert.runModal() == .alertFirstButtonReturn, begin() else { return }
        busy = true; actions.forEach { $0.isEnabled = false }; ports.isEnabled = false; UiText.set(status,UiText.text("install.mac.prepare"))
        DispatchQueue.global(qos: .userInitiated).async { [self] in
            let work = FileManager.default.temporaryDirectory.appendingPathComponent("aibot-tab5-" + UUID().uuidString)
            var tool: MacFirmwareFlasher.ToolInstall?
            var didSuspend = false
            let stage: (String) -> Void = { value in DispatchQueue.main.async { UiText.raw(self.status,value) } }
            let present: (MacFirmwareStage) -> Void = { value in DispatchQueue.main.async { UiText.set(self.status,value.presentation) } }
            var message = UiText.text("install.mac.write_ok")
            do {
                let package = try packageURL.map(MacTab5InstallPackage.load)
                if let restoring { _ = try MacTab5FlashBackup.read(restoring) }
                tool = try MacFirmwareFlasher.prepareTool(stage: stage,present:present)
                suspend()
                didSuspend = true
                let installer = MacTab5Installer(run: { try MacFirmwareFlasher.process(tool!.executable.path, $0) }, stage: stage,present:present)
                let backup = try installer.execute(port: port, package: package, restoring: restoring, directory: MacFirmwareFlasher.backupDirectory, work: work)
                message = packageURL == nil && restoring == nil ? UiText.text("install.mac.backup_ok",backup.lastPathComponent) : UiText.text("install.mac.write_ok")
            } catch { message = UiText.text("install.mac.failed",error.localizedDescription) }
            tool?.cleanup(); if FileManager.default.fileExists(atPath: work.path) { try? FileManager.default.removeItem(at: work) }
            let result = message, suspended = didSuspend
            DispatchQueue.main.async { self.finish(suspended); self.busy = false; self.actions.forEach { $0.isEnabled = true }; self.ports.isEnabled = true; UiText.set(self.status,result) }
        }
    }
}
