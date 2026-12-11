import XCTest
import AppKit
@testable import AIBotBridge

final class MacAntigravityQuotaTests: XCTestCase {
    private let fixture = #"""
    {"status":"SUCCESS","response":"private text must not be forwarded","command":{"name":"usage","data":{"groups":[
      {"name":"untrusted name","buckets":[
        {"id":"gemini-weekly","window":"weekly","remaining_fraction":0,"reset_time":"2032-01-09T08:00:00Z"},
        {"id":"gemini-5h","window":"5h","remaining_fraction":0.375,"reset_time":"2032-01-06T14:09:00Z"}]},
      {"name":"ignored","buckets":[{"id":"3p-weekly","window":"weekly","remaining_amount":14.25,"reset_time":"1970-01-01T00:00:00Z"},{"id":"3p-5h","window":"5h","remaining_fraction":0.8,"disabled":true}]},
      {"name":"ignored","buckets":[{"id":"gemini-argon-wtu-weekly","window":"weekly","remaining_amount":0}]},
      {"name":"not a real group","buckets":[{"id":"other","window":"monthly","remaining_fraction":0.9}]}
    ]}}}
    """#
    func testGroupedQuotaDoesNotInventValues() throws {
        let now=ISO8601DateFormatter().date(from:"2032-01-06T13:00:00Z")!
        let q=MacAntigravityQuota.parse(Data(fixture.utf8),now:now)
        XCTAssertEqual(q.source,"agy_usage");XCTAssertEqual(q.status,"ok");XCTAssertEqual(q.groups.map(\.id),["gemini","claude_gpt","gemini_argon"]);XCTAssertEqual(q.updatedAt,now);XCTAssertFalse(q.stale)
        let gemini=q.groups[0].windows;XCTAssertEqual(gemini.map(\.durationSeconds),[18000,604800]);XCTAssertEqual(gemini[0].remainingPercent,37.5);XCTAssertEqual(gemini[1].remainingPercent,0);XCTAssertNotNil(gemini[0].resetAt)
        let third=q.groups[1].windows;XCTAssertEqual(third[0].disabled,true);XCTAssertNil(third[0].remainingPercent);XCTAssertNil(third[0].remainingCount);XCTAssertEqual(third[1].remainingCount,14.25);XCTAssertNil(third[1].resetAt)
        XCTAssertNil(q.groups[2].windows[0].remainingCount);XCTAssertEqual(MacAntigravityQuota.parse(Data(fixture.utf8),allowZeroCount:true).groups[2].windows[0].remainingCount,0)
        let encoded=String(decoding:try JSONEncoder().encode(q),as:UTF8.self);XCTAssertFalse(encoded.contains("private text"));XCTAssertFalse(encoded.contains("untrusted name"))
        XCTAssertNil(MacAntigravityQuota.parse(Data(fixture.replacingOccurrences(of:"0.375",with:"1.5").utf8)).groups[0].windows[0].remainingPercent)
        XCTAssertNil(MacAntigravityQuota.parse(Data(fixture.replacingOccurrences(of:"2032-01-06T14:09:00Z",with:"2032-01-06T14:09:00").utf8)).groups[0].windows[0].resetAt)
        XCTAssertEqual(MacAntigravityQuota.parse(Data(fixture.replacingOccurrences(of:"gemini-weekly",with:"gemini-5h").utf8)).status,"unsupported_format")
        XCTAssertEqual(MacAntigravityQuota.parse(Data("{".utf8)).status,"unsupported_format")
        XCTAssertEqual(MacAntigravityQuota.parse(Data(#"{"status":"FAILED"}"#.utf8)).status,"unavailable")
        let stale=MacAntigravityQuota.merge(MacAntigravityQuota.missing("unavailable"),previous:q);XCTAssertTrue(stale.stale);XCTAssertEqual(stale.updatedAt,now);XCTAssertEqual(stale.groups,q.groups)
    }
    func testVersionGateAndNoRealCLI() {
        XCTAssertTrue(MacAntigravityQuota.supportedVersion("Antigravity CLI version 1.5.22"));XCTAssertTrue(MacAntigravityQuota.supportedVersion("v1.6.0"));XCTAssertFalse(MacAntigravityQuota.supportedVersion("1.5.21"));XCTAssertFalse(MacAntigravityQuota.supportedVersion("unknown response 1.5.22"))
        var calls:[[String]]=[]
        func invoke(_ version:String?,usageCode:Int32=0)->AntigravityQuotaSnapshot {calls=[];return MacAntigravityQuota.read { args in
            calls.append(args)
            if args==["--version"] {return version.map {.init(exitCode:0,output:Data($0.utf8))}}
            return .init(exitCode:usageCode,output:Data(fixture.utf8))
        }}
        XCTAssertEqual(invoke(nil).status,"not_installed");XCTAssertEqual(calls,[["--version"]]);XCTAssertEqual(invoke("1.5.21").status,"unsupported_version");XCTAssertEqual(calls,[["--version"]]);XCTAssertEqual(invoke("1.5.22",usageCode:1).status,"unavailable");XCTAssertEqual(calls,[["--version"],["usage","--json"]]);XCTAssertNil(invoke("1.5.22").groups[2].windows[0].remainingCount);XCTAssertEqual(invoke("1.5.28").groups[2].windows[0].remainingCount,0)
    }
    func testOptOutAndLegacyCodexClaudeRemainIndependent() {
        let suite="GoogleQuotaTest-"+UUID().uuidString,defaults=UserDefaults(suiteName:suite)!;defer{defaults.removePersistentDomain(forName:suite)}
        let store=MacDataStore(defaults:defaults),now=Date();let claude=ProviderQuotaSnapshot(provider:"claude",plan:"test",primaryPercent:22,primaryResetsAt:nil,weeklyPercent:48,weeklyResetsAt:nil,resetCreditsAvailable:nil,resetCreditExpiresAt:[],updatedAt:now,stale:false)
        store.mergeQuotas(claude:claude,codex:nil);store.mergeAntigravityQuota(MacAntigravityQuota.parse(Data(fixture.utf8)));XCTAssertEqual(store.snapshot().quotas?.claude,claude);XCTAssertNotNil(store.snapshot().quotas?.antigravity);store.mergeAntigravityQuota(nil);XCTAssertEqual(store.snapshot().quotas?.claude,claude);XCTAssertNil(store.snapshot().quotas?.antigravity)
    }
    @MainActor func testBilingualFixtureQuotaWindow() throws {
        _ = NSApplication.shared
        let suite="GoogleQuotaUITest-"+UUID().uuidString,defaults=UserDefaults(suiteName:suite)!,original=UiText.language
        defer {defaults.removePersistentDomain(forName:suite);UiText.apply(original)}
        let store=MacDataStore(defaults:defaults),q=MacAntigravityQuota.parse(Data(fixture.utf8),now:Date(timeIntervalSince1970:1957017600))
        store.mergeAntigravityQuota(q);defaults.set(true,forKey:MacAntigravityQuota.setting)
        let output=ProcessInfo.processInfo.environment["AIBOT_ANTIGRAVITY_QUOTA_UI_PREVIEW_DIR"].map { URL(fileURLWithPath:$0) }
        if let output {try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)}
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            let panel=MacAntigravityQuotaWindow(store:store,defaults:defaults,refresh:{XCTFail("Fixture attempted CLI invocation")})
            defer {panel.window?.close()}
            let rows=MacAntigravityQuotaWindow.formatRows(q),window=try XCTUnwrap(panel.window),content=try XCTUnwrap(window.contentView)
            XCTAssertEqual(rows.count,5);XCTAssertEqual(rows[0][1],"37.5%");XCTAssertEqual(rows[1][1],"0%");XCTAssertEqual(rows[3][1],"14.25");XCTAssertEqual(rows[4][1],"—")
            for (size,dimensions) in [("normal",NSSize(width:680,height:510)),("minimum",NSSize(width:600,height:420))] {
                window.setContentSize(dimensions);window.appearance=NSAppearance(named:.aqua);window.displayIfNeeded();content.layoutSubtreeIfNeeded()
                if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("antigravity-quota-\(language)-\(size).png"))}
            }
        }
    }

}
