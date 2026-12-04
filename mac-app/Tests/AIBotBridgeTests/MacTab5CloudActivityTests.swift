import Foundation
import XCTest
@testable import AIBotBridge

final class MacTab5CloudActivityTests: XCTestCase {
    func testCloudListPriorityAndReadOnlyWire() throws {
        let now = ISO8601DateFormatter().date(from: "2026-12-03T02:00:00Z")!
        let data = Data(#"""
            {"tasks":[
              {"id":"task_1","title":"完成","status":"ready","updated_at":"2026-12-03T01:59:59Z","environment_label":"AI-bot"},
              {"id":"task_2","title":"云端\n开发","status":"pending","updated_at":"2026-12-03T01:50:00Z","environment_label":"AI-bot"},
              {"id":"task_3","title":"旧失败","status":"error","updated_at":"2026-12-03T01:00:00Z"}
            ],"cursor":null}
            """#.utf8)
        let task = try XCTUnwrap(MacTab5CloudActivity.parse(data, now: now))
        XCTAssertEqual(task.title, "云端 开发")
        XCTAssertEqual(task.environment, "Codex Cloud · AI-bot")
        XCTAssertEqual(task.state, "pending")
        XCTAssertNil(task.wire["id"])
        XCTAssertEqual(task.unknown.state, "unknown")
    }

    func testUnsupportedProgressOmitted() throws {
        let now = ISO8601DateFormatter().date(from: "2026-12-03T02:00:00Z")!
        let task: [String: Any] = [
            "id": "progress_fixture", "title": "synthetic", "status": "pending",
            "updated_at": "2026-12-03T01:59:59Z", "progress": "\u{1}first\r\nsecond\u{1}line"
        ]
        let data = try JSONSerialization.data(withJSONObject: ["tasks": [task]])
        let value = try XCTUnwrap(MacTab5CloudActivity.parse(data, now: now))
        XCTAssertEqual(value.state, "pending")
        XCTAssertNil(value.wire["id"])
        XCTAssertNil(value.wire["progress"])
        XCTAssertNil(value.unknown.wire["progress"])
    }

    func testPublicAccountCompatibilityAndIsolation() throws {
        let valid: [String: Any] = ["account": ["type": "chatgpt"], "userId": "fake-user",
                                   "workspaceRouting": ["chatgptAccountId": "fake-workspace"]]
        let owner = try XCTUnwrap(MacTab5CloudCli.parseOwner(valid))
        XCTAssertNil(MacTab5CloudCli.parseOwner(["account": ["type": "chatgpt"], "userId": "fake-user"]))
        XCTAssertNil(MacTab5CloudCli.parseOwner(["account": ["type": "chatgpt"],
                                                 "workspaceRouting": ["chatgptAccountId": "fake-workspace"]]))
        var calls: [String] = [], observed: String?
        func read(_ values: [MacTab5CloudCli.Owner?]) throws -> Data {
            var queue = values
            return try MacTab5CloudCli.readScoped(readOwner: { calls.append("owner"); return queue.removeFirst() },
                                                readList: { calls.append("list"); return Data() },
                                                observeOwner: { observed = $0 })
        }
        _ = try read([owner, owner])
        XCTAssertEqual(calls, ["owner", "list", "owner"])
        XCTAssertNotNil(observed)
        calls = []
        XCTAssertThrowsError(try read([nil]))
        XCTAssertEqual(calls, ["owner"])
        XCTAssertNil(observed)
        XCTAssertThrowsError(try read([owner, .init(user: "fake-user", workspace: "different")]))
        XCTAssertNil(observed)
        XCTAssertThrowsError(try read([owner, .init(user: "different", workspace: "fake-workspace")]))
        XCTAssertNil(observed)
        XCTAssertThrowsError(try read([owner, nil]))
        XCTAssertNil(observed)
        XCTAssertThrowsError(try MacTab5CloudCli.readScoped(readOwner: { owner },
            readList: { throw CocoaError(.fileReadUnknown) }, observeOwner: { observed = $0 }))
        XCTAssertNil(observed)
        let rpc = MacTab5CodexRPC(executable: { XCTFail("Unsupported method must not launch CLI"); return nil }, cloudAccountRead: true)
        XCTAssertThrowsError(try rpc.call("thread/list", [:]))
        XCTAssertThrowsError(try rpc.call("account/read", ["refreshToken": true]))
    }

    func testTerminalAndInvalidList() throws {
        let now = ISO8601DateFormatter().date(from: "2026-12-03T02:00:00Z")!
        func parse(_ text: String) throws -> MacTab5CloudSummary? {
            try MacTab5CloudActivity.parse(Data(text.utf8), now: now)
        }
        XCTAssertEqual(try parse(#"{"tasks":[{"id":"task_4","title":"完成","status":"applied","updated_at":"2026-12-03T01:59:59Z"}]}"#)?.state, "completed")
        XCTAssertEqual(try parse(#"{"tasks":[{"id":"task_5","title":"异常","status":"error","updated_at":"2026-12-03T01:59:59Z"}]}"#)?.state, "error")
        XCTAssertNil(try parse(#"{"tasks":[{"id":"task_6","title":"old","status":"ready","updated_at":"2026-12-03T01:00:00Z"}]}"#))
        XCTAssertNil(try parse(#"{"tasks":[{"id":"task_7","title":"other","status":"running","updated_at":"2026-12-03T01:59:59Z"}]}"#))
        XCTAssertNil(try parse(#"{"tasks":[]}"#))
        XCTAssertThrowsError(try parse(#"{"tasks":{}}"#))
    }
}
