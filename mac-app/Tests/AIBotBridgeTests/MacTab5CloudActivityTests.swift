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
        XCTAssertEqual(task.environment, "AI-bot")
        XCTAssertEqual(task.state, "pending")
        XCTAssertNil(task.wire["id"])
        XCTAssertEqual(task.unknown.state, "unknown")
    }

    func testOptionalProgressAndUnknownCopy() throws {
        let now = ISO8601DateFormatter().date(from: "2026-12-03T02:00:00Z")!
        let task: [String: Any] = [
            "id": "progress_fixture", "title": "synthetic", "status": "pending",
            "updated_at": "2026-12-03T01:59:59Z", "progress": "\u{1}first\r\nsecond\u{1}line"
        ]
        let data = try JSONSerialization.data(withJSONObject: ["tasks": [task]])
        let value = try XCTUnwrap(MacTab5CloudActivity.parse(data, now: now))
        XCTAssertEqual(value.progress, "first\nsecond line")
        XCTAssertEqual(value.state, "pending")
        XCTAssertEqual(value.unknown.progress, value.progress)
        XCTAssertNil(value.wire["id"])
        XCTAssertEqual(value.wire["progress"] as? String, value.progress)
        let missing = MacTab5CloudSummary(title: "synthetic", environment: "", state: "pending", updatedAt: 0)
        XCTAssertNil(missing.wire["progress"])
        var large = task
        large["progress"] = String(repeating: "\u{4e91}", count: 1500)
        let bounded = try XCTUnwrap(MacTab5CloudActivity.parse(
            JSONSerialization.data(withJSONObject: ["tasks": [large]]), now: now)?.progress)
        XCTAssertLessThanOrEqual(bounded.utf8.count, 4096)
        XCTAssertTrue(bounded.hasSuffix("\u{2026}"))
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
