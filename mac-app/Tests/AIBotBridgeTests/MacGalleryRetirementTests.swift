import AppKit
import XCTest
@testable import AIBotBridge

private final class GalleryResponse: URLProtocol {
    static var files = [String:Data]()
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        let url = request.url!
        guard let data = Self.files[url.lastPathComponent] else {
            client?.urlProtocol(self, didFailWithError: URLError(.badURL)); return
        }
        client?.urlProtocol(self, didReceive: HTTPURLResponse(url: url, statusCode: 200, httpVersion: nil, headerFields: nil)!, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: data)
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

final class MacGalleryRetirementTests: XCTestCase {
    private let fm = FileManager.default
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private var installed: URL { root.appendingPathComponent("installed") }
    private let source = "作品/高清.jpg"
    override func tearDownWithError() throws { if fm.fileExists(atPath: root.path) { try fm.removeItem(at: root) } }

    private func archive(_ category: String, _ v: Int, hd: Bool, full: Bool = false) throws -> URL {
        let folder = root.appendingPathComponent(UUID().uuidString)
        let bundle = folder.appendingPathComponent("bundle")
        try fm.createDirectory(at: bundle.appendingPathComponent("作品"), withIntermediateDirectories: true)
        var files = try MacTab5TestData.galleryFiles()
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        let ids = full ? ["fixture","extra"] : ["fixture"]
        if full {
            files["other.jpg"] = files["landscape.jpg"]
            files["vertical.jpg"] = files["portrait.jpg"]
            files["annual-index.json"] = try MacTab5Protocol.json(["schema":1,"category":category,"ids":["fixture"]])
        }
        if v >= 4 { files["portrait.jpg"]!.append(1) }
        files["catalog.json"] = try encoder.encode(ids.map { id in
            MacTab5Artwork(id:id, category:category, title:"测试", author:"测试", source:id, license:"MIT",
                           frames:[id == "fixture" ? "landscape.jpg":"other.jpg"], workId:id,
                           portraitFrames:[id == "fixture" ? "portrait.jpg":"vertical.jpg"])
        })
        let rows: [[String:Any]] = ids.map { ["id":$0,"workId":$0,"title":"测试","author":"测试","category":category,
                                            "overview":"导读\(v)","sources":["fixture"],"transcription":["status":"not_available"]] }
        files["guides.zh.json"] = try MacTab5Protocol.json(["schemaVersion":1,"language":"zh-CN","works":rows])
        let manifest = MacTab5GalleryManifest(schemaVersion:2, version:"2026.12.23.\(v)", category:category,
                                              works:ids.count, frames:ids.count*2, files:files.mapValues(MacTab5Protocol.sha256),
                                              collection:full ? "full":"annual")
        files["PACK.json"] = try encoder.encode(manifest)
        for (name, bytes) in files { try bytes.write(to:folder.appendingPathComponent(name)) }
        let standard = bundle.appendingPathComponent("standard.zip")
        _ = try MacTab5LocalProcess.run("/usr/bin/zip", ["-q","-j",standard.path] + files.keys.sorted(), directory:folder)
        guard hd else { return standard }
        let image = files["landscape.jpg"]!, sha = MacTab5Protocol.sha256(image)
        let index = MacGalleryDesktopIndex(schema:1, sources:["source":.init(path:source,sha256:sha,width:1280,height:720)],
            pages:[.init(category:category,id:"fixture",workId:"fixture",frame:"landscape.jpg",previewSha256:sha,width:1280,height:720,
                         parts:[.init(source:"source",crop:[0,0,1280,720],dest:[0,0,1280,720],rotation:0)])])
        let outer = ["standard.zip":try Data(contentsOf:standard), source:image, "desktop-index.relative.json":try encoder.encode(index),
                     "catalog.json":try MacTab5Protocol.json(["schema":1,"category":category,"edition":manifest.version,"works":[["id":"fixture"]]])]
        for (key,data) in outer { try data.write(to:bundle.appendingPathComponent(key)) }
        try outer.map { MacTab5Protocol.sha256($0.value)+"  "+$0.key }.joined(separator:"\n")
            .write(to:bundle.appendingPathComponent("SHA256SUMS.txt"),atomically:true,encoding:.utf8)
        let zip = folder.appendingPathComponent("hd.zip")
        _ = try MacTab5LocalProcess.run("/usr/bin/zip", ["-q","-r",zip.path,"bundle"],directory:folder)
        return zip
    }

