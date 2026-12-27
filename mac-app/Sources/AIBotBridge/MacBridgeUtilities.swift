import AppKit
import ServiceManagement
import UserNotifications
import UniformTypeIdentifiers

enum MacLoginItem {
    static var enabled: Bool { SMAppService.mainApp.status == .enabled }
    static func setEnabled(_ value: Bool) throws {
        if value { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
    }
    static var description: String {
        switch SMAppService.mainApp.status {
        case .enabled: return "已设为登录后启动"
        case .requiresApproval: return "等待系统批准，可在系统设置 → 通用 → 登录项中启用"
        case .notFound: return "请从完整的 AI-bot.app 应用包启动后设置"
        default: return "未启用登录后启动"
        }
    }
}

final class MacESPConnectionTools {
    static func canTest(enabled: Bool, mode: String?, usb: Bool, busy: Bool) -> Bool {
        enabled && mode == "auto" && usb && !busy
    }

    static func confirm(ready: () -> Bool, ask: () -> Bool) -> Bool {
        ready() && ask() && ready()
    }

    let details: MacSettingsButton
    let fallback: MacSettingsButton
    private let available: () -> Bool

    init(available: @escaping () -> Bool, details: @escaping () -> Void, test: @escaping () -> Void) {
        self.available = available
        self.details = MacSettingsButton(key:"connection.esp_details", details)
        self.fallback = MacSettingsButton(key:"tray.fallback_title") { if available() { test() } }
        refresh()
    }
    func refresh() { fallback.isHidden = !available() }
}

final class MacInformationWindow: NSWindowController {
    private let text = MacBridgeSettingsStyle.label(""), capture: () -> String
    private let content:UiText.Value?
    private let presentationCapture:(()->UiText.Value)?
    private var timer: Timer?
    init(_ title: String, titleKey: String? = nil, subtitle: String = "", subtitleKey:String? = nil, live: Bool = false, width: CGFloat = 760, height: CGFloat = 620, actions: [NSButton] = [], content:UiText.Value? = nil, presentationCapture:(()->UiText.Value)? = nil, capture: @escaping () -> String) {
        self.capture = capture;self.content=content;self.presentationCapture=presentationCapture; super.init(window: MacBridgeSettingsStyle.window(title, width: width, height: height, minimumHeight: min(height,440)))
        let page = MacBridgeSettingsPage()
        if let titleKey { page.headingKey(titleKey,subtitleKey:subtitleKey); if let window { UiText.bind(window) { $0.title="AI-bot · "+UiText.get(titleKey) } } }
        else { page.heading(title, subtitle: subtitle) }
        text.isSelectable = true; page.add(text)
        window?.contentView = MacBridgeSettingsShell(body: page, actions: actions)
        refresh(); if live { timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.refresh() } }
    }
    convenience init(_ title:UiText.Value,subtitle:UiText.Value? = nil,live:Bool = false,width:CGFloat = 760,height:CGFloat = 620,actions:[NSButton] = [],presentationCapture:(()->UiText.Value)? = nil,capture:@escaping () -> String) {
        precondition(title.arguments.isEmpty && (subtitle?.arguments.isEmpty ?? true))
        self.init(title.text,titleKey:title.key,subtitle:subtitle?.text ?? "",subtitleKey:subtitle?.key,live:live,width:width,height:height,actions:actions,presentationCapture:presentationCapture,capture:capture)
    }
    required init?(coder: NSCoder) { fatalError() }
    deinit { timer?.invalidate() }
    private func refresh() { if let presentationCapture { UiText.set(text,presentationCapture());return };if let content { UiText.set(text,content);return };let value = capture(); if text.stringValue != value { UiText.raw(text,value) } }
    func open() { refresh(); MacSettingsControls.open(self) }
}

