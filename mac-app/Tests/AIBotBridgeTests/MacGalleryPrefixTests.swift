import XCTest
@testable import AIBotBridge

final class MacGalleryPrefixTests: XCTestCase {
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private let flags: [String:Any] = ["op":"catalog","guideBatch":"1","annualPrefix":"1"]
    private let manifest: [String:Any] = ["op":"manifest","date":"2026-01-01","guideVersion":3,"includeGuide":true]
    private let scale = ProcessInfo.processInfo.environment["GALLERY_SCALE"] == "1"
    override func tearDownWithError() throws {
        if FileManager.default.fileExists(atPath:root.path) { try FileManager.default.removeItem(at:root) }
    }

    // Test the v1 authentication and response encoding with a synthetic pairing.
    private final class Client {
        let gallery: MacTab5Gallery, category: String, service: MacTab5Service
        let key = Data(0..<32), device = "001122334455"
        var requests = 0
        init(_ gallery: MacTab5Gallery, _ category: String) {
            self.gallery = gallery
            self.category = category
            let pair = MacTab5Pairing(deviceId:device,usbPath:"/dev/cu.usbmodem-fixture",key:key,confirmed:true)
            service = MacTab5Service(port:8765,gallery:gallery,load:{ pair },save:{ _ in })
        }

        func call(_ fields: [String:Any], _ extras: [String:Any] = [:], wifi: Bool = false, reject: Bool = false, upload: Data = Data(), expected: Int = 200) throws -> [String:Any] {
            var body = fields.merging(extras) { _, new in new }
            body["kind"] = "gallery"
            body["category"] = category
            body["session"] = service.session
            body["issuedAt"] = Int64(Date().timeIntervalSince1970 * 1000)
            let nonce = MacTab5Protocol.identifier()
            let clear = try upload.isEmpty ? MacTab5Protocol.json(body) : MacTab5Binary.pack(body,bytes:upload,bulk:true,response:false)
            let packet = try MacTab5Protocol.encrypt(clear,key:key,challenge:nonce,maximum:MacTab5Binary.maximumRequest)
            let proof = MacTab5Protocol.proof(key:key,message:"POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))")
            requests += 1
            let (status, response) = service.rpc(device:device,nonce:nonce,proof:reject ? "":proof,packet:packet,transport:wifi ? "Wi-Fi":"USB")
            if reject { XCTAssertEqual(status,401); XCTAssertTrue(response.isEmpty); return [:] }
            XCTAssertEqual(status,200)
            if response.starts(with:Data("T5S1".utf8)) {
                return ["raw":try MacTab5GalleryBatchTests.decodeStream(response,key:key,nonce:nonce)]
            }
            let (decoded,raw) = try MacTab5Binary.open(MacTab5Protocol.decrypt(response,key:key,challenge:nonce),response:true)
            XCTAssertEqual(decoded["status"] as? Int,expected)
            if !raw.isEmpty { return ["raw":raw] }
            return try XCTUnwrap(decoded["body"] as? [String:Any])
        }
    }

