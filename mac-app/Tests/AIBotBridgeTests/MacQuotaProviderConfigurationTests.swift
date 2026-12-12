import AppKit
import XCTest
@testable import AIBotBridge

final class MacQuotaProviderConfigurationTests: XCTestCase {
    private func isolated() throws -> (String, UserDefaults) {
        let name = "aibot-quota-configuration-fixture-" + UUID().uuidString
        return (name, try XCTUnwrap(UserDefaults(suiteName: name)))
    }
    private let marker = String(repeating: "a", count: 64) // metadata fixture, not a credential

    func testConfigurationRequiresIndependentSourceEvidence() throws {
        let (name,prefs) = try isolated()
        defer { prefs.removePersistentDomain(forName: name) }
        func state(_ id: String) -> MacQuotaProviderConfiguration { .current(id, defaults: prefs) }
        prefs.set("balance", forKey: "domestic_source_qwen")
        XCTAssertEqual(state("qwen"), .notConfigured)
        prefs.set(marker, forKey: "domestic_fingerprint_qwen-balance")
        XCTAssertEqual(state("qwen"), .configured)
        prefs.set("coding", forKey: "domestic_source_qwen")
        XCTAssertEqual(state("qwen"), .unconfirmed, "web selection cannot borrow API proof")
        prefs.set("local", forKey: "domestic_source_kimi")
        prefs.set(marker, forKey: "domestic_fingerprint_kimi")
        XCTAssertEqual(state("kimi"), .unconfirmed, "ambiguous old unscoped marker")
        prefs.set(marker, forKey: "domestic_fingerprint_kimi-local")
        XCTAssertEqual(state("kimi"), .configured)
        prefs.set("not-a-marker", forKey: "domestic_fingerprint_kimi-local")
        XCTAssertEqual(state("kimi"), .unconfirmed)
        prefs.set(true, forKey: "deepseek_quota_enabled")
        prefs.set(marker, forKey: "deepseek_quota_key_hash")
        XCTAssertEqual(state("deepseek"), .configured, "old independently saved API configuration")
        prefs.set("console", forKey: "domestic_source_deepseek")
        XCTAssertEqual(state("deepseek"), .unconfirmed, "web cannot inherit API configuration")
        prefs.set(true, forKey: "antigravity_quota_enabled")
        XCTAssertEqual(state("antigravity"), .unconfirmed, "opt-in is not a signed-in claim")
        XCTAssertEqual(MacQuotaProviderConfiguration.current("antigravity", defaults: prefs, localAuthorization: { _ in true }), .configured)
        XCTAssertEqual(MacQuotaProviderConfiguration.current("claude", defaults: prefs, localAuthorization: { _ in false }), .notConfigured)
        XCTAssertEqual(MacQuotaProviderConfiguration.prioritized(["a","b","c","d"],states:["a":.unconfirmed,"b":.configuredUnavailable,"c":.configured,"d":.notConfigured]),["b","c","a","d"])
    }

