import AppKit
import CryptoKit
import UniformTypeIdentifiers

final class MacGalleryProgress: @unchecked Sendable {
    private let lock = NSLock()
    private var stopped = false, committed = false
    private var last = -1
    private let parent: MacGalleryProgress?
    private let update: (String,Int,Bool)->Void
    init(parent: MacGalleryProgress? = nil, update:@escaping (String,Int,Bool)->Void = { _,_,_ in }) {
        self.parent = parent
        self.update = update
    }
    @discardableResult func cancel() -> Bool {
        lock.withLock {
            guard !committed else { return false }
            stopped = true
            return true
        }
    }
    func check() throws {
        try parent?.check()
        if lock.withLock({ stopped }) { throw CancellationError() }
    }
    func commit(_ action: () throws -> Void) throws {
        try parent?.check()
        try lock.withLock {
            guard !stopped else { throw CancellationError() }
            try action()
            committed = true
        }
    }
    func report(_ stage: String, _ value: Int) {
        let event: (Int,Bool)? = lock.withLock {
            let next = min(1000,max(last,value))
            guard !stopped, next > last else { return nil }
            last = next
            return (next,committed)
        }
        if let event { update(stage,event.0,event.1) }
    }
}

struct MacGalleryRelease {
    let category:String, version:String, asset:MacComponentRelease.Asset, checksum:MacComponentRelease.Asset
    static func number(_ text:String) -> [Int]? {
        guard text.range(of:"^\\d{4}\\.\\d{2}\\.\\d{2}(?:\\.\\d+)?$",options:.regularExpression) != nil else { return nil }
        let p = text.split(separator:".").compactMap { Int($0) }; guard (3...4).contains(p.count) else { return nil }
        let date = DateComponents(year:p[0],month:p[1],day:p[2]); let calendar = Calendar(identifier:.gregorian)
        guard let value = calendar.date(from:date), calendar.dateComponents([.year,.month,.day],from:value) == date else { return nil }
        return p.count == 3 ? p+[0]:p
    }
    static func merge(_ candidates: [MacGalleryRelease], into releases: inout [String: MacGalleryRelease]) {
        for candidate in candidates {
            guard let version = number(candidate.version) else { continue }
            if let current = releases[candidate.category], let earlier = number(current.version),
               !earlier.lexicographicallyPrecedes(version) { continue }
            releases[candidate.category] = candidate
        }
    }

    static func parse(_ data:Data) throws -> ([MacGalleryRelease],Int) {
        guard let rows = try JSONSerialization.jsonObject(with:data) as? [[String:Any]] else { throw MacTab5Error.invalidPacket }
        var releases: [MacGalleryRelease] = []
        for row in rows where row["draft"] as? Bool == false && row["prerelease"] as? Bool == false {
            guard let tag = row["tag_name"] as? String, let assets = row["assets"] as? [[String:Any]] else { continue }
            let files: [MacComponentRelease.Asset] = assets.compactMap { value in
                guard let name = value["name"] as? String, name == (name as NSString).lastPathComponent,
                      let raw = value["browser_download_url"] as? String, let url = URL(string:raw), MacUpdateRedirects.allowed(url), url.host == "github.com", url.query == nil, url.fragment == nil,
                      url.path == "/yaoyouzhong/AI-bot/releases/download/\(tag)/\(name)", let size = MacTab5Protocol.integer(value["size"]), size > 0 else { return nil }
                return .init(name:name,url:url,size:size)
            }
            for file in files where file.size <= 2*1024*1024*1024 {
                for (category,prefix) in [("painting","AI-bot-gallery-painting-standard-"),("calligraphy","AI-bot-gallery-calligraphy-standard-"),("painting","AI-bot-DailyPainting-Curated-"),("calligraphy","AI-bot-DailyCalligraphy-Curated-")] {
                    guard file.name.hasPrefix(prefix), file.name.hasSuffix(".zip") else { continue }
                    let version = String(file.name.dropFirst(prefix.count).dropLast(4))
                    guard number(version) != nil, let checksum = files.first(where:{$0.name == file.name+".sha256"}) ?? files.first(where:{$0.name == "SHA256SUMS.txt"}) else { continue }
                    releases.append(.init(category:category,version:version,asset:file,checksum:checksum))
                }
            }
        }
        return (releases,rows.count)
    }
}

