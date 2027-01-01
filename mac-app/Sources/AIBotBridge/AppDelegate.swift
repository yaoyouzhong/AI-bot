import AppKit
import ApplicationServices
import CoreBluetooth
import MacKeychainSupport
import Foundation
import UniformTypeIdentifiers
import UserNotifications

final class MacWeatherSourceFields: NSObject {
    private let provider: NSPopUpButton
    private let fields: [NSView]
    init(provider: NSPopUpButton, fields: [NSView]) {
        self.provider = provider; self.fields = fields
        super.init()
        provider.target = self; provider.action = #selector(update)
        update()
    }
    @objc func update() {
        fields.forEach { $0.isHidden = provider.indexOfSelectedItem != 1 }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate, UNUserNotificationCenterDelegate {
    private let geminiSampler = MacGeminiSampler(activity: MacGeminiActivity(
        desktop: .init(home: FileManager.default.homeDirectoryForCurrentUser)) {
            NSRunningApplication.runningApplications(withBundleIdentifier: "com.google.antigravity")
                .contains { !$0.isTerminated }
        })
    private lazy var reader = SessionActivityReader(metadata: MacActivitySampler(
        gemini: geminiSampler, detectClients: true))
    private let recentActivity = MacRecentActivity()
    private let devices = MacDeviceRegistry.shared
    private var stocksWindow: MacStocksWindow?
    private var quotaHistoryWindow: MacQuotaHistoryWindow?
    private var runtimeWindow: MacRuntimeWindow?
    private var informationWindows: [String: MacInformationWindow] = [:]
    private let notifications = MacNotifications(), runtimeHealth = MacRuntimeHealth()
    private var notificationWindow: MacNotificationWindow?, configurationWindow: MacConfigurationWindow?, updatesWindow: MacUpdateWindow?
    private var pendingUpdateComponent: String?
    private var appearanceWindow: NSWindowController?
    private var espDisplayWindow: MacESPDisplayWindow?
    private var bridgeStatusWindow: MacBridgeStatusWindow?
    private var permissionSetupWindow: MacPermissionSetupWindow?
    @MainActor private lazy var systemEventsReview = MacSystemEventsPermissionReview { [weak self] startHelper in
        guard let self else { return .unused }
        return await MacPermissionSetup.state(.systemEvents, enabled: self.permissionEnabled, startSystemEvents: startHelper)
    }
    private var preparingPermissions = true
    private let dataStore = MacDataStore(quotaHistory: MacQuotaHistory(), habits: MacQuotaHabits.live())
    private lazy var dataService = MacDataService(store: dataStore, demanded: { [weak tab5, weak serial, weak server] source in
        let registry = MacDeviceRegistry.shared
        guard source == "weather" else { return registry.demanded(source) }
        return registry.weatherDemanded(tab5: { tab5?.weatherOnline($0) == true },
                                       usb: { serial?.weatherOnline($0) == true },
                                       wifi: { server?.weatherOnline($0) == true })
    })
    private lazy var quotaService = MacQuotaService(store:dataStore,collection:devices.quotaCollection)
    private lazy var domesticQuotaService = MacDomesticQuotaService(store:dataStore,collection:devices.quotaCollection)
    private var domesticQuotaWindow: MacDomesticQuotaWindow?
    private lazy var musicService = MacMusicService(store: dataStore)
    private let localizedTextResources = MacLocalizedTextResources()
    private let systemMetrics = MacSystemMetricsService()
    private let networkDiagnostics = MacNetworkDiagnostics()
    private let statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private var server: HTTPStatusServer?
    private var timer: Timer?
    private var dataTimer: Timer?
    private var quotaTimer: Timer?
    private var metricsTimer: Timer?
    private var musicTimer: Timer?
    private var serial: SerialBridge?
    private var espDiscovery: MacESPDiscovery?
    private var tab5: MacTab5Service?
    private var residentChecks: MacTab5ResidentIPC?
    private var tab5USB: MacTab5USB?
    private var tab5Discovery: MacTab5Discovery?
    private var tab5BLE: MacTab5BLE?
    private var tab5Window: MacTab5Window?
    private var screenSaverState = AutomaticScreenSaverState()
    private var port: UInt16 = 8765
    private var deviceOperationBusy = false
    private var flasher: MacFirmwareFlashWindow?
    private var tab5Installer: MacTab5InstallWindow?
    private var flashSerialStopped = false
    private var gallery: MacPetGalleryWindow?
    private var mirror: MacMirrorWindow?
    private var tab5Preview: MacTab5ScreenPreviewWindow?
    private var tab5PreviewDeviceID: String?
    private var windowPreviewDevices: [MacRegisteredDevice]?
    private var lastAttention = false
    private var lastCompletion: Int64 = 0
    private var wakeUntil = Date.distantPast

    func applicationWillFinishLaunching(_ notification: Notification) {
        if Bundle.main.bundleIdentifier != nil { UNUserNotificationCenter.current().delegate = self }
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        configureApplicationMenu()
        UiText.bind(self) { $0.configureApplicationMenu() }
        statusItem.button?.title = "AI-bot"
        if let url = Bundle.main.url(forResource: "AppIcon", withExtension: "icns"),
           let image = NSImage(contentsOf: url) {
            image.size = NSSize(width: 18, height: 18)
            statusItem.button?.image = image
            statusItem.button?.title = ""
            statusItem.button?.imagePosition = .imageOnly
        }
        statusItem.button?.toolTip = "AI-bot Bridge"
        statusItem.button?.target=self
        statusItem.button?.action=#selector(statusClicked)
        statusItem.button?.sendAction(on:[.leftMouseUp,.rightMouseUp])
        let storedPort = UserDefaults.standard.integer(forKey: "status_port")
        port = UInt16((1...65_535).contains(storedPort) ? storedPort : 8765)
        do {
            var migrationCancelled = false
            do { try MacKeychainAccess.prepare() }
            catch BridgeKeychain.Failure.migrationRequired {
                if MacKeychainMigrationAlert.make().runModal() == .alertSecondButtonReturn { try MacKeychainAccess.migrate() }
                else { migrationCancelled = true }
            }
            if !migrationCancelled { _ = try PairingTokenStore.loadOrCreate() }
        }
        catch { show(UiText.get("app.token_access"), UiText.get("app.token_access_help")) }
        screenSaverState.select(MacDisplayPolicy.load().selectedMode)
        let music = { [dataStore] in dataStore.snapshot().music }
        let gemini = MacGeminiLink()
        let tab5 = MacTab5Service(port: port, computer: MacTab5Computer(music: music, musicUpdated: { [dataStore] in dataStore.update(music: $0) }), networkDiagnostics: { [networkDiagnostics] in networkDiagnostics.snapshot() }, music: { [dataStore] in
            let media = dataStore.snapshot(); return (media.music, media.musicTab5Cover ?? media.musicCover)
        }, enabled: { MacDeviceRegistry.shared.enabled("tab5") }, sourceEnabled: { MacDeviceRegistry.shared.source($0, kind: "tab5") }, claudeSessions: MacClaudeSessionSampler(), claudeIdentity:reader.signals.claudeIdentity, diagnostics: .shared,
           antigravityOwner:{ MacDeviceRegistry.shared.antigravityOwner(deviceID:$0) },
           antigravityCLI:MacAntigravityBrowser.installedCLI, geminiDesktop: .init(home: FileManager.default.homeDirectoryForCurrentUser),
           geminiSubmit: gemini.submit, geminiAvailable: { gemini.ready })
        self.tab5 = tab5
        tab5.refreshGeminiStatus = { [weak self, weak tab5] in
            guard let self, let tab5, self.tab5 === tab5, tab5.canShareAntigravityStatus else { return }
            let sample = self.reader.capture(extras: self.dataStore.deviceSnapshot())
            tab5.publish(self.devices.filter(sample, kind: "tab5"))
            self.tab5USB?.requestStatusRefresh()
        }
        geminiSampler.start { [weak tab5] in tab5?.refreshGeminiStatus?() }
        residentChecks = try? MacTab5ResidentIPC(service: tab5) { [weak self] in
            guard let self, let device = self.devices.device("esp8266"), device.enabled else { throw MacTab5Error.unavailable }
            let snapshot = self.devices.filter(self.reader.capture(extras:self.dataStore.snapshot()), kind:"esp8266")
            let png = try MacDeviceScreenshot.mirror(snapshot, resources:self.resourceSnapshot(), language:self.espDisplayLanguage)
            guard self.devices.device("esp8266") == device else { throw MacTab5Error.unavailable }
            return png
        }
        tab5.voice.onPermissionRepair = { [weak self] steps in
            DispatchQueue.main.async {
                self?.permissionWindow().openVoiceRepair(steps: steps)
            }
        }
        DispatchQueue.global(qos:.utility).async { tab5.unlock.load() }
        do { try devices.migrate(tab5: tab5.currentPairing?.deviceId) }
        catch { show(UiText.get("app.config_failed"), UiText.get("app.config_retained") + error.localizedDescription) }
        tab5.codex.start()
        tab5.claude.start()
        networkDiagnostics.start()
        tab5.publish(devices.filter(reader.capture(extras: dataStore.deviceSnapshot()), kind: "tab5"))
        server = HTTPStatusServer(port: port, token: PairingTokenStore.read, resources: { [weak self] in self?.resourceSnapshot() ?? [] }, event: { [weak self] agent, event, message in
            self?.reader.signals.record(agent:agent,event:event,message:message) ?? false
        }, claudeEvent: { [weak self] in self?.reader.signals.claudeIdentity.record($0) ?? false }, acknowledge: { [weak self] in self?.reader.signals.acknowledge() }, tab5: tab5, espEnabled: { MacDeviceRegistry.shared.enabled("esp8266") && MacDeviceRegistry.shared.device("esp8266")?.connection != "usb" }) { [weak self] in
            guard let self else { return Data("{\"version\":1}".utf8) }
            let encoder = JSONEncoder(); encoder.dateEncodingStrategy = .iso8601
            return (try? encoder.encode(self.devices.filter(self.reader.capture(extras: self.dataStore.deviceSnapshot()), kind: "esp8266"))) ?? Data()
        }
        do {
            try server?.start()
        } catch {
            show(UiText.get("app.lan_failed"), error.localizedDescription)
            server = nil
        }
        let canProvisionLan = server != nil
        serial = SerialBridge(status: { [weak self] in
            guard let self else { return SessionActivityReader().capture() }
            return self.devices.filter(self.reader.capture(extras: self.dataStore.deviceSnapshot()), kind: "esp8266")
        }, lanConfiguration: { [weak self] in
            guard let self, canProvisionLan, let host = LocalNetworkIdentity.privateIPv4(),
                  let token = PairingTokenStore.read(), token.utf8.count >= 32 else { return nil }
            return (host, self.port, token)
        }, resources: { [weak self] in
            guard let self else { return [] }
            return self.resourceSnapshot()
        }, enabled: { MacDeviceRegistry.shared.enabled("esp8266") && MacDeviceRegistry.shared.device("esp8266")?.connection != "wifi" })
        tab5USB = MacTab5USB(service: tab5)
        tab5USB?.start()
        let paired = tab5.isEnabled ? tab5.currentPairing : nil
        serial?.start(deferringFirstProbeOf: paired?.confirmed == true ? paired?.usbPath : nil)
        tab5BLE = MacTab5BLE(service: tab5)
        let espDiscovery = MacESPDiscovery(token:PairingTokenStore.read,
            enabled:{ MacDeviceRegistry.shared.enabled("esp8266") && MacDeviceRegistry.shared.device("esp8266")?.connection != "usb" },
            port:{ [weak self] in self?.server?.boundPort })
        self.espDiscovery = espDiscovery
        tab5Discovery = MacTab5Discovery(service:tab5,esp:espDiscovery)
        do { try tab5Discovery?.start() }
        catch {
            tab5.setDiscoveryState("未启动；可通过 USB 写入电脑地址")
            show(UiText.get("app.discovery_failed"), UiText.get("app.discovery_help"))
        }
        metricsTimer=Timer.scheduledTimer(withTimeInterval:0.25,repeats:true){[weak self] _ in
            guard let self,self.devices.demanded("system"),let metrics=self.systemMetrics.capture() else{return}
            self.dataStore.update(systemMetrics:metrics)
            if self.devices.source("system", kind: "esp8266") { self.serial?.sendMetrics(metrics) }
        }
        prepareUpdateWindow()
        if let component = pendingUpdateComponent {
            pendingUpdateComponent = nil
            openUpdates(component: component)
        }
        updateTitle()
        musicTimer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            guard let self, !self.preparingPermissions, self.devices.demanded("music") else { return }
            Task { await self.musicService.refreshIfEnabled() }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.updateTitle() }
        Task { await self.dataService.refreshDue(force: true, weatherReason: .startup) }
        Task { await self.quotaService.refresh() }
        Task { await self.domesticQuotaService.refresh() }
        prepareDomesticQuotas(); domesticQuotaWindow?.startBackgroundRefresh()
        MacCalendarStore.shared.schedule()
        dataTimer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            guard let self else { return }
            MacCalendarStore.shared.schedule()
            Task { await self.dataService.refreshDue() }
        }
        quotaTimer = Timer.scheduledTimer(withTimeInterval: 120, repeats: true) { [weak self] _ in
            guard let self else { return }
            Task { await self.domesticQuotaService.refresh() }
            Task { await self.quotaService.refresh() }
        }
        prepareSystemPermissions()
    }

