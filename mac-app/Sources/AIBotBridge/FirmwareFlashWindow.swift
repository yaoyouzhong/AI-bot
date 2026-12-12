import AppKit
import UniformTypeIdentifiers

final class MacFirmwareFlashWindow: NSWindowController, NSWindowDelegate {
    private let deviceLabel = MacBridgeSettingsStyle.label(UiText.text("flash.identifying"))
    private let deviceDetails = MacBridgeSettingsStyle.label(UiText.text("flash.no_device"))
    private var selection: MacFlashDeviceSelection
    private var devices: [String] = []
    private var deviceTimer: Timer?
    private let file = MacBridgeSettingsStyle.label(UiText.text("flash.mac.file"))
    private let status = NSTextField(wrappingLabelWithString: "")
    private let progress = NSProgressIndicator()
    private let log = NSTextView()
    private let details = NSStackView()
    private let page = MacBridgeSettingsPage()
    private var moreButton: NSButton!
    private var startButton: NSButton!
    private var backupButton: NSButton!
    private var refreshButton: NSButton!
    private var browseButton: NSButton!
    private let backupBefore = UiText.checkbox("flash.backup_before")
    private var backupOnlyMode = false
    private let heading = MacBridgeSettingsStyle.label(UiText.text("flash.mac.title"), size: 23, weight: .semibold)
    private let subtitle = MacBridgeSettingsStyle.note(UiText.text("flash.mac.subtitle"))
    private var firmwareViews: [NSView] = []
    private var firmware: URL?
    private var stageText = ""
    private var lastProgressUpdate = ProcessInfo.processInfo.systemUptime
    private var lastProgressPercent = -1
    private let begin: () -> Bool
    private let suspend: () -> Void
    private let finish: (Bool) -> Void
    private let discover: () throws -> [String]
    private let backupDirectory: MacESPBackupDirectory
    private let chooseBackupFolder: (URL) -> URL?
    private let connectionObservation: () -> MacESPVerifiedHandshake?
    private let uptime: () -> TimeInterval
    private var choosingFolder = false
    private var reconnect: MacESPFlashReconnect?
    private var reconnectState: MacESPFlashReconnect.State?
    private var stagePresentation: UiText.Value?
    private func presentStage() { if let value=stagePresentation { UiText.set(status,lastProgressPercent >= 0 ? UiText.text("flash.stage.percent",value,lastProgressPercent) : value) } }
    private(set) var busy = false

