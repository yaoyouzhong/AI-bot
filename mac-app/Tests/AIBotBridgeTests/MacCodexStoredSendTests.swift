import XCTest
import AppKit
import SQLite3
@testable import AIBotBridge

final class MacCodexStoredSendTests: XCTestCase {
    private final class Fixture {
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let task = UUID().uuidString.lowercased(), turn = UUID().uuidString.lowercased()
        let oldID = UUID().uuidString.lowercased(), nextID = UUID().uuidString.lowercased()
        let next = UUID().uuidString.lowercased(), request = UUID().uuidString.lowercased()
        let text = "fixture 中文🙂"
        var editor = "", binding = "editor", target = "main", label = "发送"
        var permitted = true, owns = true, attachments = false, here = true, busy = false
        var scope = "first", queue = false, serverQueue = false, immediate = true, delivered = false
        var queued = false, serverOnly = false, changedItem = false
        var writer = true, flags: [String] = []
        var connections = 0, launch: Int64 = 100
        var writes = 0, presses = 0, connection: Error = MacCodexDesktopIPC.NoListener()
        var onStage: (() -> Void)?
        var owner: MacCodexStoredSend.Owner? { owns ? .init(launch:launch,pid:1,scope:scope) : nil }
        var root: MacCodexStoredSend.Root {
            let message: [String:Any] = ["id":nextID,"type":"userMessage","content":[["type":"text","text":text]]]
            return .init(turn:delivered && !busy ? next:turn, ordinal:delivered && !busy ? 5:3, start:delivered && !busy ? 110 : 105,
                         status:busy ? "inProgress":"completed", end:busy ? nil:(delivered && !busy ? 110 : 108),
                         message:delivered && !busy ? nextID:oldID,
                         body:delivered ? String(decoding:try! MacTab5Protocol.json(message),as:UTF8.self):"")
        }
        lazy var adapter = MacCodexStoredSend(owner:{ [unowned self] in $0 == task ? owner:nil },
            hasWriter:{ [unowned self] _ in writer }, read:{ [unowned self] _,_ in root }, now:{110}, userItem:{ [unowned self] _,_,after in
                if changedItem || (delivered && !queued) { return (8,nextID,after == nil ? "" : root.body) }
                return (4,oldID,"")
            })
        func queueStatus(_ server: Bool) -> MacCodexQueueReceipt {
            if delivered && queued && serverOnly == server { return .init(known:["new"],matching:[["new"]]) }
            return .init(known:(server ? serverQueue : queue) ? ["busy"]:[],matching:[])
        }
        lazy var ipc = MacCodexDesktopIPC(connect:{ [unowned self] in connections += 1; throw connection },
            queueReceipt:{ [unowned self] _,_ in queueStatus(false) },
            serverQueueReceipt:{ [unowned self] _,_ in queueStatus(true) })
        lazy var codex = MacTab5Codex(store:.init(root:home,key:{Data(repeating:7,count:32)}),
            enabled:{true}, sendEnabled:{ [unowned self] in permitted }, desktop:ipc, call:{ [unowned self] method,_ in
                switch method {
                case "thread/list": return ["data":[["id":task,"cwd":"/fixture","name":"Synthetic","status":["type":"active","activeFlags":flags]]]]
                case "thread/read": return ["thread":["id":task]]
                case "thread/turns/list": return ["data":[["id":turn,"status":"completed"]]]
                case "thread/items/list": return ["data":[]]
                default: XCTFail("Unexpected RPC"); throw MacTab5Error.unavailable
                }
            })
        lazy var desktop = MacTab5Desktop(codex:codex,enabled:{true},backend:.init(
            open:{ _ in XCTFail("Unexpected navigation");return false }, read:{ [unowned self] _ in editor },
            write:{ _,_,_ in XCTFail("Unbound write"); return nil },
            navigation:{ [unowned self] in here && $0 == task },focusComposer:{ _ in true },
            target:{ [unowned self] _ in target },attachmentFree:{ [unowned self] _ in !attachments },
            identity:{ [unowned self] _ in binding },
            writeBoundTarget:{ [unowned self] id,_,token,previous,value in
                guard task == id, binding == token, previous == editor else { return nil }
                writes += 1; editor = value; onStage?(); return value
            },observeSend:{ [unowned self] id in
                here && task == id && target == "main" && MacTab5DesktopAX.sendLabel(label) ? binding : nil
            },sendBound:{ [unowned self] id,token,staged,append,current in
                guard id == task, binding == token, staged == editor, MacTab5DesktopAX.boundLabel(label,append:append), current() else { return .notReady }
                presses += 1; editor = ""; delivered = immediate
                return .unconfirmed
            }))
        init() {
            codex.storedSend = adapter
            codex.currentEditor = desktop
            codex.refresh()
        }
        deinit { try? FileManager.default.removeItem(at:home) }
        func active() {
            codex.taskAppend = { _,_,_,_ in XCTFail("Unexpected legacy append") }
            busy = true
            label = "引导"
        }
        func steer() -> MacTab5RPCResult { run("steer",["expectedTurn":turn]) }
        func run(_ op: String = "send", _ extra: [String:Any] = [:]) -> MacTab5RPCResult {
            var args: [String:Any] = ["op":op,"taskId":task,"requestId":request,"message":text]
            args.merge(extra) { _,v in v }
            return codex.handleDevice(args,device:"fixture")
        }
        var draft: [String:Any]? {
            _ = run("draft-load")
            return codex.snapshot(device:"fixture")?["draftView"] as? [String:Any]
        }
    }

