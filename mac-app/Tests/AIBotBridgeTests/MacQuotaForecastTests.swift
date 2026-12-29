import XCTest
@testable import AIBotBridge

final class MacQuotaForecastTests: XCTestCase {
    private let zero = Date(timeIntervalSince1970: 1_800_000_000)
    private var engine = MacQuotaForecast()

    private func sample(_ minute: Int, _ used: Double, atOverride: Int? = nil,
                        weekEnd: Int = 4320, short: Double? = nil, shortEnd: Int = 300,
                        identity: String = "one", plan: String = "PLUS", stale: Bool = false,
                        balance: Double? = nil, cost: Double? = nil) -> [String: MacQuotaEstimate] {
        let at = zero.addingTimeInterval(Double((atOverride ?? minute) * 60))
        let week = zero.addingTimeInterval(Double(weekEnd * 60))
        let end = zero.addingTimeInterval(Double(shortEnd * 60))
        func quota(_ name: String) -> ProviderQuotaSnapshot {
            .init(provider:name,plan:plan,primaryPercent:short,primaryResetsAt:end,
                  weeklyPercent:used,weeklyResetsAt:week,resetCreditsAvailable:nil,
                  resetCreditExpiresAt:[],updatedAt:at,stale:stale)
        }
        let google = AntigravityQuotaSnapshot(source:"agy_usage",status:"ok",updatedAt:at,stale:stale,
            groups:[.init(id:"gemini",name:"Gemini",windows:[
                .init(durationSeconds:604800,remainingPercent:100-used,remainingCount:nil,resetAt:week,disabled:false),
                .init(durationSeconds:18000,remainingPercent:short.map { 100 - $0 },remainingCount:nil,resetAt:end,disabled:false)])])
        let q = QuotaSnapshot(claude:quota("claude"),codex:quota("codex"),antigravity:google)
        let local = DomesticProviderQuotaSnapshot(provider:"kimi",plan:plan,primaryPercent:short,
            primaryResetsAt:end,weeklyPercent:used,weeklyResetsAt:week,balance:balance,usedCost:cost,
            currency:nil,updatedAt:at,stale:stale)
        return engine.capture(now:zero.addingTimeInterval(Double(minute*60)), quotas:q,
            domestic:.init(kimi:local), identities:["codex":identity])
    }

    func testDirectionDebounceBudgetResetAndAccountIsolation() throws {
        for i in 0...8 {
            let estimates = sample(i*5,60 + Double(i))
            XCTAssertEqual(estimates.count,4)
            let actual = try XCTUnwrap(estimates["gemini"])
            XCTAssertEqual(estimates["codex"],actual)
            XCTAssertEqual(estimates["claude"],actual)
            XCTAssertEqual(estimates["kimi"]?.risk,i >= 7)
            XCTAssertNil(estimates["kimi"]?.level)
            XCTAssertEqual(actual.level, i >= 6 ? .watch : .normal)
            XCTAssertFalse(actual.risk, "Above 30% remaining can only rise one level")
            XCTAssertEqual(actual.emptyAt == nil, i < 6)
            if i == 6 { XCTAssertEqual(sample(30,66)["claude"]?.risk,false) }
        }
        let estimate = try XCTUnwrap(sample(40,68)["codex"])
        XCTAssertEqual(estimate.daily,10.7)
        XCTAssertEqual(estimate.emptyAt,1_800_012_000)
        let other = sample(45,70,identity:"two")
        XCTAssertNil(other["codex"]?.emptyAt)
        XCTAssertEqual(other["gemini"]?.risk,true)
        XCTAssertNil(sample(50,4)["claude"]?.emptyAt)
        XCTAssertNil(sample(70,9)["gemini"]?.emptyAt)
        XCTAssertTrue(sample(75,10,stale:true).isEmpty)
        XCTAssertTrue(sample(76,.nan).isEmpty)
        XCTAssertTrue(sample(4400,10).isEmpty)
    }

    func testShortBoundariesAndRiskRecovery() throws {
        for i in 0...4 {
            let q = try XCTUnwrap(sample(i*5, 1, short:70+Double(i)*1.5, shortEnd:105)["codex"])
            XCTAssertFalse(q.risk, "exactly five minutes is not early")
            if i >= 3 { XCTAssertEqual(q.window,"short"); XCTAssertNil(q.daily) }
        }
        XCTAssertFalse(try XCTUnwrap(sample(25, 1, short:79, shortEnd:105)["codex"]).risk)
        XCTAssertTrue(try XCTUnwrap(sample(30, 1, short:79.6, shortEnd:105)["codex"]).risk)
        XCTAssertFalse(try XCTUnwrap(sample(35, 1, short:79.6, shortEnd:105)["codex"]).risk)
        XCTAssertNil(sample(40,1,short:33,shortEnd:110)["codex"]?.emptyAt)
        XCTAssertTrue(sample(60,1,atOverride:48).isEmpty)
        XCTAssertTrue(sample(60,1,atOverride:61).isEmpty)
    }

