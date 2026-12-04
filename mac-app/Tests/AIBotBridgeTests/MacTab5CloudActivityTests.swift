import Foundation
import Darwin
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

    func testOfflineCLICaptureDirectoryAndCleanup() throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent("aibot-cloud-fixture-\(UUID().uuidString)")
        try fm.createDirectory(at: root, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        defer { try? fm.removeItem(at: root) }
        let sentinel = root.appendingPathComponent("error.log")
        try Data("synthetic existing sentinel".utf8).write(to: sentinel)
        func quote(_ value: String) -> String { "'" + value.replacingOccurrences(of: "'", with: "'\"'\"'") + "'" }
        var seen = Set<String>()
        for (mode, count) in [("success",3),("nonzero",2),("oversize",2),("timeout",2),
                              ("partial-timeout",2),("switch",3),("owner-timeout",1),("owner-nonzero",1)] {
            let executable = root.appendingPathComponent("fixture-" + mode)
            let audit = root.appendingPathComponent(mode + ".txt")
            // No networking, real account, third-party executable or credential file.
            let script = #"""
            #!/bin/sh
            set -eu
            mode=\#(quote(mode))
            audit=\#(quote(audit.path))
            [ "$1" = "-c" ] && [ "$3" = "-c" ] || exit 71
            sqlite=${2#sqlite_home=}
            logs=${4#log_dir=}
            [ "$sqlite" = "$logs" ] || exit 72
            directory=${sqlite#\"}
            directory=${directory%\"}
            [ "$directory" -ef "." ] || exit 73
            [ "$(/usr/bin/stat -f %Lp .)" = "700" ] && [ -d error.log ] || exit 74
            if (printf 'synthetic account marker' >> error.log) 2>/dev/null; then exit 75; fi
            printf 'synthetic marker\n' >> other-diagnostic.log
            printf '%s\t%s\t%s\n' "$(pwd -P)" "$$" "$5" >> "$audit"
            shift 4
            if [ "$1" = "cloud" ]; then
                [ "$*" = "cloud list --json --limit 20" ] || exit 76
                printf 'synthetic' > list-seen
                case "$mode" in
                    nonzero) exit 17 ;;
                    oversize) printf '%300000s' x; exit 0 ;;
                    timeout) exec /bin/sleep 30 ;;
                    partial-timeout) printf '%s' '{"tasks":'; exec /bin/sleep 30 ;;
                esac
                printf '%s' '{"tasks":[]}'
                exit 0
            fi
            [ "$*" = "app-server --listen stdio://" ] || exit 77
            case "$mode" in
                owner-timeout) exec /bin/sleep 30 ;;
                owner-nonzero) exit 18 ;;
            esac
            while IFS= read -r line; do
                case "$line" in
                    *'"initialize"'*) printf '%s\n' '{"id":1,"result":{}}' ;;
                    *'"initialized"'*) ;;
                    *'"account/read"'*)
                        case "$line" in *'"refreshToken":false'*) ;; *) exit 78 ;; esac
                        workspace=fake-workspace
                        if [ "$mode" = "switch" ] && [ -f list-seen ]; then workspace=changed; fi
                        printf '{"id":2,"result":{"account":{"type":"chatgpt"},"userId":"fake-user","workspaceRouting":{"chatgptAccountId":"%s"}}}\n' "$workspace"
                        ;;
                    *) exit 79 ;;
                esac
            done
            """#
            try Data(script.utf8).write(to: executable)
            try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: executable.path)
            var owner: String? = "previous-fake-owner", success = false
            let deadline: TimeInterval = mode == "partial-timeout" ? 3 : (mode.contains("timeout") ? 4 : 12)
            let started = ProcessInfo.processInfo.systemUptime
            do {
                let list = try MacTab5CloudCli.read(executable: { executable.path }, observeOwner: { owner = $0 },
                    timeout: deadline)
                XCTAssertEqual(String(decoding: list, as: UTF8.self), #"{"tasks":[]}"#)
                success = true
            } catch { }
            XCTAssertEqual(success, mode == "success", mode)
            XCTAssertEqual(owner != nil, success, mode)
            // The sample plus bounded cleanup must never wait for the fixture's 30-second sleep.
            XCTAssertLessThan(ProcessInfo.processInfo.systemUptime - started, deadline + 3.5, mode)
            let rows = try String(contentsOf: audit, encoding: .utf8).split(separator: "\n").map { $0.split(separator: "\t") }
            XCTAssertEqual(rows.count, count, mode)
            let cwd = try XCTUnwrap(rows.first?.first.map(String.init), mode)
            XCTAssertTrue(seen.insert(cwd).inserted)
            XCTAssertTrue(rows.allSatisfy { $0.count == 3 && $0[0] == cwd }, mode)
            XCTAssertFalse(fm.fileExists(atPath: cwd), mode)
            for row in rows where row.count == 3 {
                let pid = try XCTUnwrap(Int32(row[1]))
                let result = kill(pid, 0), stopError = errno
                XCTAssertEqual(result, -1, mode)
                XCTAssertEqual(stopError, ESRCH, mode)
            }
            XCTAssertEqual(try String(contentsOf: sentinel, encoding: .utf8), "synthetic existing sentinel")
        }
    }
}
