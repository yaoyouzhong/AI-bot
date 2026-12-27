import AppKit
import XCTest
@testable import AIBotBridge

final class MacQuotaWarningTests: XCTestCase {
    private let start = Date(timeIntervalSince1970:1_800_000_000)
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private var forecast = MacQuotaForecast()

    override func tearDown() {
        try? FileManager.default.removeItem(at:root)
        super.tearDown()
    }

    private func providers(_ left: Double, at seconds: Int = 0, end: Int = 86400, short: Double? = nil,
                           disabled: Bool = false, stale: Bool = false) -> QuotaSnapshot {
        let stamp = start.addingTimeInterval(Double(seconds)), reset = start.addingTimeInterval(Double(end))
        let five = start.addingTimeInterval(18000)
        func sample(_ id: String) -> ProviderQuotaSnapshot {
            .init(provider:id,plan:"PLUS",primaryPercent:short.map { 100 - $0 },primaryResetsAt:five,
                  weeklyPercent:100-left,weeklyResetsAt:reset,resetCreditsAvailable:nil,resetCreditExpiresAt:[],
                  updatedAt:stamp,stale:stale,primaryWindowSeconds:18000,weeklyWindowSeconds:604800)
        }
        let google = AntigravityQuotaSnapshot(source:"agy_usage",status:"ok",updatedAt:stamp,stale:stale,
            groups:[.init(id:"gemini",name:"Gemini Models",windows:[
                .init(durationSeconds:604800,remainingPercent:left,remainingCount:nil,resetAt:reset,disabled:disabled),
                .init(durationSeconds:18000,remainingPercent:short,remainingCount:9,resetAt:five,disabled:disabled)])])
        return .init(claude:sample("claude"),codex:sample("codex"),antigravity:google)
    }

    private func capture(_ q: QuotaSnapshot, account: String = "fixture-only") -> [String:MacQuotaEstimate] {
        forecast.capture(now:q.codex!.updatedAt,quotas:q,domestic:nil,
            identities:["codex":account,"claude":account,"gemini":account])
    }

    private func snapshot(_ q: QuotaSnapshot) -> MacStatusSnapshot {
        let idle = ToolState(state:"idle",ageSeconds:0)
        let now = q.codex!.updatedAt
        return .init(version:1,time:"12",epochUtc:Int64(now.timeIntervalSince1970),utcOffsetSeconds:0,capturedAt:now,
            codex:idle,claude:idle,musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:q,music:nil)
    }

    func testRemainingBoundariesWithoutForecastAndNearReset() throws {
        for (left,level) in [(30.1,MacQuotaLevel.normal),(30,.watch),(15.1,.watch),(15,.tight),(5.1,.tight),(5,.critical),(0,.critical)] {
            let values = capture(providers(left))
            XCTAssertEqual(values.count,3)
            for v in values.values {
                XCTAssertEqual(v.level,level)
                XCTAssertEqual(v.risk,level.rank >= 3)
                XCTAssertEqual(v.exhausted,left == 0 ? true : nil)
                XCTAssertNil(v.emptyAt)
                XCTAssertNil(v.earliestAt)
                XCTAssertNil(v.latestAt)
            }
            XCTAssertTrue(capture(providers(left,end:300)).values.allSatisfy { $0.level == (left == 0 ? .critical : left <= 30 ? .watch : .normal) })
        }
        XCTAssertEqual(capture(providers(2,end:301))["gemini"]?.level,.critical)
        for bad in [-1,101,Double.nan,Double.infinity] { XCTAssertTrue(capture(providers(bad)).isEmpty) }
        XCTAssertTrue(capture(providers(1,end:0)).isEmpty)
        XCTAssertTrue(capture(providers(1,stale:true)).isEmpty)
        XCTAssertNil(capture(providers(1,disabled:true))["gemini"])
        var q = providers(20)
        q.antigravity = .init(source:"agy_usage",status:"ok",updatedAt:start,stale:false,groups:[
            .init(id:"gemini",name:"Gemini Models",windows:[.init(durationSeconds:18000,remainingPercent:nil,
                remainingCount:0,resetAt:start.addingTimeInterval(1000),disabled:false)]),
            .init(id:"claude_gpt",name:"Other",windows:[.init(durationSeconds:604800,remainingPercent:0,
                remainingCount:nil,resetAt:start.addingTimeInterval(1000),disabled:false)])])
        XCTAssertNil(capture(q)["gemini"])
    }