    private func install(_ gallery: MacTab5Gallery, _ category: String, order: [Int], pages: [Int], version: Int = 1) throws {
        let jpeg = try MacTab5TestData.jpeg()
        var files = [String:Data]()
        for name in ["provenance.json","selection.json","LICENSE","THIRD_PARTY_NOTICES.md"] { files[name] = Data("{}".utf8) }
        var works = [MacTab5Artwork](), rows = [[String:Any]]()
        for (i,count) in pages.enumerated() {
            let id = "work-\(i)"
            let h = (0..<count).map { "\(id)-\($0)-h.jpg" }, v = (0..<count).map { "\(id)-\($0)-v.jpg" }
            for name in h + v { files[name] = jpeg + Data(name.utf8) }
            works.append(.init(id:id,category:category,title:id,author:"fixture",source:id,license:"MIT",frames:h,workId:id,portraitFrames:v))
            rows.append(["id":id,"workId":id,"category":category,"title":id,"author":"fixture","overview":version == 16 && i < 22 ? "updated":"fixture",
                         "sources":[id],"transcription":["status":"not_available"]])
        }
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        files["catalog.json"] = try encoder.encode(works)
        files["annual-index.json"] = try MacTab5Protocol.json(["schema":1,"category":category,"ids":order.map { "work-\($0)" }])
        files["guides.zh.json"] = try MacTab5Protocol.json(["schemaVersion":1,"language":"zh-CN","works":rows])
        let pack = MacTab5GalleryManifest(schemaVersion:2,version:"2026.12.23.\(version)",category:category,works:pages.count,
                                         frames:pages.reduce(0,+)*2,files:files.mapValues(MacTab5Protocol.sha256),collection:"full")
        _ = try gallery.install(manifest:pack,manifestBytes:encoder.encode(pack),names:Array(files.keys)+["PACK.json"]) { files[$0]! }
    }

    func testAnnualScopeVersionAndLegacyRequests() throws {
        for category in ["painting","calligraphy"] {
            let full = Client(MacTab5Gallery(directory:root,isolatedFull:true),category)
            let annual = Client(MacTab5Gallery(directory:root),category)
            try install(full.gallery,category,order:[2,0],pages:[1,1,2])
            _ = try full.call(flags,reject:true)
            let first = try full.call(flags)
            let revision = try XCTUnwrap(first["revision"] as? String)
            let prefix = try XCTUnwrap(first["annualRevision"] as? String)
            XCTAssertEqual(first["annualWorks"] as? Int,2)
            XCTAssertNotEqual(prefix,revision)
            for _ in 0..<3 {
                let subset = try annual.call(flags,wifi:true)
                XCTAssertEqual(subset["revision"] as? String,prefix)
                XCTAssertNil(subset["annualWorks"]); XCTAssertNil(subset["annualRevision"])
                XCTAssertEqual(try full.call(flags)["revision"] as? String,revision)
                XCTAssertEqual(try full.gallery.browserWorks(category).map(\.id),["work-2","work-0","work-1"])
                XCTAssertTrue(full.gallery.fullCollection); XCTAssertFalse(annual.gallery.fullCollection)
            }
            for request: [String:Any] in [["op":"catalog"],["op":"catalog","guideBatch":"1"],["op":"catalog","annualPrefix":"1"],
                                         ["op":"catalog","annualPrefix":1,"guideBatch":"1"],["op":"catalog","annualPrefix":"1","guideBatch":1]] {
                let reply = try full.call(request)
                XCTAssertNil(reply["annualWorks"]); XCTAssertNil(reply["annualRevision"])
            }
            try install(full.gallery,category,order:[1,0],pages:[1,1,2],version:2)
            let next = try full.call(flags)
            XCTAssertNotEqual(next["annualRevision"] as? String,prefix)
            XCTAssertEqual(next["annualRevision"] as? String,try annual.call(flags)["revision"] as? String)
            XCTAssertNil(try full.call(manifest,["frameRevision":revision])["frameHashes"])
        }
    }

