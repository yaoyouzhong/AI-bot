import XCTest
import Darwin
@testable import AIBotBridge

final class ActivitySamplingTests: XCTestCase {
    func testVerifiedIdleTerminalSurvivesAgedLogsUntilNextSample() {
        let queue = DispatchQueue(label: "claude-idle-test"), at = Date(timeIntervalSince1970: 1800000000)
        let sampler = MacActivitySampler(queue: queue) { now in
            if now == at {
                return MacActivityTotals(claude: ToolState(state: "idle", ageSeconds: 920), claudeTerminalIdle: true)
            }
            return MacActivityTotals()
        }
        _ = sampler.capture(now: at)
        queue.sync {}
        XCTAssertEqual(sampler.capture(now: at.addingTimeInterval(1)).claude.state, "idle")
        _ = sampler.capture(now: at.addingTimeInterval(6))
        queue.sync {}
        XCTAssertEqual(sampler.capture(now: at.addingTimeInterval(7)).claude.state, "offline")
    }

    func testSlowActivityScanDoesNotBlockSnapshotsOrMusicAndCoalescesRequests() throws {
        let queue = DispatchQueue(label: "activity-test")
        let started = DispatchSemaphore(value: 0), release = DispatchSemaphore(value: 0)
        var scans = 0
        let sampler = MacActivitySampler(queue: queue) { _ in
            XCTAssertFalse(Thread.isMainThread)
            scans += 1
            if scans == 1 {
                started.signal()
                XCTAssertEqual(release.wait(timeout: .now() + 5), .success)
            }
            return MacActivityTotals(codex: ToolState(state: "working", ageSeconds: 0, tokensToday: 123))
        }
        defer { release.signal() }
        let reader = SessionActivityReader(metadata: sampler)
        let song = MusicSnapshot(title: "Synthetic", artist: "", album: "", playing: true,
                                 elapsedSeconds: 12.25, durationSeconds: 600, updatedAt: Date())
        let extras = MacDataExtras(weather: nil, stocks: nil, systemMetrics: nil, quotas: nil, music: song, musicCover: nil)
        let begin = ProcessInfo.processInfo.systemUptime
        let first = reader.capture(extras: extras)
        XCTAssertLessThan(ProcessInfo.processInfo.systemUptime - begin, 1)
        XCTAssertEqual(started.wait(timeout: .now() + 2), .success)
        XCTAssertEqual(first.codex.state, "unknown")
        for _ in 0..<20 {
            let snapshot = reader.capture(extras: extras)
            let data = try MacTab5Protocol.object(MacTab5Protocol.snapshot(snapshot, device: "001122334455",
                session: "fixture", sequence: 1, command: nil, now: song.updatedAt.addingTimeInterval(0.5)))["data"] as! [String: Any]
            let music = data["music"] as! [String: Any]
            XCTAssertEqual(music["timelineAvailable"] as? Bool, true)
            XCTAssertEqual(music["elapsedSeconds"] as? Double, 12.75)
        }
        release.signal()
        queue.sync {}
        XCTAssertEqual(scans, 1)
        XCTAssertEqual(reader.capture(extras: extras).codex.tokensToday, 123)
    }

    func testCachedActivityAgeAdvancesAndLongPendingScanBecomesUnknown() {
        let queue = DispatchQueue(label: "activity-age-test"), at = Date(timeIntervalSince1970: 1800000000)
        let sampler = MacActivitySampler(queue: queue) { _ in
            MacActivityTotals(codex: ToolState(state: "working", ageSeconds: 2, tokensToday: 7),
                              claude: ToolState(state: "working", ageSeconds: 89))
        }
        _ = sampler.capture(now: at)
        queue.sync {}
        let next = sampler.capture(now: at.addingTimeInterval(1))
        XCTAssertEqual(next.codex.ageSeconds, 3)
        XCTAssertEqual(next.claude.state, "idle")
        let old = sampler.capture(now: at.addingTimeInterval(31))
        XCTAssertEqual(old.codex.state, "unknown")
        XCTAssertEqual(old.codex.tokensToday, 7)
        XCTAssertEqual(old.claude.state, "unknown")
        queue.sync {}
    }
}

extension ActivitySamplingTests {
    private final class UsageFixture {
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        var now = Calendar.current.startOfDay(for: Date()).addingTimeInterval(12 * 3600)
        let formatter = ISO8601DateFormatter()
        init() throws {
            for path in [".claude/projects", ".codex/sessions"] {
                try FileManager.default.createDirectory(at: home.appendingPathComponent(path), withIntermediateDirectories: true)
            }
        }
        deinit { try? FileManager.default.removeItem(at: home) }
        func file(_ name: String, codex: Bool = false) -> URL {
            home.appendingPathComponent(codex ? ".codex/sessions" : ".claude/projects").appendingPathComponent(name + ".jsonl")
        }
        func row(_ tokens: Int, model: String = "claude-test", at: Date? = nil) -> String {
            """
            {"timestamp":"\(formatter.string(from: at ?? now))","type":"assistant","message":{"model":"\(model)","usage":{"input_tokens":\(tokens)}}}
            """
        }
        func count(_ tokens: Int) -> String {
            """
            {"timestamp":"\(formatter.string(from: now))","payload":{"type":"token_count","info":{"total_token_usage":{"total_tokens":\(tokens)}}}}
            """
        }
        func event(_ type: String, fractional: Bool = false) -> String {
            let format = fractional ? ISO8601DateFormatter() : formatter
            if fractional { format.formatOptions = [.withInternetDateTime, .withFractionalSeconds] }
            return """
            {"timestamp":"\(format.string(from: now))","payload":{"type":"\(type)"}}
            """
        }
        func touch(_ file: URL) throws {
            try FileManager.default.setAttributes([.modificationDate: now], ofItemAtPath: file.path)
        }
        func write(_ text: String, to file: URL) throws {
            try Data(text.utf8).write(to: file)
            try touch(file)
        }
        func append(_ text: String, to file: URL) throws {
            let handle = try FileHandle(forWritingTo: file)
            defer { try? handle.close() }
            _ = try handle.seekToEnd()
            try handle.write(contentsOf: Data(text.utf8))
            try touch(file)
        }
        func advance() { now = now.addingTimeInterval(6) }
        func totals(_ value: MacActivityTotals) -> [String: Int64] {
            var result = value.domestic?.providers?.mapValues(\.tokensToday) ?? [:]
            result["claude"] = value.claude.tokensToday
            result["codex"] = value.codex.tokensToday
            return result
        }
        func assertFullMatch(_ value: MacActivityTotals, file: StaticString = #filePath, line: UInt = #line) {
            let full = MacActivityMetadata(home: home).capture(now: now)
            XCTAssertEqual(totals(value), totals(full), file: file, line: line)
            XCTAssertEqual(value.codex, full.codex, file: file, line: line)
            XCTAssertEqual(value.claude, full.claude, file: file, line: line)
            XCTAssertEqual(value.domestic?.providers?.mapValues(\.lastActivity),
                           full.domestic?.providers?.mapValues(\.lastActivity), file: file, line: line)
        }
    }