    func testNearResetOverridesEarlyEstimateAndWeeklyBudgetNeedsNoETA() throws {
        XCTAssertEqual(MacQuotaLevel.assess(left:35,now:1000,reset:1300,emptyAt:1050,earliest:1010,latest:1100,consecutive:2),.normal)
        for value in capture(providers(29.95,end:2*86400)).values {
            XCTAssertEqual(value.daily,14.9)
            XCTAssertNil(value.emptyAt)
        }
    }

    func testSingleStepAndConservativeRange() {
        func level(_ left: Double,_ first: Int64,_ last: Int64,_ count: Int = 2) -> MacQuotaLevel {
            .assess(left:left,now:1000,reset:8200,emptyAt:last,earliest:first,latest:last,consecutive:count)
        }
        XCTAssertEqual(level(80,8200,8200),.normal)
        XCTAssertEqual(level(80,8199,9000,1),.watch)
        XCTAssertEqual(level(80,1100,1100),.watch)
        XCTAssertEqual(level(16,1200,7900),.watch)
        XCTAssertEqual(level(16,1200,7899),.tight)
        XCTAssertEqual(level(16,1200,1200,1),.watch)
        XCTAssertEqual(level(16,1200,1200),.tight)
        XCTAssertEqual(level(10,1200,4601),.tight)
        XCTAssertEqual(level(10,1200,4600),.critical)
        XCTAssertEqual(level(10,1200,4600,1),.tight)
        XCTAssertEqual(MacQuotaLevel.assess(left:10,now:1000,reset:11800,emptyAt:4300,
                                            earliest:3100,latest:5500,consecutive:2),.critical)
        XCTAssertEqual(MacQuotaLevel.assess(left:10,now:1000,reset:11800,emptyAt:4300,
                                            earliest:3100,latest:11500,consecutive:2),.tight)
    }

    func testDistinctReadingsRangeAndWindowPriority() throws {
        for index in 0...3 {
            let q = providers(27-Double(index),at:index*600)
            XCTAssertTrue(capture(q).values.allSatisfy { $0.level == .watch })
        }
        for _ in 0..<10 {
            XCTAssertTrue(capture(providers(24,at:1800)).values.allSatisfy { !$0.risk })
        }
        let accelerated = capture(providers(20,at:2400,end:86460))
        XCTAssertEqual(accelerated.count,3)
        for value in accelerated.values {
            XCTAssertEqual(value.level,.tight)
            XCTAssertEqual(value.reset,1_800_086_400)
            XCTAssertEqual(value.emptyAt,1_800_008_948)
            XCTAssertNil(value.earliestAt)
            XCTAssertNil(value.latestAt)
            XCTAssertNotNil(value.daily)
        }
        XCTAssertTrue(capture(providers(19,at:3000),account:"different").values.allSatisfy { $0.emptyAt == nil && !$0.risk })
        XCTAssertEqual(capture(providers(4,short:0))["gemini"]?.window,"short")
        XCTAssertEqual(capture(providers(0,short:2))["claude"]?.window,"week")
        XCTAssertEqual(capture(providers(50,short:10))["codex"]?.window,"short")
        for i in 0...3 { _ = capture(providers(80,at:i*300,short:75-Double(i))) }
        let withTime = capture(providers(60,at:900,short:72))
        XCTAssertTrue(withTime.values.allSatisfy { $0.window == "short" && $0.emptyAt != nil })
    }

    func testPointInsideOneHourAndUpperBoundOutside() throws {
        var values = [String:MacQuotaEstimate]()
        for i in 0...12 {
            let used = i <= 9 ? 76 + 5.25 * Double(i)/9 : 81.25 + 8.75 * Double(i-9)/3
            values = capture(providers(100-used,at:i*600,end:18000))
        }
        XCTAssertEqual(values.count,3)
        for row in values.values {
            XCTAssertLessThan(try XCTUnwrap(row.emptyAt),1_800_010_800)
            XCTAssertGreaterThan(try XCTUnwrap(row.latestAt),1_800_010_800)
            XCTAssertEqual(row.level,.critical)
        }
    }

