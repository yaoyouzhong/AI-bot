import XCTest
import SQLite3
@testable import AIBotBridge

final class GeminiFixture {
    let root: URL, index: URL, home: URL
    var desktop: MacGeminiDesktop { .init(home: home) }
    init(_ base: URL) throws {
        home = base.resolvingSymlinksInPath()
        root = home.appendingPathComponent(".gemini/antigravity")
        index = root.appendingPathComponent("conversation_summaries.db")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        try sql("""
          CREATE TABLE conversation_summaries(conversation_id TEXT,status TEXT,not_fully_idle INT,killed INT,
          title TEXT,workspace_uris TEXT,nesting_depth INT,parent_conversation_id TEXT,last_modified_time INTEGER);
          CREATE TABLE conversations_fts(conversation_id TEXT,archived INT);
          """)
    }
    func sql(_ sql: String) throws {
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        guard sqlite3_open(index.path, &db) == SQLITE_OK,
              sqlite3_exec(db, sql, nil, nil, nil) == SQLITE_OK else { throw MacTab5Error.invalidPacket }
    }
    @discardableResult func add(_ project: String = "Project", archived: Bool = false, depth: Int = 0,
                                parent: String = "", rank: Int = 1) throws -> String {
        let id = UUID().uuidString.lowercased()
        let dir = home.appendingPathComponent(project)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: log(id).deletingLastPathComponent(), withIntermediateDirectories: true)
        try sql("""
          INSERT INTO conversation_summaries(conversation_id,status,not_fully_idle,killed,title,workspace_uris,nesting_depth,parent_conversation_id,last_modified_time) VALUES ('\(id)','CASCADE_RUN_STATUS_IDLE',0,0,'Demo',
          '["\(dir.absoluteString)"]',\(depth),'\(parent)',\(rank));
          INSERT INTO conversations_fts VALUES ('\(id)',\(archived ? 1 : 0));
          """)
        try append(id, 1, "Hello")
        return id
    }
    func log(_ id: String) -> URL { root.appendingPathComponent("brain/\(id)/.system_generated/logs/transcript.jsonl") }
    func append(_ id: String, _ step: Int, _ content: String, user: Bool = true, status: String = "DONE",
                date: Date = Date(), extra: [String: Any] = [:], complete: Bool = true) throws {
        var row: [String: Any] = ["source": user ? "USER_EXPLICIT" : "MODEL",
            "type": user ? "USER_INPUT" : "PLANNER_RESPONSE", "status": status, "thinking":"NOT_VISIBLE",
            "content": user ? "<USER_REQUEST>\(content)</USER_REQUEST><ADDITIONAL_METADATA>NOT_VISIBLE" : content,
            "step_index":step, "created_at":ISO8601DateFormatter().string(from: date)]
        row.merge(extra) { _, new in new }
        var data = try JSONSerialization.data(withJSONObject: row)
        if complete { data.append(10) }
        if !FileManager.default.fileExists(atPath: log(id).path) { try data.write(to: log(id)); return }
        let handle = try FileHandle(forWritingTo: log(id))
        defer { try? handle.close() }
        try handle.seekToEnd()
        try handle.write(contentsOf: data)
    }
}

final class MacGeminiDesktopTests: XCTestCase {
    private func fixture() throws -> GeminiFixture {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        addTeardownBlock { try FileManager.default.removeItem(at: dir) }
        return try GeminiFixture(dir)
    }