    func testBoundedPairsOrientationFallbackAndMissingEntry() throws {
        let client = Client(MacTab5Gallery(directory:root,isolatedFull:true),"calligraphy")
        try install(client.gallery,client.category,order:[1],pages:[1,64])
        let catalog = try client.call(flags)
        let revision = try XCTUnwrap(catalog["revision"] as? String)
        let legacy = try client.call(manifest)
        let first = try client.call(manifest,["frameRevision":revision])
        let hashes = try XCTUnwrap(first["frameHashes"] as? String)
        XCTAssertEqual(hashes.count,8192)
        XCTAssertEqual(first["frameRevision"] as? String,revision)
        XCTAssertEqual(try MacTab5Protocol.json(first.filter { !["frameRevision","frameHashes"].contains($0.key) }),try MacTab5Protocol.json(legacy))
        let last = try client.call(manifest,["orientation":"portrait","frame":63,"frameRevision":revision],wifi:true)
        XCTAssertEqual(last["frameHashes"] as? String,hashes)
        XCTAssertEqual(last["sha256"] as? String,String(hashes.suffix(64)))
        let other = try client.call(manifest,["date":"2026-01-02","frameRevision":revision])
        XCTAssertEqual((other["frameHashes"] as? String)?.count,128)
        XCTAssertNotEqual(other["workId"] as? String,first["workId"] as? String)
        for extra: [String:Any] in [[:],["frameRevision":catalog["annualRevision"]!],["frameRevision":revision.uppercased()],
                                    ["frameRevision":revision,"guideVersion":2],["frameRevision":revision,"includeGuide":false],
                                    ["frameRevision":revision,"includeGuide":1]] {
            let reply = try client.call(manifest,extra)
            XCTAssertNil(reply["frameRevision"]); XCTAssertNil(reply["frameHashes"])
        }
        let path = root.appendingPathComponent("calligraphy/PACK.json")
        var data = try MacTab5Protocol.object(Data(contentsOf:path))
        var files = try XCTUnwrap(data["files"] as? [String:String])
        files.removeValue(forKey:"work-1-63-v.jpg")
        data["files"] = files
        try MacTab5Protocol.json(data).write(to:path,options:.atomic)
        let incomplete = try client.call(flags)
        XCTAssertNil(incomplete["annualRevision"])
        let fallback = try client.call(manifest,["frameRevision":try XCTUnwrap(incomplete["revision"] as? String)])
        XCTAssertNil(fallback["frameHashes"]); XCTAssertEqual(fallback["sha256"] as? String,legacy["sha256"] as? String)
    }
}

extension MacGalleryPrefixTests {
    // Simulate a TF lookup, not device persistence. RPC time excludes the
    // independent disk hash oracle and includes request and response crypto.
    private func checkFrames(_ client: Client, works: [MacTab5Artwork], offset: Int, revision: String,
                             history: [String:String] = [:]) throws {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier:"en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        let start = try XCTUnwrap(formatter.date(from:"2026-01-01"))
        let dir = client.gallery.directory.appendingPathComponent(client.category)
        let initial = client.requests
        var seconds = 0.0, images = 0, mismatches = 0
        var retries = [([String:Any],String)]()
        var staleCache = history
        if let first = works.first, let page = first.portraitFrames.indices.last, !history.isEmpty {
            staleCache["\(first.id)/\(page)/true"] = String(repeating:"0",count:64)
        }
        for (i,work) in works.enumerated() {
            let date = try XCTUnwrap(Calendar(identifier:.gregorian).date(byAdding:.day,value:i+offset,to:start))
            let query: [String:Any] = ["date":formatter.string(from:date),"frameRevision":revision]
            let tick = ProcessInfo.processInfo.systemUptime
            let result = try client.call(manifest,query,wifi:i%2 == 0)
            seconds += ProcessInfo.processInfo.systemUptime - tick
            XCTAssertEqual(result["workId"] as? String,work.workId)
            XCTAssertEqual(result["frameRevision"] as? String,revision)
            let list = try XCTUnwrap(result["frameHashes"] as? String)
            XCTAssertEqual(list.utf8.count,128*work.frames.count)
            var iterator = list[...]
            for page in work.frames.indices {
                for portrait in [false,true] {
                    let name = portrait ? work.portraitFrames[page]:work.frames[page]
                    let digest = MacTab5Protocol.sha256(try Data(contentsOf:dir.appendingPathComponent(name)))
                    let advertised = String(iterator.prefix(64))
                    iterator = iterator.dropFirst(64)
                    XCTAssertEqual(advertised,digest)
                    if !history.isEmpty {
                        let key = "\(work.id)/\(page)/\(portrait)"
                        if history[key] != advertised { mismatches += 1 }
                        if staleCache[key] != advertised {
                            let retry: [String:Any] = ["op":"manifest","frame":page,"orientation":portrait ? "portrait":"landscape","date":query["date"]!]
                            retries.append((retry,digest))
                        }
                    }
                    images += 1
                }
            }
        }
        XCTAssertEqual(client.requests-initial,works.count)
        XCTAssertEqual(mismatches,0)
        print("FRAME_CHECK category=\(client.category) offset=\(offset) works=\(works.count) images=\(images) manifests=\(client.requests-initial) rpc_ms=\(Int(seconds*1000))")
        XCTAssertEqual(retries.count,history.isEmpty ? 0:1)
        for (retry,expected) in retries {
            let count = client.requests
            let response = try client.call(retry)
            XCTAssertEqual(response["sha256"] as? String,expected)
            XCTAssertEqual(client.requests-count,1)
        }
    }