    func testUnionLegacyAndAutomaticDefaultsWithoutPersistingUntouchedChoices() throws {
        let (name,prefs)=try isolated(); defer { prefs.removePersistentDomain(forName:name) }
        prefs.set("balance",forKey:"domestic_source_qwen");prefs.set(marker,forKey:"domestic_fingerprint_qwen-balance")
        var old=MacRegisteredDevice(kind:"tab5",name:"Old",providers:["deepseek"])
        var newer=MacRegisteredDevice(kind:"esp8266",name:"New",providers:[],quotaProviderOverrides:[:])
        var devices=[old,newer]
        let policy=MacQuotaCollectionPolicy(defaults:prefs,devices:{ devices })
        XCTAssertNil(old.quotaProviderOverrides)
        let decoded=try JSONDecoder().decode(MacRegisteredDevice.self,from:JSONEncoder().encode(old))
        XCTAssertNil(decoded.quotaProviderOverrides);XCTAssertEqual(decoded.providers,["deepseek"])
        XCTAssertFalse(policy.selected("qwen",device:old),"old explicit unchecked survives configured defaults")
        XCTAssertTrue(policy.selected("qwen",device:newer));XCTAssertTrue(policy.selected("qwen"))
        XCTAssertTrue(policy.selected("deepseek",device:old),"old checked choice retained without fabricating authorization")
        XCTAssertEqual(policy.configuration("deepseek"),.unconfirmed)
        XCTAssertNil(policy.overrides(for:old)["antigravity"])
        prefs.set(false,forKey:"antigravity_quota_enabled");XCTAssertEqual(policy.overrides(for:old)["antigravity"],false)
        prefs.set(true,forKey:"antigravity_quota_enabled");XCTAssertEqual(policy.overrides(for:old)["antigravity"],true)
        XCTAssertEqual(policy.configuration("antigravity"),.unconfirmed)
        prefs.removeObject(forKey:"antigravity_quota_enabled")
        XCTAssertFalse(policy.selected("codex"));XCTAssertTrue(policy.mayCheckAuthorization("codex"))
        policy.observeLocalAuthorization("codex",true)
        XCTAssertTrue(policy.selected("codex",device:newer));XCTAssertTrue(policy.selected("codex",device:old))
        policy.observeReadAvailability("codex",available:false)
        XCTAssertEqual(policy.configuration("codex"),.configuredUnavailable)
        XCTAssertTrue(policy.selected("codex"),"failed existing read stays configured")
        newer.quotaProviderOverrides=["codex":false,"qwen":false]
        devices=[old,newer]
        XCTAssertFalse(policy.selected("codex",device:newer));XCTAssertTrue(policy.selected("codex"))
        XCTAssertFalse(policy.selected("qwen"))
        old.enabled=false;devices=[old,newer]
        XCTAssertFalse(policy.selected("codex"));XCTAssertFalse(policy.mayCheckAuthorization("codex"))
        newer.sources.removeAll{$0=="quotas"};devices=[old,newer]
        XCTAssertFalse(policy.selected("deepseek"));XCTAssertFalse(policy.mayCheckAuthorization("antigravity"))
        devices=[]
        XCTAssertTrue(policy.selected("codex"));XCTAssertTrue(policy.selected("qwen"));XCTAssertFalse(policy.selected("deepseek"))
        prefs.set(false,forKey:"antigravity_quota_enabled");policy.observeLocalAuthorization("antigravity",true)
        XCTAssertFalse(policy.selected("antigravity"));XCTAssertFalse(policy.mayCheckAuthorization("antigravity"))
    }

    func testWebAuthorizationMarkerIsSourceScopedAndIndependentFromLegacyChoice() throws {
        let (name,prefs)=try isolated(); defer { prefs.removePersistentDomain(forName:name) }
        prefs.set("console",forKey:"domestic_source_zhipu")
        var device=MacRegisteredDevice(kind:"tab5",name:"Fixture",providers:[],quotaProviderOverrides:["zhipu":true])
        let policy=MacQuotaCollectionPolicy(defaults:prefs,devices:{ [device] })
        XCTAssertEqual(policy.configuration("zhipu"),.unconfirmed)
        XCTAssertFalse(policy.permitsBackgroundWeb("zhipu"),"new explicit choice alone cannot start login polling")
        policy.observeDomesticAuthorization("zhipu",mode:"console",configured:true)
        XCTAssertEqual(policy.configuration("zhipu"),.configured);XCTAssertTrue(policy.permitsBackgroundWeb("zhipu"))
        device.quotaProviderOverrides=["zhipu":false]
        XCTAssertFalse(policy.permitsBackgroundWeb("zhipu"));XCTAssertEqual(policy.configuration("zhipu"),.configured,"pause keeps saved authorization")
        device.quotaProviderOverrides=[:]
        XCTAssertTrue(policy.permitsBackgroundWeb("zhipu"),"independent proof is automatic")
        prefs.set("plan",forKey:"domestic_source_zhipu")
        XCTAssertNotEqual(policy.configuration("zhipu"),.configured)
        prefs.set("console",forKey:"domestic_source_zhipu")
        policy.observeDomesticAuthorization("zhipu",mode:"console",configured:false)
        XCTAssertEqual(policy.configuration("zhipu"),.unconfirmed);XCTAssertFalse(policy.permitsBackgroundWeb("zhipu"))
        device.providers=["zhipu"];device.quotaProviderOverrides=nil
        XCTAssertTrue(policy.permitsLegacyWeb("zhipu"));XCTAssertTrue(policy.permitsBackgroundWeb("zhipu"))
        XCTAssertEqual(policy.configuration("zhipu"),.unconfirmed,"legacy scheduling is not authorization proof")
    }

