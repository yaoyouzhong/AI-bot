import AppKit

enum MacDeviceStatusUiValidation {
    // The actual Device Center with explicit offline dependencies and isolated stores.
    @MainActor static func run(_ output:URL) throws {
        _=NSApplication.shared;NSApp.setActivationPolicy(.prohibited)
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        let suite="AI-bot-status-ui-"+UUID().uuidString,root=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let defaults=UserDefaults(suiteName:suite)!,previous=UiText.language
        defer { defaults.removePersistentDomain(forName:suite);try? FileManager.default.removeItem(at:root);UiText.apply(previous) }
        let store=MacTab5PrivateStore(root:root.appendingPathComponent("codex"),key:{ Data(repeating:1,count:32) })
        let claudeStore=MacTab5PrivateStore(root:root.appendingPathComponent("claude"),key:{ Data(repeating:2,count:32) })
        let codex=MacTab5Codex(store:store,enabled:{false},call:{_,_ in [:]})
        let computer=MacTab5Computer(defaults:defaults,backend:.init(read:{[:]},perform:{_,_,_ in false}))
        let voice=MacTab5Voice(enabled:{false},backend:.init(start:{_,_ in},feed:{_ in},finish:{},cancel:{}))
        var actions=0
        let unlock=MacHostUnlock(defaults:defaults,read:{nil},write:{_ in actions+=1},remove:{actions+=1},locked:{false},execute:{_,_,_,_ in actions+=1;return false},probe:{_,_ in actions+=1})
        let service=MacTab5Service(port:8765,host:{nil},gallery:.init(directory:root),computer:computer,codex:codex,voice:voice,birthdays:.init(directory:root),agenda:.init(directory:root),unlock:unlock,claudeReplies:MacClaudeReplyReader(root:root,enabled:{false}),load:{nil},save:{_ in actions+=1},claudeWorkspace:MacClaudeWorkspace(store:claudeStore,backend:.init(store:claudeStore),enabled:{false}))
        service.setLANReady(true);service.bleState("正在寻找已配对 TAB5")
        let registry=MacDeviceRegistry(directory:root);try registry.add("tab5")
        let name="用户设备 · 等待设备连接 {0}"
        if var device=registry.device("tab5") { device.name=name;try registry.update(device) }
        let center=MacTab5Window(service:service,usb:MacTab5USB(service:service),canBegin:{false},changeBluetooth:{_ in actions+=1},install:{actions+=1},bridgeAction:{_ in actions+=1},registry:registry,uiDefaults:defaults,readStartup:{false},writeStartup:{_ in actions+=1},presentationOnly:true)
        defer { center.close() }
        guard let window=center.window,let body=window.contentView else { throw MacTab5Error.unavailable }
        window.setFrameOrigin(NSPoint(x:-20000,y:-20000))
        var receipts:[[String:Any]]=[]
        for (index,language) in ["zh-CN","en","zh-CN"].enumerated() {
            UiText.apply(language);body.layoutSubtreeIfNeeded()
            let labels=descendants(body).compactMap { $0 as? NSTextField }
            let firmware=labels.first { $0.stringValue.contains(UiText.get("devices.firmware_suffix")) && $0.stringValue.contains(MacDeviceStatusText.firmware(nil)) }
            guard center.window === window,labels.contains(where:{$0.stringValue==name}),firmware != nil,
                  let wifi=labels.first(where:{$0.stringValue==MacDeviceStatusText.status("等待设备连接")}),
                  let ble=labels.first(where:{$0.stringValue==MacDeviceStatusText.status("正在寻找已配对 TAB5")}),
                  wifi.toolTip==wifi.stringValue,ble.toolTip==ble.stringValue,actions==0
            else { throw MacTab5LocalError.invalid("Device Center live status or opaque name mismatch") }
            let file="device-status-\(index)-\(language).png";try MacTab5UIValidation.render(body,to:output.appendingPathComponent(file))
            receipts.append(["language":language,"firmware":firmware!.stringValue,"wifi":wifi.stringValue,"bluetooth":ble.stringValue,"sameWindow":true,"actions":actions,"image":file])
        }
        try JSONSerialization.data(withJSONObject:receipts,options:[.prettyPrinted,.sortedKeys]).write(to:output.appendingPathComponent("device-status.json"))
        print("DEVICE_CENTER_STATUS_UI_OK macOS live firmware/Wi-Fi/Bluetooth labels, tooltips, opaque name, same window, zero actions")
    }
    private static func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
}