    func testAnnualReorderKeepsIdentityButInvalidatesPositions() throws {
        let category = "calligraphy"
        let full = Client(MacTab5Gallery(directory:root,isolatedFull:true),category)
        let n = scale ? 929:7, annual = scale ? 366:3, displaced = scale ? 63:1
        let tail = n-annual
        // The scale fixture has 3,098 annual and 4,064 remaining images.
        let pages = (0..<n).map { i in i < tail ? (i < 343 ? 4:3) : (i-tail < 85 ? 5:4) }
        let newOrder = Array(tail..<n)
        let oldOrder = Array(0..<displaced) + Array(newOrder.dropFirst(displaced))
        try install(full.gallery,category,order:oldOrder,pages:pages)
        let old = try full.gallery.browserWorks(category)
        let previous = try full.gallery.installed(category)
        let prior = try full.call(flags)
        try install(full.gallery,category,order:newOrder,pages:pages,version:2)
        let current = try full.gallery.browserWorks(category)
        let next = try full.call(flags)
        let revision = try XCTUnwrap(next["revision"] as? String)
        XCTAssertNotEqual(prior["revision"] as? String,revision)
        XCTAssertNotEqual(prior["imageRevision"] as? String,next["imageRevision"] as? String)
        XCTAssertFalse((next["deltaSources"] as? [String] ?? []).contains(try XCTUnwrap(prior["revision"] as? String)))
        XCTAssertEqual(Set(old.map(\.id)),Set(current.map(\.id)))
        XCTAssertEqual(Set(old.prefix(annual).map(\.id)).subtracting(current.prefix(annual).map(\.id)).count,displaced)
        XCTAssertTrue(zip(old.dropFirst(annual),current.dropFirst(annual)).allSatisfy { $0.id != $1.id })
        let subset = Client(MacTab5Gallery(directory:root),category)
        XCTAssertEqual(try subset.call(flags)["revision"] as? String,next["annualRevision"] as? String)
        XCTAssertEqual(next["annualWorks"] as? Int,annual)
        var history = [String:String]()
        for work in old {
            for page in work.frames.indices {
                history["\(work.id)/\(page)/false"] = previous.files[work.frames[page]]
                history["\(work.id)/\(page)/true"] = previous.files[work.portraitFrames[page]]
            }
        }
        try checkFrames(full,works:Array(current.dropFirst(annual)),offset:annual,revision:revision,history:history)
    }

    func testFullPaintingPrefix() throws {
        let category = "painting"
        let full = Client(MacTab5Gallery(directory:root,isolatedFull:true),category)
        let annual = Client(MacTab5Gallery(directory:root),category)
        let n = scale ? 1765:6, prefix = scale ? 366:2
        try install(full.gallery,category,order:Array((n-prefix)..<n),pages:Array(repeating:1,count:n))
        let reply = try full.call(flags)
        XCTAssertEqual(reply["works"] as? Int,n)
        XCTAssertEqual(reply["annualWorks"] as? Int,prefix)
        XCTAssertEqual(reply["annualRevision"] as? String,try annual.call(flags)["revision"] as? String)
    }