    func testUsageIncrementalReadBudgetAndFullScanAgreement() throws {
        let f = try UsageFixture()
        let claude = f.file("claude"), codex = f.file("codex", codex: true)
        let filler = String(repeating: "{\"text\":\"" + String(repeating: "x", count: 1024) + "\"}\n", count: 1024)
        try f.write(filler + f.row(3) + "\n" + f.row(5, model: "deepseek-chat") + "\n", to: claude)
        try f.write(filler + f.event("task_started") + "\n" + f.count(10) + "\n", to: codex)
        let reader = MacActivityMetadata(home: f.home)
        XCTAssertEqual(f.totals(reader.capture(now: f.now)), ["claude": 3, "deepseek": 5, "codex": 10])
        XCTAssertGreaterThan(reader.bytesRead, 2_000_000)
        var incrementalBytes = 0, fullBytes = 0, incrementalTime = 0.0, fullTime = 0.0
        for step in 1...6 {
            f.advance()
            let a = f.row(2) + "\n" + f.row(4, model: "deepseek-chat") + "\n"
            let b = f.count(10 + step) + "\n"
            try f.append(a, to: claude); try f.append(b, to: codex)
            let start = ProcessInfo.processInfo.systemUptime
            let current = reader.capture(now: f.now)
            incrementalTime += ProcessInfo.processInfo.systemUptime - start
            let bytes = reader.bytesRead
            XCTAssertLessThanOrEqual(bytes, a.utf8.count + b.utf8.count + 1024)
            XCTAssertGreaterThanOrEqual(bytes, a.utf8.count + b.utf8.count)
            incrementalBytes += bytes
            let full = MacActivityMetadata(home: f.home)
            let fullStart = ProcessInfo.processInfo.systemUptime
            let expected = full.capture(now: f.now)
            fullTime += ProcessInfo.processInfo.systemUptime - fullStart
            fullBytes += full.bytesRead
            XCTAssertEqual(f.totals(current), f.totals(expected))
            XCTAssertEqual(f.totals(current), ["claude": Int64(3 + 2 * step), "deepseek": Int64(5 + 4 * step), "codex": Int64(10 + step)])
            XCTAssertEqual(current.codex, expected.codex)
            XCTAssertEqual(current.claude, expected.claude)
        }
        XCTAssertLessThan(incrementalBytes, fullBytes / 100)
        // Timing is comparative diagnostic evidence, not a flaky wall-clock threshold.
        print("Usage append: \(incrementalBytes) bytes in \(incrementalTime)s; full: \(fullBytes) bytes in \(fullTime)s")
    }

    func testUsageCrossBlockUTF8AndUnchangedReuse() throws {
        let f = try UsageFixture(), file = f.file("utf8")
        var opens = 0
        let reader = MacActivityMetadata(home: f.home, openFile: { url in
            opens += 1
            return try FileHandle(forReadingFrom: url)
        })
        try f.write(f.row(3) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        f.advance()
        let prefix = "{\"padding\":\""
        let padding = String(repeating: "x", count: 65535 - prefix.utf8.count)
        let record = prefix + padding + "汉字\"," + String(f.row(7).dropFirst()) + "\n"
        XCTAssertEqual(Array(record.utf8)[65535], 0xe6)
        try f.append(record, to: file)
        let current = reader.capture(now: f.now)
        XCTAssertEqual(current.claude.tokensToday, 10)
        XCTAssertLessThanOrEqual(reader.bytesRead, record.utf8.count + 512)
        f.assertFullMatch(current)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 10)
        XCTAssertEqual(reader.bytesRead, 0)
        XCTAssertEqual(opens, 2, "unchanged files should not be opened again")
    }

