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
          INSERT INTO conversation_summaries VALUES ('\(id)','CASCADE_RUN_STATUS_IDLE',0,0,'Demo',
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
        XCTAssertEqual(disconnected.state,"offline")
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