    @MainActor func testMissingRootUsesOnlyUniqueLiveProjectEvidenceForDisplay() throws {
        let f = try fixture()
        try f.sql("ALTER TABLE conversation_summaries ADD COLUMN project_id TEXT")
        let old = try f.add("old"), live = try f.add("current"), other = try f.add("other")
        let project = UUID().uuidString
        try FileManager.default.removeItem(at: f.home.appendingPathComponent("old"))
        func choices() throws -> [MacAntigravitySessionChoice] {
            try XCTUnwrap(f.desktop.entries(names:true)).map(\.choice)
        }
        func oldChoice() throws -> MacAntigravitySessionChoice {
            try XCTUnwrap(choices().first { $0.id == old })
        }
        try f.sql("UPDATE conversation_summaries SET project_id='00000000-0000-0000-0000-000000000000' WHERE conversation_id!='\(other)'")
        XCTAssertNil(try oldChoice().displayWorkspace)
        try f.sql("UPDATE conversation_summaries SET project_id='\(project)' WHERE conversation_id='\(old)'")
        let unresolved = try oldChoice()
        XCTAssertNotNil(unresolved.missingWorkspace)
        XCTAssertNil(unresolved.displayWorkspace)
        XCTAssertNotEqual(unresolved.groupLabel, "brain")
        try f.sql("UPDATE conversation_summaries SET project_id='\(project)' WHERE conversation_id='\(live)'")
        let mapped = try oldChoice()
        XCTAssertEqual(mapped.groupLabel, "current")
        XCTAssertEqual(mapped.directory,unresolved.directory)
        XCTAssertNil(f.desktop.resolve(unresolved, current:{true}))
        let browser = MacAntigravityBrowser(executable:nil, desktop:f.desktop, grouped:true, cached:try choices(), current:{true})
        defer { browser.cancel() }
        browser.start()
        let menu = try XCTUnwrap(browser.catalog())
        XCTAssertEqual(Set(menu.map(\.projectID)).count,2)
        XCTAssertEqual(menu.filter { $0.projectTitle == "current" }.count,2)
        let target = try XCTUnwrap(f.desktop.load(mapped,current:{true}))
        let reply = MacGeminiReply(desktop:f.desktop,target:target,submit:{_,_,_ in XCTFail(); return .failed})
        XCTAssertEqual(reply.reserve(nil,current:{true}),"readonly")
        try f.sql("UPDATE conversation_summaries SET project_id='\(project)' WHERE conversation_id='\(other)'")
        XCTAssertNil(try oldChoice().displayWorkspace)
        XCTAssertNil(f.desktop.resolve(mapped,current:{true}))
        try f.sql("UPDATE conversations_fts SET archived=1 WHERE conversation_id!='\(old)'")
        XCTAssertNil(try oldChoice().displayWorkspace)
    }

    func testClosedWALWithoutSidecarsSupportsCatalogAndStatusReadOnly() throws {
        let f = try fixture()
        let id = try f.add()
        try f.add(archived: true)
        try f.add(depth: 1)
        try f.sql("PRAGMA journal_mode=WAL")
        let before = try Data(contentsOf: f.index)
        XCTAssertEqual(Array(before[18...19]), [2, 2])
        for names in [false, true] {
            XCTAssertEqual(f.desktop.entries(names: names)?.map { $0.choice.id }, [id])
            XCTAssertEqual(try Data(contentsOf: f.index), before)
            for suffix in ["-wal", "-shm", "-journal"] {
                XCTAssertFalse(FileManager.default.fileExists(atPath: f.index.path + suffix))
            }
        }
    }

    func testLiveWALHonorsArchiveChangesNotYetCheckpointed() throws {
        let f = try fixture()
        try f.add()
        try f.sql("PRAGMA journal_mode=WAL")
        let before = try Data(contentsOf: f.index)
        var writer: OpaquePointer?
        defer { sqlite3_close(writer) }
        XCTAssertEqual(sqlite3_open(f.index.path, &writer), SQLITE_OK)
        XCTAssertEqual(sqlite3_exec(writer, "UPDATE conversations_fts SET archived=1", nil, nil, nil), SQLITE_OK)
        XCTAssertEqual(try Data(contentsOf: f.index), before)
        XCTAssertEqual(f.desktop.entries(names: true)?.count, 0)
    }

    func testClosedWALDiscardsResultsIfWriterAppearsDuringRead() throws {
        let f = try fixture()
        try f.add()
        try f.sql("PRAGMA journal_mode=WAL")
        var checks = 0
        let rows = f.desktop.entries(names: true) {
            checks += 1
            if checks == 2 {
                XCTAssertTrue(FileManager.default.createFile(atPath: f.index.path + "-wal", contents: nil))
            }
            return true
        }
        XCTAssertGreaterThanOrEqual(checks, 2)
        XCTAssertNil(rows)
    }

    func testClosedWALRejectsReplacementEvenWithoutSidecars() throws {
        let f = try fixture()
        try f.add()
        try f.sql("PRAGMA journal_mode=WAL")
        let replacement = try fixture()
        try replacement.add(archived: true)
        try replacement.sql("PRAGMA journal_mode=WAL")
        var checks = 0
        let rows = f.desktop.entries(names: true) {
            checks += 1
            if checks == 2 { XCTAssertEqual(rename(replacement.index.path, f.index.path), 0) }
            return true
        }
        XCTAssertGreaterThanOrEqual(checks, 2)
        XCTAssertNil(rows)
        XCTAssertEqual(f.desktop.entries(names: true)?.count, 0)
    }