struct MacNotificationOptions: Codable {
    var completion = true, attention = true, quota = true, health = true, sound = true, quiet = false
    var quietStart = 1320, quietEnd = 480
    func validate() throws { guard (0..<1440).contains(quietStart), (0..<1440).contains(quietEnd), !quiet || quietStart != quietEnd else { throw MacTab5LocalError.invalid("勿扰开始和结束时间须不同。") } }
    func isQuiet(_ date: Date) -> Bool { let c = Calendar.current, m = c.component(.hour, from: date) * 60 + c.component(.minute, from: date); return quiet && (quietStart < quietEnd ? m >= quietStart && m < quietEnd : m >= quietStart || m < quietEnd) }
}
final class MacNotifications {
    let file: MacProfileFile<MacNotificationOptions>
    private let quotaWarnings: MacQuotaWarnings
    private let deliver: (UNNotificationRequest, @escaping (Error?) -> Void) -> Void
    init(directory: URL? = nil, deliver: @escaping (UNNotificationRequest, @escaping (Error?) -> Void) -> Void = {
        UNUserNotificationCenter.current().add($0,withCompletionHandler:$1)
    }) {
        file = .init("notifications.json",directory:directory,initial:{.init()},validate:{ try $0.validate() })
        quotaWarnings = MacQuotaWarnings(directory:directory)
        self.deliver = deliver
    }
    var usesSystemNotifications: Bool {
        guard let options = try? file.read() else { return false }
        return options.attention || options.quota || options.health
    }
    private struct Entry {
        let stamp: String, title: String, outcome: String
        let warnings: [MacQuotaWarning]
    }
    private var entries: [Entry] = []
    private var currentQuota: [MacQuotaWarning] = []
    var quotaSummary: String {
        currentQuota.map { $0.name + " · " + $0.summary }.joined(separator:"\n")
    }
    var history: [[String]] { entries.map { [$0.stamp,$0.title,UiText.get("notice."+$0.outcome,language:"zh-CN")] } }
    var localizedHistory: [[String]] {
        entries.flatMap { entry -> [[String]] in
            let outcome = UiText.get("notice."+entry.outcome)
            if entry.warnings.isEmpty { return [[entry.stamp, entry.title, outcome]] }
            return entry.warnings.map { [entry.stamp, $0.name + " · " + $0.summary, outcome] }
        }
    }
    private func append(_ stamp: String, _ title: String, _ outcome: String, _ warnings: [MacQuotaWarning] = []) {
        entries.insert(Entry(stamp:stamp,title:title,outcome:outcome,warnings:warnings),at:0)
        entries=Array(entries.prefix(100))
    }
    private var completions: [String: Int64] = [:], attention = Set<String>(), health = Set<String>()
    private var lastShown: [String: Date] = [:], initialized = false
    func observe(_ snapshot: MacStatusSnapshot, deviceOnline: Bool, healthKeys: [String],
                 quotaReadings: [MacQuotaReading] = []) {
        currentQuota = ["codex","claude","gemini"].compactMap { id in
            guard let estimate = snapshot.quotaForecast?[id], estimate.level != nil else { return nil }
            return MacQuotaWarning(provider:id,estimate:estimate)
        }
        guard let options = try? file.read() else { return }
        defer { initialized = true }
        for (id, state) in [("Codex", snapshot.codex), ("Claude", snapshot.claude)] {
            if initialized, state.completionAt > (completions[id] ?? 0), state.completionActive { record("completion", UiText.format("notification.task_complete", id), options: options, onDevice: deviceOnline) }
            completions[id] = max(state.completionAt, completions[id] ?? 0)
            if state.needsInput { if attention.insert(id).inserted, initialized { record("attention", UiText.format("notification.attention", id), options: options) } } else { attention.remove(id) }
        }
        if let gemini = snapshot.gemini {
            let last = completions["Gemini"] ?? 0
            if initialized, gemini.completionActive, gemini.completionSequence > last {
                record("completion", UiText.format("notification.task_complete", "Gemini"),
                       options: options, systemCompletion: true)
            }
            completions["Gemini"] = max(last, gemini.completionSequence)
        }
        if let warnings = try? quotaWarnings.consume(quotaReadings,at:snapshot.capturedAt), !warnings.isEmpty {
            record("quota",warnings.map(\.message).joined(separator:"\n"),options:options,
                   now:snapshot.capturedAt,warnings:warnings)
        }
        let current = Set(healthKeys)
        if initialized, !current.subtracting(health).isEmpty { record("health", UiText.get("notification.health"), options: options) }; health = current
    }
    static func outcome(kind:String, options:MacNotificationOptions, at:Date, last:Date?, onDevice:Bool) -> String {
        UiText.get("notice."+outcomeCode(kind:kind,options:options,at:at,last:last,onDevice:onDevice),language:"zh-CN")
    }
    static func outcomeCode(kind:String, options:MacNotificationOptions, at:Date, last:Date?, onDevice:Bool) -> String {
        let enabled = kind == "completion" ? options.completion : kind == "attention" ? options.attention : kind == "health" ? options.health : options.quota
        if kind == "completion" && onDevice { return "on_device" }
        if !enabled { return "disabled" }
        if options.isQuiet(at) { return "quiet_result" }
        if let last, at.timeIntervalSince(last) < (kind == "quota" ? 300:10) { return "coalesced" }
        return kind == "completion" ? (options.sound ? "backup_sound":"sound_off") : "requested"
    }
    private func record(_ kind: String, _ title: String, options: MacNotificationOptions, onDevice:Bool = false, systemCompletion: Bool = false,
                        now: Date = Date(), warnings: [MacQuotaWarning] = []) {
        let stamp = DateFormatter.localizedString(from: now, dateStyle: .short, timeStyle: .medium)
        let key = systemCompletion ? "gemini" : kind
        var outcome = Self.outcomeCode(kind:kind,options:options,at:now,last:warnings.isEmpty ? lastShown[key] : nil,onDevice:onDevice)
        if systemCompletion && ["backup_sound","sound_off"].contains(outcome) { outcome = "requested" }
        append(stamp,title,outcome,warnings)
        guard ["requested","backup_sound","sound_off"].contains(outcome) else { return }; lastShown[key] = now
        if kind == "completion" && !systemCompletion { if options.sound { NSSound.beep() }; return }
        let content = UNMutableNotificationContent(); content.title = "AI-bot"; content.body = title
        if options.sound && (kind == "health" || systemCompletion) { content.sound = .default }
        let request = UNNotificationRequest(identifier:UUID().uuidString,content:content,trigger:nil)
        deliver(request) { [weak self] error in
            if error != nil { DispatchQueue.main.async { self?.append(stamp,title,"rejected",warnings) } }
        }
    }

}
final class MacNotificationWindow: NSWindowController {
    private let service: MacNotifications, status = MacBridgeSettingsStyle.note("")
    private let quotaSummary = MacBridgeSettingsStyle.note("")
    private var boxes: [NSButton] = [], timer: Timer?
    private var draftGuard: MacSettingsDraft?
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    private let start = NSTextField(), end = NSTextField(), quietRow = NSStackView(), table = MacSettingsTable(keys:["notice.time","notice.notification","notice.outcome"])
    init(service: MacNotifications, confirmDiscard: (() -> Bool)? = nil) {
        self.service = service; super.init(window: MacBridgeSettingsStyle.window(UiText.text("notice.title"), width: 680, height: 560))
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("notice.title"), subtitle: UiText.text("notice.subtitle"))
        do {
            let value = try service.file.read()
            for (name, selected) in zip(["notice.completion", "notice.attention", "notice.quota", "notice.health", "notice.sound", "notice.quiet"], [value.completion,value.attention,value.quota,value.health,value.sound,value.quiet]) {
                let box = UiText.checkbox(name); box.identifier = .init(name); box.state = selected ? .on : .off; boxes.append(box)
            }
            let toggles = NSGridView(views:[Array(boxes.prefix(3)),Array(boxes[3..<5]) + [NSView()]])
            toggles.columnSpacing = 24; toggles.rowSpacing = 12; page.add(toggles)
            page.add(boxes[5]); boxes[5].target = self; boxes[5].action = #selector(quietChanged)
            start.stringValue = String(format: "%02d:%02d", value.quietStart / 60, value.quietStart % 60); end.stringValue = String(format: "%02d:%02d", value.quietEnd / 60, value.quietEnd % 60)
            quietRow.spacing = 12
            for view in [MacBridgeSettingsStyle.label(UiText.text("notice.from")),start,MacBridgeSettingsStyle.label(UiText.text("notice.to")),end] { quietRow.addArrangedSubview(view) }
            start.widthAnchor.constraint(equalToConstant:90).isActive = true; end.widthAnchor.constraint(equalToConstant:90).isActive = true
            page.add(quietRow); quietChanged()
        } catch { UiText.raw(status,error.localizedDescription) }
        quotaSummary.identifier = .init("notification-quota-summary")
        page.add(quotaSummary)
        table.table.tableColumns[0].width = 164
        table.table.tableColumns[1].width = 270
        table.table.tableColumns[2].width = 116
        page.section(UiText.text("notice.history")); page.add(table); table.heightAnchor.constraint(equalToConstant: 220).isActive = true; table.rows = service.localizedHistory
        window?.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() }, MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        draftGuard = MacSettingsDraft(window) { [weak self] in guard let self else { return "" }; return MacSettingsDraft.values(self.boxes + [self.start,self.end]) }
        draftGuard?.confirmDiscard = confirmDiscard
        UiText.bind(self,slot:"history") { $0.refreshHistory() }
        timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.refreshHistory() }
    }
    private func refreshHistory() {
        let summary = service.quotaSummary
        quotaSummary.isHidden = summary.isEmpty
        quotaSummary.stringValue = UiText.get("quota.level.heading") + "\n" + summary
        table.translatedRows(service.localizedHistory)
    }
    deinit { timer?.invalidate() }
    required init?(coder: NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self) }
    @objc private func quietChanged() { quietRow.isHidden = boxes.count != 6 || boxes[5].state != .on }
    private func save() {
        func minutes(_ text: String) -> Int? { let fields = text.split(separator: ":",omittingEmptySubsequences:false); let p = fields.compactMap { Int($0) }; guard fields.count == 2, p.count == 2, (0...23).contains(p[0]), (0...59).contains(p[1]) else { return nil }; return p[0] * 60 + p[1] }
        guard boxes.count == 6, let from = minutes(start.stringValue), let to = minutes(end.stringValue) else { UiText.set(status,UiText.text("notice.invalid_time")); return }
        do {
            let value = MacNotificationOptions(completion: boxes[0].state == .on, attention: boxes[1].state == .on, quota: boxes[2].state == .on, health: boxes[3].state == .on, sound: boxes[4].state == .on, quiet: boxes[5].state == .on, quietStart: from, quietEnd: to)
            try service.file.write(value); draftGuard?.markSaved()
            UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { [weak self] granted, _ in DispatchQueue.main.async { if let self { UiText.set(self.status,UiText.text(granted ? "notice.authorized":"notice.not_authorized")) } } }
        } catch { UiText.raw(status,error.localizedDescription) }
    }
}