    private func downloaded(_ url: URL, _ category: String) async throws -> (URL,MacGalleryRelease) {
        let bytes = try Data(contentsOf:url), name = "AI-bot-gallery-\(category)-standard-2026.12.23.2.zip"
        let base = URL(string:"https://github.com/yaoyouzhong/AI-bot/releases/download/fixture/")!
        let sums = Data((MacTab5Protocol.sha256(bytes)+"  "+name+"\n").utf8)
        GalleryResponse.files = [name:bytes,name+".sha256":sums]
        defer { GalleryResponse.files = [:] }
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [GalleryResponse.self]
        let release = MacGalleryRelease(category:category,version:"2026.12.23.2",
            asset:.init(name:name,url:base.appendingPathComponent(name),size:Int64(bytes.count)),
            checksum:.init(name:name+".sha256",url:base.appendingPathComponent(name+".sha256"),size:Int64(sums.count)))
        return (try await MacGalleryDownloader(configuration:config).download(release,root:root) { _ in },release)
    }

    func testRotationAndRestart() async throws {
        for hd in [false,true] {
            for category in ["painting","calligraphy"] {
                let gallery = MacTab5Gallery(directory:installed)
                let other = category == "painting" ? "calligraphy":"painting"
                let unchanged = gallery.revisions()[other]
                var versions = [Int:String]()
                let second = try archive(category,2,hd:hd)
                for v in [1,2,2,3,4] {
                    let local = v == 2 ? second : try archive(category,v,hd:hd)
                    let zip = !hd && v == 2 ? try await downloaded(local,category).0 : local
                    let pack = try gallery.install(zip)
                    let fresh = MacTab5Gallery(directory:installed)
                    XCTAssertEqual(fresh.revisions()[other],unchanged)
                    let work = try XCTUnwrap(fresh.browserWorks(category).first)
                    XCTAssertEqual(try fresh.displayPage(work,frame:0).hd,hd)
                    for orientation in ["portrait","landscape"] {
                        let reply = fresh.handle(["op":"manifest","category":category,"orientation":orientation,"date":"2026-12-23"],binary:true,bulk:true)
                        XCTAssertEqual(reply.body["sha256"] as? String,pack.files[orientation+".jpg"])
                    }
                    let revision = try XCTUnwrap(fresh.revisions()[category])
                    versions[v] = revision
                    for (id, prior) in versions where id < v {
                        let reply = fresh.handle(["op":"guideDelta","category":category,"revision":revision,"from":prior],binary:true,bulk:true)
                        XCTAssertEqual(reply.status,id == v-1 && v < 4 ? 200:409)
                    }
                    try audit(category, hd: hd, v: v)
                }
            }
        }
    }