    @MainActor func testAppFirstPagesWithoutCLIAndDuplicateTitles() throws {
        let f = try fixture()
        for i in 0..<5 { try f.add("One/Same", rank: 10 + i) }
        try f.add("Two/Same")
        try f.add(archived: true)
        try f.add(depth: 1)
        try f.add(parent: "nonempty")
        let browser = MacAntigravityBrowser(executable: nil, desktop: f.desktop, current: { true })
        browser.start()
        defer { browser.cancel() }
        let end = Date().addingTimeInterval(3)
        while browser.catalog() == nil && Date() < end { RunLoop.current.run(until: Date().addingTimeInterval(0.02)) }
        let rows = try XCTUnwrap(browser.catalog())
        XCTAssertEqual(rows.count, 6)
        XCTAssertEqual(Set(rows.map { $0.id }).count, 6)
        XCTAssertEqual(Set(rows.map { $0.projectID }).count, 2)
        XCTAssertTrue(rows.allSatisfy { $0.projectTitle == "App · Same" && $0.title == "Demo" })
        XCTAssertEqual((0...3).map { MacAntigravityBrowser.page(rows, index: $0).count }, [4,1,1,4])
        XCTAssertFalse(browser.select(project: rows[0].projectID, id: rows[5].id))
        let loaded = expectation(description: "most recent explicitly selected row")
        XCTAssertTrue(browser.select(project: rows[0].projectID, id: rows[0].id, completed: { _ in XCTFail("stale row") }))
        XCTAssertTrue(browser.select(project: rows[5].projectID, id: rows[5].id, completed: { result in
            XCTAssertEqual(result?.messages.map { $0.text }, ["Hello"])
            loaded.fulfill()
        }))
        wait(for: [loaded], timeout: 3)
    }

    func testHistoryExcludesToolsSecretsAndPartialTailAndRevalidatesMembership() throws {
        let f = try fixture(), id = try f.add()
        let choice = try XCTUnwrap(f.desktop.entries(names:true)?.first?.choice)
        try f.append(id, 2, "internal", user:false, extra:["tool_calls":[["name":"tool"]]])
        try f.append(id, 3, "discard", user:false, extra:["type":"THINKING"])
        try f.append(id, 4, "回答", user:false)
        try f.append(id, 5, "secret sample")
        try f.append(id, 6, "hidden", user:false, extra:["truncated_fields":["content"]])
        try f.append(id, 7, "Second")
        try f.append(id, 8, "partial", user:false, complete:false)
        let preview = try XCTUnwrap(f.desktop.load(choice, current:{true})?.preview)
        XCTAssertEqual(preview.messages.map { $0.text }, ["Hello","回答","Second"])
        XCTAssertEqual(preview.messages.map { $0.turn }, [0,0,1])
        XCTAssertTrue(preview.filtered && preview.truncated)
        // An already-started record must never be credited to a later send.
        XCTAssertNil(f.desktop.load(choice, current:{true})?.lastStep)
        XCTAssertNil(f.desktop.load(choice, current:{false}))
        try f.sql("UPDATE conversations_fts SET archived=1")
        XCTAssertNil(f.desktop.load(choice, current:{true}))
        try Data("corrupt".utf8).write(to:f.index)
        XCTAssertNil(f.desktop.entries(names:true))
        XCTAssertNil(f.desktop.load(choice, current:{true}))
    }

    func testMixedDesktopAnswerKeepsSafeProseAndTurnBoundaries() throws {
        let f = try fixture(), id = try f.add()
        try f.append(id,2,"First answer",user:false)
        try f.append(id,3,"Second request")
        try f.append(id,4,"Read [guide](https://example.test/private) today.\npassword:\nHIDDEN\n```swift\nINTERNAL\n```\nSee /private/hidden here.\nNext paragraph",user:false)
        try f.append(id,5,"Third request")
        try f.append(id,6,"Complete line\nUnfinished",user:false,extra:["truncated_fields":["content"]])
        let choice = try XCTUnwrap(f.desktop.entries(names:true)?.first?.choice)
        let preview = try XCTUnwrap(f.desktop.load(choice,current:{true})?.preview)
        XCTAssertEqual(preview.messages.map(\.turn),[0,0,1,1,2,2])
        let text = preview.messages.map(\.text).joined(separator:"\n")
        for ok in ["First answer","Read guide today.","Next paragraph","Complete line","[…]"] { XCTAssertTrue(text.contains(ok),ok) }
        for hidden in ["example","private","HIDDEN","INTERNAL","Unfinished","password"] { XCTAssertFalse(text.contains(hidden),hidden) }
        XCTAssertTrue(preview.filtered && preview.truncated)
    }