    func testUsageIndependentSessionsAndProviderAggregation() throws {
        let f = try UsageFixture()
        let a = f.file("one", codex: true), b = f.file("two", codex: true)
        let c = f.file("one"), d = f.file("two")
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.count(20) + "\n", to: a)
        try f.write(f.count(7) + "\n", to: b)
        try f.write(f.row(3) + "\n" + f.row(4, model: "qwen3") + "\n", to: c)
        try f.write(f.row(5) + "\n" + f.row(6, model: "qwen3") + "\n", to: d)
        XCTAssertEqual(f.totals(reader.capture(now: f.now)), ["codex": 27, "claude": 8, "alibaba": 10])
        f.advance()
        try f.append(f.count(18) + "\n" + f.count(22) + "\n" + f.count(22) + "\n", to: a)
        try f.append(f.count(9) + "\n", to: b)
        try f.append(f.row(3) + "\n" + f.row(4, model: "qwen3") + "\n", to: c)
        try f.append(f.row(5) + "\n" + f.row(6, model: "qwen3") + "\n", to: d)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(f.totals(value), ["codex": 31, "claude": 16, "alibaba": 20])
        f.assertFullMatch(value)
    }

    func testUsagePartialTailCompletesWithoutNewline() throws {
        let f = try UsageFixture(), file = f.file("partial")
        let reader = MacActivityMetadata(home: f.home)
        let row = f.row(4)
        let split = row.index(row.startIndex, offsetBy: 12)
        try f.write(f.row(3) + "\n" + String(row[..<split]), to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        f.advance()
        try f.append(String(row[split...]), to: file)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 7)
        f.assertFullMatch(value)
    }

    func testUsageProvisionalTailCommitsOnlyOnce() throws {
        let f = try UsageFixture(), file = f.file("tail")
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.row(3) + "\n" + f.row(4), to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 7)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 7)
        XCTAssertEqual(reader.bytesRead, 0)
        f.advance()
        try f.append("\n" + f.row(5) + "\n", to: file)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 12)
        f.assertFullMatch(value)
    }

    func testUsageSameNameSizeAndMtimeReplacement() throws {
        let f = try UsageFixture(), file = f.file("replace")
        let reader = MacActivityMetadata(home: f.home)
        let original = f.row(3) + "\n", replacement = f.row(8) + "\n"
        try f.write(original, to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        let manager = FileManager.default
        let before = try manager.attributesOfItem(atPath: file.path)
        let tmp = file.appendingPathExtension("tmp")
        try f.write(replacement, to: tmp)
        try manager.setAttributes([.modificationDate: try XCTUnwrap(before[.modificationDate] as? Date)], ofItemAtPath: tmp.path)
        try manager.removeItem(at: file)
        try manager.moveItem(at: tmp, to: file)
        let after = try manager.attributesOfItem(atPath: file.path)
        XCTAssertEqual(before[.size] as? NSNumber, after[.size] as? NSNumber)
        XCTAssertEqual(before[.modificationDate] as? Date, after[.modificationDate] as? Date)
        XCTAssertNotEqual(before[.systemFileNumber] as? NSNumber, after[.systemFileNumber] as? NSNumber)
        f.advance()
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 8)
        f.assertFullMatch(value)
    }

    func testUsageTruncateAndRegrowSameFile() throws {
        let f = try UsageFixture(), file = f.file("regrow")
        let reader = MacActivityMetadata(home: f.home)
        let original = f.row(3) + "\n" + f.row(4) + "\n"
        try f.write(original, to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 7)
        let inode = try FileManager.default.attributesOfItem(atPath: file.path)[.systemFileNumber] as? NSNumber
        f.advance()
        let replacement = f.row(8) + "\n" + f.row(9) + "\n" + f.row(10) + "\n"
        XCTAssertGreaterThan(replacement.utf8.count, original.utf8.count)
        let handle = try FileHandle(forWritingTo: file)
        try handle.truncate(atOffset: 0)
        try handle.write(contentsOf: Data(replacement.utf8))
        try handle.close()
        try f.touch(file)
        XCTAssertEqual(try FileManager.default.attributesOfItem(atPath: file.path)[.systemFileNumber] as? NSNumber, inode)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 27)
        f.assertFullMatch(value)
    }

    func testUsageMidnightAndDeletedSession() throws {
        let f = try UsageFixture(), a = f.file("keep"), b = f.file("delete")
        let midnight = Calendar.current.startOfDay(for: Date())
        f.now = midnight.addingTimeInterval(-3)
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.row(13) + "\n", to: a)
        try f.write(f.row(21, model: "qwen3") + "\n", to: b)
        XCTAssertEqual(f.totals(reader.capture(now: f.now)), ["claude": 13, "codex": 0, "alibaba": 21])
        f.now = midnight.addingTimeInterval(1)
        let reset = reader.capture(now: f.now)
        XCTAssertEqual(f.totals(reset), ["claude": 0, "codex": 0, "alibaba": 0])
        XCTAssertEqual(reset.claude.state, "working")
        XCTAssertEqual(reset.claude.ageSeconds, 4)
        f.advance()
        try f.append(f.row(4) + "\n", to: a)
        try f.append(f.row(5, model: "qwen3") + "\n", to: b)
        XCTAssertEqual(f.totals(reader.capture(now: f.now)), ["claude": 4, "codex": 0, "alibaba": 5])
        f.advance()
        try FileManager.default.removeItem(at: b)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(f.totals(value), ["claude": 4, "codex": 0])
        XCTAssertEqual(value.claude.state, "working")
        XCTAssertNil(value.domestic)
        f.assertFullMatch(value)
    }

    func testUsageTemporaryOpenAndReadErrorsRetainLastSuccess() throws {
        let f = try UsageFixture(), a = f.file("unavailable"), b = f.file("healthy")
        var failure = 0
        let reader = MacActivityMetadata(home: f.home, openFile: { url in
            if url.lastPathComponent == a.lastPathComponent {
                if failure == 1 { throw CocoaError(.fileReadNoPermission) }
                // An open regular file whose descriptor rejects reads.
                if failure == 2 { return try FileHandle(forWritingTo: url) }
            }
            return try FileHandle(forReadingFrom: url)
        })
        try f.write(f.row(3) + "\n", to: a)
        try f.write(f.row(7) + "\n", to: b)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 10)
        f.advance(); failure = 1
        try f.append(f.row(4) + "\n", to: a)
        try f.append(f.row(2) + "\n", to: b)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 12)
        f.advance(); failure = 2
        try f.append(f.row(5) + "\n", to: a)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 12)
        f.advance(); failure = 0
        try f.append(f.row(6) + "\n", to: a)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 27)
        f.assertFullMatch(value)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 27)
        XCTAssertEqual(reader.bytesRead, 0)
    }

    func testUsageFailureAfterFirstBlockDoesNotCommitPartialScan() throws {
        let f = try UsageFixture(), file = f.file("mid-read")
        var interrupt = false, delivered = 0
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            if interrupt && delivered >= 65536 { throw CocoaError(.fileReadUnknown) }
            let bytes = try handle.read(upToCount: count)
            if interrupt { delivered += bytes?.count ?? 0 }
            return bytes
        })
        try f.write(f.row(10) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 10)
        f.advance()
        let appended = f.row(4) + "\n" + String(repeating: "x", count: 68_000) + "\n" + f.row(6)
        try f.append(appended, to: file)
        interrupt = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 10)
        XCTAssertGreaterThanOrEqual(delivered, 65536)
        XCTAssertLessThan(delivered, appended.utf8.count)
        XCTAssertEqual(reader.bytesRead, delivered)
        f.advance()
        interrupt = false
        let recovered = reader.capture(now: f.now)
        XCTAssertEqual(recovered.claude.tokensToday, 20)
        f.assertFullMatch(recovered)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 20)
        XCTAssertEqual(reader.bytesRead, 0)

        // A failed rebuild must not commit records from the rewritten file either.
        f.advance()
        let rewritten = f.row(5) + "\n" + String(repeating: "x", count: 70_000) + "\n"
        let handle = try FileHandle(forWritingTo: file)
        try handle.truncate(atOffset: 0)
        try handle.write(contentsOf: Data(rewritten.utf8))
        try handle.close()
        try f.touch(file)
        delivered = 0; interrupt = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 20)
        XCTAssertGreaterThanOrEqual(delivered, 65536)
        XCTAssertLessThan(delivered, rewritten.utf8.count)
        f.advance()
        interrupt = false
        let rebuilt = reader.capture(now: f.now)
        XCTAssertEqual(rebuilt.claude.tokensToday, 5)
        f.assertFullMatch(rebuilt)
    }

    func testUsageRetryDoesNotCarryYesterdayOrRetainDeletedFile() throws {
        let f = try UsageFixture(), file = f.file("next-day")
        let midnight = Calendar.current.startOfDay(for: Date())
        var blocked = false
        let reader = MacActivityMetadata(home: f.home, openFile: { url in
            if blocked { throw CocoaError(.fileReadNoPermission) }
            return try FileHandle(forReadingFrom: url)
        })
        f.now = midnight.addingTimeInterval(-10)
        try f.write(f.row(9) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.advance(); blocked = true
        try f.touch(file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.now = midnight.addingTimeInterval(1)
        try f.append(f.row(4) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 0)
        f.advance(); blocked = false
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 4)
        f.advance(); blocked = true
        try f.touch(file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 4)
        f.advance()
        try FileManager.default.removeItem(at: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 0)
    }

    func testUsageFileRemovedAfterEnumerationIsNotCounted() throws {
        let f = try UsageFixture(), old = f.file("vanish"), other = f.file("other")
        var removeBeforeOpen = false, removed = false
        let reader = MacActivityMetadata(home: f.home, openFile: { url in
            if removeBeforeOpen, url.lastPathComponent == old.lastPathComponent {
                try FileManager.default.removeItem(at: url)
                removed = true
            }
            return try FileHandle(forReadingFrom: url)
        })
        try f.write(f.row(9) + "\n", to: old)
        try f.write(f.row(3) + "\n", to: other)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 12)
        f.advance()
        try f.append(f.row(1) + "\n", to: old)
        removeBeforeOpen = true
        let updated = reader.capture(now: f.now)
        XCTAssertTrue(removed)
        XCTAssertEqual(updated.claude.tokensToday, 3)
        f.assertFullMatch(updated)
    }

    func testUsageFileRemovedDuringReadIsNotRetained() throws {
        let f = try UsageFixture(), file = f.file("removed-during-read")
        var remove = false, removed = false
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            if remove, count > 64 {
                remove = false
                let writer = try FileHandle(forWritingTo: file)
                try writer.truncate(atOffset: 0)
                try writer.close()
                try FileManager.default.removeItem(at: file)
                removed = true
            }
            return try handle.read(upToCount: count)
        })
        try f.write(f.row(9) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.advance()
        try f.append(f.row(1) + "\n", to: file)
        remove = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 0)
        XCTAssertTrue(removed)
    }

    func testUsageMovedDirectoryDoesNotPublishDetachedLog() throws {
        let f = try UsageFixture()
        let directory = f.file("one").deletingLastPathComponent().appendingPathComponent("moving")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        let file = directory.appendingPathComponent("session.jsonl")
        var move = false, moved = false
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if move, count > 64 {
                move = false
                try FileManager.default.moveItem(at: directory, to: f.home.appendingPathComponent("outside"))
                moved = true
            }
            return bytes
        })
        try f.write(f.row(9) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.advance()
        try f.append(f.row(1) + "\n", to: file)
        move = true
        let observed = reader.capture(now: f.now)
        XCTAssertTrue(moved)
        XCTAssertEqual(observed.claude.tokensToday, 0)
        f.assertFullMatch(observed)
    }

    func testUsageReplacementDuringReadKeepsPreviousUntilNewFileSucceeds() throws {
        let f = try UsageFixture(), file = f.file("rotating"), replacement = file.appendingPathExtension("tmp")
        var replace = false, replaced = false, block = false, rotateAtOpen = false
        let reader = MacActivityMetadata(home: f.home, openFile: { url in
            if block { throw CocoaError(.fileReadNoPermission) }
            if rotateAtOpen {
                rotateAtOpen = false
                try FileManager.default.removeItem(at: url)
                XCTAssertEqual(rename(replacement.path, url.path), 0)
                throw CocoaError(.fileReadNoSuchFile)
            }
            return try FileHandle(forReadingFrom: url)
        }, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if replace, count > 64 {
                replace = false
                XCTAssertEqual(rename(replacement.path, file.path), 0)
                replaced = true
            }
            return bytes
        })
        try f.write(f.row(9) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.advance()
        try f.write(f.row(6) + "\n", to: replacement)
        try f.append(f.row(1) + "\n", to: file)
        replace = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        XCTAssertTrue(replaced)
        f.advance(); block = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.advance(); block = false
        let recovered = reader.capture(now: f.now)
        XCTAssertEqual(recovered.claude.tokensToday, 6)
        f.assertFullMatch(recovered)
        f.advance()
        try f.append(f.row(2) + "\n", to: file)
        try f.write(f.row(8) + "\n", to: replacement)
        rotateAtOpen = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 6)
        XCTAssertFalse(rotateAtOpen)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 8)
    }

    func testUsageLegacyUTF8BOMAndCRLF() throws {
        let f = try UsageFixture(), claude = f.file("legacy"), codex = f.file("legacy", codex: true)
        let reader = MacActivityMetadata(home: f.home)
        try f.write("\u{FEFF}" + f.row(3) + "\r\n", to: claude)
        try f.write("\u{FEFF}" + f.count(15) + "\r\n", to: codex)
        let initial = reader.capture(now: f.now)
        XCTAssertEqual(initial.claude.tokensToday, 3)
        XCTAssertEqual(initial.codex.tokensToday, 15)
        f.advance()
        try f.append(f.row(4) + "\r\n" + f.row(5), to: claude)
        try f.append(f.count(12) + "\r\n" + f.count(21), to: codex)
        let current = reader.capture(now: f.now)
        XCTAssertEqual(current.claude.tokensToday, 12)
        XCTAssertEqual(current.codex.tokensToday, 21)
        f.assertFullMatch(current)
        f.advance()
        try f.append("\r\n", to: claude)
        try f.append("\r\n", to: codex)
        let committed = reader.capture(now: f.now)
        XCTAssertEqual(committed.claude.tokensToday, 12)
        XCTAssertEqual(committed.codex.tokensToday, 21)
    }

    func testUsageRegrowthChecksInteriorAndReconcilesUnprobedChanges() throws {
        let f = try UsageFixture(), sampled = f.file("middle"), unsampled = f.file("unprobed")
        let reader = MacActivityMetadata(home: f.home)
        let prefix = String(repeating: "x", count: 512) + "\n", row = f.row(3) + "\n"
        let middleSuffix = String(repeating: "y", count: prefix.utf8.count + row.utf8.count - 16) + "\n"
        let offCenterSuffix = String(repeating: "z", count: 4096) + "\n"
        try f.write(prefix + row + middleSuffix, to: sampled)
        try f.write(prefix + row + offCenterSuffix, to: unsampled)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 6)
        f.advance()
        // The original first and last bytes are identical; only the middle
        // usage value changes before the new suffix is appended.
        func rewrite(_ file: URL, _ text: String) throws {
            let handle = try FileHandle(forWritingTo: file)
            defer { try? handle.close() }
            try handle.truncate(atOffset: 0)
            try handle.write(contentsOf: Data(text.utf8))
            try f.touch(file)
        }
        try rewrite(sampled, prefix + f.row(8) + "\n" + middleSuffix + f.row(4) + "\n")
        // The second rewrite also preserves the sampled midpoint.
        try rewrite(unsampled, prefix + f.row(9, model: "claude-test") + "\n" + offCenterSuffix + f.row(5) + "\n")
        let updated = reader.capture(now: f.now)
        // 12 from the recognized middle rewrite and 8 from the second file,
        // whose internal change is beyond the bounded sample positions.
        XCTAssertEqual(updated.claude.tokensToday, 20)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 20)
        XCTAssertEqual(reader.bytesRead, 0)
        f.now = f.now.addingTimeInterval(114)
        let reconciled = reader.capture(now: f.now)
        XCTAssertEqual(reconciled.claude.tokensToday, 26)
        f.assertFullMatch(reconciled)
    }

    func testUsageConcurrentRewriteKeepsLastSuccessfulCheckpoint() throws {
        let f = try UsageFixture(), file = f.file("concurrent")
        var rewrite: (() throws -> Void)?, changed = false
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if let pending = rewrite, count > 64 {
                rewrite = nil
                try pending()
                changed = true
            }
            return bytes
        })
        let padding = String(repeating: "x", count: 1024) + "\n"
        try f.write(padding + f.row(3) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        f.advance()
        try f.append(f.row(4) + "\n", to: file)
        rewrite = {
            let handle = try FileHandle(forWritingTo: file)
            defer { try? handle.close() }
            try handle.truncate(atOffset: 0)
            try handle.write(contentsOf: Data((padding + padding + f.row(9) + "\n").utf8))
            try f.touch(file)
        }
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        XCTAssertTrue(changed, "the rewrite must occur after reading the body and before verification")
        f.advance()
        let updated = reader.capture(now: f.now)
        XCTAssertEqual(updated.claude.tokensToday, 9)
        f.assertFullMatch(updated)
    }

    func testUsageRewriteDuringSecondVerificationIsNotAcceptedAsGrowth() throws {
        let f = try UsageFixture(), file = f.file("rewrite-during-verification")
        var interleave = false, appended = false, probes = 0, rewritten = false
        let padding = String(repeating: "x", count: 1024) + "\n"
        var appendRow = "", replacement = ""
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if interleave, !appended, count > 64 {
                try f.append(appendRow, to: file); appended = true
            } else if interleave, appended, !rewritten, count == 64 {
                probes += 1
                if probes == 6 {
                    let writer = try FileHandle(forWritingTo: file)
                    try writer.truncate(atOffset: 0)
                    try writer.write(contentsOf: Data(replacement.utf8))
                    try writer.close()
                    try f.touch(file)
                    rewritten = true
                }
            }
            return bytes
        })
        try f.write(padding + f.row(3) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        f.advance()
        try f.append(f.row(4) + "\n", to: file)
        appendRow = f.row(5) + "\n"
        replacement = String(repeating: "y", count: 2048) + "\n" + f.row(9) + "\n"
        interleave = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        XCTAssertTrue(appended && rewritten)
        f.advance()
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
    }

    func testUsageConcurrentAppendPublishesVerifiedPrefixWithoutRetryingWholeFile() throws {
        let f = try UsageFixture(), file = f.file("concurrent-append")
        var append: String?
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if let row = append, count > 64 {
                append = nil
                try f.append(row, to: file)
            }
            return bytes
        })
        try f.write(String(repeating: "x", count: 80_000) + "\n" + f.row(3) + "\n", to: file)
        let first = f.row(4) + "\n", second = f.row(5) + "\n"
        append = first
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        XCTAssertNil(append)
        f.advance()
        append = second
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 7)
        XCTAssertNil(append)
        XCTAssertLessThanOrEqual(reader.bytesRead, first.utf8.count + 768)
        f.advance()
        let updated = reader.capture(now: f.now)
        XCTAssertEqual(updated.claude.tokensToday, 12)
        XCTAssertLessThanOrEqual(reader.bytesRead, second.utf8.count + 384)
        f.assertFullMatch(updated)
    }

    func testUsageYesterdayActivityExpiresWithoutRepeatedFullReads() throws {
        let f = try UsageFixture(), file = f.file("midnight-activity")
        let midnight = Calendar.current.startOfDay(for: Date())
        f.now = midnight.addingTimeInterval(-5)
        let reader = MacActivityMetadata(home: f.home)
        try f.write(String(repeating: "x", count: 80_000) + "\n"
                    + f.row(5, model: "deepseek-chat", at: midnight.addingTimeInterval(-890)) + "\n"
                    + f.row(6, model: "qwen3", at: midnight.addingTimeInterval(-880)) + "\n",
                    to: file)
        f.now = midnight
        let initial = reader.capture(now: f.now)
        XCTAssertEqual(initial.domestic?.providers?.count, 2)
        XCTAssertGreaterThan(reader.bytesRead, 80_000)
        f.now = midnight.addingTimeInterval(12)
        let firstExpired = reader.capture(now: f.now)
        XCTAssertNil(firstExpired.domestic?.providers?["deepseek"])
        XCTAssertEqual(firstExpired.domestic?.providers?["alibaba"]?.tokensToday, 0)
        XCTAssertEqual(reader.bytesRead, 0)
        f.now = midnight.addingTimeInterval(24)
        let addition = f.row(7, model: "deepseek-chat") + "\n"
        try f.append(addition, to: file)
        let secondExpired = reader.capture(now: f.now)
        XCTAssertNil(secondExpired.domestic?.providers?["alibaba"])
        XCTAssertEqual(secondExpired.domestic?.providers?["deepseek"]?.tokensToday, 7)
        XCTAssertLessThanOrEqual(reader.bytesRead, addition.utf8.count + 384)
        f.assertFullMatch(secondExpired)
    }

    func testUsageCodexYesterdayStartKeepsRenewedActivity() throws {
        let f = try UsageFixture(), file = f.file("overnight-task", codex: true)
        let midnight = Calendar.current.startOfDay(for: Date())
        f.now = midnight.addingTimeInterval(-600)
        try f.write(f.event("task_started") + "\n" + f.count(10) + "\n", to: file)
        let reader = MacActivityMetadata(home: f.home)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "working")
        f.now = midnight.addingTimeInterval(270)
        try f.append(f.count(20) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "working")
        f.now = midnight.addingTimeInterval(365)
        let renewed = reader.capture(now: f.now)
        XCTAssertEqual(renewed.codex.state, "working")
        XCTAssertEqual(renewed.codex.ageSeconds, 95)
        XCTAssertEqual(renewed.codex.tokensToday, 20)
        XCTAssertEqual(reader.bytesRead, 0)
        f.assertFullMatch(renewed)
    }

    func testUsageCodexExpiredCompletionDoesNotReviveFromTokens() throws {
        let f = try UsageFixture(), file = f.file("overnight-finished", codex: true)
        let midnight = Calendar.current.startOfDay(for: Date())
        f.now = midnight.addingTimeInterval(-120)
        try f.write(f.event("task_complete") + "\n", to: file)
        let reader = MacActivityMetadata(home: f.home)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "idle")
        f.now = midnight.addingTimeInterval(775)
        try f.append(f.count(20) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "idle")
        f.now = midnight.addingTimeInterval(785)
        let expired = reader.capture(now: f.now)
        XCTAssertEqual(expired.codex.state, "offline")
        XCTAssertEqual(expired.codex.tokensToday, 20)
        XCTAssertEqual(reader.bytesRead, 0)
        f.advance()
        try f.write(f.count(7) + "\n", to: f.file("other-codex", codex: true))
        let other = reader.capture(now: f.now)
        XCTAssertEqual(other.codex.state, "working")
        XCTAssertEqual(other.codex.tokensToday, 27)
    }
}

