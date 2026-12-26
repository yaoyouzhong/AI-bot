import AppKit
import CryptoKit

enum MacTab5UIValidation {
    // Fixture-only native rendering: no AppDelegate, listeners, device connection,
    // Keychain, Apple Events, microphone, Screen Recording or Codex connection.
    @MainActor static func run(_ output: URL) throws {
        _ = NSApplication.shared
        NSApp.setActivationPolicy(.prohibited)
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: false)
        let suite = "AI-bot-ui-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("aibot-ui-" + UUID().uuidString)
        let codex = MacTab5Codex(store: .init(root: root, key: { Data(repeating: 1, count: 32) }), enabled: { false }, call: { _, _ in [:] })
        let computer = MacTab5Computer(defaults: defaults, backend: .init(read: { [:] }, perform: { _, _, _ in false }))
        let voice = MacTab5Voice(enabled: { true }, backend: .init(start: { _, _ in }, feed: { _ in }, finish: {}, cancel: {}))
        var firmwareTick: TimeInterval = 100
        let firmware = MacTab5Firmware(tick: { firmwareTick })
        let service = MacTab5Service(port: 8765, host: { "192.168.1.10" }, gallery: .init(directory: root), computer: computer, codex: codex, voice: voice, birthdays: MacBirthdays(directory: root), agenda: MacAgenda(directory: root), load: { nil }, save: { _ in }, firmwareControl: firmware)
        let usb = MacTab5USB(service: service)
        service.usbState("USB 未确认，等待重连（设备发现：串口不可用）")
        let registry = MacDeviceRegistry(directory:root); try registry.add("tab5"); try registry.add("esp8266")
        var invoked: [String] = []
        var espOnline = false
        let center = MacTab5Window(service: service, usb: usb,
            configureWeather: { invoked.append("weather") }, configureStocks: { invoked.append("stocks") }, configureQuotas: { invoked.append("quotas") },
            dataStatus: { "天气：等待更新\n系统监控：已启用\n网络：等待采样" },
            bridgeAction: { invoked.append(String(describing: $0)) },registry:registry,smallScreenOnline:{ espOnline })
        let tabMenu = center.managementMenu(for:"tab5"), espMenu = center.managementMenu(for:"esp8266")
        guard tabMenu.items.map({ $0.isSeparatorItem ? "|":$0.title }) == ["修改名称","停用设备","|","固件升级","|","移除设备…"],
              espMenu.items.map({ $0.isSeparatorItem ? "|":$0.title }) == ["修改名称","停用设备","|","固件升级","只备份设备","|","移除设备…"],
              tabMenu.items[3].isEnabled,espMenu.items[3...4].allSatisfy({ $0.isEnabled }) else { throw MacTab5LocalError.invalid("Management menu does not match Windows") }
        espOnline = true
        let onlineMenu = center.managementMenu(for:"esp8266")
        guard onlineMenu.items.map({ $0.title }) == espMenu.items.map({ $0.title }),
              onlineMenu.items[3...4].allSatisfy({ $0.isEnabled }) else { throw MacTab5Error.invalidPacket }
        try validateESPConnectionTools()
        espOnline = false
        tabMenu.performActionForItem(at:1)
        guard !registry.enabled("tab5"),!center.managementMenu(for:"tab5").items[3].isEnabled,center.managementMenu(for:"tab5").items[1].title == "启用设备",
              let galleryCard = descendants(center.window!.contentView!).compactMap({ $0 as? NSButton }).first(where:{ $0.identifier?.rawValue == "gallery-browser" }),!galleryCard.isEnabled else { throw MacTab5LocalError.invalid("Disabled device actions remained enabled") }
        center.managementMenu(for:"tab5").performActionForItem(at:1)
        guard registry.enabled("tab5"),galleryCard.isEnabled else { throw MacTab5Error.invalidPacket }
        try validateDeviceCenter(center, output: output)
        guard invoked == ["weather", "stocks", "quotas", "quotaHistory", "status", "updates", "configuration", "notifications", "permissions", "runtime", "about", "cycle", "espData", "espConnection", "appearance", "flash", "espBackup"] else { throw MacTab5Error.invalidPacket }
        let deviceButtons = descendants(center.window!.contentView!).compactMap { $0 as? NSButton }
        guard !deviceButtons.contains(where: { ["device-update-tab5","gallery-update","antigravity-quota"].contains($0.identifier?.rawValue ?? "") })
        else { throw MacTab5LocalError.invalid("Device/account cards duplicate an existing entry") }