    func testPublicAnnualArchivesWhenProvided() throws {
        guard let path = ProcessInfo.processInfo.environment["GALLERY_ANNUAL_FIXTURE"] else { return }
        for category in ["painting","calligraphy"] {
            let gallery = MacTab5Gallery(directory:URL(fileURLWithPath:path))
            let client = Client(gallery,category)
            let catalog = try client.call(flags)
            XCTAssertNil(catalog["annualRevision"]); XCTAssertNil(catalog["annualWorks"])
            let works = try gallery.browserWorks(category)
            XCTAssertEqual(works.count,366)
            try checkFrames(client,works:works,offset:0,revision:XCTUnwrap(catalog["revision"] as? String))
        }
    }
}

extension MacGalleryPrefixTests {
    func testInventoryRetryReverseReuseAndResume() throws {
        for (category,n,start) in [("calligraphy",64,0),("calligraphy",scale ? 929:74,scale ? 859:4),("painting",scale ? 1765:75,scale ? 1695:5)] {
            let client = Client(MacTab5Gallery(directory:root,isolatedFull:true),category)
            try install(client.gallery,category,order:Array(0..<min(366,n)),pages:Array(repeating:1,count:n))
            let pack = try client.gallery.installed(category)
            let catalog = try client.call(flags,["workPlan":"1"])
            XCTAssertEqual(catalog["workPlan"] as? Int,1)
            XCTAssertNil(try client.call(flags,["workPlan":1])["workPlan"])
            let revision = try XCTUnwrap(catalog["revision"] as? String)
            var inventory = Data(count:start*64)
            for physical in start..<n {
                let i = n-1-physical+start
                let id = "work-\(i)"
                let pair = pack.files[id+"-0-h.jpg"]! + pack.files[id+"-0-v.jpg"]!
                let digest = try MacGalleryWorkPlan.candidate(id:id,hashes:pair)
                inventory.append(Data(count:32)); inventory.append(digest)
            }
            for miss in [false,true] {
                if miss {
                    let id = "work-\(start)"
                    let oldPortrait = MacTab5Protocol.sha256(Data("old portrait".utf8))
                    let digest = try MacGalleryWorkPlan.candidate(id:id,hashes:pack.files[id+"-0-h.jpg"]! + oldPortrait)
                    inventory.replaceSubrange(n*64-32..<n*64,with:digest)
                }
                let began = ProcessInfo.processInfo.systemUptime
                let sha = MacTab5Protocol.sha256(inventory)
                let common: [String:Any] = ["revision":revision,"imageRevision":catalog["imageRevision"]!,"from":sha,"binaryReply":true,"bulkReply":true]
                func send(_ offset:Int,_ bytes:Data,_ status:Int = 200) throws {
                    let ack = try client.call(common,["op":"workSummary","inventory":"1","offset":offset,"sha256":sha],wifi:offset>0,upload:bytes,expected:status)
                    if status == 200 { XCTAssertEqual(ack["count"] as? Int,bytes.count); XCTAssertEqual(ack["offset"] as? Int,offset) }
                }
                func plan(_ index:Int,_ status:Int = 200) throws -> [String:Any] {
                    try client.call(common,["op":"workPlan","start":index,"summarySha":sha],expected:status)
                }
                var corrupt = inventory
                corrupt[0] ^= 1
                if corrupt.count <= MacTab5Binary.bulk { try send(0,corrupt,409) }
                try send(0,inventory.prefix(64)); try send(0,inventory.prefix(64))
                try send(inventory.count,Data([0]),409)
                _ = try client.call(common,["op":"workSummary","inventory":"1","sha256":sha,"offset":0,"imageRevision":sha],upload:Data([0]),expected:409)
                _ = try client.call(common,["op":"workSummary","inventory":"1","sha256":sha,"offset":0,"bulkReply":false],upload:Data([0]),expected:409)
                try send(70,Data([0]),409); try send(0,Data([1]),409)
                try send(32,inventory.subdata(in:32..<96),409)
                _ = try plan(start,409)
                for pos in stride(from:64,to:inventory.count,by:32000) {
                    try send(pos,inventory.subdata(in:pos..<min(pos+32000,inventory.count)))
                }
                var cursor = start, chunks = [String](), payload = 0
                var timings = [Int]()
                while cursor < n {
                    let tick = ProcessInfo.processInfo.systemUptime
                    let batch = try plan(cursor)
                    timings.append(Int((ProcessInfo.processInfo.systemUptime-tick)*1000000))
                    let end = try XCTUnwrap(batch["end"] as? Int)
                    XCTAssertEqual(end,min(cursor+32,n))
                    XCTAssertEqual(batch["matched"] as? Int,n-start-(miss ? 1:0))
                    let read: [String:Any] = ["op":"guideBatchRead","offset":0,"count":batch["bytes"]!,"sha256":batch["sha"]!,"streamReply":true]
                    let bytes = try XCTUnwrap(client.call(common,read,wifi:cursor == start)["raw"] as? Data)
                    XCTAssertEqual(MacTab5Protocol.sha256(bytes),batch["sha"] as? String)
                    XCTAssertEqual(bytes.last,10)
                    let lines = bytes.split(separator:10)
                    XCTAssertEqual(lines.count,end-cursor)
                    for (j,line) in lines.enumerated() {
                        let row = try MacTab5Protocol.object(Data(line)), i = cursor+j
                        XCTAssertEqual(row["index"] as? Int,i)
                        if miss && i == start {
                            XCTAssertEqual(row["origin"] as? Int,-1)
                            let sizes = try XCTUnwrap(row["sizes"] as? [Int])
                            let date = Calendar.current.date(byAdding:.day,value:i,to:Calendar.current.date(from:DateComponents(year:2026,month:1,day:1))!)!
                            let fmt = DateFormatter(); fmt.locale = Locale(identifier:"en_US_POSIX"); fmt.dateFormat = "yyyy-MM-dd"
                            let hash = String((row["hashes"] as! String).suffix(64))
                            let data = try XCTUnwrap(client.call(common,["op":"read","date":fmt.string(from:date),"orientation":"portrait","sha256":hash,"offset":0,"count":sizes[1]])["raw"] as? Data)
                            XCTAssertEqual(MacTab5Protocol.sha256(data),hash); payload += data.count
                        } else {
                            XCTAssertEqual(row["origin"] as? Int,n-1-i+start)
                            let dir = client.gallery.directory.appendingPathComponent(category)
                            let lengths = try ["h","v"].map { try Data(contentsOf:dir.appendingPathComponent("work-\(i)-0-\($0).jpg")).count }
                            XCTAssertEqual(row["sizes"] as? [Int],lengths)
                        }
                    }
                    chunks.append("\(cursor)..<\(end)"); cursor = end
                }
                print("PLAN \(category) n=\(n) chunks=\(chunks) matched=\(n-start-(miss ? 1:0)) imageBytes=\(payload) plan_us=\(timings) ms=\(Int((ProcessInfo.processInfo.systemUptime-began)*1000))")
                _ = try plan(n,400)
                _ = try client.call(common,["op":"workPlan","summarySha":sha,"start":start,"revision":sha],expected:409)
                _ = try client.call(common,["op":"workSummary","inventory":"1","offset":0,"sha256":sha],expected:409)
                _ = try client.call(common,["op":"catalog"],upload:Data([1]),expected:400)
            }
        }
    }
}