    func testFirstCatalogScanIsScopedAndDoesNotRequireAnyTitles() {
        var index = MacGeminiCatalogIndex()
        XCTAssertFalse(index.hasCompletedScan)
        index.record([], at: 1)
        XCTAssertTrue(index.hasCompletedScan)
        XCTAssertEqual(index.revision(at: 1), 0)
        XCTAssertTrue(index.due(11))
        XCTAssertTrue(index.hasCompletedScan)
        index.clear()
        XCTAssertFalse(index.hasCompletedScan)
        index.record(nil, at: 12)
        XCTAssertTrue(index.hasCompletedScan)
        XCTAssertNil(index.choices(at: 12))
    }

    func testRevisionOnlyTracksOrderedTitleMetadataAndTransientReadGrace() throws {
        let f = try fixture()
        try f.add("A"); try f.add("B")
        var choices = try XCTUnwrap(f.desktop.entries(names:true)).map(\.choice)
        var index = MacGeminiCatalogIndex()
        index.record(choices,at:1)
        XCTAssertEqual(index.revision(at:1),1)
        let item = choices[0]
        choices[0] = .init(id:item.id,directory:item.directory,title:item.title,updatedAt:Date.distantFuture)
        index.record(choices,at:11)
        XCTAssertEqual(index.revision(at:11),1)
        choices.reverse()
        index.record(choices,at:21)
        XCTAssertEqual(index.revision(at:21),2)
        choices[1] = .init(id:item.id,directory:item.directory,title:"New title",updatedAt:nil)
        index.record(choices,at:31)
        XCTAssertEqual(index.revision(at:31),3)
        index.record(nil,at:41)
        XCTAssertEqual(index.revision(at:60.99),3)
        XCTAssertNil(index.choices(at:61))
        index.record(choices,at:62)
        XCTAssertEqual(index.revision(at:62),4)
        index.clear()
        XCTAssertEqual(index.revision(at:63),0)
        index.record([],at:64)
        XCTAssertNil(index.choices(at:64))
    }

    func testExplicitDesktopExitDominatesStaleTasksWithoutCrossClientChanges() {
        let busy = ToolState(state:"working",ageSeconds:2,needsInput:true,completionActive:true,running:2)
        let closed = busy.withPresence(false)
        XCTAssertEqual(closed.state,"offline")
        XCTAssertFalse(closed.needsInput || closed.completionActive)
        XCTAssertNil(closed.running)
        XCTAssertEqual(busy.withPresence(true),busy)
        XCTAssertEqual(busy.withPresence(nil),busy)
        XCTAssertEqual(ToolState(state:"offline",ageSeconds:3600).withPresence(true).state,"idle")
    }

    func testReceiptOnlyFirstNewExplicitStep() throws {
        let f = try fixture(), id = try f.add()
        let choice = try XCTUnwrap(f.desktop.entries(names:true)?.first?.choice)
        let old = try XCTUnwrap(f.desktop.load(choice, current:{true}))
        func confirm(_ text:String) -> Bool { f.desktop.confirmed(old, text:text, current:{true}) }
        XCTAssertFalse(confirm("Hello"))
        try f.append(id, 2, "Hello", user:false)
        try f.append(id, 3, "new", complete:false)
        XCTAssertFalse(confirm("new"))
        let handle = try FileHandle(forWritingTo:f.log(id))
        try handle.seekToEnd()
        try handle.write(contentsOf:Data([10]))
        try handle.close()
        try f.append(id, 4, "Hello")
        XCTAssertTrue(confirm("new"))
        XCTAssertFalse(confirm("Hello"))
        XCTAssertFalse(f.desktop.confirmed(old,text:"new",current:{false}))
        let fresh = try XCTUnwrap(f.desktop.load(choice,current:{true}))
        try f.append(id, 5, "match", extra:["truncated_fields":["content"]])
        XCTAssertFalse(f.desktop.confirmed(fresh,text:"match",current:{true}))
    }

