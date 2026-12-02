import XCTest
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
        func event(_ type: String) -> String {
            """
            {"timestamp":"\(formatter.string(from: now))","payload":{"type":"\(type)"}}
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
        let reader = MacActivityMetadata(home: f.home)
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
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 9)
        f.now = midnight.addingTimeInterval(1)
        try f.append(f.row(4) + "\n", to: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 0)
        f.advance(); blocked = false
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 4)
        f.advance(); blocked = true
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 4)
        f.advance()
        try FileManager.default.removeItem(at: file)
        XCTAssertEqual(reader.capture(now: f.now).claude.tokensToday, 0)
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