struct MacConfigurationArchive {
    static let fields = [("display_mode","显示页面"), ("display_cycle_enabled","启用轮播"), ("display_cycle_interval_seconds","轮播间隔"), ("display_cycle_pages","轮播页面与顺序"), ("screensaver_timeout_minutes","屏保等待"), ("weather_animation","天气动画"), ("stock_symbols","自选股票")]
    var settings: [String: String], birthdays: [MacBirthday]
    var createdAt: Date? = nil
    func validate() throws {
        guard settings.count <= Self.fields.count else { throw MacTab5LocalError.invalid("备份字段不支持。") }
        for (key, text) in settings {
            let valid: Bool
            switch key {
            case "display_mode": valid = (["auto", "screensaver", "activity", "quotas", "domestic"] + MacDisplayPolicy.modes).contains(text)
            case "display_cycle_enabled": valid = ["0", "1"].contains(text)
            case "display_cycle_interval_seconds": valid = ["10", "15", "30", "60"].contains(text)
            case "display_cycle_pages": let p = text.split(separator: ",").map(String.init); valid = !p.isEmpty && Set(p).count == p.count && p.allSatisfy(MacDisplayPolicy.modes.contains)
            case "screensaver_timeout_minutes": valid = Int(text).map { (0...1440).contains($0) } == true
            case "weather_animation": valid = ["robot", "house", "plant", "pet", "off"].contains(text)
            case "stock_symbols": let s = text.split(separator: ",").map(String.init); valid = s.count <= 20 && s.allSatisfy { MacDataService.normalizeStock($0) != nil }
            default: valid = false
            }
            guard valid else { throw MacTab5LocalError.invalid("备份设置无效：\(key)") }
        }
        try MacBirthdays.validate(birthdays)
    }
    static func capture() throws -> Self {
        let p = MacDisplayPolicy.load(), d = UserDefaults.standard
        return .init(settings: ["display_mode":p.selectedMode, "display_cycle_enabled":p.cycleEnabled ? "1":"0", "display_cycle_interval_seconds":String(p.intervalSeconds), "display_cycle_pages":p.pages.joined(separator: ","), "screensaver_timeout_minutes":String(d.integer(forKey: "screensaver_timeout_minutes")), "weather_animation":d.string(forKey: "weather_animation") ?? "robot", "stock_symbols":MacDataPreferences.load().symbols.joined(separator: ",")], birthdays: try MacBirthdays.shared.file.read())
    }
    func data() throws -> Data {
        try validate()
        let rows = birthdays.map { ["Name":$0.name, "Month":$0.month, "Day":$0.day, "Lunar":$0.lunar, "Leap":$0.leap, "RemindDays":$0.remind] as [String: Any] }
        return try JSONSerialization.data(withJSONObject: ["Version":1,"CreatedAt":ISO8601DateFormatter().string(from: Date()),"Settings":settings,"Birthdays":rows], options: [.prettyPrinted, .sortedKeys])
    }
    static func read(_ url: URL) throws -> Self {
        guard (try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max) <= 65536 else { throw MacTab5LocalError.invalid("备份超过 64 KB。") }
        let root = try MacTab5Protocol.object(Data(contentsOf: url))
        guard Set(root.keys).isSubset(of: ["Version","CreatedAt","Settings","Birthdays"]), MacTab5Protocol.integer(root["Version"]) == 1, let settings = root["Settings"] as? [String:String], let rows = root["Birthdays"] as? [[String:Any]] else { throw MacTab5LocalError.invalid("不支持的配置备份。") }
        let values = try rows.map { row -> MacBirthday in
            guard let name = row["Name"] as? String, let month = MacTab5Protocol.integer(row["Month"]), let day = MacTab5Protocol.integer(row["Day"]), let remind = MacTab5Protocol.integer(row["RemindDays"]), MacTab5Protocol.isBoolean(row["Lunar"]), MacTab5Protocol.isBoolean(row["Leap"]) else { throw MacTab5LocalError.invalid("备份生日字段无效。") }
            return .init(name:name,month:Int(month),day:Int(day),lunar:row["Lunar"] as! Bool,leap:row["Leap"] as! Bool,remind:Int(remind))
        }
        let result = Self(settings: settings, birthdays: values, createdAt:(root["CreatedAt"] as? String).flatMap { ISO8601DateFormatter().date(from:$0) }); try result.validate(); return result
    }
    func restore(keys: Set<String>, includeBirthdays: Bool) throws -> URL {
        try validate(); guard !keys.isEmpty || includeBirthdays, keys.isSubset(of: Set(settings.keys)) else { throw MacTab5LocalError.invalid("请至少选择一个有效恢复项目。") }
        let before = try Self.capture(), root = MacProfileFile<[MacBirthday]>.directory.appendingPathComponent("configuration-backups", isDirectory: true)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true, attributes: [.posixPermissions:0o700])
        let backup = root.appendingPathComponent("before-restore-\(UUID().uuidString).json"); try before.data().write(to: backup, options: .withoutOverwriting)
        if includeBirthdays { try MacBirthdays.shared.file.write(birthdays) }
        for key in keys {
            let value = settings[key]!, defaults = UserDefaults.standard
            switch key {
            case "display_cycle_pages", "stock_symbols": defaults.set(value.split(separator: ",").map(String.init), forKey:key)
            case "display_cycle_enabled": defaults.set(value == "1", forKey:key)
            case "display_cycle_interval_seconds", "screensaver_timeout_minutes": defaults.set(Int(value)!, forKey:key)
            default: defaults.set(value, forKey:key)
            }
        }
        return backup
    }
}
final class MacConfigurationWindow: NSWindowController {
    private let status = MacBridgeSettingsStyle.note(""), page = MacBridgeSettingsPage(), preview = MacBridgeSettingsPage()
    private var archive: MacConfigurationArchive?, choices: [(String, NSButton)] = []
    private let didRestore: () -> Void
    init(didRestore: @escaping () -> Void) {
        self.didRestore = didRestore; super.init(window: MacBridgeSettingsStyle.window(UiText.text("backup.title"), width: 800, height: 620))
        page.heading(UiText.text("backup.title"), subtitle: UiText.text("backup.subtitle_mac"))
        page.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("backup.export_mac")) { [weak self] in self?.export() }, MacSettingsButton(UiText.text("backup.open_mac")) { [weak self] in self?.read() }]))
        page.add(preview); preview.heightAnchor.constraint(equalToConstant: 300).isActive = true
        window?.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [MacSettingsButton(UiText.text("backup.restore")) { [weak self] in self?.restore() }])
    }
    required init?(coder: NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self) }
    private func export() { let panel = NSSavePanel(); panel.allowedContentTypes = [.json]; panel.nameFieldStringValue = "AI-bot-settings.json"; guard panel.runModal() == .OK, let url = panel.url else { return }; do { try MacConfigurationArchive.capture().data().write(to:url,options:.atomic); UiText.set(status,UiText.text("backup.exported_mac")) } catch { UiText.raw(status,error.localizedDescription) } }
    private func read() {
        let panel = NSOpenPanel(); panel.allowedContentTypes = [.json]; guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try showBackup(MacConfigurationArchive.read(url),current:MacConfigurationArchive.capture()) }
        catch { archive = nil; UiText.raw(status,error.localizedDescription) }
    }
    func showBackup(_ value: MacConfigurationArchive, current: MacConfigurationArchive) throws {
        try value.validate(); try current.validate()
        archive = value; choices = []; for view in preview.stack.arrangedSubviews { preview.stack.removeArrangedSubview(view); view.removeFromSuperview() }
            for (key, _) in MacConfigurationArchive.fields where value.settings[key] != nil {
                let box = UiText.checkbox("backup."+key); box.identifier = .init("backup-field-"+key); preview.add(box); choices.append((key,box))
                preview.add(MacBridgeSettingsStyle.note(UiText.text("backup.current_saved",current.settings[key] ?? "—",value.settings[key]!)))
            }
            let birthdays = UiText.checkbox("backup.birthdays"); preview.add(birthdays); choices.append(("birthdays",birthdays))
            func describe(_ values:[MacBirthday]) -> String { values.isEmpty ? UiText.get("backup.none") : values.map { UiText.format("backup.birthday_description",$0.name,$0.month,$0.day,$0.lunar ? UiText.get("backup.lunar_suffix"):"",$0.leap ? UiText.get("backup.leap_suffix"):"",$0.remind) }.joined(separator:"; ") }
            let note=MacBridgeSettingsStyle.note(""); UiText.bind(note) { $0.stringValue=UiText.format("backup.current_saved",describe(current.birthdays),describe(value.birthdays)) }; preview.add(note)
            UiText.bind(status) { $0.stringValue=(value.createdAt.map { UiText.format("backup.timestamp",DateFormatter.localizedString(from:$0,dateStyle:.short,timeStyle:.short)) } ?? "") + UiText.get("backup.choose") }

    }
    private func restore() { guard let archive else { UiText.set(status,UiText.text("backup.choose_first")); return }; do { let keys = Set(choices.filter { $0.1.state == .on }.map(\.0)); let backup = try archive.restore(keys:keys.subtracting(["birthdays"]),includeBirthdays:keys.contains("birthdays")); didRestore(); UiText.set(status,UiText.text("backup.restored_mac",backup.path)) } catch { UiText.raw(status,error.localizedDescription) } }
}
