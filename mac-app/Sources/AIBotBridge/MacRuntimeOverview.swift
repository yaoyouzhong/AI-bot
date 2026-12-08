import AppKit

final class MacRuntimeOverview: NSStackView {
    private let network = MacBridgeSettingsStyle.label(UiText.get("runtime.waiting")), system = MacBridgeSettingsStyle.label(UiText.text("runtime.sampling"))
    private let cpu = NSProgressIndicator(), memory = NSProgressIndicator(), notice = MacBridgeSettingsStyle.note("")
    private let capture: () -> (SystemMetricsSnapshot?,[String:Any]?), details: (String) -> Void
    init(capture:@escaping () -> (SystemMetricsSnapshot?,[String:Any]?), details:@escaping (String) -> Void) {
        self.capture = capture; self.details = details
        super.init(frame:.zero); orientation = .vertical; alignment = .leading; spacing = 16
        addArrangedSubview(notice); notice.widthAnchor.constraint(equalTo:widthAnchor).isActive = true
        let cards = NSStackView(); cards.spacing = 16; cards.distribution = .fillEqually; cards.alignment = .top
        for (title,readout,key) in [("runtime.network_status",network,"network"),("runtime.system_load",system,"system")] {
            let box = NSBox(); UiText.bind(box) { $0.title=UiText.get(title) }; box.contentViewMargins = NSSize(width:14,height:14)
            let body = NSStackView(); body.orientation = .vertical; body.alignment = .leading; body.spacing = 14
            body.addArrangedSubview(readout); readout.widthAnchor.constraint(equalTo:body.widthAnchor).isActive = true
            if key == "system" { for (label,bar) in [("runtime.cpu_label",cpu),("runtime.memory_label",memory)] { body.addArrangedSubview(MacBridgeSettingsStyle.note(UiText.text(label))); bar.isIndeterminate = false; bar.minValue = 0; bar.maxValue = 100; body.addArrangedSubview(bar); bar.widthAnchor.constraint(equalTo:body.widthAnchor).isActive = true } }
            body.addArrangedSubview(MacSettingsButton(UiText.text(key == "system" ? "runtime.system_details":"runtime.network_details")) { details(key) })
            box.contentView = body; cards.addArrangedSubview(box)
        }
        addArrangedSubview(cards); cards.widthAnchor.constraint(equalTo:widthAnchor).isActive = true
        addArrangedSubview(MacSettingsButton(UiText.text("runtime.connection_button")) { details("connection") }); UiText.bind(self,slot:"snapshot") { $0.refresh() }
    }
    required init?(coder:NSCoder) { fatalError() }
    func refresh() {
        let (metrics,value) = capture(), now = Date().timeIntervalSince1970
        let fresh = (value?["epochUtc"] as? NSNumber).map { (0..<10).contains(now - $0.doubleValue) } ?? false
        let checks = fresh ? value?["checks"] as? [[String:Any]] ?? []:[]
        func check(_ key:String) -> [String:Any]? { checks.first { $0["key"] as? String == key } }
        func summary(_ key:String) -> String { let state=check(key)?["state"] as? String ?? "unknown"; return UiText.get("runtime."+(["ok","warning","error","observing","disabled"].contains(state) ? state:"unknown")) }
        let latency = (check("vpn")?["latencyMs"] as? Double).map { String(format:"%.0f ms",$0) } ?? "— ms"
        network.stringValue = UiText.format("runtime.network_readout",summary("vpn"),latency,summary("pac"))
        let measured = fresh && metrics.map { (0..<10).contains(now - ($0.pressureObservedAt ?? $0.updatedAt).timeIntervalSince1970) } == true
        cpu.doubleValue = measured ? metrics!.cpuPercent:0; memory.doubleValue = measured ? metrics!.memoryPercent:0
        system.stringValue = measured ? UiText.format("runtime.system_readout",String(format:"%.0f%%",metrics!.cpuPercent),summary("cpu"),String(format:"%.0f%%",metrics!.memoryPercent),summary("memory"),summary("disk")) : UiText.get("runtime.sample_wait")
        notice.stringValue = !fresh ? (value == nil ? UiText.get("runtime.waiting"):UiText.get("runtime.stale")) : (value?["alerts"] as? [[String:Any]])?.first?["title"] as? String ?? UiText.get("runtime.updated_notice")
    }
}