        let store = MacDataStore(defaults: defaults)
        try MacModelAccountValidation.runUI(store:store,defaults:defaults)
        defaults.set("separate",forKey:"domestic_source_deepseek")
        let sample = Data(#"{"data":{"balance_infos":[{"currency":"CNY","total_balance":"12345.67"}],"total_costs":[{"currency":"CNY","amount":"9876.54"}]}}"#.utf8)
        store.updateDeepSeekWeb(try MacDomesticSources.parse("deepseek",mode:"console",bytes:sample))
        let accountPreview = MacDomesticQuotaWindow(service:.init(store:store),store:store,defaults:defaults,loadPages:false)
        accountPreview.selectProvider("deepseek",userAction:false)
        for (label, size) in [("normal",NSSize(width:1160,height:800)),("minimum",NSSize(width:940,height:620))] {
            let window = accountPreview.window!; window.setContentSize(size)
            window.appearance = NSAppearance(named:.aqua); window.displayIfNeeded()
            let content = window.contentView!; content.layoutSubtreeIfNeeded()
            try render(content,to:output.appendingPathComponent("deepseek-separate-\(label).png"))
        }
        accountPreview.stop(); accountPreview.window?.close()
        let data = MacDataSettingsForm(.init(city: "示例城市", latitude: nil, longitude: nil, symbols: ["sh000001", "usAAPL"]))
        try validatePermissionSetup(output: output)
        let deviceForm = MacBridgeSettingsForm("数据设置",subtitle:"隔离测试设备")
        deviceForm.window?.contentMinSize.height = 520
        let dataControls = MacDeviceDataControls(page:deviceForm.page,device:.init(kind:"tab5",name:"测试设备"),defaults:defaults)
        try validateEditorBehaviors(root:root,defaults:defaults)
        try validateVoiceSource(service: service, defaults: defaults, output: output)
        try validateDoubaoDraft()
        try validatePinsAndCancel(root: root, codex: codex, service: service, output: output)
        let quotaHistory = try quotaHistoryFixture(file: root.appendingPathComponent("history.json"))
        // Render the real upgrade controls with a synthetic refused request;
        // this creates no device operation or persistent user state.
        var imageBytes = Data(repeating: 0, count: 1072)
        imageBytes[0] = 0xe9; imageBytes[1] = 1; imageBytes[12] = 18; imageBytes[23] = 1
        func word(_ offset: Int, _ value: UInt32) { for i in 0..<4 { imageBytes[offset+i] = UInt8(truncatingIfNeeded: value >> (i*8)) } }
        word(28, 1024); word(32, 0xabcd5432)
        for (i, byte) in "0.2.318-ui".utf8.enumerated() { imageBytes[48+i] = byte }
        for (i, byte) in "aibot_tab5".utf8.enumerated() { imageBytes[80+i] = byte }
        imageBytes[1071] = imageBytes[32..<1056].reduce(UInt8(0xef), ^)
        imageBytes.append(Data(SHA256.hash(data: imageBytes)))
        try service.firmwareControl.select(MacTab5FirmwareImage(bytes: imageBytes))
        try service.firmwareControl.start(device: "001122334455", reinstall: true)
        guard var rejection = service.firmwareControl.projection().health["otaCommand"] as? [String: Any] else { throw MacTab5Error.invalidPacket }
        rejection["kind"] = "ota-control"; rejection["stage"] = "rejected"; rejection["error"] = "draft_pending"
        guard service.firmwareControl.handle(rejection, device:"001122334455", transport:"USB", binary:false, bulk:false).status == 200 else { throw MacTab5Error.invalidPacket }
        service.firmwareControl.observeVersion("0.2.318-ui")
        guard service.firmwareControl.summary.contains("草稿") else { throw MacTab5Error.invalidPacket }
        _ = try MacGalleryConnectionValidation.fixture(root)
        func release(_ tag: String, _ archives: [String], body: String = "") -> [String: Any] {
            let assets = archives.flatMap { [$0, $0 + ".sha256"] }.map { name in
                ["name": name, "size": 100, "browser_download_url": "https://github.com/yaoyouzhong/AI-bot/releases/download/\(tag)/\(name)"] as [String: Any]
            }
            return ["draft": false, "prerelease": false, "tag_name": tag, "assets": assets, "body": body]
        }
        let catalog = try JSONSerialization.data(withJSONObject: [
            release("gallery-test", ["AI-bot-gallery-painting-standard-2026.11.17.zip", "AI-bot-gallery-calligraphy-standard-2026.11.17.zip"]),
            release("v9.0.0", ["AI-bot-esp8266-9.0.0-firmware.zip", "AI-bot-bridge-v0.0.0-macos-arm64.zip"], body: """
                ## 下载

                - [完整下载中心](https://github.com/yaoyouzhong/AI-bot)

                ## 桌面桥接 0.0.0

                - 测试用电脑端说明。

                ## ESP8266 小屏 9.0.0

                ### 显示与连接

                - **连接恢复。** 小屏重新连接桥接后，继续显示原来选中的内容。
                - **USB 升级。** 先完整备份并核对小屏身份，再写入新固件。

                ### 使用方式

                - 升级期间请保持 USB 连接与供电。

                ## English

                - An independent English section.

                <!-- Published metadata -->
                """)
        ])
        let newCatalog = try JSONSerialization.data(withJSONObject: [
            release("gallery-test", ["AI-bot-gallery-painting-standard-2026.11.17.zip", "AI-bot-gallery-calligraphy-standard-2026.11.17.zip"]),
            release("bridge-v0.0.0", ["AI-bot-bridge-v0.0.0-macos-arm64.zip"]),
            release("v9.1.0", ["AI-bot-esp8266-9.1.0-firmware.zip"], body: "测试用新版说明。")
        ])
        var catalogNow = Date(), catalogRequests = 0
        var catalogOffline = false, catalogPaused = false, catalogResult = catalog
        var espUpdate = MacUpdateWindow.ESPConnection()
        let targetID = "esp8266-001122334455", targetPort = "/dev/cu.usbserial-test"
        let espPayload = root.appendingPathComponent("esp-payload")
        try FileManager.default.createDirectory(at: espPayload, withIntermediateDirectories: true)
        try "9.0.0".write(to: espPayload.appendingPathComponent("VERSION"), atomically: true, encoding: .utf8)
        var espBytes = Data(repeating: 0, count: 2048); espBytes[0] = 0xe9
        try espBytes.write(to: espPayload.appendingPathComponent("firmware.bin"))
        let espZip = root.appendingPathComponent("test-release.zip")
        _ = try MacTab5LocalProcess.run("/usr/bin/zip", ["-q", espZip.path, "VERSION", "firmware.bin"], directory: espPayload)
        var handedOff = 0, changeWhileDownloading = false
        var backupChoices: [Bool] = []
        let updates = MacUpdateWindow(tab5: service, registry: registry, espConnection: { espUpdate }, upgradeTools: {},
            espTools: { path, port, device, backupBefore in
                guard path == espZip, port == targetPort, device == targetID else {
                    throw MacTab5LocalError.invalid("Downloaded update did not bind the selected target")
                }
                handedOff += 1; backupChoices.append(backupBefore)
            }, installDesktop: { _, _ in throw MacTab5Error.unavailable }, now: { catalogNow },
            catalogPage: { _ in
                catalogRequests += 1
                if catalogPaused { try await Task.sleep(nanoseconds: 5_000_000_000) }
                if catalogOffline { throw MacTab5LocalError.invalid("测试网络不可用。") }
                return catalogResult
            },
            downloadPackage: { release, _ in
                guard release.category == "esp8266" else { throw MacTab5Error.invalidPacket }
                if changeWhileDownloading { espUpdate.id = "esp8266-112233445566" }
                return espZip
            })
        let windows: [(String, NSWindowController)] = [
            ("device-data",deviceForm),
            ("esp-display",MacESPDisplayWindow(policy:.init(selectedMode:"auto",cycleEnabled:true,intervalSeconds:15,pages:["codex","domestic_kimi","weather"]),apply:{ _ in },brightness:{ _ in true },read:{ $0(.success(DeviceInfo(device:"AI-bot",version:1,ip:"",usbActive:true,bridgeOnline:true,mode:"auto",brightness:70,uptimeMs:nil,usbStatusCount:nil,lanStatusCount:nil,deviceId:nil))) })),
            ("service-status",MacBridgeStatusWindow(capture:{ .init(devices:[.init(kind:"tab5",name:"测试 TAB5",enabled:true,state:"未连接",transport:"—",firmware:"未知",detail:"等待测试设备")],data:[["天气","旧缓存","10-22 12:30"],["Codex 额度","数据可用","10-22 12:31"]],listener:"LAN 测试") },reconnect:{ _,done in done(.success(())) })),
            ("connection", MacTab5ToolsWindow(service:service,usb:usb)), ("birthdays", MacBirthdayWindow(store: service.birthdays)), ("agenda", MacAgendaWindow(store: service.agenda)),
            ("task-pins", MacTaskPinsWindow(codex: codex, store: MacTaskPins(directory: root), permissions: {})),
            ("computer-control", MacComputerWindow(service: service, music: {})), ("unlock-settings",MacUnlockSettingsWindow(service:service)), ("unlock-test",MacUnlockConnectionWindow()), ("voice", MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: { voiceFixture() })),
            ("stocks", MacStocksWindow(didSave: {})), ("quota-history", MacQuotaHistoryWindow(store: MacDataStore(defaults: defaults, quotaHistory: quotaHistory))),
            ("gallery-browser", MacGalleryBrowser(gallery: service.gallery)), ("configuration", MacConfigurationWindow(didRestore: {})),
            ("notifications", MacNotificationWindow(service: MacNotifications(directory: root))), ("runtime", MacRuntimeWindow(file:.init("runtime-health.json",directory:root,initial:{ .init() },validate:{ try $0.validate() }),capture:{ "CPU：采样正常\n内存：采样正常\nVPN / PAC：等待网络采样" },reload:{},deviceCapture:{ "本段收音设备：TAB5 内置麦克风 · 豆包输入法\n本机分段计时：本地启动 390 ms · 收音就绪应答 610 ms · 首段结果（含说话等待） 3280 ms · 停止至最终识别 780 ms · 最终结果至响应生成 4 ms\nTAB5 音频：已接收 25 块 · 5.0 秒 · 最近电平 36% · 峰值 82%\n最近请求：USB · 查询 · 200\n\nBLE：当前没有语音请求" })), ("updates", updates), ("features", MacTab5FeaturesWindow(service: service)),
            ("features-codex-permission", MacTab5FeaturesWindow(service: service, focusSection: .codex, accessibilityTrusted: { false })),
            ("features-codex-authorized", MacTab5FeaturesWindow(service: service, focusSection: .codex, accessibilityTrusted: { true })),
            ("gallery-manager", MacGalleryManager(gallery:service.gallery,browse:{})), ("first-install", MacTab5InstallWindow()),
            ("esp8266-firmware", MacFirmwareFlashWindow(begin: { false }, suspend: {}, finish: { _ in })),
            ("pet-gallery", MacPetGalleryWindow(selectPage: { _ in })),
            ("domestic-quotas", MacDomesticQuotaWindow(service: .init(store: store), store: store, defaults:defaults, loadPages:false)), ("data-settings", data.form)]
        for (name, controller) in windows {
            guard let window = controller.window, let content = window.contentView else { throw MacTab5Error.unavailable }
            window.appearance = NSAppearance(named: .aqua); window.displayIfNeeded(); content.layoutSubtreeIfNeeded()
            try render(content, to: output.appendingPathComponent(name + ".png"))
            if name != "gallery-browser" { try validateSettings(window, name: name, output: output, tools:controller as? MacTab5ToolsWindow) }
            if name == "updates" {
                let controls = descendants(content).compactMap({ $0 as? NSButton })
                updates.open(component: "esp8266")
                updates.open(component: "esp8266")
                try pump { !updates.busy }
                guard let table = descendants(content).compactMap({ $0 as? MacSettingsTable }).first,
                      catalogRequests == 1,
                      table.rows.count == 4,
                      table.rows.first == ["屏保图库", "已安装 2 套", "2 套新版", "有更新"], updates.availableUpdateCount == 1,
                      table.rows.indices.contains(table.selectedRow), table.rows[table.selectedRow] == ["ESP8266 小屏", "连接设备后查看", "9.0.0", "等待连接"] else {
                    throw MacTab5LocalError.invalid("Two newer galleries must count once and explicit selection must survive the first check")
                }
                espUpdate = .init(port: targetPort, id: targetID, firmware: "0.5.8")
                updates.open(component: "esp8266")
                guard updates.availableUpdateCount == 2,
                      let oneClick = controls.first(where: { $0.title == "一键升级" && $0.isEnabled && !$0.isHidden }),
                      let notes = descendants(content).compactMap({ $0 as? MacUpdateNotesView }).first,
                      let noteText = (notes.documentView as? NSTextView)?.string,
                      noteText.contains("显示与连接"), noteText.contains("•"), !noteText.contains("**"),
                      !noteText.contains("下载中心"), !noteText.contains("电脑端说明"), !noteText.contains("English") else {
                    throw MacTab5LocalError.invalid("The selected firmware did not show clean release notes and one-click action")
                }
                try validateSettings(window, name: "updates-firmware", output: output)
                guard let backupOption = controls.first(where: { $0.identifier?.rawValue == "esp8266-update-backup-before" }),
                      backupOption.state == .off, !backupOption.isHidden, backupOption.isEnabled else {
                    throw MacTab5LocalError.invalid("ESP8266 backup choice is not optional and default off")
                }
                // Targeted bilingual visual evidence for the actual update
                // checkbox; no device or download is touched by rendering.
                do {
                    let language=UiText.language, size=content.bounds.size
                    defer { UiText.apply(language); window.setContentSize(size); content.layoutSubtreeIfNeeded() }
                    guard let page=descendants(content).compactMap({$0 as? MacBridgeSettingsPage}).first else {
                        throw MacTab5Error.invalidPacket
                    }
                    for locale in ["zh-CN","en"] {
                        UiText.apply(locale)
                        for (name,layout) in [("normal",size),("minimum",window.contentMinSize)] {
                            window.setContentSize(layout);content.layoutSubtreeIfNeeded();page.fitDocument();content.layoutSubtreeIfNeeded()
                            page.contentView.scroll(to:.zero);page.reflectScrolledClipView(page.contentView)
                            guard backupOption.title == UiText.get("flash.backup_before"), backupOption.title != "flash.backup_before",
                                  backupOption.state == .off, !backupOption.isHidden, backupOption.isEnabled,
                                  backupOption.bounds.width+1 >= backupOption.fittingSize.width,
                                  page.contentView.bounds.contains(backupOption.convert(backupOption.bounds,to:page.contentView)) else {
                                throw MacTab5LocalError.invalid("ESP8266 optional backup choice clipped or unavailable at \(locale) \(name)")
                            }
                            try render(content,to:output.appendingPathComponent("updates-esp-backup-\(locale)-\(name).png"))
                        }
                    }
                }
                oneClick.performClick(nil)
                try pump { !updates.busy }
                guard handedOff == 1, backupChoices == [false], backupOption.state == .off else {
                    throw MacTab5LocalError.invalid("Unchecked ESP8266 update did not hand off the explicit no-backup choice")
                }
                backupOption.state = .on
                oneClick.performClick(nil)
                try pump { !updates.busy }
                guard handedOff == 2, backupChoices == [false,true], backupOption.state == .off else {
                    throw MacTab5LocalError.invalid("Checked ESP8266 update did not preserve or reset the backup choice")
                }
                changeWhileDownloading = true
                backupOption.state = .on
                oneClick.performClick(nil)
                try pump { !updates.busy }
                guard handedOff == 2, backupChoices == [false,true], backupOption.state == .off else {
                    throw MacTab5LocalError.invalid("A changed USB target received a firmware upgrade or retained a backup choice")
                }
                espUpdate.firmware = "9.0.0"
                updates.open(component: "esp8266")
                guard controls.contains(where: { $0.title == "一键升级" && !$0.isEnabled && $0.isHidden }) else {
                    throw MacTab5LocalError.invalid("Installed firmware still offered an upgrade")
                }
                updates.open(component: "tab5")
                guard backupOption.isHidden,backupOption.state == .off,
                      table.rows.indices.contains(table.selectedRow), table.rows[table.selectedRow].first == "M5Stack TAB5" else {
                    throw MacTab5LocalError.invalid("An open update window did not select the requested component")
                }
                updates.open()
                guard table.selectedRow == 0 else { throw MacTab5LocalError.invalid("The generic entry did not select the available gallery update") }
                content.layoutSubtreeIfNeeded()
                guard let manage = controls.first(where: { $0.title == "管理图库…" && !$0.isHidden && $0.isEnabled }),
                      let galleryNotes = (notes.documentView as? NSTextView)?.string,
                      galleryNotes.contains("每日名画：2026.10.22 → 2026.11.17"),
                      galleryNotes.contains("每日书法：2026.10.22 → 2026.11.17") else { throw MacTab5LocalError.invalid("Gallery update row lacks its versions or management action") }
                try render(content, to: output.appendingPathComponent("updates-gallery.png"))
                manage.performClick(nil)
                guard let manager = NSApp.windows.first(where: { $0.isVisible && $0.title == "AI-bot · 屏保图库" }),
                      let managerContent = manager.contentView,
                      descendants(managerContent).compactMap({ $0 as? NSButton }).contains(where: { $0.title == "安装图库包…" })
                else { throw MacTab5LocalError.invalid("Gallery update did not open the manager") }
                try render(managerContent, to: output.appendingPathComponent("updates-gallery-manager.png")); manager.close()
                catalogNow.addTimeInterval(299)
                updates.open(component: "esp8266")
                guard !updates.busy, catalogRequests == 1 else { throw MacTab5LocalError.invalid("Reopening queried a fresh catalog") }
                let cachedRows = table.rows
                catalogNow.addTimeInterval(1)
                catalogOffline = true
                updates.open(component: "esp8266")
                guard updates.busy, table.rows == cachedRows,
                      let checkButton = controls.first(where: { $0.title == "检查更新" }), checkButton.isEnabled,
                      let cancel = controls.first(where: { $0.title == "取消检查" && !$0.isHidden }),
                      let receipt = descendants(content).compactMap({ $0 as? NSTextField })
                        .first(where: { $0.stringValue == "正在读取正式发布记录…" }) else {
                    throw MacTab5LocalError.invalid("Refreshing did not preserve the catalog or show progress")
                }
                try validateSettings(window, name: "updates-refreshing", output: output)
                try pump { !updates.busy }
                guard catalogRequests == 2, checkButton.isEnabled, table.rows == cachedRows,
                      receipt.stringValue == "检查未完成，保留上次结果：测试网络不可用。" else {
                    throw MacTab5LocalError.invalid("Offline refresh discarded the catalog or hid the error")
                }
                try validateSettings(window, name: "updates-offline", output: output)
                catalogNow.addTimeInterval(59)
                updates.open(component: "esp8266")
                guard !updates.busy, catalogRequests == 2 else { throw MacTab5LocalError.invalid("Refresh retried before failure backoff elapsed") }
                catalogNow.addTimeInterval(1)
                catalogOffline = false
                catalogPaused = true
                updates.open(component: "esp8266")
                try pump { catalogRequests == 3 }
                cancel.performClick(nil)
                try pump { !updates.busy }
                guard table.rows == cachedRows, receipt.stringValue == "已取消检查更新。" else {
                    throw MacTab5LocalError.invalid("Cancelled refresh changed the cached catalog")
                }
                catalogPaused = false
                catalogResult = newCatalog
                updates.open(component: "esp8266")
                try pump { !updates.busy }
                guard catalogRequests == 4, table.rows.indices.contains(table.selectedRow),
                      table.rows[table.selectedRow] == ["ESP8266 小屏", "9.0.0", "9.1.0", "有更新"] else {
                    throw MacTab5LocalError.invalid("Reopening after cancellation did not refresh or maintain selection")
                }
                checkButton.performClick(nil)
                try pump { !updates.busy }
                guard catalogRequests == 5 else { throw MacTab5LocalError.invalid("The manual refresh did not bypass a fresh catalog") }
            }
            if name == "quota-history" {
                guard let range = descendants(content).compactMap({ $0 as? NSPopUpButton })
                    .first(where: { $0.itemTitles == [UiText.get("history.range7"), UiText.get("history.range30")] }),
                      let action = range.action else { throw MacTab5LocalError.invalid("Quota history range selector missing localized options or action") }
                range.selectItem(at: 1)
                range.sendAction(action, to: range.target)
                try validateSettings(window, name: "quota-history-30", output: output)
            }
            window.close()
        }
        let weatherEditor = MacDataSettingsForm(.init(city:"示例城市",latitude:nil,longitude:nil,symbols:[],automaticLocation:true),standalone:true)
        let weatherWindow = weatherEditor.form.window!, weatherContent = weatherWindow.contentView!
        weatherEditor.form.prepare(validating: { MacWeatherLocation.Failure.needsAuthorization.errorDescription })
        descendants(weatherContent).compactMap { $0 as? NSButton }.first { $0.title == "保存并刷新" }?.performClick(nil)
        guard weatherEditor.form.status.stringValue == MacWeatherLocation.Failure.needsAuthorization.errorDescription else {
            throw MacTab5Error.unconfirmed
        }
        weatherWindow.appearance = NSAppearance(named:.aqua); weatherWindow.displayIfNeeded(); weatherContent.layoutSubtreeIfNeeded()
        try render(weatherContent,to:output.appendingPathComponent("weather-location-consent.png"))
        weatherWindow.close()