extension ActivitySamplingTests {
    func testUsageAppendPreservesCodexSessionLifecycleAndSubagentIdentity() throws {
        let f = try UsageFixture(), main = f.file("main", codex: true), child = f.file("child", codex: true)
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.event("task_started") + "\n" + f.count(20) + "\n", to: main)
        try f.write(#"{"type":"session_meta","payload":{"source":{"subagent":{}}}}"# + "\n" + f.count(3) + "\n", to: child)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "working")
        f.advance()
        try f.append(f.event("task_complete") + "\n" + f.count(4) + "\n", to: child)
        let working = reader.capture(now: f.now)
        XCTAssertEqual(working.codex.state, "working")
        XCTAssertEqual(working.codex.completionAt, 0)
        XCTAssertEqual(working.codex.tokensToday, 24)
        f.assertFullMatch(working)
        f.advance()
        try f.append(f.event("task_complete") + "\n" + f.count(22), to: main)
        let completed = reader.capture(now: f.now)
        XCTAssertEqual(completed.codex.state, "idle")
        XCTAssertEqual(completed.codex.completionAt, Int64(f.now.timeIntervalSince1970))
        XCTAssertEqual(completed.codex.tokensToday, 26)
        f.assertFullMatch(completed)
    }

    func testUsageCodexCompletionConfirmsSessionIdentityAfterRegrowth() throws {
        let f = try UsageFixture(), file = f.file("rewritten-identity", codex: true)
        let reader = MacActivityMetadata(home: f.home)
        let before = String(repeating: "x", count: 1024) + "\n"
        let after = "\n" + f.event("task_started") + "\n" + f.count(10) + "\n" + String(repeating: "y", count: 4096) + "\n"
        func meta(_ source: String) -> String {
            #"{"type":"session_meta","payload":{"source":"\#(source)"}}"#
        }
        try f.write(before + meta("terminal") + after, to: file)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "working")
        f.advance()
        // Identity is replaced outside all probe ranges, with unchanged
        // inode and file bytes at the probes. Completion needs stronger proof.
        let writer = try FileHandle(forWritingTo: file)
        try writer.truncate(atOffset: 0)
        try writer.write(contentsOf: Data((before + meta("subagent") + after + f.event("task_complete") + "\n").utf8))
        try writer.close()
        try f.touch(file)
        let captured = reader.capture(now: f.now)
        XCTAssertEqual(captured.codex.tokensToday, 10)
        XCTAssertEqual(captured.codex.completionAt, 0)
        f.assertFullMatch(captured)
    }

    func testUsageCodexCompletionRequiresASealedRecord() throws {
        let f = try UsageFixture(), file = f.file("provisional-completion", codex: true)
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.event("task_started") + "\n" + f.count(3) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).codex.state, "working")
        f.advance()
        try f.append(f.event("task_complete"), to: file)
        let provisional = reader.capture(now: f.now)
        XCTAssertEqual(provisional.codex.completionAt, 0)
        XCTAssertEqual(provisional.codex.state, "working")
        f.advance()
        try f.append("broken\n" + f.count(7), to: file)
        let unaffected = reader.capture(now: f.now)
        XCTAssertEqual(unaffected.codex.completionAt, 0)
        XCTAssertEqual(unaffected.codex.tokensToday, 7)
        f.advance()
        try f.append("\n" + f.event("task_complete") + "\n", to: file)
        let finished = reader.capture(now: f.now)
        XCTAssertEqual(finished.codex.completionAt, Int64(f.now.timeIntervalSince1970))
        XCTAssertEqual(finished.codex.state, "idle")
    }

    func testUsageCodexCompletionDefersDuringGrowthButUsageUpdates() throws {
        let f = try UsageFixture(), file = f.file("completing", codex: true)
        var append: [String] = []
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if !append.isEmpty, count == 65536 {
                try f.append(append.removeFirst(), to: file)
            }
            return bytes
        })
        try f.write(String(repeating: "x", count: 80_000) + "\n" + f.event("task_started") + "\n" + f.count(3) + "\n", to: file)
        let signals = MacActivitySignals()
        let initial = reader.capture(now: f.now).codex
        XCTAssertEqual(initial.tokensToday, 3)
        _ = signals.apply("codex", raw: initial, now: f.now)
        f.advance()
        let completionAt = Int64(f.now.timeIntervalSince1970)
        try f.append(f.event("task_complete") + "\n" + f.count(15) + "\n", to: file)
        append = [f.count(20) + "\n", f.count(22) + "\n"]
        let confirming = reader.capture(now: f.now)
        XCTAssertTrue(append.isEmpty, "the file must grow during both complete revalidations")
        XCTAssertEqual(confirming.codex.tokensToday, 20)
        XCTAssertEqual(confirming.codex.completionAt, 0)
        XCTAssertFalse(signals.apply("codex", raw: confirming.codex, now: f.now).completionActive)
        f.advance()
        let confirmed = reader.capture(now: f.now)
        XCTAssertEqual(confirmed.codex.tokensToday, 22)
        XCTAssertEqual(confirmed.codex.completionAt, completionAt)
        let display = MacDisplayPolicy.displayCodexState(signals.apply("codex", raw: confirmed.codex, now: f.now),
                                                         epoch: Int64(f.now.timeIntervalSince1970))
        XCTAssertTrue(display.completionActive, "revalidation should happen inside the display window")
    }

    func testUsageCodexOneConcurrentAppendDoesNotMissAsyncDisplayWindow() throws {
        let f = try UsageFixture(), file = f.file("async-completion", codex: true)
        let queue = DispatchQueue(label: "completion-window-fixture")
        var append: String?
        let metadata = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if let row = append, count == 65536 {
                append = nil
                try f.append(row, to: file)
            }
            return bytes
        })
        let sampler = MacActivitySampler(queue: queue, scan: { metadata.capture(now: $0) })
        let signals = MacActivitySignals()
        try f.write(String(repeating: "x", count: 80_000) + "\n"
                    + f.event("task_started") + "\n" + f.count(3) + "\n", to: file)
        _ = sampler.capture(now: f.now); queue.sync {}
        _ = signals.apply("codex", raw: sampler.capture(now: f.now).codex, now: f.now)
        f.now = f.now.addingTimeInterval(1)
        let completedAt = Int64(f.now.timeIntervalSince1970)
        try f.append(f.event("task_complete") + "\n" + f.count(15) + "\n", to: file)
        append = f.count(20) + "\n"
        f.now = f.now.addingTimeInterval(5)
        XCTAssertEqual(sampler.capture(now: f.now).codex.completionAt, 0)
        queue.sync {}
        XCTAssertNil(append)
        f.now = f.now.addingTimeInterval(2)
        let raw = sampler.capture(now: f.now).codex
        let displayed = MacDisplayPolicy.displayCodexState(signals.apply("codex", raw: raw, now: f.now),
                                                           epoch: Int64(f.now.timeIntervalSince1970))
        XCTAssertEqual(displayed.completionAt, completedAt)
        XCTAssertTrue(displayed.completionActive)
        XCTAssertEqual(displayed.tokensToday, 20)
    }

    func testUsageOldCodexCompletionDoesNotForceNewFullReads() throws {
        let f = try UsageFixture(), file = f.file("old-completion", codex: true)
        let midnight = Calendar.current.startOfDay(for: Date())
        f.now = midnight.addingTimeInterval(-3600)
        let previous = f.event("task_complete") + "\n"
        f.now = midnight.addingTimeInterval(120)
        var append: String? = f.count(4) + "\n"
        let reader = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if let row = append, count == 65536 {
                append = nil
                try f.append(row, to: file)
            }
            return bytes
        })
        try f.write(String(repeating: "x", count: 80_000) + "\n" + previous + f.count(3) + "\n", to: file)
        let first = reader.capture(now: f.now)
        XCTAssertNil(append)
        XCTAssertEqual(first.codex.completionAt, 0)
        XCTAssertEqual(first.codex.tokensToday, 3)
        f.advance()
        let following = reader.capture(now: f.now)
        XCTAssertEqual(following.codex.tokensToday, 4)
        XCTAssertEqual(following.codex.completionAt, 0)
        XCTAssertLessThan(reader.bytesRead, 1000)
    }

    func testUsageLateCodexConfirmationDoesNotRereadOrWakeDisplay() throws {
        let f = try UsageFixture(), file = f.file("late-completion", codex: true)
        let queue = DispatchQueue(label: "expired-completion-fixture")
        var appends: [String] = []
        let metadata = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if !appends.isEmpty, count == 65536 { try f.append(appends.removeFirst(), to: file) }
            return bytes
        })
        let sampler = MacActivitySampler(queue: queue, scan: { metadata.capture(now: $0) })
        let signals = MacActivitySignals()
        try f.write(String(repeating: "x", count: 80_000) + "\n"
                    + f.event("task_started") + "\n" + f.count(3) + "\n", to: file)
        _ = sampler.capture(now: f.now); queue.sync {}
        _ = signals.apply("codex", raw: sampler.capture(now: f.now).codex, now: f.now)
        let start = f.now
        f.now = start.addingTimeInterval(0.9)
        try f.append(f.event("task_complete", fractional: true) + "\n" + f.count(15) + "\n", to: file)
        f.now = start.addingTimeInterval(6.1)
        appends = [f.count(20) + "\n", f.count(22) + "\n"]
        _ = sampler.capture(now: f.now); queue.sync {}
        XCTAssertTrue(appends.isEmpty)
        XCTAssertEqual(sampler.capture(now: f.now).codex.completionAt, 0)
        f.now = start.addingTimeInterval(12.1)
        _ = sampler.capture(now: f.now); queue.sync {}
        XCTAssertLessThan(metadata.bytesRead, 1000, "expired display event must not force an early full reread")
        XCTAssertEqual(sampler.capture(now: f.now).codex.tokensToday, 22)
        f.advance()
        try f.touch(file) // A normal metadata change requires a stable full scan.
        _ = sampler.capture(now: f.now); queue.sync {}
        XCTAssertGreaterThan(metadata.bytesRead, 80_000)
        let raw = sampler.capture(now: f.now).codex
        let displayed = MacDisplayPolicy.displayCodexState(signals.apply("codex", raw: raw, now: f.now),
                                                           epoch: Int64(f.now.timeIntervalSince1970))
        XCTAssertEqual(displayed.tokensToday, 22)
        XCTAssertEqual(displayed.completionSequence, 0, "an expired event must not wake the screen saver")
        XCTAssertFalse(displayed.completionActive)
    }

    func testUsageSlowVerificationDoesNotRepeatFullReadAfterDisplayDeadline() throws {
        let f = try UsageFixture(), file = f.file("slow-verification", codex: true)
        var uptime: TimeInterval = 100, append: String?, countFullBlocks = false, fullBlocks = 0
        let metadata = MacActivityMetadata(home: f.home, readChunk: { handle, count in
            let bytes = try handle.read(upToCount: count)
            if countFullBlocks && count == 65536 {
                fullBlocks += 1
                if let row = append {
                    append = nil
                    try f.append(row, to: file)
                    uptime += 8 // This full scan runs past the original alert window.
                }
            }
            return bytes
        }, uptime: { uptime })
        try f.write(String(repeating: "x", count: 80_000) + "\n"
                    + f.event("task_started") + "\n" + f.count(3) + "\n", to: file)
        XCTAssertEqual(metadata.capture(now: f.now).codex.tokensToday, 3)
        f.now = f.now.addingTimeInterval(1)
        try f.append(f.event("task_complete") + "\n" + f.count(15) + "\n", to: file)
        append = f.count(20) + "\n"
        countFullBlocks = true
        f.now = f.now.addingTimeInterval(5)
        let sample = metadata.capture(now: f.now)
        XCTAssertNil(append)
        XCTAssertEqual(fullBlocks, 1)
        XCTAssertEqual(sample.codex.tokensToday, 15)
        XCTAssertEqual(sample.codex.completionAt, 0)
    }

    func testUsageOversizedTailDoesNotHideNextRecord() throws {
        let f = try UsageFixture(), file = f.file("oversized")
        let reader = MacActivityMetadata(home: f.home)
        try f.write(f.row(3) + "\n" + String(repeating: "x", count: 2_000_001), to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 3)
        f.advance()
        let append = "suffix\n" + f.row(5) + "\n"
        try f.append(append, to: file)
        let value = reader.capture(now: f.now)
        XCTAssertEqual(value.claude.tokensToday, 8)
        XCTAssertLessThanOrEqual(reader.bytesRead, append.utf8.count + 512)
        f.assertFullMatch(value)
    }
}
