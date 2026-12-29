import AppKit

final class MacTab5Window: NSWindowController, NSWindowDelegate, NSTabViewDelegate {
    private let service: MacTab5Service
    private let usb: MacTab5USB
    private let canBegin: () -> Bool
    private let changeBluetooth: (Bool) -> Void
    private let install: () -> Void
    private let configureWeather: () -> Void
    private let configureStocks: () -> Void
    private let configureQuotas: () -> Void
    private let dataStatus: () -> String
    private let bridgeAction: (MacBridgeAction) -> Void
    private let smallScreenStatus: () -> String
    private let smallScreenOnline: () -> Bool
    private let uiDefaults: UserDefaults
    private let readStartup: () -> Bool, writeStartup: (Bool) throws -> Void
    private let presentationOnly:Bool
    private let dataNote = NSTextField(wrappingLabelWithString: "")
    private let deviceState = NSTextField(wrappingLabelWithString: "")
    private let smallScreenState = NSTextField(wrappingLabelWithString: "")
    private let transports = (0..<3).map { _ in NSTextField(labelWithString: "") }
    private let pages = NSTabView()
    private let deviceContent = NSView()
    private let overview = MacBridgeSettingsPage()
    private let smallScreen = MacBridgeSettingsPage()
    private let emptyDevices = MacBridgeSettingsPage()
    private let tab5Title = MacBridgeSettingsStyle.label("M5Stack TAB5",size:23,weight:.semibold)
    private let espTitle = MacBridgeSettingsStyle.label(UiText.get("desktop.esp8266_display"),size:23,weight:.semibold)
    private let accounts = MacBridgeSettingsPage()
    private let bridge = MacBridgeSettingsPage()
    private var deviceButtons: [NSButton] = []
    private var tabButtons: [NSButton] = []
    private var selectedDevice = 0
    private let result = NSTextField(wrappingLabelWithString: "")
    private var actions: [NSButton] = []
    private var timer: Timer?
    private var tools: MacTab5ToolsWindow?
    private var features: MacTab5FeaturesWindow?
    private var voiceSettings: MacVoiceSettingsWindow?
    private var birthdayWindow: MacBirthdayWindow?, agendaWindow: MacAgendaWindow?, pinsWindow: MacTaskPinsWindow?
    private var galleryBrowser: MacGalleryBrowser?, computerWindow: MacComputerWindow?
    private let registry: MacDeviceRegistry?
    private let startup = NSButton(checkboxWithTitle: UiText.get("desktop.launch_at_login"), target: nil, action: nil)
    private(set) var busy = false

