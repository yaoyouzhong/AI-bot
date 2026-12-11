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
        var geometry:[[String:Any]]=[]
        func descendants(_ view:NSView)->[NSView] { [view]+view.subviews.flatMap(descendants) }
        func rect(_ value:NSRect)->[String:Double] {
            ["x":Double(value.minX),"y":Double(value.minY),"width":Double(value.width),"height":Double(value.height)]
        }
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            let panel=MacAntigravityQuotaWindow(store:store,defaults:defaults,refresh:{XCTFail("Fixture attempted CLI invocation")})
            defer {panel.window?.close()}
            let rows=MacAntigravityQuotaWindow.formatRows(q),window=try XCTUnwrap(panel.window),content=try XCTUnwrap(window.contentView)
            XCTAssertEqual(rows.count,5);XCTAssertEqual(rows[0][1],"37.5%");XCTAssertEqual(rows[1][1],"0%");XCTAssertEqual(rows[3][1],"14.25");XCTAssertEqual(rows[4][1],"—")
            for (size,dimensions) in [("normal",NSSize(width:680,height:510)),("minimum",NSSize(width:600,height:420))] {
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
                for id in ["enabled","studio","refresh"] {
                    let button=try XCTUnwrap(try view(id) as? NSButton)
                    XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(button.convert(button.bounds,to:content)),context+" button outside viewport: "+id)
                    XCTAssertGreaterThanOrEqual(button.bounds.width+2,button.intrinsicContentSize.width,context+" button clipped: "+id)
                }
                geometry.append(["language":language,"size":size,"content":rect(content.bounds),"table":rect(scroll.convert(scroll.bounds,to:content)),
                                 "tableVisibleRect":rect(documentVisible),"allRows":rect(allRows),"allRowsVisible":rowsVisible,"columns":measured,"labels":labels])
                if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("antigravity-quota-\(language)-\(size).png"))}
            }
        }
        if let output {
            let bytes=try JSONSerialization.data(withJSONObject:geometry,options:[.prettyPrinted,.sortedKeys])
            try bytes.write(to:output.appendingPathComponent("antigravity-quota-layout.json"),options:.atomic)
        }
    }

}