extension MacGalleryPrefixTests {
    func testGuideOnlyChangePreservesBatchPriority() throws {
        let client = Client(MacTab5Gallery(directory:root,isolatedFull:true),"painting")
        let n = scale ? 1765:32
        let pages = (0..<n).map { $0 < 253 ? 2:1 }
        let order = Array(0..<min(n,366))
        try install(client.gallery,"painting",order:order,pages:pages,version:15)
        let before = try client.call(flags)
        try install(client.gallery,"painting",order:order,pages:pages,version:16)
        let tick = ProcessInfo.processInfo.systemUptime
        let after = try client.call(flags,["workPlan":"1"])
        XCTAssertEqual(before["imageRevision"] as? String,after["imageRevision"] as? String)
        let common: [String:Any] = ["from":before["revision"]!,"revision":after["revision"]!,"imageRevision":after["imageRevision"]!,"binaryReply":true,"bulkReply":true]
        let batch = try client.call(common,["op":"guideBatch"])
        XCTAssertEqual(batch["changed"] as? Int,22)
        let payload = try XCTUnwrap(client.call(common,["op":"guideBatchRead","offset":0,"count":batch["bytes"]!,"sha256":batch["sha"]!,"streamReply":true],wifi:true)["raw"] as? Data)
        XCTAssertEqual(MacTab5Protocol.sha256(payload),batch["sha"] as? String)
        print("GUIDES images=\(pages.reduce(0,+)*2) changed=22 bytes=\(payload.count) ms=\(Int((ProcessInfo.processInfo.systemUptime-tick)*1000))")
    }
}

