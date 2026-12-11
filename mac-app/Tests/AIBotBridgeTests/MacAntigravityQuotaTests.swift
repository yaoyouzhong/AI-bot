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
    func testUnifiedAuthorizationGateNoLiveCLI() throws {
        let suite="GoogleGate-"+UUID().uuidString,prefs=UserDefaults(suiteName:suite)!
        defer { prefs.removePersistentDomain(forName:suite) }
        var device=MacRegisteredDevice(kind:"tab5",name:"Fixture",providers:[],quotaProviderOverrides:[:])
        let policy=MacQuotaCollectionPolicy(defaults:prefs,devices:{ [device] })
        var calls:[[String]]=[]
        func invocation(_ version:String,_ status:Int32) -> AntigravityQuotaSnapshot? {
            calls=[]
            return MacAntigravityQuota.readAuthorized(policy:policy) { args in
                calls.append(args)
                if args==["--version"] { return .init(exitCode:0,output:Data(version.utf8)) }
                if args==["login","--status"] { return .init(exitCode:status,output:Data("ignored identity fixture".utf8)) }
                return .init(exitCode:0,output:Data(fixture.utf8))
            }
        }
        XCTAssertNil(invocation("1.5.28",1)); XCTAssertEqual(calls,[["--version"],["login","--status"]]);XCTAssertEqual(policy.configuration("antigravity"),.notConfigured)
        XCTAssertNil(invocation("1.5.28",2)); XCTAssertEqual(policy.configuration("antigravity"),.unconfirmed)
        XCTAssertEqual(invocation("1.5.28",0)?.status,"ok");XCTAssertEqual(calls,[["--version"],["login","--status"],["usage","--json"]]);XCTAssertEqual(policy.configuration("antigravity"),.configured)
        device.quotaProviderOverrides=["antigravity":false]
        XCTAssertNil(invocation("1.5.28",0)); XCTAssertTrue(calls.isEmpty)
        device.quotaProviderOverrides=["antigravity":true]
        XCTAssertEqual(invocation("1.5.22",0)?.status,"unsupported_version");XCTAssertEqual(calls,[["--version"]]);XCTAssertEqual(policy.configuration("antigravity"),.unconfirmed)
        prefs.set(true,forKey:"antigravity_quota_enabled")
        XCTAssertEqual(invocation("1.5.22",0)?.status,"ok");XCTAssertEqual(calls,[["--version"],["usage","--json"]]);XCTAssertEqual(policy.configuration("antigravity"),.unconfirmed)
        XCTAssertEqual(invocation("1.5.28",1)?.status,"unavailable");XCTAssertEqual(calls,[["--version"],["login","--status"]])
    }
    func testOptOutAndLegacyCodexClaudeRemainIndependent() {
        let suite="GoogleQuotaTest-"+UUID().uuidString,defaults=UserDefaults(suiteName:suite)!;defer{defaults.removePersistentDomain(forName:suite)}
        let store=MacDataStore(defaults:defaults),now=Date();let claude=ProviderQuotaSnapshot(provider:"claude",plan:"test",primaryPercent:22,primaryResetsAt:nil,weeklyPercent:48,weeklyResetsAt:nil,resetCreditsAvailable:nil,resetCreditExpiresAt:[],updatedAt:now,stale:false)
        store.mergeQuotas(claude:claude,codex:nil);store.mergeAntigravityQuota(MacAntigravityQuota.parse(Data(fixture.utf8)));XCTAssertEqual(store.snapshot().quotas?.claude,claude);XCTAssertNotNil(store.snapshot().quotas?.antigravity);let retained=store.snapshot().quotas?.antigravity;store.markAntigravityQuotaPaused();XCTAssertEqual(store.snapshot().quotas?.claude,claude);XCTAssertEqual(store.snapshot().quotas?.antigravity?.groups,retained?.groups);XCTAssertEqual(store.snapshot().quotas?.antigravity?.updatedAt,retained?.updatedAt);XCTAssertEqual(store.snapshot().quotas?.antigravity?.stale,true)
    }
    @MainActor func testTAB5OverviewDataHintAndProjection() throws {
        _ = NSApplication.shared
        let originalLanguage=UiText.language
        let directory=FileManager.default.temporaryDirectory.appendingPathComponent("GoogleOverview-"+UUID().uuidString)
        let suite="GoogleOverview-"+UUID().uuidString, prefs=UserDefaults(suiteName:suite)!
        defer {UiText.apply(originalLanguage);prefs.removePersistentDomain(forName:suite);try? FileManager.default.removeItem(at:directory)}
        let registry=MacDeviceRegistry(directory:directory,defaults:prefs)
        let deviceId="001122334455"
        try registry.migrate(tab5:deviceId)
        let originalDevices=try registry.file.read()
        var tab5=try XCTUnwrap(registry.device("tab5"))
        XCTAssertEqual(tab5.providers,[])
        XCTAssertEqual(tab5.quotaProviderOverrides,[:])
        registry.quotaCollection.observeLocalAuthorization("codex",true)
        registry.quotaCollection.observeLocalAuthorization("antigravity",true)
        XCTAssertEqual(tab5.sources,MacDeviceRegistry.sources.map(\.0))
        XCTAssertFalse(MacDeviceRegistry.providers.map(\.0).contains("antigravity"),"Google is not a domestic polling source")
        // No host-side overview model bitmask exists: the existing page
        // transaction, defaults and saved order must remain untouched.
        let settings=MacTab5DisplaySettings(revision:"00000000",brightness:80,volume:50,muted:false,selected:-1,cycle:true,interval:15,saverMinutes:5,
            alerts:true,enabled:Array(repeating:1,count:8),order:Array(0..<8))
        try settings.validate()
        XCTAssertEqual(MacTab5DisplaySettings.pageKeys,(0..<8).map{"display.tab5.\($0)"})
        XCTAssertEqual(Set(settings.object.keys),Set(["revision","brightness","volume","muted","selected","cycle","interval","saverMinutes","alerts","enabled","order"]))
        let now=Date(timeIntervalSince1970:1957017600)
        let google=MacAntigravityQuota.parse(Data(fixture.utf8),now:now)
        XCTAssertEqual(google.groups.first{$0.id=="gemini"}?.windows.first{$0.durationSeconds==604800}?.remainingPercent,0)
        let legacy=ProviderQuotaSnapshot(provider:"codex",plan:"PLUS",primaryPercent:20,primaryResetsAt:nil,weeklyPercent:42,weeklyResetsAt:nil,
            resetCreditsAvailable:nil,resetCreditExpiresAt:[],updatedAt:now,stale:false)
        func snapshot(_ sample:AntigravityQuotaSnapshot?)->MacStatusSnapshot {
            .init(version:1,time:"12:00:00",epochUtc:Int64(now.timeIntervalSince1970),utcOffsetSeconds:0,capturedAt:now,
                  codex:.init(state:"idle",ageSeconds:nil),claude:.init(state:"idle",ageSeconds:nil),musicPlaying:nil,
                  weather:nil,stocks:nil,systemMetrics:nil,quotas:.init(claude:nil,codex:legacy,antigravity:sample),music:nil)
        }
        func packet(_ sample:AntigravityQuotaSnapshot?) throws -> [String:Any] {
            let filtered=registry.filter(snapshot(sample),kind:"tab5")
            let root=try MacTab5Protocol.object(MacTab5Protocol.snapshot(filtered,device:deviceId,session:"fixture",sequence:1,command:nil))
            return try XCTUnwrap(root["data"] as? [String:Any])
        }
        let data=try packet(google),quotas=try XCTUnwrap(data["quotas"] as? [String:Any]),wire=try XCTUnwrap(quotas["antigravity"] as? [String:Any])
        XCTAssertEqual(wire["source"] as? String,"agy_usage")
        let groups=try XCTUnwrap(wire["groups"] as? [[String:Any]])
        let gemini=try XCTUnwrap(groups.first{$0["id"] as? String=="gemini"})
        let windows=try XCTUnwrap(gemini["windows"] as? [[String:Any]])
        let weekly=try XCTUnwrap(windows.first{$0["durationSeconds"] as? Int==604800})
        XCTAssertEqual(weekly["remainingPercent"] as? Double,0,"zero weekly remaining is authoritative")
        XCTAssertEqual((quotas["codex"] as? [String:Any])?["weeklyPercent"] as? Double,42)
        let details=try XCTUnwrap(data["quotaDetails"] as? [[String:Any]])
        XCTAssertEqual(details.compactMap{$0["id"] as? String},["claude","codex","alibaba","kimi","minimax","deepseek","zhipu","stepfun","baidu","xiaomi","volcengine"])
        XCTAssertEqual(try registry.file.read(),originalDevices,"publication does not migrate or write preferences")
        // Provider choice is per device, while another selected device keeps
        // the host union active. Unchecking never replaces cached data.
        tab5.quotaProviderOverrides=["antigravity":false];try registry.update(tab5)
        XCTAssertNil((try packet(google)["quotas"] as? [String:Any])?["antigravity"])
        XCTAssertTrue(registry.quotaCollection.selected("antigravity"),"other automatic configured device still selects")
        tab5.quotaProviderOverrides=["antigravity":true];try registry.update(tab5)
        XCTAssertEqual(((try packet(google)["quotas"] as? [String:Any])?["antigravity"] as? [String:Any])?["status"] as? String,"ok")
        // The generic Model quota source and opt-out continue to gate export.
        XCTAssertNil((try packet(nil)["quotas"] as? [String:Any])?["antigravity"])
        tab5.sources.removeAll{$0=="quotas"};try registry.update(tab5)
        XCTAssertNil(try packet(google)["quotas"])
        XCTAssertEqual(registry.device("tab5")?.providers,[])
        // The ESP8266's existing independent fixed/cycle selection remains
        // reachable and is not a TAB5 overview setting.
        XCTAssertTrue(MacDisplayPolicy.modes.contains("antigravity"))
        XCTAssertEqual(MacDisplayPolicy(selectedMode:"antigravity",cycleEnabled:false,intervalSeconds:15,pages:["codex","antigravity"]).resolve(snapshot(google)),"antigravity")
        var esp=try XCTUnwrap(registry.device("esp8266"))
        esp.quotaProviderOverrides=["antigravity":true];try registry.update(esp)
        let display=MacDisplayPolicy(selectedMode:"antigravity",cycleEnabled:true,intervalSeconds:15,pages:["codex","antigravity"])
        func espWires(_ sample:AntigravityQuotaSnapshot?) throws -> [[String:Any]] {
            var source=snapshot(sample);source.displayPolicy=display
            let filtered=registry.filter(source,kind:"esp8266")
            XCTAssertEqual(filtered.displayPolicy?.pages,display.pages)
            XCTAssertEqual(filtered.displayPolicy?.selectedMode,"antigravity")
            let encoder=JSONEncoder();encoder.dateEncodingStrategy = .iso8601
            let lan=try XCTUnwrap(JSONSerialization.jsonObject(with:encoder.encode(filtered)) as? [String:Any])
            let bytes=try XCTUnwrap(SerialBridge.statusFrame(filtered))
            XCTAssertLessThanOrEqual(bytes.count,6144)
            let frame=try XCTUnwrap(JSONSerialization.jsonObject(with:Data(bytes.dropFirst(7).dropLast())) as? [String:Any])
            let usb=try XCTUnwrap(frame["data"] as? [String:Any])
            return [lan,usb]
        }
        for wire in try espWires(google) {
            let observation=try XCTUnwrap((wire["quotas"] as? [String:Any])?["antigravity"] as? [String:Any])
            XCTAssertEqual(observation["source"] as? String,"agy_usage")
            XCTAssertEqual(observation["status"] as? String,"ok")
            XCTAssertEqual(observation["stale"] as? Bool,false)
            let groups=try XCTUnwrap(observation["groups"] as? [[String:Any]])
            let model=try XCTUnwrap(groups.first{$0["id"] as? String=="gemini"})
            let windows=try XCTUnwrap(model["windows"] as? [[String:Any]])
            XCTAssertEqual(windows.first{$0["durationSeconds"] as? Int==18000}?["remainingPercent"] as? Double,37.5)
            XCTAssertEqual(windows.first{$0["durationSeconds"] as? Int==604800}?["remainingPercent"] as? Double,0)
        }
        for wire in try espWires(nil) { XCTAssertNil((wire["quotas"] as? [String:Any])?["antigravity"],"old/missing observation stays unknown") }
        esp.quotaProviderOverrides=["antigravity":false];try registry.update(esp)
        for wire in try espWires(google) { XCTAssertNil((wire["quotas"] as? [String:Any])?["antigravity"],"unchecked excludes wire even when selected for rotation") }
        XCTAssertFalse(registry.quotaCollection.selected("antigravity"),"TAB5 quotas source off + ESP provider off stops host union")
        let (editor,content)=MacTab5SettingsForm.fixture()
        let window=try XCTUnwrap(content.window)
        defer {window.close();withExtendedLifetime(editor){}}
        func descendants(_ view:NSView)->[NSView]{[view]+view.subviews.flatMap(descendants)}
        let page=try XCTUnwrap(descendants(content).compactMap{$0 as? MacBridgeSettingsPage}.first)
        let hint=try XCTUnwrap(descendants(content).compactMap{$0 as? NSTextField}.first{$0.identifier?.rawValue=="antigravity-tab5-overview-hint"})
        let draft=MacSettingsDraft.editableValues(in:content)
        let output=ProcessInfo.processInfo.environment["AIBOT_ANTIGRAVITY_QUOTA_UI_PREVIEW_DIR"].map {URL(fileURLWithPath:$0)}
        if let output {try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)}
        var geometry:[[String:Any]]=[]
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            for (size,dimensions) in [("normal",NSSize(width:640,height:700)),("minimum",window.contentMinSize)] {
                let context="\(language)-\(size)"
                window.setContentSize(dimensions);window.appearance=NSAppearance(named:.aqua);window.displayIfNeeded();content.layoutSubtreeIfNeeded()
                page.fitDocument();page.contentView.scroll(to:.zero);page.reflectScrolledClipView(page.contentView)
                content.layoutSubtreeIfNeeded();page.fitDocument()
                XCTAssertEqual(hint.stringValue,UiText.get("antigravity_quota.tab5_overview_hint"),context)
                XCTAssertTrue(hint.stringValue.contains(language=="en" ? "Overview models > Gemini (5-hour and weekly remaining)":"总览显示的模型 → Gemini（5 小时及每周剩余）"),context)
                XCTAssertTrue(hint.stringValue.contains("Google / Antigravity"),context)
                XCTAssertFalse(hint.stringValue.contains("Google / Gemini"),context)
                let local=hint.convert(hint.bounds,to:content),visible=hint.visibleRect
                let needed=hint.cell?.cellSize(forBounds:NSRect(x:0,y:0,width:hint.bounds.width,height:1024)).height ?? 0
                XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(local),context+" overview guidance outside initial viewport")
                XCTAssertGreaterThanOrEqual(visible.height+2,hint.bounds.height,context+" clipped overview guidance")
                XCTAssertGreaterThanOrEqual(hint.bounds.height+2,needed,context+" clipped wrapping guidance")
                XCTAssertEqual(MacSettingsDraft.editableValues(in:content),draft,context+" localization must not modify display draft")
                geometry.append(["language":language,"size":size,"contentWidth":Double(content.bounds.width),"contentHeight":Double(content.bounds.height),
                                 "hintWidth":Double(hint.bounds.width),"hintHeight":Double(hint.bounds.height),"neededHeight":Double(needed),"visibleHeight":Double(visible.height)])
                if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("antigravity-tab5-overview-\(context).png"))}
            }
        }
        if let output {
            try JSONSerialization.data(withJSONObject:geometry,options:[.prettyPrinted,.sortedKeys]).write(to:output.appendingPathComponent("antigravity-tab5-overview-layout.json"),options:.atomic)
        }
    }
    @MainActor func testBilingualFixtureQuotaWindow() throws {
        _ = NSApplication.shared
        let suite="GoogleQuotaUITest-"+UUID().uuidString,defaults=UserDefaults(suiteName:suite)!,original=UiText.language
        defer {defaults.removePersistentDomain(forName:suite);UiText.apply(original)}
        let store=MacDataStore(defaults:defaults),q=MacAntigravityQuota.parse(Data(fixture.utf8),now:Date(timeIntervalSince1970:1957017600))
        store.mergeAntigravityQuota(q);defaults.set(true,forKey:MacAntigravityQuota.setting)
        let output=ProcessInfo.processInfo.environment["AIBOT_ANTIGRAVITY_QUOTA_UI_PREVIEW_DIR"].map { URL(fileURLWithPath:$0) }
        if let output {try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)}
        var geometry:[[String:Any]]=[]
        func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
        func rect(_ value:NSRect)->[String:Double] {
            ["x":Double(value.minX),"y":Double(value.minY),"width":Double(value.width),"height":Double(value.height)]
        }
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            let collection=MacQuotaCollectionPolicy(defaults:defaults,devices:{[]})
            let accounts=MacDomesticQuotaWindow(service:.init(store:store),store:store,collection:collection,
                refreshAntigravity:{XCTFail("Fixture attempted CLI invocation")},defaults:defaults,loadPages:false)
            defer {accounts.stop();accounts.window?.close()}
            let window=try XCTUnwrap(accounts.window),content=try XCTUnwrap(window.contentView)
            let entry=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="model-antigravity-detail"} as? NSButton)
            let originalDomestic=accounts.selectedProviderID,originalOrder=accounts.providerDisplayOrder
            XCTAssertEqual(entry.title,"Gemini")
            entry.performClick(nil)
            XCTAssertTrue(accounts.antigravityDetailVisible)
            XCTAssertEqual(accounts.providerCount,14)
            XCTAssertEqual(accounts.providerDisplayOrder,originalOrder)
            let summary=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="model-local-summary"} as? NSTextField)
            XCTAssertTrue(summary.stringValue.contains("Gemini"));XCTAssertFalse(summary.stringValue.contains("Google / Gemini"))
            XCTAssertTrue(summary.stringValue.contains("37.5%"));XCTAssertTrue(summary.stringValue.contains("0%"))
            let rows=MacAntigravityQuotaPanel.formatRows(q)
            XCTAssertEqual(rows.count,5);XCTAssertEqual(rows[0][1],"37.5%");XCTAssertEqual(rows[1][1],"0%");XCTAssertEqual(rows[3][1],"14.25");XCTAssertEqual(rows[4][1],"—")
            for (size,dimensions) in [("normal",NSSize(width:1160,height:800)),("minimum",NSSize(width:940,height:620))] {
                window.setContentSize(dimensions);window.appearance=NSAppearance(named:.aqua);window.displayIfNeeded();content.layoutSubtreeIfNeeded()
                let context="\(language)-\(size)"
                func view(_ id:String)throws->NSView {
                    try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="antigravity-quota-"+id},context+" "+id)
                }
                XCTAssertEqual(content.bounds.width,dimensions.width,accuracy:1,context)
                XCTAssertEqual(content.bounds.height,dimensions.height,accuracy:1,context)
                let scroll=try XCTUnwrap(try view("table") as? MacSettingsTable),table=scroll.table
                table.layoutSubtreeIfNeeded()
                XCTAssertEqual(table.numberOfRows,5,context);XCTAssertEqual(table.numberOfColumns,3,context)
                let documentVisible=scroll.contentView.documentVisibleRect
                let allRows=table.rect(ofRow:0).union(table.rect(ofRow:4))
                let rowsVisible=documentVisible.insetBy(dx:-1,dy:-1).contains(allRows)
                XCTAssertTrue(rowsVisible,context+" all five quota windows visible, without scrolling")
                XCTAssertFalse(scroll.hasHorizontalScroller,context+" no horizontal scrolling")
                var measured:[[String:Any]]=[]
                let font=NSFont.systemFont(ofSize:NSFont.systemFontSize)
                for column in 0..<table.numberOfColumns {
                    let width=table.tableColumns[column].width
                    let labels=[table.tableColumns[column].title]+rows.map{$0[column]}
                    let needed=ceil(labels.map{($0 as NSString).size(withAttributes:[.font:font]).width}.max() ?? 0)+8
                    XCTAssertGreaterThanOrEqual(width+1,needed,context+" column \(column) text clipped: "+labels.joined(separator:" | "))
                    measured.append(["column":column,"actualWidth":Double(width),"neededWidth":Double(needed)])
                }
                // Verify the actual source/scope and project note are on-screen,
                // fully wrapped and not below a scrollable document or footer.
                var labels:[[String:Any]]=[]
                for id in ["heading","scope","api-note","status"] {
                    let field=try XCTUnwrap(try view(id) as? NSTextField),bounds=field.bounds
                    let local=field.convert(bounds,to:content)
                    XCTAssertFalse(field.isHiddenOrHasHiddenAncestor,context+" "+id)
                    XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(local),context+" label outside viewport: "+id)
                    let needed=field.cell?.cellSize(forBounds:NSRect(x:0,y:0,width:bounds.width,height:1024)).height ?? 0
                    XCTAssertGreaterThanOrEqual(bounds.height+2,needed,context+" wrapped label clipped: "+id)
                    XCTAssertGreaterThan(bounds.height,0,context+" "+id)
                    if id=="api-note" {XCTAssertEqual(field.stringValue,UiText.get("antigravity_quota.api_note"))}
                    labels.append(["id":id,"frame":rect(local),"neededHeight":Double(needed)])
                }
                XCTAssertFalse(descendants(content).contains{$0.identifier?.rawValue == "antigravity-quota-enabled"},context+" no separate Google collection switch")
                XCTAssertTrue(entry.state == .on,context+" local quota detail selected")
                XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(entry.convert(entry.bounds,to:content)),context+" entry outside viewport")
                XCTAssertGreaterThanOrEqual(entry.bounds.width+2,entry.intrinsicContentSize.width,context+" entry label clipped")
                for id in ["studio","refresh"] {
                    let button=try XCTUnwrap(try view(id) as? NSButton)
                    XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(button.convert(button.bounds,to:content)),context+" button outside viewport: "+id)
                    XCTAssertGreaterThanOrEqual(button.bounds.width+2,button.intrinsicContentSize.width,context+" button clipped: "+id)
                }
                geometry.append(["language":language,"size":size,"content":rect(content.bounds),"table":rect(scroll.convert(scroll.bounds,to:content)),
                                 "tableVisibleRect":rect(documentVisible),"allRows":rect(allRows),"allRowsVisible":rowsVisible,"columns":measured,"labels":labels])
                if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("antigravity-quota-\(language)-\(size).png"))}
            }
            accounts.selectProvider(originalDomestic,userAction:false)
            XCTAssertFalse(accounts.antigravityDetailVisible)
            XCTAssertFalse(descendants(content).contains{$0.identifier?.rawValue=="antigravity-quota-detail"})
            XCTAssertEqual(accounts.providerDisplayOrder,originalOrder)
            XCTAssertEqual(entry.state,.off)
            XCTAssertNil(defaults.string(forKey:"domestic_source_antigravity"))
        }
        if let output {
            let bytes=try JSONSerialization.data(withJSONObject:geometry,options:[.prettyPrinted,.sortedKeys])
            try bytes.write(to:output.appendingPathComponent("antigravity-quota-layout.json"),options:.atomic)
        }
    }

    @MainActor func testUnifiedQuotaManualRefreshRespectsDeviceSelection() async throws {
        _ = NSApplication.shared
        let suite="GoogleUnifiedQuota-"+UUID().uuidString,defaults=UserDefaults(suiteName:suite)!,original=UiText.language
        defer {defaults.removePersistentDomain(forName:suite);UiText.apply(original)}
        UiText.apply("en")
        let store=MacDataStore(defaults:defaults)
        let q=MacAntigravityQuota.parse(Data(fixture.utf8),now:Date())
        var device=MacRegisteredDevice(kind:"tab5",name:"Synthetic",quotaProviderOverrides:["antigravity":true])
        let collection=MacQuotaCollectionPolicy(defaults:defaults,devices:{[device]})
        collection.observeLocalAuthorization("antigravity",true)
        var refreshCount=0
        let controller=MacDomesticQuotaWindow(service:.init(store:store),store:store,collection:collection,
            refreshLocal:{XCTFail("Gemini refresh must not query other providers")},refreshAntigravity:{refreshCount+=1;store.mergeAntigravityQuota(q)},
            defaults:defaults,loadPages:false)
        defer {controller.stop();controller.window?.close()}
        let content=try XCTUnwrap(controller.window?.contentView)
        func descendants(_ view:NSView)->[NSView]{[view]+view.subviews.flatMap(descendants)}
        let entry=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="model-antigravity-detail"} as? NSButton)
        entry.performClick(nil)
        let panel=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="antigravity-quota-detail"} as? MacAntigravityQuotaPanel)
        let button=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="antigravity-quota-refresh"} as? NSButton)
        let status=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="antigravity-quota-status"} as? NSTextField)
        let table=try XCTUnwrap(descendants(content).first{$0.identifier?.rawValue=="antigravity-quota-table"} as? MacSettingsTable)
        XCTAssertEqual(refreshCount,0);XCTAssertTrue(table.rows.isEmpty);XCTAssertTrue(status.stringValue.contains(UiText.get("antigravity_quota.waiting")))
        XCTAssertTrue(button.isEnabled)
        button.performClick(nil)
        for _ in 0..<40 where refreshCount==0 || !button.isEnabled {try await Task.sleep(nanoseconds:25_000_000)}
        XCTAssertEqual(refreshCount,1);XCTAssertTrue(button.isEnabled)
        guard table.rows.count==5 else{XCTFail("Expected the actual five official fixture windows");return}
        XCTAssertEqual(table.rows[1][1],"0%");XCTAssertEqual(table.rows[4][1],"—")
        XCTAssertTrue(status.stringValue.contains(UiText.get("antigravity_quota.ok")))
        store.markAntigravityQuotaPaused();panel.present()
        XCTAssertTrue(status.stringValue.contains(UiText.get("antigravity_quota.cached_at").replacingOccurrences(of:"{0}",with:"").trimmingCharacters(in:.whitespaces)))
        device.quotaProviderOverrides=["antigravity":false];panel.present()
        XCTAssertFalse(button.isEnabled)
        XCTAssertTrue(status.stringValue.contains(UiText.get("antigravity_quota.off")))
        XCTAssertEqual(table.rows[1][1],"0%") // retained, explicitly cached
        panel.requestRefresh()
        XCTAssertEqual(refreshCount,1)
        XCTAssertEqual(device.quotaProviderOverrides,["antigravity":false])
        XCTAssertNil(defaults.object(forKey:MacAntigravityQuota.setting))
    }

}