    @MainActor private func weatherPermission() -> MacPermissionSetup.State {
        MacPermissionSetup.location(enabled: MacDataPreferences.load().automaticLocation,
                                    status: MacWeatherLocation.shared.authorizationStatus)
    }

    @MainActor private func permissionEnabled(_ step: MacPermissionSetup.Step) -> Bool {
        let defaults = UserDefaults.standard
        let codex = defaults.bool(forKey: MacTab5Codex.enabledKey)
        let computer = defaults.bool(forKey: MacTab5Computer.enabledKey)
        switch step {
        case .location: return MacDataPreferences.load().automaticLocation
        case .accessibility: return (codex && defaults.bool(forKey: MacTab5Desktop.enabledKey)) || computer || tab5?.claude.tasks.isEnabled == true || MacSpeechProvider.doubao
        case .speech, .microphone: return tab5?.voice.isEnabled == true
        case .notifications: return notifications.usesSystemNotifications || defaults.bool(forKey: MacUpdateWindow.automaticKey)
        case .bluetooth: return defaults.bool(forKey: MacTab5BLE.enabledKey)
        case .localNetwork: return server != nil
        case .terminal: return true // Request access before pairing; device operations have their own checks.
        case .music, .spotify: return defaults.bool(forKey: MacMusicService.enabledKey)
        case .systemEvents: return computer
        }
    }

    @MainActor private func prepareSystemPermissions() {
        var wasAllowed = weatherPermission() == .allowed
        MacWeatherLocation.shared.authorizationChanged = { [weak self] in
            guard let self else { return }
            let allowed = self.weatherPermission() == .allowed
            let newlyAllowed = allowed && !wasAllowed
            wasAllowed = allowed
            if newlyAllowed { Task { await self.dataService.weatherAuthorizationGranted() } }
        }
        // System permission APIs require the installed application bundle.
        guard Bundle.main.bundleURL.pathExtension == "app",
              let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String else {
            finishInitialPermissions()
            return
        }
        guard let mode = MacPermissionSetup.launchMode(version: version) else {
            // Already reviewed this version: recheck only System Events, without presenting the guide.
            Task { @MainActor [weak self] in _ = await self?.systemEventsReview.checkAtLaunch() }
            finishInitialPermissions()
            return
        }
        Task { @MainActor [weak self] in
            guard let self else { return }
            var states: [MacPermissionSetup.Step: MacPermissionSetup.State] = [:]
            for step in MacPermissionSetup.Step.allCases {
                if step == .systemEvents {
                    states[step] = await self.systemEventsReview.checkAtLaunch()
                } else {
                    states[step] = await MacPermissionSetup.state(step, enabled: self.permissionEnabled)
                }
            }
            let steps = MacPermissionSetup.pendingSteps(states, mode: mode)
            // Do not repeat the automatic review after "Finish Later" or
            // a denial. The full checklist remains available on demand.
            // A temporary copy must not consume the installed version’s review.
            if states[.accessibility] != .conflictingCopy {
                UserDefaults.standard.set(version, forKey: MacPermissionSetup.checkedVersionKey)
            }
            if !steps.isEmpty {
                let window = self.permissionWindow()
                window.onIdle = { [weak self] in self?.finishInitialPermissions() }
                window.open(initial: states, steps: steps, mode: mode)
            } else { self.finishInitialPermissions() }
        }
    }