    private func audit(_ category: String, hd: Bool, v: Int) throws {
        let dirs = try fm.contentsOfDirectory(atPath:installed.path).filter { $0.hasPrefix(category) }
        XCTAssertEqual(dirs,[category])
        var bytes = 0, jpg = 0, imageBytes = 0
        for case let item as URL in fm.enumerator(at:installed.appendingPathComponent(category),includingPropertiesForKeys:nil)! {
            let info = try item.resourceValues(forKeys:[.isRegularFileKey,.fileSizeKey])
            if info.isRegularFile == true {
                bytes += info.fileSize!
                if item.pathExtension == "jpg" { jpg += 1; imageBytes += info.fileSize! }
            }
        }
        XCTAssertEqual(jpg,hd ? 3:2)
        print("ROTATION \(category) hd=\(hd) v=\(v) dirs=\(dirs.count) bytes=\(bytes) jpg=\(jpg) imageBytes=\(imageBytes)")
    }
}

extension MacGalleryRetirementTests {
    func testCancellationCorruptionRollbackAndConcurrentReads() throws {
        let gallery = MacTab5Gallery(directory:installed)
        let first = try archive("painting",1,hd:true), second = try archive("painting",2,hd:true)
        _ = try gallery.install(first)
        let before = gallery.revisions()
        let cancelled = MacGalleryProgress()
        cancelled.cancel()
        XCTAssertThrowsError(try gallery.install(second,progress:cancelled))
        let broken = root.appendingPathComponent("invalid.zip")
        try Data((try Data(contentsOf:second)).prefix(512)).write(to:broken)
        XCTAssertThrowsError(try gallery.install(broken))
        let target = installed.appendingPathComponent("painting")
        XCTAssertThrowsError(try MacTab5Gallery.commit(root.appendingPathComponent("missing"),to:target,backup:installed.appendingPathComponent("rollback")))
        XCTAssertEqual(MacTab5Gallery(directory:installed).revisions(),before)
        let work = try XCTUnwrap(gallery.browserWorks("painting").first)
        let reader = expectation(description:"HD and TAB5 reads during updates")
        DispatchQueue.global().async {
            defer { reader.fulfill() }
            for _ in 0..<40 {
                XCTAssertEqual((try? gallery.displayPage(work,frame:0))?.hd,true)
                XCTAssertEqual(gallery.handle(["category":"painting","op":"manifest","date":"2026-12-23"],binary:true,bulk:true).status,200)
            }
        }
        _ = try gallery.install(second)
        wait(for:[reader],timeout:30)
        XCTAssertNotEqual(gallery.revisions(),before)
    }

    func testUnknownModifiedLinksAndHistorySurvive() throws {
        let gallery = MacTab5Gallery(directory:installed)
        let old = installed.appendingPathComponent("painting")
        let outside = root.appendingPathComponent("external")
        let history = installed.appendingPathComponent("painting.backup-history")
        _ = try gallery.install(archive("painting",1,hd:true))
        try fm.copyItem(at:old,to:history)
        try fm.moveItem(at:old.appendingPathComponent("desktop"),to:outside)
        try fm.createSymbolicLink(at:old.appendingPathComponent("desktop"),withDestinationURL:outside)
        let original = outside.appendingPathComponent(source)
        let bytes = try Data(contentsOf:original)
        let landscape = old.appendingPathComponent("landscape.jpg")
        try fm.removeItem(at:landscape)
        try fm.createSymbolicLink(at:landscape,withDestinationURL:original)
        for name in ["portrait.jpg","mine.jpg"] { try Data("edited".utf8).write(to:old.appendingPathComponent(name)) }
        _ = try gallery.install(archive("painting",2,hd:true))
        let left = try XCTUnwrap(fm.contentsOfDirectory(at:installed,includingPropertiesForKeys:nil).first {
            $0.lastPathComponent.hasPrefix("painting.backup-") && $0.lastPathComponent != history.lastPathComponent
        })
        XCTAssertEqual(try Data(contentsOf:original),bytes)
        XCTAssertEqual(try Data(contentsOf:history.appendingPathComponent("desktop/"+source)),bytes)
        XCTAssertEqual(try fm.destinationOfSymbolicLink(atPath:left.appendingPathComponent("landscape.jpg").path),original.path)
        for name in ["portrait.jpg","mine.jpg"] { XCTAssertEqual(try Data(contentsOf:left.appendingPathComponent(name)),Data("edited".utf8)) }
        XCTAssertTrue(try gallery.displayPage(gallery.browserWorks("painting")[0],frame:0).hd)
        XCTAssertEqual(try gallery.installed("painting").version,"2026.12.23.2")
    }