    func testCachedSampleRechecksResetCapWithoutPromotingOrReplaying() {
        let q = providers(4,end:301)
        func cached(_ sample: QuotaSnapshot, delay: Double) -> [String:MacQuotaEstimate] {
            forecast.capture(now:start.addingTimeInterval(delay),quotas:sample,domestic:nil)
        }
        let first = cached(q,delay:0)
        XCTAssertEqual(first.count,3)
        XCTAssertTrue(first.values.allSatisfy { $0.level == .critical })
        XCTAssertEqual(cached(providers(0,end:301),delay:0),first)
        let near = cached(q,delay:1)
        XCTAssertEqual(near.count,3)
        XCTAssertTrue(near.values.allSatisfy { $0.level == .watch && !$0.risk })
        let spent = cached(providers(0,at:2,end:301),delay:2)
        XCTAssertTrue(spent.values.allSatisfy { $0.exhausted == true && $0.level == .critical })
        XCTAssertEqual(cached(providers(0,at:2,end:301),delay:3),spent)
    }

    func testProtocolKeysOldPacketAndPrivacy() throws {
        let old = try JSONDecoder().decode(MacQuotaEstimate.self,from:Data(#"{"window":"week","risk":true,"reset":1800086400}"#.utf8))
        XCTAssertTrue(old.risk)
        XCTAssertNil(old.level)
        let q = providers(0)
        var status = snapshot(q)
        status.quotaForecast = capture(q)
        let frame = try MacTab5Protocol.snapshot(status,device:"test",session:"fixture",sequence:1,command:nil)
        let data = try XCTUnwrap(MacTab5Protocol.object(frame)["data"] as? [String:Any])
        let entries = try XCTUnwrap(data["quotaForecast"] as? [String:[String:Any]])
        XCTAssertEqual(Set(entries.keys),["codex","claude","gemini"])
        for entry in entries.values {
            XCTAssertEqual(Set(entry.keys),["window","reset","risk","level","exhausted","daily"])
            XCTAssertEqual(entry["level"] as? String,"critical")
            XCTAssertEqual(entry["exhausted"] as? Bool,true)
            XCTAssertEqual(entry["daily"] as? Double,0)
            XCTAssertEqual(entry["reset"] as? Int,1_800_086_400)
        }
        XCTAssertFalse(String(decoding:frame,as:UTF8.self).contains("fixture-only"))
        XCTAssertNil(MacESPStatus.project(data)["quotaForecast"])
        XCTAssertNil(try MacTab5Protocol.object(JSONEncoder().encode(status))["quotaForecast"])
    }

    private func notify(_ service: MacNotifications, _ q: QuotaSnapshot, account: String = "fixture-only") {
        var state = snapshot(q)
        state.quotaForecast = capture(q,account:account)
        service.observe(state,deviceOnline:true,healthKeys:[],quotaReadings:forecast.readings)
    }

    func testCoalescedUpgradesRebootAndQuiet() throws {
        var delivered = [String]()
        func make() -> MacNotifications {
            MacNotifications(directory:root) { request,complete in delivered.append(request.content.body);complete(nil) }
        }
        let original = UiText.language
        defer { UiText.apply(original) }
        UiText.apply("en")
        var service = make()
        notify(service,providers(90))
        notify(service,providers(30,at:1))
        XCTAssertTrue(service.history.isEmpty)
        notify(service,providers(15,at:2))
        XCTAssertEqual(delivered.count,1)
        let text = try XCTUnwrap(delivered.first)
        XCTAssertEqual(text.split(separator:"\n").count,3)
        for id in ["Codex","Claude","Gemini"] { XCTAssertTrue(text.contains(id)) }
        XCTAssertTrue(text.contains("switching models"))
        notify(service,providers(4,at:5))
        XCTAssertEqual(delivered.count,2)
        XCTAssertTrue(delivered.last?.contains("important tasks") == true)
        notify(service,providers(20,at:6))
        notify(service,providers(4,at:7,end:86460))
        UiText.apply("zh-CN")
        XCTAssertTrue(service.localizedHistory.first?[1].contains("即将耗尽") == true)
        service = make()
        notify(service,providers(0,at:8))
        XCTAssertEqual(delivered.count,2)
        notify(service,providers(0,at:9),account:"other")
        XCTAssertEqual(delivered.count,3)
        XCTAssertTrue(delivered.last?.contains("已耗尽") == true)
        notify(service,providers(0,at:11,end:86461))
        XCTAssertEqual(delivered.count,4)
        notify(service,providers(0,at:12,end:86461,short:3))
        XCTAssertEqual(delivered.count,5)
        XCTAssertTrue(delivered.last?.contains("5 小时") == true)
        let minute = Calendar.current.component(.hour,from:start)*60 + Calendar.current.component(.minute,from:start)
        try service.file.write(.init(quiet:true,quietStart:(minute+1430)%1440,quietEnd:(minute+10)%1440))
        notify(service,providers(10,at:13,end:99900))
        XCTAssertEqual(service.history.first?[2],"勿扰时段")
        try service.file.write(.init())
        notify(service,providers(10,at:14,end:99900))
        try service.file.write(.init(quota:false))
        notify(service,providers(4,at:15,end:99900))
        try service.file.write(.init())
        notify(make(),providers(4,at:16,end:99900))
        XCTAssertEqual(delivered.count,5)
        let state = try String(contentsOf:root.appendingPathComponent("quota-warning-levels-v1.json"),encoding:.utf8)
        XCTAssertFalse(state.contains("fixture-only"))
        XCTAssertFalse(state.contains("other"))
    }

    func testAccountDiscriminatorFallbackAndWindowIsolation() throws {
        let q = providers(4,short:12)
        var seen = MacQuotaWarnings(directory:root)
        func events(_ plan: String, _ account: String? = nil) throws -> [MacQuotaWarning] {
            _ = forecast.capture(now:start,quotas:q,domestic:nil)
            let readings = forecast.readings.map {
                MacQuotaReading(provider:$0.provider,identity:account,plan:plan,estimate:$0.estimate)
            }
            return try seen.consume(readings,at:start)
        }
        XCTAssertEqual(try events("A").map { $0.estimate.level },[.critical,.critical,.critical])
        seen = MacQuotaWarnings(directory:root)
        XCTAssertTrue(try events("A").isEmpty)
        XCTAssertEqual(try events("B").count,3)
        XCTAssertEqual(try events("A","stable").count,3)
        XCTAssertTrue(try events("B","stable").isEmpty)
        XCTAssertEqual(try events("A","second").count,3)
        XCTAssertTrue(try events("A","stable").isEmpty)
    }

    func testStoreGroupsAsyncCollectorsAndStaysPrivate() throws {
        let suite = "quota-level-"+UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName:suite))
        defer { defaults.removePersistentDomain(forName:suite) }
        let store = MacDataStore(defaults:defaults)
        let q = providers(15)
        let payload = #"{"status":"SUCCESS","command":{"name":"usage","data":{"account_id":"sample-only","groups":[{"buckets":[{"id":"gemini-5h","window":"5h","remaining_fraction":0.05,"reset_time":"2027-01-15T12:00:00Z"}]}]}}}"#
        let google = MacAntigravityQuota.parse(Data(payload.utf8),now:start)
        XCTAssertNotNil(google.usageIdentity)
        XCTAssertEqual(google.usageIdentity,MacAntigravityQuota.parse(Data(payload.utf8),now:start).usageIdentity)
        let serialized = String(decoding:try JSONEncoder().encode(google),as:UTF8.self)
        XCTAssertFalse(serialized.contains("sample-only"))
        XCTAssertFalse(serialized.contains(try XCTUnwrap(google.usageIdentity)))
        store.beginQuotaRefresh()
        store.mergeAntigravityQuota(google)
        XCTAssertTrue(store.snapshot(now:start).quotaReadings.isEmpty)
        store.recordCodexQuota(try XCTUnwrap(q.codex),account:"synthetic")
        store.mergeQuotas(claude:q.claude,codex:q.codex,claudeSession:1,claudeAccount:"synthetic")
        store.endQuotaRefresh()
        let combined = store.snapshot(now:start)
        XCTAssertEqual(combined.quotaReadings.count,3)
        XCTAssertEqual(combined.quotaForecast?["gemini"]?.level,.critical)
        XCTAssertEqual(MacDataStore(defaults:defaults).snapshot(now:start).quotaReadings.count,0)
        store.markAntigravityQuotaPaused()
        store.markLocalQuotaPaused("codex")
        store.markLocalQuotaPaused("claude")
        XCTAssertNil(store.snapshot(now:start).quotaForecast)
    }

