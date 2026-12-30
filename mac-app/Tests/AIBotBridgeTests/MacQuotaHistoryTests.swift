import XCTest
@testable import AIBotBridge

final class MacQuotaHistoryTests: XCTestCase {
    private let account = String(repeating: "a", count: 64)
    private let midnight = Date(timeIntervalSince1970: 1_792_425_600) // 2026-10-20, Asia/Shanghai
    private func row(_ seconds: Double, _ used: Double, reset: Double = 604800,
                     account: String? = String(repeating: "a", count: 64)) -> MacQuotaHistory.Observation {
        .init(at: midnight.addingTimeInterval(seconds), plan: "pro", weekly: used,
              reset: midnight.addingTimeInterval(reset), account: account)
    }
    private func day(_ rows: [MacQuotaHistory.Observation], now: Double = 1000) -> MacQuotaTrend.Day {
        MacQuotaHistory.build(rows, now: midnight.addingTimeInterval(now)).days.last!
    }
    private func quota(_ used: Double = 20, at: Date, stale: Bool = false) -> ProviderQuotaSnapshot {
        .init(provider: "codex", plan: "pro", primaryPercent: nil, primaryResetsAt: nil,
              weeklyPercent: used, weeklyResetsAt: midnight.addingTimeInterval(604800),
              resetCreditsAvailable: 3, resetCreditExpiresAt: [], updatedAt: at, stale: stale,
              weeklyWindowSeconds: 604800)
    }
    func testOldWindowReplayAfterResetIsNotASecondReset() {
        let old = row(10, 32), zero = row(130, 0, reset: 700000)
        let rows = [old, zero, row(250, 0, reset: 700120), row(370, 32),
                    row(490, 32), row(610, 0, reset: 700120), row(730, 73, reset: 700120)]
        let yesterday = MacQuotaHistory.build(rows, now: midnight.addingTimeInterval(86500)).days[5]
        XCTAssertEqual(yesterday.used, 73)
        XCTAssertEqual(yesterday.resets, 1)
        XCTAssertTrue(yesterday.partial)
        XCTAssertEqual(yesterday.samples, rows.count)
        XCTAssertEqual(day([old, zero, row(250, 32), row(370, 5, reset: 700000)]).used, 5)
    }

    func testReplayRequiresMatchingAccountAndOldWindow() {
        let old = row(10, 32), zero = row(130, 0, reset: 700000)
        XCTAssertEqual(day([old, zero, row(250, 32, reset: 700000)]).used, 32)
        XCTAssertEqual(day([old, zero, row(250, 32), row(370, 80, reset: 700000),
                            row(490, 0, reset: 800000), row(610, 25, reset: 800000)]).used, 105)
        XCTAssertEqual(day([old, zero, row(250, 32, account: "other"), row(370, 5, reset: 700000)]).used, 0)
        XCTAssertEqual(day([old, zero, row(250, 33), row(370, 0, reset: 800000)]).resets, 2)
    }

