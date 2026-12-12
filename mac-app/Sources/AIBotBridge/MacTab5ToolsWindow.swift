import AppKit
import UniformTypeIdentifiers

/// One controller preserves Wi-Fi drafts when switching between connection and upgrade.
final class MacTab5ToolsWindow: NSWindowController, NSWindowDelegate {
    enum Page: Int { case wifi, usbPairing, firmware, benchmark }
    private let service: MacTab5Service, usb: MacTab5USB
    private let canBegin: () -> Bool, install: () -> Void
    private let changeBluetooth: (Bool) -> Void
    private let discover: () -> [String]
    private let preferences:UserDefaults
    private let status = MacBridgeSettingsStyle.note(""), result = MacBridgeSettingsStyle.note("")
    private let connection = MacBridgeSettingsStyle.note(""), notes = MacBridgeSettingsStyle.label("")
    private var actions: [NSButton] = [], timer: Timer?
    private var pages: [MacBridgeSettingsPage] = []
    private var tabs: MacBridgeSettingsTabs!
    private let saved = MacSettingsTable(keys:["tab5.wifi.ssid","tab5.wifi.label","tab5.wifi.state"],minimumHeight:120), ssid = NSTextField(), label = NSTextField(), password = NSSecureTextField(), ports = NSPopUpButton()
    private var networks: [MacSavedWiFi] = []
    private let benchmarkMode = MacSettingsControls.popup(keys:["tab5.benchmark.gallery","tab5.benchmark.transport"])
    private let benchmarkResult = MacBridgeSettingsStyle.label(UiText.text("tab5.tools.benchmark_prompt")), benchmarkHint = MacBridgeSettingsStyle.note("")
    private var benchmarkNotice:UiText.Value?
    private var stopButton: NSButton!, benchmarkTask: Task<Void,Never>?, benchmarkValue = "尚未测速", expanded = false
    private(set) var busy = false
    init(service:MacTab5Service,usb:MacTab5USB,canBegin:@escaping ()->Bool = { true },install:@escaping ()->Void = {},changeBluetooth:@escaping (Bool)->Void = { _ in }, discover:@escaping ()->[String] = MacTab5USB.ports, watch:Bool = true, preferences:UserDefaults = .standard, initialNetworks:[MacSavedWiFi]? = nil) {
        self.service = service; self.usb = usb; self.canBegin = canBegin; self.install = install; self.changeBluetooth = changeBluetooth;self.discover=discover;self.preferences=preferences
        let window = MacBridgeSettingsStyle.window(UiText.text("tab5.connection.title"),width:640,height:650,minimumHeight:520)
        super.init(window:window); window.delegate = self
        pages = (0..<4).map { _ in MacBridgeSettingsPage() }
        tabs = MacBridgeSettingsTabs(keys:Array(zip(["tab5.connection.wifi","tab5.connection.usb","tab5.connection.upgrade","tab5.connection.benchmark"],pages)),naturalWidths:true)
        window.minSize.width=max(window.minSize.width,tabs.minimumNavigationWidth)
        let body = NSView(); connection.translatesAutoresizingMaskIntoConstraints = false; tabs.translatesAutoresizingMaskIntoConstraints = false; body.addSubview(connection); body.addSubview(tabs)
        NSLayoutConstraint.activate([connection.leadingAnchor.constraint(equalTo:body.leadingAnchor,constant:24),connection.trailingAnchor.constraint(equalTo:body.trailingAnchor,constant:-24),connection.topAnchor.constraint(equalTo:body.topAnchor,constant:20),tabs.leadingAnchor.constraint(equalTo:body.leadingAnchor),tabs.trailingAnchor.constraint(equalTo:body.trailingAnchor),tabs.topAnchor.constraint(equalTo:connection.bottomAnchor,constant:12),tabs.bottomAnchor.constraint(equalTo:body.bottomAnchor)])
        window.contentView = MacBridgeSettingsShell(body:body,status:result)
        let wifi = pages[0], pairing = pages[1], firmware = pages[2], benchmark = pages[3]
        wifi.section(UiText.text("tab5.wifi.saved")); wifi.add(saved); saved.heightAnchor.constraint(equalToConstant:120).isActive = true
        wifi.add(row([("tab5.wifi.refresh",#selector(refreshNetworks)),("tab5.wifi.add",#selector(addNetwork)),("tab5.wifi.forget",#selector(forgetNetwork))]))
        let fields = NSGridView(views:[[MacBridgeSettingsStyle.label(UiText.text("tab5.wifi.ssid")),ssid],[MacBridgeSettingsStyle.label(UiText.text("tab5.wifi.label")),label],[MacBridgeSettingsStyle.label(UiText.text("tab5.wifi.password")),password]])
        fields.columnSpacing = 12; fields.rowSpacing = 12; UiText.placeholder(ssid,"tab5.wifi.network"); UiText.placeholder(label,"tab5.wifi.optional"); UiText.placeholder(password,"tab5.wifi.password_hint")
        wifi.add(fields); wifi.add(row([("tab5.wifi.save_connect",#selector(saveNetwork)),("tab5.wifi.save_label",#selector(saveLabel))]))
        saved.selected = { [weak self] i in guard let self, self.networks.indices.contains(i) else { return }; let network = self.networks[i]; self.ssid.stringValue = network.ssid; self.ssid.isEditable = false; self.label.stringValue = network.label; self.password.stringValue = "" }
        pairing.section(UiText.text("tab5.connection.usb")); pairing.add(ports); pairing.add(row([("tab5.connection.refresh_ports",#selector(refreshPorts)),("tab5.connection.pair",#selector(pair))]))
        pairing.add(MacBridgeSettingsStyle.note(UiText.text("tab5.tools.pair_hint"))); pairing.add(button("tab5.tools.first_install",#selector(firstInstall)))
        pairing.section(UiText.text("tab5.tools.bluetooth"))
        let bluetooth = UiText.checkbox("tab5.tools.bluetooth_enable",target:self,action:#selector(toggleBluetooth(_:))); bluetooth.state = preferences.bool(forKey:MacTab5BLE.enabledKey) ? .on:.off; pairing.add(bluetooth)
        firmware.section(UiText.text("tab5.connection.upgrade")); firmware.add(status)
        firmware.add(row([("tab5.upgrade.start",#selector(startUpgrade)),("tab5.upgrade.pick",#selector(selectFirmware)),("tab5.tools.clear_firmware",#selector(clearFirmware))]))
        firmware.add(button("tab5.upgrade.verify",#selector(verifyBoot))); firmware.section(UiText.text("tab5.tools.notes")); firmware.add(notes)
        benchmark.add(benchmarkMode); benchmarkMode.target = self; benchmarkMode.action = #selector(updateBenchmarkHint)
        stopButton = UiText.button("tab5.benchmark.stop",target:self,action:#selector(stopBenchmark)); stopButton.isEnabled = false
        benchmark.add(MacBridgeSettingsStyle.row([button("tab5.benchmark.start",#selector(startBenchmark)),stopButton])); benchmark.add(benchmarkHint)
        benchmark.add(MacSettingsButton(UiText.text("tab5.tools.benchmark_details")) { [weak self] in guard let self else { return }; self.expanded.toggle(); self.renderBenchmark() }); benchmark.add(benchmarkResult)
        UiText.bind(benchmarkResult,slot:"benchmark-display") { [weak self] _ in self?.renderBenchmark() }
        UiText.bind(saved,slot:"network-status") { [weak self] _ in self?.presentNetworks() }
        if let initialNetworks { networks=initialNetworks;presentNetworks() }
        refreshPorts(); updateBenchmarkHint(); selectPage(.wifi)
        if watch { timer = Timer.scheduledTimer(withTimeInterval:1,repeats:true) { [weak self] _ in self?.refresh() } }
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { timer?.invalidate(); benchmarkTask?.cancel() }
    func selectPage(_ page: Page) {
        let upgrade = page == .firmware
        for i in pages.indices { tabs.setNavigationVisible((i == Page.firmware.rawValue) == upgrade, at:i) }
        if let window {
            let title = upgrade ? "tab5.connection.upgrade" : "tab5.connection.title"
            UiText.bind(window) { $0.title = "AI-bot · " + UiText.get(title) }
        }
        tabs.select(page.rawValue); refresh()
    }
    func open(page:Page? = nil) {
        if let page { selectPage(page) }
        else if tabs.selectedIndex == Page.firmware.rawValue { selectPage(.wifi) }
        else { refresh() }
        MacSettingsControls.open(self)
        if page != .firmware, service.usbActive, !busy { refreshNetworks() }
    }
    func windowShouldClose(_ sender:NSWindow) -> Bool { if busy || service.firmwareControl.busy { UiText.set(result,UiText.text("tab5.tools.close_busy")); return false }; return true }
    private func button(_ key:String,_ action:Selector) -> NSButton { let b = UiText.button(key,target:self,action:action); actions.append(b); return b }
    private func row(_ items:[(String,Selector)]) -> NSView { MacBridgeSettingsStyle.row(items.map { button($0.0,$0.1) }) }
    private func refresh() {
        let value = service.connectionStatus
        UiText.set(connection,service.connectionPresentation)
        connection.toolTip = service.connectionSummary; UiText.set(status,service.firmwareControl.summaryPresentation)
        if let button=actions.first(where:{ $0.action == #selector(startUpgrade) }) { UiText.set(button,UiText.text(service.firmwareControl.selected?.version == value.firmware ? "tab5.upgrade.reinstall" : "tab5.upgrade.start")) }
        let canChangeFirmware = !busy && !service.firmwareControl.automaticVerificationPending
        for action in [#selector(startUpgrade), #selector(selectFirmware), #selector(clearFirmware), #selector(verifyBoot)] {
            actions.first { $0.action == action }?.isEnabled = canChangeFirmware
        }
        if let image = service.firmwareControl.selected { UiText.set(notes,UiText.text("tab5.tools.notes_body",image.version,image.bytes.count,image.sha256,image.notes)) } else { UiText.set(notes,UiText.text("tab5.tools.notes_placeholder")) }
        window?.contentView?.layoutSubtreeIfNeeded(); pages.forEach { $0.fitDocument() }
    }
    private func begin(_ message:UiText.Value) -> Bool {
        guard !busy, canBegin(), !service.configurationBusy else { UiText.set(result,UiText.text("tab5.tools.busy")); return false }
        busy = true; actions.forEach { $0.isEnabled = false }; saved.table.isEnabled = false; UiText.set(result,message); return true
    }
    private func finish(_ outcome:Result<Void,Error>,_ message:UiText.Value?) {
        busy = false; actions.forEach { $0.isEnabled = true }; saved.table.isEnabled = true
        switch outcome { case .success: if let message { UiText.set(result,message) } else { UiText.raw(result,"") }; case .failure(let error): UiText.raw(result,error.localizedDescription) }; refresh()
    }
    @objc private func refreshPorts() { let old = ports.titleOfSelectedItem; ports.removeAllItems(); ports.addItems(withTitles:discover()); if let old, ports.itemTitles.contains(old) { ports.selectItem(withTitle:old) } }
    @objc private func refreshNetworks() {
        guard begin(UiText.text("tab5.tools.reading_wifi")) else { return }; let selected = ssid.stringValue
        usb.readWiFi { [weak self] outcome in DispatchQueue.main.async { guard let self else { return }
            switch outcome {
            case .success(let rows): self.networks = rows; self.presentNetworks(); if let i = rows.firstIndex(where:{$0.ssid == selected}) { self.saved.select(i) }; self.finish(.success(()),UiText.text(rows.isEmpty ? "tab5.wifi.empty":"tab5.tools.read_wifi"))
            case .failure(let error): self.finish(.failure(error),nil)
            }
        } }
    }
    private func presentNetworks() { saved.translatedRows(networks.map { [$0.ssid,$0.label,$0.connected ? UiText.get("tab5.wifi.connected"):$0.selected ? UiText.get("tab5.wifi.selected"):""] }) }
    @objc private func addNetwork() { guard !busy else { return }; saved.select(-1); ssid.isEditable = true; ssid.stringValue = ""; label.stringValue = ""; password.stringValue = ""; window?.makeFirstResponder(ssid) }
    @objc private func saveNetwork() {
        if password.stringValue.isEmpty { let alert = NSAlert(); alert.messageText = UiText.get("tab5.tools.empty_password"); alert.informativeText = UiText.get("tab5.tools.label_only"); alert.addButton(withTitle:UiText.get("tab5.wifi.save_connect")); alert.addButton(withTitle:UiText.get("tab5.tools.cancel")); guard alert.runModal() == .alertFirstButtonReturn else { return } }
        guard begin(UiText.text("tab5.tools.connecting")) else { return }; let secret = password.stringValue; password.stringValue = ""
        usb.configureWiFi(ssid:ssid.stringValue,password:secret,label:label.stringValue) { [weak self] outcome in DispatchQueue.main.async { self?.finish(outcome,UiText.text("tab5.wifi.connecting")); if case .success = outcome { self?.refreshNetworks() } } }
    }
    @objc private func saveLabel() { guard begin(UiText.text("tab5.tools.saving_label")) else { return }; usb.labelWiFi(ssid:ssid.stringValue,label:label.stringValue) { [weak self] outcome in DispatchQueue.main.async { self?.finish(outcome,UiText.text("tab5.wifi.label_saved")); if case .success = outcome { self?.refreshNetworks() } } } }
    @objc private func forgetNetwork() {
        guard networks.indices.contains(saved.selectedRow), !busy else { return }; let network = networks[saved.selectedRow]
        let alert = NSAlert(); alert.messageText = UiText.text("tab5.wifi.delete_body",network.ssid,"").text; alert.informativeText = network.connected ? UiText.get("tab5.tools.active_network"):UiText.get("tab5.tools.forget_info"); alert.addButton(withTitle:UiText.get("tab5.tools.delete")); alert.addButton(withTitle:UiText.get("tab5.tools.cancel")); guard alert.runModal() == .alertFirstButtonReturn, begin(UiText.text("tab5.tools.deleting")) else { return }
        usb.forgetWiFi(ssid:network.ssid) { [weak self] outcome in DispatchQueue.main.async { self?.finish(outcome,UiText.text("tab5.wifi.deleted")); if case .success = outcome { self?.addNetwork(); self?.refreshNetworks() } } }
    }
    @objc private func pair() { guard let path = ports.titleOfSelectedItem else { UiText.set(result,UiText.text("tab5.connection.connect_usb")); return }; guard begin(UiText.text("tab5.tools.pairing")) else { return }; usb.pair(path:path) { [weak self] outcome in DispatchQueue.main.async { self?.finish(outcome,UiText.text("tab5.connection.paired")); if case .success = outcome { self?.refreshNetworks() } } } }
    @objc private func firstInstall() { guard !busy, canBegin() else { return }; install() }
    @objc private func toggleBluetooth(_ sender:NSButton) { guard !busy, canBegin() else { sender.state = sender.state == .on ? .off:.on; return }; preferences.set(sender.state == .on,forKey:MacTab5BLE.enabledKey); changeBluetooth(sender.state == .on) }
    @objc private func updateBenchmarkHint() { UiText.set(benchmarkHint,UiText.text(benchmarkMode.indexOfSelectedItem == 0 ? "tab5.tools.benchmark_gallery_hint":"tab5.tools.benchmark_transport_hint")) }
    private func renderBenchmark() { if let value=benchmarkNotice { UiText.set(benchmarkResult,value) } else { UiText.raw(benchmarkResult,MacTab5Benchmark.format(benchmarkValue,details:expanded,ui:true)) } }
    @objc private func stopBenchmark() { stopButton.isEnabled = false; benchmarkTask?.cancel() }
    private func benchmarkCommand(_ action:String) async throws -> [String:Any] { try await withCheckedThrowingContinuation { continuation in usb.benchmark(action) { continuation.resume(with:$0) } } }
    private func benchmarkStatus(_ action:String) async throws -> [String:Any] {
        var last: Error = MacTab5Error.timeout
        for attempt in 0..<4 {
            try Task.checkCancellation()
            do { return try await benchmarkCommand(action) } catch { last = error; if attempt < 3 { try await Task.sleep(nanoseconds:300_000_000) } }
        }
        throw last
    }
    @objc private func startBenchmark() {
        guard service.usbActive else { UiText.set(result,UiText.text("tab5.tools.connect_paired_usb")); return }
        guard begin(UiText.text("tab5.tools.benchmarking")) else { return }; let gallery = benchmarkMode.indexOfSelectedItem == 0
        benchmarkMode.isEnabled = false; stopButton.isEnabled = true
        benchmarkNotice=nil;benchmarkValue = MacTab5BenchmarkCommand.waiting; renderBenchmark()
        benchmarkTask = Task { @MainActor [weak self] in guard let self else { return }; var started = false, cancelled = false
            do {
                try self.service.beginBenchmark(gallery:gallery)
                if gallery { let reply = try await self.benchmarkCommand("gallery_status"); guard reply["gallerySpeed"] as? Bool == true else { throw MacTab5LocalError.invalid("图库写卡测速需要 TAB5 0.2.182-ui 或更新固件。") } }
                try Task.checkCancellation()
                var reply = try await self.benchmarkCommand(gallery ? "gallery_start":"start")
                started = true
                let deadline = Date().addingTimeInterval(gallery ? 240:960)
                while true {
                    guard let value = reply["result"] as? String, value.utf8.count <= 8192 else { throw MacTab5Error.invalidPacket }
                    self.benchmarkValue = value; self.renderBenchmark()
                    if !value.hasPrefix("running;") { break }
                    guard Date() < deadline else { throw MacTab5Error.timeout }
                    try await Task.sleep(nanoseconds:1_000_000_000)
                    reply = try await self.benchmarkStatus(gallery ? "gallery_status":"status")
                }
                UiText.set(self.result,UiText.text("tab5.tools.benchmark_finished"))
            } catch {
                cancelled = error is CancellationError
                if cancelled { UiText.set(self.result,UiText.text("tab5.tools.benchmark_stopping")) } else { UiText.raw(self.result,error.localizedDescription) }
                if !started {
                    self.benchmarkValue = cancelled ? "测速尚未开始。" : error.localizedDescription;self.benchmarkNotice=cancelled ? UiText.text("tab5.tools.benchmark_not_started") : nil
                    self.renderBenchmark()
                }
            }
            if started {
                do {
                    // Cleanup must keep running after the user's task is cancelled.
                    let final = try await Task { @MainActor in
                        try await MacTab5BenchmarkStop.run(gallery:gallery,request:{ try await self.benchmarkCommand($0) })
                    }.value
                    self.benchmarkValue = final; self.renderBenchmark()
                    if cancelled { UiText.set(self.result,UiText.text(final.hasPrefix("cancelled") ? "tab5.tools.benchmark_stopped":"tab5.tools.benchmark_ended")) }
                } catch { UiText.set(self.result,cancelled ? UiText.text("tab5.tools.stop_unconfirmed") : UiText.text("tab5.tools.stop_failure",self.result.stringValue,UiText.text("tab5.tools.stop_unconfirmed"))) }
            }
            self.service.endBenchmark(); self.busy = false; self.actions.forEach { $0.isEnabled = true }; self.saved.table.isEnabled = true; self.benchmarkMode.isEnabled = true; self.stopButton.isEnabled = false; self.benchmarkTask = nil
        }
    }
    private func pick(_ types: [UTType]) -> URL? {
        guard !busy, canBegin() else { UiText.set(result,UiText.text("tab5.tools.busy")); return nil }
        let panel = NSOpenPanel(); panel.allowedContentTypes = types; panel.allowsMultipleSelection = false
        return panel.runModal() == .OK ? panel.url : nil
    }
    private func work(_ operation: @escaping () throws -> UiText.Value) {
        guard !busy, canBegin() else { UiText.set(result,UiText.text("tab5.tools.busy")); return }
        busy = true; actions.forEach { $0.isEnabled = false }; UiText.set(result,UiText.text("tab5.connection.working"))
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let result = Result { try operation() }
            DispatchQueue.main.async {
                guard let self else { return }; self.busy = false; self.actions.forEach { $0.isEnabled = true }
                switch result { case .success(let text): UiText.set(self.result,text); case .failure(let error): UiText.raw(self.result,error.localizedDescription) }
                self.refresh()
            }
        }
    }
    @objc private func selectFirmware() {
        guard let url = pick([UTType(filenameExtension: "bin") ?? .data, .zip]) else { return }
        work { [service] in let image = try MacTab5FirmwareImage.load(url); try service.firmwareControl.select(image); return UiText.text("tab5.tools.firmware_ready") }
    }
    @objc private func clearFirmware() { work { [service] in try service.firmwareControl.select(nil); return UiText.text("tab5.tools.firmware_cleared") } }
    @objc private func startUpgrade() {
        guard !busy, canBegin(), let pair = service.currentPairing, let image = service.firmwareControl.selected else { UiText.set(result,UiText.text("tab5.tools.upgrade_first")); return }
        let reinstall = image.version == service.connectionStatus.firmware
        let alert = NSAlert(); alert.messageText = reinstall ? UiText.get("tab5.upgrade.reinstall_title"):UiText.get("tab5.tools.upgrade_title")
        alert.informativeText = UiText.text("tab5.tools.upgrade_body",pair.deviceId,image.version,image.sha256,image.notes).text
        if reinstall { alert.informativeText += UiText.get("tab5.tools.reinstall_info") }
        alert.addButton(withTitle: reinstall ? UiText.get("tab5.upgrade.reinstall"):UiText.get("tab5.upgrade.start")); alert.addButton(withTitle: UiText.get("tab5.tools.cancel"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        work { [service] in try service.requestUpgrade(); return UiText.text("tab5.tools.upgrade_requested") }
    }
    @objc private func verifyBoot() {
        guard !busy, canBegin(), let pair = service.currentPairing else { return }
        if service.usbActive {
            busy = true; actions.forEach { $0.isEnabled = false }
            usb.verifyBoot { [weak self] outcome in DispatchQueue.main.async {
                guard let self else { return }; self.busy = false; self.actions.forEach { $0.isEnabled = true }
                if case .failure(let error) = outcome { UiText.raw(self.result,error.localizedDescription) }; self.refresh()
            } }
        } else if let transport = service.bootTransport {
            work { [service] in try service.firmwareControl.beginBootCheck(device: pair.deviceId, transport: transport); return UiText.text("tab5.tools.verify_waiting") }
        } else { UiText.set(result,UiText.text("tab5.tools.verify_connect")) }
    }
}