    func testLegacyIndexMissingBaselineAndInvalidReceipt() throws {
        let gallery = MacTab5Gallery(directory:installed)
        let current = installed.appendingPathComponent("painting")
        let receipt = current.appendingPathComponent(MacGalleryReceipt.name)
        _ = try gallery.install(archive("painting",1,hd:true))
        let a = try XCTUnwrap(gallery.revisions()["painting"])
        try fm.removeItem(at:receipt)
        _ = try gallery.install(archive("painting",2,hd:true))
        let b = try XCTUnwrap(gallery.revisions()["painting"])
        let request = ["op":"guideDelta","from":a,"revision":b,"category":"painting"]
        XCTAssertEqual(gallery.handle(request,binary:true,bulk:true).status,200)
        let legacy = try XCTUnwrap(fm.contentsOfDirectory(at:installed,includingPropertiesForKeys:nil).first { $0.lastPathComponent.hasPrefix("painting.backup-") })
        XCTAssertFalse(fm.fileExists(atPath:legacy.appendingPathComponent("desktop/"+source).path))
        try fm.removeItem(at:receipt)
        XCTAssertEqual(gallery.handle(request,binary:true,bulk:true).status,409)
        XCTAssertEqual(gallery.handle(["op":"workGuide","category":"painting","date":"2026-12-23","revision":b],binary:true,bulk:true).status,200)
        try Data("invalid".utf8).write(to:receipt)
        _ = try gallery.install(archive("painting",3,hd:false))
        let backups = try fm.contentsOfDirectory(at:installed,includingPropertiesForKeys:nil).filter { $0.lastPathComponent.hasPrefix("painting.backup-") }
        XCTAssertTrue(backups.contains { fm.fileExists(atPath:$0.appendingPathComponent("desktop/"+source).path) })
        XCTAssertEqual(try gallery.installed("painting").version,"2026.12.23.3")
    }

    func testAnnualAndFullSelectionAfterReopen() throws {
        for category in ["painting","calligraphy"] {
            let annual = MacTab5Gallery(directory:installed)
            for v in 1...3 { _ = try annual.install(archive(category,v,hd:false,full:true),expectedCollection:"full") }
            XCTAssertEqual(try annual.browserWorks(category).map(\.id),["fixture"])
            let full = MacTab5Gallery(directory:installed,isolatedFull:true)
            XCTAssertEqual(try full.browserWorks(category).map(\.id),["fixture","extra"])
        }
    }
}

extension MacGalleryRetirementTests {
    @MainActor
    func testManagerLocalAndOnlineSummary() async throws {
        _ = NSApplication.shared
        let language = UiText.language
        defer { UiText.initialize(language) }
        let gallery = MacTab5Gallery(directory:installed)
        for lang in ["zh-CN","en"] {
            UiText.initialize(lang)
            let importer = MacGalleryManager(gallery:gallery,browse:{})
            _ = try await importer.install(archive("painting",1,hd:false))
            let manager = MacGalleryManager(gallery:gallery,browse:{})
            let (file,release) = try await downloaded(archive("painting",2,hd:false),"painting")
            let summary = try await manager.install(file,expected:release)
            manager.refresh()
            UiText.set(manager.status,summary)
            let view = try XCTUnwrap(manager.window?.contentView)
            view.layoutSubtreeIfNeeded()
            XCTAssertTrue(manager.status.stringValue.contains(release.version))
            XCTAssertFalse(manager.status.stringValue.contains("备份") || manager.status.stringValue.contains("backup"))
            if let folder = ProcessInfo.processInfo.environment["GALLERY_RENDER_DIR"] {
                let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
                view.cacheDisplay(in:view.bounds,to:bitmap)
                try XCTUnwrap(bitmap.representation(using:.png,properties:[:])).write(to:URL(fileURLWithPath:folder).appendingPathComponent(lang+".png"))
            }
        }
    }
}

extension MacGalleryRetirementTests {
    func testBlockedUnlinkDoesNotUndoCommit() throws {
        let gallery = MacTab5Gallery(directory:installed)
        let a = try archive("painting",1,hd:false), b = try archive("painting",2,hd:false)
        _ = try gallery.install(a)
        let path = installed.appendingPathComponent("painting/portrait.jpg")
        // Pin only a synthetic test file, then restore through its open descriptor.
        let handle = try FileHandle(forReadingFrom:path)
        defer { try? handle.close() }
        try XCTSkipUnless(fchflags(handle.fileDescriptor, UInt32(UF_IMMUTABLE)) == 0)
        defer { XCTAssertEqual(fchflags(handle.fileDescriptor, 0),0) }
        _ = try gallery.install(b)
        let backup = try XCTUnwrap(fm.contentsOfDirectory(at:installed,includingPropertiesForKeys:nil).first { $0.lastPathComponent.hasPrefix("painting.backup-") })
        XCTAssertEqual(try fm.contentsOfDirectory(atPath:backup.path),["portrait.jpg"])
        XCTAssertEqual(try gallery.installed("painting").version,"2026.12.23.2")
        XCTAssertEqual(gallery.handle(["category":"painting","op":"manifest","date":"2026-12-23","orientation":"portrait"],binary:true,bulk:true).status,200)
    }
}

extension MacGalleryRetirementTests {
    func testContinuousInstallStagesCancellationAndSharedFile() throws {
        let gallery = MacTab5Gallery(directory:installed)
        for v in 1...3 {
            var events = [(String,Int,Bool)]()
            let state = MacGalleryProgress { events.append(($0,$1,$2)) }
            _ = try gallery.install(archive("painting",v,hd:v>1),progress:state)
            XCTAssertEqual(events.last?.1,1000)
            XCTAssertTrue(events.dropLast().allSatisfy { $0.1 < 1000 })
            XCTAssertTrue(zip(events,events.dropFirst()).allSatisfy { $0.1 < $1.1 })
            XCTAssertTrue(events.contains { $0.0 == "cleanup" && $0.2 })
            XCTAssertFalse(state.cancel())
            if v > 1 { XCTAssertTrue(events.contains { $0.0 == "originals" && !$0.2 }) }
        }
        let before = gallery.revisions()
        var cancel: MacGalleryProgress!
        cancel = MacGalleryProgress { stage,_,_ in if stage == "activate" { cancel.cancel() } }
        XCTAssertThrowsError(try gallery.install(archive("painting",4,hd:true),progress:cancel))
        cancel = nil
        XCTAssertEqual(before,gallery.revisions())
        _ = try gallery.install(archive("calligraphy",1,hd:true))
        let shared = installed.appendingPathComponent("calligraphy/desktop/"+source)
        let replaced = installed.appendingPathComponent("painting/desktop/"+source)
        let bytes = try Data(contentsOf:shared)
        try fm.removeItem(at:replaced)
        try fm.linkItem(at:shared,to:replaced)
        _ = try gallery.install(archive("painting",4,hd:true))
        XCTAssertEqual(try Data(contentsOf:shared),bytes)
        XCTAssertEqual(try shared.resourceValues(forKeys:[.linkCountKey]).linkCount,2)
    }

