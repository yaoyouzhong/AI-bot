import AppKit
import CryptoKit
import UserNotifications

struct MacComponentRelease: Codable {
    struct Asset: Codable { let name: String, url: URL, size: Int64 }
    let component: String, version: String, notes: String, tag: String
    let asset: Asset, checksum: Asset?
}
enum MacReleaseCatalog {
    static func prefers(_ candidate: MacComponentRelease, over previous: MacComponentRelease) -> Bool {
        guard let next = version(candidate.version), let old = version(previous.version) else { return false }
        if next != old { return old.lexicographicallyPrecedes(next) }
        guard candidate.component == "esp8266" else { return false }
        func priority(_ asset: MacComponentRelease.Asset) -> Int {
            asset.name.hasSuffix("-flash.zip") ? 2 : asset.name.hasSuffix("-firmware.zip") ? 1 : 0
        }
        return priority(candidate.asset) > priority(previous.asset)
    }
    static func version(_ value: String) -> [Int]? {
        guard value.range(of:"^[0-9]+\\.[0-9]+\\.[0-9]+(?:-ui)?$",options:.regularExpression) != nil else { return nil }
        let parts = (value.hasSuffix("-ui") ? String(value.dropLast(3)):value).split(separator:".").compactMap { Int($0) }
        return parts.count == 3 && parts.allSatisfy { $0 >= 0 } ? parts:nil
    }
    static func parse(_ data: Data) throws -> ([MacComponentRelease], Int) {
        guard let rows = try JSONSerialization.jsonObject(with:data) as? [[String:Any]] else { throw MacTab5LocalError.invalid("发布目录无效。") }
        return (parse(records(rows)), rows.count)
    }

    struct Record {
        let tag: String, notes: String, files: [MacComponentRelease.Asset]
    }

    static func records(_ rows: [[String: Any]]) -> [Record] {
        rows.compactMap { row in
            guard row["draft"] as? Bool == false, row["prerelease"] as? Bool == false,
                  let tag = row["tag_name"] as? String, !tag.isEmpty, !tag.contains("/"), tag != ".", tag != "..",
                  let assets = row["assets"] as? [[String: Any]] else { return nil }
            let files = assets.compactMap { value -> MacComponentRelease.Asset? in
                guard let name = value["name"] as? String, name == (name as NSString).lastPathComponent,
                      let raw = value["browser_download_url"] as? String, let url = URL(string: raw),
                      MacUpdateRedirects.allowed(url), url.host == "github.com", url.query == nil, url.fragment == nil,
                      url.path == "/yaoyouzhong/AI-bot/releases/download/\(tag)/\(name)",
                      let size = MacTab5Protocol.integer(value["size"]), size > 0 else { return nil }
                return .init(name: name, url: url, size: size)
            }
            return Record(tag: tag, notes: row["body"] as? String ?? "", files: files)
        }
    }

    static func parse(_ records: [Record]) -> [MacComponentRelease] {
        var releases: [MacComponentRelease] = []
        for record in records {
            let tag = record.tag, files = record.files
            for (component,prefix,suffix,tagPrefix) in [("bridge","AI-bot-bridge-v","-macos-arm64.zip","bridge-v"),("bridge","AIBotBridge-","-local-candidate-macos-arm64.zip","bridge-v"),("esp8266","AI-bot-esp8266-","-flash.zip","esp8266-v"),("esp8266","AI-bot-esp8266-","-firmware.zip","esp8266-v"),("esp8266","AI-bot-","-firmware-materials.zip","esp8266-v"),("tab5","AI-bot-tab5-","-upgrade.zip","tab5-v"),("tab5","TAB5-upgrade-",".zip","tab5-v")] {
                for file in files where file.name.hasPrefix(prefix) && file.name.hasSuffix(suffix) && file.name.count > prefix.count + suffix.count {
                    let text = String(file.name.dropFirst(prefix.count).dropLast(suffix.count))
                    guard version(text) != nil, tag == tagPrefix + text || tag.hasPrefix("v") && version(String(tag.dropFirst())) != nil else { continue }
                    let sidecar = files.first { $0.name == file.name + ".sha256" }
                    let compact = suffix == "-flash.zip"
                    if compact {
                        guard !text.hasSuffix("-ui"), file.size <= 256 * 1024 * 1024,
                              let sidecar, sidecar.size <= 256 * 1024 else { continue }
                    }
                    let checksum = sidecar ?? files.first { $0.name == "SHA256SUMS.txt" }
                    releases.append(.init(component:component,version:text,notes:record.notes,tag:tag,asset:file,checksum:checksum))
                }
            }
        }
        return releases
    }
    static func checksum(_ bytes: Data, name: String) throws -> String {
        guard bytes.count <= 256 * 1024, let text = String(data:bytes,encoding:.utf8) else { throw MacTab5LocalError.invalid("校验清单无效。") }
        let matches = text.split(separator:"\n").compactMap { raw -> String? in
            let line = raw.trimmingCharacters(in:.whitespacesAndNewlines), hash = String(line.prefix(64)).lowercased()
            guard line.count > 65, MacTab5Protocol.isHex(hash,count:64) else { return nil }
            let filename = line.dropFirst(64).trimmingCharacters(in:.whitespaces).trimmingCharacters(in:CharacterSet(charactersIn:"*"))
            return filename == name ? hash:nil
        }
        guard matches.count == 1 else { throw MacTab5LocalError.invalid("校验清单没有唯一匹配文件。") }; return matches[0]
    }
}
final class MacUpdateRedirects: NSObject, URLSessionTaskDelegate {
    static func allowed(_ url: URL) -> Bool { url.scheme == "https" && (url.port == nil || url.port == 443) && url.user == nil && url.password == nil && ["api.github.com","github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"].contains(url.host ?? "") }
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) { completionHandler(request.url.map(Self.allowed) == true ? request:nil) }
}

