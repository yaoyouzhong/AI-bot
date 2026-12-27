import XCTest
@testable import AIBotBridge

final class MacQuotaHabitTests: XCTestCase {
    private let now = Date(timeIntervalSince1970:1_800_000_000) // Fri 2027-01-15 08:00 UTC
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private var calendar: Calendar {
        var value = Calendar(identifier:.gregorian)
        value.timeZone = TimeZone(secondsFromGMT:0)!
        return value
    }
    private let account = String(repeating:"a",count:64)
    private func key(_ id: String = "codex", _ period: String = "week",
                     _ account: String? = nil, _ plan: String = "PLUS") -> String {
        MacQuotaHabits.scope(provider:id,window:period,identity:account ?? self.account,plan:plan)
    }
    override func tearDown() {
        try? FileManager.default.removeItem(at:root)
        super.tearDown()
    }

    private func feed(_ profile: MacQuotaHabits, _ daysAgo: Int, hour: Int = 8, rate: Double,
                      count: Int = 6, scope: String? = nil) {
        let first = now.addingTimeInterval(Double((hour-8)*3600 - daysAgo*86400))
        for i in 0..<count {
            let at = first.addingTimeInterval(Double(600*i))
            profile.record(scope ?? key(),from:at,used:0,to:at.addingTimeInterval(600),next:rate/6)
        }
    }

    func testSlotsUseLocalWeekdayLightBandsMinimumHistoryAndExcludeToday() throws {
        let profile = MacQuotaHabits(calendar:calendar)
        profile.advance(to:now)
        for day in [2,1] {
            feed(profile,day,rate:6,count:3)
            feed(profile,day,hour:10,rate:2,count:3)
            feed(profile,day,hour:16,rate:50,count:1) // <15 minutes in this slot on either day
            feed(profile,day,hour:22,rate:10)
            if day == 2 { XCTAssertTrue(profile.rates(key(),at:now).slots.isEmpty) }
        }
        feed(profile,0,rate:52)
        let rates = profile.rates(key(),at:now)
        XCTAssertEqual(try XCTUnwrap(rates.rate(at:now)),16.0/3,accuracy:1e-9)
        XCTAssertEqual(try XCTUnwrap(rates.rate(at:now.addingTimeInterval(7200))),8.0/3,accuracy:1e-9)
        XCTAssertEqual(try XCTUnwrap(rates.rate(at:now.addingTimeInterval(14400))),4,accuracy:1e-9)
        XCTAssertEqual(try XCTUnwrap(rates.rate(at:now.addingTimeInterval(50400))),10,accuracy:1e-9)
        XCTAssertNil(rates.rate(at:now.addingTimeInterval(86400)))
        for id in [key("claude"),key("codex","short"),key("codex","week","b"),key("codex","week",nil,"PRO")] {
            XCTAssertTrue(profile.rates(id,at:now).slots.isEmpty)
        }
    }

    func testThirtyNaturalDaysPersistenceAndWeekendIsolation() throws {
        let profile = MacQuotaHabits(directory:root,calendar:calendar)
        profile.advance(to:now)
        feed(profile,30,rate:500)
        feed(profile,29,rate:3)
        feed(profile,28,rate:3)
        feed(profile,6,rate:9)
        feed(profile,5,rate:9)
        profile.flush()
        let persisted = try String(contentsOf:root.appendingPathComponent("quota-habits-v1.json"),encoding:.utf8)
        XCTAssertFalse(persisted.contains(account))
        XCTAssertFalse(persisted.contains("PLUS"))
        let loaded = MacQuotaHabits(directory:root,calendar:calendar)
        loaded.advance(to:now)
        XCTAssertEqual(try XCTUnwrap(loaded.rates(key(),at:now).rate(at:now)),3,accuracy:1e-9)
        XCTAssertEqual(try XCTUnwrap(loaded.rates(key(),at:now).rate(at:now.addingTimeInterval(86400))),9,accuracy:1e-9)
        let tomorrow = now.addingTimeInterval(86400)
        loaded.advance(to:tomorrow)
        XCTAssertNil(loaded.rates(key(),at:tomorrow).rate(at:now))
        loaded.flush()
        XCTAssertNil(MacQuotaHabits(directory:root,calendar:calendar).rates(key(),at:tomorrow).rate(at:now))
    }

