import AppKit

/// Real menu-bar presentation with explicit offline dependencies, never AppDelegate.
@MainActor final class MacIsolatedDesktopUi: NSObject, NSApplicationDelegate {
    let defaults:UserDefaults, root:URL
    private let instance:MacApplicationInstance
    private let center:MacTab5Window
    private let item:NSStatusItem
    private let menu:NSMenu
    private let applicationMenu:NSMenu
    private let interactive:Bool
    private var lifecycleOperation:String?
    private var windows:[NSWindowController]=[]
    private static func descendants(_ view:NSView) -> [NSView] { [view]+view.subviews.flatMap(descendants) }
    init(id:String, interactive:Bool) throws {
        self.interactive=interactive
        guard (8...48).contains(id.utf8.count),id.utf8.allSatisfy({ (65...90).contains($0)||(97...122).contains($0)||(48...57).contains($0)||$0==45 }) else { throw MacTab5LocalError.invalid("Invalid isolated UI profile ID") }
        let root=FileManager.default.temporaryDirectory.appendingPathComponent("AI-bot-desktop-ui",isDirectory:true).appendingPathComponent(id,isDirectory:true)
        self.root=root;instance=try MacApplicationInstance(directory:root)
        guard let defaults=UserDefaults(suiteName:"AI-bot-isolated-ui."+id) else { throw MacTab5Error.unavailable }
        self.defaults=defaults;UiText.initialize(defaults.string(forKey:UiText.settingKey))
        let codex=MacTab5Codex(store:.init(root:root,key:{ Data(repeating:1,count:32) }),enabled:{ false },call:{ _,_ in [:] })
        let computer=MacTab5Computer(defaults:defaults,backend:.init(read:{ [:] },perform:{ _,_,_ in false }))
        let voice=MacTab5Voice(enabled:{ false },backend:.init(start:{ _,_ in },feed:{ _ in },finish:{},cancel:{}))
        let service=MacTab5Service(port:8765,host:{ "127.0.0.1" },gallery:.init(directory:root),computer:computer,codex:codex,voice:voice,birthdays:MacBirthdays(directory:root),agenda:MacAgenda(directory:root),load:{ nil },save:{ _ in })
        let registry=MacDeviceRegistry(directory:root)
        var bridge:((MacBridgeAction)->Void)?
        center=MacTab5Window(service:service,usb:MacTab5USB(service:service),canBegin:{ false },bridgeAction:{ bridge?($0) },registry:registry,uiDefaults:defaults,readStartup:{ false },writeStartup:{ _ in throw MacTab5Error.unavailable },presentationOnly:true)
        var common:((String)->Void)?
        menu=MacDeviceCenterMenu.build(devices:[],deviceAction:{ _,_ in },common:{ common?($0) })
        let entries=MacDeviceCenterMenu.build(devices:[],deviceAction:{ _,_ in },common:{ common?($0) })
        let applicationMenu=NSMenu();let applicationItem=NSMenuItem(title:"AI-bot UI",action:nil,keyEquivalent:"")
        applicationItem.submenu=entries;applicationMenu.addItem(applicationItem);self.applicationMenu=applicationMenu
        item=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
        super.init()
        bridge={ [weak self] action in self?.show(action) }
        common={ [weak self] action in if action=="exit" { NSApp.terminate(nil) } else { self?.center.open() } }
        item.button?.title="AI-bot UI";item.menu=menu
        NSApp.mainMenu=applicationMenu
        if !interactive { item.isVisible=false;center.window?.setFrameOrigin(NSPoint(x:-20000,y:-20000)) }
        UiText.bind(self,slot:"isolated") { host in
            host.center.window?.title=UiText.format("isolated.title",UiText.get("nav.device_center"))
            host.restrictActions()
        }
    }
    private func restrictActions() {
        guard let content=center.window?.contentView else { return }
        for view in Self.descendants(content) {
            guard let control=view as? NSControl else { continue }
            control.isEnabled = control is MacBridgeNavigationButton || control.identifier?.rawValue=="ui-language-choice" || ["about","bridge-status"].contains(control.identifier?.rawValue ?? "")
        }
    }
    private func show(_ action:MacBridgeAction) {
        let controller:NSWindowController
        switch action {
        case .about:controller=MacAboutWindow.make(version:"isolated-ui",system:ProcessInfo.processInfo.operatingSystemVersionString,open:{ _ in })
        case .status:controller=MacBridgeStatusWindow(capture:{ .init(devices:[],data:[],listener:"") },reconnect:{ _,done in done(.failure(MacTab5Error.unavailable)) })
        default:return
        }
        windows.append(controller);MacSettingsControls.open(controller)
    }
    func applicationDidFinishLaunching(_ notification:Notification) {
        if interactive { center.open() };restrictActions()
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            if let operation=self.lifecycleOperation {
                do {
                    try self.verifyProbe(operation)
                    guard NSApp.mainMenu === self.applicationMenu,
                          let event=NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:.command,timestamp:ProcessInfo.processInfo.systemUptime,windowNumber:self.center.window?.windowNumber ?? 0,context:nil,characters:"q",charactersIgnoringModifiers:"q",isARepeat:false,keyCode:12),
                          self.applicationMenu.performKeyEquivalent(with:event) else { throw MacTab5LocalError.invalid("Isolated UI Command-Q route missing") }
                } catch { fputs("Isolated lifecycle probe failed: \(error.localizedDescription)\n",stderr);exit(1) }
            } else {
                // Own-widget state only; this is not proof of physical menu-bar visibility.
                let value:[String:Any] = ["result":"DESKTOP_UI_ISOLATED_RESIDENT_READY","pid":ProcessInfo.processInfo.processIdentifier,"statusItemVisible":self.item.isVisible,"buttonAttached":self.item.button?.window != nil,"buttonWidth":self.item.button?.frame.width ?? 0,"physicalVisibilityVerified":false]
                if let data=try? JSONSerialization.data(withJSONObject:value,options:[.sortedKeys]),let line=String(data:data,encoding:.utf8) { print(line) }
            }
        }
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool)->Bool { center.open();restrictActions();return false }
    func applicationWillTerminate(_ notification:Notification) {
        defaults.synchronize();windows.forEach { $0.close() };center.close();NSStatusBar.system.removeStatusItem(item)
        if lifecycleOperation != nil { print("DESKTOP_UI_ISOLATED_EXIT_OK appkit_command_q application_will_terminate no_signal") }
    }
    func prepareLifecycleProbe(_ operation:String) throws {
        guard operation=="read" || UiText.isSupported(operation) else { throw MacTab5Error.unavailable }
        lifecycleOperation=operation
    }
    func probe(_ operation:String) throws {
        try verifyProbe(operation)
        center.close();NSStatusBar.system.removeStatusItem(item)
    }
    private func verifyProbe(_ operation:String) throws {
        guard let content=center.window?.contentView,let navigation=Self.descendants(content).compactMap({ $0 as? MacBridgeNavigationButton }).first(where:{ $0.tag==2 }) else { throw MacTab5Error.unavailable }
        navigation.performClick(nil);content.layoutSubtreeIfNeeded()
        guard let language=Self.descendants(content).compactMap({ $0 as? MacUiLanguageControl }).first else { throw MacTab5Error.unavailable }
        let window=center.window
        if operation != "read" {
            guard UiText.isSupported(operation) else { throw MacTab5Error.unavailable }
            language.selector.selectItem(at:operation=="en" ? 1:0);language.changeLanguage()
        }
        guard center.window === window,UiText.normalize(defaults.string(forKey:UiText.settingKey))==UiText.language,menu.items.first?.title==UiText.get("nav.device_center") else { throw MacTab5LocalError.invalid("Isolated UI switch/persistence/menu failed") }
        print("{\"result\":\"DESKTOP_UI_ISOLATED_HOST_OK\",\"language\":\"\(UiText.language)\",\"servicesStarted\":false,\"credentialAccess\":false,\"normalResidentAcceptance\":false}")
    }
}