struct MacUpdateCheckCadence {
    enum Trigger { case manual, foreground, background }

    private var lastAttempt: (time: Date, succeeded: Bool)?

    func isDue(_ trigger: Trigger, at now: Date) -> Bool {
        guard trigger != .manual, let lastAttempt else { return true }
        let delay: TimeInterval
        if trigger == .foreground {
            delay = lastAttempt.succeeded ? 5 * 60 : 60
        } else {
            delay = lastAttempt.succeeded ? 60 * 60 : 15 * 60
        }
        return now.timeIntervalSince(lastAttempt.time) >= delay
    }

    mutating func record(at time: Date, succeeded: Bool) {
        lastAttempt = (time, succeeded)
    }
}

private final class MacUpdateTableHeader: NSTableHeaderView {
    override func draw(_ dirtyRect: NSRect) {
        NSColor.windowBackgroundColor.setFill()
        bounds.fill()
        guard let tableView else { return }
        let font = NSFont.systemFont(ofSize: 12, weight: .semibold)
        let style = NSMutableParagraphStyle(); style.lineBreakMode = .byTruncatingTail
        for (index, column) in tableView.tableColumns.enumerated() {
            let cell = headerRect(ofColumn: index)
            (column.title as NSString).draw(in: NSRect(x: cell.minX + 8, y: cell.midY - 8,
                width: max(0, cell.width - 16), height: 18), withAttributes: [
                    .font: font, .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: style
                ])
        }
        NSColor.separatorColor.setFill()
        NSRect(x: 0, y: bounds.maxY - 1, width: bounds.width, height: 1).fill()
    }
}
final class MacUpdateWindow: NSWindowController, NSWindowDelegate {
    struct ESPConnection: Equatable {
        var port: String? = nil
        var id: String? = nil
        var firmware: String? = nil
        var lanOnline = false
        var online: Bool { port != nil || lanOnline }
    }
    private let tab5: MacTab5Service?, registry: MacDeviceRegistry
    private let defaults: UserDefaults
    private let espConnection: () -> ESPConnection
    private let installedBridgeVersion: () -> String?
    private let upgradeTools: () throws -> Void
    private let espTools: (URL, String, String?, Bool) throws -> Void
    private let installDesktop: (URL, String) throws -> Void
    static let galleryID = "gallery"
    private let table = MacSettingsTable(keys:["updates.item","updates.current","updates.latest","updates.state"], minimumHeight: 162), detail = MacUpdateNotesView(), status = MacBridgeSettingsStyle.note("")
    private var releases: [String:MacComponentRelease] = [:], operation: Task<Void,Never>?
    private let components = ["bridge","esp8266","tab5", MacUpdateWindow.galleryID]
    private let componentNames = ["bridge":UiText.get("updates.bridge_mac"),"esp8266":UiText.get("updates.esp"),"tab5":UiText.get("updates.tab5")]
    private var displayedComponents: [String] = []
    private var checked = false, focusAvailableAfterCheck = false
    private var galleryReleases: [String: MacGalleryRelease] = [:]
    private var galleryManager: MacGalleryManager?, galleryBrowser: MacGalleryBrowser?
    var galleryBusy: Bool { galleryManager?.busy == true }

    func showActiveGalleryOperation() -> Bool {
        guard galleryBusy else { return false }
        galleryManager?.open()
        return true
    }

    private func isEnabled(_ key: String) -> Bool { key == "bridge" || registry.enabled(key) }
    private var availableComponents: [String] {
        components.filter { key in
            guard let release = releases[key], release.checksum != nil,
                  let installed = installedNumber(key, current(key)),
                  let available = MacReleaseCatalog.version(release.version) else { return false }
            return installed.lexicographicallyPrecedes(available) && isEnabled(key)
        }
    }

    var availableUpdateCount: Int { availableComponents.count + (galleryReleases.isEmpty || galleryOverview().updates.isEmpty ? 0 : 1) }

    private func galleryOverview() -> (installed: Int, updates: [String]) {
        guard let gallery = tab5?.gallery else { return (0, []) }
        var installedCount = 0
        var updates: [String] = []
        for (category, name) in [("painting","每日名画"),("calligraphy","每日书法")] {
            guard let installed = try? gallery.installed(category) else { continue }
            installedCount += 1
            guard !gallery.fullCollection, installed.collection != "full", let release = galleryReleases[category],
                  let current = MacGalleryRelease.number(installed.version),
                  let latest = MacGalleryRelease.number(release.version), current.lexicographicallyPrecedes(latest) else { continue }
            let desktop = gallery.directory.appendingPathComponent(category + "/desktop/desktop-index.relative.json")
            if gallery.useHighQuality && FileManager.default.fileExists(atPath: desktop.path) { continue }
            updates.append("\(name)：\(installed.version) → \(release.version)")
        }
        return (installedCount, updates)
    }

