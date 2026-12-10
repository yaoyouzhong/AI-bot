import AppKit
import UniformTypeIdentifiers

struct MacBridgeStatusView: Codable {
    struct Device: Codable { let kind:String, name:String, enabled:Bool, state:String, transport:String, firmware:String, detail:String }
    var devices:[Device], data:[[String]], listener:String
    var updatedAt = Date()
}
final class MacBridgeStatusWindow: NSWindowController {
    private let capture: () -> MacBridgeStatusView, reconnect: (String,@escaping (Result<Void,Error>) -> Void) -> Void
    private let devices = MacSettingsTable(keys:["service_status.device","service_status.state","service_status.transport","service_status.firmware"],minimumHeight:90), data = MacSettingsTable(keys:["service_status.source","service_status.state","service_status.last_update"])
    private let summary = MacBridgeSettingsStyle.note(""), detail = MacBridgeSettingsStyle.note(""), receipt = MacBridgeSettingsStyle.note("")
    private var current:MacBridgeStatusView?, timer:Timer?, busy = false
    private var reconnectButton:MacSettingsButton!
    init(capture:@escaping () -> MacBridgeStatusView, reconnect:@escaping (String,@escaping (Result<Void,Error>) -> Void) -> Void) {
        self.capture = capture; self.reconnect = reconnect
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("service_status.title"),width:760,height:660))
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("service_status.title")); page.add(summary)
        page.section(UiText.text("service_status.devices")); page.add(devices); devices.heightAnchor.constraint(equalToConstant:110).isActive = true
        page.section(UiText.text("service_status.data")); page.add(data); data.heightAnchor.constraint(equalToConstant:240).isActive = true; page.add(detail)
        reconnectButton = MacSettingsButton(UiText.text("service_status.reconnect")) { [weak self] in self?.restart() }
        window?.contentView = MacBridgeSettingsShell(body:page,status:receipt,actions:[reconnectButton,MacSettingsButton(UiText.text("service_status.export")) { [weak self] in self?.export() }])
        devices.selected = { [weak self] _ in self?.selection() }; refresh()
        UiText.bind(self,slot:"snapshot") { if let value=$0.current { $0.present(value) } }
        timer = Timer.scheduledTimer(withTimeInterval:2,repeats:true) { [weak self] _ in if self?.window?.isVisible == true { self?.refresh() } }
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { timer?.invalidate() }
    func open() { refresh(); MacSettingsControls.open(self) }
    func refresh() { present(capture()) }
    private func present(_ value:MacBridgeStatusView) {
        let kind = selected()?.kind
        current = value
        let handler = devices.selected; devices.selected = nil
        devices.updateLiveRows(value.devices.map { [$0.name,$0.state,$0.transport,$0.firmware] })
        let index = value.devices.firstIndex { $0.kind == kind } ?? (value.devices.isEmpty ? -1:0)
        if devices.selectedRow != index { devices.select(index) }
        devices.selected = handler
        data.updateLiveRows(value.data)
        let text = UiText.format("service_status.summary",value.devices.filter(\.enabled).count,value.devices.count)+(value.listener.isEmpty ? "":" · "+value.listener)+"\n"+UiText.format("service_status.updated",DateFormatter.localizedString(from:value.updatedAt,dateStyle:.none,timeStyle:.medium))
        if summary.stringValue != text { summary.stringValue = text }
        selection()
    }
    private func selected() -> MacBridgeStatusView.Device? { guard let current,current.devices.indices.contains(devices.selectedRow) else { return nil }; return current.devices[devices.selectedRow] }
    private func selection() {
        if let row=selected() {
            if detail.stringValue != row.detail { UiText.raw(detail,row.detail) }
        } else if detail.stringValue != UiText.get("service_status.no_devices") { UiText.set(detail,UiText.text("service_status.no_devices")) }
        let enabled = !busy && selected()?.enabled == true
        if reconnectButton?.isEnabled != enabled { reconnectButton?.isEnabled = enabled }
    }
    private func restart() {
        guard !busy,let row = selected(),row.enabled else { return }; busy = true; selection(); UiText.set(receipt,UiText.text("service_status.restarting"))
        reconnect(row.kind) { [weak self] result in DispatchQueue.main.async { guard let self else { return }; self.busy = false
            switch result { case .success: UiText.set(self.receipt,UiText.text("service_status.restarted")); case .failure(let error): UiText.raw(self.receipt,error.localizedDescription) }; self.refresh()
        } }
    }
    private func export() {
        let panel = NSSavePanel(); panel.allowedContentTypes = [.zip]; panel.nameFieldStringValue = "AI-bot-diagnostics-" + ISO8601DateFormatter().string(from:Date()).replacingOccurrences(of:":",with:"-") + ".zip"
        guard panel.runModal() == .OK,let target = panel.url else { return }
        do {
            let root = FileManager.default.temporaryDirectory.appendingPathComponent("AI-bot-diagnostics-"+UUID().uuidString)
            try FileManager.default.createDirectory(at:root,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700]); defer { try? FileManager.default.removeItem(at:root) }
            let encoder = JSONEncoder(); encoder.dateEncodingStrategy = .iso8601; encoder.outputFormatting = [.prettyPrinted,.sortedKeys]
            try encoder.encode(capture()).write(to:root.appendingPathComponent("status.json"))
            let text = "AI-bot macOS diagnostics\nBridge: \(Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "development")\nOS: \(ProcessInfo.processInfo.operatingSystemVersionString)\nOnly displayed connection/data statuses are included. No credentials, task content, raw logs or pairing records.\n"
            try Data(text.utf8).write(to:root.appendingPathComponent("README.txt"))
            let zip = root.appendingPathComponent("diagnostics.zip")
            _ = try MacTab5LocalProcess.run("/usr/bin/zip",["-q",zip.path,"status.json","README.txt"],directory:root)
            try Data(contentsOf:zip).write(to:target,options:.atomic); UiText.set(receipt,UiText.text("service_status.exported"))
        } catch { UiText.set(receipt,UiText.text("service_status.export_failed",error.localizedDescription)) }
    }
}
