import AppKit

/// Actual service windows with isolated stores and explicit offline dependencies.
/// No login, credential access, notifications, download, installation or device I/O.
@MainActor final class MacUiServicesValidation {
    private final class Counters { var discarded = 0, actions = 0 }
    private let counters: Counters
    private let defaults: UserDefaults, suite: String, root: URL, output: URL
    private let controllers: [NSWindowController], windows: [NSWindow], contents: [NSView]
    private let notifications: MacNotificationWindow, runtime: MacRuntimeWindow
    private let updates: MacUpdateWindow
    private let fingerprints: [String], preferences: NSDictionary, files: [String:Data]
    private let backupChoice: NSButton, notificationChoice: NSButton, notificationState: NSControl.StateValue, updateTable: MacSettingsTable, updateRow: Int
    private static func descendants(_ view:NSView) -> [NSView] { [view]+view.subviews.flatMap(descendants) }
    private static func files(_ root:URL) throws -> [String:Data] {
        var result: [String:Data] = [:]
        if let all=FileManager.default.enumerator(at:root,includingPropertiesForKeys:[.isRegularFileKey]) {
            for case let file as URL in all { if try file.resourceValues(forKeys:[.isRegularFileKey]).isRegularFile == true { result[file.path]=try Data(contentsOf:file) } }
        }
        return result
    }
    init(root:URL, output:URL, service:MacTab5Service, registry:MacDeviceRegistry) throws {
        let profileRoot=root.appendingPathComponent("services"); self.root=profileRoot;self.output=output
        try FileManager.default.createDirectory(at:profileRoot,withIntermediateDirectories:true)
        let suiteName="AI-bot-service-ui-"+UUID().uuidString; suite=suiteName
        let defaults=UserDefaults(suiteName:suiteName)!;self.defaults=defaults
        var ready=false
        defer { if !ready { defaults.removePersistentDomain(forName:suiteName) } }
        let counters=Counters();self.counters=counters
        let store=MacDataStore(defaults:defaults)
        let accountService=MacDomesticQuotaService(store:store,defaults:defaults,
            readMiMoCredential:{ _ in throw MacTab5Error.unavailable },saveMiMoCredential:{ _,_ in throw MacTab5Error.unavailable })
        let account=MacDomesticQuotaWindow(service:accountService,store:store,defaults:defaults,loadPages:false)
        account.selectProvider("baidu",userAction:false);account.selectContentMode("package")
        let notifications=MacNotificationWindow(service:MacNotifications(directory:profileRoot),confirmDiscard:{ counters.discarded += 1;return true })
        let runtime=MacRuntimeWindow(file:.init("runtime-health.json",directory:profileRoot,initial:{ .init() },validate:{ try $0.validate() }),capture:{ "raw diagnostic {0}{1}" },reload:{ counters.actions += 1 },deviceCapture:{ "raw device diagnostic {0}" },confirmDiscard:{ counters.discarded += 1;return true })
        let backup=MacConfigurationWindow(didRestore:{ counters.actions += 1 })
        let settings=["display_mode":"auto","display_cycle_enabled":"1","display_cycle_interval_seconds":"15","display_cycle_pages":"codex,weather","screensaver_timeout_minutes":"10","weather_animation":"robot","stock_symbols":"usAAPL"]
        let before=MacConfigurationArchive(settings:settings,birthdays:[.init(name:"原始姓名 Draft {0}",month:1,day:2,lunar:false,leap:false,remind:3)])
        let after=MacConfigurationArchive(settings:settings,birthdays:[.init(name:"备份姓名 Backup {1}",month:2,day:3,lunar:true,leap:false,remind:1)])
        try backup.showBackup(after,current:before)
        let updates=MacUpdateWindow(tab5:service,registry:registry,defaults:defaults,upgradeTools:{ counters.actions += 1 },espTools:{ _,_,_,_ in counters.actions += 1 },installDesktop:{ _,_ in counters.actions += 1 },catalogPage:{ _ in Data("[]".utf8) },downloadPackage:{ _,_ in counters.actions += 1;throw MacTab5Error.unavailable })
        self.notifications=notifications;self.runtime=runtime;self.updates=updates
        let controllers: [NSWindowController]=[account,notifications,runtime,backup,updates];self.controllers=controllers
        let windows=try controllers.map { guard let window=$0.window else { throw MacTab5Error.unavailable };return window }
        self.windows=windows
        defer { if !ready { windows.forEach { $0.close() } } }
        let contents=try windows.map { guard let content=$0.contentView else { throw MacTab5Error.unavailable };return content }
        self.contents=contents
        for window in windows { window.appearance=NSAppearance(named:.aqua);window.setFrameOrigin(NSPoint(x:-20000,y:-20000));window.orderFront(nil) }
        if let tabs=Self.descendants(contents[2]).compactMap({ $0 as? MacBridgeSettingsTabs }).first { tabs.select(1) }
        contents.forEach { $0.layoutSubtreeIfNeeded() }
        for field in Self.descendants(contents[0]).compactMap({ $0 as? NSTextField }).filter({ ["account-api-key","account-secret","account-package"].contains($0.identifier?.rawValue ?? "") }) { field.stringValue="草稿 Draft {0}{1}" }
        func missing(_ name:String) -> Error {
            // Retain a synthetic-only render and identifiers if an AppKit subtree changes.
            for (index,content) in contents.enumerated() { try? MacTab5UIValidation.render(content,to:output.appendingPathComponent("missing-service-\(index).png")) }
            let inventory=contents.enumerated().map { index,view in "\(index):"+Self.descendants(view).compactMap { $0.identifier?.rawValue }.joined(separator:",") }.joined(separator:";")
            return MacTab5LocalError.invalid("Actual service editor control missing: "+name+"; "+inventory)
        }
        guard let option=Self.descendants(contents[1]).compactMap({ $0 as? NSButton }).first(where:{ $0.identifier?.rawValue == "notice.completion" }) else { throw missing("notification completion") }
        guard let number=Self.descendants(contents[2]).compactMap({ $0 as? NSTextField }).first(where:{ $0.identifier?.rawValue == "runtime-setting-0" }) else { throw missing("runtime interval") }
        guard let choice=Self.descendants(contents[3]).compactMap({ $0 as? NSButton }).first(where:{ $0.identifier?.rawValue == "backup-field-display_mode" }) else { throw missing("backup display mode") }
        guard let table=Self.descendants(contents[4]).compactMap({ $0 as? MacSettingsTable }).first else { throw missing("update table") }
        option.state=option.state == .on ? .off:.on;number.stringValue="45";choice.state = .on
        notificationChoice=option;notificationState=option.state
        backupChoice=choice;updateTable=table;table.select(1);updateRow=table.selectedRow
        fingerprints=contents.map(MacSettingsDraft.editableValues)
        preferences=NSDictionary(dictionary:defaults.persistentDomain(forName:suiteName) ?? [:]);files=try Self.files(profileRoot)
        try check()
        ready=true
    }
    func check() throws {
        guard controllers.enumerated().allSatisfy({ $0.element.window === windows[$0.offset] && windows[$0.offset].contentView === contents[$0.offset] }),
              contents.map(MacSettingsDraft.editableValues)==fingerprints,
              notifications.hasUnsavedChanges,runtime.hasUnsavedChanges,
              backupChoice.state == .on,notificationChoice.state == notificationState,updateTable.selectedRow == updateRow,
              NSDictionary(dictionary:defaults.persistentDomain(forName:suite) ?? [:]).isEqual(preferences),try Self.files(root)==files,counters.actions==0
        else {
            try? capture("failed-services")
            throw MacTab5LocalError.invalid("Locale changed actual service identity/draft/options/selection/storage or invoked an action; notificationDirty=\(notifications.hasUnsavedChanges),runtimeDirty=\(runtime.hasUnsavedChanges),updateRow=\(updateTable.selectedRow)/\(updateRow),actions=\(counters.actions)")
        }
    }
    func capture(_ prefix:String) throws {
        for (index,content) in contents.enumerated() {
            if let tabs=Self.descendants(content).compactMap({ $0 as? MacBridgeSettingsTabs }).first {
                let original=tabs.selectedIndex
                for page in tabs.pages.indices {
                    tabs.select(page);try MacTab5UIValidation.render(content,to:output.appendingPathComponent("\(prefix)-services-\(index)-\(page).png"))
                    if index==2 && page==0 {
                        for key in ["network","system"] {
                            let views=Self.descendants(content)
                            guard let heading=views.first(where:{ $0.identifier?.rawValue=="runtime-overview-heading-"+key }),let readout=views.first(where:{ $0.identifier?.rawValue=="runtime-overview-readout-"+key }) else { throw MacTab5LocalError.invalid("Runtime card labels missing") }
                            let titleRect=heading.convert(heading.bounds,to:content),valueRect=readout.convert(readout.bounds,to:content)
                            guard titleRect.height>0,valueRect.height>0,!titleRect.intersects(valueRect) else { throw MacTab5LocalError.invalid("Runtime card heading overlaps its readout after language switch") }
                        }
                    }
                }
                tabs.select(original)
            } else { try MacTab5UIValidation.render(content,to:output.appendingPathComponent("\(prefix)-services-\(index).png")) }
        }
    }
    func cancel() throws {
        try check();windows.forEach { $0.performClose(nil) }
        guard counters.discarded==2,windows.allSatisfy({ !$0.isVisible }),counters.actions==0,
              NSDictionary(dictionary:defaults.persistentDomain(forName:suite) ?? [:]).isEqual(preferences),try Self.files(root)==files
        else { throw MacTab5LocalError.invalid("Service cancel skipped guards, wrote storage or invoked an action") }
        print("DESKTOP_UI_SERVICES_OK accounts notifications backup runtime updates real_windows opaque_credentials stable_selection dirty_cancel_no_save offline_only")
    }
    func dispose() { windows.forEach { $0.close() };defaults.removePersistentDomain(forName:suite) }
}