    init(service: MacTab5Service, usb: MacTab5USB, canBegin: @escaping () -> Bool = { true }, changeBluetooth: @escaping (Bool) -> Void = { _ in }, install: @escaping () -> Void = {}, configureWeather: @escaping () -> Void = {}, configureStocks: @escaping () -> Void = {}, configureQuotas: @escaping () -> Void = {}, dataStatus: @escaping () -> String = { "" }, bridgeAction: @escaping (MacBridgeAction) -> Void = { _ in }, smallScreenStatus: @escaping () -> String = { UiText.get("desktop.usb_not_connected") }, registry: MacDeviceRegistry? = nil, smallScreenOnline: @escaping () -> Bool = { false }, uiDefaults: UserDefaults = .standard, readStartup:@escaping () -> Bool = { MacLoginItem.enabled }, writeStartup:@escaping (Bool) throws -> Void = { try MacLoginItem.setEnabled($0) }, presentationOnly:Bool=false) {
        self.uiDefaults = uiDefaults;self.readStartup=readStartup;self.writeStartup=writeStartup;self.presentationOnly=presentationOnly
        self.registry = registry; self.smallScreenOnline = smallScreenOnline
        self.service = service; self.usb = usb; self.canBegin = canBegin; self.changeBluetooth = changeBluetooth; self.install = install
        self.configureWeather = configureWeather; self.configureStocks = configureStocks; self.configureQuotas = configureQuotas; self.dataStatus = dataStatus
        self.bridgeAction = bridgeAction; self.smallScreenStatus = smallScreenStatus
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 920, height: 620),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        super.init(window: window)
        window.title = UiText.get("desktop.ai_bot_device_center"); window.delegate = self
        window.contentMinSize = NSSize(width: 820, height: 500); window.center()
        let content = window.contentView!
        let navigation = NSStackView(); navigation.spacing = 8
        navigation.translatesAutoresizingMaskIntoConstraints = false; content.addSubview(navigation)
        for (index, title) in [UiText.get("nav.my_devices"), UiText.get("nav.accounts"), UiText.get("nav.bridge_settings")].enumerated() {
            let button = MacBridgeNavigationButton(title: title, target: self, action: #selector(selectTab(_:)))
            button.tag = index; button.setButtonType(.pushOnPushOff); button.isBordered = false
            button.state = index == 0 ? .on : .off
            button.widthAnchor.constraint(equalToConstant: 170).isActive = true
            button.heightAnchor.constraint(equalToConstant: 36).isActive = true
            navigation.addArrangedSubview(button); tabButtons.append(button)
        }
        pages.identifier = NSUserInterfaceItemIdentifier("bridge-pages")
        pages.tabViewType = .noTabsNoBorder; pages.delegate = self
        pages.translatesAutoresizingMaskIntoConstraints = false; content.addSubview(pages)
        result.identifier = NSUserInterfaceItemIdentifier("tab5-operation-result")
        result.textColor = .secondaryLabelColor; result.font = .systemFont(ofSize: 12)
        result.translatesAutoresizingMaskIntoConstraints = false; content.addSubview(result)
        NSLayoutConstraint.activate([
            pages.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            pages.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            navigation.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 16),
            navigation.topAnchor.constraint(equalTo: content.topAnchor, constant: 12),
            pages.topAnchor.constraint(equalTo: navigation.bottomAnchor, constant: 12),
            pages.bottomAnchor.constraint(equalTo: result.topAnchor, constant: -12),
            result.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 24),
            result.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -24),
            result.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -14),
            result.heightAnchor.constraint(greaterThanOrEqualToConstant: 18)
        ])
        buildDevicesPage()
        buildOverview(); buildSmallScreenPage()
        buildSharedPages()
        UiText.bind(self) { controller in
            controller.window?.title = UiText.get("desktop.ai_bot_device_center")
            let keys = ["nav.my_devices", "nav.accounts", "nav.bridge_settings"]
            for (index, button) in controller.tabButtons.enumerated() { button.title = UiText.get(keys[index]); button.needsDisplay = true }
            controller.startup.title = UiText.get("desktop.launch_at_login")
            if controller.deviceButtons.count > 1 { controller.deviceButtons[1].title = UiText.get("desktop.esp8266_display"); controller.deviceButtons[1].needsDisplay = true }
            controller.setAvailableUpdates(controller.availableUpdateCount)
            controller.refreshStatus()
        }
        if let registry, registry.device("tab5") == nil, registry.device("esp8266") != nil { selectedDevice = 1 }
        showDevicePage(selectedDevice == 0 ? overview:smallScreen)
        refreshStatus()
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.refreshStatus() }
    }

    private func addTab(_ title: String, id: String, view: NSView) {
        let tab = NSTabViewItem(identifier: id); tab.label = title; tab.view = view; pages.addTabViewItem(tab)
    }
    private func addTabKey(_ key: String, id: String, view: NSView) {
        addTab(UiText.get(key), id: id, view: view)
        if let tab = pages.tabViewItems.last { UiText.bind(tab) { $0.label = UiText.get(key) } }
    }
    private func headingKey(_ key: String, size: CGFloat = 15) -> NSTextField {
        let label = heading(UiText.get(key), size: size); UiText.bind(label) { $0.stringValue = UiText.get(key) }; return label
    }
    private func noteKey(_ key: String) -> NSTextField {
        let label = note(UiText.get(key)); UiText.bind(label) { $0.stringValue = UiText.get(key) }; return label
    }
    private func cardKeys(_ title: String, _ detail: String, id: String, _ selector: Selector) -> MacBridgeActionCard {
        let button = card(UiText.get(title), UiText.get(detail), id: id, selector)
        UiText.bind(button) { $0.setCaption(UiText.get(title)); $0.setDetail(UiText.get(detail)) }; return button
    }
    private func commonCardKeys(_ title: String, _ detail: String, id: String, _ action: MacBridgeAction) -> MacBridgeActionCard {
        let button = commonCard(UiText.get(title), UiText.get(detail), id: id, action)
        UiText.bind(button) { $0.setCaption(UiText.get(title)); $0.setDetail(UiText.get(detail)) }; return button
    }

    private func buildDevicesPage() {
        let body = NSView(); addTabKey("nav.my_devices", id: "devices", view: body)
        let sidebar = NSVisualEffectView(); sidebar.material = .sidebar; sidebar.blendingMode = .withinWindow
        sidebar.translatesAutoresizingMaskIntoConstraints = false; body.addSubview(sidebar)
        deviceContent.translatesAutoresizingMaskIntoConstraints = false; body.addSubview(deviceContent)
        let list = NSStackView(); list.orientation = .vertical; list.alignment = .leading; list.spacing = 8
        list.translatesAutoresizingMaskIntoConstraints = false; sidebar.addSubview(list)
        let title = noteKey("desktop.devices"); list.addArrangedSubview(title)
        for (index, title) in ["M5Stack TAB5", UiText.get("desktop.esp8266_display")].enumerated() {
            let button = MacBridgeNavigationButton(title: title, target: self, action: #selector(selectDevice(_:)))
            button.tag = index; button.identifier = NSUserInterfaceItemIdentifier(index == 0 ? "device-tab5" : "device-esp8266")
            button.setButtonType(.pushOnPushOff); button.isBordered = false
            button.alignment = .left; button.font = .systemFont(ofSize: 13, weight: .medium)
            button.state = index == 0 ? .on : .off
            list.addArrangedSubview(button); button.widthAnchor.constraint(equalTo: list.widthAnchor).isActive = true
            button.heightAnchor.constraint(equalToConstant: 40).isActive = true; deviceButtons.append(button)
        }
        let connect = NSButton(title: UiText.get("desktop.add_device"), target: self, action: #selector(addDevice))
        UiText.bind(connect) { $0.title = UiText.get("desktop.add_device") }
        connect.identifier = NSUserInterfaceItemIdentifier("connect-device")
        connect.translatesAutoresizingMaskIntoConstraints = false; sidebar.addSubview(connect)
        NSLayoutConstraint.activate([
            sidebar.leadingAnchor.constraint(equalTo: body.leadingAnchor), sidebar.topAnchor.constraint(equalTo: body.topAnchor),
            sidebar.bottomAnchor.constraint(equalTo: body.bottomAnchor), sidebar.widthAnchor.constraint(equalToConstant: 164),
            deviceContent.leadingAnchor.constraint(equalTo: sidebar.trailingAnchor), deviceContent.trailingAnchor.constraint(equalTo: body.trailingAnchor),
            deviceContent.topAnchor.constraint(equalTo: body.topAnchor), deviceContent.bottomAnchor.constraint(equalTo: body.bottomAnchor),
            list.leadingAnchor.constraint(equalTo: sidebar.leadingAnchor, constant: 12), list.trailingAnchor.constraint(equalTo: sidebar.trailingAnchor, constant: -12),
            list.topAnchor.constraint(equalTo: sidebar.topAnchor, constant: 20),
            connect.leadingAnchor.constraint(equalTo: sidebar.leadingAnchor, constant: 12), connect.trailingAnchor.constraint(equalTo: sidebar.trailingAnchor, constant: -12),
            connect.bottomAnchor.constraint(equalTo: sidebar.bottomAnchor, constant: -16)
        ])
        emptyDevices.headingKey("desktop.connect_your_first_device",subtitleKey:"desktop.connect_a_tab5_or_esp8266_display_with_a_usb_data_cable")
        let emptyAdd = NSButton(title:UiText.get("desktop.add_device"),target:self,action:#selector(addDevice))
        UiText.bind(emptyAdd) { $0.title = UiText.get("desktop.add_device") }; emptyDevices.add(emptyAdd)
        for (id, page) in [("tab5-overview", overview), ("esp8266-overview", smallScreen), ("empty-devices",emptyDevices)] {
            page.identifier = NSUserInterfaceItemIdentifier(id); page.translatesAutoresizingMaskIntoConstraints = false
            deviceContent.addSubview(page)
            NSLayoutConstraint.activate([page.leadingAnchor.constraint(equalTo: deviceContent.leadingAnchor), page.trailingAnchor.constraint(equalTo: deviceContent.trailingAnchor), page.topAnchor.constraint(equalTo: deviceContent.topAnchor), page.bottomAnchor.constraint(equalTo: deviceContent.bottomAnchor)])
        }
    }

    private func buildOverview() {
        overview.add(deviceHeading(tab5Title))
        deviceState.font = .systemFont(ofSize: 12); deviceState.textColor = .secondaryLabelColor; overview.add(deviceState)
        let row = NSStackView(); row.distribution = .fillEqually; row.spacing = 12
        for (index, title) in ["USB", "Wi-Fi", UiText.get("desktop.bluetooth")].enumerated() {
            let column = NSStackView(); column.orientation = .vertical; column.alignment = .leading; column.spacing = 6
            column.addArrangedSubview(index == 2 ? noteKey("desktop.bluetooth") : note(title)); column.addArrangedSubview(transports[index])
            transports[index].font = .systemFont(ofSize: 12)
            transports[index].maximumNumberOfLines = 1
            transports[index].lineBreakMode = .byTruncatingTail
            transports[index].setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            transports[index].widthAnchor.constraint(equalTo: column.widthAnchor).isActive = true
            row.addArrangedSubview(column)
        }
        overview.add(row)
        overview.addCards([
            cardKeys("desktop.display_settings", "desktop.adjust_brightness_and_sound", id: "tab5-display", #selector(editDisplay)),
            commonCardKeys("desktop.data_settings", "desktop.choose_data_sources", id: "tab5-data", .tab5Data),
            cardKeys("desktop.connection_settings", "desktop.wi_fi_and_usb", id: "tab5-connect", #selector(showConnection)),
            cardKeys("desktop.voice_settings", "desktop.configure_voice_and_microphone", id: "tab5-voice", #selector(openVoice)),
            cardKeys("desktop.calendar_and_birthdays", "desktop.configure_calendar_and_reminders", id: "birthday-settings", #selector(openBirthdays)),
            cardKeys("desktop.events_and_reminders", "desktop.manage_events_and_reminders", id: "agenda", #selector(openAgenda)),
            cardKeys("desktop.computer_control", "desktop.favorite_apps_and_folders", id: "computer-control", #selector(openFeatures)),
            cardKeys("desktop.screensaver_gallery", "desktop.browse_paintings_and_calligraphy", id: "gallery-browser", #selector(openGalleryBrowser)),
            cardKeys("desktop.pinned_tasks", "desktop.prioritize_pinned_tasks", id: "task-pins", #selector(openPins))
        ])
        overview.add(noteKey("devices.display_confirmation_hint"))
    }

    private func buildSmallScreenPage() {
        smallScreen.add(deviceHeading(espTitle))
        smallScreenState.font = .systemFont(ofSize: 12); smallScreenState.textColor = .secondaryLabelColor; smallScreen.add(smallScreenState)
        smallScreen.addCards([
            commonCardKeys("desktop.display_settings", "desktop.choose_rotation_pages_order_and_interval", id: "esp8266-cycle", .cycle),
            commonCardKeys("desktop.data_settings", "desktop.choose_data_sources", id: "esp8266-data", .espData),
            commonCardKeys("desktop.connection_settings", "desktop.usb_wi_fi_fallback_and_pairing_token", id: "esp8266-connect", .espConnection),
            commonCardKeys("desktop.appearance", "desktop.weather_companion_and_character_animations", id: "esp8266-appearance", .appearance)
        ])
    }

    private var updateCard: MacBridgeActionCard?
    private var availableUpdateCount = 0

    func setAvailableUpdates(_ count: Int) {
        availableUpdateCount = count
        updateCard?.setUpgradeAvailable(count > 0)
        updateCard?.setDetail(count > 0 ? UiText.format("updates.available", count) : UiText.get("desktop.check_software_firmware_and_gallery_updates"))
    }

    private func buildSharedPages() {
        addTabKey("nav.accounts", id: "accounts", view: accounts)
        accounts.add(headingKey("nav.accounts", size: 23))
        accounts.add(noteKey("desktop.manage_weather_stocks_and_model_quotas_provided_by_this_mac"))
        accounts.addCards([
            cardKeys("desktop.model_accounts", "desktop.authorization_for_claude_codex_and_other_model_providers", id: "account-quotas", #selector(openQuotas)),
            cardKeys("desktop.weather_location", "desktop.city_location_and_weather_source", id: "account-weather-stocks", #selector(openWeather)),
            cardKeys("desktop.watchlist", "desktop.manage_stocks_and_indices_you_follow", id: "account-stocks", #selector(openStocks)),
            commonCardKeys("desktop.quota_history", "desktop.7_30_day_quota_charts_and_details", id: "quota-trend", .quotaHistory)
        ])
        accounts.add(headingKey("desktop.data_updates")); dataNote.font = .systemFont(ofSize: 12); dataNote.textColor = .secondaryLabelColor; accounts.add(dataNote)
        addTabKey("nav.bridge_settings", id: "bridge-settings", view: bridge)
        bridge.add(headingKey("nav.bridge_settings", size: 23))
        bridge.add(noteKey("desktop.view_bridge_status_local_network_connections_and_help"))
        startup.state = readStartup() ? .on : .off; startup.target = self; startup.action = #selector(toggleStartup); bridge.add(startup)
        bridge.add(MacUiLanguageControl(defaults: uiDefaults))
        let status = commonCardKeys("desktop.service_status", "desktop.view_status_data_updates_and_connections", id: "bridge-status", .status)
        let updates = commonCardKeys("desktop.software_and_firmware", "desktop.check_software_firmware_and_gallery_updates", id: "updates", .updates)
        updateCard = updates
        bridge.addCards([
            status,
            updates,
            commonCardKeys("desktop.configuration_backup", "desktop.back_up_preview_and_restore_selected_settings", id: "configuration-backup", .configuration),
            commonCardKeys("desktop.notifications", "desktop.task_quota_and_runtime_notifications_and_quiet_hours", id: "notifications", .notifications),
            commonCardKeys("desktop.system_permissions", "desktop.location_voice_notifications_and_automation", id: "system-permissions", .permissions),
            commonCardKeys("desktop.runtime_monitoring", "desktop.system_sampling_connections_and_network_diagnostics", id: "runtime-health", .runtime),
            commonCardKeys("desktop.about", "desktop.version_licenses_and_help", id: "about", .about)
        ])
    }

    private func card(_ title: String, _ detail: String, id: String, _ selector: Selector) -> MacBridgeActionCard {
        let button = MacBridgeActionCard(title, detail, id: id) { [weak self] in
            guard let self else { return }; _ = self.perform(selector)
        }
        actions.append(button); return button
    }
    private func commonCard(_ title: String, _ detail: String, id: String, _ action: MacBridgeAction) -> MacBridgeActionCard {
        let button = MacBridgeActionCard(title, detail, id: id) { [weak self] in self?.bridgeAction(action) }
        actions.append(button); return button
    }
    @objc private func selectDevice(_ sender: NSButton) {
        selectedDevice = sender.tag
        showDevicePage(selectedDevice == 0 ? overview : smallScreen)
    }
    @objc private func selectTab(_ sender: NSButton) {
        pages.selectTabViewItem(at: sender.tag)
        tabView(pages, didSelect: pages.selectedTabViewItem)
    }
    func tabView(_ tabView: NSTabView, didSelect tabViewItem: NSTabViewItem?) {
        let selected = tabViewItem.map { tabView.indexOfTabViewItem($0) } ?? 0
        for button in tabButtons { button.state = button.tag == selected ? .on : .off }
    }
    private func showDevicePage(_ page: MacBridgeSettingsPage) {
        let effective = registry != nil && registry?.device(selectedDevice == 0 ? "tab5":"esp8266") == nil ? emptyDevices:page
        for candidate in [overview, smallScreen, emptyDevices] { candidate.isHidden = candidate !== effective }
        for button in deviceButtons { button.state = button.tag == selectedDevice ? .on : .off }
        refreshStatus()
    }
    @objc private func showOverview() { selectedDevice = 0; showDevicePage(overview) }
    @objc private func showConnection() { openTools() }
    deinit { timer?.invalidate() }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func openWeather() { configureWeather() }
    @objc private func openStocks() { configureStocks() }
    @objc private func openQuotas() { configureQuotas() }
    func open() { refreshStatus(); showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true) }
    func openDeviceShortcut(kind: String, action: String) {
        guard registry?.enabled(kind) == true, !busy, canBegin() else { return }
        pages.selectTabViewItem(at: 0)
        selectedDevice = kind == "tab5" ? 0 : 1
        showDevicePage(selectedDevice == 0 ? overview : smallScreen)
        if kind == "esp8266" {
            switch action {
            case "cycle": bridgeAction(.cycle)
            case "appearance": bridgeAction(.appearance)
            case "data": bridgeAction(.espData)
            case "legacy-settings": bridgeAction(.espConnection)
            default: break
            }
        } else if kind == "tab5" {
            switch action {
            case "gallery-browser": openGalleryBrowser()
            case "voice": openVoice()
            case "birthday-settings": openBirthdays()
            case "computer-control": openFeatures()
            case "data": bridgeAction(.tab5Data)
            case "tab5": showConnection()
            default: break
            }
        }
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if busy { UiText.bind(result) { $0.stringValue = UiText.get("desktop.waiting_for_device_confirmation_complete_the_operation_before_closing") } }
        return !busy
    }
    private func heading(_ text: String, size: CGFloat = 15) -> NSTextField {
        let label = NSTextField(labelWithString: text); label.font = .systemFont(ofSize: size, weight: .semibold); return label
    }
    private func note(_ text: String) -> NSTextField {
        let label = NSTextField(wrappingLabelWithString: text); label.font = .systemFont(ofSize: 12); label.textColor = .secondaryLabelColor
        return label
    }
    private func setBusy(_ value: Bool, message: String) {
        busy = value; refreshStatus()
        result.stringValue = message
    }
    private func refreshStatus() {
        if let registry {
            tab5Title.stringValue = registry.device("tab5")?.name ?? "M5Stack TAB5"; espTitle.stringValue = registry.device("esp8266")?.name ?? UiText.get("desktop.esp8266_display")
            for button in deviceButtons {
                let kind = button.tag == 0 ? "tab5" : "esp8266", device = registry.device(button.tag == 0 ? "tab5" : "esp8266")
                button.isHidden = device == nil
                button.title = device.map { $0.name + ($0.enabled ? "" : UiText.get("devices.disabled_suffix")) } ?? kind
            }
        }
        for button in actions {
            let id = button.identifier?.rawValue ?? ""
            let kind = id.hasPrefix("esp8266-") ? "esp8266" : ["tab5-display","tab5-voice","birthday-settings","agenda","computer-control","gallery-browser","task-pins","tab5-data","tab5-connect"].contains(id) ? "tab5":nil
            button.isEnabled = !busy && (kind.map { registry?.enabled($0) ?? true } ?? true)
        }
        let status = service.connectionStatus
        deviceState.stringValue = (registry?.device("tab5")?.enabled == false ? UiText.get("devices.disabled_state") : MacDeviceStatusText.status(status.device)) + UiText.get("devices.firmware_suffix") + MacDeviceStatusText.firmware(status.reportedFirmware) + MacDeviceStatusText.status(status.confirmation)
        let usbSummary = status.usb.hasPrefix("USB 未确认") || status.usb.hasPrefix("USB 操作未确认")
            ? UiText.get("desktop.disconnected_waiting_to_reconnect") : status.usb.replacingOccurrences(of: "USB ", with: "")
        for (index, text) in [usbSummary, status.wifi, status.bluetooth].enumerated() {
            transports[index].stringValue = MacDeviceStatusText.status(text)
            transports[index].toolTip = MacDeviceStatusText.status([status.usb, status.wifi, status.bluetooth][index])
        }
        smallScreenState.stringValue = registry?.device("esp8266")?.enabled == false ? UiText.get("devices.disabled_state") : smallScreenStatus()
        dataNote.stringValue = dataStatus()
        result.preferredMaxLayoutWidth = max(1, (window?.contentView?.bounds.width ?? 900) - 48)
        window?.contentView?.layoutSubtreeIfNeeded()
        for page in [overview, smallScreen, accounts, bridge] where !page.isHidden { page.fitDocument() }
        if presentationOnly,let content=window?.contentView {
            func restrict(_ view:NSView) {
                if let control=view as? NSControl { control.isEnabled=control is MacBridgeNavigationButton || control.identifier?.rawValue=="ui-language-choice" || ["about","bridge-status"].contains(control.identifier?.rawValue ?? "") }
                view.subviews.forEach(restrict)
            }
            restrict(content)
        }
    }
    func windowDidResize(_ notification: Notification) { refreshStatus() }
    @objc private func openGuide() { if let url = Bundle.main.url(forResource: "MAC-TAB5-CANDIDATE", withExtension: "md") { _ = NSWorkspace.shared.open(url) } }
    var toolsBusy: Bool { tools?.busy == true }
    @objc private func openFeatures() {
        computerWindow = MacComputerWindow(service: service, music: { [weak self] in self?.openFeature(.music) }); computerWindow?.open()
    }
    @objc private func openVoice() {
        if voiceSettings?.window?.isVisible != true { voiceSettings = MacVoiceSettingsWindow(service: service) }
        voiceSettings?.open()
    }
    @objc private func openCodex() { openFeature(.codex) }
    @objc private func openMusic() { openFeature(.music) }
    private func openFeature(_ section: MacTab5FeaturesWindow.Section) {
        features = MacTab5FeaturesWindow(service: service, focusSection: section); features?.open(section: section)
    }
    @objc private func openBirthdays() { if birthdayWindow == nil { birthdayWindow = MacBirthdayWindow(store: service.birthdays) }; birthdayWindow?.open() }
    @objc private func openAgenda() { if agendaWindow == nil { agendaWindow = MacAgendaWindow(store: service.agenda) }; agendaWindow?.open() }
    @objc private func openPins() { pinsWindow = MacTaskPinsWindow(codex: service.codex, permissions: { [weak self] in self?.openCodex() }); pinsWindow?.open() }
    @objc private func openGalleryBrowser() {
        if galleryBrowser == nil { galleryBrowser = MacGalleryBrowser(gallery: service.gallery) }
        galleryBrowser?.open()
    }
    @objc private func toggleStartup() {
        do { try writeStartup(startup.state == .on);UiText.set(result,UiText.text(readStartup() ? "desktop.enabled":"startup.disabled_state")) }
        catch { let detail=error.localizedDescription;UiText.bind(result) { $0.stringValue=UiText.get("desktop.could_not_update_launch_at_login")+detail } }
        startup.state=readStartup() ? .on:.off
    }
    @objc private func addDevice() {
        guard let registry else { return }
        let kinds = ["tab5","esp8266"].filter { registry.device($0) == nil }
        guard !kinds.isEmpty else { UiText.bind(result) { $0.stringValue = UiText.get("desktop.one_device_of_each_model_is_supported_both_models_have_already_been_added") }; return }
        let form = MacBridgeSettingsForm(UiText.get("devices.add_title"), subtitle: UiText.get("desktop.add_one_device_of_each_model_then_configure_its_usb_connection"), height: 380)
        let kind = MacSettingsControls.popup(kinds.map { $0 == "tab5" ? "M5Stack TAB5" : UiText.get("desktop.esp8266_display") }); form.page.field(UiText.get("desktop.device_model"), kind)
        form.page.add(noteKey("devices.install_hint"))
        guard form.run(validating: { do { let value = kinds[kind.indexOfSelectedItem]; try registry.add(value, hardwareID: value == "tab5" ? self.service.currentPairing?.deviceId : nil); return nil } catch { return error.localizedDescription } }) else { return }
        selectedDevice = kinds[kind.indexOfSelectedItem] == "tab5" ? 0 : 1; showDevicePage(selectedDevice == 0 ? overview : smallScreen); if selectedDevice == 0 { openTools(page:.usbPairing) }
    }
    @objc private func manageDevice(_ sender: NSButton) {
        let menu = managementMenu(for:selectedDevice == 0 ? "tab5":"esp8266")
        menu.popUp(positioning:nil,at:NSPoint(x:0,y:sender.bounds.height),in:sender)
    }
    func managementMenu(for kind:String) -> NSMenu {
        let menu = NSMenu(); menu.autoenablesItems = false
        let enabled = registry?.device(kind)?.enabled ?? true
        func add(_ title:String,_ action:Selector,allowed:Bool = true) {
            let item = NSMenuItem(title:title,action:action,keyEquivalent:""); item.target = self; item.isEnabled = allowed && !busy && canBegin(); menu.addItem(item)
        }
        add(UiText.get("desktop.rename"),#selector(renameDevice)); add(enabled ? UiText.get("desktop.disable_device"):UiText.get("desktop.enable_device"),#selector(toggleDevice))
        menu.addItem(.separator())
        add(UiText.get("tab5.connection.upgrade"),kind == "tab5" ? #selector(tab5Upgrade) : #selector(deviceUpgrade),allowed:enabled)
        if kind == "esp8266" {
            add(UiText.get("flash.backup"),#selector(deviceBackup),allowed:enabled)
        }
        menu.addItem(.separator()); add(UiText.get("desktop.remove_device"),#selector(removeDevice)); return menu
    }
    @objc private func renameDevice() {
        guard let registry,var device = registry.device(selectedDevice == 0 ? "tab5":"esp8266") else { return }
        let form = MacBridgeSettingsForm(UiText.get("desktop.rename_device"),subtitle:"",width:420,height:240)
        form.window?.contentMinSize = NSSize(width:420,height:240)
        let name = NSTextField(string:device.name); form.page.field(UiText.get("desktop.device_name"),name)
        if form.run(validating:{
            device.name = name.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
            do { try registry.update(device); return nil } catch { return error.localizedDescription }
        }) { refreshStatus() }
    }
    @objc private func toggleDevice() {
        guard !busy,canBegin(),let registry,var device = registry.device(selectedDevice == 0 ? "tab5":"esp8266") else { return }
        device.enabled.toggle()
        do { try registry.update(device); refreshStatus(); result.stringValue = device.enabled ? UiText.get("desktop.device_enabled"):UiText.get("desktop.device_disabled_settings_and_pairing_are_retained") } catch { result.stringValue = error.localizedDescription }
    }
    private func canManage(_ kind:String) -> Bool {
        selectedDevice == (kind == "tab5" ? 0 : 1) && (registry == nil || registry?.device(kind)?.enabled == true) && !busy && canBegin()
    }
    @objc private func tab5Upgrade() { if canManage("tab5") { showUpgradeTools() } }
    @objc private func deviceUpgrade() { if canManage("esp8266") { bridgeAction(.flash) } }
    @objc private func deviceBackup() { if canManage("esp8266") { bridgeAction(.espBackup) } }
    @objc private func removeDevice() {
        guard let registry else { return }; let kind = selectedDevice == 0 ? "tab5":"esp8266"
        let alert = NSAlert(); alert.messageText = UiText.get("desktop.remove_this_device_from_the_list"); alert.informativeText = UiText.get("devices.remove_hint"); alert.addButton(withTitle:UiText.get("desktop.remove")); alert.addButton(withTitle:UiText.get("common.cancel"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }; do { try registry.remove(kind); selectedDevice = registry.device("tab5") != nil ? 0:1; showDevicePage(selectedDevice == 0 ? overview:smallScreen); UiText.bind(result) { $0.stringValue = UiText.get("desktop.device_removed") } } catch { result.stringValue = error.localizedDescription }
    }
    func showUpgradeTools() { openTools(page:.firmware) }
    private func deviceHeading(_ title: NSTextField) -> NSView {
        let spacer = NSView(); spacer.setContentHuggingPriority(.defaultLow,for:.horizontal)
        let manage = NSButton(title:UiText.get("desktop.manage"),target:self,action:#selector(manageDevice(_:)))
        UiText.bind(manage) { $0.title = UiText.get("desktop.manage") }
        return MacBridgeSettingsStyle.row([title,spacer,manage])
    }
    private func openTools(page:MacTab5ToolsWindow.Page? = nil) {
        if tools == nil { tools = MacTab5ToolsWindow(service: service, usb: usb, canBegin: { [weak self] in self?.busy == false && self?.canBegin() == true }, install: install, changeBluetooth: changeBluetooth) }
        tools?.open(page:page)
    }
    private func allowOperation() -> Bool {
        guard !busy else { return false }
        guard canBegin() else { UiText.bind(result) { $0.stringValue = UiText.get("desktop.finish_installing_the_small_display_firmware_before_using_tab5_controls") }; return false }
        return true
    }
    @objc private func editDisplay() {
        guard allowOperation() else { return }
        setBusy(true, message: UiText.get("desktop.reading_tab5_display_settings"))
        service.displaySettings(nil) { [weak self] outcome in
            DispatchQueue.main.async {
                guard let self else { return }
                switch outcome {
                case .failure(let error): self.setBusy(false, message: error.localizedDescription)
                case .success(let current):
                    guard let desired = MacTab5SettingsForm.edit(current) else { self.setBusy(false, message: UiText.get("desktop.device_settings_loaded_changes_have_not_been_saved")); return }
                    self.setBusy(true, message: UiText.get("desktop.waiting_for_the_device_to_confirm_saving"))
                    self.service.displaySettings(desired) { [weak self] saved in
                        DispatchQueue.main.async {
                            guard let self else { return }
                            switch saved {
                            case .success: self.setBusy(false, message: UiText.get("desktop.tab5_confirmed_that_display_settings_were_saved"))
                            case .failure(let error): self.setBusy(false, message: error.localizedDescription)
                            }
                        }
                    }
                }
            }
        }
    }
}

final class MacTab5SettingsForm: NSObject {
    private let brightness = NSTextField()
    private let volume = NSTextField()
    private let muted = NSButton(checkboxWithTitle: UiText.get("desktop.mute"), target: nil, action: nil)
    private let cycle = NSButton(checkboxWithTitle: UiText.get("desktop.enable_page_rotation"), target: nil, action: nil)
    private let alerts = NSButton(checkboxWithTitle: UiText.get("desktop.show_notifications"), target: nil, action: nil)
    private let selected = NSPopUpButton()
    private let interval = NSPopUpButton()
    private let saver = NSPopUpButton()
    private let pageRows = NSStackView()
    private let help = NSButton(title: "", target: nil, action: nil)
    private let overviewHint = MacBridgeSettingsStyle.noteKey("antigravity_quota.tab5_overview_hint")
    private var pageOrder: [Int]
    private var pageChecks: [NSButton] = []
    private let current: MacTab5DisplaySettings
    private var editor: MacBridgeSettingsForm?

    private init(_ current: MacTab5DisplaySettings) {
        self.current = current; pageOrder = current.order
        super.init()
        brightness.stringValue = String(current.brightness); volume.stringValue = String(current.volume)
        muted.state = current.muted ? .on : .off; cycle.state = current.cycle ? .on : .off; alerts.state = current.alerts ? .on : .off
        selected.addItems(withTitles: [UiText.get("desktop.automatic")] + MacTab5DisplaySettings.pages); selected.selectItem(at: current.selected + 1)
        let intervals = ["desktop.10_seconds", "desktop.15_seconds", "desktop.30_seconds", "desktop.60_seconds"]
        let delays = ["common.close", "desktop.1_minute", "desktop.5_minutes", "desktop.10_minutes", "desktop.30_minutes", "desktop.60_minutes"]
        interval.addItems(withTitles: intervals.map { UiText.get($0) })
        interval.selectItem(at: [10, 15, 30, 60].firstIndex(of: current.interval) ?? 1)
        saver.addItems(withTitles: delays.map { UiText.get($0) })
        saver.selectItem(at: [0, 1, 5, 10, 30, 60].firstIndex(of: current.saverMinutes) ?? 0)
        cycle.target = self; cycle.action = #selector(cycleChanged)
        selected.target = self; selected.action = #selector(modeChanged)
        pageRows.orientation = .vertical; pageRows.alignment = .leading; pageRows.spacing = 3
        for index in 0..<8 {
            let check = NSButton(checkboxWithTitle: MacTab5DisplaySettings.pages[index], target: nil, action: nil)
            check.state = current.enabled[index] == 1 ? .on : .off
            check.setContentHuggingPriority(.defaultLow, for: .horizontal); pageChecks.append(check)
        }
        cycleChanged()
        UiText.bind(self, slot: "tab5-page-labels") { form in
            form.help.title = UiText.get("display.gemini_help")
            form.muted.title = UiText.get("desktop.mute")
            form.cycle.title = UiText.get("desktop.enable_page_rotation")
            form.alerts.title = UiText.get("desktop.show_notifications")
            for (i, key) in intervals.enumerated() { form.interval.item(at: i)?.title = UiText.get(key) }
            for (i, key) in delays.enumerated() { form.saver.item(at: i)?.title = UiText.get(key) }
            let labels = [UiText.get("display.auto")] + MacTab5DisplaySettings.pages
            for (index, label) in labels.enumerated() { form.selected.item(at: index)?.title = label }
            for (index, check) in form.pageChecks.enumerated() { check.title = labels[index + 1] }
            form.rebuildPages()
        }
    }
    static func edit(_ current: MacTab5DisplaySettings) -> MacTab5DisplaySettings? {
        let form = MacTab5SettingsForm(current)
        let editor = form.makeEditor()
        guard editor.run(validating: {
            do { _ = try form.value(); return nil }
            catch { return error.localizedDescription }
        }) else { return nil }
        return try? form.value()
    }
    static func fixture() -> (NSObject, NSView) {
        let form = MacTab5SettingsForm(.init(revision: "00000000", brightness: 80, volume: 50, muted: false, selected: -1, cycle: true, interval: 15, saverMinutes: 5, alerts: true, enabled: Array(repeating: 1, count: 8), order: Array(0..<8)))
        return (form, form.makeEditor().window!.contentView!)
    }
    private func makeEditor() -> MacBridgeSettingsForm {
        if let editor { return editor }
        let editor = MacBridgeSettingsForm(UiText.text("desktop.tab5_display_settings"),
            subtitle: UiText.text("desktop.these_are_the_device_settings_saving_waits_for_device_confirmation"),
            height: 700, confirm: UiText.text("desktop.save_to_tab5"))
        self.editor = editor
        let page = editor.page
        page.stack.spacing = 10
        help.isBordered = false
        help.contentTintColor = .linkColor
        help.imagePosition = .imageLeading
        help.image = NSImage(systemSymbolName:"chevron.right", accessibilityDescription:nil)
        help.setAccessibilityExpanded(false)
        help.target = self
        help.action = #selector(toggleHelp)
        help.identifier = NSUserInterfaceItemIdentifier("tab5-gemini-help")
        overviewHint.identifier = NSUserInterfaceItemIdentifier("antigravity-tab5-overview-hint")
        page.add(help)
        page.add(overviewHint)
        overviewHint.isHidden = true
        func caption(_ key: String) -> NSTextField {
            let field = MacBridgeSettingsStyle.label(UiText.get(key))
            UiText.bind(field) { $0.stringValue = UiText.get(key) }
            return field
        }
        let options = NSGridView(views: [
            [caption("desktop.brightness_10_100"), brightness, caption("desktop.volume_0_100"), volume],
            [caption("desktop.fixed_page"), selected, caption("display.screensaver"), saver]
        ])
        options.columnSpacing = 10
        options.rowSpacing = 10
        options.column(at: 1).width = 138
        options.column(at: 3).width = 138
        page.add(options)
        page.add(MacBridgeSettingsStyle.row([muted, alerts]))
        page.add(MacBridgeSettingsStyle.row([cycle, caption("desktop.rotation_interval"), interval]))
        page.add(MacBridgeSettingsStyle.noteKey("desktop.select_pages_for_rotation_use_the_up_and_down_buttons_to_change_their_order"))
        page.add(pageRows)
        return editor
    }
    @objc private func toggleHelp() {
        overviewHint.isHidden.toggle()
        help.image = NSImage(systemSymbolName:overviewHint.isHidden ? "chevron.right" : "chevron.down", accessibilityDescription:nil)
        help.setAccessibilityExpanded(!overviewHint.isHidden)
        editor?.page.fitDocument()
    }
    @objc private func cycleChanged() {
        if cycle.state == .on { selected.selectItem(at: 0) }
    }
    @objc private func modeChanged() { if selected.indexOfSelectedItem > 0 { cycle.state = .off } }
    private func rebuildPages() {
        pageRows.arrangedSubviews.forEach { pageRows.removeArrangedSubview($0); $0.removeFromSuperview() }
        for (position, id) in pageOrder.enumerated() {
            let check = pageChecks[id]; check.removeFromSuperview()
            let up = NSButton(title: "↑", target: self, action: #selector(movePage)); up.tag = id * 2; up.isEnabled = position > 0
            let down = NSButton(title: "↓", target: self, action: #selector(movePage)); down.tag = id * 2 + 1; down.isEnabled = position < 7
            up.setAccessibilityLabel(UiText.get("desktop.move_up") + check.title); down.setAccessibilityLabel(UiText.get("desktop.move_down") + check.title)
            let row = NSStackView(views: [check, up, down]); row.spacing = 12; row.distribution = .fill
            pageRows.addArrangedSubview(row); row.widthAnchor.constraint(equalTo: pageRows.widthAnchor).isActive = true
        }
    }
    @objc private func movePage(_ sender: NSButton) {
        guard let position = pageOrder.firstIndex(of: sender.tag / 2) else { return }
        let target = position + (sender.tag % 2 == 0 ? -1 : 1)
        guard (0..<8).contains(target) else { return }
        pageOrder.swapAt(position, target); rebuildPages()
    }
    func value() throws -> MacTab5DisplaySettings {
        guard let light = Int(brightness.stringValue), let sound = Int(volume.stringValue) else { throw MacTab5Error.invalidSettings }
        var value = current
        value.brightness = light; value.volume = sound; value.muted = muted.state == .on
        value.cycle = cycle.state == .on; value.alerts = alerts.state == .on
        value.selected = selected.indexOfSelectedItem - 1
        value.interval = [10, 15, 30, 60][interval.indexOfSelectedItem]
        value.saverMinutes = [0, 1, 5, 10, 30, 60][saver.indexOfSelectedItem]
        value.enabled = pageChecks.map { $0.state == .on ? 1 : 0 }; value.order = pageOrder
        try value.validate(); return value
    }
}