    func testEarlierRiskWinsNoCostAndNoSyntheticConsumption() throws {
        for i in 0...4 {
            let q = sample(i*10, 60 + Double(i), weekEnd:720, short:51+Double(i*7), balance:5)
            XCTAssertNil(q["kimi"])
            if i == 4 {
                XCTAssertEqual(q["gemini"]?.window,"short")
                XCTAssertTrue(try XCTUnwrap(q["claude"]?.risk))
            }
        }
        let last = sample(45,65,weekEnd:720,cost:0)
        XCTAssertNil(last["kimi"])
        XCTAssertEqual(last["gemini"]?.daily,35)
        XCTAssertNil(sample(50,66,weekEnd:720,plan:"PAYG")["kimi"])
        for i in 0...3 { XCTAssertNil(sample(60+i*10,0.08*Double(i))["claude"]?.emptyAt) }
        XCTAssertNotNil(sample(95,0.25)["claude"]?.emptyAt)
        XCTAssertNil(sample(100,0.3,plan:"PRO")["claude"]?.emptyAt)
    }

    func testWindowHorizonsAndRepeatedTimestamp() {
        for i in 0...146 {
            let q = sample(i*10, i == 0 ? 0 : 1, short:i == 0 ? 0 : 1)
            if i == 3 { XCTAssertNotNil(q["codex"]?.emptyAt) }
            if i == 13 { XCTAssertEqual(q["codex"]?.window,"week") }
            if i > 144 { XCTAssertNil(q["codex"]?.emptyAt) }
        }
        for i in 0...5 { XCTAssertNil(sample(1500,Double(i))["codex"]?.emptyAt) }
    }

    func testHistoryWarmStartRequiresMatchingAccountAndContinuousSamples() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let name = "aibot.forecast." + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName:name))
        defer { try? FileManager.default.removeItem(at:dir); defaults.removePersistentDomain(forName:name) }
        let file = dir.appendingPathComponent("history.json")
        let account = String(repeating:"a", count:64)
        let history = MacQuotaHistory(file:file)
        func q(_ i: Int) -> ProviderQuotaSnapshot {
            .init(provider:"codex",plan:"PLUS",primaryPercent:nil,primaryResetsAt:nil,weeklyPercent:70+Double(i),
                  weeklyResetsAt:zero.addingTimeInterval(86400),resetCreditsAvailable:nil,resetCreditExpiresAt:[],
                  updatedAt:zero.addingTimeInterval(Double(i*600)),stale:false)
        }
        for i in 0...2 { history.record(q(i),account:account) }
        let store = MacDataStore(defaults:defaults, quotaHistory:MacQuotaHistory(file:file))
        store.recordCodexQuota(q(3),account:account)
        store.mergeQuotas(claude:nil,codex:q(3))
        let warm = try XCTUnwrap(store.snapshot(now:q(3).updatedAt).quotaForecast?["codex"])
        XCTAssertNotNil(warm.emptyAt)
        XCTAssertFalse(warm.risk)
        store.recordCodexQuota(q(4),account:account)
        store.mergeQuotas(claude:nil,codex:q(4))
        XCTAssertEqual(store.snapshot(now:q(4).updatedAt).quotaForecast?["codex"]?.risk,true)
        let switched = MacDataStore(defaults:defaults, quotaHistory:MacQuotaHistory(file:file))
        switched.recordCodexQuota(q(5),account:String(repeating:"b",count:64))
        switched.mergeQuotas(claude:nil,codex:q(5))
        XCTAssertNil(switched.snapshot(now:q(5).updatedAt).quotaForecast?["codex"]?.emptyAt)
    }

    func testProjectionOnlyForEnabledDeviceAndSources() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let name = "aibot.forecast." + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName:name))
        defer { try? FileManager.default.removeItem(at:dir); defaults.removePersistentDomain(forName:name) }
        let registry = MacDeviceRegistry(directory:dir,defaults:defaults)
        var device = MacRegisteredDevice(kind:"tab5", name:"Synthetic", sources:["quotas","activity"],
                                         quotaProviderOverrides:["codex":true,"antigravity":false,"claude":false,"kimi":false])
        try registry.file.write([device])
        let tool = ToolState(state:"idle",ageSeconds:0)
        var s = MacStatusSnapshot(version:1,time:"12",epochUtc:1_800_000_000,utcOffsetSeconds:0,capturedAt:zero,
            codex:tool,claude:tool,musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil)
        s.gemini = tool
        s.quotaForecast = sample(0,5)
        let serialized = try MacTab5Protocol.object(JSONEncoder().encode(s))
        XCTAssertNil(serialized["quotaForecast"])
        let filtered = registry.filter(s,kind:"tab5")
        XCTAssertEqual(Set(filtered.quotaForecast?.keys.map{$0} ?? []), ["codex"])
        let frame = try MacTab5Protocol.snapshot(filtered,device:"test",session:"session",sequence:1,command:nil)
        let body = try XCTUnwrap(MacTab5Protocol.object(frame)["data"] as? [String:Any])
        let forecast = try XCTUnwrap(body["quotaForecast"] as? [String:[String:Any]])
        XCTAssertEqual(Set(try XCTUnwrap(forecast["codex"]).keys), ["window","risk","reset","level","daily"])
        XCTAssertNil((body["gemini"] as? [String:Any])?["running"])
        device.sources = []
        try registry.file.write([device])
        let disabled = registry.filter(s,kind:"tab5")
        XCTAssertNil(disabled.gemini)
        XCTAssertNil(disabled.quotaForecast)
    }
}