/// Downloads into a hash-specific cache; only a complete verified ZIP is installed.
final class MacGalleryDownloader {
    private let session:URLSession
    init(configuration: URLSessionConfiguration = .ephemeral) {
        configuration.timeoutIntervalForRequest = 30
        configuration.timeoutIntervalForResource = 3600
        session = URLSession(configuration: configuration, delegate: MacUpdateRedirects(), delegateQueue: nil)
    }
    deinit { session.invalidateAndCancel() }
    func metadata(_ url:URL, maximum:Int) async throws -> Data {
        guard MacUpdateRedirects.allowed(url) else { throw MacTab5Error.invalidPacket }
        var request = URLRequest(url:url); request.setValue("AI-bot-mac",forHTTPHeaderField:"User-Agent")
        let (bytes,response) = try await session.bytes(for:request)
        guard (response as? HTTPURLResponse)?.statusCode == 200, response.expectedContentLength <= maximum else { throw MacTab5Error.invalidPacket }
        var result = Data(); for try await byte in bytes { try Task.checkCancellation(); guard result.count < maximum else { throw MacTab5Error.invalidPacket }; result.append(byte) }; return result
    }
    func download(_ release:MacGalleryRelease, root:URL, progress:@escaping (Double)->Void) async throws -> URL {
        let hash = try MacReleaseCatalog.checksum(await metadata(release.checksum.url,maximum:256*1024),name:release.asset.name)
        let directory = root.appendingPathComponent("downloads").appendingPathComponent(hash)
        try FileManager.default.createDirectory(at:directory,withIntermediateDirectories:true)
        let file = directory.appendingPathComponent(release.asset.name)
        if !FileManager.default.fileExists(atPath:file.path) { FileManager.default.createFile(atPath:file.path,contents:nil,attributes:[.posixPermissions:0o600]) }
        let handle = try FileHandle(forUpdating:file); defer { try? handle.close() }
        var received = Int64(try handle.seekToEnd())
        if received > release.asset.size { try handle.truncate(atOffset:0); try handle.seek(toOffset:0); received = 0 }
        if received < release.asset.size {
            var request = URLRequest(url:release.asset.url); request.setValue("AI-bot-mac",forHTTPHeaderField:"User-Agent"); request.setValue("identity",forHTTPHeaderField:"Accept-Encoding")
            if received > 0 { request.setValue("bytes=\(received)-",forHTTPHeaderField:"Range") }
            let (bytes,response) = try await session.bytes(for:request)
            guard let http = response as? HTTPURLResponse else { throw MacTab5Error.invalidPacket }
            if http.statusCode == 200 { try handle.truncate(atOffset:0); try handle.seek(toOffset:0); received = 0 }
            else if http.statusCode == 206 { guard http.value(forHTTPHeaderField:"Content-Range") == "bytes \(received)-\(release.asset.size-1)/\(release.asset.size)" else { throw MacTab5Error.invalidPacket } }
            else { throw MacTab5LocalError.invalid("下载失败（HTTP \(http.statusCode)）。") }
            var buffer = Data(); buffer.reserveCapacity(256*1024)
            for try await byte in bytes {
                try Task.checkCancellation(); guard received+Int64(buffer.count) < release.asset.size else { throw MacTab5Error.invalidPacket }; buffer.append(byte)
                if buffer.count == 256*1024 { try handle.write(contentsOf:buffer); received += Int64(buffer.count); buffer.removeAll(keepingCapacity:true); progress(Double(received)/Double(release.asset.size)) }
            }
            try handle.write(contentsOf:buffer); received += Int64(buffer.count)
        }
        guard received == release.asset.size else { throw MacTab5LocalError.invalid("下载未完成，可重试继续下载。") }
        try handle.synchronize(); try handle.seek(toOffset:0); var digest = SHA256()
        while let chunk = try handle.read(upToCount:1024*1024), !chunk.isEmpty { try Task.checkCancellation(); digest.update(data:chunk) }
        guard digest.finalize().map({String(format:"%02x",$0)}).joined() == hash else { try handle.truncate(atOffset:0); throw MacTab5LocalError.invalid("下载文件未通过 SHA-256 校验。") }
        return file
    }
}