extension MacGalleryPrefixTests {
    func testSummaryIsolationAndReconnection() throws {
        let gallery = MacTab5Gallery(directory:root,isolatedFull:true)
        for category in ["painting","calligraphy"] {
            try install(gallery,category,order:[1],pages:[1,2])
        }
        let first = Client(gallery,"painting"), other = Client(gallery,"calligraphy")
        let catalog = try first.call(flags)
        let data = Data(count:128), sha = MacTab5Protocol.sha256(data)
        let base: [String:Any] = ["revision":catalog["revision"]!,"imageRevision":catalog["imageRevision"]!,
                                 "from":sha,"binaryReply":true,"bulkReply":true]
        let upload: [String:Any] = ["op":"workSummary","sha256":sha,"inventory":"1","offset":0]
        let plan: [String:Any] = ["op":"workPlan","summarySha":sha,"start":0]
        _ = try first.call(base,upload,upload:data.prefix(64))
        let guide = Data(count:64)
        _ = try first.call(base,["op":"guideSummary","sha256":MacTab5Protocol.sha256(guide),"offset":0],upload:guide)
        _ = try first.call(base,plan,expected:409)
        let resumed = Client(gallery,"painting")
        let continuation = upload.filter { $0.key != "inventory" }.merging(["offset":64]) { _,new in new }
        _ = try other.call(base,continuation,upload:guide,expected:409)
        _ = try resumed.call(base,continuation,wifi:true,upload:guide)
        let batch = try resumed.call(base,plan)
        XCTAssertEqual(batch["matched"] as? Int,0)
        let read: [String:Any] = ["op":"guideBatchRead","offset":0,"count":batch["bytes"]!,"sha256":batch["sha"]!]
        _ = try resumed.call(base,read.merging(["sha256":sha]) { _,new in new },expected:409)
        _ = try resumed.call(base,read.merging(["offset":1]) { _,new in new },expected:400)
        _ = try resumed.call(base,read)
        let annual = Client(MacTab5Gallery(directory:root),"painting")
        XCTAssertNil(try annual.call(flags,["workPlan":"1"])["workPlan"])
        _ = try annual.call(base,plan,expected:409)
        try install(gallery,"painting",order:[0],pages:[1,2],version:2)
        _ = try resumed.call(base,read,expected:409)
        _ = try resumed.call(base,plan,expected:409)
    }
}