    @MainActor private func finishInitialPermissions() {
        guard preparingPermissions else { return }
        preparingPermissions = false
        permissionSetupWindow?.onIdle = nil
        if CBManager.authorization != .notDetermined {
            tab5BLE?.setEnabled(UserDefaults.standard.bool(forKey: MacTab5BLE.enabledKey))
        }
        updatesWindow?.startAutomaticChecks()
        Task { await musicService.refreshIfEnabled() }
    }

    @MainActor private func permissionWindow() -> MacPermissionSetupWindow {
        if let permissionSetupWindow { return permissionSetupWindow }
        let window = MacPermissionSetupWindow(
            readState: { [weak self] step in
                guard let self else { return .unused }
                if step == .systemEvents { return await self.systemEventsReview.current() }
                return await MacPermissionSetup.state(step, enabled: self.permissionEnabled)
            },
            request: { [weak self] step, state in
                if step == .bluetooth, state == .request {
                    self?.tab5BLE?.setEnabled(true)
                    // Unsupported or unavailable Bluetooth can leave the
                    // framework status undecided without a system alert.
                    let deadline = ProcessInfo.processInfo.systemUptime + 60
                    while !Task.isCancelled, CBManager.authorization == .notDetermined,
                          ProcessInfo.processInfo.systemUptime < deadline {
                        try? await Task.sleep(for: .milliseconds(250))
                    }
                } else {
                    await MacPermissionSetup.request(step, state: state)
                }
            })
        permissionSetupWindow = window
        return window
    }

    @MainActor @objc private func openPermissionSetup() {
        let controller = permissionWindow()
        if controller.isVoiceRepair || !controller.resumeIfOpen() { controller.open() }
    }

    func applicationWillTerminate(_ notification: Notification) {
        residentChecks?.stop()
        timer?.invalidate()
        dataTimer?.invalidate()
        quotaTimer?.invalidate()
        domesticQuotaWindow?.stop()
        metricsTimer?.invalidate()
        networkDiagnostics.stop()
        musicTimer?.invalidate()
        serial?.stop()
        tab5USB?.stopAndWait()
        tab5Discovery?.stop()
        tab5BLE?.stop()
        tab5?.stop()
        server?.stop()
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard terminationReadiness() == .terminateNow else { return .terminateCancel }
        guard let tab5 else { return .terminateNow }
        let delay = tab5.beginStandbyShutdown()
        guard delay > 0 else { return .terminateNow }
        // AppKit's termination loop suspends the default-mode sampling timer.
        // Capture live device samples while the serial worker is still serving
        // its original lease. Never advance the timestamp of a cached sample.
        tab5.refreshGeminiStatus?()
        DispatchQueue.main.asyncAfter(deadline: .now() + delay / 2) {
            tab5.refreshGeminiStatus?()
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
            let ready = self?.terminationReadiness() == .terminateNow
            if !ready { tab5.cancelStandbyShutdown() }
            sender.reply(toApplicationShouldTerminate:ready)
        }
        return .terminateLater
    }

    private func terminationReadiness() -> NSApplication.TerminateReply {
        if updatesWindow?.showActiveGalleryOperation() == true { return .terminateCancel }
        if updatesWindow?.installing == true { updatesWindow?.open(); return .terminateCancel }
        if flasher?.busy == true { flasher?.open(); return .terminateCancel }
        if tab5Installer?.busy == true { tab5Installer?.open(); return .terminateCancel }
        if tab5Window?.busy == true { tab5Window?.open(); return .terminateCancel }
        if tab5Window?.toolsBusy == true || tab5?.configurationBusy == true { tab5Window?.open(); return .terminateCancel }
        return .terminateNow
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        guard !MacDoubaoSpeech.hasActiveSession else { return false }
        Task { @MainActor [weak self] in self?.resumePermissionsOrOpenDeviceCenter() }
        return false
    }

    @MainActor private func resumePermissionsOrOpenDeviceCenter() {
        if permissionSetupWindow?.resumeIfOpen() != true { openTab5() }
    }