    func testMidpointEligibilityAndMissingOrDuplicateSamples() throws {
        let profile = MacQuotaHabits(calendar:calendar)
        profile.advance(to:now)
        for day in [2,1] {
            let first = now.addingTimeInterval(Double(-day*86400-300))
            for i in 0..<6 {
                let a = first.addingTimeInterval(Double(600*i))
                let b = a.addingTimeInterval(600)
                profile.record(key(),from:a,used:100,to:b,next:100)
                profile.record(key(),from:a,used:0,to:a.addingTimeInterval(661),next:50)
                profile.record(key(),from:a,used:4,to:b,next:1)
                profile.record(key(),from:a,used:1,to:a,next:12)
                profile.record(key(),from:a,used:0,to:b,next:1)
                profile.record(key(),from:a,used:0,to:b,next:30)
            }
        }
        XCTAssertEqual(try XCTUnwrap(profile.rates(key(),at:now).rate(at:now)),6,accuracy:1e-9)
        XCTAssertNil(profile.rates(key(),at:now).rate(at:now.addingTimeInterval(-1)))
    }

    private func quote(at: Date, used: Double, reset: Date, short: Bool = false) -> ProviderQuotaSnapshot {
        .init(provider:"codex",plan:"PLUS",primaryPercent:short ? used : nil,primaryResetsAt:short ? reset : nil,
              weeklyPercent:short ? nil : used,weeklyResetsAt:short ? nil : reset,
              resetCreditsAvailable:nil,resetCreditExpiresAt:[],updatedAt:at,stale:false)
    }