final class MacGalleryManager: NSWindowController, NSWindowDelegate {
    private let gallery:MacTab5Gallery, browse:()->Void, downloader = MacGalleryDownloader()
    private let catalogChanged: ([String: MacGalleryRelease]) -> Void
    let status = MacBridgeSettingsStyle.note("")
    private var current: [NSTextField] = [], latest: [NSTextField] = [], buttons: [NSButton] = [], controls: [NSButton] = []
    let progress = NSProgressIndicator(), cancel = NSButton()
    private let meter = NSStackView()
    private let collection = MacSettingsControls.popup(keys:["gallery.annual","gallery.full"]), quality = MacSettingsControls.popup(keys:["gallery.standard_edition","gallery.hd_edition"])
    private var operation:Task<Void,Never>?, installation:MacGalleryProgress?, releases:[String:MacGalleryRelease] = [:], checked = false
    private(set) var busy = false
    init(gallery:MacTab5Gallery,browse:@escaping ()->Void,catalogChanged: @escaping ([String: MacGalleryRelease]) -> Void = { _ in }) {
        self.gallery = gallery; self.browse = browse; self.catalogChanged = catalogChanged
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("gallery.manager"),width:680,height:600,minimumHeight:520)); window?.delegate = self
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("gallery.manager"),subtitle:UiText.text("gallery.mac_description"))
        collection.selectItem(at:gallery.fullCollection ? 1:0); collection.target = self; collection.action = #selector(changeGallerySelection)
        quality.selectItem(at:gallery.useHighQuality ? 1:0); quality.target = self; quality.action = #selector(changeGallerySelection)
        page.add(MacBridgeSettingsStyle.row([MacBridgeSettingsStyle.label(UiText.text("gallery.scope")),collection,MacBridgeSettingsStyle.label(UiText.text("gallery.quality")),quality,NSView()]))
        for (i,key) in ["gallery.painting","gallery.calligraphy"].enumerated() {
            page.section(UiText.text(key)); let installed = MacBridgeSettingsStyle.label(""), online = MacBridgeSettingsStyle.note(""); current.append(installed); latest.append(online)
            page.add(installed); let button = MacSettingsButton(UiText.text("gallery.download")) { [weak self] in self?.download(i) }; buttons.append(button)
            page.add(MacBridgeSettingsStyle.row([online,NSView(),button]))
        }
        page.section(UiText.text("gallery.quality_notes")); page.add(MacBridgeSettingsStyle.label(UiText.text("gallery.quality_detail"))); page.add(MacBridgeSettingsStyle.note(UiText.text("gallery.same_device_images")))
        progress.isIndeterminate = false; progress.minValue = 0; progress.maxValue = 1000; meter.isHidden = true
        meter.spacing = 12; meter.addArrangedSubview(progress); meter.addArrangedSubview(cancel)
        progress.setContentHuggingPriority(.defaultLow, for:.horizontal)
        UiText.set(cancel,UiText.text("gallery.cancel")); cancel.target = self; cancel.action = #selector(cancelGalleryOperation)
        controls = [MacSettingsButton(UiText.text("gallery.browser"),browse),MacSettingsButton(UiText.text("gallery.import")) { [weak self] in self?.importPack() },MacSettingsButton(UiText.text("updates.check")) { [weak self] in self?.check() }]
        page.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("gallery.directory")) { [weak self] in guard let self else { return }; do { try FileManager.default.createDirectory(at:self.gallery.directory,withIntermediateDirectories:true); NSWorkspace.shared.open(self.gallery.directory) } catch { UiText.raw(self.status,error.localizedDescription) } },MacSettingsButton(UiText.text("gallery.instructions")) { NSWorkspace.shared.open(URL(string:"https://github.com/yaoyouzhong/AI-bot/blob/main/DOWNLOADS.md")!) }]))
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:controls,accessory:meter); refresh()
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { operation?.cancel(); installation?.cancel() }
    func open(releases catalog: [String: MacGalleryRelease]? = nil) {
        if !busy, let catalog { releases = catalog; checked = true }
        refresh()
        MacSettingsControls.open(self)
        if !checked && !gallery.fullCollection { check() }
    }
    func windowShouldClose(_ sender:NSWindow) -> Bool { if busy { UiText.set(status,UiText.text("gallery.wait")) }; return !busy }
    private let categories = ["painting","calligraphy"]
    @objc private func changeGallerySelection() {
        guard !busy else { return }
        gallery.selectCollection(full:collection.indexOfSelectedItem == 1,high:quality.indexOfSelectedItem == 1)
        NotificationCenter.default.post(name:Notification.Name("AIBotGallerySelectionChanged"),object:gallery)
        UiText.set(status,UiText.text(gallery.fullCollection ? "gallery.full_selected":"gallery.annual_selected"))
        refresh()
    }
    private func installed(_ category:String) -> MacTab5GalleryManifest? { try? gallery.installed(category) }
    func refresh() {
        for (i,category) in categories.enumerated() {
            let pack = installed(category), hd = gallery.useHighQuality && FileManager.default.fileExists(atPath:gallery.directory.appendingPathComponent(category+"/desktop/desktop-index.relative.json").path)
            if let pack {
                let edition=UiText.text(hd ? "gallery.hd_edition":"gallery.standard_edition")
                let version:Any=hd ? gallery.hdEdition(category).map { $0 as Any } ?? UiText.text("gallery.installed") : pack.version
                let base=UiText.text("gallery.edition_count",edition,version,pack.works)
                UiText.set(current[i],UiText.text("gallery.value_suffix",base,gallery.useHighQuality && !hd ? UiText.text("gallery.missing_hd_suffix") : "",pack.collection == "full" && !gallery.fullCollection ? UiText.text("gallery.annual_index") : ""))
            } else { UiText.set(current[i],UiText.text("gallery.not_installed")) }
            if gallery.fullCollection && pack?.collection != "full" { UiText.set(current[i],UiText.text("gallery.full_missing")) }
            let release=releases[category]
            if pack?.collection == "full" { UiText.set(latest[i],UiText.text("gallery.shared_images")) }
            else if gallery.fullCollection { UiText.set(latest[i],UiText.text("gallery.full_required")) }
            else if let release { UiText.set(latest[i],UiText.text("gallery.online_version",release.version,release.asset.size/1048576)) }
            else { UiText.set(latest[i],UiText.text(checked ? "gallery.online_missing":"gallery.online_unchecked")) }
            let newer = release.map { r in pack.flatMap { MacGalleryRelease.number($0.version) }.map { $0.lexicographicallyPrecedes(MacGalleryRelease.number(r.version)!) } ?? true } ?? false
            buttons[i].isEnabled = !busy && !gallery.fullCollection && pack?.collection != "full" && !hd && newer; UiText.set(buttons[i],UiText.text(gallery.fullCollection || pack?.collection == "full" ? "gallery.local_install" : hd ? "gallery.hd_ready" : pack == nil ? "gallery.download":newer ? "gallery.upgrade":"gallery.installed"))
        }
        controls.forEach { $0.isEnabled = !busy }; controls.last?.isEnabled = !busy && !gallery.fullCollection; collection.isEnabled = !busy; quality.isEnabled = !busy; meter.isHidden = !busy; window?.contentView?.layoutSubtreeIfNeeded()
    }
    @objc private func cancelGalleryOperation() { guard installation?.cancel() != false else { return }; cancel.isEnabled = false; operation?.cancel(); UiText.set(status,UiText.text("gallery.cancelling")) }
    func run(_ message:UiText.Value,_ body:@escaping () async throws -> UiText.Value) {
        guard !busy else { return }; busy = true; cancel.isEnabled = true; progress.doubleValue = 0; UiText.set(status,message); refresh()
        operation = Task { [weak self] in guard let self else { return }; do { let text = try await body(); await MainActor.run { UiText.set(self.status,text) } }
            catch { await MainActor.run { UiText.set(self.status,error is CancellationError ? UiText.text("gallery.operation_cancelled"):UiText.text("gallery.operation_failed",error.localizedDescription)) } }
            await MainActor.run { self.busy = false; self.operation = nil; self.installation = nil; self.refresh() }
        }
    }
    private func check() { run(UiText.text("gallery.checking")) { [self] in
        var found:[String:MacGalleryRelease] = [:], complete = false
        for page in 1...10 {
            let (rows,count) = try MacGalleryRelease.parse(await downloader.metadata(URL(string:"https://api.github.com/repos/yaoyouzhong/AI-bot/releases?per_page=100&page=\(page)")!,maximum:2*1024*1024))
            MacGalleryRelease.merge(rows, into: &found)
            if count < 100 { complete = true; break }
        }
        guard complete else { throw MacTab5LocalError.invalid("发布目录超过查询范围。") }
        await MainActor.run { self.releases = found; self.checked = true; self.catalogChanged(found) }; return UiText.text("gallery.checked")
    } }
    func showProgress(_ stage: String, _ value: Int, committed: Bool) {
        guard operation?.isCancelled != true, Double(value) >= progress.doubleValue else { return }
        meter.isHidden = false
        progress.doubleValue = Double(value)
        cancel.isEnabled = !committed
        UiText.set(status,UiText.text("gallery.stage." + stage,value/10))
    }
    func install(_ url:URL, expected:MacGalleryRelease? = nil) async throws -> UiText.Value {
        let state = MacGalleryProgress { [weak self] stage, value, committed in
            let total = expected == nil ? value : 600 + value*400/1000
            DispatchQueue.main.async {
                guard let self, self.installation != nil, self.operation?.isCancelled != true else { return }
                self.showProgress(stage,total,committed:committed)
            }
        }
        await MainActor.run { self.installation = state; UiText.set(self.status,UiText.text("gallery.installing")) }
        let result = try await withTaskCancellationHandler(operation:{ try await Task.detached { [gallery] in
            if let expected { let archive = try MacTab5Archive(url); let bytes = try archive.read("PACK.json",maximum:2*1024*1024); let pack = try JSONDecoder().decode(MacTab5GalleryManifest.self,from:bytes); guard pack.category == expected.category, pack.version == expected.version else { throw MacTab5Error.invalidPacket } }
            return try gallery.install(url,progress:state)
        }.value },onCancel:{ state.cancel() })
        return UiText.text("gallery.installed_summary",UiText.text(result.category == "painting" ? "gallery.painting":"gallery.calligraphy"),gallery.hdEdition(result.category).map { UiText.text("gallery.edition_version",UiText.text("gallery.hd_edition"),$0) as Any } ?? result.version,result.works)
    }
    private func importPack() { guard !busy else { return }; let panel = NSOpenPanel(); panel.allowedContentTypes = [.zip]; panel.allowsMultipleSelection = false; panel.title = UiText.get("gallery.select_package"); guard panel.runModal() == .OK, let url = panel.url else { return }; run(UiText.text("gallery.check_package")) { [self] in try await install(url) } }
    private func download(_ index:Int) { guard let release = releases[categories[index]] else { return }; run(UiText.text("gallery.download_resumable")) { [self] in
        await MainActor.run { self.showProgress("download",0,committed:false) }
        let file = try await downloader.download(release,root:gallery.directory) { [weak self] value in DispatchQueue.main.async { self?.showProgress("download",Int(value*600),committed:false) } }
        try Task.checkCancellation(); let result = try await install(file,expected:release); try? FileManager.default.removeItem(at:file); return result
    } }
}