    func testRestartedIdleSendFollowsOnlyNativeReceipt() {
        let f = Fixture()
        f.launch = 109; f.writer = false
        let started = ProcessInfo.processInfo.systemUptime
        let response = f.run()
        let elapsed = ProcessInfo.processInfo.systemUptime - started
        let attempts = f.connections
        XCTAssertEqual(response.body["turnId"] as? String, f.next)
        XCTAssertEqual(f.run("receipt").status, 202)
        XCTAssertEqual(f.run().status, 202)
        XCTAssertEqual(f.presses, 1)
        XCTAssertEqual(f.connections, attempts)
        XCTAssertEqual(f.draft?["text"] as? String, "")
        print("Synthetic restarted send status=\(response.status) elapsedMs=\(Int(elapsed*1000))")
    }

    func testRestartedProjectionAndPreflightRequireBoundSend() throws {
        let f = Fixture(); f.launch = 109; f.writer = false; f.label = "Send"
        XCTAssertEqual(f.codex.handle(["op":"read","taskId":f.task],device:"fixture").status,200)
        let control = try XCTUnwrap(f.codex.snapshot()?["control"] as? [String:Any])
        XCTAssertEqual(control["canSend"] as? Bool,true)
        XCTAssertEqual(control["canSteer"] as? Bool,false)
        XCTAssertNil(f.adapter.baseline(f.task,text:f.text))
        let faults: [(Fixture)->Void] = [
            { $0.label = "Queue" }, { $0.label = "引导" }, { $0.here = false },
            { $0.target = "question" }, { $0.owns = false }, { $0.queue = true },
            { $0.serverQueue = true }, { $0.busy = true }, { $0.launch = 107 },
            { $0.flags = ["waitingOnApproval"]; $0.codex.refresh() },
            { $0.flags = ["waitingOnUserInput"]; $0.codex.refresh() }
        ]
        for fault in faults {
            let g = Fixture(); g.launch = 109; g.writer = false; fault(g)
            XCTAssertGreaterThanOrEqual(g.run().status,400)
            XCTAssertEqual(g.writes,0); XCTAssertEqual(g.presses,0)
        }
        let active = Fixture(); active.active(); active.writer = false
        XCTAssertGreaterThanOrEqual(active.steer().status,400)
        XCTAssertEqual(active.writes,0)
    }