    @MainActor
    func testPinnedInstallProgress() async throws {
        _ = NSApplication.shared
        let saved = UiText.language
        defer { UiText.initialize(saved) }
        for language in ["zh-CN","en"] {
            UiText.initialize(language)
            let manager = MacGalleryManager(gallery:MacTab5Gallery(directory:installed),browse:{})
            let window = try XCTUnwrap(manager.window), view = try XCTUnwrap(window.contentView)
            manager.run(UiText.text("gallery.installing")) { UiText.text("gallery.checked") }
            for compact in [false,true] {
                let size = compact ? window.contentMinSize:NSSize(width:680,height:600)
                window.setContentSize(size)
                manager.showProgress(compact ? "cleanup":"originals",compact ? 987:658,committed:compact)
                view.layoutSubtreeIfNeeded()
                let page = try XCTUnwrap(view.subviews.compactMap { $0 as? MacBridgeSettingsPage }.first)
                page.fitDocument()
                let pos = manager.progress.convert(manager.progress.bounds,to:view)
                if compact { page.contentView.scroll(to:NSPoint(x:0,y:max(0,page.documentView!.bounds.height-page.contentSize.height))) }
                view.layoutSubtreeIfNeeded()
                XCTAssertEqual(manager.progress.convert(manager.progress.bounds,to:view),pos)
                XCTAssertGreaterThan(pos.width,200)
                XCTAssertTrue(view.bounds.contains(pos))
                XCTAssertEqual(manager.cancel.isEnabled,!compact)
                XCTAssertTrue(manager.status.stringValue.hasSuffix(compact ? "98%":"65%"))
                if let folder = ProcessInfo.processInfo.environment["GALLERY_RENDER_DIR"] {
                    let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
                    view.cacheDisplay(in:view.bounds,to:bitmap)
                    let path = URL(fileURLWithPath:folder).appendingPathComponent("\(language)-\(Int(size.width)).png")
                    try XCTUnwrap(bitmap.representation(using:.png,properties:[:])).write(to:path)
                }
            }
        }
    }
}