    private func configureApplicationMenu() {
        let menu = NSMenu()
        let applicationItem = NSMenuItem()
        let applicationMenu = NSMenu()
        applicationMenu.addItem(item(UiText.get("desktop.quit_ai_bot_bridge"), #selector(quit), key: "q"))
        applicationItem.submenu = applicationMenu
        menu.addItem(applicationItem)

        let editItem = NSMenuItem()
        let editMenu = NSMenu(title: UiText.get("desktop.edit"))
        for (title, action, key) in [(UiText.get("desktop.cut"), #selector(NSText.cut(_:)), "x"), (UiText.get("desktop.copy"), #selector(NSText.copy(_:)), "c"), (UiText.get("desktop.paste"), #selector(NSText.paste(_:)), "v"), (UiText.get("desktop.select_all"), #selector(NSText.selectAll(_:)), "a")] {
            editMenu.addItem(NSMenuItem(title: title, action: action, keyEquivalent: key))
        }
        editItem.submenu = editMenu; menu.addItem(editItem)

        let windowItem = NSMenuItem()
        let windowMenu = NSMenu(title: UiText.get("desktop.window"))
        windowMenu.identifier = .init("bridge-window-menu")
        windowMenu.delegate = self
        windowMenu.addItem(NSMenuItem(title: UiText.get("common.close_window"), action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w"))
        windowMenu.addItem(item(UiText.get("nav.device_center_more"), #selector(openTab5)))
        windowMenu.addItem(item(UiText.get("nav.permissions_more"), #selector(openPermissionSetup)))
        windowItem.submenu = windowMenu
        menu.addItem(windowItem)
        NSApp.mainMenu = menu
        NSApp.windowsMenu = windowMenu
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        guard menu.identifier?.rawValue == "bridge-window-menu" else { return }
        let registered = (try? devices.file.read()) ?? []
        guard windowPreviewDevices != registered else { return }
        windowPreviewDevices = registered
        if let old = menu.items.first(where: { $0.identifier?.rawValue == "mirror" }) { menu.removeItem(old) }
        // Reuse the tray's live device selection and guarded actions so keyboard
        // and accessibility users can open the same preview from a standard menu.
        let current = buildMenu()
        guard let preview = current.items.first(where: { $0.identifier?.rawValue == "mirror" }) else { return }
        current.removeItem(preview)
        let index = menu.items.firstIndex(where: { $0.action == #selector(openTab5) }).map { $0 + 1 } ?? menu.items.count
        menu.insertItem(preview, at: index)
    }

    private var tab5ToolsBusy: Bool {
        tab5Window?.busy == true || tab5Window?.toolsBusy == true || tab5?.configurationBusy == true || updatesWindow?.galleryBusy == true
    }

    @objc private func openFlasher() { flashWindow().open(backupOnly:false) }

    private func flashWindow() -> MacFirmwareFlashWindow {
        if flasher == nil {
            flasher = MacFirmwareFlashWindow(bridgePort: serial?.portName, begin: { [weak self] in
                guard let self, !self.deviceOperationBusy, !self.tab5ToolsBusy else { return false }
                self.deviceOperationBusy = true
                return true
            }, suspend: { [weak self] in
                self?.serial?.stopAndWait()
                self?.tab5USB?.stopAndWait()
                // The worker's completion is dispatched to main after this assignment.
                self?.flashSerialStopped = true
            }, finish: { [weak self] success in
                guard let self else { return }
                if success {
                    UserDefaults.standard.set("auto", forKey: "display_mode")
                    UserDefaults.standard.set(true, forKey: "display_cycle_enabled")
                    self.screenSaverState.select("auto"); self.reader.select("auto")
                }
                if self.flashSerialStopped { self.serial?.start(); self.tab5USB?.start(); self.flashSerialStopped = false }
                self.deviceOperationBusy = false
            }, connectionObservation: { [weak self] in self?.serial?.espVerifiedHandshake })
        }
        return flasher!
    }

    private func openTab5Installer() {
        if tab5Installer == nil {
            tab5Installer = MacTab5InstallWindow(begin: { [weak self] in
                guard let self, !self.deviceOperationBusy, !self.tab5ToolsBusy, self.tab5?.setMaintenance(true) == true else { return false }
                self.deviceOperationBusy = true; return true
            }, suspend: { [weak self] in
                self?.serial?.stopAndWait(); self?.tab5USB?.stopAndWait(); self?.tab5BLE?.stopAndWait()
            }, finish: { [weak self] suspended in
                guard let self else { return }; _ = self.tab5?.setMaintenance(false)
                if suspended { self.serial?.start(); self.tab5USB?.start(); self.tab5BLE?.setEnabled(UserDefaults.standard.bool(forKey: MacTab5BLE.enabledKey)) }
                self.deviceOperationBusy = false
            })
        }
        tab5Installer?.open()
    }

    private func buildMenu() -> NSMenu {
        MacDeviceCenterMenu.build(devices: (try? devices.file.read()) ?? [], deviceAction: { [weak self] device, action in
            guard let self, let current = self.devices.device(device.kind), current.id == device.id, current.enabled else { return }
            if action == "mirror" {
                if device.kind == "esp8266" { self.openMirror() }
                else if let service = self.tab5 {
                    if self.tab5Preview == nil || self.tab5PreviewDeviceID != device.id {
                        self.tab5Preview?.close(); self.tab5PreviewDeviceID = device.id
                        self.tab5Preview = MacTab5ScreenPreviewWindow(service:service,name:current.name,valid:{ [weak self] in
                            self?.devices.device("tab5").map { $0.id == device.id && $0.enabled } == true
                        })
                    }
                    self.tab5Preview?.updateName(current.name); self.tab5Preview?.open()
                }
                return
            }
            self.openTab5()
            self.tab5Window?.openDeviceShortcut(kind: device.kind, action: action)
        }, common: { [weak self] action in
            if action == "devices" { self?.openTab5() }
            else if action == "exit" { self?.quit() }
        })
    }

    private func item(_ title: String, _ action: Selector, key: String = "") -> NSMenuItem {
        let value = NSMenuItem(title: title, action: action, keyEquivalent: key)
        value.target = self
        return value
    }

    private var espDisplayLanguage: String? {
        if serial?.portName != nil { return serial?.languageState.language }
        if let state=serial?.languageState.observedAt {
            if let report=server?.lastESPRequest { if state>report { return serial?.languageState.language } }
            else { return serial?.languageState.language }
        }
        return server?.reportedESPLanguage
    }
    private func resourceSnapshot() -> [MacResourcePayload] {
        let extras = dataStore.snapshot()
        let all = localizedTextResources.capture(weather: devices.source("weather",kind:"esp8266") ? extras.weather:nil, stocks: devices.source("stocks",kind:"esp8266") ? extras.stocks:nil,
            music: devices.source("music",kind:"esp8266") ? extras.music:nil, musicCover: devices.source("music",kind:"esp8266") ? extras.musicCover:nil) + MacPetCache.shared.resources()
        let language=espDisplayLanguage
        return all.filter { MacDeviceDisplayLanguage.includeResource(Int($0.kind.rawValue),language:language) }
    }

    private func updateTitle() {
        // Reflect a collection opt-out immediately in retained desktop data;
        // do not trigger a new vendor request or remove any authorization.
        domesticQuotaWindow?.synchronizeCollection()
        for provider in MacQuotaCollectionPolicy.ids where !devices.quotaCollection.selected(provider) {
            if provider=="antigravity" { dataStore.markAntigravityQuotaPaused() }
            else if provider=="codex" || provider=="claude" { dataStore.markLocalQuotaPaused(provider) }
            else { dataStore.markDomesticQuotaPaused(provider) }
        }
        let extras = dataStore.snapshot()
        let snapshot = reader.capture(extras: extras)
        tab5?.assets.updatePets([MacPetCache.shared.selection("claude"), MacPetCache.shared.selection("codex")])
        let deviceSnapshot = reader.capture(extras: dataStore.deviceSnapshot())
        tab5?.publish(devices.filter(deviceSnapshot, kind: "tab5"))
        if let tab5, let pair = tab5.currentPairing {
            let transport = tab5.usbOwnsActiveState ? "USB" : tab5.bootTransport ?? (tab5.usbActive ? "USB" : nil)
            if tab5.firmwareControl.beginAutomaticBootCheck(device: pair.deviceId, transport: transport), transport == "USB" {
                tab5USB?.verifyBoot(prepared: true) { _ in }
            }
        }
        let recent = recentActivity.capture()
        let updateCount = updatesWindow?.availableUpdateCount ?? 0
        tab5Window?.setAvailableUpdates(updateCount)
        if let button = statusItem.button {
            let title = updateCount > 0 ? (button.image == nil ? "AI-bot \(updateCount)" : String(updateCount)) : (button.image == nil ? "AI-bot" : "")
            if button.title != title { button.title = title }
            if button.image != nil { button.imagePosition = updateCount > 0 ? .imageLeft : .imageOnly }
            UiText.bind(button,slot:"accessibility") { $0.setAccessibilityLabel("AI-bot"+(updateCount > 0 ? UiText.text("app.update_count",updateCount).text : "")) }
        }
        if let button=statusItem.button { let codex=MacRecentActivity.uiLabel(state:snapshot.codex.state,observation:recent.codex),claude=MacRecentActivity.uiLabel(state:snapshot.claude.state,observation:recent.claude);UiText.bind(button,slot:"tooltip") { $0.toolTip=UiText.text("app.tray.tooltip",codex,claude).text } }
        updateAutomaticScreenSaver(snapshot)
        let health = runtimeHealth.snapshot(metrics:snapshot.systemMetrics,now:Date(),logicalProcessors:ProcessInfo.processInfo.activeProcessorCount,codexEnabled:tab5?.codex.isEnabled ?? false,desktopObserved:tab5?.codex.canMutate ?? false,network:networkDiagnostics.snapshot())
        let keys = (health?["alerts"] as? [[String:Any]] ?? []).compactMap { $0["key"] as? String }
        notifications.observe(snapshot,deviceOnline:tab5?.usbActive == true || tab5?.bootTransport != nil,healthKeys:keys,quotaReadings:extras.quotaReadings)
    }

    @objc private func selectDisplayMode(_ sender: NSMenuItem) {
        guard let mode = sender.representedObject as? String else { return }
        selectMode(mode)
    }

    private func selectMode(_ mode: String) {
        screenSaverState.select(mode)
        UserDefaults.standard.set(mode,forKey:"display_mode")
        UserDefaults.standard.set(false,forKey:"display_cycle_enabled")
        reader.select(mode)
        _ = serial?.sendDisplayMode(mode)
    }

    @objc private func acknowledgeCompletion() { reader.signals.acknowledge() }
    @objc private func openTab5() {
        guard let service = tab5, let usb = tab5USB else { return }
        if tab5Window == nil {
            tab5Window = MacTab5Window(service: service, usb: usb, canBegin: { [weak self] in self?.deviceOperationBusy == false }, changeBluetooth: { [weak self] enabled in self?.tab5BLE?.setEnabled(enabled) }, install: { [weak self] in self?.openTab5Installer() },
                configureWeather: { [weak self] in self?.configureDataSources() },
                configureStocks: { [weak self] in self?.configureStocks() },
                configureQuotas: { [weak self] in self?.openDomesticQuotas() },
                dataStatus: { [weak self] in
                    guard let self else { return "" }
                    return self.dataStore.weatherDiagnostic + "\n" + self.dataStore.systemDiagnostic + "\n" + self.networkDiagnostics.summary
                }, bridgeAction: { [weak self] action in self?.performBridgeAction(action) },
                smallScreenStatus: { [weak self] in
                    guard let self else { return "USB：未连接" }
                    return "USB：\(self.serial?.portName ?? "未连接")\n\(self.serial?.connectionDetail ?? "等待扫描")\n设备地址：\(self.serial?.deviceHost ?? "未发现")"
                }, registry: devices, smallScreenOnline:{ [weak self] in
                    guard let self else { return false }
                    return self.serial?.portName != nil || self.server?.lastESPRequest.map { Date().timeIntervalSince($0) < 8 } == true
                })
        }
        tab5Window?.setAvailableUpdates(updatesWindow?.availableUpdateCount ?? 0)
        tab5Window?.open()
    }
    private func performBridgeAction(_ action: MacBridgeAction) {
        switch action {
        case .status: showStatus()
        case .cycle: configureCycle()
        case .screenSaver: configureScreenSaver()
        case .mirror: openMirror()
        case .petGallery: openGallery()
        case .deviceInfo: showDeviceInfo()
        case .flash: openFlasher()
        case .espBackup: flashWindow().open(backupOnly:true)
        case .reprovisionLAN: reprovisionLan()
        case .pairingToken: setPairingToken()
        case .copyAddress: copyAddress()
        case .appearance: openAppearance()
        case .espConnection: openESPConnection()
        case .espFallback: testWiFiFallback()
        case .espData, .tab5Data:
            do { _ = try devices.edit(action == .espData ? "esp8266":"tab5",dataOnly:true); updateTitle() } catch { show(UiText.get("app.data_failed"),error.localizedDescription) }
        case .quotaHistory:
            if quotaHistoryWindow == nil { quotaHistoryWindow = MacQuotaHistoryWindow(store:dataStore) }; quotaHistoryWindow?.open()
        case .configuration:
            configurationWindow = MacConfigurationWindow { [weak self] in guard let self else { return }; self.reader.select(MacDisplayPolicy.load().selectedMode); self.updateTitle(); Task { await self.dataService.refreshDue(force:true) } }; configurationWindow?.open()
        case .notifications:
            notificationWindow = MacNotificationWindow(service:notifications); notificationWindow?.open()
        case .permissions: Task { @MainActor in openPermissionSetup() }
        case .runtime: openRuntime()
        case .about: openAbout()
        case .updates:
            openUpdates()
        }
    }
    private func openUpdates(component: String? = nil) {
        prepareUpdateWindow()
        updatesWindow?.open(component: component)
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse,
                                            withCompletionHandler completionHandler: @escaping () -> Void) {
        let identifier = response.notification.request.identifier
        guard response.actionIdentifier == UNNotificationDefaultActionIdentifier,
              identifier.hasPrefix("update_notified_") else {
            completionHandler()
            return
        }
        let component = String(identifier.dropFirst("update_notified_".count))
        DispatchQueue.main.async { [weak self] in
            defer { completionHandler() }
            guard let self else { return }
            if self.updatesWindow == nil { self.pendingUpdateComponent = component }
            else { self.openUpdates(component: component) }
        }
    }

    private func prepareUpdateWindow() {
        guard updatesWindow == nil else { return }
        updatesWindow = MacUpdateWindow(tab5: tab5, registry: devices, espConnection: { [weak self] in
            if let usb = self?.serial?.espUpdate, usb.port != nil, self?.devices.device("esp8266")?.connection != "wifi" {
                return .init(port: usb.port, id: usb.id, firmware: usb.firmware)
            }
            let lan = self?.server?.espUpdateStatus
            return .init(firmware: lan?.firmware, lanOnline: lan?.online == true)
        }, upgradeTools: { [weak self] in
            guard let self, !self.deviceOperationBusy, !self.tab5ToolsBusy else { throw MacTab5Error.busy }
            self.openTab5(); self.tab5Window?.showUpgradeTools()
        }, espTools: { [weak self] url, port, automaticDevice, backupBefore in
            guard let self, !self.deviceOperationBusy, !self.tab5ToolsBusy else { throw MacTab5Error.busy }
            try self.flashWindow().installDownloaded(url, port: port, automaticDevice: automaticDevice, backupBefore: backupBefore)
        }, installDesktop: { [weak self] app, version in
            guard let self, !self.deviceOperationBusy, self.terminationReadiness() == .terminateNow else {
                throw MacTab5Error.busy
            }
            try MacDesktopUpdate.install(app, replacing: Bundle.main.bundleURL, version: version)
            NSApp.terminate(nil)
        })
    }

    private func openRuntime() {
        let window = MacRuntimeWindow(capture:{ [weak self] in
            guard let self else { return "" }; let sample = self.dataStore.snapshot()
            var lines = [MacRuntimePreferences.current.enabled ? UiText.get("app.monitor_on"):UiText.get("app.monitor_off"),self.networkDiagnostics.summary,self.dataStore.systemDiagnostic]
            if let health = self.runtimeHealth.snapshot(metrics:sample.systemMetrics,now:Date(),logicalProcessors:ProcessInfo.processInfo.activeProcessorCount,codexEnabled:self.tab5?.codex.isEnabled ?? false,desktopObserved:self.tab5?.codex.canMutate ?? false,network:self.networkDiagnostics.snapshot()), let checks = health["checks"] as? [[String:Any]] {
                lines += checks.map { "\($0["label"] as? String ?? "")：\($0["summary"] as? String ?? "")\n\($0["detail"] as? String ?? "")" }
            }
            lines.append(self.tab5?.connectionSummary ?? UiText.get("app.tab5_missing")); return lines.joined(separator:"\n\n")
        },reload:{ [weak self] in self?.networkDiagnostics.stop(); self?.networkDiagnostics.start() },
        overviewCapture:{ [weak self] in
            guard let self else { return (nil,nil) }; let metrics = self.dataStore.snapshot().systemMetrics
            return (metrics,self.runtimeHealth.snapshot(metrics:metrics,now:Date(),logicalProcessors:ProcessInfo.processInfo.activeProcessorCount,codexEnabled:self.tab5?.codex.isEnabled ?? false,desktopObserved:self.tab5?.codex.canMutate ?? false,network:self.networkDiagnostics.snapshot()))
        },deviceCapture:{ [weak self] in
            [self?.server?.statusDiagnosticSummary,self?.tab5?.usbDiagnosticSummary,self?.tab5?.voice.diagnostics,self?.tab5?.bleDiagnostics.summary,self?.tab5?.screenPreview.diagnostic,self?.tab5?.computer.mediaDiagnostic,self?.dataStore.musicArtworkDiagnostic,self?.tab5?.assets.coverDiagnostic,self?.tab5?.deviceDiagnosticSummary].compactMap { $0 }.joined(separator:"\n\n")
        },
        deviceImage:{ [weak self] in
            guard let media = self?.dataStore.snapshot() else { return nil }
            return media.musicTab5Cover.flatMap(NSImage.init(data:)) ?? media.musicCover.flatMap { MacPetAnimation.image($0,width:112,height:112) }
        },
        deviceImageCaption:{ [weak self] in
            guard let track = self?.dataStore.snapshot().music, !track.title.isEmpty else { return UiText.get("runtime.cover_empty") }
            return UiText.format("runtime.cover_track",track.title,track.artist,track.album)
        },
        deviceRefresh:{ [weak self] done in guard let tab5 = self?.tab5 else { done(); return }; tab5.refreshDeviceDiagnostics(completion:done) }); runtimeWindow = window; window.open()
    }
    private func openAbout() {
        let version = Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String
        let window = MacAboutWindow.make(version:version,system:ProcessInfo.processInfo.operatingSystemVersionString)
        informationWindows["about"] = window; window.open()
    }
    private var espUSBReady: Bool {
        guard let device = devices.device("esp8266") else { return false }
        return device.enabled && device.connection != "wifi" && serial?.portName != nil &&
            !deviceOperationBusy && !flashSerialStopped
    }
    private var canTestESPFallback: Bool {
        let device = devices.device("esp8266")
        return MacESPConnectionTools.canTest(enabled:device?.enabled == true, mode:device?.connection,
                                              usb:serial?.portName != nil, busy:deviceOperationBusy || flashSerialStopped)
    }

    private func openESPConnection() {
        let tools = MacESPConnectionTools(available: { [weak self] in self?.canTestESPFallback == true },
            details: { [weak self] in self?.showDeviceInfo() },
            test: { [weak self] in self?.testWiFiFallback() })
        let window = MacInformationWindow(UiText.text("app.esp_connection"), subtitle:UiText.text("app.esp_connection_help"), live:true, actions:[
            MacSettingsButton(key:"app.connection_mode") { [weak self] in
                defer { tools.refresh() }
                do { _ = try self?.devices.edit("esp8266") }
                catch { self?.show(UiText.get("app.esp_connection"),error.localizedDescription) }
            },
            MacSettingsButton(key:"app.screensaver_wait") { [weak self] in self?.configureScreenSaver() },
            tools.details,
            MacSettingsButton(key:"app.copy_lan") { [weak self] in self?.copyAddress() },
            MacSettingsButton(key:"app.pairing_token") { [weak self] in self?.setPairingToken() },
            MacSettingsButton(key:"app.provision_lan") { [weak self] in self?.reprovisionLan() },
            MacSettingsButton(key:"app.reset_network") { [weak self] in self?.resetDeviceWiFi() },
            MacSettingsButton(key:"app.discovery_test") { [weak self] in self?.testESPDiscovery() },
            tools.fallback
        ],presentationCapture:{ [weak self] in
            tools.refresh()
            let usb = self?.serial?.portName != nil
            let ip = self?.serial?.deviceHost.flatMap { PrivateIPv4Address.isValid($0) ? $0 : nil }
            return UiText.text("connection.esp_summary",UiText.text(usb ? "tab5.connection.online":"tab5.connection.offline"),ip ?? "—",self?.port ?? 0)
        },capture:{ "" })
        informationWindows["esp-connection"] = window
        window.open()
    }
    private func openAppearance() {
        let window=MacAppearanceWindow(animation:UserDefaults.standard.string(forKey:"weather_animation") ?? "robot",selectAnimation:{ [weak self] id in
            UserDefaults.standard.set(id,forKey:"weather_animation");self?.updateTitle()
        },importAnimation:{ owner,url in
            let asset=try MacPetAssetImporter.loadAnimation(url);try MacPetCache.shared.select(owner,data:asset.data)
        },restore:{ try MacPetCache.shared.restore($0) },action:{ [weak self] id in
            switch id {
            case "gallery":self?.openGallery()
            case "preview":self?.openMirror()
            case "screensaver":self?.configureScreenSaver()
            case "external":self?.importPet()
            case "legacy-pets":self?.importDefaultPets()
            case "legacy-icons":self?.importPageLogos()
            default:break
            }
        });appearanceWindow=window;window.open()
    }
    @objc private func statusClicked() {
        guard let button = statusItem.button else { return }
        if NSApp.currentEvent?.type == .rightMouseUp {
            buildMenu().popUp(positioning: nil, at: NSPoint(x: 0, y: button.bounds.minY), in: button)
        } else {
            Task { @MainActor [weak self] in self?.resumePermissionsOrOpenDeviceCenter() }
        }
    }
    @objc private func openMirror() {
        guard let button=statusItem.button else{return}
        if mirror == nil { mirror=MacMirrorWindow(anchor:button,capture:{[weak self] in self?.reader.capture(extras:self?.dataStore.snapshot() ?? .empty) ?? SessionActivityReader().capture()},resources:{[weak self] in self?.resourceSnapshot() ?? []},select:{[weak self] mode in self?.selectMode(mode)},brightness:{[weak self] level in self?.serial?.sendBrightness(level) ?? false},deviceLanguage:{[weak self] in self?.espDisplayLanguage}) }
        mirror?.open()
    }
    @objc private func openGallery() {
        if gallery == nil {gallery=MacPetGalleryWindow(selectPage:{[weak self] mode in self?.selectMode(mode)})};gallery?.open()
    }
    @objc private func importDefaultPets() {
        let panel=NSOpenPanel();panel.title=UiText.get("app.legacy_pet_picker");panel.canChooseDirectories=true;panel.canChooseFiles=false;panel.allowsMultipleSelection=false
        guard panel.runModal() == .OK,let root=panel.url else{return}
        do {try MacPetCache.shared.importDefaults(from:root);show(UiText.get("app.legacy_pet_imported"),UiText.get("app.legacy_pet_body"))}
        catch {show(UiText.get("app.import_failed"),error.localizedDescription)}
    }
    @objc private func importPageLogos() {
        let panel=NSOpenPanel();panel.title=UiText.get("app.legacy_icon_picker");panel.canChooseDirectories=true;panel.canChooseFiles=false;panel.allowsMultipleSelection=false
        guard panel.runModal() == .OK,let root=panel.url else{return}
        do {try MacPetCache.shared.importLogos(from:root);show(UiText.get("app.icon_imported"),UiText.get("app.icon_imported_body"))}
        catch {show(UiText.get("app.icon_failed"),error.localizedDescription)}
    }
    @objc private func restorePet(_ sender:NSMenuItem) {
        guard let role=sender.representedObject as? String else{return}
        do {try MacPetCache.shared.restore(role);show(UiText.get("app.restored"),UiText.text("app.pet_restored",role).text)}
        catch {show(UiText.get("app.restore_failed"),UiText.get("app.restore_first")+error.localizedDescription)}
    }
    @objc private func configureCycle() {
        espDisplayWindow = MacESPDisplayWindow(policy:MacDisplayPolicy.load(),apply:{ [weak self] policy in
            UserDefaults.standard.set(policy.selectedMode,forKey:"display_mode"); UserDefaults.standard.set(policy.cycleEnabled,forKey:"display_cycle_enabled")
            UserDefaults.standard.set(policy.intervalSeconds,forKey:"display_cycle_interval_seconds"); UserDefaults.standard.set(policy.pages,forKey:"display_cycle_pages")
            if policy.cycleEnabled { self?.reader.signals.acknowledge() }
            MacDisplayPolicy.cycleAnchor = Int64(Date().timeIntervalSince1970)
            self?.screenSaverState.select(policy.selectedMode); self?.reader.select(policy.selectedMode); _ = self?.serial?.sendDisplayMode(policy.selectedMode)
        },brightness:{ [weak self] in self?.serial?.sendBrightness($0) ?? false },read:{ [weak self] done in
            guard let self, !self.deviceOperationBusy else { done(.failure(MacTab5LocalError.invalid(UiText.get("app.brightness_missing")))); return }
            self.deviceOperationBusy = true
            Task { @MainActor in defer { self.deviceOperationBusy = false }; do { done(.success(try await self.deviceLanguageService().fetchInfo())) } catch { done(.failure(error)) } }
        },languageWrite:{ [weak self] value,done in
            guard let self,!self.deviceOperationBusy else { done(.failure(DeviceAdminError.unavailable));return }
            self.deviceOperationBusy=true
            Task { @MainActor in defer { self.deviceOperationBusy=false };do { done(.success(try await self.deviceLanguageService().setDisplayLanguage(value))) } catch { done(.failure(error)) } }
        }); espDisplayWindow?.open()
    }

    @objc private func selectBrightness(_ sender: NSMenuItem) {
        guard let level = sender.representedObject as? Int,
              serial?.sendBrightness(level) == true else {
            show(UiText.get("app.not_sent"), UiText.get("app.usb_handshake"))
            return
        }
    }

    @objc private func toggleMusicAutomation(_ sender: NSMenuItem) {
        let enabled = !UserDefaults.standard.bool(forKey: MacMusicService.enabledKey)
        UserDefaults.standard.set(enabled, forKey: MacMusicService.enabledKey)
        sender.state = enabled ? .on : .off
        if enabled {
            Task { await self.musicService.refreshIfEnabled() }
        } else {
            dataStore.update(music: .empty())
        }
    }

    @objc private func reprovisionLan() {
        guard serial?.provisionLan() == true else {
            show(UiText.get("app.not_provisioned"), UiText.get("app.lan_requirements"))
            return
        }
        show(UiText.get("app.provisioned"), UiText.get("app.provisioned_body"))
    }

    @objc private func showDeviceInfo() {
        let title = UiText.get("connection.esp_details")
        guard espUSBReady, let port = serial?.portName else {
            show(title, UiText.get("connection.esp_offline"))
            return
        }
        deviceOperationBusy = true
        let service = deviceAdminService()
        Task { @MainActor [weak self] in
            defer { self?.deviceOperationBusy = false }
            do {
                let info = try await service.fetchInfo(usbOnly:true)
                guard let self, self.serial?.portName == port, self.devices.enabled("esp8266"),
                      self.devices.device("esp8266")?.connection != "wifi" else { throw DeviceAdminError.unavailable }
                self.show(title,info.connectionDetails)
            } catch {
                self?.show(title,UiText.get("connection.esp_offline"))
            }
        }
    }

    @objc private func resetDeviceWiFi() {
        guard !deviceOperationBusy else { return }
        guard serial?.portName != nil else {
            show(UiText.get("app.cannot_reset"), UiText.get("app.reset_requirements"))
            return
        }
        let alert = NSAlert()
        alert.alertStyle = .critical
        alert.messageText = UiText.get("app.reset_title")
        alert.informativeText = UiText.get("app.reset_body")
        alert.addButton(withTitle: UiText.get("app.reset_action"))
        alert.addButton(withTitle: UiText.get("app.cancel"))
        alert.buttons.first?.keyEquivalent = ""
        alert.buttons.last?.keyEquivalent = "\r"
        guard alert.runModal() == .alertFirstButtonReturn else { return }

        deviceOperationBusy = true
        let service = deviceAdminService()
        Task { @MainActor [weak self] in
            defer { self?.deviceOperationBusy = false }
            do {
                try await service.resetWiFi()
                await MainActor.run { [weak self] in
                    self?.show(UiText.get("app.sent"), UiText.get("app.reset_sent"))
                }
            } catch {
                await MainActor.run { [weak self] in
                    self?.show(UiText.get("app.reset_failed"), error.localizedDescription)
                }
            }
        }
    }

    private func deviceLanguageService() -> DeviceAdminService {
        DeviceAdminService(host:{ [weak self] in self?.serial?.deviceHost ?? UserDefaults.standard.string(forKey:"device_host") },token:PairingTokenStore.read,serial:serial)
    }
    private func deviceAdminService() -> DeviceAdminService {
        DeviceAdminService(host: { [weak self] in self?.serial?.deviceHost },
                           token: PairingTokenStore.read, serial: serial)
    }

    private func testESPDiscovery() {
        guard !deviceOperationBusy, let serial, let espDiscovery else { return }
        deviceOperationBusy = true
        let service = deviceAdminService()
        Task { @MainActor [weak self] in
            defer { self?.deviceOperationBusy = false }
            do { let message = try await MacESPDiscoveryDeviceTest.run(serial:serial,service:service,discovery:espDiscovery); self?.show(UiText.get("app.discovery_ok"),message) }
            catch { self?.show(UiText.get("app.discovery_not_ok"), UiText.get("app.discovery_recovery") + error.localizedDescription) }
        }
    }

    @objc private func testWiFiFallback() {
        guard canTestESPFallback, let serial, let port = serial.portName else { return }
        let alert = NSAlert()
        alert.messageText = UiText.get("tray.fallback_title")
        alert.informativeText = UiText.get("app.fallback_body")
        alert.addButton(withTitle: UiText.get("app.start"))
        alert.addButton(withTitle: UiText.get("app.cancel"))
        guard MacESPConnectionTools.confirm(ready:{ self.canTestESPFallback && serial.portName == port },
                                            ask:{ alert.runModal() == .alertFirstButtonReturn }) else { return }
        deviceOperationBusy = true
        let service = deviceAdminService()
        Task { @MainActor [weak self] in
            defer { serial.resumeTransmission(); self?.deviceOperationBusy = false }
            do {
                try serial.pauseTransmission()
                let before = try await service.fetchInfo()
                guard before.usbActive else { throw DeviceAdminError.unconfirmed }
                try await Task.sleep(nanoseconds: 12_000_000_000)
                let during = try await service.fetchInfo()
                serial.resumeTransmission()
                try await Task.sleep(nanoseconds: 3_000_000_000)
                let after = try await service.fetchInfo()
                let result = DeviceInfo.fallbackPassed(before: before, during: during, after: after)
                self?.show(result ? UiText.get("app.test_ok") : UiText.get("app.test_failed"), result ?
                    UiText.get("app.fallback_confirmed") :
                    UiText.get("app.fallback_recovery"))
            } catch {
                serial.resumeTransmission()
                self?.show(UiText.get("app.test_failed"), error.localizedDescription)
            }
        }
    }

    @objc private func configureScreenSaver() {
        let minutes = NSTextField(string:String(Self.screenSaverMinutes()))
        let form = MacBridgeSettingsForm(UiText.text("app.screensaver"), subtitle:UiText.text("app.screensaver_help"),height:380)
        form.page.field(UiText.text("app.screensaver_minutes"),minutes)
        guard form.run(validating:{ Int(minutes.stringValue).map { (0...1440).contains($0) } == true ? nil:UiText.get("app.screensaver_invalid") }) else { return }
        UserDefaults.standard.set(Int(minutes.stringValue)!,forKey:"screensaver_timeout_minutes")
    }

    @objc private func importPet() {
        let panel = NSOpenPanel()
        panel.title = UiText.get("app.pet_picker")
        panel.allowedContentTypes = [.png, .jpeg, .bmp, .gif]
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        panel.canChooseFiles = true
        guard panel.runModal() == .OK, let url = panel.url else { return }
        let asset: MacPetAsset
        do {
            asset = try MacPetAssetImporter.loadAnimation(url)
        } catch {
            show(UiText.get("app.cannot_import"), error.localizedDescription)
            return
        }
        let licenseName = asset.licenseURL.lastPathComponent
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self else { return }
            do { try MacPetCache.shared.select("claude",data:asset.data);try MacPetCache.shared.select("codex",data:asset.data) }
            catch { DispatchQueue.main.async {self.show(UiText.get("app.pet_failed"),error.localizedDescription)};return }
            let claudeSent = self.serial?.sendResource(kind: .claudePetAnimation, data: asset.data) == true
            let codexSent = self.serial?.sendResource(kind: .codexPetAnimation, data: asset.data) == true
            let sent = claudeSent && codexSent
            let selected = sent && self.serial?.sendDisplayMode("pet") == true
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                if !sent {
                    self.show(UiText.get("app.pet_saved"), UiText.get("app.pet_saved_body"))
                    return
                }
                self.selectMode("pet")
                let detail = selected ? UiText.get("app.pet_sent") : UiText.get("app.pet_sent_not_selected")
                self.show(UiText.get("app.pet_imported"), UiText.text("app.pet_license",detail,licenseName).text)
            }
        }
    }

    private func updateAutomaticScreenSaver(_ snapshot: MacStatusSnapshot) {
        let attention=snapshot.codex.needsInput || snapshot.claude.needsInput || snapshot.domesticActivity?.needsInput == true
        if attention && !lastAttention || snapshot.codex.completionSequence>lastCompletion {wakeUntil=Date().addingTimeInterval(12)}
        lastAttention=attention;lastCompletion=max(lastCompletion,snapshot.codex.completionSequence)
        let aiWorking = snapshot.codex.state == "working" || snapshot.claude.state == "working" || snapshot.gemini?.state == "working" || snapshot.domesticActivity?.state == "working" || Date()<wakeUntil
        guard let mode = screenSaverState.desiredMode(
            idleSeconds: MacIdleTime.seconds(), timeoutMinutes: Self.screenSaverMinutes(),
            aiWorking: aiWorking, musicPlaying: snapshot.music?.playing == true,
            wakeMode: MacDisplayPolicy.load(selected:"auto").resolve(snapshot)) else { return }
        reader.select(mode)
        _ = serial?.sendDisplayMode(mode)
        // This confirms publication, not device acceptance: LAN can consume the same policy.
        screenSaverState.confirm(mode, sent: true)
    }

    private static func screenSaverMinutes(_ defaults: UserDefaults = .standard) -> Int {
        let value = defaults.integer(forKey: "screensaver_timeout_minutes")
        return (0...1440).contains(value) ? value : 0
    }

    @objc private func showStatus() {
        bridgeStatusWindow = MacBridgeStatusWindow(capture:{ [weak self] in self?.bridgeStatus() ?? .init(devices:[],data:[],listener:"服务已停止") },reconnect:{ [weak self] kind,done in
            guard let self, !self.deviceOperationBusy, self.flasher?.busy != true, self.tab5Installer?.busy != true, !self.tab5ToolsBusy else { done(.failure(MacTab5Error.busy)); return }
            self.deviceOperationBusy = true
            DispatchQueue.global(qos:.userInitiated).async {
                if kind == "tab5" { self.tab5USB?.stopAndWait() } else { self.serial?.stopAndWait() }
                DispatchQueue.main.async {
                    defer { self.deviceOperationBusy = false }
                    do {
                        guard let server = self.server else { throw MacTab5LocalError.invalid("LAN 服务未初始化。") }; server.stop(); try server.start()
                        if kind == "tab5" { self.tab5USB?.start(); self.tab5BLE?.setEnabled(false); self.tab5BLE?.setEnabled(UserDefaults.standard.bool(forKey:MacTab5BLE.enabledKey)) } else { self.serial?.start() }
                        done(.success(()))
                    } catch { if kind == "tab5" { self.tab5USB?.start() } else { self.serial?.start() }; done(.failure(error)) }
                }
            }
        }); bridgeStatusWindow?.open()
    }
    private func bridgeStatus() -> MacBridgeStatusView {
        let snapshot = dataStore.snapshot(), registered = (try? devices.file.read()) ?? []
        let rows = registered.map { device -> MacBridgeStatusView.Device in
            if device.kind == "tab5" {
                let state = tab5?.connectionStatus, transport = tab5?.usbActive == true ? "USB" : tab5?.bootTransport ?? "—"
                return .init(kind:device.kind,name:device.name,enabled:device.enabled,state:!device.enabled ? "已停用" : transport == "—" ? "未连接":"在线",transport:transport,firmware:state?.firmware ?? "未知",detail:tab5?.connectionSummary ?? "TAB5 服务未启动")
            }
            let wifi = server?.lastESPRequest.map { Date().timeIntervalSince($0) < 8 } ?? false
            let usb = serial?.portName != nil, transport = usb ? "USB" : wifi ? "Wi-Fi":"—"
            return .init(kind:device.kind,name:device.name,enabled:device.enabled,state:!device.enabled ? "已停用" : transport == "—" ? "未连接":usb ? "USB 已连接":"收到认证请求",transport:transport,firmware:"待设备读取",detail:"USB：\(serial?.portName ?? "未连接")\nWi-Fi：\(wifi ? "最近 8 秒收到认证状态请求":"等待设备请求")\n重新连接会重启所选 USB / 蓝牙及共用 LAN 监听，保留配对与配置。")
        }
        var data:[[String]] = []
        func add(_ label:String,_ source:String,_ date:Date?,_ stale:Bool,provider:String? = nil) {
            let enabled = registered.contains { $0.enabled && $0.sources.contains(source) && (provider == nil || $0.providers.contains(provider!)) }
            data.append([label,!enabled ? "未启用":date == nil ? "暂无数据":stale ? "旧缓存":"数据可用",date.map { DateFormatter.localizedString(from:$0,dateStyle:.short,timeStyle:.medium) } ?? "—"])
        }
        add("天气","weather",snapshot.weather?.updatedAt,snapshot.weather?.stale ?? true); add("股票","stocks",snapshot.stocks?.updatedAt,snapshot.stocks?.stale ?? true)
        add("Codex 额度","quotas",snapshot.quotas?.codex?.updatedAt,snapshot.quotas?.codex?.stale ?? true); add("Claude 额度","quotas",snapshot.quotas?.claude?.updatedAt,snapshot.quotas?.claude?.stale ?? true)
        for (id,name) in MacDeviceRegistry.providers { let value = snapshot.domesticQuotas?[id]; add(name+" 额度","quotas",value?.updatedAt,value?.stale ?? true,provider:id) }
        add("音乐","music",snapshot.music?.updatedAt,snapshot.music.map { Date().timeIntervalSince($0.updatedAt) > 3 } ?? true)
        add("系统状态","system",snapshot.systemMetrics?.updatedAt,snapshot.systemMetrics.map { Date().timeIntervalSince($0.updatedAt) > 8 } ?? true)
        return .init(devices:rows,data:data,listener:server?.boundPort.map { "LAN 已监听：\($0)" } ?? "LAN 未就绪")
    }

    @objc private func configureDataSources() { editDataSources(selectedTab: 0) }
    @objc private func configureStocks() {
        stocksWindow = MacStocksWindow(quotes:dataStore.snapshot().stocks?.quotes ?? []) { [weak self] in guard let self else { return }; Task { await self.dataService.refreshDue(force: true) } }
        stocksWindow?.open()
    }
    private func editDataSources(selectedTab: Int) {
        let editor = MacDataSettingsForm(MacDataPreferences.load(), selectedTab: selectedTab, standalone: true, preview:{ [dataService] preferences,key in try await dataService.previewWeather(preferences,draftKey:key) })
        var preferences: MacDataPreferences?
        guard editor.form.run(validating: {
            do {
                let value = try editor.preferences()
                if value.automaticLocation {
                    try MainActor.assumeIsolated { try MacWeatherLocation.shared.requireAuthorization() }
                }
                if value.weatherProvider == "qweather" {
                    if !editor.weatherKey.stringValue.isEmpty {
                        try MacWeatherCredentialStore.shared.save(editor.weatherKey.stringValue, host: value.qweatherHost)
                        UserDefaults.standard.set(UUID().uuidString, forKey: "qweather_key_revision")
                    }
                    _ = try MacWeatherCredentialStore.shared.read(host:value.qweatherHost)
                }
                editor.weatherKey.stringValue = ""; preferences = value; return nil
            } catch { return error.localizedDescription }
        }), let preferences else { return }
        preferences.save()
        Task { await self.dataService.refreshDue(force: true, weatherReason: .settings) }
        show(UiText.get("app.saved"), UiText.get("app.weather_saved"))
    }
    private func prepareDomesticQuotas() {
        if domesticQuotaWindow == nil { domesticQuotaWindow = MacDomesticQuotaWindow(service:domesticQuotaService,store:dataStore,collection:devices.quotaCollection,refreshLocal:{ [weak self] in guard let self else { return }; Task { await self.quotaService.refresh() } }) }
    }
    @objc private func openDomesticQuotas() {
        prepareDomesticQuotas()
        domesticQuotaWindow?.open()
    }

    @objc private func setPairingToken() {
        let form = MacBridgeSettingsForm(UiText.text("app.token_title"), subtitle: UiText.text("app.token_help"), height: 380)
        let field = NSSecureTextField(); UiText.placeholder(field,"app.token_placeholder")
        form.page.field(UiText.text("app.token_field"), field)
        guard form.run(validating: { field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).utf8.count >= 32 ? nil : UiText.get("app.token_invalid") }) else { return }
        let token = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        do {
            try PairingTokenStore.save(token)
            let provisioned = serial?.provisionLan() == true
            show(UiText.get("app.saved"), provisioned ? UiText.get("app.token_saved_sent") :
                    UiText.get("app.token_saved"))
        }
        catch { show(UiText.get("app.save_failed"), UiText.get("app.keychain_error")) }
    }

    @objc private func copyAddress() {
        let address = LocalNetworkIdentity.privateIPv4() ?? "127.0.0.1"
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString("http://\(address):\(port)/status", forType: .string)
    }

    @objc private func quit() { NSApp.terminate(nil) }

    private func show(_ title: String, _ message: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        alert.runModal()
    }
}