    func testRestartedStagingChangeAndLateReceiptNeverReplay() {
        for fault: (Fixture)->Void in [{ $0.binding = "other" }, { $0.scope = "other" },
                { $0.busy = true }, { $0.label = "Steer" }, { $0.serverQueue = true }] {
            let f = Fixture(); f.launch = 109; f.writer = false
            f.onStage = { [unowned f] in fault(f) }
            XCTAssertEqual(f.run().status,409)
            XCTAssertEqual(f.presses,0)
            XCTAssertEqual(f.draft?["text"] as? String,f.text)
        }
        let f = Fixture(); f.launch = 109; f.writer = false; f.immediate = false
        let start = ProcessInfo.processInfo.systemUptime
        XCTAssertEqual(f.run().status,504)
        let count = f.connections
        XCTAssertEqual(f.run().status,504)
        XCTAssertEqual(f.run("receipt").status,504)
        XCTAssertEqual(f.draft?["text"] as? String,f.text)
        f.delivered = true
        XCTAssertEqual(f.run("receipt").body["turnId"] as? String,f.next)
        XCTAssertEqual(f.run("receipt").status,202)
        XCTAssertEqual(f.presses,1); XCTAssertEqual(f.connections,count)
        print("Synthetic delayed receipt 504 -> 202 elapsedMs=\(Int((ProcessInfo.processInfo.systemUptime-start)*1000))")
    }

    func testDeviceReadSendReceiptAndDeduplication() throws {
        let f = Fixture()
        var page = f.run("read")
        XCTAssertEqual(page.status,429)
        for _ in 0..<100 where page.status == 429 {
            Thread.sleep(forTimeInterval:0.01)
            page = f.run("read")
        }
        XCTAssertEqual(page.status,200)
        let control = try XCTUnwrap(f.codex.snapshot()?["control"] as? [String:Any])
        XCTAssertEqual(control["canSend"] as? Bool,true)
        XCTAssertEqual(control["canInterrupt"] as? Bool,false)
        XCTAssertEqual(control["canSteer"] as? Bool,false)
        XCTAssertFalse(f.codex.canMutate)
        XCTAssertEqual(f.run().body["turnId"] as? String,f.next)
        XCTAssertEqual(f.run().status,202)
        XCTAssertEqual(f.run("receipt").status,202)
        XCTAssertEqual(f.presses,1)
        XCTAssertEqual(f.writes,1)
        XCTAssertEqual(f.draft?["text"] as? String,"")
    }

    func testAuthenticatedDeviceRequestAndDuplicateDoNotPressTwice() throws {
        try authenticatedRequest(append:false)
        try authenticatedRequest(append:true)
        try authenticatedRequest(append:false,restarted:true)
    }

