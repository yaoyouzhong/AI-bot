import AppKit

struct MacRuntimeOptions: Codable, Equatable {
    var enabled = true, network = true, expectProxy = false, throughput = false
    var interval = 30, slow = 2500, cpu = 90, memory = 92, sustained = 30
    func validate() throws {
        guard (15...300).contains(interval), (500...15000).contains(slow), (50...100).contains(cpu), (50...100).contains(memory), (10...300).contains(sustained) else { throw MacTab5LocalError.invalid("检测间隔、持续时间或告警阈值超出范围。") }
    }
}
enum MacRuntimePreferences {
    static let file = MacProfileFile<MacRuntimeOptions>("runtime-health.json",initial:{ .init() },validate:{ try $0.validate() })
    static var current: MacRuntimeOptions { (try? file.read()) ?? MacRuntimeOptions(enabled:false,network:false) }
}
final class MacRuntimeWindow: NSWindowController {
    private let capture: () -> String, readout = MacBridgeSettingsStyle.label(""), status = MacBridgeSettingsStyle.note("")
    private var timer: Timer?
    private var draftGuard: MacSettingsDraft?
    private var overview: MacRuntimeOverview?, detailWindow: MacInformationWindow?
    private var readingDevice = false
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    init(file: MacProfileFile<MacRuntimeOptions> = MacRuntimePreferences.file, capture: @escaping () -> String, reload: @escaping () -> Void,
         overviewCapture: @escaping () -> (SystemMetricsSnapshot?,[String:Any]?) = { (nil,nil) }, deviceCapture: @escaping () -> String = { "尚无设备诊断采样。" }, deviceImage: @escaping () -> NSImage? = { nil }, deviceImageCaption: @escaping () -> String = { UiText.get("runtime.cover_caption") }, deviceRefresh: @escaping (@escaping () -> Void) -> Void = { $0() }, confirmDiscard: (() -> Bool)? = nil) {
        self.capture = capture; super.init(window:MacBridgeSettingsStyle.window(UiText.text("runtime.title"),width:800,height:650))
        let overview = MacBridgeSettingsPage(), settings = MacBridgeSettingsPage()
        overview.heading(UiText.text("runtime.title"),subtitle:UiText.text("runtime.subtitle"))
        let cards = MacRuntimeOverview(capture:overviewCapture,details:{ [weak self] group in
            let titleKey = group == "system" ? "runtime.system_details" : group == "network" ? "runtime.network_details":"runtime.connection_details"
            let window = MacInformationWindow(UiText.get(titleKey),titleKey:titleKey,live:true,capture:{
                let (metrics,value) = overviewCapture(), keys = group == "system" ? ["cpu","memory","queue","disk"] : group == "network" ? ["vpn","pac"]:["codex","bridge"]
                var lines = ((value?["checks"] as? [[String:Any]]) ?? []).filter { keys.contains($0["key"] as? String ?? "") }.map { "\($0["label"] as? String ?? "") · \($0["summary"] as? String ?? "")\n\($0["detail"] as? String ?? "")\n\($0["advice"] as? String ?? "")" }
                if group == "system",let metrics { lines.append(String(format:"整机流量 · 上传 %.1f KB/s · 下载 %.1f KB/s",Double(metrics.uploadBytesPerSecond)/1024,Double(metrics.downloadBytesPerSecond)/1024)) }
                if group == "network" { lines.append(capture()) }
                return lines.isEmpty ? "等待检测。":lines.joined(separator:"\n\n")
            }); self?.detailWindow = window; window.open()
        }); self.overview = cards; overview.add(cards)
        settings.heading(UiText.text("runtime.settings"),subtitle:UiText.text("runtime.settings_subtitle"))
        var options: MacRuntimeOptions
        do { options = try file.read() } catch { options = .init(enabled:false,network:false); UiText.set(status,UiText.text("runtime.read_failed")) }
        func toggle(_ title: String, _ state: Bool) -> NSButton { let b = UiText.checkbox(title); b.state = state ? .on:.off; settings.add(b); return b }
        let enabled = toggle("runtime.enabled",options.enabled), network = toggle("runtime.network",options.network), proxy = toggle("runtime.proxy_mac",options.expectProxy), speed = toggle("runtime.speed_mac",options.throughput)
        let specs = [("runtime.interval_mac",options.interval),("runtime.slow_mac",options.slow),("runtime.cpu_mac",options.cpu),("runtime.memory_mac",options.memory),("runtime.sustained_mac",options.sustained)]
        let fields = specs.map { NSTextField(string:String($0.1)) }
        let grid = NSGridView(views:zip(specs,fields).map { [MacBridgeSettingsStyle.label(UiText.text($0.0.0)),$0.1] }); grid.rowSpacing = 12; grid.columnSpacing = 20; settings.add(grid)
        for (index,field) in fields.enumerated() { field.identifier = .init("runtime-setting-"+String(index));field.widthAnchor.constraint(equalToConstant:110).isActive = true }
        settings.add(MacBridgeSettingsStyle.note(UiText.text("runtime.speed_note_mac")))
        let device = MacBridgeSettingsPage(), deviceReadout = MacBridgeSettingsStyle.label(deviceCapture())
        device.heading(UiText.text("runtime.device"),subtitle:UiText.text("runtime.device_note"))
        let refresh = MacSettingsButton(UiText.text("runtime.read_device")) { [weak self] in
            guard let self, !self.readingDevice else { return }; self.readingDevice = true
            deviceRefresh { DispatchQueue.main.async { [weak self] in
                self?.readingDevice = false; deviceReadout.stringValue = deviceCapture(); if let self { UiText.set(self.status,UiText.text("runtime.read_done")) }
            } }
            deviceReadout.stringValue = deviceCapture(); UiText.set(self.status,UiText.text("runtime.reading"))
        }
        let artwork = NSImageView(); artwork.imageScaling = .scaleProportionallyUpOrDown
        artwork.heightAnchor.constraint(equalToConstant:150).isActive = true
        artwork.image = deviceImage()
        let caption = MacBridgeSettingsStyle.note(deviceImageCaption())
        UiText.bind(caption) { $0.stringValue=deviceImageCaption() }
        device.add(refresh); device.add(deviceReadout); device.add(caption); device.add(artwork)
        let tabs = MacBridgeSettingsTabs(keys:[("runtime.overview",overview),("runtime.settings",settings),("runtime.device_tab",device)])
        window?.contentView = MacBridgeSettingsShell(body:tabs,status:status,actions:[MacSettingsButton(key: "common.refresh", role: .utility) { [weak self] in self?.refresh() },MacSettingsButton(UiText.text("notice.save"), role: .primary) { [weak self] in
            guard let self else { return }; self.window?.makeFirstResponder(nil)
            let values = fields.compactMap { Int($0.stringValue) }
            guard values.count == fields.count else { UiText.set(self.status,UiText.text("runtime.integers")); return }
            let value = MacRuntimeOptions(enabled:enabled.state == .on,network:network.state == .on,expectProxy:proxy.state == .on,throughput:speed.state == .on,interval:values[0],slow:values[1],cpu:values[2],memory:values[3],sustained:values[4])
            do { try file.write(value); self.draftGuard?.markSaved(); reload(); UiText.set(self.status,UiText.text("runtime.saved")); self.refresh() } catch { UiText.raw(self.status,error.localizedDescription) }
        }, MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        draftGuard = MacSettingsDraft(window) { MacSettingsDraft.values([enabled,network,proxy,speed] + fields) }
        draftGuard?.confirmDiscard = confirmDiscard
        self.refresh(); timer = Timer.scheduledTimer(withTimeInterval:2,repeats:true) { [weak self] _ in if self?.window?.isVisible == true { self?.refresh(); deviceReadout.stringValue = deviceCapture(); artwork.image = deviceImage(); caption.stringValue = deviceImageCaption() } }
    }
    deinit { timer?.invalidate() }
    required init?(coder:NSCoder) { fatalError() }
    private func refresh() { overview?.refresh(); readout.stringValue = capture() }
    func open() { refresh(); MacSettingsControls.open(self) }
}