    @MainActor func testNativeNotificationSettingsAndLanguageSwitch() throws {
        _ = NSApplication.shared
        let old = UiText.language
        defer { UiText.apply(old) }
        let service = MacNotifications(directory:root) { _,_ in XCTFail("Must not deliver while disabled") }
        try service.file.write(.init(quota:false))
        let q = providers(14)
        notify(service,q)
        let mixed = QuotaSnapshot(claude:providers(23,at:1).claude,codex:providers(68,at:1).codex,
                                  antigravity:providers(0,at:1).antigravity)
        notify(service,mixed)
        let controller = MacNotificationWindow(service:service)
        let window = try XCTUnwrap(controller.window), view = try XCTUnwrap(window.contentView)
        defer { window.close() }
        window.appearance = NSAppearance(named:.aqua)
        window.setFrameOrigin(.init(x:-20000,y:-20000))
        window.orderFront(nil)
        func descendants(_ v:NSView) -> [NSView] { [v] + v.subviews.flatMap(descendants) }
        let summary = try XCTUnwrap(descendants(view).first { $0.identifier?.rawValue=="notification-quota-summary" } as? NSTextField)
        let page = try XCTUnwrap(descendants(view).compactMap { $0 as? MacBridgeSettingsPage }.first)
        for language in ["zh-CN","en","zh-CN"] {
            UiText.apply(language)
            page.contentView.scroll(to:.zero)
            window.setContentSize(window.contentMinSize)
            view.layoutSubtreeIfNeeded()
            page.fitDocument()
            view.layoutSubtreeIfNeeded()
            XCTAssertFalse(summary.isHiddenOrHasHiddenAncestor)
            for text in language=="en" ? ["Normal","Watch usage","Depleted"] : ["用量正常","注意用量","已耗尽"] {
                XCTAssertTrue(summary.stringValue.contains(text),summary.stringValue)
            }
            XCTAssertFalse(summary.stringValue.contains("quota.level."))
            XCTAssertEqual(service.localizedHistory.count,4)
            XCTAssertTrue(service.localizedHistory[1][1].contains(language=="en" ? "Quota tight" : "额度紧张"))
            XCTAssertGreaterThanOrEqual(summary.bounds.height+1,summary.cell!.cellSize(forBounds:summary.bounds).height)
            XCTAssertFalse(page.hasHorizontalScroller)
            if let path = ProcessInfo.processInfo.environment["AIBOT_LEVEL_PREVIEWS"] {
                let url = URL(fileURLWithPath:path).appendingPathComponent(language+".png")
                if !FileManager.default.fileExists(atPath:url.path) {
                    try MacTab5UIValidation.render(view,to:url)
                    let bottom = max(0,(page.documentView?.frame.height ?? 0)-page.contentSize.height)
                    page.contentView.scroll(to:NSPoint(x:0,y:bottom))
                    page.reflectScrolledClipView(page.contentView)
                    try MacTab5UIValidation.render(view,to:url.deletingLastPathComponent().appendingPathComponent(language+"-history.png"))
                }
            }
        }
        XCTAssertEqual(service.history.count,2)
    }