    @MainActor func testExistingVerifiedBrowserResponseSetsOnlySourceAuthorizationMetadata() throws {
        let (name,prefs)=try isolated(); defer { prefs.removePersistentDomain(forName:name) }
        _ = NSApplication.shared
        let store=MacDataStore(defaults:prefs)
        store.selectDomesticContent("zhipu",mode:"console")
        var device=MacRegisteredDevice(kind:"tab5",name:"Fixture",providers:[],quotaProviderOverrides:["zhipu":true])
        let policy=MacQuotaCollectionPolicy(defaults:prefs,devices:{[device]})
        let browser=MacDomesticBrowser(provider:"zhipu",store:store,persistent:false,
            captureEnabled:{policy.selected("zhipu")},authorizationObserved:{ configured in
                policy.observeDomesticAuthorization("zhipu",mode:"console",configured:configured)
            },note:{_ in})
        defer { browser.stop() }
        let sample=Data(#"{"code":200,"data":{"availableBalance":12.34}}"#.utf8)
        browser.receive(status:200,bytes:Data(#"{"data":{}}"#.utf8))
        XCTAssertEqual(policy.configuration("zhipu"),.unconfirmed)
        browser.receive(status:200,bytes:sample)
        XCTAssertEqual(policy.configuration("zhipu"),.configured)
        XCTAssertTrue(policy.permitsBackgroundWeb("zhipu"))
        device.quotaProviderOverrides=["zhipu":false]
        browser.receive(status:401,bytes:Data())
        XCTAssertEqual(policy.configuration("zhipu"),.configured,"unchecked delivery cannot mutate authorization or cache")
        XCTAssertFalse(policy.permitsBackgroundWeb("zhipu"))
        device.quotaProviderOverrides=["zhipu":true]
        browser.receive(status:401,bytes:Data())
        XCTAssertEqual(policy.configuration("zhipu"),.unconfirmed)
        XCTAssertFalse(policy.permitsBackgroundWeb("zhipu"))
    }

    @MainActor func testExplicitOffMiMoNeverReadsOrQueriesAndKeepsObservation() async throws {
        let (name,prefs)=try isolated(); defer { prefs.removePersistentDomain(forName:name) }
        let store=MacDataStore(defaults:prefs)
        store.selectDomesticContent("xiaomi",mode:"api")
        prefs.set(marker,forKey:"domestic_fingerprint_xiaomi-api")
        let now=Date(), generation=store.domesticGeneration("xiaomi")
        let value=DomesticProviderQuotaSnapshot(provider:"xiaomi",plan:"Token Plan",primaryPercent:nil,primaryResetsAt:nil,weeklyPercent:nil,weeklyResetsAt:nil,balance:nil,usedCost:nil,currency:nil,updatedAt:now,stale:false,planPercent:40,planResetsAt:now.addingTimeInterval(86400),planWindowSeconds:86400)
        XCTAssertTrue(store.updateDomesticContent(value,provider:"xiaomi",mode:"api",generation:generation))
        let device=MacRegisteredDevice(kind:"tab5",name:"Fixture",providers:[],quotaProviderOverrides:["xiaomi":false])
        let policy=MacQuotaCollectionPolicy(defaults:prefs,devices:{[device]})
        let service=MacDomesticQuotaService(store:store,defaults:prefs,collection:policy,
            readMiMoCredential:{ _ in XCTFail("Unchecked provider read a credential");return nil },
            saveMiMoCredential:{ _,_ in XCTFail("Unchecked provider changed a credential") },
            mimoTransport:{ _ in XCTFail("Unchecked provider queried");throw URLError(.cancelled) })
        await service.refreshMiMo()
        let retained=try XCTUnwrap(store.domesticContentSnapshot("xiaomi",mode:"api",now:now))
        XCTAssertEqual(retained.planPercent,40);XCTAssertEqual(retained.updatedAt,now);XCTAssertTrue(retained.stale)
        XCTAssertEqual(prefs.string(forKey:"domestic_fingerprint_xiaomi-api"),marker)
        XCTAssertEqual(store.domesticGeneration("xiaomi"),generation)
    }

    @MainActor func testNativeConfiguredFirstSidebarAndDeviceDataTable() throws {
        _ = NSApplication.shared
        let (name,prefs) = try isolated()
        let priorLanguage = UiText.language
        defer { prefs.removePersistentDomain(forName:name); UiText.apply(priorLanguage) }
        prefs.set("balance",forKey:"domestic_source_qwen")
        prefs.set(marker,forKey:"domestic_fingerprint_qwen-balance")
        prefs.set("package",forKey:"domestic_source_baidu")
        prefs.set(marker,forKey:"domestic_fingerprint_baidu-package")
        prefs.set("local",forKey:"domestic_source_kimi")
        prefs.set("console",forKey:"domestic_source_zhipu")
        let store = MacDataStore(defaults:prefs)
        // Even fresh quota data must never imply current account authorization.
        store.updateDomestic(try MacDomesticQuotaParser.zhipu(Data(#"{"code":200,"data":{"availableBalance":12.34}}"#.utf8)))
        let service = MacDomesticQuotaService(store:store,defaults:prefs,
            readMiMoCredential:{ _ in XCTFail("Unexpected credential read");return nil },
            saveMiMoCredential:{ _,_ in XCTFail("Unexpected credential write") },
            mimoTransport:{ _ in XCTFail("Unexpected network request");throw URLError(.cancelled) })
        let controller = MacDomesticQuotaWindow(service:service,store:store,defaults:prefs,loadPages:false)
        defer { controller.stop(); controller.window?.close() }
        let window = try XCTUnwrap(controller.window), content = try XCTUnwrap(window.contentView)
        func descendants(_ view:NSView) -> [NSView] { [view]+view.subviews.flatMap(descendants) }
        func button(_ id:String) throws -> NSButton {
            try XCTUnwrap(descendants(content).first(where:{$0.identifier?.rawValue == "model-provider-"+id}) as? NSButton)
        }
        let catalog = MacModelAccountCatalog.all.map(\.id)
        func expected(_ configured: [String]) -> [String] { catalog.filter { configured.contains($0) } + catalog.filter { !configured.contains($0) } }
        let form = MacBridgeSettingsForm("Fixture",subtitle:"",width:640,height:600)
        defer { form.window?.close() }
        let device = MacRegisteredDevice(kind:"tab5",name:"Fixture",providers:["deepseek","zhipu"])
        let controls = MacDeviceDataControls(page:form.page,device:device,defaults:prefs)
        let body = try XCTUnwrap(form.window?.contentView)
        XCTAssertEqual(Array(controls.providerDisplayOrder.prefix(2)),["qwen","baidu"])
        XCTAssertEqual(controls.providers.filter { $0.1.state == .on }.map(\.0),["deepseek","zhipu"],"ordering never modifies old checkboxes")
        XCTAssertNil(controls.changedOverrides())
        let auto=MacRegisteredDevice(kind:"esp8266",name:"Automatic",providers:[],quotaProviderOverrides:[:])
        let autoPolicy=MacQuotaCollectionPolicy(defaults:prefs,devices:{[auto]})
        autoPolicy.observeLocalAuthorization("codex",true)
        let autoControls=MacDeviceDataControls(page:MacBridgeSettingsPage(),device:auto,defaults:prefs,policy:autoPolicy)
        XCTAssertEqual(autoControls.providers.first{$0.0=="codex"}?.1.state,.on)
        XCTAssertNil(autoControls.changedOverrides(),"merely opening doesn't freeze automatic defaults")
        let google=try XCTUnwrap(autoControls.providers.first{$0.0=="antigravity"}?.1)
        google.performClick(nil)
        XCTAssertEqual(autoControls.changedOverrides(),["antigravity":true],"only the changed item becomes explicit")
        let quota = try XCTUnwrap(controls.sources.first(where:{$0.0 == "quotas"})?.1)
        quota.performClick(nil)
        XCTAssertTrue(controls.providers.allSatisfy{ !$0.1.isEnabled })
        XCTAssertEqual(controls.providers.filter { $0.1.state == .on }.map(\.0),["deepseek","zhipu"])
        quota.performClick(nil)
        XCTAssertTrue(controls.providers.allSatisfy{ $0.1.isEnabled })
        let output = ProcessInfo.processInfo.environment["AIBOT_QUOTA_PROVIDER_UI_PREVIEW_DIR"].map { URL(fileURLWithPath:$0) }
        if let output { try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true) }
        func capture(_ view:NSView, _ name:String) throws {
            guard let output else { return }
            let image = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
            view.effectiveAppearance.performAsCurrentDrawingAppearance { view.cacheDisplay(in:view.bounds,to:image) }
            try XCTUnwrap(image.representation(using:.png,properties:[:])).write(to:output.appendingPathComponent(name+".png"))
        }
        for (language,configured,notConfigured,unknown) in [("zh-CN","已配置","未配置","未确认"),("en","Configured","Not configured","Unconfirmed")] {
            UiText.apply(language)
            window.setContentSize(NSSize(width:940,height:620)); content.layoutSubtreeIfNeeded()
            controller.refreshProviderPresentation(); content.layoutSubtreeIfNeeded()
            XCTAssertEqual(controller.providerDisplayOrder,expected(["qwen","baidu"]))
            XCTAssertTrue(try button("qwen").attributedTitle.string.hasSuffix(configured))
            XCTAssertTrue(try button("kimi").attributedTitle.string.hasSuffix(notConfigured))
            XCTAssertTrue(try button("zhipu").attributedTitle.string.hasSuffix(unknown))
            for id in catalog {
                let row = try button(id)
                XCTAssertLessThanOrEqual(row.attributedTitle.size().width, row.bounds.width-12)
                XCTAssertTrue(row.accessibilityLabel()?.contains(MacModelAccountCatalog.provider(id)!.name) == true)
            }
            form.window?.setContentSize(NSSize(width:600,height:520)); body.layoutSubtreeIfNeeded(); form.page.fitDocument()
            let grid = try XCTUnwrap(descendants(body).first(where:{$0.identifier?.rawValue == "model-provider-configuration-grid"}) as? NSGridView)
            XCTAssertLessThanOrEqual(grid.bounds.width,form.page.contentSize.width-48+1)
            let configuredCell = try XCTUnwrap(descendants(body).first(where:{$0.identifier?.rawValue == "model-configuration-qwen"}) as? NSTextField)
            let unknownCell = try XCTUnwrap(descendants(body).first(where:{$0.identifier?.rawValue == "model-configuration-zhipu"}) as? NSTextField)
            XCTAssertEqual(configuredCell.stringValue,configured); XCTAssertEqual(unknownCell.stringValue,unknown)
            try capture(content,"account-provider-config-"+language)
            try capture(body,"device-provider-config-"+language)
        }
        let focused = try button("kimi")
        focused.performClick(nil)
        XCTAssertEqual(controller.selectedProviderID,"kimi")
        let hadFocus = window.makeFirstResponder(focused) && window.firstResponder === focused
        prefs.set(marker,forKey:"domestic_fingerprint_kimi-local")
        prefs.removeObject(forKey:"domestic_fingerprint_qwen-balance")
        controller.refreshProviderPresentation()
        XCTAssertEqual(controller.providerDisplayOrder,expected(["kimi","baidu"]))
        XCTAssertTrue(try button("kimi") === focused); XCTAssertEqual(controller.selectedProviderID,"kimi")
        XCTAssertEqual(focused.state,.on)
        if hadFocus { XCTAssertTrue(window.firstResponder === focused) }
    }
}
