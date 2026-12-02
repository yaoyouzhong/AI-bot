import XCTest
import AppKit
import WebKit
import MacKeychainSupport
@testable import AIBotBridge

final class MacCodingPlanAlignmentTests: XCTestCase {
    private func defaults() -> UserDefaults {
        let name = "coding-alignment-"+UUID().uuidString
        let value = UserDefaults(suiteName:name)!
        addTeardownBlock { value.removePersistentDomain(forName:name) }
        return value
    }
    private func quota(_ provider:String, _ name:String, balance:Double? = nil, percent:Double? = nil) -> DomesticProviderQuotaSnapshot {
        .init(provider:provider,plan:name,primaryPercent:nil,primaryResetsAt:nil,weeklyPercent:nil,weeklyResetsAt:nil,balance:balance,usedCost:nil,currency:balance == nil ? nil:"CNY",updatedAt:Date(),stale:false,planPercent:percent)
    }
    private func qwen(_ statuses:[String] = ["VALID"], used:Double = 0, total:Double = 6000, reset:String = "2026-12-03 00:00:00", start:String? = nil) throws -> DomesticProviderQuotaSnapshot {
        let q: [String:Any] = ["per5HourUsedQuota":used,"per5HourTotalQuota":total,"per5HourQuotaNextRefreshTime":"2026-11-27 18:00:00","perWeekUsedQuota":9000,"perWeekTotalQuota":45000,"perWeekQuotaNextRefreshTime":"2026-11-30 00:00:00","perBillMonthUsedQuota":22500,"perBillMonthTotalQuota":90000,"perBillMonthQuotaNextRefreshTime":reset]
        let rows: [[String:Any]] = statuses.map { status in
            var row: [String:Any] = ["status":status,"codingPlanQuotaInfo":q]
            if let start { row["startTime"] = start; row["endTime"] = reset }
            return row
        }
        let data = try JSONSerialization.data(withJSONObject:["success":true,"data":["codingPlanInstanceInfos":rows]])
        return try MacDomesticSources.parse("qwen",mode:"coding",bytes:data)
    }
    func testLegacySelectionAndNewSubscriptionDefault() throws {
        let prefs = defaults(), old = MacDataStore(defaults:prefs)
        prefs.set("balance",forKey:"domestic_source_qwen")
        old.updateDomestic(quota("alibaba","阿里云现金余额",balance:12))
        let restored = MacDataStore(defaults:prefs)
        XCTAssertEqual(restored.selectedDomesticMode("qwen"),"balance")
        XCTAssertEqual(restored.domesticContentSnapshot("qwen",mode:"balance")?.balance,12)
        XCTAssertNil(restored.domesticContentSnapshot("qwen",mode:"coding"))
        let fresh = MacDataStore(defaults:defaults())
        XCTAssertEqual(fresh.selectedDomesticMode("qwen"),"coding")
        XCTAssertEqual(fresh.selectedDomesticMode("baidu"),"token")
        XCTAssertEqual(fresh.selectedDomesticMode("zhipu"),"plan")
        XCTAssertEqual(fresh.selectedDomesticMode("stepfun"),"coding")
    }
    func testIndependentStatisticsAndFailureRetention() throws {
        let store = MacDataStore(defaults:defaults())
        for (mode,value) in [("token",quota("baidu","Token Plan",percent:20)),("package",quota("baidu","模型资源包",percent:80)),("balance",quota("baidu","百度云现金余额",balance:12))] {
            let revision = store.selectDomesticContent("baidu",mode:mode)
            XCTAssertNil(store.snapshot().domesticQuotas?.baidu)
            XCTAssertTrue(store.updateDomesticContent(value,provider:"baidu",mode:mode,generation:revision))
        }
        for (mode,expected) in [("token",20.0),("package",80.0),("balance",12.0)] {
            let revision = store.selectDomesticContent("baidu",mode:mode)
            store.markDomesticContentStale("baidu",mode:mode,generation:revision)
            let value = try XCTUnwrap(store.snapshot().domesticQuotas?.baidu)
            XCTAssertEqual(value.balance ?? value.planPercent,expected); XCTAssertTrue(value.stale)
        }
    }
    func testLateResponseCannotReplaceNewSelection() throws {
        let store = MacDataStore(defaults:defaults())
        let initial = store.selectDomesticContent("qwen",mode:"coding")
        XCTAssertTrue(store.updateDomesticContent(try qwen(),provider:"qwen",mode:"coding",generation:initial))
        let wallet = store.selectDomesticContent("qwen",mode:"balance")
        XCTAssertNil(store.snapshot().domesticQuotas?.alibaba)
        XCTAssertFalse(store.updateDomesticContent(try qwen(used:1000),provider:"qwen",mode:"coding",generation:initial))
        XCTAssertTrue(store.updateDomesticContent(quota("alibaba","现金余额",balance:15),provider:"qwen",mode:"balance",generation:wallet))
        XCTAssertEqual(store.snapshot().domesticQuotas?.alibaba?.balance,15)
        _ = store.selectDomesticContent("qwen",mode:"coding")
        XCTAssertFalse(store.updateDomesticContent(try qwen(used:1000),provider:"qwen",mode:"coding",generation:initial))
        XCTAssertEqual(store.snapshot().domesticQuotas?.alibaba?.primaryPercent,0)
    }
    func testIndependentStatisticsRestoreAfterRestart() throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs)
        let coding = store.selectDomesticContent("qwen",mode:"coding")
        XCTAssertTrue(store.updateDomesticContent(try qwen(),provider:"qwen",mode:"coding",generation:coding))
        let wallet = store.selectDomesticContent("qwen",mode:"balance")
        XCTAssertTrue(store.updateDomesticContent(quota("alibaba","现金余额",balance:15),provider:"qwen",mode:"balance",generation:wallet))
        let restored = MacDataStore(defaults:prefs)
        XCTAssertEqual(restored.selectedDomesticMode("qwen"),"balance")
        XCTAssertEqual(restored.snapshot().domesticQuotas?.alibaba?.balance,15)
        restored.selectDomesticContent("qwen",mode:"coding")
        XCTAssertEqual(restored.snapshot().domesticQuotas?.alibaba?.weeklyPercent,20)
    }
    func testNamesAndAccountWindowOffscreen() throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs)
        let revision = store.selectDomesticContent("zhipu",mode:"plan")
        XCTAssertTrue(store.updateDomesticContent(quota("zhipu","GLM Coding Plan",percent:25),provider:"zhipu",mode:"plan",generation:revision))
        let window = MacDomesticQuotaWindow(service:.init(store:store),store:store,defaults:prefs,loadPages:false)
        defer { window.stop(); window.window?.close() }
        window.selectProvider("zhipu",userAction:false)
        XCTAssertTrue(window.accountSummary.hasPrefix("Coding Plan"))
        XCTAssertEqual(window.selectedContentLabels,["Coding Plan","API 账户余额"])
        XCTAssertFalse(window.accountSummary.contains("GLM Coding Plan"))
        XCTAssertEqual(store.snapshot().domesticQuotas?.zhipu?.plan,"Coding Plan")
        window.selectContentMode("console")
        XCTAssertEqual(window.accountSummary,"尚无成功账户数据")
        let wallet = store.domesticGeneration("zhipu")
        XCTAssertTrue(store.updateDomesticContent(quota("zhipu","开放平台余额",balance:10),provider:"zhipu",mode:"console",generation:wallet))
        XCTAssertTrue(window.accountSummary.contains("10.00"))
        window.selectContentMode("plan")
        XCTAssertTrue(window.accountSummary.hasPrefix("Coding Plan"))
        for (raw,expected) in [("百炼 Token Plan","Token Plan"),("Kimi Coding Plan","Coding Plan"),("MiMo Token Plan","Token Plan"),("MiniMax M Plan","Token Plan"),("M Plan","Token Plan"),("Step Plan","Coding Plan"),("百度云现金余额","百度云现金余额")] {
            XCTAssertEqual(MacDomesticSources.displayName(raw),expected)
        }
        let view = try XCTUnwrap(window.window?.contentView)
        view.layoutSubtreeIfNeeded()
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
        view.cacheDisplay(in:view.bounds,to:bitmap)
        XCTAssertGreaterThan(bitmap.pixelsWide,0)
        let png = try XCTUnwrap(bitmap.representation(using:.png,properties:[:]))
        try png.write(to:URL(fileURLWithPath:NSTemporaryDirectory()).appendingPathComponent("aibot-mac-model-account-preview.png"))
    }
    func testDeepSeekUnsavedCredentialDraftRetainsSelectedMode() throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs)
        prefs.set("console",forKey:"domestic_source_deepseek")
        let window = MacDomesticQuotaWindow(service:.init(store:store),store:store,defaults:prefs,loadPages:false)
        defer { window.stop(); window.window?.close() }
        window.selectProvider("deepseek",userAction:false)
        XCTAssertEqual(window.selectedContentMode,"console")
        window.selectContentMode("api")
        func fields(_ view: NSView) -> [NSSecureTextField] {
            (view as? NSSecureTextField).map { [$0] } ?? view.subviews.flatMap(fields)
        }
        let field = try XCTUnwrap(fields(try XCTUnwrap(window.window?.contentView)).first { $0.placeholderString?.hasPrefix("API Key") == true })
        field.stringValue = "synthetic-unsaved-draft"
        window.selectProvider("qwen",userAction:false)
        window.selectProvider("deepseek",userAction:false)
        XCTAssertEqual(window.selectedContentMode,"api")
        XCTAssertEqual(field.stringValue,"synthetic-unsaved-draft")
    }
    func testZhipuPersonalPlanAndFailureRetention() throws {
        let request = try MacDomesticSources.request("zhipu",.init(mode:"plan",key:"synthetic-key"))
        XCTAssertEqual(request.url?.absoluteString,"https://open.bigmodel.cn/api/monitor/usage/quota/limit")
        XCTAssertEqual(request.value(forHTTPHeaderField:"Authorization"),"synthetic-key")
        let good = Data(#"{"success":true,"code":200,"data":{"limits":[{"type":"TOKENS_LIMIT","unit":3,"number":5,"percentage":0,"nextResetTime":1793491200000},{"type":"TOKENS_LIMIT","unit":6,"number":1,"percentage":60,"nextResetTime":1794096000000},{"type":"TIME_LIMIT","unit":3,"number":5,"percentage":90}]}}"#.utf8)
        let value = try MacDomesticSources.parse("zhipu",mode:"plan",bytes:good)
        XCTAssertEqual(value.primaryPercent,0); XCTAssertEqual(value.weeklyPercent,60)
        XCTAssertEqual(value.primaryWindowSeconds,18000); XCTAssertEqual(value.weeklyWindowSeconds,604800)
        XCTAssertEqual(value.primaryResetsAt,Date(timeIntervalSince1970:1793491200))
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("zhipu",mode:"plan")
        XCTAssertTrue(store.updateDomesticContent(value,provider:"zhipu",mode:"plan",generation:generation))
        XCTAssertThrowsError(try MacDomesticSources.parse("zhipu",mode:"plan",bytes:Data(#"{"success":false,"code":401}"#.utf8)))
        store.markDomesticContentStale("zhipu",mode:"plan",generation:generation)
        XCTAssertEqual(store.snapshot().domesticQuotas?.zhipu?.weeklyPercent,60)
    }
    func testGLMMirrorPlanOffscreen() throws {
        let store = MacDataStore(defaults:defaults())
        let value = try MacDomesticSources.parse("zhipu",mode:"plan",bytes:Data(#"{"success":true,"data":{"limits":[{"type":"TOKENS_LIMIT","unit":3,"number":5,"percentage":20},{"type":"TOKENS_LIMIT","unit":6,"number":1,"percentage":60}]}}"#.utf8))
        let generation = store.selectDomesticContent("zhipu",mode:"plan")
        XCTAssertTrue(store.updateDomesticContent(value,provider:"zhipu",mode:"plan",generation:generation))
        let reader = SessionActivityReader(metadata:MacActivitySampler(scan:{ _ in MacActivityTotals() }))
        var snapshot = reader.capture(extras:store.snapshot())
        snapshot.displayPolicy = MacDisplayPolicy(selectedMode:"domestic_zhipu",cycleEnabled:false,intervalSeconds:15,pages:["domestic_zhipu"])
        XCTAssertEqual(snapshot.domesticQuotas?.zhipu?.primaryPercent,20)
        XCTAssertEqual(snapshot.domesticQuotas?.zhipu?.weeklyPercent,60)
        XCTAssertNil(snapshot.domesticQuotas?.zhipu?.balance)
        let view = MacMirrorView(frame:NSRect(x:0,y:0,width:240,height:240))
        view.capture = { snapshot }
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
        view.cacheDisplay(in:view.bounds,to:bitmap)
        let png = try XCTUnwrap(bitmap.representation(using:.png,properties:[:]))
        try png.write(to:URL(fileURLWithPath:NSTemporaryDirectory()).appendingPathComponent("aibot-mac-glm-plan-preview.png"))
    }
    func testQwenThreeWindowsAndZero() throws {
        let value = try qwen()
        XCTAssertEqual(value.primaryPercent,0)
        XCTAssertEqual(value.weeklyPercent,20)
        XCTAssertEqual(value.planPercent,25)
        XCTAssertEqual(value.primaryWindowSeconds,18000)
        XCTAssertEqual(value.weeklyWindowSeconds,604800)
        XCTAssertEqual(value.primaryResetsAt,ISO8601DateFormatter().date(from:"2026-11-27T10:00:00Z"))
        XCTAssertEqual(value.weeklyResetsAt,ISO8601DateFormatter().date(from:"2026-11-29T16:00:00Z"))
        XCTAssertEqual(value.planResetsAt,ISO8601DateFormatter().date(from:"2026-12-02T16:00:00Z"))
    }
    func testQwenInvalidResponsesRetainCache() throws {
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("qwen",mode:"coding")
        let before = try qwen()
        XCTAssertTrue(store.updateDomesticContent(before,provider:"qwen",mode:"coding",generation:generation))
        XCTAssertThrowsError(try qwen(["INVALID"]))
        XCTAssertThrowsError(try qwen(["VALID","VALID"]))
        XCTAssertThrowsError(try qwen(used:-1))
        XCTAssertThrowsError(try qwen(total:0))
        XCTAssertEqual(store.domesticContentSnapshot("qwen",mode:"coding"),before)
    }
    func testQwenMonthlyResetWithoutInventedDuration() throws {
        for (start,reset,days) in [("2026-02-01 00:00:00","2026-03-01 00:00:00",28),("2026-01-01 00:00:00","2026-02-01 00:00:00",31),("","",0),("","2026-04-01 00:00:00",0)] {
            let prefs = defaults(), store = MacDataStore(defaults:prefs)
            let generation = store.selectDomesticContent("qwen",mode:"coding")
            let value = try qwen(reset:reset,start:start.isEmpty ? nil:start)
            let duration: Int64? = days == 0 ? nil:Int64(days*86400)
            XCTAssertEqual(value.planWindowSeconds,duration)
            XCTAssertTrue(store.updateDomesticContent(value,provider:"qwen",mode:"coding",generation:generation))
            let restored = MacDataStore(defaults:prefs).snapshot().domesticQuotas?.alibaba
            XCTAssertEqual(restored?.planResetsAt,value.planResetsAt)
            XCTAssertEqual(restored?.planWindowSeconds,duration)
            if reset.isEmpty { XCTAssertNil(value.planResetsAt) } else { XCTAssertNotNil(value.planResetsAt) }
        }
    }
    func testMiniMaxCurrentChinaEntryAndCredential() throws {
        let saved = try JSONEncoder().encode(MacDomesticCredential(mode:"api",key:"synthetic-key"))
        let credential = try JSONDecoder().decode(MacDomesticCredential.self,from:saved)
        let request = try MacDomesticSources.request("minimax",credential)
        XCTAssertEqual(request.url?.absoluteString,"https://www.minimax.cn/v1/token_plan/remains")
        XCTAssertEqual(request.value(forHTTPHeaderField:"Authorization"),"Bearer synthetic-key")
        XCTAssertEqual(MacModelAccountCatalog.entry("minimax",mode:"api")?.host,"platform.minimax.cn")
    }
    func testMiniMaxExactWebCapture() throws {
        let paths = ["/v1/token_plan/remains","/v1/api/openplatform/coding_plan/remains","/backend/account/token_plan/remains_percent"]
        for host in ["www.minimax.cn","platform.minimax.cn","www.minimaxi.com","platform.minimaxi.com"] {
            for path in paths {
                XCTAssertTrue(MacDomesticBrowser.endpoint(provider:"minimax",url:URL(string:"https://"+host+path)!))
                for bad in ["https://"+host+":444"+path,"https://"+host+".invalid"+path,"https://"+host+path+"/","https://"+host+path.uppercased()] {
                    XCTAssertFalse(MacDomesticBrowser.endpoint(provider:"minimax",url:URL(string:bad)!))
                }
            }
        }
        XCTAssertGreaterThan(try MacDomesticCaptureValidation.run(),30)
    }
    func testMiniMaxInvalidStatusPreservesLastSuccess() throws {
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("minimax",mode:"api")
        let good = Data(#"{"base_resp":{"status_code":0},"data":{"items":[{"model_name":"general","current_weekly_used_percent":30}]}}"#.utf8)
        let value = try MacDomesticSources.parse("minimax",mode:"api",bytes:good)
        XCTAssertTrue(store.updateDomesticContent(value,provider:"minimax",mode:"api",generation:generation))
        XCTAssertThrowsError(try MacDomesticSources.parse("minimax",mode:"api",bytes:Data(#"{"base_resp":{"status_code":401},"data":{"items":[{"model_name":"general","current_weekly_used_percent":99}]}}"#.utf8)))
        store.markDomesticContentStale("minimax",mode:"api",generation:generation)
        XCTAssertEqual(store.snapshot().domesticQuotas?.miniMax?.weeklyPercent,30)
    }
    func testMiMoManagementAndCreditsFailureRetention() throws {
        XCTAssertEqual(MacModelAccountCatalog.entry("xiaomi",mode:"console")?.fragment,"/console/plan-manage")
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("xiaomi",mode:"console")
        let value = try MacDomesticSources.parse("xiaomi",mode:"console",bytes:Data(#"{"data":{"totalCredits":100,"usedCredits":20}}"#.utf8))
        XCTAssertTrue(store.updateDomesticContent(value,provider:"xiaomi",mode:"console",generation:generation))
        XCTAssertThrowsError(try MacDomesticSources.parse("xiaomi",mode:"console",bytes:Data(#"{"success":false,"data":{"usedPercent":90}}"#.utf8)))
        XCTAssertEqual(store.snapshot().domesticQuotas?.xiaomi?.planPercent,20)
    }
    private func checkEntry(_ provider:String,_ mode:String, _ path:String) throws {
        let url = try XCTUnwrap(MacModelAccountCatalog.entry(provider,mode:mode))
        XCTAssertEqual(url.path.trimmingCharacters(in:CharacterSet(charactersIn:"/")),path.trimmingCharacters(in:CharacterSet(charactersIn:"/")))
        XCTAssertTrue(MacModelAccountCatalog.navigationAllowed(url,provider:provider,mainFrame:true))
        XCTAssertTrue(MacDomesticPlanPage.supports(provider,mode:mode))
        XCTAssertTrue(MacDomesticSources.modes(provider).contains(where:{$0.0 == mode}))
        if provider != "huawei" { XCTAssertTrue(MacDomesticPlanPage.allows(provider,mode:mode,url:url)) }
        XCTAssertFalse(MacDomesticPlanPage.allows(provider,mode:mode,url:URL(string:"https://"+url.host!+".invalid"+url.path)!))
    }
    func testVolcenginePlan() throws {
        try checkEntry("volcengine","coding","/ark/region:ark+cn-beijing/codingPlan")
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("volcengine",mode:"coding")
        let value = try MacDomesticPlanPage.parse("volcengine",mode:"coding",rows:[["label":"每周","percent":20]])
        XCTAssertTrue(store.updateDomesticContent(value,provider:"volcengine",mode:"coding",generation:generation))
        XCTAssertEqual(store.domesticContentSnapshot("volcengine",mode:"coding")?.weeklyPercent,20)
        XCTAssertNil(store.snapshot().domesticQuotas?["volcengine"])
    }
    func testTencentSeparatePlans() throws {
        try checkEntry("tencent","coding","/tokenhub/codingplan")
        try checkEntry("tencent","token","/tokenhub/tokenplan")
        XCTAssertFalse(MacDomesticPlanPage.allows("tencent",mode:"coding",url:URL(string:"https://console.cloud.tencent.com/tokenhub/tokenplan")!))
        let store = MacDataStore(defaults:defaults())
        for (mode,pct) in [("coding",20.0),("token",80.0)] {
            let generation = store.selectDomesticContent("tencent",mode:mode)
            let value = try MacDomesticPlanPage.parse("tencent",mode:mode,rows:[["label":"每周","percent":pct]])
            XCTAssertTrue(store.updateDomesticContent(value,provider:"tencent",mode:mode,generation:generation))
        }
        XCTAssertEqual(store.domesticContentSnapshot("tencent",mode:"coding")?.weeklyPercent,20)
        XCTAssertEqual(store.domesticContentSnapshot("tencent",mode:"token")?.weeklyPercent,80)
    }
    func testBaiduTokenSeparateFromResourcePackage() throws {
        try checkEntry("baidu","token","/qianfan/resource/token-plan")
        XCTAssertTrue(MacDomesticSources.modes("baidu").contains(where:{$0.0 == "package"}))
        XCTAssertFalse(MacDomesticPlanPage.supports("baidu",mode:"package"))
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("baidu",mode:"token")
        XCTAssertTrue(store.updateDomesticContent(try MacDomesticPlanPage.parse("baidu",mode:"token",rows:[["label":"每周","percent":30]]),provider:"baidu",mode:"token",generation:generation))
        XCTAssertNil(store.domesticContentSnapshot("baidu",mode:"package"))
    }
    func testStepfunPlanSeparateFromWallet() throws {
        try checkEntry("stepfun","coding","/step-plan")
        XCTAssertTrue(MacDomesticSources.modes("stepfun").contains(where:{$0.0 == "api"}))
        XCTAssertFalse(MacDomesticPlanPage.supports("stepfun",mode:"api"))
        let wallet = try MacDomesticSources.parse("stepfun",mode:"api",bytes:Data(#"{"object":"account","type":"prepaid","balance":12}"#.utf8))
        XCTAssertEqual(wallet.balance,12); XCTAssertNil(wallet.planPercent)
    }
    func testHuaweiPlanDesktopOnly() throws {
        try checkEntry("huawei","token","/maas")
        XCTAssertTrue(MacDomesticPlanPage.allows("huawei",mode:"token",url:URL(string:"https://console.huaweicloud.com/maas/token-plan")!))
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("huawei",mode:"token")
        let value = try MacDomesticPlanPage.parse("huawei",mode:"token",rows:[["label":"每周","percent":40]])
        XCTAssertTrue(store.updateDomesticContent(value,provider:"huawei",mode:"token",generation:generation))
        XCTAssertEqual(store.domesticContentSnapshot("huawei",mode:"token")?.weeklyPercent,40)
        XCTAssertNil(store.snapshot().domesticQuotas?["huawei"])
    }
    private final class Navigation: NSObject, WKNavigationDelegate {
        var finished = false
        func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) { finished = true }
    }
    func testVisibleDOMProgressAndInvalidContent() throws {
        _ = NSApplication.shared
        let configuration = WKWebViewConfiguration(); configuration.websiteDataStore = .nonPersistent()
        let view = WKWebView(frame:NSRect(x:0,y:0,width:800,height:600),configuration:configuration)
        let navigation = Navigation(); view.navigationDelegate = navigation
        defer { view.stopLoading(); view.navigationDelegate = nil }
        func extract(_ html:String) throws -> [[String:Any]] {
            navigation.finished = false
            view.loadHTMLString("<html><body><h1>Coding Plan</h1>"+html+"</body></html>",baseURL:nil)
            let deadline = Date().addingTimeInterval(10)
            while !navigation.finished && Date() < deadline { RunLoop.current.run(until:Date(timeIntervalSinceNow:0.02)) }
            XCTAssertTrue(navigation.finished)
            var result: [[String:Any]]?, finished = false
            view.evaluateJavaScript(MacDomesticPlanPage.script) { value,_ in result = value as? [[String:Any]]; finished = true }
            while !finished && Date() < deadline { RunLoop.current.run(until:Date(timeIntervalSinceNow:0.02)) }
            return try XCTUnwrap(result)
        }
        let html = """
        <section>5小时 已用 <div role="progressbar">0%</div></section>
        <section>每周 剩余 <div role="progressbar">80%</div></section>
        <section>订阅月 已用 <div role="progressbar">60%</div></section>
        <section style="display:none">每周 已用 <div role="progressbar">95%</div></section>
        <section>账户余额 每周 已用 <div role="progressbar">99%</div></section>
        <section>每周 已过期 已用 <div role="progressbar">90%</div></section>
        <article><h2>套餐已过期</h2><div>每周 已用 <div role="progressbar">80%</div></div></article>
        """
        let value = try MacDomesticPlanPage.parse("tencent",mode:"coding",rows:extract(html))
        XCTAssertEqual(value.primaryPercent,0); XCTAssertEqual(value.weeklyPercent,20); XCTAssertEqual(value.planPercent,60)
        XCTAssertThrowsError(try MacDomesticPlanPage.parse("tencent",mode:"coding",rows:extract(html+"<section>每周 已用 <div role='progressbar'>30%</div></section>")))
        XCTAssertThrowsError(try MacDomesticPlanPage.parse("tencent",mode:"coding",rows:extract("<section>5小时 每周 已用 <div role='progressbar'>30%</div></section>")))
        let store = MacDataStore(defaults:defaults()), generation = store.selectDomesticContent("tencent",mode:"coding")
        XCTAssertTrue(store.updateDomesticContent(value,provider:"tencent",mode:"coding",generation:generation))
        let invalid = try extract("<section hidden>每周 已用 <div role='progressbar'>90%</div></section><section>余额 每周 已用 <div role='progressbar'>70%</div></section>")
        XCTAssertThrowsError(try MacDomesticPlanPage.parse("tencent",mode:"coding",rows:invalid))
        store.markDomesticContentStale("tencent",mode:"coding",generation:generation)
        XCTAssertEqual(store.domesticContentSnapshot("tencent",mode:"coding")?.weeklyPercent,20)
    }
}

// All MiMo API traffic and credential storage in these tests are synthetic.
// The real settings window, bridge service, cache and device mapping are used.
extension MacCodingPlanAlignmentTests {
    private final class MiMoFixture {
        var now = ISO8601DateFormatter().date(from:"2026-06-01T12:00:00Z")!
        var saved: Data?
        var writes = 0
        var requests: [URLRequest] = []
        var code = 200
        var networkFailure = false
        var body = MiMoFixture.payload()
        var duringRequest: (() async throws -> Void)?
        static func payload(total: Int = 1250, used: Int = 500, remaining: Int = 750,
                            start: String = "2026-01-01 00:00:00", end: String = "2027-01-01 00:00:00") -> Data {
            try! JSONSerialization.data(withJSONObject:[
                "object":"token_plan",
                "quota":["total_credits":total,"used_credits":used,"remaining_credits":remaining],
                "period":["start_at":start,"end_at":end]
            ])
        }
        func service(_ store: MacDataStore, _ prefs: UserDefaults) -> MacDomesticQuotaService {
            MacDomesticQuotaService(store:store,defaults:prefs,readMiMoCredential:{ account in
                XCTAssertEqual(account,MacDomesticQuotaService.mimoAccount)
                try BridgeKeychain.Request(operation:"read",account:account).validate()
                return self.saved
            },saveMiMoCredential:{ account,bytes in
                XCTAssertEqual(account,MacDomesticQuotaService.mimoAccount)
                try BridgeKeychain.Request(operation:"save",account:account,value:bytes).validate()
                self.saved = bytes; self.writes += 1
            },mimoTransport:{ request in
                self.requests.append(request)
                let body = self.body, code = self.code
                let hook = self.duringRequest; self.duringRequest = nil
                try await hook?()
                if self.networkFailure { throw URLError(.notConnectedToInternet) }
                return (body,HTTPURLResponse(url:request.url!,statusCode:code,httpVersion:nil,
                                             headerFields:code == 302 ? ["Location":"https://example.invalid/"]:nil)!)
            },clock:{ self.now })
        }
        func value(_ store: MacDataStore) -> DomesticProviderQuotaSnapshot? {
            store.snapshot(now:now).domesticQuotas?.xiaomi
        }
        func activate(_ store: MacDataStore, _ service: MacDomesticQuotaService) async throws {
            store.selectDomesticContent("xiaomi",mode:"api")
            try await service.saveCredential(.init(mode:"api",key:"tp-fixture-one"),provider:"xiaomi")
        }
        func web(_ store: MacDataStore, used: Int = 25) throws {
            let gen = store.selectDomesticContent("xiaomi",mode:"console")
            let data = Data("{\"data\":{\"totalCredits\":100,\"usedCredits\":\(used)}}".utf8)
            let value = try MacDomesticSources.parse("xiaomi",mode:"console",bytes:data,now:now)
            XCTAssertTrue(store.updateDomesticContent(value,provider:"xiaomi",mode:"console",generation:gen))
        }
    }
    @MainActor func testMiMoPersonalKeyQuery() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false); window.selectContentMode("api")
        let field = try mimoKeyField(window)
        field.stringValue = "tp-fixture-one"
        await window.saveCredential()
        XCTAssertTrue(field.stringValue.isEmpty)
        XCTAssertTrue(window.accountSummary.contains("40.0%"))
        XCTAssertTrue(window.accountSummary.contains("365 天"))
        XCTAssertEqual(fixture.writes,1)
        let saved = try JSONDecoder().decode(MacDomesticCredential.self,from:XCTUnwrap(fixture.saved))
        XCTAssertEqual(saved.key,"tp-fixture-one")
        XCTAssertEqual(fixture.requests.count,1)
        let request = try XCTUnwrap(fixture.requests.first)
        XCTAssertEqual(request.url?.absoluteString,"https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan")
        XCTAssertEqual(request.httpMethod,"GET"); XCTAssertNil(request.httpBody)
        XCTAssertFalse(request.httpShouldHandleCookies)
        XCTAssertEqual(request.value(forHTTPHeaderField:"Authorization"),"Bearer tp-fixture-one")
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
        XCTAssertFalse(String(describing:prefs.dictionaryRepresentation()).contains("tp-fixture-one"))
        let diagnostic = await service.diagnostic(provider:"xiaomi")
        XCTAssertTrue(diagnostic.contains("已更新"))
    }
    // Offline counterpart of the live personal-subscription comparison.
    // Both responses are independently specified synthetic samples of one
    // subscription, not captures of a real account or a live console login.
    @MainActor func testMiMoPersonalSubscriptionConsoleParity() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        window.selectContentMode("console")
        let browser = MacDomesticBrowser(provider:"xiaomi",store:store,persistent:false,contentMode:"console",
            captureEnabled:{store.selectedDomesticMode("xiaomi") == "console"},note:{_ in})
        defer { browser.stop() }
        let console = Data(#"{"code":0,"data":{"usage":{"items":[{"name":"compensation_total_token","percent":0.8},{"name":"total_token","percent":0.375,"used":600,"limit":1600,"cycleStartAt":"2026-06-01T08:00:00+08:00","cycleEndAt":"2026-07-01T08:00:00+08:00"}]}}}"#.utf8)
        let expectedEnd = try XCTUnwrap(ISO8601DateFormatter().date(from:"2026-07-01T00:00:00Z"))
        let formatter = DateFormatter(); formatter.dateFormat = "MM-dd HH:mm"
        let expectedReset = "重置 " + formatter.string(from:expectedEnd)
        browser.receive(status:200,bytes:console,now:fixture.now,
            url:URL(string:"https://platform.xiaomimimo.com/api/v1/tokenplan/usage")!)
        let web = try XCTUnwrap(fixture.value(store))
        XCTAssertEqual(web.planPercent,37.5)
        XCTAssertEqual(web.planResetsAt,expectedEnd)
        XCTAssertEqual(web.planWindowSeconds,30*86400)
        XCTAssertTrue(window.accountSummary.contains("37.5%"))
        XCTAssertTrue(window.accountSummary.contains(expectedReset))

        window.selectContentMode("api")
        XCTAssertNil(fixture.value(store))
        XCTAssertFalse(window.accountSummary.contains("37.5%"))
        XCTAssertFalse(window.accountSummary.contains(expectedReset))
        fixture.body = MiMoFixture.payload(total:1600,used:600,remaining:1000,
            start:"2026-06-01 00:00:00",end:"2026-07-01 00:00:00")
        fixture.duringRequest = {
            await MainActor.run {
                XCTAssertEqual(window.selectedContentMode,"api")
                XCTAssertTrue(window.accountStatus.contains("正在查询"))
                XCTAssertFalse(window.accountSummary.contains("37.5%"))
                XCTAssertFalse(window.accountSummary.contains(expectedReset))
            }
        }
        let field = try mimoKeyField(window)
        field.stringValue = "tp-fixture-one"
        await window.saveCredential()
        XCTAssertEqual(fixture.requests.count,1)
        XCTAssertEqual(fixture.requests.first?.value(forHTTPHeaderField:"Authorization"),"Bearer tp-fixture-one")
        let api = try XCTUnwrap(fixture.value(store))
        XCTAssertEqual(api.planPercent,37.5)
        XCTAssertEqual(api.planResetsAt,expectedEnd)
        XCTAssertEqual(api.planPercent,web.planPercent)
        XCTAssertEqual(api.planResetsAt,web.planResetsAt)
        XCTAssertEqual(api.planWindowSeconds,web.planWindowSeconds)
        XCTAssertTrue(window.accountSummary.contains("37.5%"))
        XCTAssertTrue(window.accountSummary.contains(expectedReset))
        XCTAssertTrue(window.accountSummary.contains("30 天"))

        window.selectContentMode("console")
        XCTAssertEqual(fixture.value(store)?.planPercent,web.planPercent)
        XCTAssertEqual(fixture.value(store)?.planResetsAt,expectedEnd)
        XCTAssertTrue(window.accountSummary.contains(expectedReset))
        window.selectContentMode("api")
        XCTAssertEqual(fixture.value(store)?.planPercent,api.planPercent)
        XCTAssertEqual(fixture.value(store)?.planResetsAt,expectedEnd)
        XCTAssertTrue(window.accountSummary.contains(expectedReset))
        XCTAssertEqual(fixture.requests.count,1)
    }
    @MainActor private func mimoKeyField(_ window: MacDomesticQuotaWindow) throws -> NSSecureTextField {
        func fields(_ view: NSView) -> [NSSecureTextField] {
            (view as? NSSecureTextField).map { [$0] } ?? view.subviews.flatMap(fields)
        }
        return try XCTUnwrap(fields(XCTUnwrap(window.window?.contentView)).first { $0.placeholderString?.contains("tp-") == true })
    }
    @MainActor func testMiMoRejectsInvalidKeys() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false); window.selectContentMode("api")
        let field = try mimoKeyField(window)
        for bad in ["sk-fixture","ttp-fixture","","tp-","tp-fake\r\na: b","tp-中文","tp-x!"," tp-x"] {
            field.stringValue = bad
            await window.saveCredential()
            XCTAssertTrue(window.accountStatus.contains("Key") || window.accountStatus.contains("凭据"))
            do {
                try await service.saveCredential(.init(mode:"api",key:bad),provider:"xiaomi")
                XCTFail("Invalid Key accepted")
            } catch {}
            XCTAssertThrowsError(try MacDomesticSources.request("xiaomi",.init(mode:"api",key:bad)))
            await service.refreshMiMo()
        }
        XCTAssertEqual(fixture.writes,0); XCTAssertTrue(fixture.requests.isEmpty)
        XCTAssertNil(fixture.value(store))
    }
    @MainActor func testMiMoFailureKeepsSelectedCache() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try fixture.web(store); try await fixture.activate(store,service)
        await service.refreshMiMo()
        let initial = try XCTUnwrap(fixture.value(store))
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        XCTAssertTrue(window.accountSummary.contains("40.0%"))
        fixture.networkFailure = true
        await window.refreshSelectedMiMo()
        XCTAssertTrue(window.accountStatus.contains("网络"))
        XCTAssertTrue(window.accountSummary.contains("40.0%"))
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
        var diagnostic = await service.diagnostic(provider:"xiaomi")
        XCTAssertTrue(diagnostic.contains("网络"))
        fixture.networkFailure = false
        fixture.body = MiMoFixture.payload(total:100,used:90,remaining:10)
        for code in [401,403,302,502] {
            fixture.code = code
            let count = fixture.requests.count
            await window.refreshSelectedMiMo()
            XCTAssertEqual(window.selectedContentMode,"api")
            XCTAssertTrue(window.accountSummary.contains("40.0%"))
            XCTAssertTrue(window.accountStatus.contains("HTTP"))
            XCTAssertEqual(fixture.requests.count,count+1)
            XCTAssertEqual(store.selectedDomesticMode("xiaomi"),"api")
            XCTAssertEqual(fixture.value(store)?.planPercent,40)
            XCTAssertEqual(fixture.value(store)?.updatedAt,initial.updatedAt)
            XCTAssertEqual(fixture.value(store)?.stale,true)
            diagnostic = await service.diagnostic(provider:"xiaomi")
            XCTAssertTrue(diagnostic.contains("HTTP \(code)"))
            XCTAssertTrue(diagnostic.contains("保留"))
        }
    }
    func testMiMoRateLimitAndRecovery() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        fixture.code = 429; await service.refreshMiMo()
        let count = fixture.requests.count
        fixture.code = 200; fixture.body = MiMoFixture.payload(total:100,used:60,remaining:40)
        fixture.now = fixture.now.addingTimeInterval(299)
        await service.refreshMiMo()
        XCTAssertEqual(fixture.requests.count,count)
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
        let diagnostic = await service.diagnostic(provider:"xiaomi")
        XCTAssertTrue(diagnostic.contains("限流"))
        fixture.now = fixture.now.addingTimeInterval(1)
        await service.refreshMiMo()
        XCTAssertEqual(fixture.requests.count,count+1)
        XCTAssertEqual(fixture.value(store)?.planPercent,60)
        XCTAssertEqual(fixture.value(store)?.stale,false)
    }
    func testMiMoCompensationZeroAndOveruse() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service)
        for (total,used,left,expected) in [(1250,500,750,40.0),(100,0,100,0.0),(100,120,0,100.0)] {
            fixture.body = MiMoFixture.payload(total:total,used:used,remaining:left)
            await service.refreshMiMo()
            XCTAssertEqual(fixture.value(store)?.planPercent,expected)
        }
    }
    func testMiMoAnnualPeriodOnDeviceStatus() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        let end = ISO8601DateFormatter().date(from:"2027-01-01T00:00:00Z")!
        let reader = SessionActivityReader(metadata:MacActivitySampler(scan:{ _ in MacActivityTotals() }))
        let device = reader.capture(extras:store.deviceSnapshot(now:fixture.now))
        XCTAssertEqual(device.domesticQuotas?.xiaomi?.planResetsAt,end)
        XCTAssertEqual(device.domesticQuotas?.xiaomi?.planWindowSeconds,365*86400)
        let esp = try JSONSerialization.jsonObject(with:JSONEncoder().encode(device)) as! [String:Any]
        let quotas = try XCTUnwrap(esp["domesticQuotas"] as? [String:Any])
        // ESP status uses the same subscription snapshot; TAB5 additionally maps
        // the exact UTC end and full cycle length to its existing wire fields.
        let espMiMo = try XCTUnwrap(quotas["xiaomi"] as? [String:Any])
        XCTAssertEqual(espMiMo["planPercent"] as? Double,40)
        XCTAssertEqual(espMiMo["planWindowSeconds"] as? Int64,365*86400)
        let packet = try MacTab5Protocol.snapshot(device,device:"001122334455",session:"fixture",sequence:1,command:nil)
        let data = try XCTUnwrap(try MacTab5Protocol.object(packet)["data"] as? [String:Any])
        let rows = try XCTUnwrap(data["quotaDetails"] as? [[String:Any]])
        let mimo = try XCTUnwrap(rows.first { $0["id"] as? String == "xiaomi" })
        XCTAssertEqual(mimo["planPercent"] as? Double,40)
        XCTAssertEqual(mimo["planResetEpoch"] as? Int64,Int64(end.timeIntervalSince1970))
        XCTAssertEqual(mimo["planWindowSeconds"] as? Int64,365*86400)
        XCTAssertEqual(mimo["billingMode"] as? String,"subscription")
    }
    func testMiMoMalformedSamplesPreserveCache() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        let old = try XCTUnwrap(fixture.value(store))
        let raw = String(decoding:fixture.body,as:UTF8.self)
        let samples = [Data("{}".utf8), Data("{".utf8),
                       Data(raw.replacingOccurrences(of:"total_credits",with:"unknown").utf8),
                       Data(raw.replacingOccurrences(of:"remaining_credits",with:"unknown").utf8),
                       Data(raw.replacingOccurrences(of:"used_credits",with:"unknown").utf8),
                       Data(raw.replacingOccurrences(of:"end_at",with:"unknown").utf8),
                       MiMoFixture.payload(total:0,used:0,remaining:0),
                       MiMoFixture.payload(total:100,used:-1,remaining:101),
                       MiMoFixture.payload(remaining:749),
                       MiMoFixture.payload(end:"2027-02-30 00:00:00"),
                       MiMoFixture.payload(end:"2026-05-01 00:00:00"),
                       MiMoFixture.payload(start:"2026-07-01 00:00:00"),
                       MiMoFixture.payload(start:"2027-01-02 00:00:00")]
        for sample in samples {
            fixture.body = sample
            await service.refreshMiMo()
            XCTAssertEqual(fixture.value(store)?.planPercent,old.planPercent)
            XCTAssertEqual(fixture.value(store)?.planResetsAt,old.planResetsAt)
            XCTAssertEqual(fixture.value(store)?.updatedAt,old.updatedAt)
            XCTAssertEqual(fixture.value(store)?.stale,true)
        }
    }
    @MainActor func testMiMoExpiryHidesProgressButKeepsHistory() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        let old = try XCTUnwrap(fixture.value(store)), end = try XCTUnwrap(old.planResetsAt)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        XCTAssertTrue(window.accountSummary.contains("40.0%"))
        fixture.now = end
        XCTAssertNil(fixture.value(store)?.planPercent)
        XCTAssertNil(fixture.value(store)?.planResetsAt)
        XCTAssertNil(fixture.value(store)?.planWindowSeconds)
        XCTAssertEqual(fixture.value(store)?.updatedAt,old.updatedAt)
        XCTAssertEqual(fixture.value(store)?.stale,true)
        XCTAssertTrue(window.accountSummary.contains("上个 API 周期已结束"))
        XCTAssertFalse(window.accountSummary.contains("40.0%"))
        XCTAssertFalse(window.accountSummary.contains("重置"))
        XCTAssertEqual(store.snapshot(now:end.addingTimeInterval(-1)).domesticQuotas?.xiaomi?.planPercent,40)
        XCTAssertNil(store.deviceSnapshot(now:end).domesticQuotas?.xiaomi?.planResetsAt)
    }
    @MainActor func testMiMoNewPeriodRestoresDisplay() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        fixture.now = try XCTUnwrap(fixture.value(store)?.planResetsAt)
        XCTAssertNil(fixture.value(store)?.planPercent)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        XCTAssertTrue(window.accountSummary.contains("上个 API 周期已结束"))
        fixture.body = MiMoFixture.payload(total:100,used:10,remaining:90,start:"2027-01-01 00:00:00",end:"2027-02-01 00:00:00")
        await window.refreshSelectedMiMo()
        XCTAssertTrue(window.accountSummary.contains("10.0%"))
        XCTAssertTrue(window.accountSummary.contains("31 天"))
        XCTAssertTrue(window.accountSummary.contains("重置"))
        XCTAssertFalse(window.accountSummary.contains("上个 API 周期已结束"))
        XCTAssertEqual(fixture.value(store)?.planPercent,10)
        XCTAssertEqual(fixture.value(store)?.planResetsAt,ISO8601DateFormatter().date(from:"2027-02-01T00:00:00Z"))
        XCTAssertEqual(fixture.value(store)?.planWindowSeconds,31*86400)
        XCTAssertEqual(fixture.value(store)?.stale,false)
    }
    @MainActor func testMiMoDefaultWebAndUnconfiguredAPIWindow() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let legacy = try MacDomesticSources.parse("xiaomi",mode:"console",bytes:Data(#"{"data":{"totalCredits":100,"usedCredits":25}}"#.utf8),now:fixture.now)
        store.updateDomestic(legacy)
        let window = MacDomesticQuotaWindow(service:fixture.service(store,prefs),store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        XCTAssertEqual(window.selectedContentMode,"console")
        XCTAssertEqual(window.selectedContentLabels,["网页登录","官方 API"])
        XCTAssertFalse(window.credentialVisible)
        XCTAssertTrue(window.accountSummary.contains("25.0%"))
        let view = try XCTUnwrap(window.window?.contentView)
        func preview(_ name: String, height: CGFloat) throws {
            window.window?.setContentSize(NSSize(width:940,height:height))
            view.layoutSubtreeIfNeeded()
            let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
            view.cacheDisplay(in:view.bounds,to:bitmap)
            XCTAssertGreaterThan(bitmap.pixelsWide,0)
            let png = try XCTUnwrap(bitmap.representation(using:.png,properties:[:]))
            try png.write(to:URL(fileURLWithPath:NSTemporaryDirectory()).appendingPathComponent(name))
        }
        try preview("aibot-mac-mimo-web-preview.png",height:620)
        window.selectContentMode("api")
        XCTAssertTrue(window.credentialVisible)
        XCTAssertTrue(window.credentialPlaceholder?.contains("tp-") == true)
        XCTAssertFalse(window.accountSummary.contains("25.0%"))
        XCTAssertTrue(window.accountStatus.contains("个人 Token Plan"))
        XCTAssertNil(fixture.value(store))
        try preview("aibot-mac-mimo-api-preview.png",height:800)
        let field = try mimoKeyField(window)
        XCTAssertFalse(field.isHidden)
        XCTAssertGreaterThan(field.bounds.width,0)
        XCTAssertTrue(view.bounds.contains(field.convert(field.bounds,to:view)))
        window.selectContentMode("console")
        XCTAssertTrue(window.accountSummary.contains("25.0%"))
        XCTAssertFalse(window.credentialVisible)
    }
    func testMiMoSourcesRestoreAfterRestart() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try fixture.web(store); try await fixture.activate(store,service); await service.refreshMiMo()
        store.selectDomesticContent("xiaomi",mode:"console")
        XCTAssertEqual(fixture.value(store)?.planPercent,25)
        store.selectDomesticContent("xiaomi",mode:"api")
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
        let restored = MacDataStore(defaults:prefs), restoredService = fixture.service(restored,prefs)
        XCTAssertEqual(restored.selectedDomesticMode("xiaomi"),"api")
        XCTAssertEqual(fixture.value(restored)?.planPercent,40)
        await restoredService.refreshMiMo()
        XCTAssertEqual(fixture.value(restored)?.planPercent,40)
        restored.selectDomesticContent("xiaomi",mode:"console")
        XCTAssertEqual(fixture.value(restored)?.planPercent,25)
    }
    func testMiMoLateAPIResponseCannotReplaceCache() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try fixture.web(store); try await fixture.activate(store,service); await service.refreshMiMo()
        fixture.body = MiMoFixture.payload(total:100,used:80,remaining:20)
        fixture.duringRequest = {
            store.selectDomesticContent("xiaomi",mode:"console")
            XCTAssertEqual(fixture.value(store)?.planPercent,25)
        }
        await service.refreshMiMo()
        XCTAssertEqual(fixture.value(store)?.planPercent,25)
        store.selectDomesticContent("xiaomi",mode:"api")
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
    }
    @MainActor func testMiMoLateWebResponseCannotReplaceCache() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try fixture.web(store)
        let browser = MacDomesticBrowser(provider:"xiaomi",store:store,persistent:false,contentMode:"console",
            captureEnabled:{store.selectedDomesticMode("xiaomi") == "console"},note:{_ in})
        defer { browser.stop() }
        try await fixture.activate(store,service); await service.refreshMiMo()
        let url = URL(string:"https://platform.xiaomimimo.com/api/v1/tokenplan/usage")!
        browser.receive(status:200,bytes:Data(#"{"data":{"totalCredits":100,"usedCredits":95}}"#.utf8),now:fixture.now,url:url)
        XCTAssertEqual(fixture.value(store)?.planPercent,40)
        store.selectDomesticContent("xiaomi",mode:"console")
        // Even switching back cannot resurrect a capture from an older generation.
        browser.receive(status:200,bytes:Data(#"{"data":{"totalCredits":100,"usedCredits":95}}"#.utf8),now:fixture.now,url:url)
        XCTAssertEqual(fixture.value(store)?.planPercent,25)
    }
    func testMiMoKeyRotationRejectsLateResponse() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service); await service.refreshMiMo()
        fixture.body = MiMoFixture.payload(total:100,used:90,remaining:10)
        fixture.duringRequest = {
            try await service.saveCredential(.init(mode:"api",key:"tp-fixture-two"),provider:"xiaomi")
            XCTAssertNil(fixture.value(store))
        }
        await service.refreshMiMo()
        XCTAssertNil(fixture.value(store))
        fixture.body = MiMoFixture.payload(total:100,used:15,remaining:85)
        await service.refreshMiMo()
        XCTAssertEqual(fixture.requests.last?.value(forHTTPHeaderField:"Authorization"),"Bearer tp-fixture-two")
        XCTAssertEqual(fixture.value(store)?.planPercent,15)
    }
    @MainActor func testMiMoManualAndBackgroundRefreshUseSelectedSource() async throws {
        _ = NSApplication.shared
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try fixture.web(store); try await fixture.activate(store,service)
        let window = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false,clock:{fixture.now})
        defer { window.stop(); window.window?.close() }
        window.selectProvider("xiaomi",userAction:false)
        await window.refreshSelectedMiMo()
        XCTAssertTrue(window.accountSummary.contains("40.0%"))
        fixture.body = MiMoFixture.payload(total:100,used:60,remaining:40)
        await service.refresh()
        XCTAssertTrue(window.accountSummary.contains("60.0%"))
        let count = fixture.requests.count
        window.selectContentMode("console")
        await window.refreshSelectedMiMo(); await service.refresh()
        XCTAssertEqual(fixture.requests.count,count)
        XCTAssertTrue(window.accountSummary.contains("25.0%"))
        let browser = MacDomesticBrowser(provider:"xiaomi",store:store,persistent:false,contentMode:"console",
            captureEnabled:{store.selectedDomesticMode("xiaomi") == "console"},note:{_ in})
        defer { browser.stop() }
        browser.receive(status:200,bytes:Data(#"{"data":{"totalCredits":100,"usedCredits":35}}"#.utf8),now:fixture.now,
                        url:URL(string:"https://platform.xiaomimimo.com/api/v1/tokenplan/usage")!)
        XCTAssertTrue(window.accountSummary.contains("35.0%"))
        window.selectContentMode("api")
        XCTAssertTrue(window.accountSummary.contains("60.0%"))
    }
}

extension MacCodingPlanAlignmentTests {
    @MainActor private func webFixtures(_ store: MacDataStore) -> (MacDomesticBrowser, MacDomesticBrowser) {
        _ = NSApplication.shared
        let glm = MacDomesticBrowser(provider:"zhipu",store:store,persistent:false,captureEnabled:{true},note:{_ in})
        let deep = MacDomesticBrowser(provider:"deepseek",store:store,persistent:false,
                                      captureEnabled:{true},separateDeepSeek:{true},note:{_ in})
        return (glm,deep)
    }

    private var glmBalanceFixture: Data {
        Data(#"{"code":200,"data":{"availableBalance":12.34,"totalSpendAmount":4}}"#.utf8)
    }
    private var deepBalanceFixture: Data {
        Data(#"{"data":{"biz_data":{"normal_wallets":[{"currency":"CNY","balance":"10"}],"bonus_wallets":[],"total_costs":[{"currency":"CNY","amount":"0"}]}}}"#.utf8)
    }

    @MainActor func testWebSuccessSchedulesEachProviderForTenMinutesTwice() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let initial = Date(timeIntervalSince1970:1_800_000_000)
        for round in 0..<2 {
            let time = initial.addingTimeInterval(Double(round)*600)
            let other = time.addingTimeInterval(17)
            glm.receive(status:200,bytes:glmBalanceFixture,now:time)
            deep.receive(status:200,bytes:deepBalanceFixture,now:other)
            for (browser, completed) in [(glm,time),(deep,other)] {
                let seconds = completed.timeIntervalSince1970
                XCTAssertEqual(browser.refreshState.nextAttempt,seconds+600)
                XCTAssertFalse(browser.refreshState.awaiting)
                XCTAssertFalse(browser.refreshState.due(seconds+599,interactive:false))
                XCTAssertTrue(browser.refreshState.due(seconds+600,interactive:false))
            }
            XCTAssertEqual(store.snapshot(now:time).domesticQuotas?.zhipu?.balance,12.34)
            XCTAssertEqual(store.deepSeekWebSnapshot(now:other)?.balance,10)
        }
    }

    @MainActor func testWebBackgroundResumesAfterInteractiveLogin() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        glm.receive(status:200,bytes:glmBalanceFixture,now:now)
        let due = now.addingTimeInterval(600)
        // The live tick uses the same interactive gate; this invocation must
        // not navigate the login page or reset the due time.
        glm.tick(now:due,interactive:true)
        XCTAssertEqual(glm.refreshState.nextAttempt,due.timeIntervalSince1970)
        XCTAssertFalse(glm.refreshState.awaiting)
        XCTAssertFalse(glm.refreshState.due(due.timeIntervalSince1970,interactive:true))
        XCTAssertTrue(glm.refreshState.due(due.timeIntervalSince1970,interactive:false))
    }

    @MainActor func testWebManualRefreshOnlyReschedulesSelectedProvider() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        glm.receive(status:200,bytes:glmBalanceFixture,now:now)
        deep.receive(status:200,bytes:deepBalanceFixture,now:now)
        let manual = now.addingTimeInterval(100)
        // reload() unconditionally starts this state; avoid requesting an
        // actual official page by simulating its start and response.
        var selected = glm.refreshState
        XCTAssertFalse(selected.due(manual.timeIntervalSince1970,interactive:false))
        selected.start(manual.timeIntervalSince1970)
        XCTAssertTrue(selected.awaiting)
        XCTAssertEqual(deep.refreshState.nextAttempt,now.timeIntervalSince1970+600)
        glm.receive(status:200,bytes:glmBalanceFixture,now:manual)
        XCTAssertEqual(glm.refreshState.nextAttempt,manual.timeIntervalSince1970+600)
        XCTAssertEqual(deep.refreshState.nextAttempt,now.timeIntervalSince1970+600)
    }

    @MainActor func testWebAndAPIRemainIndependentlyRefreshable() async throws {
        let prefs = defaults(), store = MacDataStore(defaults:prefs), fixture = MiMoFixture()
        let service = fixture.service(store,prefs)
        try await fixture.activate(store,service)
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let start = fixture.now
        glm.receive(status:200,bytes:glmBalanceFixture,now:start)
        let count = fixture.requests.count
        // Simulate each invocation of the unchanged two-minute API timer.
        for minute in [0,2,4] {
            fixture.now = start.addingTimeInterval(Double(minute)*60)
            await service.refresh()
            XCTAssertFalse(glm.refreshState.due(fixture.now.timeIntervalSince1970,interactive:false))
        }
        XCTAssertEqual(fixture.requests.count,count+3)
        XCTAssertEqual(fixture.value(store)?.updatedAt,fixture.now)
        XCTAssertEqual(glm.refreshState.nextAttempt,start.timeIntervalSince1970+600)
    }

    func testWebSchedulingObservationNoStartupStagger() {
        var first = MacConsoleRefreshState(), second = MacConsoleRefreshState()
        XCTAssertTrue(first.due(100,interactive:false))
        XCTAssertTrue(second.due(100,interactive:false))
        first.start(100); second.start(100)
        XCTAssertTrue(first.awaiting && second.awaiting)
        XCTAssertEqual(first.deadline,second.deadline)
        first.success(120); second.success(125)
        first.start(200)
        XCTAssertTrue(first.awaiting)
        XCTAssertEqual(second.nextAttempt,725)
        XCTAssertFalse(second.awaiting)
    }

    @MainActor func testWebFailureObservationFiveMinuteRetryAndLastSuccess() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let initial = Date(timeIntervalSince1970:1_800_000_000)
        glm.receive(status:200,bytes:glmBalanceFixture,now:initial)
        for (index,status) in [429,401,403,500].enumerated() {
            let failed = initial.addingTimeInterval(Double(index+1)*700)
            glm.receive(status:status,bytes:Data(),now:failed)
            XCTAssertEqual(glm.refreshState.needsLogin,[401,403].contains(status))
            XCTAssertFalse(glm.refreshState.due(failed.timeIntervalSince1970+299,interactive:false))
            XCTAssertTrue(glm.refreshState.due(failed.timeIntervalSince1970+300,interactive:false))
            let cached = store.snapshot(now:failed).domesticQuotas?.zhipu
            XCTAssertEqual(cached?.balance,12.34)
            XCTAssertEqual(cached?.updatedAt,initial)
            XCTAssertEqual(cached?.stale,true)
        }
        var timeout = MacConsoleRefreshState(); timeout.start(100)
        XCTAssertFalse(timeout.timeout(159))
        XCTAssertTrue(timeout.timeout(160))
        XCTAssertEqual(timeout.nextAttempt,460)
    }

    @MainActor func testWebCacheFreshThroughNormalWaitAndAPICacheIndependent() throws {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        store.updateDomestic(try MacDomesticQuotaParser.deepSeek(Data(#"{"balance_infos":[{"currency":"CNY","total_balance":"90"}]}"#.utf8),now:now),deepSeekAPI:true)
        deep.receive(status:200,bytes:deepBalanceFixture,now:now)
        glm.receive(status:200,bytes:glmBalanceFixture,now:now)
        for offset in [0.0,120,599,600,659] {
            let time = now.addingTimeInterval(offset)
            XCTAssertEqual(store.deepSeekWebSnapshot(now:time)?.stale,false)
            XCTAssertEqual(store.deepSeekWebSnapshot(now:time)?.usedCost,0)
            XCTAssertEqual(store.snapshot(now:time).domesticQuotas?.zhipu?.stale,false)
            XCTAssertEqual(store.snapshot(now:time).domesticQuotas?.deepSeek?.balance,90)
        }
        let failure = now.addingTimeInterval(660)
        deep.receive(status:429,bytes:Data(),now:failure)
        XCTAssertEqual(store.deviceSnapshot(now:failure).domesticQuotas?.deepSeek?.balance,10)
        XCTAssertEqual(store.deepSeekWebSnapshot(now:failure)?.stale,true)
        XCTAssertEqual(store.snapshot(now:failure).domesticQuotas?.deepSeek?.stale,false)
    }

    @MainActor func testWebKitSessionStorageAndIndependentBrowserLifetime() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        XCTAssertFalse(glm.webView.configuration.websiteDataStore.isPersistent)
        XCTAssertFalse(deep.webView.configuration.websiteDataStore.isPersistent)
        XCTAssertFalse(glm.webView === deep.webView)
        glm.stop()
        deep.receive(status:200,bytes:deepBalanceFixture,now:Date())
        XCTAssertEqual(store.deepSeekWebSnapshot()?.balance,10)
    }

    func testDeepSeekOfficialEndpointRequiresHTTPSAndStandardPort() {
        for address in ["https://platform.deepseek.com/api/get_user_summary",
                        "https://platform.deepseek.com:443/api/balance"] {
            XCTAssertTrue(MacDomesticBrowser.endpoint(provider:"deepseek",url:URL(string:address)!))
        }
        for address in ["http://platform.deepseek.com/api/balance",
                        "https://platform.deepseek.com:444/api/balance"] {
            XCTAssertFalse(MacDomesticBrowser.endpoint(provider:"deepseek",url:URL(string:address)!))
        }
    }
}

extension MacCodingPlanAlignmentTests {
    @MainActor func testZhipuLegacyReportWaitsForCombinedOverview() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        glm.receive(status:200,bytes:glmBalanceFixture,now:now)
        let legacyURL = URL(string:"https://bigmodel.cn"+MacDomesticQuotaParser.zhipuLegacyPath)!
        let overviewURL = URL(string:"https://bigmodel.cn"+MacDomesticQuotaParser.zhipuOverviewPath)!
        let report = Data(#"{"code":200,"data":{"availableBalance":10,"totalSpendAmount":2}}"#.utf8)
        glm.receive(status:200,bytes:report,now:now.addingTimeInterval(1),url:legacyURL)
        XCTAssertEqual(store.snapshot(now:now).domesticQuotas?.zhipu?.balance,12.34)
        let paired = Data(#"{"code":200,"data":{"availableTotalBalance":10},"legacy":{"code":200,"data":{"availableBalance":10,"totalSpendAmount":2}}}"#.utf8)
        glm.receive(status:200,bytes:paired,now:now.addingTimeInterval(2),url:overviewURL)
        XCTAssertEqual(store.snapshot(now:now).domesticQuotas?.zhipu?.balance,10)
        XCTAssertEqual(store.snapshot(now:now).domesticQuotas?.zhipu?.usedCost,2)
    }

    @MainActor func testDeepSeekLateCompleteBillUpdatesSameWebSession() {
        let store = MacDataStore(defaults:defaults())
        let (glm,deep) = webFixtures(store)
        defer { glm.stop(); deep.stop() }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        let partial = Data(#"{"data":{"biz_data":{"normal_wallets":[{"currency":"CNY","balance":"10"}],"bonus_wallets":[]}}}"#.utf8)
        deep.receive(status:200,bytes:partial,now:now)
        XCTAssertEqual(store.deepSeekWebSnapshot(now:now)?.balance,10)
        XCTAssertNil(store.deepSeekWebSnapshot(now:now)?.usedCost)
        deep.receive(status:200,bytes:deepBalanceFixture,now:now.addingTimeInterval(20))
        XCTAssertEqual(store.deepSeekWebSnapshot(now:now.addingTimeInterval(20))?.balance,10)
        XCTAssertEqual(store.deepSeekWebSnapshot(now:now.addingTimeInterval(20))?.usedCost,0)
    }
}