    func testSendGuardAndLostReply() throws {
        let f = try fixture(), id = try f.add()
        let choice = try XCTUnwrap(f.desktop.entries(names:true)?.first?.choice)
        let target = try XCTUnwrap(f.desktop.load(choice,current:{true}))
        func poll(_ channel:MacGeminiReply, _ expected:String) {
            let deadline = Date().addingTimeInterval(6)
            while channel.reserve(nil,current:{true}) == "pending" && Date() < deadline { Thread.sleep(forTimeInterval:0.01) }
            XCTAssertEqual(channel.reserve("another",current:{true}), expected)
        }
        let shouldNotSend: MacGeminiReply.Submit = { _,_,_ in XCTFail("stale submission"); return .failed }
        XCTAssertEqual(MacGeminiReply(desktop:f.desktop,target:target,submit:nil).reserve("text",current:{true}),"readonly")
        XCTAssertEqual(MacGeminiReply(desktop:f.desktop,target:nil,submit:shouldNotSend).reserve("cli",current:{true}),"readonly")
        let cancelled = MacGeminiReply(desktop:f.desktop,target:target,submit:shouldNotSend)
        XCTAssertEqual(cancelled.reserve("test",current:{false}),"pending")
        poll(cancelled,"failed")
        let changed = MacGeminiReply(desktop:f.desktop,target:target,submit:shouldNotSend)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1")
        XCTAssertEqual(changed.reserve("text",current:{true}),"pending")
        poll(changed,"failed")
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=0")
        let reply = MacGeminiReply(desktop:f.desktop,target:target) { _, text, current in
            XCTAssertTrue(current())
            try? f.append(id, 2, text)
            return .unknown
        }
        XCTAssertEqual(reply.reserve("中英 Hello",current:{true}),"pending")
        poll(reply,"sent")
        let modified = MacGeminiReply(desktop:f.desktop,target:target,submit:shouldNotSend)
        XCTAssertEqual(modified.reserve("text",current:{true}),"pending")
        poll(modified,"failed")
        let fresh = try XCTUnwrap(f.desktop.load(choice,current:{true}))
        let unknown = MacGeminiReply(desktop:f.desktop,target:fresh) { _,_,_ in .unknown }
        XCTAssertEqual(unknown.reserve("test",current:{true}),"pending")
        poll(unknown,"unknown")
    }

    func testOpenAppWithoutRecentActivityStaysIdleWithoutGrantingHistory() throws {
        let f = try fixture(), id = try f.add()
        var open = true
        let now = Date().addingTimeInterval(3600)
        let monitor = MacGeminiActivity(desktop: f.desktop, started: now, appRunning: { open })
        XCTAssertEqual(monitor.capture(now: now).state, "idle")
        try f.sql("UPDATE conversations_fts SET archived=1 WHERE conversation_id='\(id)'")
        XCTAssertEqual(monitor.capture(now: now).state, "idle")
        XCTAssertEqual(f.desktop.entries(names: true)?.count, 0)
        try f.sql("DROP TABLE conversation_summaries")
        let unavailable = monitor.capture(now: now)
        XCTAssertEqual(unavailable.state, "idle")
        XCTAssertNil(unavailable.running)
        XCTAssertFalse(unavailable.completionActive)
        XCTAssertNil(f.desktop.entries(names: true))
        open = false
        XCTAssertEqual(monitor.capture(now: now).state, "offline")
    }

    @MainActor func testFocusUsesExactRootAndGrantedOrderWithoutLeakingToPublicStatus() throws {
        let f = try fixture(), id = try f.add("B",rank:1)
        try f.add("A",rank:3)
        try f.add("B",rank:2)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1 WHERE conversation_id='\(id)'")
        let now = Date(), activity = MacGeminiActivity(desktop:f.desktop, appRunning:{ true })
        let state = activity.capture(now:now)
        let focus = try XCTUnwrap(state.geminiFocus)
        XCTAssertEqual(focus.id,id)
        XCTAssertEqual(focus.title,"Demo")
        let browser = MacAntigravityBrowser(executable:nil, desktop:f.desktop, grouped:true,
                                           cached:try XCTUnwrap(f.desktop.entries(names:true)).map(\.choice), current:{ true })
        defer { browser.cancel() }
        browser.start()
        let menu = browser.appMenu(try XCTUnwrap(browser.catalog()))
        XCTAssertEqual(menu.count,3)
        let share = MacTab5Protocol.identifier()
        let value = try XCTUnwrap(focus.projection(now:now,menu:menu,share:share))
        XCTAssertEqual(menu[try XCTUnwrap(value["row"] as? Int)].id,id)
        XCTAssertEqual(value["grant"] as? String,String(share.prefix(16)))
        XCTAssertNil(focus.projection(now:now,menu:menu,share:nil)?["row"])
        XCTAssertNil(focus.projection(now:now,menu:menu + menu,share:share)?["row"])
        XCTAssertNil(focus.projection(now:now.addingTimeInterval(10),menu:menu,share:share))
        let publicStatus = String(decoding:try JSONEncoder().encode(state),as:UTF8.self)
        for privateValue in [id,"Demo",focus.key,focus.directory] { XCTAssertFalse(publicStatus.contains(privateValue)) }
        XCTAssertNil(MacESPStatus.project(["geminiFocus":value])["geminiFocus"])
        XCTAssertFalse(String(decoding:try MacTab5Protocol.json(value),as:UTF8.self).contains(id))
    }

