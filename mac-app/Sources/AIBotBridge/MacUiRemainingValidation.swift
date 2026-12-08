import AppKit

/// Real controllers, isolated stores and explicit offline dependencies. No AppDelegate,
/// credential reads, authorization request, download, installation or device command.
@MainActor final class MacUiRemainingValidation {
    private final class Counters { var actions=0, reads=0, diagnostics=0, discarded=0, permissionReads=0 }
    private let counters:Counters
    private let controllers:[NSWindowController], windows:[NSWindow], contents:[NSView]
    private let values:[String], output:URL
    private let computer:MacComputerWindow, unlock:MacUnlockSettingsWindow
    private let gallery:MacGalleryStage, galleryImage:NSImage
    private let initialReads:Int, initialDiagnostics:Int
    private let editorDefaults:UserDefaults, suite:String, before:[String:Any]
    private static func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
    init(root:URL,output:URL,service:MacTab5Service) throws {
        self.output=output;let counters=Counters();self.counters=counters
        let suite="AI-bot-remaining-ui-"+UUID().uuidString;self.suite=suite
        guard let defaults=UserDefaults(suiteName:suite) else { throw MacTab5Error.unavailable };editorDefaults=defaults
        computer=MacComputerWindow(service:service,music:{ counters.actions += 1 },defaults:defaults,loadLaunchers:{ counters.reads += 1;return [.init(id:UUID().uuidString,name:"原入口 Raw {0}",path:"/原路径/Raw {1}")] },saveLaunchers:{ _ in counters.actions += 1 },confirmDiscard:{ counters.discarded += 1;return true })
        unlock=MacUnlockSettingsWindow(service:service,initialPermissions:(false,false),diagnostics:{ counters.diagnostics += 1;return ("原诊断 Raw {0}{1}","原观测 Original {1}{0}") },confirmDiscard:{ counters.discarded += 1;return true })
        let permissions=MacPermissionSetupWindow(readState:{ _ in counters.permissionReads += 1;return .unavailable },request:{ _,_ in counters.actions += 1 })
        permissions.configurePresentation(mode:.upgrade)
        permissions.display(Dictionary(uniqueKeysWithValues:MacPermissionSetup.Step.allCases.enumerated().map { ($0.element,$0.offset % 2 == 0 ? MacPermissionSetup.State.allowed:.request) }),active:.microphone)
        let history=MacQuotaHistoryWindow(store:MacDataStore(defaults:defaults))
        let display=MacESPDisplayWindow(policy:.init(selectedMode:"auto",cycleEnabled:true,intervalSeconds:15,pages:["codex","weather"]),apply:{ _ in counters.actions += 1 },brightness:{ _ in counters.actions += 1;return false },read:{ done in counters.reads += 1;done(.success(DeviceInfo(device:"AI-bot",version:1,ip:"",usbActive:true,bridgeOnline:true,mode:"auto",brightness:50,uptimeMs:nil,usbStatusCount:nil,lanStatusCount:nil,deviceId:nil))) })
        let galleryStore=MacTab5Gallery(directory:root.appendingPathComponent("remaining-gallery"))
        let manager=MacGalleryManager(gallery:galleryStore,browse:{ counters.actions += 1 },catalogChanged:{ _ in counters.actions += 1 })
        let browser=MacGalleryBrowser(gallery:galleryStore)
        let pets=MacPetGalleryWindow(selectPage:{ _ in counters.actions += 1 })
        gallery=MacGalleryStage(fullscreen:false);galleryImage=NSImage(size:NSSize(width:1280,height:720))
        let raw="原文 Original {0}{1} 🎵"
        let work=MacTab5Artwork(id:"fixture",category:"painting",title:raw,author:raw,source:"fixture",license:"原许可 Raw {0}",frames:["first.jpg","second.jpg"],workId:nil,portraitFrames:[])
        gallery.update(.init(work:work,frame:1,image:galleryImage,hd:true,guide:["title":raw,"author":raw,"transcription":raw]))
        gallery.toggleReading()
        let viewer=NSWindowController(window:MacBridgeSettingsStyle.window(UiText.text("gallery.browser"),width:1020,height:720));viewer.window?.contentView=gallery
        controllers=[computer,unlock,permissions,history,display,manager,browser,pets,viewer]
        let windows=try controllers.map { guard let window=$0.window else { throw MacTab5Error.unavailable };return window };self.windows=windows
        let contents=try windows.map { guard let view=$0.contentView else { throw MacTab5Error.unavailable };return view };self.contents=contents
        for window in windows { window.appearance=NSAppearance(named:.aqua);window.setFrameOrigin(NSPoint(x:-20000,y:-20000));window.orderFront(nil) }
        for field in Self.descendants(contents[0]).compactMap({ $0 as? NSTextField }).filter({ $0.isEditable }) { field.stringValue=raw }
        for field in Self.descendants(contents[1]).compactMap({ $0 as? NSSecureTextField }) { field.stringValue="draft{0}{1}" }
        contents.forEach { $0.layoutSubtreeIfNeeded() };gallery.comparison.layoutSubtreeIfNeeded();gallery.comparison.canvas.zoom(to:2)
        Self.descendants(gallery.comparison.reader).compactMap { $0 as? NSButton }.first { $0.tag==2 }?.performClick(nil)
        let original=Self.descendants(gallery.comparison.reader).compactMap { $0 as? NSTextView }.last
        original?.setSelectedRange(NSRange(location:2,length:3))
        values=contents.map { MacSettingsDraft.editableValues(in:$0) }
        initialReads=counters.reads;initialDiagnostics=counters.diagnostics
        before=defaults.persistentDomain(forName:suite) ?? [:]
        try check()
    }
    func check() throws {
        let original=Self.descendants(gallery.comparison.reader).compactMap { $0 as? NSTextView }.last
        for field in Self.descendants(contents[0]).compactMap({ $0 as? NSTextField }).filter({ $0.identifier?.rawValue.hasPrefix("computer-path-")==true }) {
            let text=field.placeholderString ?? "", font=field.font ?? NSFont.systemFont(ofSize:13)
            guard field.bounds.width >= ceil((text as NSString).size(withAttributes:[.font:font]).width)+12 else { throw MacTab5LocalError.invalid("Computer path placeholder is clipped") }
        }
        let introduction=Self.descendants(gallery.comparison.reader).compactMap { $0 as? NSTextView }.first
        guard introduction?.string.contains(UiText.get("gallery.no_introduction"))==true,
              gallery.comparison.reader.selectedIndex==2,
              counters.actions==0,counters.permissionReads==0,counters.reads==initialReads,counters.diagnostics==initialDiagnostics,
              controllers.enumerated().allSatisfy({ $0.element.window === windows[$0.offset] && $0.element.window?.contentView === contents[$0.offset] }),
              contents.map({ MacSettingsDraft.editableValues(in:$0) })==values,
              gallery.comparison.canvas.image === galleryImage,gallery.comparison.canvas.zoom==2,gallery.comparison.reading,
              gallery.title.stringValue=="原文 Original {0}{1} 🎵",original?.string=="原文 Original {0}{1} 🎵",original?.selectedRange()==NSRange(location:2,length:3),
              NSDictionary(dictionary:editorDefaults.persistentDomain(forName:suite) ?? [:]).isEqual(to:before)
        else { throw MacTab5LocalError.invalid("Remaining UI locale changed real drafts/selection/image/zoom/storage or invoked an external action/reread") }
    }
    func capture(_ prefix:String) throws {
        for (index,view) in contents.enumerated() { try MacTab5UIValidation.render(view,to:output.appendingPathComponent("\(prefix)-remaining-\(index).png")) }
        let tabs=Self.descendants(gallery.comparison.reader).compactMap { $0 as? NSButton }
        tabs.first { $0.tag==0 }?.performClick(nil)
        try MacTab5UIValidation.render(gallery,to:output.appendingPathComponent("\(prefix)-remaining-reader-introduction.png"))
        tabs.first { $0.tag==2 }?.performClick(nil);try check()
    }
    func complete() throws {
        try check();computer.window?.performClose(nil);unlock.window?.performClose(nil)
        guard counters.discarded==2,computer.window?.isVisible==false,unlock.window?.isVisible==false,counters.actions==0 else { throw MacTab5LocalError.invalid("Remaining editor cancellation missed actual draft guards or invoked save") }
        print("DESKTOP_UI_REMAINING_OK quota permissions computer unlock display gallery pets actual_windows opaque_drafts original_selection zoom stable_options zero_actions_no_reread cancel_no_save")
    }
    func dispose(){windows.forEach { $0.close() };editorDefaults.removePersistentDomain(forName:suite)}
}