    private func openGalleryManager() {
        guard let gallery = tab5?.gallery else { return }
        if galleryManager == nil {
            galleryManager = MacGalleryManager(gallery: gallery, browse: { [weak self] in
                guard let self else { return }
                if self.galleryBrowser == nil { self.galleryBrowser = MacGalleryBrowser(gallery: gallery) }
                self.galleryBrowser?.open()
            })
            galleryManager?.sharedCheck = { [weak self] in self?.check(.manual) }
            galleryManager?.canImport = { [weak self] in self?.installing == false }
            galleryManager?.canDownload = { [weak self] in
                guard let self else { return false }
                return self.fresh && !self.installing
            }
        }
        galleryManager?.open(releases: checked ? galleryReleases : nil)
        galleryManager?.showCheck(checking ? UiText.text("gallery.checking") : nil)
    }

    private var selectedComponent: String? {
        displayedComponents.indices.contains(table.selectedRow) ? displayedComponents[table.selectedRow] : nil
    }
    private let timestamp = MacBridgeSettingsStyle.note("")
    private var checkedAt: Date?
    private var verified = false
    private var checking: Bool { query != nil }
    private var checkID = UUID()
    private var query: Task<Void, Never>?
    private var historyPage = 0
    private let useCache: Bool
    private static let cacheKey = "updates.complete.v1"
    private var fresh: Bool {
        guard verified, let checkedAt else { return false }
        return (0..<300).contains(now().timeIntervalSince(checkedAt))
    }
    private func showTimestamp() {
        timestamp.isHidden = checkedAt == nil
        if let checkedAt {
            UiText.set(timestamp, UiText.text(fresh ? "updates.last_success" : "updates.cached_results",
                DateFormatter.localizedString(from: checkedAt, dateStyle: .short, timeStyle: .medium)))
        }
    }
    private let catalogPage: ((Int) async throws -> Data)?
    private let notificationSender: ((UNNotificationRequest, @escaping (Error?) -> Void) -> Void)?
    private let now: () -> Date
    private var checkCadence = MacUpdateCheckCadence()
    private(set) var installing = false
    var busy: Bool { installing || checking }
    private var canCancel = false
    static let automaticKey = "bridge_automatic_updates"
    private let automatic = UiText.checkbox("updates.automatic"), progress = NSProgressIndicator()
    private let downloadPackage: (MacGalleryRelease, @escaping (Double) -> Void) async throws -> URL
    private var automaticTimer: Timer?, rowTimer: Timer?
    private var downloadButton: MacSettingsButton!, cancelButton: MacSettingsButton!, checkButton: MacSettingsButton!
    private let requirement = MacBridgeSettingsStyle.note("")
    private let espBackupBefore = UiText.checkbox("flash.backup_before")
    // The checkbox is a transient operation choice, never a preference or an
    // authorization for another connected device or another release artifact.
    private struct ESPBackupTarget: Equatable {
        let registryID: String?
        let port: String?
        let device: String?
        let firmware: String?
        let release: String?
        let version: String?
        let asset: URL?
        let checksum: URL?
    }
    private var espBackupTarget: ESPBackupTarget?
    private func backupTarget(_ key: String, _ esp: ESPConnection, _ release: MacComponentRelease?) -> ESPBackupTarget? {
        guard key == "esp8266" else { return nil }
        return ESPBackupTarget(registryID:registry.device(key)?.id,port:esp.port,device:esp.id,firmware:esp.firmware,
                               release:release?.tag,version:release?.version,asset:release?.asset.url,checksum:release?.checksum?.url)
    }
    private func updateESPBackupChoice(_ key: String, _ esp: ESPConnection, _ release: MacComponentRelease?) {
        let target = backupTarget(key,esp,release)
        if target != espBackupTarget {
            espBackupBefore.state = .off
            espBackupTarget = target
        }
        espBackupBefore.isHidden = key != "esp8266"
        espBackupBefore.isEnabled = key == "esp8266" && !installing && downloadButton?.isEnabled == true
    }
    init(tab5: MacTab5Service?, registry: MacDeviceRegistry = .shared, defaults: UserDefaults = .standard,
         espConnection: @escaping () -> ESPConnection = { .init() },
         upgradeTools: @escaping () throws -> Void, espTools: @escaping (URL, String, String?, Bool) throws -> Void,
         installDesktop: @escaping (URL, String) throws -> Void,
         now: @escaping () -> Date = Date.init,
         catalogPage: ((Int) async throws -> Data)? = nil,
         downloadPackage: ((MacGalleryRelease, @escaping (Double) -> Void) async throws -> URL)? = nil,
         notificationSender: ((UNNotificationRequest, @escaping (Error?) -> Void) -> Void)? = nil,
         installedBridgeVersion: @escaping () -> String? = { Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String }) {
        useCache = catalogPage == nil || defaults !== UserDefaults.standard
        self.tab5 = tab5; self.registry = registry; self.defaults = defaults; self.espConnection = espConnection
        self.upgradeTools = upgradeTools; self.espTools = espTools; self.installDesktop = installDesktop; self.catalogPage = catalogPage
        self.now = now; self.notificationSender = notificationSender; self.installedBridgeVersion = installedBridgeVersion
        if let downloadPackage { self.downloadPackage = downloadPackage }
        else {
            let downloader = MacGalleryDownloader()
            self.downloadPackage = { release, progress in
                try await downloader.download(release, root: MacProfileFile<[MacBirthday]>.directory.appendingPathComponent("updates"), progress: progress)
            }
        }
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("updates.title"),width:800,height:640,minimumHeight:570)); window?.delegate = self
        if useCache, let data = defaults.data(forKey: Self.cacheKey), data.count <= 512 * 1024,
           let cache = try? PropertyListDecoder().decode(MacUpdateCatalog.self, from: data),
           cache.checkedAt <= now(),
           Set(cache.releases.keys).isSubset(of: ["bridge", "esp8266", "tab5"]),
           Set(cache.galleries.keys).isSubset(of: ["painting", "calligraphy"]) {
            checkedAt = cache.checkedAt
            releases = cache.releases
            galleryReleases = cache.galleries
            checked = true
        }
        let page = MacBridgeSettingsPage(); page.stack.spacing = 10; page.heading(UiText.text("updates.title"))
        automatic.state = self.defaults.bool(forKey:Self.automaticKey) ? .on:.off; automatic.target = self; automatic.action = #selector(changeAutomatic)
        checkButton = MacSettingsButton(UiText.text("updates.check")) { [weak self] in self?.check(.manual) }
        page.add(MacBridgeSettingsStyle.row([checkButton,automatic,NSView(),timestamp])); page.add(table)
        table.table.rowHeight = 32
        table.table.headerView = MacUpdateTableHeader(frame: NSRect(x: 0, y: 0, width: 0, height: 26))
        table.heightAnchor.constraint(equalToConstant:162).isActive = true
        progress.isIndeterminate = false; progress.maxValue = 100; progress.isHidden = true; page.add(progress)
        page.section(UiText.text("updates.selected_notes"))
        espBackupBefore.identifier = NSUserInterfaceItemIdentifier("esp8266-update-backup-before")
        espBackupBefore.state = .off; espBackupBefore.isHidden = true
        // Keep the operation option at the top of the selected details, not
        // below potentially long release notes in the scrollable body.
        page.add(espBackupBefore); page.add(detail); page.add(requirement)
        downloadButton = MacSettingsButton(UiText.text("updates.upgrade")) { [weak self] in self?.download() }
        downloadButton.bezelColor = .controlAccentColor
        cancelButton = MacSettingsButton(UiText.text("updates.cancel")) { [weak self] in self?.query?.cancel(); self?.operation?.cancel() }
        let downloads = MacSettingsButton(UiText.text("updates.downloads")) { NSWorkspace.shared.open(URL(string:"https://github.com/yaoyouzhong/AI-bot/blob/main/DOWNLOADS.md")!) }
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[downloadButton,cancelButton,downloads])
        table.selected = { [weak self] _ in
            guard let self else { return }
            if self.checking && !self.reloadingRows { self.focusAvailableAfterCheck = false }
            self.selection()
        }
        UiText.bind(self,slot:"rows") { $0.refreshRows() }
        rowTimer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
            guard let self, self.window?.isVisible == true, !self.installing else { return }
            self.refreshRows()
        }
    }
    deinit { automaticTimer?.invalidate(); rowTimer?.invalidate(); operation?.cancel(); query?.cancel() }
    required init?(coder:NSCoder) { fatalError() }
    func open(component: String? = nil) {
        let requested = component.flatMap { components.contains($0) ? $0 : nil }
        focusAvailableAfterCheck = requested == nil && !checked
        refreshRows(select: installing ? selectedComponent : requested ?? (checking ? selectedComponent : firstAvailableItem))
        MacSettingsControls.open(self)
        check(.foreground)
    }
    func startAutomaticChecks() {
        guard automaticTimer == nil else { return }
        automaticTimer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            if self?.defaults.bool(forKey: Self.automaticKey) == true { self?.check(.background); self?.notifyAvailableUpdates() }
        }
    }
    @objc private func changeAutomatic() {
        self.defaults.set(automatic.state == .on,forKey:Self.automaticKey)
        if automatic.state == .on { UNUserNotificationCenter.current().requestAuthorization(options:[.alert]) { _,_ in } }
    }
    private func controls() {
        let key = selectedComponent ?? ""
        let gallery = key == Self.galleryID
        let esp = espConnection()
        let legacy = key == "esp8266" && esp.port != nil && esp.firmware == nil
        let release = releases[key]
        let available = availableComponents.contains(key)
        downloadButton?.title = gallery ? UiText.get("updates.manage_gallery") : legacy ? UiText.get("updates.legacy_prepare") : UiText.get("updates.upgrade")
        downloadButton?.isHidden = !gallery && !available && !legacy
        showTimestamp()
        downloadButton?.isEnabled = !installing && (gallery ? tab5 != nil :
            fresh && !galleryBusy &&
            release?.checksum != nil && isEnabled(key) && (key != "esp8266" || esp.port != nil) &&
            (available || legacy) && (key != "tab5" || tab5?.bootTransport != nil || tab5?.usbActive == true))
        cancelButton?.isHidden = !canCancel && !checking
        cancelButton?.title = progress.isHidden ? UiText.get("updates.cancel_check") : UiText.get("updates.cancel")
        automatic.isEnabled = !installing; checkButton?.isEnabled = !installing
        requirement.stringValue = gallery ? "" : legacy ? UiText.get("updates.legacy_note_mac") :
            !available ? "" : key == "bridge" ? UiText.get("updates.bridge_note_mac") :
            key == "tab5" ? UiText.get("updates.tab5_note_mac") :
            UiText.get("updates.esp_note")
        requirement.isHidden = requirement.stringValue.isEmpty
        detail.reserveHintSpace(!requirement.isHidden)
        updateESPBackupChoice(key,esp,release)
    }
    func windowShouldClose(_ sender:NSWindow) -> Bool { if installing { UiText.set(status,UiText.text(canCancel ? "updates.busy":"updates.preparing_install")) }; return !installing }
    // Compare only the numeric base. Preserve the original report for display and target identity.
    private func reportedESPBase(_ value: String) -> [Int]? {
        guard value.utf8.count <= 32,
              value.range(of: #"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-R[1-9][0-9]*)?\z"#, options: .regularExpression) != nil else { return nil }
        let numeric = String(value.prefix { $0 != "-" })
        guard let parts = MacReleaseCatalog.version(numeric),
              parts.allSatisfy({ $0 <= Int(Int32.max) }) else { return nil }
        return parts
    }
    private func installedNumber(_ key: String, _ value: String) -> [Int]? {
        key == "esp8266" ? reportedESPBase(value) : MacReleaseCatalog.version(value)
    }
    private func current(_ key: String) -> String {
        // Stable identity for comparisons and in-flight target validation.
        switch key {
        case "bridge": return installedBridgeVersion() ?? "开发版"
        case "tab5": return tab5?.updateFirmwareStatus.current ?? "待连接"
        default:
            let esp=espConnection()
            if esp.online, let version=esp.firmware { return reportedESPBase(version) != nil ? version : "版本上报无效" }
            return esp.port != nil ? "旧固件未上报":"连接设备后查看"
        }
    }
    private func displayedCurrent(_ key: String) -> String {
        switch key {
        case "bridge": return installedBridgeVersion() ?? UiText.get("updates.development")
        case "tab5":
            let report = tab5?.updateFirmwareStatus
            if let version = report?.current { return MacReleaseCatalog.version(version) == nil ? UiText.get("updates.invalid_version") : version }
            if let last = report?.last, MacReleaseCatalog.version(last) != nil { return UiText.format("updates.last_report", last) }
            return UiText.get(report?.online == true ? "updates.unknown_status" : "updates.connect_version")
        default:
            let esp = espConnection()
            if let version = esp.firmware {
                if !esp.online { return reportedESPBase(version) != nil ? UiText.format("updates.last_report", version) : UiText.get("updates.connect_version") }
                return reportedESPBase(version) != nil ? version : UiText.get("updates.invalid_version")
            }
            return esp.port != nil ? UiText.get("updates.legacy_version") : UiText.get(esp.online ? "updates.unknown_status" : "updates.connect_version")
        }
    }
    private func componentRowStatus(_ key: String) -> String? {
        guard key == "bridge" || key == "tab5" || key == "esp8266" else { return nil }
        guard isEnabled(key) else { return UiText.get("updates.disabled_status") }
        let online = key == "bridge" || (key == "tab5" ? tab5?.updateFirmwareStatus.online == true : espConnection().online)
        guard online else { return UiText.get("updates.offline_status") }
        guard let installed = installedNumber(key, current(key)) else {
            if key == "esp8266", espConnection().port != nil, espConnection().firmware == nil,
               releases[key]?.checksum != nil { return UiText.get("updates.manual_available") }
            return UiText.get("updates.unknown_status")
        }
        if let release = releases[key], let available = MacReleaseCatalog.version(release.version) {
            if installed == available { return UiText.get("updates.current_status") }
            if available.lexicographicallyPrecedes(installed) { return UiText.get("updates.newer_status") }
        }
        return nil
    }
    func windowDidBecomeKey(_ notification: Notification) { if !installing { refreshRows() } }

    private var firstAvailableItem: String? {
        availableComponents.first ?? (galleryReleases.isEmpty || galleryOverview().updates.isEmpty ? nil : Self.galleryID)
    }

    private var reloadingRows = false
    private func refreshRows(select preferred: String? = nil) {
        let selected = preferred ?? selectedComponent
        let gallery = galleryOverview()
        let available = availableComponents + (gallery.updates.isEmpty ? [] : [Self.galleryID])
        let ordered = available + components.filter { !available.contains($0) }
        let rows = ordered.map { key in
            if key == Self.galleryID {
                return [UiText.get("updates.gallery"), gallery.installed > 0 ? UiText.format("updates.installed",gallery.installed) : UiText.get("updates.not_installed"),
                        gallery.updates.isEmpty ? (checked ? "—" : UiText.get("updates.query")) : UiText.format("updates.new_packs",gallery.updates.count),
                        gallery.updates.isEmpty ? (checked ? UiText.get("updates.manageable") : UiText.get("updates.unchecked")) : UiText.get("updates.available_status")]
            }
            return [UiText.get("updates."+(key=="bridge" ? "bridge_mac":key=="esp8266" ? "esp":"tab5")), displayedCurrent(key), releases[key]?.version ?? UiText.get("updates.query"),
                    available.contains(key) ? UiText.get("updates.available_status") : componentRowStatus(key) ?? (releases[key] == nil ? (checked ? UiText.get("updates.no_release") : UiText.get("updates.unchecked")) : "—")]
        }
        let index = selected.flatMap { ordered.firstIndex(of: $0) } ?? 0
        if table.rows != rows || table.selectedRow != index {
            reloadingRows = true
            defer { reloadingRows = false }
            displayedComponents = ordered
            table.translatedRows(rows)
            table.select(index)
            table.table.scrollRowToVisible(index)
        }
        selection()
    }

    private func selection() {
        guard let key = selectedComponent else { return }
        if key == Self.galleryID {
            let updates = galleryOverview().updates
            detail.show(updates.isEmpty ? UiText.get("updates.gallery_note") : updates.joined(separator: "\n"))
        } else {
            if let release = releases[key] {
                detail.show(MacUpdateNotes.selected(release.notes, component: key, version: release.version))
            } else { detail.show(checked ? UiText.get("updates.no_notes") : UiText.get("updates.read_notes")) }
        }
        controls()
    }
    private func showCheckProgress() {
        UiText.set(status, historyPage == 0 ? UiText.text("updates.reading") : UiText.text("updates.history_page", historyPage))
        galleryManager?.showCheck(UiText.text("gallery.checking"))
    }

    private func check(_ trigger: MacUpdateCheckCadence.Trigger) {
        guard !installing else { return }
        if checking { showCheckProgress(); return }
        guard checkCadence.isDue(trigger, at: now()) else { return }
        let id = UUID()
        checkID = id
        historyPage = 0
        query = Task { @MainActor [weak self] in
            guard let self else { return }
            defer {
                if checkID == id {
                    query = nil
                    controls()
                }
            }
            do {
                var result = try await MacUpdateCatalog.load(page: catalogPage, progress: { @MainActor [weak self] number in
                    guard let self, !Task.isCancelled else { return }
                    self.historyPage = number
                    self.showCheckProgress()
                })
                try Task.checkCancellation()
                // A truncated or malformed page must not silently remove a known component.
                guard releases.keys.allSatisfy({ result.releases[$0] != nil }),
                      galleryReleases.keys.allSatisfy({ result.galleries[$0] != nil }) else {
                    throw MacCatalogRequest.Failure.invalid
                }
                result.checkedAt = now()
                checkCadence.record(at: result.checkedAt, succeeded: true)
                releases = result.releases
                galleryReleases = result.galleries
                checkedAt = result.checkedAt
                checked = true
                verified = true
                if useCache, let data = try? PropertyListEncoder().encode(result), data.count <= 512 * 1024 {
                    defaults.set(data, forKey: Self.cacheKey)
                }
                refreshRows(select: focusAvailableAfterCheck ? firstAvailableItem : nil)
                focusAvailableAfterCheck = false
                UiText.set(status,UiText.text("updates.checked_mac"))
                galleryManager?.showCheck(UiText.text("gallery.checked"), releases: galleryReleases)
                notifyAvailableUpdates()
            } catch {
                guard checkID == id else { return }
                let message: UiText.Value
                if Task.isCancelled || error is CancellationError {
                    message = UiText.text("updates.check_cancelled")
                } else {
                    verified = false
                    checkCadence.record(at: now(), succeeded: false)
                    let detail: String
                    switch error {
                    case MacCatalogRequest.Failure.limited: detail = UiText.get("updates.rate_limit")
                    case MacCatalogRequest.Failure.invalid, MacTab5Error.invalidPacket: detail = UiText.get("updates.invalid_response")
                    default: detail = error.localizedDescription
                    }
                    message = UiText.text(checked ? "updates.check_incomplete":"updates.check_failed", detail)
                }
                guard !installing else { return }
                UiText.set(status, message)
                galleryManager?.showCheck(message)
            }
        }
        controls()
        showCheckProgress()
    }
    private var notifyingComponents = Set<String>()
    var pendingUpdateComponents: [String] {
        availableComponents.filter { component in
            guard let release = releases[component] else { return false }
            return !notifyingComponents.contains(component) && defaults.string(forKey: "update_notified_" + component) != release.version
        }
    }
    func notifyAvailableUpdates() {
        guard fresh, defaults.bool(forKey: Self.automaticKey),
              notificationSender != nil || (catalogPage == nil && Bundle.main.bundleIdentifier != nil) else { return }
        for component in pendingUpdateComponents {
            guard let release = releases[component] else { continue }
            let key = "update_notified_" + component
            guard defaults.string(forKey: key) != release.version else { continue }
            // Re-evaluate the live version before constructing the notice.
            let version = current(component)
            guard let installed = installedNumber(component, version), let latest = MacReleaseCatalog.version(release.version),
                  installed.lexicographicallyPrecedes(latest) else { continue }
            let notice = UNMutableNotificationContent()
            notice.title = UiText.get("tray.updates_available")
            notice.body = UiText.text("updates.notification_mac",UiText.text("updates."+(component=="bridge" ? "bridge_mac":component=="esp8266" ? "esp":"tab5")),version,release.version).text
            notifyingComponents.insert(component)
            let request = UNNotificationRequest(identifier: key, content: notice, trigger: nil)
            let completed: (Error?) -> Void = { [weak self] error in
                DispatchQueue.main.async {
                    guard let self else { return }
                    self.notifyingComponents.remove(component)
                    if error == nil { self.defaults.set(release.version, forKey: key) }
                }
            }
            if let notificationSender { notificationSender(request, completed) }
            else { UNUserNotificationCenter.current().add(request, withCompletionHandler: completed) }
        }
    }
    private func download() {
        guard !installing, let key = selectedComponent else { return }
        if key == Self.galleryID { openGalleryManager(); return }
        guard !galleryBusy else { return }
        guard fresh else { check(.manual); return }
        guard let release = releases[key], let checksum = release.checksum, isEnabled(key) else { return }
        let version = current(key), esp = espConnection()
        let device = registry.device(key), pair = tab5?.currentPairing?.deviceId
        let legacy = key == "esp8266" && esp.firmware == nil && esp.port != nil
        guard availableComponents.contains(key) || legacy else { return }
        guard release.asset.size <= 256 * 1024 * 1024 else { UiText.set(status,UiText.text("updates.too_large")); return }
        if key == "esp8266" && esp.port == nil { return }
        if key == "tab5" && (pair == nil || (tab5?.bootTransport == nil && tab5?.usbActive != true)) { return }
        // Re-evaluate target at click time as well as during row refresh, so a
        // checked option cannot be carried over when USB identity/version changed.
        updateESPBackupChoice(key,esp,release)
        let backupBefore = key == "esp8266" && espBackupBefore.state == .on
        // A still-valid in-session result can be used during a manual recheck.
        // Cancel that read before starting a mutually exclusive installation.
        if checking {
            checkID = UUID()
            query?.cancel()
            query = nil
            galleryManager?.showCheck(UiText.text("updates.check_cancelled"))
        }
        table.table.isEnabled = false
        installing = true; galleryManager?.refresh(); canCancel = true; progress.isHidden = false; progress.doubleValue = 0; controls()
        UiText.set(status,UiText.text("updates.downloading",UiText.get("updates."+(key=="bridge" ? "bridge_mac":key=="esp8266" ? "esp":"tab5"))))
        operation = Task { @MainActor [weak self] in
            guard let self else { return }
            defer {
                if key == "esp8266" { espBackupBefore.state = .off; espBackupTarget = nil }
                table.table.isEnabled = true
                installing = false; canCancel = false; progress.isHidden = true; refreshRows(); galleryManager?.refresh()
            }
            do {
                let request = MacGalleryRelease(category:key,version:release.version,asset:release.asset,checksum:checksum)
                let path = try await downloadPackage(request) { [weak self] value in
                    DispatchQueue.main.async { self?.progress.doubleValue = value*100 }
                }
                try Task.checkCancellation()
                canCancel = false; controls()
                UiText.set(status,UiText.text("updates.package_check"))
                if key == "bridge" {
                    let prepared = try await Task.detached {
                        try MacDesktopUpdate.prepare(path, replacing: Bundle.main.bundleURL, version: release.version)
                    }.value
                    let app = prepared.app
                    progress.isHidden = true
                    UiText.set(status,UiText.text("updates.verified"))
                    let confirmed = await confirmDesktopInstall(current: version, target: release.version, signing: prepared.signing)
                    guard confirmed, !Task.isCancelled, selectedComponent == key, current(key) == version, !galleryBusy else {
                        try? FileManager.default.removeItem(at: app.deletingLastPathComponent())
                        UiText.set(status,UiText.text("updates.retained"))
                        return
                    }
                    installing = false
                    do {
                        try installDesktop(app, release.version)
                        UiText.set(status,UiText.text("updates.reopening_mac"))
                    } catch let error as MacDesktopUpdate.SigningError {
                        try? FileManager.default.removeItem(at: app.deletingLastPathComponent())
                        UiText.raw(status,error.localizedDescription)
                    } catch MacTab5Error.busy {
                        try? FileManager.default.removeItem(at: app.deletingLastPathComponent())
                        UiText.set(status,UiText.text("updates.finish_device_mac"))
                    } catch {
                        NSWorkspace.shared.activateFileViewerSelecting([app])
                        UiText.set(status,UiText.text("updates.manual_mac",error.localizedDescription))
                    }
                } else if key == "tab5", let tab5 {
                    let image = try await Task.detached {
                        let archive = try MacTab5Archive(path, maximumSize: 32 * 1024 * 1024, allowNested: true)
                        guard !archive.names.contains("factory.bin") else { throw MacTab5LocalError.invalid("首次安装包不能用于固件升级。") }
                        try Self.validateCompatibility(archive, entry: "EDITION.json", bridgeVersion: Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String)
                        let image = try MacTab5FirmwareImage.load(path)
                        guard image.version == release.version else { throw MacTab5LocalError.invalid("包内固件版本不匹配。") }
                        return image
                    }.value
                    guard selectedComponent == key, !galleryBusy, registry.device(key)?.id == device?.id, isEnabled(key), tab5.currentPairing?.deviceId == pair, current(key) == version,
                          tab5.bootTransport != nil || tab5.usbActive else { throw MacTab5LocalError.invalid("TAB5 或运行版本已改变，请重新检查更新。") }
                    try upgradeTools()
                    try tab5.firmwareControl.select(image)
                    if MacReleaseCatalog.version(version)?.lexicographicallyPrecedes([0, 2, 190]) == false {
                        try tab5.requestUpgrade()
                        UiText.set(status,UiText.text("updates.tab5_wait"))
                    } else { UiText.set(status,UiText.text("updates.tab5_provided")) }
                } else if key == "esp8266", let port = esp.port {
                    try await Task.detached {
                        let archive = try MacTab5Archive(path, maximumSize: 256 * 1024 * 1024, allowNested: true)
                        let metadata = try Self.validateCompatibility(archive, entry: "COMPONENT.json", bridgeVersion: Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String)
                        let binary = try archive.read("firmware.bin", maximum: 4 * 1024 * 1024)
                        guard String(data: try archive.read("VERSION", maximum: 128), encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) == release.version,
                              metadata == nil || (metadata?["component"] as? String == key && metadata?["version"] as? String == release.version),
                              !archive.names.contains("aibot_tab5.bin"), binary.count >= 1024, binary.first == 0xe9 else {
                            throw MacTab5LocalError.invalid("固件类型或包内版本不匹配。")
                        }
                    }.value
                    guard selectedComponent == key, !galleryBusy, registry.device(key)?.id == device?.id, isEnabled(key), espConnection() == esp else {
                        throw MacTab5LocalError.invalid("USB 小屏或运行版本已改变，请重新检查更新。")
                    }
                    let automatic = !legacy && esp.id != nil
                    if !automatic {
                        let confirm = NSAlert()
                        confirm.messageText = legacy ? UiText.get("install.esp_version") : UiText.get("install.esp_identity")
                        confirm.informativeText = UiText.format("install.esp_confirm",release.version)
                        confirm.addButton(withTitle: UiText.get("install.continue")); confirm.addButton(withTitle: "取消")
                        guard confirm.runModal() == .alertFirstButtonReturn else { throw CancellationError() }
                        guard selectedComponent == key, !galleryBusy, registry.device(key)?.id == device?.id, isEnabled(key), espConnection() == esp else {
                            throw MacTab5LocalError.invalid("USB 小屏已改变，请重新检查更新。")
                        }
                    }
                    try espTools(path, port, automatic ? esp.id : nil, backupBefore)
                    UiText.set(status,UiText.text(automatic ? "updates.esp_started":"updates.esp_ready"))
                }
            } catch {
                UiText.set(status,UiText.text(Task.isCancelled || error is CancellationError ? "updates.cancelled_mac":"updates.failed_mac",error.localizedDescription))
            }
        }
    }

    private func confirmDesktopInstall(current: String, target: String, signing: MacDesktopUpdate.SigningTransition) async -> Bool {
        guard let window, !Task.isCancelled else { return false }
        let alert = NSAlert()
        alert.messageText = UiText.get("install.heading_mac")
        let restart = UiText.format("install.restart",current,target)
        let migration = UiText.get("install.migration")
        alert.informativeText = signing == .adoptingCertificate ? restart + migration : restart
        alert.addButton(withTitle: UiText.get("install.restart_button"))
        alert.addButton(withTitle: UiText.get("install.later")).keyEquivalent = "\u{1b}"
        let response: NSApplication.ModalResponse = await withCheckedContinuation { continuation in
            alert.beginSheetModal(for: window) { continuation.resume(returning: $0) }
        }
        return response == .alertFirstButtonReturn
    }

    @discardableResult
    nonisolated private static func validateCompatibility(_ archive: MacTab5Archive, entry: String, bridgeVersion: String?) throws -> [String: Any]? {
        guard archive.names.contains(entry) else { return nil }
        let value = try MacTab5Protocol.object(archive.read(entry, maximum: 8192))
        if let protocolVersion = value["protocolVersion"], MacTab5Protocol.integer(protocolVersion) != 1 {
            throw MacTab5LocalError.invalid("固件协议不兼容，请先更新电脑端。")
        }
        if value["minimumBridgeVersion"] != nil {
            guard let minimum = value["minimumBridgeVersion"] as? String, let required = MacReleaseCatalog.version(minimum),
                  let bridgeVersion, let installed = MacReleaseCatalog.version(bridgeVersion), !installed.lexicographicallyPrecedes(required) else {
                throw MacTab5LocalError.invalid("请先更新电脑端 AI-bot，再升级设备固件。")
            }
        }
        return value
    }
}