    func testFocusClearsOnSwitchMultipleDisconnectAndMissingTitle() throws {
        let f = try fixture(), a = try f.add(), b = try f.add()
        var online = true
        let activity = MacGeminiActivity(desktop:f.desktop, appRunning:{ online })
        func sample() -> ToolState { activity.capture(now:Date()) }
        XCTAssertNil(sample().geminiFocus)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1 WHERE conversation_id='\(a)'")
        let first = try XCTUnwrap(sample().geminiFocus)
        XCTAssertEqual(sample().geminiFocus?.key,first.key)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1")
        XCTAssertEqual(sample().running,2)
        XCTAssertNil(sample().geminiFocus)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=(conversation_id='\(b)'), title='/private/chat.jsonl'")
        let second = try XCTUnwrap(sample().geminiFocus)
        XCTAssertEqual(second.id,b)
        XCTAssertNil(second.title)
        XCTAssertNotEqual(second.key,first.key)
        XCTAssertEqual(sample().state,"working")
        online = false
        XCTAssertNil(sample().geminiFocus)
        online = true
        XCTAssertNotEqual(sample().geminiFocus?.key,second.key)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=0")
        XCTAssertNil(sample().geminiFocus)
    }

    func testTargetedGeminiPollWhileGeneralScanIsBlocked() throws {
        let f = try fixture(), a = try f.add(), b = try f.add(rank: 5)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1 WHERE conversation_id='\(a)'")
        // Both fixture histories predate the sampler. Only A has a busy marker.
        let activity = MacGeminiActivity(desktop: f.desktop, appRunning: { true })
        let finished = expectation(description: "completion published")
        let general = DispatchSemaphore(value: 0), blocked = DispatchSemaphore(value: 0)
        defer { general.signal() }
        var scans = 0, probes = 0
        let start = ProcessInfo.processInfo.systemUptime
        let worker = MacGeminiSampler(capture: { now in
            scans += 1
            let result = activity.capture(now: now)
            if scans == 1 {
                XCTAssertEqual(result.geminiFocus?.id, a)
                do { try f.append(b, 2, "tool", user: false, extra: ["type":"GENERIC"]) } catch { XCTFail(String(describing: error)) }
            } else if scans == 2 {
                XCTAssertEqual(result.geminiFocus?.id, a)
                XCTAssertEqual(result.completionSequence, 0)
                do { try f.sql("UPDATE conversation_summaries SET not_fully_idle=0") } catch { XCTFail(String(describing: error)) }
            } else {
                XCTAssertEqual(scans, 3)
                XCTAssertEqual(probes, 3)
                XCTAssertEqual(result.completionSequence, 1)
                XCTAssertNil(result.geminiFocus)
                print("GEMINI_TARGETED scans=\(scans) probes=\(probes) elapsed=\(ProcessInfo.processInfo.systemUptime - start)")
            }
            return result
        }, changed: {
            probes += 1
            if probes == 2 { do { try f.append(a, 2, "answer", user: false) } catch { XCTFail(String(describing: error)) } }
            let changed = activity.focusChanged()
            XCTAssertEqual(changed, probes == 2)
            return changed
        })
        let sampler = MacActivitySampler(gemini: worker, scan: { _ in
            blocked.signal()
            _ = general.wait(timeout: .now() + 10)
            return MacActivityTotals()
        })
        _ = sampler.capture(now: Date())
        XCTAssertEqual(blocked.wait(timeout: .now() + 2), .success)
        worker.start { [weak sampler] in
            if sampler?.capture(now: Date()).gemini?.completionSequence == 1 { finished.fulfill() }
        }
        wait(for: [finished], timeout: 7)
        XCTAssertTrue(sampler.capture(now: Date()).gemini?.completionActive == true)
        XCTAssertEqual(worker.read(now: Date().addingTimeInterval(9))?.completionActive, false)
        XCTAssertNil(worker.read(now: Date().addingTimeInterval(31)))
    }