    func testCodexSeedTaperInterpolationAndIsolationThroughDataStore() throws {
        let history = MacQuotaHistory(file:root.appendingPathComponent("history.json"))
        let reset = now.addingTimeInterval(6*86400)
        for day in [2,1] {
            for i in 0...6 {
                let at = now.addingTimeInterval(Double(i*600-day*86400))
                history.record(quote(at:at,used:Double(i*2),reset:reset),account:account)
            }
        }
        let suite = UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName:suite))
        defer { defaults.removePersistentDomain(forName:suite) }
        let profile = MacQuotaHabits(directory:root,calendar:calendar)
        let store = MacDataStore(defaults:defaults,quotaHistory:history,habits:profile)
        var current: MacQuotaEstimate?
        for i in 0...3 {
            let at = now.addingTimeInterval(Double(i*600-1800))
            let q = quote(at:at,used:67+Double(i),reset:reset)
            store.recordCodexQuota(q,account:account)
            store.mergeQuotas(claude:nil,codex:q)
            current = store.snapshot(now:at).quotaForecast?["codex"]
        }
        // Current pace 6 pp/h. History 12 pp/h. 8 full steps and part of the ninth.
        let row = try XCTUnwrap(current)
        XCTAssertEqual(row.emptyAt,1_800_014_729)
        XCTAssertEqual(row.earliestAt,1_800_012_666)
        XCTAssertEqual(row.latestAt,1_800_016_792)
        let other = String(repeating:"b",count:64)
        let changed = quote(at:now.addingTimeInterval(60),used:70,reset:reset)
        store.recordCodexQuota(changed,account:other)
        store.mergeQuotas(claude:nil,codex:changed)
        XCTAssertNil(store.snapshot(now:changed.updatedAt).quotaForecast?["codex"]?.emptyAt)
        XCTAssertTrue(profile.rates(key("codex","week",other),at:now).slots.isEmpty)
    }

    func testClippedHabitTailAfterResetAndEquivalentFallback() throws {
        for useHabits in [false,true] {
            let profile = MacQuotaHabits(calendar:calendar)
            profile.advance(to:now.addingTimeInterval(-1800))
            if useHabits { for day in [2,1] { feed(profile,day,rate:44) } }
            var forecast = MacQuotaForecast(habits:profile)
            var current: MacQuotaEstimate?
            for i in 0...3 {
                let at = now.addingTimeInterval(Double(i*600-1800))
                let q = quote(at:at,used:67+Double(i),reset:now.addingTimeInterval(4500))
                current = forecast.capture(now:at,quotas:.init(claude:nil,codex:q),domestic:nil,
                                           identities:["codex":account])["codex"]
            }
            let row = try XCTUnwrap(current)
            XCTAssertEqual(row.emptyAt,useHabits ? 1_800_017_108 : 1_800_018_000)
            XCTAssertEqual(row.earliestAt,useHabits ? 1_800_012_970 : nil)
            XCTAssertEqual(row.latestAt,useHabits ? 1_800_021_246 : nil)
        }
    }

    func testTimeLimitsForExtremeRatesAndIntervals() throws {
        func predict(series: [Double]) throws -> MacQuotaEstimate {
            var forecast = MacQuotaForecast()
            var result: MacQuotaEstimate?
            for (i,used) in series.enumerated() {
                let at = now.addingTimeInterval(Double((i-series.count+1)*600))
                let q = quote(at:at,used:used,reset:now.addingTimeInterval(6*86400))
                result = forecast.capture(now:at,quotas:.init(claude:nil,codex:q),domestic:nil)["codex"]
            }
            return try XCTUnwrap(result)
        }
        let immediate = try predict(series:[0,0,0,0,0,0,0,0,0,99.95])
        XCTAssertLessThan(try XCTUnwrap(immediate.emptyAt),1_800_000_120)
        XCTAssertNil(immediate.earliestAt)
        let remote = try predict(series:[0]+Array(repeating:0.25,count:144))
        XCTAssertEqual(remote.emptyAt,1_800_000_000+365*86400)
        XCTAssertNil(remote.earliestAt)
        let capped = try predict(series:[0]+Array(repeating:7.0,count:24))
        XCTAssertLessThan(try XCTUnwrap(capped.emptyAt),1_800_000_000 + 192*3600)
        XCTAssertEqual(capped.latestAt,1_800_000_000 + 192*3600)
    }

    func testFiveHourRetainsLongPaceAndUnalignedHalfHourAnchor() throws {
        var forecast = MacQuotaForecast()
        func estimate(_ minutes: Int, _ used: Double) throws -> MacQuotaEstimate {
            let at = now.addingTimeInterval(Double(minutes*60))
            let q = quote(at:at,used:used,reset:now.addingTimeInterval(18000),short:true)
            return try XCTUnwrap(forecast.capture(now:at,quotas:.init(claude:nil,codex:q),domestic:nil)["codex"])
        }
        for i in 0...23 { _ = try estimate(i*10,Double(i)*2) }
        let slow = try estimate(240,48)
        // The early two hours ran at 20 pp/h, the last two at 4 pp/h.
        forecast = MacQuotaForecast()
        for i in 0...23 {
            let used = i < 12 ? Double(i)*20/6 : 40 + Double(i-12)*4/6
            _ = try estimate(i*10,used)
        }
        let row = try estimate(240,48)
        XCTAssertNotEqual(slow.emptyAt,row.emptyAt)
        XCTAssertEqual(row.emptyAt,1_800_014_400 + 29_250)
        XCTAssertEqual(row.earliestAt,1_800_014_400 + 19_012)
        XCTAssertEqual(row.latestAt,1_800_014_400 + 39_488)
        forecast = MacQuotaForecast()
        for (m,u) in [(0,32),(10,33),(20,33),(30,33),(35,34),(45,35),(55,37),(65,39)] {
            _ = try estimate(m,Double(u))
        }
        let unaligned = try estimate(70,40)
        XCTAssertEqual(unaligned.emptyAt,1_800_004_200 + 28_637)
    }
}
