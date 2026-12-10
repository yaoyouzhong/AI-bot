import AppKit
import UniformTypeIdentifiers

final class MacComputerWindow: NSWindowController {
    private let defaults:UserDefaults
    private let loadLaunchers:() throws -> [MacTab5Launcher],saveLaunchers:([MacTab5Launcher]) throws -> Void
    private let service: MacTab5Service, status = MacBridgeSettingsStyle.note("")
    private let enabled = UiText.checkbox("computer.enable_mac",target:nil,action:nil)
    private var names: [NSTextField] = [], paths: [NSTextField] = [], ids: [String] = []
    private var draftGuard:MacSettingsDraft?
    private var original: [MacTab5Launcher]?
    private var unlockWindow:MacUnlockSettingsWindow?
    init(service: MacTab5Service, music: @escaping () -> Void, defaults:UserDefaults = .standard, loadLaunchers:(() throws -> [MacTab5Launcher])?=nil, saveLaunchers:(([MacTab5Launcher]) throws -> Void)?=nil, confirmDiscard:(() -> Bool)?=nil) {
        self.service = service;self.defaults=defaults;self.loadLaunchers=loadLaunchers ?? { try service.computer.launchers.load() };self.saveLaunchers=saveLaunchers ?? { try service.computer.launchers.save($0) }; super.init(window:MacBridgeSettingsStyle.window(UiText.text("computer.title"),width:720,height:700))
        let page = MacBridgeSettingsPage(); page.stack.spacing = 12; page.heading(UiText.text("computer.title"))
        enabled.state = service.computer.isEnabled ? .on:.off; page.add(enabled)
        page.add(MacBridgeSettingsStyle.note(UiText.text("computer.security_note")))
        let unlock = MacSettingsButton(UiText.text("computer.unlock_mac")) { [weak self] in
            guard let self else { return }
            if self.unlockWindow == nil { self.unlockWindow = MacUnlockSettingsWindow(service:service) }
            self.unlockWindow?.open()
        }
        page.add(MacBridgeSettingsStyle.row([unlock, MacSettingsButton(UiText.text("computer.music_permissions"),music)]))
        let separator = NSBox(); separator.boxType = .separator; page.add(separator)
        page.add(MacBridgeSettingsStyle.label(UiText.text("computer.shortcuts"), size: 15, weight: .semibold))
        page.add(MacBridgeSettingsStyle.note(UiText.text("computer.mac_note")))
        var initial: [MacTab5Launcher]
        do { initial = try self.loadLaunchers(); original = initial }
        catch { initial = []; UiText.raw(status,error.localizedDescription) }
        for i in 0..<4 {
            let item = initial.indices.contains(i) ? initial[i]:nil
            let name = NSTextField(string:item?.name ?? ""), path = NSTextField(string:item?.path ?? "")
            name.identifier = .init("computer-name-"+String(i));path.identifier = .init("computer-path-"+String(i))
            path.isEditable = false; path.isSelectable = true; UiText.placeholder(path,"computer.not_selected")
            names.append(name); paths.append(path); ids.append(item?.id ?? UUID().uuidString.lowercased())
            let buttons = MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("computer.pick_app")) { [weak self] in self?.choose(i,folder:false) },MacSettingsButton(UiText.text("computer.pick_folder")) { [weak self] in self?.choose(i,folder:true) },MacSettingsButton(UiText.text("computer.remove")) { [weak self] in self?.names[i].stringValue = ""; self?.paths[i].stringValue = ""; self?.ids[i] = UUID().uuidString.lowercased() }])
            let group = NSStackView(); group.orientation = .vertical; group.alignment = .leading; group.spacing = 6
            group.addArrangedSubview(MacBridgeSettingsStyle.label(UiText.text("computer.entry_mac",i+1),weight:.semibold))
            let nameRow = MacBridgeSettingsStyle.row([MacBridgeSettingsStyle.label(UiText.text("computer.name")),name])
            let pathRow = MacBridgeSettingsStyle.row([MacBridgeSettingsStyle.label(UiText.text("computer.path")),path])
            for row in [nameRow,pathRow] {
                row.arrangedSubviews[0].widthAnchor.constraint(equalToConstant:80).isActive = true
                row.arrangedSubviews[1].widthAnchor.constraint(equalTo:row.widthAnchor,constant:-92).isActive = true
                group.addArrangedSubview(row); row.widthAnchor.constraint(equalTo:group.widthAnchor).isActive = true
            }
            group.addArrangedSubview(buttons)
            for field in [name,path] { field.setContentHuggingPriority(.defaultLow,for:.horizontal); field.setContentCompressionResistancePriority(.defaultLow,for:.horizontal) }
            page.add(group)
        }
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() },MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        draftGuard = MacSettingsDraft(window) { [weak self] in guard let self else { return "" }; return MacSettingsDraft.values(self.names + self.paths + [self.enabled]) };draftGuard?.confirmDiscard=confirmDiscard
    }
    required init?(coder:NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self, fitInitialHeight: true) }
    private func choose(_ index: Int, folder: Bool) {
        let panel = NSOpenPanel(); panel.canChooseDirectories = folder; panel.canChooseFiles = !folder; panel.allowsMultipleSelection = false
        if !folder { panel.allowedContentTypes = [.application] }
        guard panel.runModal() == .OK, let url = panel.url else { return }
        paths[index].stringValue = url.resolvingSymlinksInPath().path
        ids[index] = UUID().uuidString.lowercased()
        if names[index].stringValue.isEmpty { names[index].stringValue = String(FileManager.default.displayName(atPath:url.path).prefix(16)) }
    }
    private func save() {
        window?.makeFirstResponder(nil)
        do {
            guard let original, try loadLaunchers() == original else { UiText.set(status,UiText.text("computer.changed"));return }
            let values = paths.indices.filter { !paths[$0].stringValue.isEmpty }.map { MacTab5Launcher(id:ids[$0],name:names[$0].stringValue.trimmingCharacters(in:.whitespacesAndNewlines),path:paths[$0].stringValue) }
            try saveLaunchers(values); defaults.set(enabled.state == .on,forKey:MacTab5Computer.enabledKey); close()
        } catch { UiText.raw(status,error.localizedDescription) }
    }
}