    func testRangeProjectionAndIsolationAcrossFiveHourWindow() throws {
        var values = [String:MacQuotaEstimate]()
        var latest = providers(80)
        // Three half-hour samples at different rates, a brief burst at the end.
        for (index,used) in [20,21,22,23,24,25,26,27,28,38].enumerated() {
            latest = providers(100-Double(used),at:index*600,end:3*86400,short:99)
            values = capture(latest)
        }
        var s = snapshot(latest)
        s.quotaForecast = values
        let wire = try MacTab5Protocol.snapshot(s,device:"test",session:"fixture",sequence:3,command:nil)
        let data = try XCTUnwrap(MacTab5Protocol.object(wire)["data"] as? [String:Any])
        let entries = try XCTUnwrap(data["quotaForecast"] as? [String:[String:Any]])
        for id in ["codex","claude","gemini"] {
            let row = try XCTUnwrap(entries[id])
            XCTAssertEqual(row["window"] as? String,"week")
            let earliest = try XCTUnwrap(row["earliestAt"] as? Int)
            let latest = try XCTUnwrap(row["latestAt"] as? Int)
            let center = try XCTUnwrap(row["emptyAt"] as? Int)
            // 24 and 12 pp/h blend to 14.4 pp/h. Spread 1/3 gives a 12% margin.
            XCTAssertEqual(center,1_800_005_400 + 15_500)
            XCTAssertEqual(earliest,center - 1860)
            XCTAssertEqual(latest,center + 1860)
            XCTAssertLessThanOrEqual(earliest,center)
            XCTAssertLessThanOrEqual(center,latest)
            XCTAssertLessThan(earliest,latest)
            XCTAssertEqual(row["risk"] as? Bool,false)
            XCTAssertNotNil(row["daily"])
            XCTAssertNil(row["exhausted"])
        }
        let later = providers(62,at:6000,end:3*86400,short:1)
        XCTAssertTrue(capture(later).values.allSatisfy { $0.window == "short" && $0.level == .critical })
        let reset = providers(62,at:6100,end:4*86400)
        XCTAssertTrue(capture(reset).values.allSatisfy { $0.emptyAt == nil && $0.level == .normal })
    }

