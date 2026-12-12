import AppKit

/// Actual controllers with explicit offline discovery, isolated preferences and fake runners.
/// Does not open a system permission, VNC connection, device worker or installer.
@MainActor final class MacUiToolsValidation {
    private final class Counters { var actions=0,reads=0;var rawStages:[String]=[],stages:[MacFirmwareStage]=[] }
    private let counters:Counters, output:URL, suite:String, defaults:UserDefaults
    private let controllers:[NSWindowController], windows:[NSWindow], contents:[NSView], drafts:[String]
    private let before:[String:Any], initialReads:Int
    private let tools:MacTab5ToolsWindow, preview:MacTab5ScreenPreviewWindow
    private let mirror:MacMirrorWindow, statusItem:NSStatusItem
    private let image:NSImage, recovery:MacTab5DeliveryRecoveryAlert
    private let model=MacTab5ScreenPreview(clock:{ 1000 },epoch:{ 2000 })
    private let token:String, rawNote:String, service:MacTab5Service, rawFirmware:String
    private let snapshot:MacStatusSnapshot, snapshotBytes:Data
    private static let raw="原内容 Raw {0}{1} 🎵"
    private static func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
    private static func require(_ value:Bool,_ reason:String) throws { if !value { throw MacTab5LocalError.invalid("Tools UI: "+reason) } }
    private static func snapshotData(_ value:MacStatusSnapshot) throws -> Data { let encoder=JSONEncoder();encoder.outputFormatting=[.sortedKeys];return try encoder.encode(value) }
    init(root:URL,output:URL,service:MacTab5Service,usb:MacTab5USB) throws {
        self.output=output;self.service=service
        let c=Counters();counters=c
        let suite="AI-bot-tools-ui-"+UUID().uuidString;self.suite=suite
        guard let defaults=UserDefaults(suiteName:suite) else { throw MacTab5Error.unavailable };self.defaults=defaults
        tools=MacTab5ToolsWindow(service:service,usb:usb,canBegin:{ c.actions += 1;return false },install:{ c.actions += 1 },changeBluetooth:{ _ in c.actions += 1 },discover:{ c.reads += 1;return ["/dev/cu.fixture-{0}"] },watch:false,preferences:defaults,initialNetworks:[.init(ssid:"网络 Net {0}{1}",label:Self.raw,connected:true,selected:true)])
        let features=MacTab5FeaturesWindow(service:service,accessibilityTrusted:{ c.reads += 1;return false },permissionSummary:{ c.reads += 1;return Self.raw },preferences:defaults,watch:false)
        let install=MacTab5InstallWindow(begin:{ c.actions += 1;return false },suspend:{ c.actions += 1 },finish:{ _ in c.actions += 1 },discover:{ c.reads += 1;return ["/dev/cu.fixture-{0}"] })
        let flash=MacFirmwareFlashWindow(begin:{ c.actions += 1;return false },suspend:{ c.actions += 1 },finish:{ _ in c.actions += 1 },discover:{ c.reads += 1;return ["/dev/cu.fixture-{0}"] },watchDevices:false)
        let unlock=MacUnlockConnectionWindow()
        preview=MacTab5ScreenPreviewWindow(service:service,name:Self.raw,valid:{ c.actions += 1;return false })
        var pixels=Data();for i in 0..<32*16 { let value:UInt16=i % 2 == 0 ? 0xf800:0x07e0;pixels.append(UInt8(value&255));pixels.append(UInt8(value>>8)) }
        preview.presentSnapshot(.init(frame:.init(width:32,height:16,pixels:pixels,received:1234),notice:.init(code:"live",arguments:[32,16,"USB",0]),stale:false))
        guard let previewContent=preview.window?.contentView,let image=Self.descendants(previewContent).compactMap({ $0 as? NSImageView }).first?.image else { throw MacTab5Error.unavailable };self.image=image
        var snap=MacStatusSnapshot(version:1,time:"12:34:56",epochUtc:2000,utcOffsetSeconds:0,capturedAt:Date(timeIntervalSince1970:2000),codex:.init(state:"working",ageSeconds:2),claude:.init(state:"idle",ageSeconds:4),musicPlaying:false,weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil)
        // This fixture tests the outer controls, not the device renderer. An
        // explicit inert page avoids both ambient display preferences and the
        // pet branch's daily asset cache; resources are explicitly empty below.
        snap.displayPolicy = .init(selectedMode:"system",cycleEnabled:false,intervalSeconds:15,pages:["system"],cycleStartedAt:2000)
        let fixed=snap
        snapshot=snap;snapshotBytes=try Self.snapshotData(snap)
        let item=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength);item.isVisible=false;statusItem=item
        guard let anchor=item.button else { throw MacTab5Error.unavailable }
        mirror=MacMirrorWindow(anchor:anchor,capture:{ fixed },resources:{ [] },select:{ _ in c.actions += 1 },brightness:{ _ in c.actions += 1;return false })
        let mirrorWindow=NSWindowController(window:MacBridgeSettingsStyle.window(UiText.text("mirror.window"),width:mirror.validationContent.frame.width,height:424,minimumHeight:424));mirrorWindow.window?.contentView=mirror.validationContent
        let readout=MacInformationWindow(UiText.text("runtime.connection_details"),presentationCapture:{ c.reads += 1;return UiText.text("app.esp_snapshot",Self.raw,Self.raw,8765,Self.raw,Self.raw) },capture:{ c.actions += 1;return "unexpected raw capture" })
        controllers=[tools,features,install,flash,unlock,preview,mirrorWindow,readout]
        let windows=try controllers.map { guard let value=$0.window else { throw MacTab5Error.unavailable };return value };self.windows=windows
        let contents=try windows.map { guard let value=$0.contentView else { throw MacTab5Error.unavailable };return value };self.contents=contents
        for window in windows { window.appearance=NSAppearance(named:.aqua);window.setFrameOrigin(NSPoint(x:-20000,y:-20000));window.orderFront(nil) }
        for index in [0,4] { for field in Self.descendants(contents[index]).compactMap({ $0 as? NSTextField }).filter({ $0.isEditable }) { field.stringValue=Self.raw } }
        contents.forEach { $0.layoutSubtreeIfNeeded() }
        drafts=contents.map { MacSettingsDraft.editableValues(in:$0) }
        recovery=MacTab5DeliveryRecoveryAlert(items:[])
        token=model.start(nil);rawNote=model.snapshot(token).1;rawFirmware=service.firmwareControl.summary
        try Self.stageContract(root:root,counters:c)
        initialReads=c.reads;before=defaults.persistentDomain(forName:suite) ?? [:]
        try check()
    }
    private static func stageContract(root:URL,counters:Counters) throws {
        let directory=root.appendingPathComponent("tools-fake-flasher");var probes=0
        let flasher=MacFirmwareFlasher(run:{ args in
            try require(!args.contains("write_flash"),"Backup simulation attempted a write")
            if args.contains("flash_id") { probes += 1;if probes == 1 { throw MacESPFlashToolFailure(reason:.streamStopped) };return "Detected flash size: 256 KB" }
            if args.contains("read_flash"),let path=args.last { try require(URL(fileURLWithPath:path).standardizedFileURL.resolvingSymlinksInPath().path.hasPrefix(directory.standardizedFileURL.resolvingSymlinksInPath().path+"/"),"Fake runner escaped isolated directory");try Data(repeating:0,count:256*1024).write(to:URL(fileURLWithPath:path));return "raw tool output {0}" }
            throw MacTab5Error.unsupported
        },stage:{ counters.rawStages.append($0) },present:{ counters.stages.append($0) })
        _=try flasher.execute(port:"/dev/cu.fixture",firmware:nil,backupDirectory:directory)
        try require(counters.stages.map(\.code)==["device","retry_rate","backup"] && counters.rawStages==["正在检查设备…","正在以 230400 bps 重试：正在检查设备…","正在备份，请保持连接…"],"UI metadata changed legacy diagnostics or fake read sequence")
    }
    func check() throws {
        let currentImage=Self.descendants(contents[5]).compactMap { $0 as? NSImageView }.first?.image
        try Self.require(counters.actions==0 && counters.reads==initialReads,"Language performed an action, device scan, permission read or readout capture")
        try Self.require(controllers.enumerated().allSatisfy({ $0.element.window === windows[$0.offset] && $0.element.window?.contentView === contents[$0.offset] }) && contents.map({ MacSettingsDraft.editableValues(in:$0) })==drafts,"Language replaced a real window, draft, option or selection")
        let encoded=try Self.snapshotData(snapshot)
        try Self.require(currentImage === image && encoded==snapshotBytes,"Language changed preview pixels or encoded snapshot content")
        try Self.require(snapshot.displayPolicy?.selectedMode=="system" && snapshot.systemMetrics==nil,"Mirror fixture must supply an explicit inert display policy")
        guard let canvas=Self.descendants(contents[6]).compactMap({ $0 as? MacMirrorView }).first,
              let bitmap=canvas.bitmapImageRepForCachingDisplay(in:canvas.bounds) else { throw MacTab5Error.unavailable }
        canvas.cacheDisplay(in:canvas.bounds,to:bitmap)
        for y in stride(from:0,to:bitmap.pixelsHigh,by:16) { for x in stride(from:0,to:bitmap.pixelsWide,by:16) {
            guard let color=bitmap.colorAt(x:x,y:y)?.usingColorSpace(.deviceRGB) else { throw MacTab5Error.unavailable }
            try Self.require(color.redComponent+color.greenComponent+color.blueComponent<0.001 && color.alphaComponent>0.99,"Mirror fixture drew ambient content instead of its explicit blank canvas")
        } }
        guard let segments=Self.descendants(contents[6]).compactMap({ $0 as? NSSegmentedControl }).first else { throw MacTab5Error.unavailable }
        var segmentWidth:CGFloat=0
        for index in 0..<segments.segmentCount {
            let label=segments.label(forSegment:index) ?? ""
            let textWidth=ceil((label as NSString).size(withAttributes:[.font:segments.font ?? NSFont.systemFont(ofSize:NSFont.smallSystemFontSize)]).width)
            try Self.require(segments.width(forSegment:index)>=textWidth+20,"Mirror mode label is clipped: "+label)
            segmentWidth += segments.width(forSegment:index)
        }
        try Self.require(segments.bounds.width>=segmentWidth,"Mirror mode bar cannot contain all measured segments")
        try Self.require(model.snapshot(token).1==rawNote && service.firmwareControl.summary==rawFirmware && counters.rawStages.count==3,"Language changed raw diagnostics or model state")
        try Self.require(NSDictionary(dictionary:defaults.persistentDomain(forName:suite) ?? [:]).isEqual(to:before),"Language wrote feature preferences")
        try Self.require(recovery.alert.buttons[0].keyEquivalent=="\r" && recovery.alert.buttons[1].keyEquivalent.isEmpty && !recovery.alert.buttons[1].isEnabled,"Recovery safe defaults changed")
        let sample="complete;gallery,USB,8,8388608,8000,6000,3000,42,0"
        try Self.require(MacTab5Benchmark.format(sample,details:false).contains("图库") && MacTab5Benchmark.format(sample,details:false,ui:true).contains(UiText.get("tab5.benchmark.gallery")),"UI benchmark formatting changed raw diagnostics or missed the selected language")
    }
    func capture(_ prefix:String) throws {
        for (index,view) in contents.enumerated() { try MacTab5UIValidation.render(view,to:output.appendingPathComponent("\(prefix)-tools-\(index).png")) }
        for page in [MacTab5ToolsWindow.Page.usbPairing,.firmware,.benchmark] { tools.selectPage(page);if let content=tools.window?.contentView { content.layoutSubtreeIfNeeded();try MacTab5UIValidation.render(content,to:output.appendingPathComponent("\(prefix)-tools-connection-tab-\(page.rawValue).png")) } };tools.selectPage(.wifi)
        var reachable=0
        for index in [0,1,2,3,4,7] {
            let window=windows[index],original=windows[index].frame
            window.setFrame(NSRect(origin:original.origin,size:window.minSize),display:false)
            contents[index].layoutSubtreeIfNeeded()
            for page in Self.descendants(contents[index]).compactMap({ $0 as? MacBridgeSettingsPage }) { page.fitDocument() }
            let navigation=Self.descendants(contents[index]).compactMap { $0 as? NSButton }.filter { $0.identifier?.rawValue.hasPrefix("settings-tab-")==true }
            let cases:[NSButton?]=navigation.isEmpty ? [nil] : navigation.map { Optional($0) }
            for tab in cases {
                tab?.performClick(nil);contents[index].layoutSubtreeIfNeeded()
                for page in Self.descendants(contents[index]).compactMap({ $0 as? MacBridgeSettingsPage }) { page.fitDocument() }
                for button in Self.descendants(contents[index]).compactMap({ $0 as? NSButton }).filter({ !$0.isHiddenOrHasHiddenAncestor }) {
                    button.scrollToVisible(button.bounds);contents[index].layoutSubtreeIfNeeded()
                    let center=NSPoint(x:button.bounds.midX,y:button.bounds.midY)
                    try Self.require(button.visibleRect.contains(center),"Minimum window cannot reach button: "+button.title)
                    let needed=button is MacBridgeNavigationButton ? ceil((button.title as NSString).size(withAttributes:[.font:NSFont.systemFont(ofSize:13,weight:.semibold)]).width)+24 : button.intrinsicContentSize.width
                    try Self.require(button.bounds.width+2 >= needed,"Minimum window clips button: "+button.title)
                    reachable += 1
                }
            }
            navigation.first?.performClick(nil)
            try MacTab5UIValidation.render(contents[index],to:output.appendingPathComponent("\(prefix)-minimum-tools-\(index).png"))
            window.setFrame(original,display:false);contents[index].layoutSubtreeIfNeeded()
        }
        print("DESKTOP_UI_TOOLS_MINIMUM_OK language=\(prefix) native_minimum_windows=6 reachable_buttons=\(reachable) no_permission_actions not_physical_retina_evidence")
        recovery.alert.layout()
        for button in recovery.alert.buttons { try Self.require(button.bounds.width+2>=button.intrinsicContentSize.width,"Recovery alert clips a button: "+button.title) }
        if let view=recovery.alert.window.contentView { view.layoutSubtreeIfNeeded();try MacTab5UIValidation.render(view,to:output.appendingPathComponent("\(prefix)-tools-delivery-confirmation.png")) }
    }
    func complete() throws { try check();windows.forEach { $0.performClose(nil) };try Self.require(counters.actions==0,"Closing a fixture performed an external action");print("DESKTOP_UI_TOOLS_OK connection features install flash unlock_test mirror preview readout recovery actual_windows opaque_drafts_choices_content_pixels zero_actions_no_reread explicit_policy_blank_mirror raw_stage_benchmark_compatibility") }
    func dispose(){windows.forEach { $0.close() };NSStatusBar.system.removeStatusItem(statusItem);defaults.removePersistentDomain(forName:suite)}
}