    init(bridgePort: String? = nil, begin: @escaping () -> Bool, suspend: @escaping () -> Void, finish: @escaping (Bool) -> Void, discover: @escaping () throws -> [String] = { try FileManager.default.contentsOfDirectory(atPath:"/dev").filter(SerialBridge.isCandidateDeviceName).sorted().map { "/dev/" + $0 } }, watchDevices: Bool = true,
         backupDirectory: MacESPBackupDirectory = .init(),
         chooseBackupFolder: @escaping (URL) -> URL? = { initial in
             let panel = NSOpenPanel()
             panel.title = UiText.get("flash.backup_directory_title")
             panel.canChooseDirectories = true; panel.canChooseFiles = false
             panel.allowsMultipleSelection = false; panel.canCreateDirectories = true
             panel.directoryURL = initial
             return panel.runModal() == .OK ? panel.url : nil
         },
         connectionObservation: @escaping () -> MacESPVerifiedHandshake? = { nil },
         uptime: @escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime }) {
        selection = MacFlashDeviceSelection(bridgePort: bridgePort)
        self.begin = begin; self.suspend = suspend; self.finish = finish;self.discover=discover
        self.backupDirectory = backupDirectory; self.chooseBackupFolder = chooseBackupFolder
        self.connectionObservation = connectionObservation; self.uptime = uptime
        let window = MacBridgeSettingsStyle.window(UiText.text("flash.mac.title"), height: 560)
        super.init(window: window); window.delegate = self
        startButton = button("flash.start", #selector(start)); backupButton = button("flash.backup", #selector(backup))
        startButton.identifier = NSUserInterfaceItemIdentifier("esp8266-flash-start")
        backupButton.identifier = NSUserInterfaceItemIdentifier("esp8266-flash-backup")
        status.identifier = NSUserInterfaceItemIdentifier("esp8266-flash-status")
        window.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [startButton, backupButton])
        let stack = page.stack
        page.add(heading); page.add(subtitle)
        let separator = NSBox(); separator.boxType = .separator
        let section = MacBridgeSettingsStyle.label(UiText.text("flash.mac.section"), size: 15, weight: .semibold)
        page.add(separator); page.add(section)
        firmwareViews = [subtitle,separator,section]
        refreshButton = button("flash.refresh", #selector(locateAgain))
        let deviceRow = NSStackView(views: [MacBridgeSettingsStyle.label(UiText.text("flash.device")), deviceLabel, NSView(), refreshButton])
        deviceRow.spacing = 12; deviceRow.alignment = .centerY
        deviceRow.edgeInsets = NSEdgeInsets(top: 12, left: 12, bottom: 12, right: 12)
        stack.addArrangedSubview(deviceRow)
        deviceRow.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        browseButton = button("flash.browse", #selector(browse))
        file.lineBreakMode = .byTruncatingMiddle; file.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        file.setContentHuggingPriority(.defaultLow, for: .horizontal)
        browseButton.setContentHuggingPriority(.required, for: .horizontal)
        let files = NSStackView(views: [MacBridgeSettingsStyle.label(UiText.text("flash.firmware")), file, browseButton]); files.distribution = .fill
        files.spacing = 12; files.alignment = .centerY
        stack.addArrangedSubview(files); files.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        backupBefore.identifier = NSUserInterfaceItemIdentifier("esp8266-flash-backup-before")
        backupBefore.state = .off
        page.add(backupBefore)
        firmwareViews += [files, backupBefore, startButton]
        progress.style = .bar; progress.isIndeterminate = false; progress.maxValue = 100; progress.isHidden = true
        stack.addArrangedSubview(progress); progress.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        moreButton = button("flash.mac.more", #selector(toggleDetails)); moreButton.isBordered = false; stack.addArrangedSubview(moreButton)
        details.orientation = .vertical; details.alignment = .leading; details.spacing = 16; details.isHidden = true
        details.addArrangedSubview(deviceDetails)
        details.addArrangedSubview(button("flash.backups", #selector(openBackups)))
        let scroll = NSScrollView(); scroll.hasVerticalScroller = true; scroll.borderType = .bezelBorder
        log.isEditable = false; log.font = .monospacedSystemFont(ofSize: 11, weight: .regular); log.autoresizingMask = [.width]
        scroll.documentView = log; details.addArrangedSubview(scroll); stack.addArrangedSubview(details)
        details.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        scroll.widthAnchor.constraint(equalTo: details.widthAnchor).isActive = true
        scroll.heightAnchor.constraint(equalToConstant: 180).isActive = true
        refreshPorts(); window.center()
        if watchDevices { deviceTimer = Timer.scheduledTimer(withTimeInterval: 0.75, repeats: true) { [weak self] _ in self?.refreshPorts() } }
    }
    deinit { deviceTimer?.invalidate() }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    private func button(_ key: String, _ action: Selector) -> NSButton { let button=NSButton(title:UiText.get(key),target:self,action:action);UiText.set(button,UiText.text(key));return button }
    func setBackupOnly(_ value: Bool) {
        guard !busy, !choosingFolder, value != backupOnlyMode else { return }
        backupOnlyMode = value
        let title = value ? "flash.backup" : "flash.mac.title"
        if let window { UiText.bind(window) { $0.title = "AI-bot · " + UiText.get(title) } }
        UiText.set(heading,UiText.text(title))
        for view in firmwareViews { view.isHidden = value }
        updateButtons()
        window?.contentView?.layoutSubtreeIfNeeded(); page.fitDocument()
    }
    func open(backupOnly:Bool? = nil) {
        if let backupOnly { setBackupOnly(backupOnly) }
        showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true) }
    func installDownloaded(_ url: URL, port: String, automaticDevice: String?, backupBefore choice: Bool = false) throws {
        guard !busy, !choosingFolder else { throw FlashError.failed(UiText.get("flash.mac.busy")) }
        setBackupOnly(false)
        reconnect = nil; reconnectState = nil
        selection = MacFlashDeviceSelection(bridgePort: port)
        refreshPorts()
        guard selection.selected == port else {
            firmware = nil; backupBefore.state = .off; UiText.set(file,UiText.text("flash.mac.file")); updateButtons()
            throw FlashError.failed(UiText.get("flash.mac.disconnected"))
        }
        firmware = url; UiText.raw(file,url.lastPathComponent)
        backupBefore.state = choice ? .on : .off
        updateButtons(); open()
        if let automaticDevice {
            do { try run(backupOnly: false, expectedDevice: automaticDevice) }
            catch { presentPreflightFailure(error); throw error }
        } else { UiText.set(status,UiText.text("flash.mac.prepared")) }
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if busy || choosingFolder { UiText.set(status,UiText.text("flash.mac.close")) }
        else {
            backupBefore.state = .off
            if reconnectState == .confirming { UiText.set(status,UiText.text("flash.write_unconfirmed")) }
            reconnect = nil; reconnectState = nil
        }
        return !busy && !choosingFolder
    }
    @objc private func refreshPorts() {
        guard !busy else { return }
        defer { updateReconnect() }
        do { devices = try discover() }
        catch { selection.scanFailed(); showSelection(); UiText.raw(deviceDetails,error.localizedDescription); return }
        selection.update(devices); showSelection()
    }
    @objc private func locateAgain() {
        refreshPorts()
    }
    private func showSelection() {
        UiText.set(deviceLabel,UiText.text("flash.device."+selection.messageCode));if let selected=selection.selected { UiText.raw(deviceDetails,selected) } else { UiText.set(deviceDetails,UiText.text("flash.no_device")) }
        deviceLabel.textColor = selection.selected == nil ? .secondaryLabelColor : .systemGreen
        updateButtons()
    }
    @objc private func toggleDetails() {
        details.isHidden.toggle(); UiText.set(moreButton,UiText.text(details.isHidden ? "flash.mac.more" : "flash.mac.less"))
        window?.contentView?.layoutSubtreeIfNeeded(); page.fitDocument()
    }
    @objc private func updateButtons() {
        let ready = !busy && !choosingFolder
        refreshButton.isEnabled = ready; browseButton.isEnabled = ready && !backupOnlyMode
        backupBefore.isEnabled = ready && !backupOnlyMode
        backupButton.isEnabled = ready && selection.selected != nil
        startButton.isEnabled = !backupOnlyMode && backupButton.isEnabled && firmware != nil
    }
    @objc private func browse() {
        let panel = NSOpenPanel(); panel.canChooseDirectories = false; panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.zip, UTType(filenameExtension: "bin") ?? .data]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        if let firmware, firmware != url { backupBefore.state = .off }
        firmware = url; UiText.raw(file,url.lastPathComponent); updateButtons()
    }
    @objc private func openBackups() {
        guard !busy, !choosingFolder else { return }
        do { let folder = try backupDirectory.folderToOpen()
            guard NSWorkspace.shared.open(folder) else { throw FlashError.failed(UiText.get("flash.backup_directory_invalid")) }
        } catch { UiText.set(status,UiText.text("flash.backup_directory_invalid")) }
    }
    private func append(_ text: String) {
        let readable = text.replacingOccurrences(of: "\u{08}", with: "")
        if let regex = try? NSRegularExpression(pattern: "(\\d+)\\s*%"),
           let match = regex.matches(in: text, range: NSRange(location: 0, length: (text as NSString).length)).last,
           let percent = Double((text as NSString).substring(with: match.range(at: 1))) {
            let now = ProcessInfo.processInfo.systemUptime
            let value = Int(min(100, percent))
            let show = value != lastProgressPercent && (lastProgressPercent < 0 || value == 100 || now - lastProgressUpdate >= 1)
            if !show && readable.range(of: "^[0-9\\s()%]+$", options: .regularExpression) != nil { return }
            if show {
            lastProgressPercent = value; lastProgressUpdate = now
            progress.stopAnimation(nil); progress.isIndeterminate = false; progress.doubleValue = min(100, percent)
            if stagePresentation == nil { UiText.raw(status,stageText.replacingOccurrences(of:"…",with:"")+" · \(Int(progress.doubleValue))%") } else { presentStage() }
            }
        }
        if log.string.count > 120_000 { log.string = "" }
        log.textStorage?.append(NSAttributedString(string: readable + (readable.hasSuffix("\n") ? "" : "\n")))
        log.scrollToEndOfDocument(nil)
    }
    private func presentPreflightFailure(_ error: Error) {
        if error is CancellationError { UiText.set(status,UiText.text("flash.cancelled")) }
        else { UiText.set(status,UiText.text("flash.failure",error.localizedDescription)) }
    }

    // The normal completion route and isolated UI fixture use the same
    // presentation state; this method itself only changes the displayed receipt.
    func presentVerifiedWrite(expectedDevice: String?, verifiedAt: TimeInterval) {
        reconnect = .init(expectedDevice: expectedDevice, verifiedWriteAt: verifiedAt)
        reconnectState = nil
        updateReconnect()
    }

    func updateReconnect() {
        guard let reconnect else { return }
        let state = reconnect.state(now: uptime(), handshake: connectionObservation())
        if reconnectState != state {
            reconnectState = state
            UiText.set(status,UiText.text(state.rawValue))
            if state != .confirming { append(UiText.get(state.rawValue)) }
        }
        // Stop claiming that we are waiting after 20 seconds, but while the
        // same receipt remains open, a later normal matching pong can confirm.
        if state == .connected || reconnect.expectedDevice == nil { self.reconnect = nil }
    }

    @objc private func start() {
        do { try run(backupOnly: false) } catch { presentPreflightFailure(error) }
    }
    @objc private func backup() {
        do { try run(backupOnly: true) } catch { presentPreflightFailure(error) }
    }
    private func run(backupOnly: Bool, expectedDevice: String? = nil) throws {
        guard !busy, !choosingFolder, backupOnly || !backupOnlyMode else { throw FlashError.failed(UiText.get("flash.mac.device_busy")) }
        guard let port = selection.selected else { throw FlashError.failed(UiText.get("flash.no_device")) }
        let selected = firmware
        guard backupOnly || selected != nil else { throw FlashError.failed(UiText.get("flash.mac.file")) }
        reconnect = nil; reconnectState = nil
        // Retain the explicitly chosen device through the directory modal.
        // If a normal validated pong identified the manually selected port,
        // keep that same identity across the modal and post-write observation.
        // The tool keeps its original expectedDevice gate (no new probe).
        let before = connectionObservation()
        let knownDevice = expectedDevice ?? (before?.port == port ? before?.deviceId : nil)
        let shouldBackup = backupOnly || backupBefore.state == .on
        let chosenFolder: URL?
        if shouldBackup {
            choosingFolder = true; updateButtons()
            defer { choosingFolder = false; updateButtons() }
            do { chosenFolder = try backupDirectory.choose(required: true, picker: chooseBackupFolder) }
            catch is CancellationError { throw CancellationError() }
            catch { throw FlashError.failed(UiText.get("flash.backup_directory_invalid")) }
        } else { chosenFolder = nil }
        guard selection.selected == port, firmware == selected else { throw FlashError.failed(UiText.get("flash.mac.disconnected")) }
        let after = connectionObservation()
        if let knownDevice, let after, after.port == port, after.deviceId != knownDevice {
            throw FlashError.failed(UiText.get("flash.mac.disconnected"))
        }
        let targetDevice = knownDevice ?? (after?.port == port ? after?.deviceId : nil)
        guard begin() else { throw FlashError.failed(UiText.get("flash.mac.device_busy")) }
        busy = true; updateButtons(); log.string = ""; progress.isHidden = false; progress.isIndeterminate = true; progress.startAnimation(nil)
        DispatchQueue.global(qos: .userInitiated).async { [self] in
            let work = MacFirmwareFlasher.root.appendingPathComponent("flash-tools/firmware-" + UUID().uuidString)
            defer { try? FileManager.default.removeItem(at: work) }
            var success = false
            var message = ""
            var presentation=UiText.text(backupOnly ? "flash.mac.backup_ok" : "flash.write_confirming")
            func stage(_ text: String) { DispatchQueue.main.async { self.stagePresentation=nil;self.stageText = text; self.lastProgressPercent = -1; UiText.raw(self.status,text); self.append(text); self.progress.isIndeterminate = true; self.progress.startAnimation(nil) } }
            let present: (MacFirmwareStage) -> Void = { value in DispatchQueue.main.async { self.stagePresentation=value.presentation;self.presentStage() } }
            do {
                let prepared: URL?
                if backupOnly { prepared = nil }
                else if let selected { prepared = try MacFirmwareFlasher.prepareFirmware(selected, at: work) }
                else { throw FlashError.failed("请先选择固件。") }
                let tool = try MacFirmwareFlasher.prepareTool(stage: stage,present:present)
                defer { tool.cleanup() }
                stage("正在连接设备…");present(MacFirmwareStage(code:"connect"))
                suspend()
                let flasher = MacFirmwareFlasher(run: { args in try MacFirmwareFlasher.process(tool.executable.path, args, log: { text in DispatchQueue.main.async { self.append(text) } }) }, stage: stage,present:present, diagnostic: { event in
                    MacESPFlashDiagnostic.append(event)
                    DispatchQueue.main.async { self.append(event.line) }
                })
                let backup = try flasher.execute(port: port, firmware: prepared, backupDirectory: chosenFolder ?? MacFirmwareFlasher.backupDirectory,
                                                expectedDevice: expectedDevice, backupBefore: shouldBackup)
                if let backup { DispatchQueue.main.async { self.append("备份保存到：" + backup.path) } }
                success = true
                presentation=UiText.text(backupOnly ? "flash.mac.backup_ok" : "flash.write_confirming")
                message = presentation.text
            } catch { message = "操作未完成：" + error.localizedDescription;presentation=UiText.text("flash.failure",error.localizedDescription) }
            DispatchQueue.main.async { [success, message, presentation] in
                // The snapshot watermark comes before restoring the regular
                // serial worker. A previous pong or an OS enumeration cannot
                // make this operation report a confirmed connection.
                let completedAt = success && !backupOnly ? self.uptime() : nil
                self.finish(success && !backupOnly)
                self.busy = false
                self.backupBefore.state = .off
                self.updateButtons(); self.progress.stopAnimation(nil); self.progress.isIndeterminate = false
                self.progress.doubleValue = success ? 100 : 0; UiText.set(self.status,presentation); self.append(message)
                if let completedAt { self.presentVerifiedWrite(expectedDevice: targetDevice, verifiedAt: completedAt) }
            }
        }
    }
}