    func testBothPeriodsRejectWrongDurationsAndMissingReset() throws {
        var q = providers(0,short:0)
        var wrong = try XCTUnwrap(q.codex)
        wrong.weeklyWindowSeconds = 86400
        wrong.primaryWindowSeconds = 3600
        q = .init(claude:nil,codex:wrong)
        XCTAssertTrue(capture(q).isEmpty)
        let raw = #"{"five_hour":{"utilization":99},"seven_day":{"utilization":true,"resets_at":"2027-01-15T12:00:00Z"}}"#
        let invalid = try MacQuotaService.parseClaude(Data(raw.utf8),now:start)
        q = .init(claude:invalid,codex:nil)
        _ = forecast.capture(now:start,quotas:q,domestic:nil)
        XCTAssertTrue(forecast.readings.isEmpty)
        let baseline = providers(0,short:0)
        let stale = forecast.capture(now:start.addingTimeInterval(661),quotas:baseline,domestic:nil)
        XCTAssertTrue(stale.isEmpty)
    }

    func testSingleProviderDirectJumpAndReconnection() throws {
        var delivered = [String]()
        let service = MacNotifications(directory:root) { request,complete in
            delivered.append(request.content.body)
            complete(nil)
        }
        let q = providers(2)
        let state = snapshot(q)
        let filtered = QuotaSnapshot(claude:nil,codex:q.codex)
        _ = forecast.capture(now:start,quotas:filtered,domestic:nil)
        service.observe(state,deviceOnline:false,healthKeys:[],quotaReadings:forecast.readings)
        service.observe(state,deviceOnline:true,healthKeys:[],quotaReadings:forecast.readings)
        XCTAssertEqual(delivered.count,1)
        XCTAssertEqual(delivered[0].split(separator:"\n").count,1)
        XCTAssertTrue(delivered[0].contains(UiText.get("quota.level.critical")))
        XCTAssertFalse(delivered[0].contains(UiText.get("quota.level.tight")))
        let alerts = MacQuotaWarnings(directory:root)
        XCTAssertTrue(try alerts.consume(forecast.readings,at:start).isEmpty)
        let nextWeek = start.addingTimeInterval(7*86400)
        let renewed = MacQuotaEstimate(window:"week",reset:Int64(nextWeek.timeIntervalSince1970)+86400,risk:true,level:.critical)
        XCTAssertEqual(try alerts.consume([.init(provider:"codex",identity:nil,plan:"PLUS",estimate:renewed)],at:nextWeek).count,1)
    }
}