    func testQuietGeminiPollRetainsPeriodicIndexCheck() {
        let done = expectation(description: "quiet index rechecked")
        var scans = 0, probes = 0
        let start = ProcessInfo.processInfo.systemUptime
        let worker = MacGeminiSampler(capture: { now in
            scans += 1
            if scans == 1 {
                return ToolState(state: "working", ageSeconds: 0, running: 1,
                                 geminiFocus: .init(id: "test", directory: "fixture", key: "key", title: nil, sampled: now))
            }
            XCTAssertEqual(scans, 2)
            XCTAssertEqual(probes, 5)
            print("GEMINI_QUIET scans=\(scans) probes=\(probes) elapsed=\(ProcessInfo.processInfo.systemUptime - start)")
            done.fulfill()
            return ToolState(state: "idle", ageSeconds: 0)
        }, changed: { probes += 1; return false })
        worker.start {}
        for _ in 0..<10000 { _ = worker.read(now: Date()) }
        withExtendedLifetime(worker) { wait(for: [done], timeout: 8) }
    }

    func testGeminiTurnWithoutMarkerAndWithBusyIndex() throws {
        for marker in ["idle", "late", "busy"] {
            for delay in [2, 21, 700] {
                let f = try fixture(), a = try f.add(), b = try f.add(rank: 5)
                let start = Date()
                func at(_ second: Int) -> Date { start.addingTimeInterval(Double(second)) }
                let monitor = MacGeminiActivity(desktop: f.desktop, started: start, appRunning: { true })
                func tick(_ second: Int) -> ToolState { monitor.capture(now: at(second)) }
                func busy(_ value: Int) throws {
                    try f.sql("UPDATE conversation_summaries SET not_fully_idle=\(value) WHERE conversation_id='\(a)'")
                }
                XCTAssertNil(tick(0).running)
                if marker == "busy" { try busy(1) }
                try f.append(a, 2, "input", date: at(20))
                try f.append(b, 2, "tool", user: false, date: at(21), extra: ["type":"GENERIC"])
                XCTAssertEqual(tick(21).geminiFocus?.id, a)
                if marker == "late" { try busy(1) }
                XCTAssertEqual(tick(21).running, 1)
                if delay == 700 {
                    XCTAssertEqual(tick(719).running, marker == "idle" ? nil : 1)
                }
                try f.append(a, 3, "answer", user: false, date: at(21))
                if marker != "idle" {
                    XCTAssertEqual(tick(20 + delay).completionSequence, 0)
                    try busy(0)
                }
                let done = tick(21 + delay)
                XCTAssertNil(done.running)
                XCTAssertTrue(done.completionActive)
                XCTAssertEqual(done.completionSequence, 1)
                try f.append(a, 3, "repeat", user: false, date: at(21))
                try f.append(a, 2, "older", date: at(20))
                XCTAssertNil(tick(22 + delay).running)
                XCTAssertEqual(tick(50 + delay).completionSequence, 1)
            }
        }
    }