    private func authenticatedRequest(append: Bool, restarted: Bool = false) throws {
        let f = Fixture()
        if restarted { f.launch = 109; f.writer = false }
        let pair = MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:Data(0..<32),confirmed:true)
        let service = MacTab5Service(port:8765,host:{nil},gallery:.init(directory:f.home),codex:f.codex,
            birthdays:.init(directory:f.home),agenda:.init(directory:f.home),load:{pair},save:{_ in})
        defer { service.stop() }
        f.codex.currentEditor = f.desktop
        if append { f.busy = true; f.label = "Steer" }
        func send(_ nonce:String, authorized:Bool = true) throws -> Int {
            let clear = try MacTab5Protocol.json(["kind":"codex","client":"codex","taskId":f.task,"op":append ? "steer":"send",
                "session":service.session,"issuedAt":Int64(Date().timeIntervalSince1970*1000),
                "requestId":f.request,"message":f.text,"expectedTurn":append ? f.turn:"","images":[String]()])
            let packet = try MacTab5Protocol.encrypt(clear,key:pair.key,challenge:nonce)
            let proof = MacTab5Protocol.proof(key:pair.key,
                message:"POST|/tab5/v1/rpc|\(pair.deviceId)|\(nonce)|\(MacTab5Protocol.sha256(packet))")
            let (status,data) = service.rpc(device:pair.deviceId,nonce:nonce,proof:authorized ? proof:"",packet:packet)
            guard status == 200 else { return status }
            let reply = try MacTab5Protocol.object(MacTab5Protocol.decrypt(data,key:pair.key,challenge:nonce))
            return try XCTUnwrap(reply["status"] as? Int)
        }
        let nonce = MacTab5Protocol.identifier()
        XCTAssertEqual(try send(MacTab5Protocol.identifier(),authorized:false),401)
        XCTAssertEqual(f.writes,0)
        XCTAssertEqual(try send(nonce),202)
        XCTAssertEqual(try send(nonce),409)
        XCTAssertEqual(try send(MacTab5Protocol.identifier()),202)
        XCTAssertEqual(f.presses,1)
    }

    func testDelayDoesNotReplayOrClearDraftEarly() {
        let f = Fixture()
        f.immediate = false
        XCTAssertEqual(f.run().status,504)
        XCTAssertEqual(f.run().status,504)
        XCTAssertEqual(f.run("send",["requestId":UUID().uuidString]).status,409)
        XCTAssertEqual(f.draft?["text"] as? String,f.text)
        f.delivered = true
        f.scope = "other"
        XCTAssertEqual(f.run("receipt").status,504)
        f.scope = "first"
        XCTAssertEqual(f.run("receipt").body["turnId"] as? String,f.next)
        XCTAssertEqual(f.draft?["text"] as? String,"")
        XCTAssertEqual(f.presses,1)
    }

    func testStoredSteerProjectsRunningAndConfirmsOnlyNewSameTurnItem() throws {
        let f = Fixture(); f.active()
        XCTAssertEqual(f.codex.handle(["op":"read","taskId":f.task],device:"fixture").status,200)
        let c = try XCTUnwrap(f.codex.snapshot()?["control"] as? [String:Any])
        XCTAssertEqual(c["turnId"] as? String,f.turn)
        XCTAssertEqual(c["running"] as? Bool,true)
        XCTAssertEqual(c["canSteer"] as? Bool,true)
        XCTAssertEqual(c["canSend"] as? Bool,false)
        XCTAssertEqual(c["canInterrupt"] as? Bool,false)
        XCTAssertEqual(f.steer().body["turnId"] as? String,f.turn)
        XCTAssertEqual(f.steer().status,202)
        XCTAssertEqual(f.run("receipt").status,202)
        XCTAssertEqual(f.presses,1)
        XCTAssertEqual(f.writes,1)
        XCTAssertEqual(f.draft?["text"] as? String,"")
    }

    func testStoredSteerQueueAndDelayedReceipt() {
        for server in [false,true] {
            let f = Fixture(); f.active(); f.queued = true; f.serverOnly = server
            f.label = server ? "Queue":"排队"
            f.immediate = !server
            if server {
                XCTAssertEqual(f.steer().status,504)
                XCTAssertEqual(f.steer().status,504)
                XCTAssertEqual(f.draft?["text"] as? String,f.text)
                f.delivered = true
            } else { XCTAssertEqual(f.steer().status,202) }
            XCTAssertEqual(f.run("receipt").status,202)
            XCTAssertEqual(f.presses,1)
            XCTAssertEqual(f.draft?["text"] as? String,"")
        }
    }

    func testStoredSteerRejectsRacesAndUnverifiedInputs() {
        let faults: [(Fixture)->Void] = [
            { $0.busy = false }, { $0.owns = false }, { $0.queue = true }, { $0.serverQueue = true },
            { $0.here = false }, { $0.editor = "draft" }, { $0.attachments = true }, { $0.target = "question" },
            { $0.connection = MacCodexDesktopError.timeout }, { $0.permitted = false }
        ]
        for fault in faults {
            let f = Fixture(); f.active(); fault(f)
            XCTAssertGreaterThanOrEqual(f.steer().status,400)
            XCTAssertEqual(f.writes,0); XCTAssertEqual(f.presses,0)
        }
        let f = Fixture(); f.active()
        XCTAssertEqual(f.run("steer",["expectedTurn":f.next]).status,409)
        XCTAssertEqual(f.run("steer",["expectedTurn":f.turn,"images":[f.oldID]]).status,409)
        XCTAssertEqual(f.writes,0)
        let races: [(Fixture)->Void] = [
            { $0.busy = false }, { $0.scope = "changed" }, { $0.changedItem = true },
            { $0.label = "Send" }, { $0.label = "发送" }, { $0.queue = true }, { $0.binding = "other" }
        ]
        for change in races {
            let item = Fixture(); item.active()
            item.onStage = { [unowned item] in change(item) }
            XCTAssertEqual(item.steer().status,409)
            XCTAssertEqual(item.presses,0)
        }
    }

    func testActiveRootReturnsBusyWithoutWritingOrLosingDraft() {
        let f = Fixture()
        f.busy = true
        XCTAssertEqual(f.run("draft-save").status, 200)
        let result = f.run()
        XCTAssertEqual(result.status, 409)
        XCTAssertEqual(result.body["error"] as? String, "task_busy_or_state_unknown")
        XCTAssertEqual(f.draft?["text"] as? String, f.text)
        XCTAssertEqual(f.run("receipt").status, 404)
        f.owns = false
        XCTAssertEqual(f.run().status, 503)
        XCTAssertEqual(f.writes, 0)
        XCTAssertEqual(f.presses, 0)
    }

    func testRejectBeforeWriteAndNeverFallbackAfterConnection() {
        let faults: [(Fixture)->Void] = [
            { $0.busy = true }, { $0.owns = false }, { $0.queue = true }, { $0.serverQueue = true },
            { $0.here = false }, { $0.editor = " " }, { $0.attachments = true }, { $0.target = "question" },
            { $0.permitted = false }, { $0.connection = MacCodexDesktopError.timeout },
            { $0.connection = MacCodexDesktopError.unavailable }, { $0.connection = MacCodexDesktopError.incompatible },
            { $0.connection = MacCodexDesktopError.rejected("desktop_owner_unavailable") }
        ]
        for fault in faults {
            let f = Fixture(); fault(f)
            XCTAssertGreaterThanOrEqual(f.run().status,400)
            XCTAssertEqual(f.writes,0); XCTAssertEqual(f.presses,0)
        }
        let f = Fixture()
        for args: [String:Any] in [["expectedTurn":f.turn],["images":["invalid"]],["images":"invalid"],
                                 ["op":"interrupt","expectedTurn":f.turn],["op":"steer","expectedTurn":f.turn]] {
            XCTAssertGreaterThanOrEqual(f.run("send",args).status,400)
        }
        XCTAssertEqual(f.writes,0)
    }

    func testRecheckAfterStaging() {
        let faults: [(Fixture)->Void] = [
            { $0.busy = true }, { $0.scope = "other" }, { $0.delivered = true }, { $0.permitted = false },
            { $0.queue = true }, { $0.binding = "other" }, { $0.attachments = true }, { $0.editor = "changed" },
            { $0.label = "Queue" }, { $0.label = "引导" }
        ]
        for fault in faults {
            let f = Fixture(); f.onStage = { [unowned f] in fault(f) }
            XCTAssertEqual(f.run().status,409)
            XCTAssertEqual(f.writes,1); XCTAssertEqual(f.presses,0)
            XCTAssertEqual(f.draft?["text"] as? String,f.text)
        }
    }

    func testNoCreditForUnrelatedTurnAliasedMessageOrMixedContent() throws {
        let f = Fixture()
        var adapter = f.adapter
        let before = try XCTUnwrap(adapter.baseline(f.task,text:f.text))
        let input: [String:Any] = ["type":"text","text":f.text]
        let original: [String:Any] = ["type":"userMessage","id":f.nextID,"content":[input]]
        for change: [String:Any] in [
            ["type":"agentMessage"], ["id":f.oldID], ["clientUserMessageId":f.oldID],
            ["content":[input,["type":"image"]]], ["content":[["type":"text","text":f.text,"truncated":true]]],
            ["content":[["type":"text","text":"different"]]]
        ] {
            let item = original.merging(change) { _,new in new }
            let body = String(decoding:try MacTab5Protocol.json(item),as:UTF8.self)
            adapter.read = { _,_ in .init(turn:f.next,ordinal:5,start:105,status:"completed",end:108,
                                         message:f.nextID,body:body) }
            XCTAssertNil(adapter.accepted(before))
        }
        f.delivered = true
        for (turn,ordinal,start) in [(f.turn,5,105),(f.next,3,105),(f.next,5,104),(f.next,5,111)] {
            adapter.read = { _,_ in .init(turn:turn,ordinal:Int64(ordinal),start:Int64(start),status:"inProgress",end:nil,
                                         message:f.nextID,body:f.root.body) }
            XCTAssertNil(adapter.accepted(before))
        }
    }

    func testStoredSteerSQLiteDoesNotReadOldBodyOrCreditUnrelatedActivity() throws {
        let f = Fixture(); f.active()
        try FileManager.default.createDirectory(at:f.home,withIntermediateDirectories:true)
        var db: OpaquePointer?
        XCTAssertEqual(sqlite3_open(f.home.appendingPathComponent("thread_history_1.sqlite").path,&db),SQLITE_OK)
        defer { sqlite3_close(db) }
        func sql(_ q:String) { XCTAssertEqual(sqlite3_exec(db,q,nil,nil,nil),SQLITE_OK) }
        sql("""
        CREATE TABLE thread_items(thread_id,turn_id,item_id,item_type,item_json,rollout_ordinal);
        INSERT INTO thread_items VALUES('\(f.task)','\(f.turn)','\(f.oldID)','userMessage','not selected',4);
        """)
        var adapter = f.adapter
        adapter.userItem = { [unowned f] in MacCodexStoredSend.latestUser($0,turn:$1,after:$2,home:f.home) }
        guard case .busy(let active) = adapter.preflight(f.task,text:f.text) else { return XCTFail() }
        let before = try XCTUnwrap(adapter.appendBaseline(active))
        XCTAssertEqual(adapter.userItem(f.task,f.turn,4)?.body,"")
        f.delivered = true
        sql("""
        INSERT INTO thread_items VALUES('\(f.task)','\(f.next)','\(f.nextID)','userMessage','\(f.root.body)',5);
        INSERT INTO thread_items VALUES('\(f.task)','\(f.turn)','\(f.nextID)','agentMessage','\(f.root.body)',6);
        """)
        XCTAssertNil(adapter.accepted(before))
        sql("INSERT INTO thread_items VALUES('\(f.task)','\(f.turn)','\(f.nextID)','userMessage','\(f.root.body)',7)")
        XCTAssertEqual(adapter.accepted(before),f.turn)
        sql("UPDATE thread_items SET item_json='{}' WHERE rollout_ordinal=7")
        XCTAssertNil(adapter.accepted(before,queued:{true}))
    }

    func testOnlyMissingOrRefusedSocketAllowsAlternateRoute() throws {
        let home = URL(fileURLWithPath:"/private/tmp").appendingPathComponent(UUID().uuidString)
        let dir = home.appendingPathComponent("ipc"), path = dir.appendingPathComponent("ipc.sock")
        try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        defer { try? FileManager.default.removeItem(at:home) }
        func check(_ eligible: Bool) {
            XCTAssertThrowsError(try MacCodexDesktopIPC.Socket(home:home)) {
                XCTAssertEqual($0 is MacCodexDesktopIPC.NoListener,eligible)
            }
        }
        check(true)
        let listener = try MacClaudeLocalSocket.listen(at:path)
        check(false) // Connected peer is not the Codex desktop.
        close(listener)
        check(true)
        XCTAssertEqual(chmod(path.path,0o644),0)
        check(false)
    }

    func testIsolatedSQLiteAndWriterLock() throws {
        let f = Fixture()
        let locks = f.home.appendingPathComponent("thread-writer-locks")
        try FileManager.default.createDirectory(at:locks,withIntermediateDirectories:true)
        let fd = open(locks.appendingPathComponent(f.task+".lock").path,O_CREAT|O_RDWR,0o600)
        XCTAssertGreaterThanOrEqual(fd,0)
        defer { close(fd) }
        XCTAssertFalse(MacCodexLocalMetadata.hasWriter(task:f.task,home:f.home))
        XCTAssertEqual(flock(fd,LOCK_EX|LOCK_NB),0)
        XCTAssertTrue(MacCodexLocalMetadata.hasWriter(task:f.task,home:f.home))
        var db: OpaquePointer?
        XCTAssertEqual(sqlite3_open(f.home.appendingPathComponent("thread_history_1.sqlite").path,&db),SQLITE_OK)
        defer { sqlite3_close(db) }
        func sql(_ q:String) { XCTAssertEqual(sqlite3_exec(db,q,nil,nil,nil),SQLITE_OK) }
        sql("""
        CREATE TABLE thread_turns(thread_id,turn_id,root_turn_id,rollout_ordinal,started_at,status,completed_at,first_user_item_id);
        CREATE TABLE thread_items(thread_id,turn_id,item_id,item_type,item_json);
        INSERT INTO thread_turns VALUES('\(f.task)','\(f.turn)','\(f.turn)',3,105,'completed',108,'\(f.oldID)');
        INSERT INTO thread_items VALUES('\(f.task)','\(f.turn)','\(f.oldID)','userMessage','not selected');
        """)
        var adapter = f.adapter
        adapter.read = { [unowned f] in MacCodexStoredSend.root($0,after:$1,home:f.home) }
        let before = try XCTUnwrap(adapter.baseline(f.task,text:f.text))
        XCTAssertEqual(adapter.read(f.task,nil)?.body,"")
        XCTAssertNil(adapter.accepted(before))
        f.delivered = true
        sql("""
        INSERT INTO thread_turns VALUES('\(f.task)','\(f.next)','\(f.next)',5,105,'inProgress',NULL,'\(f.nextID)');
        INSERT INTO thread_items VALUES('\(f.task)','\(f.next)','\(f.nextID)','userMessage','\(f.root.body)');
        """)
        XCTAssertEqual(adapter.accepted(before),f.next)
        sql("UPDATE thread_items SET item_json='\(f.root.body.replacingOccurrences(of:f.text,with:"other"))' WHERE item_id='\(f.nextID)'")
        XCTAssertNil(adapter.accepted(before))
        let later = UUID().uuidString.lowercased()
        sql("""
        INSERT INTO thread_turns VALUES('\(f.task)','\(later)','\(later)',7,110,'completed',110,'\(f.nextID)');
        INSERT INTO thread_items VALUES('\(f.task)','\(later)','\(f.nextID)','userMessage','\(f.root.body)');
        """)
        XCTAssertNil(adapter.accepted(before), "A later matching root cannot replace an unrelated first successor")
    }

    @MainActor func testCurrentChatOptInInBothLanguages() throws {
        _ = NSApplication.shared
        let f = Fixture(), suite = "AI-bot-test-" + UUID().uuidString
        let prefs = try XCTUnwrap(UserDefaults(suiteName:suite))
        let original = UiText.language
        defer { UiText.apply(original); prefs.removePersistentDomain(forName:suite) }
        let computer = MacTab5Computer(defaults:prefs, backend:.init(read:{ [:] },perform:{ _,_,_ in false }))
        let voice = MacTab5Voice(enabled:{false},backend:.init(start:{_,_ in},feed:{_ in},finish:{},cancel:{}))
        let service = MacTab5Service(port:8765,host:{ nil },gallery:.init(directory:f.home),computer:computer,
            codex:f.codex,voice:voice,birthdays:.init(directory:f.home),agenda:.init(directory:f.home),load:{ nil },save:{ _ in })
        defer { service.stop() }
        f.codex.currentEditor = f.desktop
        func all(_ v:NSView) -> [NSView] { [v] + v.subviews.flatMap(all) }
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            prefs.set(true,forKey:MacTab5Desktop.enabledKey)
            prefs.set(false,forKey:MacTab5Codex.sendKey)
            let controller = MacTab5FeaturesWindow(service:service,focusSection:.codex,accessibilityTrusted:{true},
                permissionSummary:{"Fixture"},preferences:prefs,watch:false)
            let view = try XCTUnwrap(controller.window?.contentView)
            let button = try XCTUnwrap(all(view).compactMap { $0 as? NSButton }.first { $0.title == UiText.get("features.send_enable") })
            button.performClick(nil)
            XCTAssertTrue(prefs.bool(forKey:MacTab5Codex.sendKey))
            XCTAssertFalse(f.codex.canMutate)
            XCTAssertEqual(f.presses,0)
            if let dir = ProcessInfo.processInfo.environment["AIBOT_STORED_PREVIEW"] {
                try MacTab5UIValidation.render(view,to:URL(fileURLWithPath:dir).appendingPathComponent("current-"+language+".png"))
            }
            controller.close()
        }
    }
}