        let image = try MacTab5FirmwareImage(bytes:imageBytes), device = "001122334455"
        try firmware.select(image); try firmware.start(device:device,reinstall:true)
        let range: [String:Any] = ["kind":"ota","offerId":firmware.selected!.offerID,"sha256":image.sha256,"offset":0,"count":image.bytes.count]
        guard firmware.handle(range,device:device,transport:"Wi-Fi",binary:true,bulk:true).status == 200 else { throw MacTab5Error.unconfirmed }
        let upgrade = MacTab5ToolsWindow(service:service,usb:usb)
        let upgradeWindow = upgrade.window!, upgradeContent = upgradeWindow.contentView!
        upgradeWindow.appearance = NSAppearance(named:.aqua)
        func renderUpgrade(_ name: String, manualEnabled: Bool) throws {
            upgrade.selectPage(.firmware); upgradeWindow.displayIfNeeded(); upgradeContent.layoutSubtreeIfNeeded()
            guard let manual = descendants(upgradeContent).compactMap({ $0 as? NSButton }).first(where: { $0.title == "核验启动" }),
                  manual.isEnabled == manualEnabled else { throw MacTab5Error.unconfirmed }
            try render(upgradeContent,to:output.appendingPathComponent(name+".png"))
        }
        try renderUpgrade("upgrade-waiting-restart",manualEnabled:false)
        firmwareTick += 3
        guard firmware.beginAutomaticBootCheck(device:device,transport:"Wi-Fi"),
              var report = firmware.projection().health["bootVerifyCommand"] as? [String:Any] else { throw MacTab5Error.unconfirmed }
        report["kind"] = "boot-verify"
        report["hello"] = ["type":"tab5_hello","version":1,"deviceId":device,"firmware":image.version,
                           "uptimeMs":100,"uiAgeMs":10,"flushErrors":0,"flushCount":3]
        report["diagnostic"] = ["type":"tab5_ota_diagnostic","firmware":image.version,"elfSha256":image.elfSHA256,
                                "stateError":0,"state":1,"partition":"ota_0","address":0x20000]
        guard firmware.handle(report,device:device,transport:"Wi-Fi",binary:false,bulk:false).status == 400,
              firmware.summary.contains("健康启动") else { throw MacTab5Error.unconfirmed }
        try renderUpgrade("upgrade-waiting-self-check",manualEnabled:false)
        firmwareTick += 150
        _ = firmware.beginAutomaticBootCheck(device:device,transport:nil)
        try renderUpgrade("upgrade-verification-timeout",manualEnabled:true)
        upgradeWindow.close()
        withExtendedLifetime(dataControls) {}
        let approval = MacClaudeApprovalAlert.make(tool:"Read",input:["file_path":"/synthetic/project/README.md"])
        approval.layout()
        if let content = approval.window.contentView { try render(content,to:output.appendingPathComponent("claude-approval.png")) }
        approval.window.close()
        let settings = MacTab5SettingsForm.fixture()
        try render(settings.1, to: output.appendingPathComponent("display-settings.png"))
        if let window = settings.1.window { try validateSettings(window, name: "display-settings", output: output) }
        withExtendedLifetime(settings.0) {}
        // Switching tabs must preserve the unsaved draft; QWeather adds two fields.
        data.city.stringValue = "未保存的城市"
        data.provider.selectItem(at: 1); data.provider.sendAction(data.provider.action!, to: data.provider.target)
        if let window = data.form.window {
            try validateSettings(window, name: "data-qweather", output: output)
            guard data.city.stringValue == "未保存的城市" else { throw MacTab5Error.invalidPacket }
        }
        try validateGallery(output:output, root:root.appendingPathComponent("gallery-fixture"))
        try validateModal()
        for (suffix, appearance) in [("light", NSAppearance.Name.aqua), ("dark", .darkAqua)] {
            let alert = MacKeychainMigrationAlert.make()
            alert.window.appearance = NSAppearance(named: appearance); alert.layout()
            guard let content = alert.window.contentView, alert.buttons.count == 2,
                  alert.buttons[0].keyEquivalent == "\r", alert.buttons[1].keyEquivalent.isEmpty else { throw MacTab5Error.invalidPacket }
            try render(content, to: output.appendingPathComponent("keychain-migration-" + suffix + ".png"))
            alert.window.close()
        }
        print("MAC_TAB5_NATIVE_UI_RENDER_OK device center and all settings fixtures; tabs, draft, offscreen validation/cancel, minimum size and both appearances; no hardware operation or permission requested")
    }

    private static func quotaHistoryFixture(file: URL) throws -> MacQuotaHistory {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Asia/Shanghai")!
        let today = calendar.startOfDay(for: Date())
        let amounts: [Double?] = [nil, 42.2, 0, 93.88, 13.5, 0.01, 26.75, nil, 2.35]
        let observations = (1...29).reversed().flatMap { age -> [MacQuotaHistory.Observation] in
            guard let amount = amounts[age % amounts.count],
                  let day = calendar.date(byAdding: .day, value: -age, to: today) else { return [] }
            let start = day.addingTimeInterval(3600)
            let reset = day.addingTimeInterval(86400)
            return [0, amount].enumerated().map { index, used in
                .init(at: start.addingTimeInterval(Double(index) * 120), plan: "fixture-\(age)",
                      weekly: used, reset: reset, account: String(repeating: "a", count: 64))
            }
        }
        try JSONEncoder().encode(observations).write(to: file)
        return MacQuotaHistory(file: file)
    }

    @MainActor private static func validateESPConnectionTools() throws {
        var ready = false, queries = 0, prompts = 0
        let tools = MacESPConnectionTools(available:{ ready }, details:{ queries += 1 }, test:{ prompts += 1 })
        for mode in ["auto","usb","wifi"] {
            for enabled in [true,false] {
                for usb in [true,false] {
                    ready = MacESPConnectionTools.canTest(enabled:enabled,mode:mode,usb:usb,busy:false)
                    tools.refresh()
                    guard tools.fallback.isHidden == !(enabled && usb && mode == "auto"),
                          prompts == 0, queries == 0 else { throw MacTab5Error.invalidPacket }
                }
            }
        }
        ready = true
        tools.refresh()
        tools.details.performClick(nil)
        tools.fallback.performClick(nil)
        ready = false
        tools.fallback.performClick(nil)
        guard queries == 1, prompts == 1,
              !MacESPConnectionTools.confirm(ready:{ true },ask:{ false }),
              !MacESPConnectionTools.canTest(enabled:true,mode:"auto",usb:true,busy:true) else { throw MacTab5Error.invalidPacket }
        let sample = Data(#"{"device":"AI-bot","version":1,"firmware":"0.5.11","device_id":"esp8266-abcdef012345","ip":"192.168.1.2","usb_active":true,"bridge_online":true,"mode":"auto","brightness":80,"usb_status_count":0,"lan_status_count":37,"page_data":{"secret":"do-not-display"}}"#.utf8)
        let details = try JSONDecoder().decode(DeviceInfo.self,from:sample).connectionDetails
        guard details == UiText.format("app.device_info_body","0.5.11","esp8266-abcdef012345","192.168.1.2","0","37") else { throw MacTab5Error.invalidPacket }
    }

    private static func validateDoubaoDraft() throws {
        let hidden = MacDoubaoDraftWindow.make(showsEditor:false)
        let editor = NSTextView(frame:NSRect(x:0,y:0,width:620,height:460)); hidden.contentView = editor
        defer { hidden.close() }
        guard hidden.styleMask == .borderless, hidden.alphaValue == 0, !hidden.isOpaque,
              !hidden.hasShadow, hidden.ignoresMouseEvents, hidden.isExcludedFromWindowsMenu,
              hidden.canBecomeKey, !hidden.canBecomeMain, hidden.makeFirstResponder(editor),
              hidden.firstResponder === editor else { throw MacTab5LocalError.invalid("Hidden Doubao draft cannot accept native text input") }
        editor.insertText("隔离草稿",replacementRange:NSRange(location:0,length:0))
        guard editor.string == "隔离草稿" else { throw MacTab5Error.invalidPacket }
        let setup = MacDoubaoDraftWindow.make(showsEditor:true)
        defer { setup.close() }
        guard setup.styleMask.contains(.titled), setup.alphaValue == 1, !setup.ignoresMouseEvents else {
            throw MacTab5LocalError.invalid("Manual Doubao test editor must remain visible and interactive")
        }
        print("MAC_DOUBAO_DRAFT_UI_OK transparent borderless native editor; visible manual test; no microphone or shortcut")
    }

    private static func voiceFixture() -> MacVoiceEnvironment {
        .init(inputs: [.init(id: 1, uid: "fixture-mic", name: "Mac 内置麦克风"), .init(id: 2, uid: "fixture-dji", name: "DJI Mini2"), .init(id: 3, uid: "com.vbaudio.vbcable:1", name: "VB-CABLE")], defaultInput: 1,
              doubaoInstalled: true, doubaoEnabled: true, doubaoRunning: true, cable: true,
              speechPermission: true, microphonePermission: true, localRecognition: true)
    }
    private static func pump(until done: () -> Bool) throws {
        let deadline = ProcessInfo.processInfo.systemUptime + 5
        while !done(), ProcessInfo.processInfo.systemUptime < deadline { RunLoop.current.run(until: Date().addingTimeInterval(0.01)) }
        guard done() else { throw MacTab5LocalError.invalid("Offscreen asynchronous action timed out") }
    }
    private static func validateVoiceSource(service: MacTab5Service, defaults: UserDefaults, output: URL) throws {
        let original = MacVoiceSettings.read(defaults)
        let controller = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: { voiceFixture() })
        let controls = descendants(controller.window!.contentView!)
        let input = controls.first { $0.identifier?.rawValue == "voice-recording-microphone" } as! NSPopUpButton
        let save = controls.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
        guard !save.isEnabled else { throw MacTab5LocalError.invalid("Voice window blocked on enumeration") }
        try pump { save.isEnabled }
        guard input.numberOfItems == 5, !input.itemTitles.contains("VB-CABLE"), !controls.contains(where: { $0.identifier?.rawValue == "voice-capture-source" }) else { throw MacTab5LocalError.invalid("Voice picker retained duplicate or internal device choices") }
        for (index, name) in [(0,"automatic"),(1,"tab5"),(2,"system"),(3,"specific-mac"),(4,"specific-dji")] {
            input.selectItem(at: index); input.sendAction(input.action!, to: input.target)
            guard MacVoiceSettings.read(defaults) == original, input.isEnabled else { throw MacTab5LocalError.invalid("Voice selection saved before explicit Save") }
            try validateSettings(controller.window!, name: "voice-microphone-" + name, output: output)
        }
        input.selectItem(at: 3); input.sendAction(input.action!, to: input.target)
        save.performClick(nil)
        try pump { MacVoiceSettings.read(defaults).input == "fixture-mic" }
        guard MacVoiceCaptureSource.saved(in: defaults) == .mac else { throw MacTab5Error.invalidPacket }
        let stateLock = NSLock(); var env = voiceFixture()
        func environment() -> MacVoiceEnvironment { stateLock.lock(); defer { stateLock.unlock() }; return env }
        let unavailable = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: environment)
        let fields = descendants(unavailable.window!.contentView!)
        let provider = fields.first { $0.identifier?.rawValue == "voice-speech-provider" } as! NSPopUpButton
        let pendingSave = fields.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
        try pump { pendingSave.isEnabled }
        provider.selectItem(at: 1); provider.sendAction(provider.action!, to: provider.target)
        stateLock.lock(); env.doubaoInstalled = false; stateLock.unlock()
        let before = MacVoiceSettings.read(defaults)
        pendingSave.performClick(nil); try pump { pendingSave.isEnabled }
        guard MacVoiceSettings.read(defaults) == before, provider.item(at: 1)?.isEnabled == false else { throw MacTab5LocalError.invalid("Live provider removal overwrote settings") }
        try render(unavailable.window!.contentView!, to: output.appendingPathComponent("voice-doubao-uninstalled.png"))
        unavailable.window?.close()
        stateLock.lock(); env = voiceFixture(); env.inputs = []; env.defaultInput = nil; stateLock.unlock()
        let removed = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: environment)
        let removedFields = descendants(removed.window!.contentView!)
        let removedSave = removedFields.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
        try pump { removedSave.isEnabled }; removedSave.performClick(nil); try pump { removedSave.isEnabled }
        guard MacVoiceSettings.read(defaults) == before else { throw MacTab5LocalError.invalid("Unavailable selected microphone overwrote settings") }
        removed.window?.close()
        let cancel = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: { voiceFixture() })
        let cancelFields = descendants(cancel.window!.contentView!)
        let changed = cancelFields.first { $0.identifier?.rawValue == "voice-speech-provider" } as! NSPopUpButton
        changed.selectItem(at: 1); changed.sendAction(changed.action!, to: changed.target)
        cancel.window?.close(); RunLoop.current.run(until: Date().addingTimeInterval(0.05))
        guard MacVoiceSettings.read(defaults) == before else { throw MacTab5LocalError.invalid("Cancel saved voice settings") }
        let release = DispatchSemaphore(value: 0)
        var inspections = 0, validationFinished = false
        let duringSave = MacVoiceSettingsWindow(service: service, defaults: defaults, inspect: {
            stateLock.lock(); inspections += 1; let current = inspections; stateLock.unlock()
            if current == 2 { _ = release.wait(timeout: .now() + 4); stateLock.lock(); validationFinished = true; stateLock.unlock() }
            return voiceFixture()
        }, confirmDiscard: { true })
        let duringFields = descendants(duringSave.window!.contentView!)
        let duringButton = duringFields.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
        try pump { duringButton.isEnabled }
        let duringProvider = duringFields.first { $0.identifier?.rawValue == "voice-speech-provider" } as! NSPopUpButton
        duringProvider.selectItem(at: 1); duringProvider.sendAction(duringProvider.action!, to: duringProvider.target)
        duringButton.performClick(nil)
        try pump { stateLock.lock(); defer { stateLock.unlock() }; return inspections >= 2 }
        duringFields.compactMap { $0 as? NSButton }.first { $0.title == "取消" }!.performClick(nil)
        release.signal()
        try pump { stateLock.lock(); defer { stateLock.unlock() }; return validationFinished }
        RunLoop.current.run(until: Date().addingTimeInterval(0.05))
        guard MacVoiceSettings.read(defaults) == before else { throw MacTab5LocalError.invalid("Late save validation wrote after Cancel") }
        let legacySuite = "AI-bot-voice-legacy-ui-" + UUID().uuidString, legacyDefaults = UserDefaults(suiteName: legacySuite)!
        defer { legacyDefaults.removePersistentDomain(forName: legacySuite) }
        legacyDefaults.set("doubao", forKey: MacSpeechProvider.key)
        for (name, source) in [("entry", Optional<String>.none), ("mac-automatic", Optional("pc"))] {
            legacyDefaults.set(source, forKey: MacVoiceCaptureSource.preferenceKey)
            let snapshot = NSDictionary(dictionary: legacyDefaults.persistentDomain(forName: legacySuite)!)
            let legacy = MacVoiceSettingsWindow(service: service, defaults: legacyDefaults, inspect: { voiceFixture() })
            let legacyControls = descendants(legacy.window!.contentView!)
            let legacySave = legacyControls.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
            try pump { legacySave.isEnabled }
            let picker = legacyControls.first { $0.identifier?.rawValue == "voice-recording-microphone" } as! NSPopUpButton
            guard picker.titleOfSelectedItem?.hasPrefix("原设置") == true else { throw MacTab5LocalError.invalid("Legacy routing was silently replaced in the microphone picker") }
            try validateSettings(legacy.window!, name: "voice-legacy-" + name, output: output)
            legacyControls.compactMap { $0 as? NSButton }.first { $0.title == "取消" }!.performClick(nil)
            guard NSDictionary(dictionary: legacyDefaults.persistentDomain(forName: legacySuite)!) == snapshot else { throw MacTab5LocalError.invalid("Legacy settings changed while previewing or cancelling") }
        }
        print("MAC_VOICE_SETTINGS_UI_OK single microphone picker; automatic/system/specific choices; async load; live removal; cancellation; fixtures only")
    }

    private static func validateEditorBehaviors(root:URL,defaults:UserDefaults) throws {
        let store = MacBirthdays(directory:root.appendingPathComponent("birthday-editor")), window = MacBirthdayWindow(store:store)
        guard let content = window.window?.contentView else { throw MacTab5Error.invalidPacket }
        let all = descendants(content)
        let name = all.first { $0.identifier?.rawValue == "birthday-name" } as! NSTextField
        let calendar = all.first { $0.identifier?.rawValue == "birthday-calendar" } as! NSPopUpButton
        let remind = all.first { $0.identifier?.rawValue == "birthday-remind" } as! NSPopUpButton
        let leap = all.compactMap { $0 as? NSButton }.first { $0.title.hasPrefix("闰月") }!
        guard remind.indexOfSelectedItem == 3,!leap.isEnabled else { throw MacTab5Error.invalidPacket }
        calendar.selectItem(at:1); calendar.sendAction(calendar.action!,to:calendar.target); leap.state = .on
        calendar.selectItem(at:0); calendar.sendAction(calendar.action!,to:calendar.target)
        guard !leap.isEnabled,leap.state == .off else { throw MacTab5Error.invalidPacket }
        name.stringValue = "重复应用验证"
        let apply = all.compactMap { $0 as? NSButton }.first { $0.title == "添加到列表" }!
        apply.performClick(nil); apply.performClick(nil)
        let table = all.compactMap { $0 as? MacSettingsTable }.first!
        guard table.rows.count == 1,try store.file.read().isEmpty else { throw MacTab5Error.invalidPacket }
        window.close()
        let page = MacBridgeSettingsPage(), controls = MacDeviceDataControls(page:page,device:.init(kind:"tab5",name:"测试"),defaults:defaults)
        let quota = controls.sources.first { $0.0 == "quotas" }!.1, before = controls.providers.map { $0.1.state }
        quota.performClick(nil)
        guard controls.providers.allSatisfy({ !$0.1.isEnabled }),before == controls.providers.map({ $0.1.state }) else { throw MacTab5Error.invalidPacket }
        quota.performClick(nil); guard controls.providers.allSatisfy({ $0.1.isEnabled }) else { throw MacTab5Error.invalidPacket }
    }

    private static func validateGallery(output:URL,root:URL) throws {
        let gallery = try MacGalleryConnectionValidation.fixture(root)
        let browser = MacGalleryBrowser(gallery:gallery)
        guard let window = browser.window else { throw MacTab5Error.invalidPacket }
        window.contentView?.layoutSubtreeIfNeeded()
        let deadline = Date().addingTimeInterval(5)
        while browser.stage.comparison.canvas.image == nil && Date() < deadline { RunLoop.main.run(until:Date().addingTimeInterval(0.02)) }
        guard browser.stage.comparison.canvas.image != nil else { throw MacTab5LocalError.invalid("Gallery image load fixture") }
        let work = try gallery.browserWorks("painting")[0], data = try gallery.browserPage(work,frame:0)
        let page = MacGalleryPage(work:work,frame:0,image:NSImage(data:data.0)!,hd:false,guide:data.1)
        let fullscreen = MacGalleryFullscreen(page:page,screen:nil,navigate:{ _ in })
        guard let full = fullscreen.window else { throw MacTab5Error.invalidPacket }
        let defaultSize=window.contentView!.bounds.size
        if let area=NSScreen.main?.visibleFrame {
            guard window.frame.width<=area.width+1,window.frame.height<=area.height+1,
                  defaultSize.width>=min(1180,area.width-32)-1,
                  defaultSize.height>=min(800,area.height-32-(window.frame.height-defaultSize.height))-1 else {
                throw MacTab5LocalError.invalid("Gallery default window did not respect the roomier work-area size")
            }
        }
        for (label,w,size) in [("gallery-loaded",window,defaultSize),("gallery-minimum",window,NSSize(width:960,height:580)),("gallery-fullscreen",full,NSSize(width:1440,height:900)),("gallery-fullscreen-narrow",full,NSSize(width:860,height:650))] {
            w.setContentSize(size)
            let stage = w === window ? browser.stage:fullscreen.stage
            for reading in [false,true] {
                stage.comparison.reading = reading
                for (name,appearance) in [("light",NSAppearance.Name.aqua),("dark",.darkAqua)] {
                    w.appearance = NSAppearance(named:appearance); w.contentView?.layoutSubtreeIfNeeded()
                    guard stage.comparison.canvas.bounds.height > 100,stage.comparison.canvas.bounds.width > 100 else { throw MacTab5LocalError.invalid("Gallery image area collapsed") }
                    if reading { guard !stage.comparison.reader.isHidden, !stage.comparison.canvas.frame.intersects(stage.comparison.reader.frame) else { throw MacTab5Error.invalidPacket } }
                    try render(w.contentView!,to:output.appendingPathComponent("\(label)-\(reading ? "reading":"image")-\(name).png"))
                }
            }
        }
        let canvas = fullscreen.stage.comparison.canvas
        canvas.zoom(to:4); canvas.move(by:NSPoint(x:100000,y:-100000))
        guard canvas.zoom == 4,canvas.imageBounds.minX <= 1,canvas.imageBounds.maxX >= canvas.bounds.maxX-1 else { throw MacTab5Error.invalidPacket }
        canvas.resetView(); guard canvas.zoom == 1,canvas.pan == .zero else { throw MacTab5Error.invalidPacket }
        func key(_ code:UInt16,_ characters:String) -> NSEvent { NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:[],timestamp:0,windowNumber:full.windowNumber,context:nil,characters:characters,charactersIgnoringModifiers:characters,isARepeat:false,keyCode:code)! }
        fullscreen.stage.comparison.reading = false
        guard fullscreen.stage.key(key(34,"i")),fullscreen.stage.comparison.reading else { throw MacTab5Error.invalidPacket }
        guard fullscreen.stage.key(key(124,"")),fullscreen.stage.comparison.reader.selectedIndex == 1 else { throw MacTab5Error.invalidPacket }
        guard fullscreen.stage.key(key(53,"")),!fullscreen.stage.comparison.reading else { throw MacTab5Error.invalidPacket }
        // Actual shared NSTextView in both ordinary and full-screen stages.
        // Render the same isolated original/interpretation fixtures, never altering a pack.
        let verse = "橋畔垂楊下碧溪。君家元在北橋西。來時不似人間世。日暖花香山鳥啼。"
        let verseLines = "橋畔垂楊下碧溪。\n君家元在北橋西。\n來時不似人間世。\n日暖花香山鳥啼。"
        let long = "题名\n\n原有一行。\r\n原有二行。\n\n" + String(repeating:"文",count:2000) + "\n独立落款"
        let longLines = long.replacingOccurrences(of:"\r\n",with:"\n")
        let originalWork = try gallery.browserWorks("calligraphy")[0], originalData = try gallery.browserPage(originalWork,frame:0)
        for (name,title,raw,expected) in [("verse","书七言绝句",verse,verseLines),("long","书札",long,longLines)] {
            var guide = originalData.1
            guide["title"] = title; guide["transcription"] = raw; guide["explanation"] = "独立释文。"
            let fixture = MacGalleryPage(work:originalWork,frame:0,image:NSImage(data:originalData.0)!,hd:false,guide:guide)
            for (label,w,stage,size) in [("normal",window,browser.stage,NSSize(width:1020,height:720)),
                                        ("fullscreen",full,fullscreen.stage,NSSize(width:1440,height:900))] {
                w.setContentSize(size); w.appearance = NSAppearance(named:.aqua)
                stage.update(fixture); stage.comparison.reading = true
                w.contentView?.layoutSubtreeIfNeeded()
                let reader = stage.comparison.reader
                guard let button = descendants(reader).compactMap({ $0 as? NSButton }).first(where:{$0.title == "原文"}) else { throw MacTab5Error.invalidPacket }
                button.performClick(nil); w.contentView?.layoutSubtreeIfNeeded()
                guard let scroll = reader.subviews.compactMap({ $0 as? NSScrollView }).first(where:{ !$0.isHidden }),
                      let text = scroll.documentView as? NSTextView, reader.selectedIndex == 2,
                      text.string == expected + "\n\n独立释文。", !text.isEditable, text.isSelectable,
                      scroll.hasVerticalScroller, !text.isHorizontallyResizable,
                      let manager = text.layoutManager, let container = text.textContainer,
                      container.widthTracksTextView else { throw MacTab5LocalError.invalid("Original reader display/scroll mismatch") }
                manager.ensureLayout(for:container)
                let firstBreak = (expected as NSString).range(of:"\n").location
                let first = manager.lineFragmentRect(forGlyphAt:manager.glyphIndexForCharacter(at:0),effectiveRange:nil)
                let second = manager.lineFragmentRect(forGlyphAt:manager.glyphIndexForCharacter(at:firstBreak+1),effectiveRange:nil)
                guard second.minY > first.minY else { throw MacTab5LocalError.invalid("Original reader line boundary lost") }
                text.scrollToBeginningOfDocument(nil)
                try render(w.contentView!,to:output.appendingPathComponent("gallery-original-\(name)-\(label).png"))
                if name == "long" {
                    let initialY = scroll.contentView.bounds.minY
                    text.scrollRangeToVisible(NSRange(location:(text.string as NSString).length-1,length:1))
                    guard scroll.contentView.bounds.minY > initialY else { throw MacTab5LocalError.invalid("Long original cannot scroll") }
                    text.scrollToBeginningOfDocument(nil)
                }
            }
        }
        window.close(); full.close()
    }

    private static func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }

    @MainActor private static func validatePermissionSetup(output: URL) throws {
        typealias Step = MacPermissionSetup.Step
        typealias State = MacPermissionSetup.State
        let pending: [Step: State] = [.location: .request, .speech: .allowed, .microphone: .request,
            .notifications: .settings, .terminal: .openApp, .music: .request, .spotify: .unavailable,
            .systemEvents: .allowed, .bluetooth: .request, .localNetwork: .settings, .accessibility: .settings]
        guard MacPermissionSetup.location(enabled: false, status: .notDetermined) == .unused else { throw MacTab5Error.unconfirmed }
        let setup = MacPermissionSetupWindow(readState: { pending[$0] ?? .unused }, request: { _, _ in })
        guard let window = setup.window, let content = window.contentView else { throw MacTab5Error.unavailable }
        let buttons = descendants(content).compactMap { $0 as? NSButton }
        let labels = descendants(content).compactMap { $0 as? NSTextField }
        func button(_ step: Step) -> NSButton? { buttons.first { $0.identifier?.rawValue == "permission-\(step)" } }
        func status(_ step: Step) -> String? { labels.first { $0.identifier?.rawValue == "permission-status-\(step)" }?.stringValue }
        setup.display(pending, active: .microphone)
        let reveal = buttons.first { $0.title == "在 Finder 中显示当前 App" }
        guard button(.terminal)?.title == "打开并授权…", button(.notifications)?.title == "打开通知设置…",
              button(.speech)?.isHidden == true, buttons.contains(where: { $0.title == "稍后完成" }),
              reveal?.isHidden == true else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions", output: output)
        let upgradeSteps = MacPermissionSetup.pendingSteps(pending, mode: .upgrade)
        setup.configurePresentation(mode: .upgrade, steps: upgradeSteps)
        setup.display(pending)
        guard let terminal = button(.terminal), let location = button(.location),
              terminal.isHiddenOrHasHiddenAncestor, !location.isHiddenOrHasHiddenAncestor,
              button(.notifications)?.isHiddenOrHasHiddenAncestor == false else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-upgrade", output: output)
        var updated = Dictionary(uniqueKeysWithValues: Step.allCases.map { ($0, State.allowed) })
        updated[.accessibility] = .settings
        setup.configurePresentation(mode: .upgrade, steps: [.accessibility])
        setup.display(updated)
        guard button(.accessibility)?.isEnabled == true,
              button(.accessibility)?.title == "授权当前 App…",
              reveal?.isHidden == false,
              buttons.contains(where: { $0.title == "稍后完成" && $0.isEnabled }),
              status(.accessibility) == "当前 App 未授权"
        else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-accessibility", output: output)
        updated[.accessibility] = .conflictingCopy
        setup.display(updated)
        guard status(.accessibility) == "请先完成安装", button(.accessibility)?.isHidden == true,
              reveal?.isHidden == false else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-install", output: output)
        updated[.accessibility] = .request
        updated[.systemEvents] = .openApp
        setup.configurePresentation(mode: .upgrade, steps: [.systemEvents, .accessibility])
        setup.display(updated)
        guard status(.accessibility) == "已授权，输入待确认", button(.accessibility)?.title == "确认输入权限…",
              status(.systemEvents) == "尚未检查", button(.systemEvents)?.title == "检查状态…",
              reveal?.isHidden == true else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-input", output: output)
        updated[.systemEvents] = .request
        setup.display(updated)
        guard status(.accessibility) == "已授权，输入待确认", button(.systemEvents)?.title == "授权系统事件…"
        else { throw MacTab5Error.unconfirmed }
        updated[.accessibility] = .allowed
        updated[.systemEvents] = .openApp
        setup.configurePresentation(mode: .upgrade, steps: [.systemEvents])
        setup.display(updated)
        let summary = labels.first { $0.identifier?.rawValue == "permission-summary" }
        guard summary?.stringValue == "系统事件尚未检查，可按需检查。",
              buttons.contains(where: { $0.title == "关闭" }) else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-system-events-unchecked", output: output)
        updated[.systemEvents] = .lastCheckedAllowed
        setup.display(updated)
        guard status(.systemEvents) == "上次检查已授权", button(.systemEvents)?.isHidden == true
        else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-system-events-last-checked", output: output)
        updated[.notifications] = .request
        setup.configurePresentation(mode: .upgrade, steps: [.notifications, .systemEvents])
        setup.display(updated)
        let notificationSettings = buttons.first { $0.identifier?.rawValue == "permission-notification-settings" }
        guard button(.notifications)?.title == "允许通知…", notificationSettings?.isHidden == false,
              labels.contains(where: { $0.stringValue.contains("屏幕右上角的系统提示中点「允许」") }),
              summary?.stringValue == "通知可单独处理，不影响其他权限。" else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-notification-independent", output: output)
        updated[.notifications] = .allowed
        setup.configurePresentation(mode: .upgrade, steps: [.systemEvents, .accessibility])
        updated[.systemEvents] = .allowed
        setup.display(updated)
        guard Step.allCases.allSatisfy({ button($0)?.isHidden == true }),
              status(.accessibility) == "已授权", status(.systemEvents) == "已授权",
              buttons.contains(where: { $0.title == "完成" }), reveal?.isHidden == true else { throw MacTab5Error.unconfirmed }
        try validateSettings(window, name: "system-permissions-granted", output: output)
        window.close()
    }

    private static func validateSettings(_ window: NSWindow, name: String, output: URL, tools:MacTab5ToolsWindow? = nil) throws {
        guard let content = window.contentView,
              let footer = descendants(content).first(where: { $0.identifier?.rawValue == "settings-footer" }) else { throw MacTab5Error.invalidPacket }
        let tabs = descendants(content).compactMap { $0 as? MacBridgeSettingsTabs }.first
        let original = content.frame.size
        if name == "runtime" {
            guard original.width >= window.contentMinSize.width, original.width == 800 else { throw MacTab5LocalError.invalid("Runtime artwork narrowed the diagnostic viewport") }
        }
        for index in 0..<(tabs?.pages.count ?? 1) {
            window.setContentSize(original); content.layoutSubtreeIfNeeded()
            let before = window.frame, viewport = tabs?.frame.size
            if let tools, let page = MacTab5ToolsWindow.Page(rawValue:index) {
                tools.selectPage(page)
                let visible = descendants(content).compactMap { $0 as? NSButton }.filter {
                    $0.identifier?.rawValue.hasPrefix("settings-tab-") == true && !$0.isHiddenOrHasHiddenAncestor
                }
                guard visible.map({ $0.tag }).sorted() == (page == .firmware ? [2] : [0,1,3]) else { throw MacTab5Error.invalidPacket }
            } else { tabs?.select(index) }
            content.layoutSubtreeIfNeeded()
            guard window.frame == before, tabs?.frame.size == viewport else { throw MacTab5LocalError.invalid("Switching settings tabs changed the viewport") }
            for (sizeName, size) in [("default", original), ("minimum", window.contentMinSize)] {
                window.setContentSize(size); content.layoutSubtreeIfNeeded()
                if name == "runtime", abs(content.frame.width - size.width) > 1 { throw MacTab5LocalError.invalid("Runtime diagnostics could not retain requested width") }
                guard footer.enclosingScrollView == nil,
                      content.bounds.contains(footer.convert(footer.bounds, to: content)) else { throw MacTab5Error.invalidPacket }
                let footerButtons = descendants(footer).compactMap { $0 as? NSButton }
                if let cancel = footerButtons.first(where: { $0.title == "取消" }) {
                    // Native rounded button frames include focus-ring margins;
                    // AppKit lays out their visible alignment rectangles.
                    let cancelFrame = cancel.convert(cancel.alignmentRect(forFrame: cancel.bounds), to: content)
                    for save in footerButtons where save.title.hasPrefix("保存") {
                        let saveFrame = save.convert(save.alignmentRect(forFrame: save.bounds), to: content)
                        guard cancelFrame.maxX < saveFrame.minX, abs(cancelFrame.midY - saveFrame.midY) <= 1,
                              cancel.keyEquivalent == "\u{1b}", save.keyEquivalent == "\r" else {
                            throw MacTab5LocalError.invalid("Save/Cancel order or keyboard actions differ on " + name + "; cancel=" + String(describing: cancelFrame) + "; save=" + String(describing: saveFrame) + "; keys=" + String(describing: cancel.keyEquivalent.utf8.map { Int($0) }) + "/" + String(describing: save.keyEquivalent.utf8.map { Int($0) }))
                        }
                    }
                }
                let pages = descendants(content).compactMap { $0 as? MacBridgeSettingsPage }.filter { !$0.isHiddenOrHasHiddenAncestor }
                for page in pages {
                    page.fitDocument()
                    guard let document = page.documentView, abs(document.frame.width - page.contentSize.width) < 1,
                          page.stack.frame.minX >= 23, page.stack.frame.maxX <= document.bounds.maxX - 23 else { throw MacTab5Error.invalidPacket }
                }
                for (appearance, suffix) in [(NSAppearance.Name.aqua, "light"), (.darkAqua, "dark")] {
                    window.appearance = NSAppearance(named: appearance)
                    for table in descendants(content).compactMap({ $0 as? MacSettingsTable }) {
                        table.table.headerView?.needsDisplay = true
                        table.table.headerView?.displayIfNeeded()
                    }
                    try render(content, to: output.appendingPathComponent("\(name)-tab\(index)-\(sizeName)-\(suffix).png"))
                }
                if sizeName == "default", let document = pages.first?.documentView {
                    window.appearance = NSAppearance(named: .aqua)
                    try render(document, to: output.appendingPathComponent(index == 0 ? name + "-full.png" : "\(name)-tab\(index)-full.png"))
                }
            }
        }
        window.setContentSize(original); if let tools { tools.selectPage(.wifi) } else { tabs?.select(0) }
    }

    private static func validatePinsAndCancel(root: URL, codex: MacTab5Codex, service: MacTab5Service, output: URL) throws {
        let ids = (0..<34).map { _ in UUID().uuidString.lowercased() }, hidden = UUID().uuidString.lowercased()
        let model = MacTab5Codex(store: .init(root: root.appendingPathComponent("pin-catalog"), key: { Data(repeating: 7, count: 32) }), enabled: { true }, call: { method, _ in
            method == "thread/list" ? ["data": ids.enumerated().map { ["id": $0.element, "name": String(repeating: "需要完整阅读的长标题与跨平台验证任务", count: 5) + String($0.offset), "cwd": "/fixture"] }] : [:]
        })
        model.refresh()
        let store = MacTaskPins(directory: root.appendingPathComponent("pin-editor")); try store.save([hidden, ids[1]])
        let pins = MacTaskPinsWindow(codex: model, store: store, permissions: {})
        let content = pins.window!.contentView!, controls = descendants(content)
        let count = controls.first { $0.identifier?.rawValue == "task-pin-count" } as! NSTextField
        let choices = controls.compactMap { $0 as? NSButton }.filter { $0.identifier?.rawValue.hasPrefix("task-pin-") == true }
        guard count.stringValue == "已选 2 / 32", choices.count == 35 else { throw MacTab5LocalError.invalid("Pin count or hidden selections missing") }
        for choice in choices where choice.state == .off { choice.performClick(nil) }
        guard count.stringValue == "已选 32 / 32", try store.read() == [hidden, ids[1]] else { throw MacTab5LocalError.invalid("Pin limit or transactional selection failed") }
        guard controls.compactMap({ $0 as? NSTextField }).contains(where: { $0.identifier?.rawValue == "task-pin-title" && $0.stringValue.count > 100 }),
              model.taskCatalog().allSatisfy({ ($0["title"] as? String ?? "").count <= 80 }) else { throw MacTab5LocalError.invalid("Local full titles changed the wire catalog") }
        let draft = pins.window!.delegate as! MacSettingsDraft
        var confirmations = 0, closed = false
        draft.confirmDiscard = { confirmations += 1; return false }
        let observer = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: pins.window, queue: nil) { _ in closed = true }
        let cancel = controls.compactMap { $0 as? NSButton }.first { $0.title == "取消" }!
        cancel.performClick(nil)
        guard confirmations == 1, !closed, draft.hasChanges else { throw MacTab5LocalError.invalid("Cancel bypassed unsaved-change protection") }
        try validateSettings(pins.window!, name: "task-pins-long", output: output)
        for label in controls.compactMap({ $0 as? NSTextField }).filter({ $0.identifier?.rawValue == "task-pin-title" }) {
            guard label.lineBreakMode == .byWordWrapping, label.frame.width > 400, label.frame.height > 20 else { throw MacTab5LocalError.invalid("Pin titles not wrapped to viewport") }
        }
        draft.confirmDiscard = { true }; cancel.performClick(nil)
        NotificationCenter.default.removeObserver(observer)
        guard closed, try store.read() == [hidden, ids[1]] else { throw MacTab5LocalError.invalid("Cancel saved pin changes") }
        let savedPins = MacTaskPinsWindow(codex: model, store: store, permissions: {})
        let savedControls = descendants(savedPins.window!.contentView!)
        savedControls.compactMap { $0 as? NSButton }.first { $0.identifier?.rawValue == "task-pin-" + ids[0] }!.performClick(nil)
        savedControls.compactMap { $0 as? NSButton }.first { $0.title == "保存" }!.performClick(nil)
        guard try store.read() == [hidden, ids[1], ids[0]] else { throw MacTab5LocalError.invalid("Saving dropped hidden pins or original order") }
        // Real computer-control Cancel, with an injected answer to its native guard.
        let computer = MacComputerWindow(service: service, music: {})
        let computerFields = descendants(computer.window!.contentView!)
        let editable = computerFields.compactMap { $0 as? NSTextField }.first { $0.isEditable }!
        let before = try service.computer.launchers.load(); editable.stringValue = "unsaved fixture"
        let computerDraft = computer.window!.delegate as! MacSettingsDraft
        computerDraft.confirmDiscard = { true }
        computerFields.compactMap { $0 as? NSButton }.first { $0.title == "取消" }!.performClick(nil)
        guard try service.computer.launchers.load() == before else { throw MacTab5LocalError.invalid("Computer Cancel changed stored launchers") }
        print("MAC_SETTINGS_TRANSACTION_UI_OK pin wrapping/count/limit/hidden-order/save/cancel; computer Cancel; no foreground dialogs")
    }

    private static func validateModal() throws {
        let form = MacBridgeSettingsForm("布局验证", subtitle: "仅使用测试数据。", height: 380)
        let content = form.window!.contentView!
        let save = descendants(content).compactMap { $0 as? NSButton }.first { $0.title == "保存" }!
        let cancel = descendants(content).compactMap { $0 as? NSButton }.first { $0.title == "取消" }!
        form.prepare(validating: { "请修正输入" }); save.performClick(nil)
        guard form.status.stringValue == "请修正输入", save.keyEquivalent == "\r", cancel.keyEquivalent == "\u{1b}" else { throw MacTab5Error.invalidPacket }
        var closed = false
        let observer = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: form.window, queue: nil) { _ in closed = true }
        cancel.performClick(nil); NotificationCenter.default.removeObserver(observer)
        guard closed else { throw MacTab5LocalError.invalid("Non-modal Cancel did not close") }
        let valid = MacBridgeSettingsForm("保存验证", subtitle: "仅使用测试数据。", height: 380)
        valid.prepare(); var accepted = false
        let saved = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: valid.window, queue: nil) { _ in accepted = true }
        descendants(valid.window!.contentView!).compactMap { $0 as? NSButton }.first { $0.title == "保存" }!.performClick(nil)
        NotificationCenter.default.removeObserver(saved)
        guard accepted else { throw MacTab5LocalError.invalid("Non-modal Save did not close") }
    }

    private static func validateDeviceCenter(_ controller: MacTab5Window, output: URL) throws {
        guard let window = controller.window, let content = window.contentView,
              let tabs = content.subviews.compactMap({ $0 as? NSTabView }).first,
              tabs.tabViewItems.map(\.label) == ["我的设备", "账号数据", "桥接设置"] else { throw MacTab5Error.invalidPacket }
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        func click(_ id: String) throws {
            guard let button = descendants(content).compactMap({ $0 as? NSButton }).first(where: { $0.identifier?.rawValue == id }) else { throw MacTab5Error.invalidPacket }
            button.performClick(nil); content.layoutSubtreeIfNeeded()
        }
        func checkPages() throws {
            content.layoutSubtreeIfNeeded()
            for page in descendants(content).compactMap({ $0 as? MacBridgeSettingsPage }) where !page.isHiddenOrHasHiddenAncestor {
                page.fitDocument()
                guard let document = page.documentView, abs(document.frame.width - page.contentSize.width) < 1 else { throw MacTab5Error.invalidPacket }
                let cards = descendants(document).compactMap { $0 as? MacBridgeActionCard }
                let ids = cards.compactMap { $0.identifier?.rawValue }
                if ids.contains("tab5-display") && ids != ["tab5-display","tab5-data","tab5-connect","tab5-voice","birthday-settings","agenda","computer-control","gallery-browser","task-pins"] { throw MacTab5Error.invalidPacket }
                if ids.contains("esp8266-cycle") && ids != ["esp8266-cycle","esp8266-data","esp8266-connect","esp8266-appearance"] { throw MacTab5Error.invalidPacket }
                for card in cards {
                    let frame = card.convert(card.bounds, to: document)
                    guard frame.width >= 200, frame.width <= 240.5, document.bounds.insetBy(dx: -1, dy: -1).contains(frame) else {
                        throw MacTab5LocalError.invalid("Card bounds: \(card.identifier?.rawValue ?? "") \(frame), document \(document.bounds)")
                    }
                }
                for (index, card) in cards.enumerated() {
                    for other in cards.dropFirst(index + 1) where card.convert(card.bounds, to: document).intersects(other.convert(other.bounds, to: document)) { throw MacTab5Error.invalidPacket }
                }
            }
        }
        for (name, size) in [("default", NSSize(width: 920, height: 620)), ("minimum", NSSize(width: 820, height: 500)), ("large", NSSize(width: 1320, height: 800))] {
            window.setContentSize(size); try checkPages()
            let grids = descendants(content).compactMap { $0 as? MacBridgeCardGrid }.filter { !$0.isHiddenOrHasHiddenAncestor }
            guard grids.first?.columns == (name == "minimum" ? 2:3) else { throw MacTab5LocalError.invalid("Card columns: \(name) = \(grids.first?.columns ?? 0), content \(content.frame.size)") }
            for (appearance, suffix) in [(NSAppearance.Name.aqua, "light"), (.darkAqua, "dark")] {
                window.appearance = NSAppearance(named: appearance)
                try render(content, to: output.appendingPathComponent("device-center-\(name)-\(suffix).png"))
            }
        }
        window.appearance = NSAppearance(named: .aqua); window.setContentSize(NSSize(width: 920, height: 620))
        for (index, name, actions) in [(1, "accounts", ["account-weather-stocks", "account-stocks", "account-quotas", "quota-trend"]),
                                       (2, "bridge", ["bridge-status", "updates", "configuration-backup", "notifications", "system-permissions", "runtime-health", "about"])] {
            tabs.selectTabViewItem(at: index); try checkPages()
            for id in actions { try click(id) }
            try render(content, to: output.appendingPathComponent("device-center-\(name).png"))
            if name == "bridge", let card = descendants(content).compactMap({ $0 as? MacBridgeActionCard }).first(where: { $0.identifier?.rawValue == "updates" }) {
                controller.setAvailableUpdates(2)
                guard card.showsUpgradeArrow else { throw MacTab5LocalError.invalid("Available updates did not show the card arrow") }
                for (appearance, suffix) in [(NSAppearance.Name.aqua, "light"), (.darkAqua, "dark")] {
                    window.appearance = NSAppearance(named: appearance)
                    try render(content, to: output.appendingPathComponent("device-center-update-arrow-\(suffix).png"))
                }
                window.appearance = NSAppearance(named: .aqua)
                controller.setAvailableUpdates(0)
                guard !card.showsUpgradeArrow else { throw MacTab5LocalError.invalid("The update arrow remained after clearing the count") }
            }

        }
        tabs.selectTabViewItem(at: 0); try click("device-esp8266"); try checkPages()
        for id in ["cycle", "data", "connect", "appearance"] { try click("esp8266-" + id) }
        let management = controller.managementMenu(for:"esp8266")
        management.performActionForItem(at:3)
        management.performActionForItem(at:4)
        try render(content, to: output.appendingPathComponent("device-center-esp8266.png"))
        try click("device-tab5"); try checkPages()
    }
    static func render(_ view: NSView, to url: URL) throws {
        view.layoutSubtreeIfNeeded()
        guard view.bounds.width >= 100, view.bounds.height >= 100, let bitmap = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { throw MacTab5Error.unavailable }
        let appearance = view.effectiveAppearance
        appearance.performAsCurrentDrawingAppearance { view.cacheDisplay(in: view.bounds, to: bitmap) }
        // AppKit view caches retain transparency outside controls. Composite the
        // native drawing over the window's semantic background for inspection.
        let drawing = NSImage(size: view.bounds.size); drawing.addRepresentation(bitmap)
        let opaque = NSImage(size: view.bounds.size)
        opaque.lockFocus()
        appearance.performAsCurrentDrawingAppearance { NSColor.windowBackgroundColor.setFill(); NSRect(origin: .zero, size: view.bounds.size).fill(); drawing.draw(in: NSRect(origin: .zero, size: view.bounds.size)) }
        opaque.unlockFocus()
        guard let tiff = opaque.tiffRepresentation, let composed = NSBitmapImageRep(data: tiff), let bytes = composed.representation(using: .png, properties: [:]), bytes.count > 1000 else { throw MacTab5Error.unavailable }
        try bytes.write(to: url, options: .withoutOverwriting)
    }
}