    func testUnknownHistoryIsNotZeroAndOnlyObservedGrowthIsCounted() {
        let empty = MacQuotaHistory.build([], now: midnight)
        XCTAssertEqual(empty.days.count, 7)
        XCTAssertTrue(empty.days.allSatisfy { $0.used == nil && $0.partial })
        XCTAssertNil(day([row(10, 20)]).used)
        XCTAssertEqual(day([row(10, 20), row(130, 20)]).used, 0)
        XCTAssertEqual(day([row(10, 20), row(130, 23)]).used, 3)
        XCTAssertTrue(day([row(10, 20), row(130, 23)]).partial)
    }
    func testResetsCorrectionsAndAccountChangesDoNotInventUsage() {
        XCTAssertEqual(day([row(10, 80, reset: 100), row(130, 2, reset: 604900)]).used, 2)
        XCTAssertEqual(day([row(10, 80), row(130, 2, reset: 700000)]).used, 2)
        XCTAssertNil(day([row(10, 80), row(130, 2)]).used) // correction without reset evidence
        XCTAssertNil(day([row(10, 20), row(130, 40, account: String(repeating: "b", count: 64))]).used)
        XCTAssertTrue(day([row(10, 20, account: nil), row(130, 22, account: nil)]).partial)
        XCTAssertEqual(day([row(10, 20), row(130, 21, reset: 604830)]).used, 1)
    }
    func testMidnightOwnershipAndLongGapAreExplicit() {
        XCTAssertEqual(day([row(-60, 20), row(60, 22)]).used, 2)
        XCTAssertEqual(day([row(-3600, 20), row(60, 22)]).used, 2)
        XCTAssertEqual(day([row(-3600, 20), row(60, 22)]).carryOver, 2)
        XCTAssertEqual(day([row(-3600, 20), row(60, 20)]).used, 0)
        XCTAssertEqual(day([row(10, 20), row(900, 25)]).used, 5)
        let complete = MacQuotaHistory.build([row(-60, 20), row(60, 22), row(86340, 22), row(86460, 22)],
                                            now: midnight.addingTimeInterval(86500))
        XCTAssertFalse(complete.days[5].partial)
        XCTAssertEqual(complete.days[5].used, 2)
    }
    func testPersistenceReloadStaleRejectionAndCorruptionPreservation() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let file = directory.appendingPathComponent("history.json"), history = MacQuotaHistory(file: file)
        history.record(quota(at: midnight), account: account)
        history.record(quota(23, at: midnight.addingTimeInterval(120)), account: account)
        history.record(quota(90, at: midnight.addingTimeInterval(240), stale: true), account: account)
        history.record(quota(50, at: midnight), account: account)
        let loaded = MacQuotaHistory(file: file).snapshot(now: midnight.addingTimeInterval(300))
        XCTAssertEqual(loaded.days.last?.used, 3)
        XCTAssertFalse(loaded.storageWarning)
        let damaged = Data("unreadable history".utf8)
        try damaged.write(to: file)
        let recovery = MacQuotaHistory(file: file)
        recovery.record(quota(at: midnight), account: account)
        recovery.record(quota(21, at: midnight.addingTimeInterval(120)), account: account)
        XCTAssertEqual(recovery.snapshot(now: midnight.addingTimeInterval(300)).days.last?.used, 1)
        XCTAssertTrue(recovery.snapshot().storageWarning)
        XCTAssertEqual(try Data(contentsOf: file), damaged)
    }
    func testCreditNetworkFailureDoesNotDiscardUsageOrHistory() async throws {
        let suite = "quota-optional-test-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer {
            defaults.removePersistentDomain(forName: suite)
            try? FileManager.default.removeItem(at: directory)
        }
        let file = directory.appendingPathComponent("history.json")
        let history = MacQuotaHistory(file: file)
        let store = MacDataStore(defaults: defaults, quotaHistory: history)
        let service = MacQuotaService(store: store)
        let usage = Data(#"{"plan_type":"pro","rate_limit":{"primary_window":{"used_percent":24,"limit_window_seconds":604800,"reset_at":1900000000}},"rate_limit_reset_credits":{"available_count":3}}"#.utf8)
        let result = await service.collectCodex(credentialPlan: nil, accountID: "synthetic-account") { address in
            if address.hasSuffix("/usage") { return usage }
            throw URLError(.timedOut)
        }
        XCTAssertEqual(result?.weeklyPercent, 24)
        XCTAssertEqual(result?.weeklyWindowSeconds, 604800)
        XCTAssertEqual(result?.resetCreditsAvailable, 3)
        XCTAssertEqual(try JSONDecoder().decode([MacQuotaHistory.Observation].self, from: Data(contentsOf: file)).count, 1)
        let malformed = try MacQuotaService.parseCodex(usage, credits: Data("bad".utf8))
        XCTAssertEqual(malformed.weeklyPercent, 24)
        XCTAssertEqual(malformed.resetCreditsAvailable, 3)
    }
    func testWindowDurationsPersistAndUnknownDurationIsNotGuessed() throws {
        let suite = "quota-duration-test-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = MacDataStore(defaults: defaults)
        store.mergeQuotas(claude: nil, codex: quota(at: midnight))
        XCTAssertEqual(MacDataStore(defaults: defaults).snapshot().quotas?.codex?.weeklyWindowSeconds, 604800)
        for value in ["null", "true", "-1", "0", "0.5", "2147483648", #""NaN""#] {
            let data = Data("{\"rate_limit\":{\"primary_window\":{\"used_percent\":10,\"limit_window_seconds\":\(value)}}}".utf8)
            let parsed = try MacQuotaService.parseCodex(data)
            XCTAssertNil(parsed.primaryWindowSeconds); XCTAssertNil(parsed.weeklyWindowSeconds)
        }
        let claude = try MacQuotaService.parseClaude(Data(#"{"five_hour":{},"seven_day":{}}"#.utf8))
        XCTAssertEqual(claude.primaryWindowSeconds, 18000); XCTAssertEqual(claude.weeklyWindowSeconds, 604800)
    }

    private func midnightRows(extraSeconds: Double? = nil) -> [MacQuotaHistory.Observation] {
        [row(-86400,18), row(-453,93), row(extraSeconds.map { -453 + $0 } ?? 79,95), row(86400,95)]
    }
    func testShortMidnightGapProducesCompleteDeviceDays() throws {
        let trend = MacQuotaHistory.build(midnightRows(),now:midnight.addingTimeInterval(90000),days:3)
        XCTAssertEqual(trend.days.map(\.used),[75,2,0])
        XCTAssertEqual(trend.days.map(\.partial),[false,false,true])
        XCTAssertEqual(trend.days[1].gaps,1)
        XCTAssertNil(trend.days[1].carryOver)
        let payload = try JSONDecoder().decode(MacQuotaTrend.self,from:JSONEncoder().encode(trend))
        XCTAssertEqual(payload.days.map(\.partial),[false,false,true])
        XCTAssertEqual(payload.days.map(\.used),[75,2,0])
    }
    func testMidnightTenMinuteBoundaryAndLongCarryOver() {
        for seconds in [600.0,601.0] {
            let trend = MacQuotaHistory.build(midnightRows(extraSeconds:seconds),now:midnight.addingTimeInterval(90000),days:3)
            XCTAssertEqual(trend.days.map(\.partial),[seconds > 600,seconds > 600,true])
            XCTAssertEqual(trend.days[0].used,75)
            XCTAssertEqual(trend.days[1].used,2)
            XCTAssertEqual(trend.days[1].gaps,1)
            XCTAssertEqual(trend.days[1].carryOver,seconds > 600 ? 2 : nil)
        }
    }
    func testUnverifiableMidnightIntervalsRemainPartial() {
        let good = midnightRows(), after = good[2]
        for invalid: MacQuotaHistory.Observation in [
            .init(at:after.at,plan:"pro",weekly:95,reset:after.reset,account:String(repeating:"b",count:64)),
            .init(at:after.at,plan:"plus",weekly:95,reset:after.reset,account:account),
            .init(at:after.at,plan:"pro",weekly:95,reset:midnight.addingTimeInterval(700000),account:account),
            .init(at:after.at,plan:"pro",weekly:2,reset:after.reset,account:account),
            .init(at:after.at,plan:"pro",weekly:nil,reset:after.reset,account:account)
        ] {
            let trend = MacQuotaHistory.build([good[0],good[1],invalid,good[3]],now:midnight.addingTimeInterval(90000),days:3)
            XCTAssertTrue(trend.days[0].partial)
            XCTAssertTrue(trend.days[1].partial)
            XCTAssertNil(trend.days[1].used)
        }
    }
    private var syntheticUsage: Data {
        Data(#"{"plan_type":"pro","rate_limit":{"primary_window":{"used_percent":24,"limit_window_seconds":604800,"reset_at":1900000000}}}"#.utf8)
    }
    func testMidnightQuotaRetryRecordsActualSuccessfulSampleOnce() async throws {
        for (offset,code) in [(-120.0,URLError.Code.cannotConnectToHost),(119.0,.timedOut)] {
            let suite = "quota-retry-" + UUID().uuidString, defaults = try XCTUnwrap(UserDefaults(suiteName:suite))
            let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            defer { defaults.removePersistentDomain(forName:suite); try? FileManager.default.removeItem(at:directory) }
            let file = directory.appendingPathComponent("history.json")
            let service = MacQuotaService(store:MacDataStore(defaults:defaults,quotaHistory:MacQuotaHistory(file:file)))
            let started = midnight.addingTimeInterval(offset), sampled = started.addingTimeInterval(3)
            var attempts = 0, waits = 0
            let result = await service.collectCodex(credentialPlan:nil,accountID:"synthetic",pollStartedAt:started,sampledAt:{ sampled },retryWait:{ waits += 1 }) { address in
                guard address.hasSuffix("/usage") else { return nil }
                attempts += 1
                if attempts == 1 { throw URLError(code) }
                return self.syntheticUsage
            }
            XCTAssertEqual(attempts,2); XCTAssertEqual(waits,1)
            XCTAssertEqual(result?.updatedAt,sampled)
            let rows = try JSONDecoder().decode([MacQuotaHistory.Observation].self,from:Data(contentsOf:file))
            XCTAssertEqual(rows.count,1); XCTAssertEqual(rows.first?.at,sampled); XCTAssertEqual(rows.first?.weekly,24)
        }
    }
    func testQuotaFailuresDoNotRetryOutsideWindowOrOverwriteCache() async throws {
        for (offset,kind,expected) in [(-121.0,"network",1),(120.0,"network",1),(0.0,"cancel",1),(0.0,"http",1),(0.0,"network",2)] {
            let suite = "quota-failure-" + UUID().uuidString, defaults = try XCTUnwrap(UserDefaults(suiteName:suite))
            let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            defer { defaults.removePersistentDomain(forName:suite); try? FileManager.default.removeItem(at:directory) }
            let file = directory.appendingPathComponent("history.json"), history = MacQuotaHistory(file:file)
            let store = MacDataStore(defaults:defaults,quotaHistory:history)
            let original = quota(at:midnight.addingTimeInterval(-300))
            store.recordCodexQuota(original,account:account); store.mergeQuotas(claude:nil,codex:original)
            let initial = try Data(contentsOf:file), service = MacQuotaService(store:store)
            var attempts = 0, waits = 0
            let result = await service.collectCodex(credentialPlan:nil,accountID:"synthetic",pollStartedAt:midnight.addingTimeInterval(offset),retryWait:{ waits += 1 }) { _ in
                attempts += 1
                if kind == "cancel" { throw URLError(.cancelled) }
                if kind == "http" { return nil }
                throw URLError(.networkConnectionLost)
            }
            XCTAssertNil(result); XCTAssertEqual(attempts,expected); XCTAssertEqual(waits,expected-1)
            store.mergeQuotas(claude:nil,codex:result)
            XCTAssertEqual(store.snapshot().quotas?.codex?.weeklyPercent,original.weeklyPercent)
            XCTAssertEqual(try Data(contentsOf:file),initial)
        }
    }
}