    func testGeminiBatchAndInvalidation() throws {
        let f = try fixture(), a = try f.add(), b = try f.add()
        let start = Date()
        var online = true
        let monitor = MacGeminiActivity(desktop: f.desktop, started: start, appRunning: { online })
        func at(_ s: Int) -> Date { start.addingTimeInterval(Double(s)) }
        func tick(_ s: Int) -> ToolState { monitor.capture(now: at(s)) }
        XCTAssertNil(tick(0).running)
        try f.append(a, 2, "input", date: at(20))
        try f.append(a, 3, "answer", user: false, date: at(21))
        try FileManager.default.setAttributes([.modificationDate: at(42)], ofItemAtPath: f.log(a).path)
        XCTAssertEqual(tick(42).completionSequence, 1)
        XCTAssertEqual(tick(43).completionSequence, 1)
        try f.append(a, 4, "new", date: at(50))
        try f.append(b, 2, "other", date: at(51))
        XCTAssertEqual(tick(52).running, 2)
        XCTAssertNil(tick(52).geminiFocus)
        try f.append(b, 3, "stop", user: false, status: "CANCELED", date: at(53))
        XCTAssertEqual(tick(54).geminiFocus?.id, a)
        online = false
        XCTAssertEqual(tick(55).state, "offline")
        online = true
        XCTAssertNil(tick(56).running)
        try f.append(a, 5, "late", user: false, date: at(54))
        XCTAssertEqual(tick(57).completionSequence, 1)
        try f.append(a, 6, "again", date: at(60))
        XCTAssertEqual(tick(61).running, 1)
        try f.sql("UPDATE conversation_summaries SET killed=1")
        XCTAssertNil(tick(62).geminiFocus)
        try f.sql("UPDATE conversation_summaries SET killed=0")
        XCTAssertNil(tick(63).running)
        try f.append(a, 7, "fresh", date: at(65))
        XCTAssertEqual(tick(66).geminiFocus?.id, a)
        try f.sql("UPDATE conversations_fts SET archived=1")
        XCTAssertNil(tick(67).running)
        try f.sql("UPDATE conversations_fts SET archived=0")
        XCTAssertNil(tick(68).running)
    }

    func testLongQuietTaskAndReconnection() throws {
        let f = try fixture(), id = try f.add()
        let start = Date()
        let activity = MacGeminiActivity(desktop: f.desktop, started: start, appRunning: { true })
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1")
        XCTAssertEqual(activity.capture(now:start).running,1)
        XCTAssertEqual(activity.capture(now:start.addingTimeInterval(2700)).running,1)
        let finished = start.addingTimeInterval(2701)
        try f.append(id,2,"finished",user:false,date:finished)
        try FileManager.default.setAttributes([.modificationDate:finished], ofItemAtPath:f.log(id).path)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=0")
        XCTAssertEqual(activity.capture(now:start.addingTimeInterval(2702)).completionSequence,1)
        let backup = f.index.appendingPathExtension("offline")
        try FileManager.default.moveItem(at:f.index,to:backup)
        let disconnected = activity.capture(now:start.addingTimeInterval(2703))
        XCTAssertEqual(disconnected.state,"idle")
        XCTAssertFalse(disconnected.completionActive)
        try FileManager.default.moveItem(at:backup,to:f.index)
        XCTAssertEqual(activity.capture(now:start.addingTimeInterval(2704)).completionSequence,1)
    }

    func testConcurrentActivityNoFalseCompletionOrHistoricalReplay() throws {
        let f = try fixture(), a = try f.add(), b = try f.add()
        let now = Date()
        let monitor = MacGeminiActivity(desktop:f.desktop, started:now)
        try f.sql("UPDATE conversation_summaries SET status='CASCADE_RUN_STATUS_RUNNING'")
        XCTAssertEqual(monitor.capture(now:now).running, 2)
        try f.append(a,2,"completed",user:false,date:now.addingTimeInterval(2))
        XCTAssertEqual(monitor.capture(now:now.addingTimeInterval(3)).completionSequence, 0)
        try f.sql("UPDATE conversation_summaries SET status='CASCADE_RUN_STATUS_IDLE' WHERE conversation_id='\(a)'")
        let one = monitor.capture(now:now.addingTimeInterval(4))
        XCTAssertEqual(one.running,1)
        XCTAssertEqual(one.state,"working")
        XCTAssertTrue(one.completionActive)
        XCTAssertEqual(one.completionSequence,1)
        let restart = MacGeminiActivity(desktop:f.desktop, started:now.addingTimeInterval(5))
        XCTAssertFalse(restart.capture(now:now.addingTimeInterval(6)).completionActive)
        try f.append(b,2,"stopped",user:false,status:"CANCELED",date:now.addingTimeInterval(5))
        try f.sql("UPDATE conversation_summaries SET status='CASCADE_RUN_STATUS_IDLE'")
        let idle = monitor.capture(now:now.addingTimeInterval(13))
        XCTAssertNil(idle.running)
        XCTAssertFalse(idle.completionActive)
        XCTAssertEqual(idle.completionSequence,1)
        try f.sql("UPDATE conversation_summaries SET not_fully_idle=1")
        XCTAssertEqual(monitor.capture(now:now.addingTimeInterval(300)).running,2)
        XCTAssertEqual(monitor.capture(now:now.addingTimeInterval(1000)).state,"offline")
    }
}
