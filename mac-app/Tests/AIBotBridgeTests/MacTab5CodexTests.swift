import Darwin
import SQLite3
import XCTest
@testable import AIBotBridge

final class MacTab5CodexTests: XCTestCase {
    func testProjectPickerGroupsVerifiedWorktreesAndDistinguishesOtherNames() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let original = root.appendingPathComponent("Work/AI-bot")
        let worktree = root.appendingPathComponent("worktrees/example/AI-bot")
        let unrelated = root.appendingPathComponent("Personal/AI-bot")
        let git = original.appendingPathComponent(".git")
        let slot = git.appendingPathComponent("worktrees/example")
        for folder in [slot, worktree, unrelated] { try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true) }
        try Data("gitdir: \(slot.path)\n".utf8).write(to: worktree.appendingPathComponent(".git"))
        try Data("../..\n".utf8).write(to: slot.appendingPathComponent("commondir"))
        try Data("\(worktree.appendingPathComponent(".git").path)\n".utf8).write(to: slot.appendingPathComponent("gitdir"))
        let urls = [original, worktree, unrelated]
        let ids = urls.map { _ in UUID().uuidString.lowercased() }
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, _ in
            ["data": zip(ids, urls).map { ["id": $0.0, "cwd": $0.1.path, "name": "Test"] }]
        })
        codex.refresh()
        let snap = try XCTUnwrap(codex.snapshot())
        let tasks = try XCTUnwrap(snap["tasks"] as? [[String: Any]])
        let mapped = Dictionary(uniqueKeysWithValues: tasks.map { ($0["id"] as! String, $0["projectId"] as! String) })
        XCTAssertEqual(mapped[ids[0]], mapped[ids[1]])
        let existingID = String(MacTab5Protocol.sha256(Data(original.resolvingSymlinksInPath().path.utf8)).prefix(16))
        XCTAssertEqual(mapped[ids[0]], existingID)
        XCTAssertNotEqual(mapped[ids[0]], mapped[ids[2]])
        let projects = try XCTUnwrap(snap["projects"] as? [[String: Any]])
        XCTAssertEqual(Set(projects.compactMap { $0["name"] as? String }), ["Work/AI-bot", "Personal/AI-bot"])
        XCTAssertTrue(tasks.allSatisfy { $0["_folderParent"] == nil })
        XCTAssertNil((snap["overviewTask"] as? [String: Any])?["_folderParent"])
        // A forged or broken worktree reference must not merge directories.
        try Data("/unrelated/.git\n".utf8).write(to: slot.appendingPathComponent("gitdir"))
        XCTAssertNotEqual(MacCodexProjectIdentity.resolve(original.path).key,
                          MacCodexProjectIdentity.resolve(worktree.path).key)
    }
    func testTransientEmptyCatalogRetainsBothProvidersIndependently() throws {
        for provider in ["Codex", "Claude"] {
            var now = 0.0, empty = false, enabled = true, failed = false
            let task = UUID().uuidString.lowercased()
            let workspace = MacTab5Codex(store: try store(), enabled: { enabled }, clock: { now },
                call: { _, _ in
                    if failed { throw MacTab5CodexFailure.timeout }
                    return ["data": empty ? [] : [["id": task, "cwd": "/fixture", "name": "test"]]]
                }, provider: provider)
            func count() -> Int { (workspace.snapshot()?["tasks"] as? [[String: Any]])?.count ?? 0 }
            workspace.refresh(); XCTAssertEqual(count(), 1)
            empty = true; now = 1; workspace.refresh()
            XCTAssertEqual(count(), 1); XCTAssertEqual(workspace.taskCatalog().count, 1)
            now = 7; workspace.refresh(); XCTAssertEqual(count(), 1)
            empty = false; workspace.refresh(); XCTAssertEqual(count(), 1)
            empty = true; now = 10; workspace.refresh(); XCTAssertEqual(count(), 1)
            now = 18; workspace.refresh(); XCTAssertEqual(count(), 0)
            empty = false; workspace.refresh(); XCTAssertEqual(count(), 1)
            empty = true; now = 20; workspace.refresh()
            failed = true; now = 25; workspace.refresh()
            failed = false; now = 30; workspace.refresh(); XCTAssertEqual(count(), 1)
            now = 38; workspace.refresh(); XCTAssertEqual(count(), 0)
            empty = false; workspace.refresh(); XCTAssertEqual(count(), 1)
            enabled = false; workspace.refresh(); XCTAssertNil(workspace.snapshot())
        }
    }
    func testRecencyOrderAndDeviceTimestampDoNotPromoteRecordOnlyUpdates() throws {
        let ids = (0..<4).map { _ in UUID().uuidString.lowercased() }
        // Desktop order is 1,2,3,4; record updates would produce 1,4,2,3.
        let entries: [[String: Any]] = [
            ["id": ids[0], "cwd": "/fixture", "name": "one", "updatedAt": 400, "recencyAt": 400],
            ["id": ids[3], "cwd": "/fixture", "name": "four", "updatedAt": 350, "recencyAt": 100],
            ["id": ids[1], "cwd": "/fixture", "name": "two", "updatedAt": 300, "recencyAt": 300],
            ["id": ids[2], "cwd": "/fixture", "name": "three", "updatedAt": 200, "recencyAt": 200]]
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, params in
            XCTAssertEqual(params["sortKey"] as? String, "recency_at")
            if params["cursor"] == nil { return ["data": Array(entries.prefix(2)), "nextCursor": "older"] }
            return ["data": Array(entries.dropFirst(2))]
        })
        codex.refresh()
        let tasks = try XCTUnwrap(codex.snapshot()?["tasks"] as? [[String: Any]])
        XCTAssertEqual(tasks.compactMap { $0["id"] as? String }, ids)
        XCTAssertEqual(tasks.compactMap { $0["updatedAt"] as? Int64 }, [400, 300, 200, 100])
        // Existing firmware re-sorts by this wire value, independent of array order.
        XCTAssertEqual(tasks.sorted { ($0["updatedAt"] as! Int64) > ($1["updatedAt"] as! Int64) }.compactMap { $0["id"] as? String }, ids)
    }
    func testRejectedRecencySortFallsBackOnceWithoutLosingActivityTime() throws {
        let task = UUID().uuidString.lowercased(); var keys: [String] = []
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, params in
            let key = params["sortKey"] as? String ?? ""; keys.append(key)
            if key == "recency_at" { throw MacTab5CodexFailure.rejected }
            return ["data": [["id": task, "cwd": "/fixture", "name": "old server", "updatedAt": 900, "recencyAt": 100]]]
        })
        codex.refresh(); codex.refresh()
        XCTAssertEqual(keys, ["recency_at", "updated_at", "updated_at"])
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.first?["updatedAt"] as? Int64, 100)
    }
    func testInvalidRecencyFallsBackAndTimeoutPreservesOrderWithoutRetry() throws {
        let ids = (0..<5).map { _ in UUID().uuidString.lowercased() }
        let invalid: [Any] = [true, -1, Int64(253_402_300_800), NSNull(), 0]
        var timeout = false, attempts = 0
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, _ in
            attempts += 1; if timeout { throw MacTab5CodexFailure.timeout }
            return ["data": ids.enumerated().map { index, id in
                ["id": id, "cwd": "/fixture", "name": "entry \(index)", "updatedAt": 100 - index, "recencyAt": invalid[index]] as [String: Any]
            }]
        })
        codex.refresh()
        let before = try XCTUnwrap(codex.snapshot()?["tasks"] as? [[String: Any]])
        XCTAssertEqual(before.compactMap { $0["updatedAt"] as? Int64 }, [100, 99, 98, 97, 0])
        timeout = true; codex.refresh(); XCTAssertEqual(attempts, 2)
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.compactMap { $0["id"] as? String }, ids)
    }
    func testUnnamedChatsUseDesktopPreviewAndRetainItDuringMetadataFailure() throws {
        let unnamed = UUID().uuidString.lowercased(), named = UUID().uuidString.lowercased(), other = UUID().uuidString.lowercased()
        var explicit = "", names: [String: String]? = [unnamed: "[OpenClaw conversation info]", named: "must not override", other: "must not export"]
        var lookups = 0
        let codex = MacTab5Codex(store: try store(), enabled: { true }, catalogNames: { requested in
            lookups += 1; XCTAssertEqual(requested, [unnamed]); return names
        }, call: { _, _ in
            ["data": [["id": unnamed, "cwd": "/fixture", "name": explicit, "updatedAt": 2],
                      ["id": named, "cwd": "/fixture", "name": "explicit name", "updatedAt": 1]]]
        })
        func title() -> String? { (codex.snapshot()?["tasks"] as? [[String: Any]])?.first?["title"] as? String }
        codex.refresh(); XCTAssertEqual(title(), "[OpenClaw conversation info]")
        let tasks = try XCTUnwrap(codex.snapshot()?["tasks"] as? [[String: Any]])
        XCTAssertEqual(tasks.last?["title"] as? String, "explicit name")
        XCTAssertEqual(tasks.count, 2)
        names = nil; codex.refresh(); XCTAssertEqual(title(), "[OpenClaw conversation info]")
        explicit = "renamed chat"; codex.refresh(); XCTAssertEqual(title(), explicit); XCTAssertEqual(lookups, 2)
        explicit = "  "; names = [:]; codex.refresh(); XCTAssertEqual(title(), "Codex 会话")
    }
    func testCatalogMergesPagesNewestFirstAndDisambiguatesDuplicateDisplayNames() throws {
        let ids = (0..<5).map { _ in UUID().uuidString.lowercased() }
        let entries: [[String: Any]] = [
            ["id": ids[0], "cwd": "/fixture", "name": "same title", "updatedAt": Int64(100)],
            ["id": ids[1], "cwd": "/fixture", "name": "same title", "updatedAt": Int64(500)],
            ["id": ids[2], "cwd": "/fixture", "name": "unique", "updatedAt": Int64(300)],
            ["id": ids[3], "cwd": "/fixture", "name": "same title", "updatedAt": true],
            ["id": ids[4], "cwd": "/fixture", "name": "equal time", "updatedAt": Int64(300)]]
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { method, params in
            XCTAssertEqual(method, "thread/list")
            if params["cursor"] == nil { return ["data": Array(entries.prefix(2)), "nextCursor": "older"] }
            return ["data": Array(entries.dropFirst(2))]
        })
        codex.refresh()
        let tasks = try XCTUnwrap(codex.snapshot()?["tasks"] as? [[String: Any]])
        XCTAssertEqual(tasks.compactMap { $0["id"] as? String }, [ids[1], ids[2], ids[4], ids[0], ids[3]])
        XCTAssertEqual(tasks[1]["title"] as? String, "unique")
        XCTAssertEqual(tasks[4]["title"] as? String, "时间未知 · same title")
        XCTAssertNotEqual(tasks[0]["title"] as? String, tasks[3]["title"] as? String)
        XCTAssertTrue((tasks[0]["title"] as? String)?.hasSuffix(" · same title") == true)
        XCTAssertEqual(tasks[0]["updatedAt"] as? Int64, 500)
        XCTAssertEqual(tasks[4]["updatedAt"] as? Int64, 0)
    }
    private final class API {
        let task = UUID().uuidString.lowercased(), turn = UUID().uuidString.lowercased()
        var calls: [(String, [String: Any])] = [], failSend = false, running = false
        var runtimeOverride: String?
        var text = "已完成公开回复"
        func call(_ method: String, _ params: [String: Any]) throws -> [String: Any] {
            calls.append((method, params))
            if method == "thread/list" { return ["data": [["id": task, "cwd": "/private/projects/sample", "name": "测试会话", "updatedAt": 42, "status": ["type": "idle"]]]] }
            if method == "thread/read" { return ["thread": ["id": task, "status": ["type": runtimeOverride ?? (running ? "active" : "idle")], "turns": [["id": turn, "status": running ? "inProgress" : "completed", "items": [["type": "agentMessage", "text": text], ["type": "reasoning", "text": "PRIVATE_THINKING"], ["type": "commandExecution", "aggregatedOutput": "PRIVATE_TOOL"]]]]]] }
            if method == "thread/turns/list" || method == "thread/items/list" {
                return MacTab5CodexTests.historyPage(method, params, turns: [["id": turn,
                    "status": running ? "inProgress" : "completed", "items": [
                        ["type": "agentMessage", "text": text], ["type": "reasoning", "text": "PRIVATE_THINKING"],
                        ["type": "commandExecution", "aggregatedOutput": "PRIVATE_TOOL"]]]])
            }
            if method == "turn/start" || method == "turn/steer" { if failSend { throw MacTab5CodexFailure.timeout }; return ["turn": ["id": turn]] }
            return [:]
        }
    }
    // Mirror the public directory/item-page contract, including turn binding.
    private static func historyPage(_ method: String, _ params: [String: Any], turns: [[String: Any]]) -> [String: Any] {
        if method == "thread/turns/list" {
            XCTAssertEqual(params["limit"] as? Int, 32)
            XCTAssertEqual(params["itemsView"] as? String, "notLoaded")
            XCTAssertEqual(params["sortDirection"] as? String, "desc")
            return ["data": turns.map { ["id": $0["id"]!, "status": $0["status"]!] }, "nextCursor": NSNull()]
        }
        XCTAssertEqual(method, "thread/items/list")
        XCTAssertEqual(params["limit"] as? Int, 16)
        XCTAssertEqual(params["sortDirection"] as? String, "asc")
        let selected = turns.first { $0["id"] as? String == params["turnId"] as? String }
        XCTAssertNotNil(selected)
        let items = selected?["items"] as? [[String: Any]] ?? []
        return ["data": items.map { ["turnId": params["turnId"]!, "item": $0] }, "nextCursor": NSNull()]
    }
    private func store() throws -> MacTab5PrivateStore {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        addTeardownBlock { try? FileManager.default.removeItem(at: root) }
        return MacTab5PrivateStore(root: root, key: { Data(repeating: 7, count: 32) })
    }
    func testOptInAndPublicRepliesOnly() throws {
        let api = API(); var enabled = false
        let codex = MacTab5Codex(store: try store(), enabled: { enabled }, sendEnabled: { false }, call: api.call)
        codex.refresh(); XCTAssertTrue(api.calls.isEmpty); XCTAssertNil(codex.snapshot())
        enabled = true; codex.refresh()
        let page = codex.handle(["taskId": api.task, "op": "read"], device: "device")
        XCTAssertEqual(page.status, 200); XCTAssertEqual(page.body["text"] as? String, api.text)
        XCTAssertFalse(String(decoding: try MacTab5Protocol.json(codex.snapshot()!), as: UTF8.self).contains("/private/"))
        XCTAssertEqual(codex.handle(["taskId": api.task, "op": "send", "message": "hello", "requestId": UUID().uuidString], device: "device").status, 403)
    }
    func testDesktopCreatedTasksAreRequestedAlongsideInteractiveHistory() throws {
        let desktop = UUID().uuidString.lowercased(), existing = UUID().uuidString.lowercased()
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
            XCTAssertEqual(method, "thread/list")
            let sources = params["sourceKinds"] as? [String] ?? []
            XCTAssertEqual(Set(sources), Set(["cli", "vscode", "appServer"]))
            XCTAssertEqual(params["modelProviders"] as? [String], [])
            XCTAssertEqual(params["archived"] as? Bool, false)
            var entries: [[String: Any]] = [["id": existing, "cwd": "/synthetic/AI-bot", "name": "Existing task", "updatedAt": 1]]
            if sources.contains("appServer") {
                entries.insert(["id": desktop, "cwd": "/synthetic/acceptance", "name": "Desktop acceptance", "updatedAt": 2], at: 0)
            }
            return ["data": entries]
        })
        codex.refresh()
        let projection = try XCTUnwrap(codex.snapshot())
        let tasks = try XCTUnwrap(projection["tasks"] as? [[String: Any]])
        XCTAssertEqual(Set(tasks.compactMap { $0["id"] as? String }), Set([desktop, existing]))
        XCTAssertEqual((projection["projects"] as? [Any])?.count, 2)
    }
    func testEmptyTurnRendersStatusWithoutInventingReplyOrReadReceipt() throws {
        let api = API()
        let older = UUID().uuidString.lowercased()
        for (state, status, placeholder, hasStoredHistory) in [
            ("interrupted", "已中断", "任务已停止，本轮尚无公开文字。", false),
            ("completed", "已完成", "本轮尚无公开文字。", false),
            ("failed", "失败", "本轮尚无公开文字。", false),
            ("inProgress", "运行中", "Codex 正在处理，等待新的动态…", false),
            ("inProgress", "运行中", "Codex 正在处理，等待新的动态…", true)
        ] {
            var publicText = state == "completed" ? "  \n\t" : ""
            let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
                if method == "thread/read" {
                    return ["thread": ["id": api.task, "status": ["type": state == "inProgress" ? "active" : "idle"],
                                       "turns": [["id": api.turn, "status": state, "items": [
                                        ["type": "agentMessage", "text": publicText],
                                        ["type": "reasoning", "text": "PRIVATE_THINKING"]]]]]]
                }
                return try api.call(method, params)
            }, storedHistory: { _ in
                guard hasStoredHistory else { return nil }
                return [["id": older, "status": "completed", "items": [["type": "agentMessage", "text": "上一轮公开回复"]]]]
            })
            codex.refresh()
            let result = codex.handle(["taskId": api.task, "op": "read"], device: "device")
            XCTAssertEqual(result.status, 200)
            // TAB5's inline reply takes receipt/text directly from this body.
            XCTAssertEqual(result.body["receipt"] as? String, status)
            XCTAssertEqual(result.body["text"] as? String, placeholder)
            let view = try XCTUnwrap(result.body["replyView"] as? [String: Any])
            XCTAssertEqual(view["turnId"] as? String, api.turn)
            XCTAssertEqual(view["hasText"] as? Bool, false)
            XCTAssertEqual(view["readReceipt"] as? String, "")
            XCTAssertEqual(view["pageCount"] as? Int, 1)
            let snapshot = try XCTUnwrap(codex.snapshot())
            XCTAssertEqual((snapshot["responses"] as? [String: String])?[api.task], placeholder)
            XCTAssertEqual((snapshot["receipts"] as? [String: String])?[api.task], status)
            XCTAssertNil((snapshot["repliesReady"] as? [String: String])?[api.task])
            XCTAssertNil((snapshot["repliesUnread"] as? [String: String])?[api.task])
            publicText = "稍后保存的公开回复"
            let updated = codex.handle(["taskId": api.task, "op": "read"], device: "device")
            XCTAssertEqual(updated.body["text"] as? String, publicText)
            XCTAssertEqual((updated.body["replyView"] as? [String: Any])?["hasText"] as? Bool, true)
        }
    }
    func testExactlyOnceReceiptSurvivesRestartAndRejectsChangedPayload() throws {
        let api = API(), storage = try store()
        let codex = MacTab5Codex(store: storage, enabled: { true }, sendEnabled: { true }, call: api.call); codex.refresh()
        var request: [String: Any] = ["op": "send", "taskId": api.task, "requestId": UUID().uuidString, "message": "hello"]
        XCTAssertEqual(codex.handle(request, device: "device").status, 202)
        let restarted = MacTab5Codex(store: storage, enabled: { true }, sendEnabled: { true }, call: api.call); restarted.refresh()
        XCTAssertEqual(restarted.handle(request, device: "device").status, 202)
        request["message"] = "changed"; XCTAssertEqual(restarted.handle(request, device: "device").status, 409)
        XCTAssertEqual(api.calls.filter { $0.0 == "turn/start" }.count, 1)
        let sent = api.calls.first { $0.0 == "turn/start" }!.1
        XCTAssertNil(sent["model"]); XCTAssertNil(sent["approvalPolicy"]); XCTAssertNil(sent["sandboxPolicy"])
    }
    func testCatalogCursorAndEightRowProjectPagesExposeOlderTasks() throws {
        let entries: [[String: Any]] = (0..<30).map { index in
            ["id": UUID().uuidString.lowercased(), "cwd": index < 18 ? "/synthetic/workspace" : "/synthetic/Work",
             "name": "History \(index)", "updatedAt": 100 - index, "status": ["type": "idle"]]
        }
        var failSecondPage = false, cursors: [String] = []
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
            XCTAssertEqual(method, "thread/list")
            let cursor = params["cursor"] as? String ?? ""; cursors.append(cursor)
            if cursor.isEmpty { return ["data": Array(entries.prefix(15)), "nextCursor": "second"] }
            XCTAssertEqual(cursor, "second")
            if failSecondPage { throw MacTab5CodexFailure.timeout }
            // A boundary duplicate must not consume another visible row.
            return ["data": Array(entries.dropFirst(14)), "nextCursor": NSNull()]
        })
        codex.refresh()
        XCTAssertEqual(cursors, ["", "second"])
        let snapshot = try XCTUnwrap(codex.snapshot())
        let tasks = try XCTUnwrap(snapshot["tasks"] as? [[String: Any]])
        let projects = try XCTUnwrap(snapshot["projects"] as? [[String: Any]])
        var visible = Set<String>()
        for project in projects {
            let id = try XCTUnwrap(project["id"] as? String); XCTAssertEqual(id.count, 16)
            let rows = tasks.filter { $0["projectId"] as? String == id }
            XCTAssertLessThanOrEqual(rows.count, 8)
            visible.formUnion(rows.prefix(8).compactMap { $0["id"] as? String })
        }
        XCTAssertEqual(visible, Set(entries.compactMap { $0["id"] as? String }))
        XCTAssertEqual(Set(projects.compactMap { $0["name"] as? String }),
                       Set(["1/3 · workspace", "2/3 · workspace", "3/3 · workspace", "1/2 · Work", "2/2 · Work"]))
        failSecondPage = true; codex.refresh()
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.count, 30)
        XCTAssertTrue(codex.snapshot()?["control"] is NSNull)
    }
    func testProjectPickerLimitRetainsViewedAndWorkingTasks() throws {
        let api = API(), working = UUID().uuidString.lowercased()
        let entries: [[String: Any]] = (0..<40).map { index -> [String: Any] in
            let status: [String: Any] = index == 39 ? ["type": "active", "activeFlags": [String]()] : ["type": "idle"]
            return ["id": index == 39 ? working : index == 38 ? api.task : UUID().uuidString.lowercased(),
             "cwd": "/synthetic/project\(index)", "name": "Task \(index)", "updatedAt": 100 - index,
             "status": status]
        }
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
            method == "thread/list" ? ["data": entries] : try api.call(method, params)
        })
        codex.refresh(); XCTAssertEqual(codex.handle(["op": "read", "taskId": api.task], device: "fixture").status, 200)
        let snapshot = try XCTUnwrap(codex.snapshot())
        XCTAssertEqual((snapshot["projects"] as? [Any])?.count, 24)
        let tasks = try XCTUnwrap(snapshot["tasks"] as? [[String: Any]])
        XCTAssertTrue(tasks.contains { $0["id"] as? String == working })
        XCTAssertTrue(tasks.contains { $0["id"] as? String == api.task })
    }
    func testTimeoutNeverResendsAndDraftRemains() throws {
        let api = API(); api.failSend = true
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, call: api.call); codex.refresh()
        let id = UUID().uuidString, request: [String: Any] = ["op": "send", "taskId": api.task, "requestId": id, "message": "保留草稿"]
        XCTAssertEqual(codex.handle(request, device: "device").status, 504); XCTAssertEqual(codex.handle(request, device: "device").status, 504)
        XCTAssertEqual(api.calls.filter { $0.0 == "turn/start" }.count, 1)
        XCTAssertEqual(codex.handle(["op": "draft-load", "taskId": api.task, "requestId": UUID().uuidString], device: "device").status, 200)
        let draft = codex.snapshot()!["draftView"] as! [String: Any]; XCTAssertEqual(draft["text"] as? String, "保留草稿"); XCTAssertEqual(draft["pendingRequest"] as? String, id.lowercased())
    }
    func testEvictedSessionDraftRemainsDeviceBoundAndPendingDeliveryCannotBeErased() throws {
        for provider in ["Codex", "Claude"] {
            let api = API(); api.failSend = true
            var now = 0.0, evicted = false
            let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, clock: { now }, call: { method, params in
                if method == "thread/list", evicted { return ["data": [["id": UUID().uuidString, "cwd": "/other", "name": "other"]]] }
                return try api.call(method, params)
            }, provider: provider)
            codex.refresh()
            let id = UUID().uuidString
            let send: [String: Any] = ["op":"send", "taskId":api.task, "requestId":id, "message":"fixture draft"]
            XCTAssertEqual(codex.handle(send, device:"A").status, 504)
            evicted = true; now = 1; codex.refresh()
            let empty: [String: Any] = ["op":"draft-save", "taskId":api.task, "requestId":UUID().uuidString, "message":""]
            XCTAssertEqual(codex.handle(empty, device:"A").status, 409)
            XCTAssertEqual(codex.handle(empty, device:"B").status, 200)
            let load: [String: Any] = ["op":"draft-load", "taskId":api.task, "requestId":UUID().uuidString]
            XCTAssertEqual(codex.handle(load, device:"B").status, 200)
            XCTAssertEqual((codex.snapshot(device:"B")?["draftView"] as? [String:Any])?["text"] as? String, "")
            XCTAssertEqual(codex.handle(load, device:"A").status, 200)
            let draft = try XCTUnwrap(codex.snapshot(device:"A")?["draftView"] as? [String:Any])
            XCTAssertEqual(draft["text"] as? String, "fixture draft")
            XCTAssertEqual(draft["pendingRequest"] as? String, id.lowercased())
            XCTAssertEqual(codex.handle(["op":"read", "taskId":api.task], device:"A").status, 404)
            XCTAssertEqual(codex.handle(["op":"send", "taskId":api.task, "requestId":UUID().uuidString, "message":"no send"], device:"A").status, 404)
            XCTAssertEqual(api.calls.filter { $0.0 == "turn/start" }.count, 1)
        }
    }
    func testEvictedUpgradeDraftAndAttachmentSurviveRestartWithoutAccess() throws {
        for provider in ["Codex", "Claude"] {
            let api = API(), storage = try store()
            let otherTask = UUID().uuidString.lowercased()
            var evicted = false
            func call(_ method: String, _ params: [String: Any]) throws -> [String: Any] {
                if method == "thread/list", evicted {
                    return ["data": [["id": otherTask, "cwd": "/other", "name": "other"]]]
                }
                return try api.call(method, params)
            }
            let first = MacTab5Codex(store: storage, enabled: { true }, sendEnabled: { true }, call: call, provider: provider)
            first.refresh()
            let image = UUID().uuidString.lowercased()
            let png = try XCTUnwrap(Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8S0AAAAASUVORK5CYII="))
            XCTAssertEqual(first.photos.upload(["taskId": api.task, "requestId": image], bytes: png, device: "A").status, 200)
            evicted = true
            first.refresh()
            XCTAssertFalse(first.contains(api.task))
            let save: [String: Any] = ["op": "draft-save", "taskId": api.task, "requestId": UUID().uuidString,
                                       "message": "升级前保存的草稿", "images": [image], "preserveDraft": true]
            XCTAssertEqual(first.handle(save, device: "A").status, 200)
            let restarted = MacTab5Codex(store: storage, enabled: { true }, sendEnabled: { true }, call: call, provider: provider)
            restarted.refresh()
            XCTAssertFalse(restarted.contains(api.task))
            XCTAssertEqual(restarted.handle(["op": "draft-load", "taskId": api.task, "requestId": UUID().uuidString], device: "A").status, 200)
            let draft = try XCTUnwrap(restarted.snapshot(device: "A")?["draftView"] as? [String: Any])
            XCTAssertEqual(draft["text"] as? String, "升级前保存的草稿")
            XCTAssertEqual(draft["images"] as? [String], [image])
            XCTAssertEqual(try restarted.photos.inputs([image], device: "A", task: api.task).first?["url"] as? String,
                           "data:image/png;base64," + png.base64EncodedString())
            XCTAssertThrowsError(try restarted.photos.inputs([image], device: "B", task: api.task))
            XCTAssertEqual(restarted.handle(["op": "read", "taskId": api.task], device: "A").status, 404)
            XCTAssertEqual(restarted.handle(["op": "send", "taskId": api.task, "requestId": UUID().uuidString, "message": "不得发送"], device: "A").status, 404)
            XCTAssertFalse(api.calls.contains { ["thread/resume", "turn/start", "turn/steer", "turn/interrupt"].contains($0.0) })
        }
    }
    func testPreserveDraftRejectedReceiptIsFinal() throws {
        let api = API()
        let codex = MacTab5Codex(store:try store(),enabled:{true},sendEnabled:{true},call:{ method, params in
            if method == "turn/start" { api.calls.append((method,params)); throw MacCodexDesktopError.rejected("desktop_draft_present") }
            return try api.call(method,params)
        })
        codex.refresh()
        let id = UUID().uuidString
        XCTAssertEqual(codex.handle(["op":"send","taskId":api.task,"requestId":id,"message":"原草稿"],device:"A").status,409)
        let result = codex.handle(["op":"receipt","taskId":api.task,"requestId":id,"preserveDraft":true],device:"A")
        XCTAssertEqual(result.status,409)
        XCTAssertEqual(result.body["deliveryFinal"] as? Bool,true)
        XCTAssertEqual(codex.handle(["op":"draft-load","taskId":api.task,"requestId":UUID().uuidString],device:"A").status,200)
        XCTAssertEqual((codex.snapshot(device:"A")?["draftView"] as? [String:Any])?["text"] as? String,"原草稿")
        XCTAssertEqual(api.calls.filter{$0.0 == "turn/start"}.count,1)
    }
    func testPreserveDraftUnknownThenResolvedForBothProviders() throws {
        for provider in ["Codex","Claude"] {
            for cancelled in [false,true] {
                let api = API(); api.failSend = true
                let codex = MacTab5Codex(store:try store(),enabled:{true},sendEnabled:{true},call:api.call,provider:provider)
                var resolved = false
                codex.deliveryReceipt = { _,_,_,_ in resolved && !cancelled ? api.turn:nil }
                codex.deliveryCancelled = { _,_ in resolved && cancelled }
                codex.refresh()
                let id = UUID().uuidString
                let request: [String:Any] = ["op":"receipt","taskId":api.task,"requestId":id,"preserveDraft":true]
                XCTAssertEqual(codex.handle(["op":"send","taskId":api.task,"requestId":id,"message":"保留"],device:"A").status,504)
                XCTAssertEqual(codex.handle(request,device:"A").status,504)
                resolved = true
                let result = codex.handle(request,device:"A")
                XCTAssertEqual(result.status,cancelled ? 409:202)
                if cancelled { XCTAssertEqual(result.body["deliveryFinal"] as? Bool,true) }
                XCTAssertEqual(codex.handle(["op":"draft-load","taskId":api.task,"requestId":UUID().uuidString],device:"A").status,200)
                XCTAssertEqual((codex.snapshot(device:"A")?["draftView"] as? [String:Any])?["text"] as? String,"保留")
                XCTAssertEqual(api.calls.filter{$0.0 == "turn/start"}.count,1)
            }
        }
    }
    func testUpgradeReceiptPreservesTextAttachmentsAndPeerDrafts() throws {
        for provider in ["Codex", "Claude"] {
            let api = API()
            api.failSend = true
            let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, call: api.call, provider: provider)
            let requestID = UUID().uuidString.lowercased()
            var delivered = false
            codex.deliveryReceipt = { task, request, operation, _ in
                delivered && task == api.task && request == requestID && operation == "send" ? api.turn : nil
            }
            codex.refresh()
            let image = UUID().uuidString.lowercased(), peerImage = UUID().uuidString.lowercased()
            let png = try XCTUnwrap(Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8S0AAAAASUVORK5CYII="))
            for (device, id) in [("A", image), ("B", peerImage)] {
                XCTAssertEqual(codex.photos.upload(["taskId": api.task, "requestId": id], bytes: png, device: device).status, 200)
            }
            XCTAssertEqual(codex.handle(["op": "draft-save", "taskId": api.task, "requestId": UUID().uuidString,
                                         "message": "另一设备草稿", "images": [peerImage]], device: "B").status, 200)
            XCTAssertEqual(codex.handle(["op": "send", "taskId": api.task, "requestId": requestID,
                                         "message": "升级前草稿", "images": [image]], device: "A").status, 504)
            func assertDraft(device: String, text: String, image: String, pending: String) throws {
                XCTAssertEqual(codex.handle(["op": "draft-load", "taskId": api.task, "requestId": UUID().uuidString], device: device).status, 200)
                let draft = try XCTUnwrap(codex.snapshot(device: device)?["draftView"] as? [String: Any])
                XCTAssertEqual(draft["text"] as? String, text)
                XCTAssertEqual(draft["images"] as? [String], [image])
                XCTAssertEqual(draft["pendingRequest"] as? String, pending)
                let inputs = try codex.photos.inputs([image], device: device, task: api.task)
                XCTAssertEqual(inputs.first?["url"] as? String, "data:image/png;base64," + png.base64EncodedString())
            }
            let receipt: [String: Any] = ["op": "receipt", "taskId": api.task, "requestId": requestID, "preserveDraft": true]
            let actionsBeforeReceipt = api.calls.filter { ["thread/resume", "turn/start", "turn/steer", "turn/interrupt"].contains($0.0) }.map { $0.0 }
            XCTAssertEqual(actionsBeforeReceipt.filter { $0 == "turn/start" }.count, 1)
            let unknown = codex.handle(receipt, device: "A")
            XCTAssertEqual(unknown.status, 504)
            XCTAssertEqual(unknown.body["error"] as? String, "delivery_unknown")
            XCTAssertEqual(codex.handle(receipt, device: "B").status, 404)
            try assertDraft(device: "A", text: "升级前草稿", image: image, pending: requestID)
            try assertDraft(device: "B", text: "另一设备草稿", image: peerImage, pending: "")
            delivered = true
            for _ in 0..<2 {
                let confirmed = codex.handle(receipt, device: "A")
                XCTAssertEqual(confirmed.status, 202)
                XCTAssertEqual(confirmed.body["turnId"] as? String, api.turn)
                try assertDraft(device: "A", text: "升级前草稿", image: image, pending: "")
            }
            try assertDraft(device: "B", text: "另一设备草稿", image: peerImage, pending: "")
            XCTAssertEqual(api.calls.filter { ["thread/resume", "turn/start", "turn/steer", "turn/interrupt"].contains($0.0) }.map { $0.0 }, actionsBeforeReceipt)
        }
    }
    func testPreserveDraftConflictWithTextAndImages() throws {
        let api = API(), storage = try store()
        let codex = MacTab5Codex(store:storage,enabled:{true},sendEnabled:{true},call:api.call)
        codex.refresh()
        let image = UUID().uuidString.lowercased(), other = UUID().uuidString.lowercased()
        let png = try XCTUnwrap(Data(base64Encoded:"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8S0AAAAASUVORK5CYII="))
        for id in [image,other] {
            XCTAssertEqual(codex.photos.upload(["taskId":api.task,"requestId":id],bytes:png,device:"A").status,200)
        }
        func save(_ text: String,_ images:[String], preserve:Bool) -> MacTab5RPCResult {
            codex.handle(["op":"draft-save","taskId":api.task,"requestId":UUID().uuidString,"message":text,"images":images,"preserveDraft":preserve],device:"A")
        }
        XCTAssertEqual(save("原稿",[image],preserve:false).status,200)
        let before = try XCTUnwrap(storage.read("journal"))
        XCTAssertEqual(save("原稿",[image],preserve:true).status,200)
        for (text,images) in [("不同",[image]),("原稿",[other])] {
            let result = save(text,images,preserve:true)
            XCTAssertEqual(result.status,409); XCTAssertEqual(result.body["error"] as? String,"draft_changed")
        }
        XCTAssertEqual(try storage.read("journal"),before)
        XCTAssertTrue(api.calls.allSatisfy{$0.0 != "turn/start"})
    }
    func testPreserveEmptyDraftOnlyChecksWithoutWriting() throws {
        let api = API(), storage = try store(); api.failSend = true
        let codex = MacTab5Codex(store:storage,enabled:{true},sendEnabled:{true},call:api.call)
        codex.refresh()
        func save(_ text:String, preserve:Bool) -> MacTab5RPCResult {
            codex.handle(["op":"draft-save","taskId":api.task,"requestId":UUID().uuidString,"message":text,"preserveDraft":preserve],device:"A")
        }
        let original = try storage.read("journal")
        XCTAssertEqual(save("",preserve:true).status,200)
        XCTAssertEqual(try storage.read("journal"),original)
        XCTAssertEqual(save("原稿",preserve:false).status,200)
        let saved = try storage.read("journal")
        XCTAssertEqual(save("",preserve:true).status,409)
        XCTAssertEqual(try storage.read("journal"),saved)
        XCTAssertEqual(codex.handle(["op":"send","taskId":api.task,"requestId":UUID().uuidString,"message":"未知"],device:"A").status,504)
        // Force a genuinely empty saved draft while keeping its unknown delivery.
        XCTAssertEqual(save("",preserve:false).status,200)
        let pending = try storage.read("journal")
        XCTAssertEqual(save("",preserve:true).status,409)
        XCTAssertEqual(try storage.read("journal"),pending)
    }
    func testActiveTurnBindingAndReadReceiptCannotCrossDevice() throws {
        let api = API(); let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, call: api.call); codex.refresh()
        let page = codex.handle(["op": "read", "taskId": api.task], device: "A")
        let receipt = (page.body["replyView"] as! [String: Any])["readReceipt"] as! String
        let ack: [String: Any] = ["op": "read-ack", "taskId": api.task, "turnId": api.turn, "requestId": receipt]
        XCTAssertEqual(codex.handle(ack, device: "B").status, 409); XCTAssertEqual(codex.handle(ack, device: "A").status, 200)
        api.running = true
        XCTAssertEqual(codex.handle(ack, device: "A").status, 409)
        XCTAssertEqual(codex.handle(["op": "send", "taskId": api.task, "message": "hello", "requestId": UUID().uuidString], device: "A").status, 409)
        XCTAssertEqual(codex.handle(["op": "steer", "taskId": api.task, "message": "hello", "expectedTurn": UUID().uuidString, "requestId": UUID().uuidString], device: "A").status, 409)
    }
    func testEncryptedStorageAndUnicodePaging() throws {
        let storage = try store(); try storage.write("draft-A", Data("机密草稿".utf8))
        XCTAssertEqual(try storage.read("draft-A"), Data("机密草稿".utf8)); XCTAssertNil(try storage.read("draft-B"))
        let text = String(repeating: "中文🙂e\u{301}", count: 1500), pages = MacTab5Codex.pages(text)
        XCTAssertGreaterThan(pages.count, 1); XCTAssertEqual(pages.joined(), text); XCTAssertTrue(pages.allSatisfy { $0.utf8.count <= 3500 })
    }
    func testCachedCatalogRemainsVisibleButStaleActionsCannotSend() throws {
        let api = API(); var now: TimeInterval = 0
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, clock: { now }, call: api.call); codex.refresh()
        XCTAssertTrue(codex.contains(api.task)); now = 31
        XCTAssertFalse(codex.contains(api.task)); XCTAssertFalse((codex.snapshot()?["tasks"] as? [[String: Any]] ?? []).isEmpty)
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.first?["companionState"] as? String, "unknown")
        let request: [String: Any] = ["op": "send", "taskId": api.task, "requestId": UUID().uuidString, "message": "do not send while stale"]
        XCTAssertEqual(codex.handle(request, device: "A").status, 503); XCTAssertFalse(api.calls.contains { $0.0 == "turn/start" })
        codex.refresh(); XCTAssertEqual(codex.handle(request, device: "A").status, 202)
    }
    func testAppServerStatesMatchExistingDeviceVocabulary() {
        XCTAssertEqual(MacTab5Codex.waitingKind(["activeFlags": ["waitingOnUserInput"]]), "answer")
        XCTAssertEqual(MacTab5Codex.waitingKind(["activeFlags": ["waitingOnApproval"]]), "confirm")
        XCTAssertEqual(MacTab5Codex.waitingKind(["activeFlags": ["waitingOnApproval", "waitingOnUserInput"]]), "input")
        XCTAssertEqual(MacTab5Codex.companionPriority(["companionState": "waiting"]), 3)
        XCTAssertEqual(MacTab5Codex.companionPriority(["companionState": "unknown", "outcome": "failed"]), 0)
        XCTAssertEqual(MacTab5Codex.taskState(["type": "active", "activeFlags": [String]()]), "working")
        for flag in ["waitingOnApproval", "waitingOnUserInput"] {
            XCTAssertEqual(MacTab5Codex.taskState(["type": "active", "activeFlags": [flag]]), "waiting")
        }
        XCTAssertEqual(MacTab5Codex.taskState(["type": "idle"]), "idle")
        for state in ["notLoaded", "systemError", "futureStatus", "active"] {
            XCTAssertEqual(MacTab5Codex.taskState(["type": state]), "unknown")
        }
        XCTAssertEqual(MacTab5Codex.taskState(["type": "active", "activeFlags": ["futureFlag"]]), "unknown")
    }
    func testHomeKeepsWorkingTaskAndReaderAcrossBoundedTransportSnapshots() throws {
        let api = API(), working = UUID().uuidString.lowercased()
        let entries: [[String: Any]] = (0..<20).map { index -> [String: Any] in
            let id = index == 19 ? working : index == 18 ? api.task : UUID().uuidString.lowercased()
            let status: [String: Any] = index == 19 ? ["type": "active", "activeFlags": [String]()] : ["type": "idle"]
            return ["id": id, "cwd": "/synthetic/project\(index)", "name": "Synthetic \(index)", "updatedAt": Int64(100 - index), "status": status]
        }
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
            if method == "thread/list" { return ["data": entries] }
            return try api.call(method, params)
        })
        codex.refresh()
        XCTAssertEqual(codex.handle(["op": "read", "taskId": api.task], device: "fixture").status, 200)
        for limit in [2, 8, 16] {
            let snapshot = try XCTUnwrap(codex.snapshot(taskLimit: limit)), tasks = try XCTUnwrap(snapshot["tasks"] as? [[String: Any]])
            XCTAssertEqual(tasks.count, limit)
            XCTAssertTrue(tasks.contains { $0["id"] as? String == working })
            XCTAssertTrue(tasks.contains { $0["id"] as? String == api.task })
            XCTAssertEqual((snapshot["overviewTask"] as? [String: Any])?["id"] as? String, working)
            XCTAssertEqual((snapshot["overviewTask"] as? [String: Any])?["state"] as? String, "working")
        }
        let single = try XCTUnwrap(codex.snapshot(taskLimit: 1))
        XCTAssertEqual((single["overviewTask"] as? [String: Any])?["id"] as? String, api.task)
        XCTAssertEqual((single["tasks"] as? [[String: Any]])?.count, 1)
    }
    func testConnectionFailureRetainsPublicDataAndSuppressesControlsAndPrivateDetails() throws {
        let api = API(); var failed = false
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { false }, call: { method, params in
            if failed { throw MacTab5CodexFailure.proxyUnavailable }
            return try api.call(method, params)
        })
        codex.refresh(); _ = codex.handle(["op": "read", "taskId": api.task], device: "fixture")
        failed = true; codex.refresh()
        XCTAssertEqual((codex.snapshot()?["responses"] as? [String: String])?[api.task], api.text)
        XCTAssertTrue(codex.snapshot()?["control"] is NSNull)
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.first?["companionState"] as? String, "unknown")
        XCTAssertTrue(codex.summary.contains("初始化前退出"))
        let privateError = NSError(domain: "PRIVATE_TOKEN", code: 1, userInfo: [NSLocalizedDescriptionKey: "PRIVATE_PROMPT /private/path"])
        let summary = MacTab5Codex.connectionFailure(privateError)
        XCTAssertFalse(summary.contains("PRIVATE")); XCTAssertFalse(summary.contains("/private/"))
        failed = false; codex.refresh(); XCTAssertTrue(codex.summary.contains("已连接"))
    }
    func testReadOnlyConnectionProjectsRepliesButCannotResumeSendOrClaimRuntime() throws {
        let api = API(); api.running = true
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, canMutate: { false }, call: api.call)
        codex.refresh(); XCTAssertTrue(codex.summary.contains("只读已连接"))
        XCTAssertEqual((codex.snapshot()?["tasks"] as? [[String: Any]])?.first?["state"] as? String, "unknown")
        let reply = codex.handle(["op": "read", "taskId": api.task], device: "fixture")
        XCTAssertEqual(reply.status, 200); XCTAssertEqual(reply.body["text"] as? String, api.text)
        XCTAssertEqual((reply.body["replyView"] as? [String: Any])?["state"] as? String, "stored")
        XCTAssertEqual((reply.body["replyView"] as? [String: Any])?["readReceipt"] as? String, "")
        let control = try XCTUnwrap(codex.snapshot()?["control"] as? [String: Any])
        for flag in ["running", "canSend", "canSteer", "canInterrupt"] { XCTAssertEqual(control[flag] as? Bool, false) }
        for op in ["send", "steer", "interrupt"] {
            let response = codex.handle(["op": op, "taskId": api.task, "requestId": UUID().uuidString, "message": "fixture", "expectedTurn": api.turn], device: "fixture")
            XCTAssertEqual(response.status, 403); XCTAssertEqual(response.body["error"] as? String, "codex_read_only_connection")
        }
        XCTAssertTrue(api.calls.allSatisfy { ["thread/list", "thread/read", "thread/turns/list", "thread/items/list"].contains($0.0) })
        XCTAssertEqual(codex.handle(["op": "draft-save", "taskId": api.task, "requestId": UUID().uuidString, "message": "本机草稿"], device: "fixture").status, 200)
        XCTAssertEqual(codex.handle(["op": "draft-load", "taskId": api.task, "requestId": UUID().uuidString], device: "fixture").status, 200)
        XCTAssertEqual((codex.snapshot()?["draftView"] as? [String: Any])?["text"] as? String, "本机草稿")
    }
    func testSavedProjectsPreferLocalThenDesktopThenMigratedLegacy() throws {
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: home.appendingPathComponent("sqlite"), withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: home) }
        let ids = (0..<10).map { _ in UUID().uuidString.lowercased() }
        let cwd = "/synthetic/directory"
        func database(_ path: String, _ sql: String) throws {
            var db: OpaquePointer?
            XCTAssertEqual(sqlite3_open(home.appendingPathComponent(path).path, &db), SQLITE_OK)
            defer { sqlite3_close(db) }
            XCTAssertEqual(sqlite3_exec(db, sql, nil, nil, nil), SQLITE_OK)
        }
        try database("state_5.sqlite", """
            CREATE TABLE threads(id TEXT, archived INTEGER, updated_at INTEGER, project_id TEXT);
            CREATE TABLE projects(id TEXT, name TEXT, position INTEGER);
            CREATE TABLE project_roots(project_id TEXT, path TEXT, position INTEGER);
            INSERT INTO projects VALUES ('\(ids[6])','Local project',0), ('\(ids[7])','Desktop project',1),
                ('\(ids[8])','Migrated project',2), ('\(ids[9])','Directory project',3);
            INSERT INTO project_roots VALUES ('\(ids[6])','/synthetic/local',0), ('\(ids[7])','/synthetic/desktop',0),
                ('\(ids[8])','/synthetic/migrated',0), ('\(ids[9])','\(cwd)',0);
            INSERT INTO threads VALUES ('\(ids[0])',0,2,'\(ids[6])'), ('\(ids[1])',0,2,'\(ids[4])'),
                ('\(ids[4])',1,3,'\(ids[6])');
            """)
        try database("sqlite/codex.db", """
            CREATE TABLE local_thread_catalog(thread_id TEXT, host_id TEXT, missing_candidate INTEGER,
                source_updated_at INTEGER, project_id TEXT);
            INSERT INTO local_thread_catalog VALUES ('\(ids[0])','local',0,2,'\(ids[7])'),
                ('\(ids[1])','local',0,2,'\(ids[7])'), ('\(ids[5])','remote',0,2,'\(ids[7])');
            """)
        let legacy = Dictionary(uniqueKeysWithValues: ids.prefix(4).map {
            ($0, ["projectKind": "local", "projectId": ids[5]])
        })
        try JSONSerialization.data(withJSONObject: [
            "thread-project-assignments": legacy,
            "projectless-thread-ids": [ids[3]],
            "app-server-project-id-by-legacy-project-id-by-host": ["local:" + home.standardizedFileURL.path: [ids[5]: ids[8]]]
        ]).write(to: home.appendingPathComponent(".codex-global-state.json"))
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, _ in
            ["data": ids.prefix(6).map { ["id": $0, "cwd": cwd, "name": $0] }]
        }, savedProjects: { MacCodexLocalMetadata.projects(home: home) })
        codex.refresh()
        let rows = Dictionary(uniqueKeysWithValues: codex.taskCatalog().compactMap { row -> (String, String)? in
            guard let id = row["id"] as? String, let folder = row["folder"] as? String else { return nil }
            return (id, folder)
        })
        XCTAssertEqual(rows, [ids[0]: "Local project", ids[1]: "Desktop project",
                              ids[2]: "Migrated project", ids[3]: "Directory project"])
    }

    func testProjectPickerExcludesInheritedValidationAndKeepsExplicitAssignments() throws {
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: home) }
        let main = home.appendingPathComponent("Projects/AI-bot")
        let isolated = home.appendingPathComponent("Validation/AI-bot")
        let removed = home.appendingPathComponent("Removed/AI-bot")
        let worktree = home.appendingPathComponent("worktrees/example/AI-bot")
        let external = home.appendingPathComponent("External")
        let nested = main.appendingPathComponent("Validation/AI-bot")
        for directory in [main.appendingPathComponent(".git"), isolated.appendingPathComponent(".git"),
                          nested.appendingPathComponent(".git"), worktree, external, home.appendingPathComponent("sqlite")] {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        }
        let ids = (0..<12).map { _ in UUID().uuidString.lowercased() }
        let project = ids[10], legacy = ids[11]
        let paths = [main, worktree, isolated, removed, isolated, external, isolated, external, main, nested]
        let titles = ["正常项目", "Codex 工作树", "独立验证", "已删除验证", "索引分配",
                      "桌面分配", "取消分配", "普通外部会话", "归档会话", "嵌套验证副本"]
        func database(_ path: String, _ sql: String) throws {
            var db: OpaquePointer?
            XCTAssertEqual(sqlite3_open(home.appendingPathComponent(path).path, &db), SQLITE_OK)
            defer { sqlite3_close(db) }
            XCTAssertEqual(sqlite3_exec(db, sql, nil, nil, nil), SQLITE_OK)
        }
        let stateRows = [0, 1, 2, 3, 4, 5, 6, 8, 9].map {
            "INSERT INTO threads VALUES ('\(ids[$0])',\($0 == 8 ? 1 : 0),2,'\(project)');"
        }.joined(separator: "\n")
        let mainPath = main.path.replacingOccurrences(of: "'", with: "''")
        try database("state_5.sqlite", """
            CREATE TABLE threads(id TEXT, archived INTEGER, updated_at INTEGER, project_id TEXT);
            CREATE TABLE projects(id TEXT, name TEXT, position INTEGER);
            CREATE TABLE project_roots(project_id TEXT, path TEXT, position INTEGER);
            INSERT INTO projects VALUES ('\(project)','AI-bot',0);
            INSERT INTO project_roots VALUES ('\(project)','\(mainPath)',0);
            \(stateRows)
            """)
        try database("sqlite/codex.db", """
            CREATE TABLE local_thread_catalog(thread_id TEXT, host_id TEXT, missing_candidate INTEGER,
                source_updated_at INTEGER, project_id TEXT);
            INSERT INTO local_thread_catalog VALUES ('\(ids[4])','local',0,2,'\(project)'),
                ('\(ids[2])','local',0,2,NULL), ('\(ids[3])','local',0,2,NULL);
            """)
        try JSONSerialization.data(withJSONObject: [
            "thread-project-assignments": [
                ids[5]: ["projectKind": "local", "projectId": legacy],
                ids[6]: ["projectKind": "local", "projectId": legacy]
            ],
            "projectless-thread-ids": [ids[6]],
            "app-server-project-id-by-legacy-project-id-by-host": ["local:" + home.standardizedFileURL.path: [legacy: project]]
        ]).write(to: home.appendingPathComponent(".codex-global-state.json"))
        let codex = MacTab5Codex(store: try store(), enabled: { true }, call: { _, _ in
            ["data": paths.indices.map { ["id": ids[$0], "cwd": paths[$0].path, "name": titles[$0]] }]
        }, savedProjects: { MacCodexLocalMetadata.projects(home: home) })
        func verify(_ assigned: [Int]) throws {
            let snapshot = try XCTUnwrap(codex.snapshot())
            let projects = try XCTUnwrap(snapshot["projects"] as? [[String: Any]])
            let tasks = try XCTUnwrap(snapshot["tasks"] as? [[String: Any]])
            let projectID = try XCTUnwrap(projects.first { $0["name"] as? String == "AI-bot" }?["id"] as? String)
            XCTAssertEqual(Set(projects.compactMap { $0["name"] as? String }), ["AI-bot", "External"])
            XCTAssertEqual(Set(tasks.filter { $0["projectId"] as? String == projectID }.compactMap { $0["title"] as? String }),
                           Set(assigned.map { titles[$0] }))
            let visible = Set((assigned + [7]).map { ids[$0] })
            XCTAssertEqual(Set(tasks.compactMap { $0["id"] as? String }), visible)
            XCTAssertEqual(Set(codex.taskCatalog().compactMap { $0["id"] as? String }), visible)
        }
        codex.refresh(); try verify([0, 1, 4, 5])
        // A previously visible, explicitly assigned checkout must disappear
        // when its assignment disappears, even while App Server retains its ID.
        try database("sqlite/codex.db", "UPDATE local_thread_catalog SET project_id=NULL WHERE thread_id='\(ids[4])';")
        codex.refresh(); try verify([0, 1, 5])
        try database("sqlite/codex.db", "UPDATE local_thread_catalog SET project_id='\(project)' WHERE thread_id='\(ids[4])';")
        codex.refresh(); try verify([0, 1, 4, 5])
    }

    func testReplyPagingSkipsTimedOutDesktopAndRetriesAfterCooldown() throws {
        let api = API()
        var now: TimeInterval = 100, probes = 0
        let desktop = MacCodexDesktopIPC(clock: { now }, connect: {
            probes += 1
            throw MacCodexDesktopError.timeout
        })
        let codex = MacTab5Codex(store: try store(), enabled: { true }, clock: { now },
            canMutate: { false }, desktop: desktop, call: api.call)
        codex.refresh()
        XCTAssertEqual(probes, 1)
        let request = ["op": "read", "taskId": api.task, "turnId": api.turn]
        XCTAssertEqual(codex.handle(request, device: "fixture").status, 200)
        now += 29
        XCTAssertEqual(codex.handle(request, device: "fixture").status, 200)
        XCTAssertEqual(probes, 1)
        now += 1
        XCTAssertEqual(codex.handle(request, device: "fixture").status, 200)
        XCTAssertEqual(probes, 2)
    }

    func testLocalOverviewActivityRequiresExactRootTurnAndLiveWriter() throws {
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let locks = home.appendingPathComponent("thread-writer-locks")
        try FileManager.default.createDirectory(at: locks, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: home) }
        let task = UUID().uuidString.lowercased(), other = UUID().uuidString.lowercased()
        let lock = locks.appendingPathComponent(task + ".lock")
        try Data().write(to: lock)
        let writer = open(lock.path, O_RDWR | O_CLOEXEC)
        XCTAssertGreaterThanOrEqual(writer, 0)
        defer { close(writer) }
        var db: OpaquePointer?
        XCTAssertEqual(sqlite3_open(home.appendingPathComponent("thread_history_1.sqlite").path, &db), SQLITE_OK)
        defer { sqlite3_close(db) }
        func sql(_ value: String) { XCTAssertEqual(sqlite3_exec(db, value, nil, nil, nil), SQLITE_OK) }
        sql("""
            CREATE TABLE thread_turns (thread_id TEXT,turn_id TEXT,root_turn_id TEXT,rollout_ordinal INTEGER,
                status TEXT,started_at INTEGER,completed_at INTEGER);
            INSERT INTO thread_turns VALUES
                ('\(task)','root','root',1,'inProgress',101,NULL),
                ('\(task)','child','root',2,'completed',102,103),
                ('\(other)','different','different',3,'completed',105,106);
            """)
        func activity(_ id: String = task, launch: TimeInterval = 100) -> String? {
            MacCodexLocalMetadata.displayActivity(task: id, home: home,
                desktopLaunch: Date(timeIntervalSince1970: launch), now: Date(timeIntervalSince1970: 110))
        }
        XCTAssertNil(activity())
        XCTAssertEqual(flock(writer, LOCK_EX | LOCK_NB), 0)
        XCTAssertEqual(activity(), "working")
        XCTAssertNil(activity(other))
        XCTAssertNil(activity(launch: 102))
        sql("UPDATE thread_turns SET status='interrupted' WHERE turn_id='root'")
        XCTAssertNil(activity())
        sql("UPDATE thread_turns SET status='completed', completed_at=108 WHERE turn_id='root'")
        XCTAssertEqual(activity(), "idle")
        XCTAssertEqual(flock(writer, LOCK_UN), 0)
        XCTAssertNil(activity())
    }

    func testNoListenerUsesOnlyVerifiedTaskActivityForOverview() throws {
        let task = UUID().uuidString.lowercased()
        var signal: String? = "working"
        let desktop = MacCodexDesktopIPC(connect: { throw MacCodexDesktopIPC.NoListener() })
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true },
            desktop: desktop, call: { _, _ in
                ["data": [["id": task, "cwd": "/project", "updatedAt": 1]]]
            }, localDisplayActivity: { $0 == task ? signal : nil })
        for expected in ["working", "idle", "unknown"] {
            signal = expected == "unknown" ? nil : expected
            codex.refresh()
            let overview = try XCTUnwrap(codex.snapshot()?["overviewTask"] as? [String: Any])
            XCTAssertEqual(overview["id"] as? String, task)
            XCTAssertEqual(overview["companionState"] as? String, expected)
            XCTAssertEqual(overview["state"] as? String, "unknown")
            XCTAssertFalse(codex.canMutate)
            XCTAssertFalse(codex.prepareMutation(task: task))
        }
    }

    func testUnavailableDesktopUsesDisplayActivityWithoutEnablingControl() throws {
        let older = UUID().uuidString.lowercased(), newer = UUID().uuidString.lowercased()
        var error = MacCodexDesktopError.unavailable
        var now = 10.0
        let desktop = MacCodexDesktopIPC(connect: { throw error })
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, clock: { now },
            desktop: desktop, call: { _, _ in
                ["data": [[ "id": newer, "cwd": "/new", "updatedAt": 2],
                          [ "id": older, "cwd": "/old", "updatedAt": 1]]]
            }, localDisplayActivity: { $0 == older ? "working" : nil })
        func overview() -> [String: Any]? { codex.snapshot(taskLimit: 1)?["overviewTask"] as? [String: Any] }
        codex.refresh()
        XCTAssertEqual(overview()?["id"] as? String, older)
        XCTAssertEqual(overview()?["companionState"] as? String, "working")
        XCTAssertEqual(overview()?["state"] as? String, "unknown")
        XCTAssertFalse(codex.canMutate)
        XCTAssertFalse(codex.prepareMutation(task: older))
        now += 31
        XCTAssertEqual(overview()?["companionState"] as? String, "unknown")
        error = .incompatible
        codex.refresh()
        XCTAssertEqual(overview()?["id"] as? String, newer)
        XCTAssertEqual(overview()?["companionState"] as? String, "unknown")
    }

    func testStoredEmptyTurnRemainsBetweenPublicRepliesWhenServiceIsDown() throws {
        let task = UUID().uuidString.lowercased()
        let ids = (0..<3).map { _ in UUID().uuidString.lowercased() }
        let path = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: path) }
        var rows: [[String: Any]] = [["type":"session_meta", "payload":["id":task]]]
        for (id, text) in zip(ids, ["first", "  ", "last"]) {
            rows.append(["type":"event_msg", "payload":["type":"task_started", "turn_id":id]])
            rows.append(["type":"event_msg", "payload":["type":"task_complete", "turn_id":id, "last_agent_message":text]])
        }
        try rows.map { try MacTab5Protocol.json($0) + Data([10]) }.reduce(Data(), +).write(to:path)
        let workspace = MacTab5Codex(store:try store(), enabled:{true}, canMutate:{false}, call:{ method,_ in
            if method == "thread/list" { return ["data":[["id":task,"cwd":"/fixture","name":"Test"]]] }
            throw MacTab5CodexFailure.unavailable
        }, storedHistory:{ MacCodexPublicHistory.stored(task:$0,file:path) })
        workspace.refresh()
        for (from, offset) in [(2,-1),(1,-1),(0,1),(1,1)] {
            let reply = workspace.handle(["taskId":task,"op":"read","turnId":ids[from],"turnOffset":offset],device:"fixture")
            let view = try XCTUnwrap(reply.body["replyView"] as? [String:Any])
            XCTAssertEqual(view["turnId"] as? String,ids[from+offset])
            XCTAssertEqual(view["hasText"] as? Bool,from+offset != 1)
            XCTAssertEqual(view["readReceipt"] as? String,"")
            XCTAssertFalse((reply.body["text"] as? String ?? "").isEmpty)
        }
        XCTAssertNil((workspace.snapshot()?["repliesUnread"] as? [String:String])?[task])
    }
    func testStoredPublicHistoryOnServiceFailureMissingTurnAndEmptyBody() throws {
        let task = UUID().uuidString.lowercased(), other = UUID().uuidString.lowercased()
        let older = UUID().uuidString.lowercased(), latest = UUID().uuidString.lowercased()
        let path = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: path) }
        func event(_ kind: String, _ turn: String, text: String = "") -> [String: Any] {
            ["type": "event_msg", "payload": ["type": kind, "turn_id": turn, "last_agent_message": text]]
        }
        func message(_ role: String, _ phase: String, _ text: String) -> [String: Any] {
            ["type": "response_item", "payload": ["type": "message", "role": role, "phase": phase,
                "content": [["type": "output_text", "text": text]]]]
        }
        let records: [[String: Any]] = [
            ["type": "session_meta", "payload": ["id": task]],
            event("task_started", older), event("task_complete", older, text: "上一轮"),
            event("task_started", latest), message("user", "final_answer", "PRIVATE"),
            message("assistant", "analysis", "PRIVATE"), event("task_complete", other, text: "PRIVATE"),
            ["type": "response_item", "payload": ["type": "function_call_output", "output": "PRIVATE"]],
            message("assistant", "commentary", "已保存正文")
        ]
        let lines = try records.map { String(decoding: try JSONSerialization.data(withJSONObject: $0), as: UTF8.self) }
        try Data(lines.joined(separator: "\n").utf8).write(to: path)
        XCTAssertNil(MacCodexPublicHistory.stored(task: other, file: path))
        for mode in ["failure", "missing", "empty"] {
            let codex = MacTab5Codex(store: try store(), enabled: { true }, canMutate: { false }, call: { method, params in
                if method == "thread/list" { return ["data": [["id": task, "cwd": "/synthetic", "name": "Fixture"]]] }
                if method == "thread/read" {
                    if mode == "failure" { throw MacTab5CodexFailure.unavailable }
                    return ["thread": ["id": task]]
                }
                return Self.historyPage(method, params, turns: [
                    ["id": mode == "missing" ? other : latest, "status": "interrupted", "items": [[String: Any]]()]
                ])
            }, storedHistory: { MacCodexPublicHistory.stored(task: $0, file: path) })
            codex.refresh()
            let read: [String: Any] = ["op": "read", "taskId": task, "turnId": latest]
            let current = codex.handle(read, device: "fixture")
            XCTAssertEqual(current.status, 200, mode)
            XCTAssertEqual(current.body["text"] as? String, "已保存正文")
            let view = current.body["replyView"] as? [String: Any]
            XCTAssertEqual(view?["state"] as? String, "stored")
            XCTAssertEqual(view?["readReceipt"] as? String, "")
            XCTAssertEqual(view?["hasPrevious"] as? Bool, true)
            let prior = codex.handle(read.merging(["turnOffset": -1]) { _, new in new }, device: "fixture")
            XCTAssertEqual(prior.status, 200, mode)
            XCTAssertEqual(prior.body["turnId"] as? String, older)
            XCTAssertEqual(prior.body["text"] as? String, "上一轮")
            XCTAssertEqual((prior.body["replyView"] as? [String: Any])?["readReceipt"] as? String, "")
            XCTAssertFalse(String(decoding: try MacTab5Protocol.json(codex.snapshot()!), as: UTF8.self).contains("PRIVATE"))
            XCTAssertNil((codex.snapshot()?["repliesUnread"] as? [String: String])?[task])
            XCTAssertNil((codex.snapshot()?["repliesRead"] as? [String: String])?[task])
            let unavailable = codex.handle(read.merging(["turnId": other, "turnOffset": -1]) { _, new in new }, device: "fixture")
            XCTAssertNotEqual(unavailable.status, 200)
        }
    }

    func testReadOnlyHistoryUsesBoundedPublicPaginationAcrossTurnBoundary() throws {
        let task = UUID().uuidString.lowercased(), ids = (0..<3).map { _ in UUID().uuidString.lowercased() }
        var calls: [(String, [String: Any])] = []
        func turn(_ index: Int) -> [String: Any] { ["id": ids[index], "status": "completed", "items": [["type": "agentMessage", "text": "公开 \(index)"], ["type": "reasoning", "text": "PRIVATE"]]] }
        let codex = MacTab5Codex(store: try store(), enabled: { true }, canMutate: { false }, call: { method, params in
            calls.append((method, params))
            if method == "thread/list" { return ["data": [["id": task, "cwd": "/synthetic", "name": "Fixture"]]] }
            if method == "thread/read" { XCTAssertEqual(params["includeTurns"] as? Bool, false); return ["thread": ["id": task, "status": ["type": "notLoaded"]]] }
            if method == "thread/items/list" {
                return Self.historyPage(method, params, turns: (0..<3).map(turn))
            }
            if params["cursor"] as? String == "older" {
                return Self.historyPage(method, params, turns: [turn(0)])
            }
            var page = Self.historyPage(method, params, turns: [turn(2), turn(1)])
            page["nextCursor"] = "older"; return page
        })
        codex.refresh()
        let latest = codex.handle(["op": "read", "taskId": task], device: "fixture")
        XCTAssertEqual(latest.body["text"] as? String, "公开 2")
        XCTAssertEqual(calls.filter { $0.0 == "thread/turns/list" }.count, 1)
        let older = codex.handle(["op": "read", "taskId": task, "turnId": ids[1], "turnOffset": -1], device: "fixture")
        XCTAssertEqual(older.status, 200); XCTAssertEqual(older.body["text"] as? String, "公开 0")
        XCTAssertFalse(String(decoding: try MacTab5Protocol.json(codex.snapshot()!), as: UTF8.self).contains("PRIVATE"))
        XCTAssertEqual((older.body["replyView"] as? [String: Any])?["hasNext"] as? Bool, true)
    }
    func testUnloadedThreadCannotBeResumedAsIfItWereDesktopIdle() throws {
        let api = API(); api.runtimeOverride = "notLoaded"
        let codex = MacTab5Codex(store: try store(), enabled: { true }, sendEnabled: { true }, call: api.call)
        codex.refresh(); _ = codex.handle(["op": "read", "taskId": api.task], device: "fixture")
        XCTAssertEqual((codex.snapshot()?["control"] as? [String: Any])?["canSend"] as? Bool, false)
        XCTAssertEqual(codex.handle(["op": "send", "taskId": api.task, "requestId": UUID().uuidString, "message": "do not resume"], device: "fixture").status, 409)
        XCTAssertFalse(api.calls.contains { ["thread/resume", "turn/start"].contains($0.0) })
    }
    func testFullHistoryRetainsEarlierProgressAndOnlyPublicFields() throws {
        let task = UUID().uuidString.lowercased(), turn = UUID().uuidString.lowercased()
        let progress: [String: Any] = ["id": "progress", "type": "agentMessage", "phase": "commentary", "text": "先检查入口", "privateExtra": "PRIVATE"]
        let final: [String: Any] = ["id": "final", "type": "agentMessage", "phase": "final_answer", "text": "检查完成"]
        let codex = MacTab5Codex(store: try store(), enabled: { true }, canMutate: { false }, call: { method, params in
            if method == "thread/list" { return ["data": [["id": task, "cwd": "/synthetic", "name": "Fixture"]]] }
            if method == "thread/read" { return ["thread": ["id": task, "status": ["type": "notLoaded"]]] }
            return Self.historyPage(method, params, turns: [["id": turn, "status": "completed", "items": [
                progress, final, ["type": "reasoning", "text": "PRIVATE"],
                ["type": "agentMessage", "phase": "analysis", "text": "PRIVATE"]]]])
        })
        codex.refresh()
        let reply = codex.handle(["op": "read", "taskId": task], device: "fixture")
        XCTAssertEqual(reply.body["text"] as? String, "先检查入口\n\n检查完成")
        XCTAssertFalse(String(decoding: try MacTab5Protocol.json(codex.snapshot()!), as: UTF8.self).contains("PRIVATE"))
        XCTAssertNil(MacTab5Codex.publicItems([progress]).first?["privateExtra"])
    }
    func testFollowLastPageContinuesAcrossGrowthAndNewTurnsWithoutMovingPinnedPages() throws {
        let task = UUID().uuidString.lowercased(), first = UUID().uuidString.lowercased(), next = UUID().uuidString.lowercased()
        var text = String(repeating: "初", count: 1500), newer = false
        let codex = MacTab5Codex(store: try store(), enabled: { true }, canMutate: { false }, call: { method, params in
            if method == "thread/list" { return ["data": [["id": task, "cwd": "/synthetic", "name": "Fixture"]]] }
            if method == "thread/read" { return ["thread": ["id": task, "status": ["type": "notLoaded"]]] }
            var turns: [[String: Any]] = [["id": first, "status": "completed", "items": [["type": "agentMessage", "text": text]]]]
            if newer { turns.insert(["id": next, "status": "completed", "items": [["type": "agentMessage", "text": "下一轮进展"]]], at: 0) }
            return Self.historyPage(method, params, turns: turns)
        })
        codex.refresh()
        let initial = codex.handle(["op": "read", "taskId": task, "page": -1], device: "fixture")
        XCTAssertEqual((initial.body["replyView"] as? [String: Any])?["page"] as? Int, 1)
        text += String(repeating: "新", count: 1500); codex.refresh()
        XCTAssertEqual((codex.snapshot()?["replyView"] as? [String: Any])?["page"] as? Int, 2)
        XCTAssertEqual((codex.snapshot()?["responses"] as? [String: String])?[task], MacTab5Codex.pages(text).last)
        newer = true; codex.refresh()
        XCTAssertEqual((codex.snapshot()?["replyView"] as? [String: Any])?["turnId"] as? String, next)
        XCTAssertEqual(codex.handle(["op": "read", "taskId": task, "turnId": first, "page": 1], device: "fixture").status, 200)
        text += String(repeating: "尾", count: 1500); codex.refresh()
        XCTAssertEqual((codex.snapshot()?["replyView"] as? [String: Any])?["turnId"] as? String, first)
        XCTAssertEqual((codex.snapshot()?["replyView"] as? [String: Any])?["page"] as? Int, 1)
    }
    func testReaderKeepsHistoryAndPageAcrossRefreshButLatestCanFollowNewTurns() throws {
        let task = UUID().uuidString.lowercased(), older = UUID().uuidString.lowercased(), latest = UUID().uuidString.lowercased(), next = UUID().uuidString.lowercased()
        var newTurn = false
        func turn(_ id: String, _ text: String) -> [String: Any] { ["id": id, "status": "completed", "items": [["type": "agentMessage", "text": text]]] }
        let codex = MacTab5Codex(store: try store(), enabled: { true }, canMutate: { false }, call: { method, params in
            if method == "thread/list" { return ["data": [["id": task, "cwd": "/synthetic", "name": "Fixture"]]] }
            if method == "thread/read" { return ["thread": ["id": task, "status": ["type": "notLoaded"]]] }
            var turns = [turn(latest, "Latest public reply"), turn(older, String(repeating: "Older public reply. ", count: 250))]
            if newTurn { turns.insert(turn(next, "New public reply"), at: 0) }
            return Self.historyPage(method, params, turns: turns)
        })
        codex.refresh()
        XCTAssertEqual(codex.handle(["op": "read", "taskId": task, "turnId": older, "page": 1], device: "fixture").status, 200)
        newTurn = true; codex.refresh()
        let pinned = try XCTUnwrap(codex.snapshot()?["replyView"] as? [String: Any])
        XCTAssertEqual(pinned["turnId"] as? String, older); XCTAssertEqual(pinned["page"] as? Int, 1)
        XCTAssertEqual(pinned["history"] as? Bool, true)
        // A rejected navigation must not replace the successfully displayed selection.
        XCTAssertEqual(codex.handle(["op": "read", "taskId": task, "page": 99], device: "fixture").status, 400)
        codex.refresh()
        XCTAssertEqual((codex.snapshot()?["replyView"] as? [String: Any])?["turnId"] as? String, older)
        newTurn = false
        XCTAssertEqual(codex.handle(["op": "read", "taskId": task], device: "fixture").status, 200)
        newTurn = true; codex.refresh()
        let followed = try XCTUnwrap(codex.snapshot()?["replyView"] as? [String: Any])
        XCTAssertEqual(followed["turnId"] as? String, next); XCTAssertEqual(followed["page"] as? Int, 0)
    }
}
