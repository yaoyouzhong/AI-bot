import AppKit

@MainActor final class MacUiSupportValidation {
    private final class Counters { var actions=0 }
    private let counters:Counters
    private let controllers:[NSWindowController], windows:[NSWindow], contents:[NSView]
    private let animation:NSPopUpButton, devices:MacSettingsTable, output:URL
    private static func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
    init(output:URL) throws {
        self.output=output;let counters=Counters();self.counters=counters
        let about=MacAboutWindow.make(version:"原版本 {0}{1}",system:"原系统 System {0}",open:{ _ in counters.actions += 1 })
        let appearance=MacAppearanceWindow(animation:"plant",selectAnimation:{ _ in counters.actions += 1 },importAnimation:{ _,_ in counters.actions += 1 },restore:{ _ in counters.actions += 1 },action:{ _ in counters.actions += 1 })
        let value=MacBridgeStatusView(devices:[
            .init(kind:"esp8266",name:"设备 Device {0}",enabled:false,state:"原始状态 {1}",transport:"USB",firmware:"原始版本 {0}",detail:"原始诊断 {0}{1}"),
            .init(kind:"tab5",name:"第二设备 {1}",enabled:false,state:"后端正文 {0}",transport:"Wi-Fi",firmware:"v0.raw",detail:"原始诊断 {1}")
        ],data:[["原始来源 {0}","原始诊断 {1}","12:34:56"]],listener:"原始监听说明 {0}")
        let status=MacBridgeStatusWindow(capture:{ value },reconnect:{ _,_ in counters.actions += 1 })
        let controllers:[NSWindowController]=[about,appearance,status];self.controllers=controllers
        let windows=try controllers.map { guard let window=$0.window else { throw MacTab5Error.unavailable };return window }
        self.windows=windows
        let contents=try windows.map { guard let content=$0.contentView else { throw MacTab5Error.unavailable };return content }
        self.contents=contents
        for window in windows { window.appearance=NSAppearance(named:.aqua);window.setFrameOrigin(NSPoint(x:-20000,y:-20000));window.orderFront(nil) }
        contents.forEach { $0.layoutSubtreeIfNeeded() }
        guard let animation=Self.descendants(contents[1]).compactMap({ $0 as? NSPopUpButton }).first(where:{ $0.identifier?.rawValue=="appearance-animation" }),
              let devices=Self.descendants(contents[2]).compactMap({ $0 as? MacSettingsTable }).first else { throw MacTab5Error.unavailable }
        self.animation=animation;self.devices=devices;devices.select(1);try check()
    }
    func check() throws {
        guard counters.actions==0,animation.indexOfSelectedItem==2,devices.selectedRow==1,
              devices.rows.first?.first=="设备 Device {0}",devices.rows.last?[1]=="后端正文 {0}",
              controllers.enumerated().allSatisfy({ $0.element.window === windows[$0.offset] && $0.element.window?.contentView === contents[$0.offset] }) else { throw MacTab5LocalError.invalid("Support UI switch changed identity/options/raw content/selection or invoked an action") }
    }
    func capture(_ prefix:String) throws {
        for (index,content) in contents.enumerated() { try MacTab5UIValidation.render(content,to:output.appendingPathComponent("\(prefix)-support-\(index).png")) }
    }
    func complete() throws { try check();windows.forEach { $0.close() };print("DESKTOP_UI_SUPPORT_OK about appearance service_status cached_snapshot raw_diagnostics stable_options no_actions") }
    func dispose() { windows.forEach { $0.close() } }
}
