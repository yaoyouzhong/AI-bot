import AppKit
import XCTest
@testable import AIBotBridge

final class DesktopUiLanguageTests: XCTestCase {
    @MainActor func testTab5DisplayPagesAndEmptyReleaseNotesAreLocalized() throws {
        _ = NSApplication.shared
        let original = UiText.language
        defer { UiText.apply(original) }
        UiText.apply("zh-CN")
        let (owner, content) = MacTab5SettingsForm.fixture()
        defer { content.window?.close(); withExtendedLifetime(owner) {} }
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        let popup = try XCTUnwrap(descendants(content).compactMap { $0 as? NSPopUpButton }.first { $0.numberOfItems == 9 })
        let checks = descendants(content).compactMap { $0 as? NSButton }.filter { MacTab5DisplaySettings.pages.contains($0.title) }
        XCTAssertEqual(checks.count, 8)
        popup.selectItem(at: 3)
        checks[0].state = .off
        UiText.apply("en")
        XCTAssertEqual(popup.itemTitles, ["Automatic"] + MacTab5DisplaySettings.pageKeys.map { UiText.get($0) })
        XCTAssertEqual(popup.indexOfSelectedItem, 3)
        XCTAssertEqual(Set(checks.map(\.title)), Set(MacTab5DisplaySettings.pages))
        XCTAssertEqual(checks[0].state, .off)
        XCTAssertEqual(MacUpdateNotes.selected("",component:"tab5",version:"1.2.3"),UiText.get("updates.no_notes"))
        XCTAssertEqual(MacUpdateNotes.selected("原始发布说明",component:"tab5",version:"1.2.3"),"原始发布说明")
        UiText.apply("zh-CN")
        XCTAssertEqual(MacUpdateNotes.selected("",component:"tab5",version:"1.2.3"),UiText.get("updates.no_notes"))
    }

    func testExplicitResourcesAndOpaqueContent() {
        XCTAssertEqual(UiText.normalize(nil), "zh-CN")
        XCTAssertEqual(UiText.normalize("de"), "zh-CN")
        XCTAssertEqual(UiText.get("common.save", language: "en"), "Save")
        XCTAssertEqual(UiText.get("common.save", language: "zh-CN"), "保存")
        let content = "保存 / 会话 {1} / 曲目 🎵"
        XCTAssertTrue(UiText.formatted("devices.remove_confirm", language: "en", arguments: [content]).contains(content))
    }

    func testQuotaCoverageUiMetadataDoesNotChangeWireEncoding() throws {
        let original=MacQuotaTrend.Day(date:"2026-12-08",label:"12-08",used:3,partial:false)
        var projected=original
        projected.coverageSamples=[.init(at:Date(timeIntervalSince1970:100),weekly:70)]
        projected.coverage="原始覆盖 Raw {0}"
        let encoder=JSONEncoder();encoder.outputFormatting=[.sortedKeys]
        XCTAssertEqual(try encoder.encode(original),try encoder.encode(projected))
        XCTAssertNil(try JSONDecoder().decode(MacQuotaTrend.Day.self,from:encoder.encode(projected)).coverageSamples)
    }

    func testExplicitNestedUiValuesKeepOpaqueContentAndTargetLanguage() {
        let content="原文 {0}{1} / gallery.browser"
        XCTAssertEqual(UiText.formatted("window.title",language:"en",arguments:[UiText.text("gallery.browser")]),"AI-bot · Browse artworks")
        XCTAssertEqual(UiText.formatted("window.title",language:"zh-CN",arguments:[UiText.text("gallery.browser")]),"AI-bot · 浏览作品")
        XCTAssertEqual(UiText.formatted("gallery.metadata",language:"en",arguments:[content,UiText.text("gallery.hd",1280,720)]),content+" · HD original 1280×720")
    }

    @MainActor func testSelectionAppliesImmediatelyWithoutReplacingDraftAndPersists() throws {
        _ = NSApplication.shared
        let suite = "AI-bot-ui-language-test-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite); UiText.apply("zh-CN") }
        defaults.set("原曲目 / music", forKey: "untouched")
        UiText.initialize("zh-CN")
        let control = MacUiLanguageControl(defaults: defaults)
        let draft = NSTextField(string: "保存 / current conversation {1}")
        let original = draft.stringValue
        control.selector.selectItem(at: 1); control.selector.sendAction(control.selector.action, to: control.selector.target)
        XCTAssertEqual(UiText.language, "en")
        XCTAssertTrue(control.receipt.isHidden)
        XCTAssertEqual(UserDefaults(suiteName: suite)?.string(forKey: UiText.settingKey), "en")
        XCTAssertEqual(defaults.string(forKey: "untouched"), "原曲目 / music")
        XCTAssertEqual(draft.stringValue, original)
        XCTAssertFalse(MacUiLanguageControl.persist("unsupported", defaults: defaults))
        XCTAssertEqual(defaults.string(forKey: UiText.settingKey), "en")
        let save = MacSettingsButton(key: "common.save", role: .primary) {}
        let cancel = MacSettingsButton(key: "common.cancel", role: .cancel) {}
        XCTAssertEqual(save.keyEquivalent, "\r"); XCTAssertEqual(cancel.keyEquivalent, "\u{1b}")
        UiText.apply("zh-CN")
        XCTAssertEqual(save.title, "保存"); XCTAssertEqual(cancel.title, "取消")
        XCTAssertEqual(draft.stringValue, original)
    }
    @MainActor func testBoundAdvancedOptionsAndOpaqueReceiptsKeepDraftState() throws {
        _ = NSApplication.shared
        UiText.initialize("zh-CN"); defer { UiText.apply("zh-CN") }
        let popup = MacSettingsControls.popup(keys: ["agenda.never", "agenda.workdays"])
        popup.selectItem(at: 1)
        let draft = NSTextField(string: "原文 Draft {0}{1}")
        let window = MacBridgeSettingsStyle.window(UiText.text("agenda.title"))
        defer { window.close() }
        let guardState = MacSettingsDraft(window) { MacSettingsDraft.values([popup,draft]) }
        draft.stringValue += " edited"
        let fingerprint = MacSettingsDraft.values([popup,draft])
        let receipt = MacBridgeSettingsStyle.note(UiText.text("weather.test_failed", "原错 Error {0}{1}"))
        UiText.apply("en")
        XCTAssertEqual(popup.titleOfSelectedItem, "Workdays")
        XCTAssertEqual(popup.indexOfSelectedItem, 1)
        XCTAssertEqual(MacSettingsDraft.values([popup,draft]), fingerprint)
        XCTAssertTrue(guardState.hasChanges)
        XCTAssertEqual(receipt.stringValue, "The test failed. Previous settings are kept. 原错 Error {0}{1}")
        UiText.raw(receipt, "实际原错 Raw {0}")
        UiText.apply("zh-CN")
        XCTAssertEqual(popup.titleOfSelectedItem, "工作日")
        XCTAssertEqual(receipt.stringValue, "实际原错 Raw {0}")
        XCTAssertEqual(MacSettingsDraft.values([popup,draft]), fingerprint)
        XCTAssertTrue(guardState.hasChanges)
    }

    func testPersistentDraftCheckIgnoresRuntimeDefaultsButDetectsRealWrites() throws {
        let suite="AI-bot-persistent-ui-"+UUID().uuidString
        let defaults=try XCTUnwrap(UserDefaults(suiteName:suite))
        defer { defaults.removePersistentDomain(forName:suite) }
        defaults.set("原草稿 Draft {0}",forKey:"editor-setting")
        let before=MacUiLanguageValidation.persistedEditorPreferences(defaults,suite:suite)
        defaults.register(defaults:["METAL_UI_TEST_RUNTIME":1])
        defaults.register(defaults:["METAL_UI_TEST_RUNTIME":2])
        XCTAssertTrue(NSDictionary(dictionary:MacUiLanguageValidation.persistedEditorPreferences(defaults,suite:suite)).isEqual(to:before))
        defaults.set("en",forKey:UiText.settingKey)
        XCTAssertTrue(NSDictionary(dictionary:MacUiLanguageValidation.persistedEditorPreferences(defaults,suite:suite)).isEqual(to:before))
        defaults.set("changed",forKey:"editor-setting")
        XCTAssertFalse(NSDictionary(dictionary:MacUiLanguageValidation.persistedEditorPreferences(defaults,suite:suite)).isEqual(to:before))
    }

    @MainActor func testNotificationOutcomeKeepsLegacyContractInEnglish() {
        UiText.apply("en"); defer { UiText.apply("zh-CN") }
        let options=MacNotificationOptions(), now=Date()
        let code=MacNotifications.outcomeCode(kind:"attention",options:options,at:now,last:nil,onDevice:false)
        XCTAssertEqual(code,"requested")
        XCTAssertEqual(MacNotifications.outcome(kind:"attention",options:options,at:now,last:nil,onDevice:false),"已请求通知")
        XCTAssertEqual(UiText.get("notice."+code),"Notification requested")
        let table=MacSettingsTable(keys:["birthday.reminder_column"],headerHints:["birthday.reminder_column_help"])
        XCTAssertEqual(table.table.tableColumns.first?.title,"Date / reminder")
        XCTAssertEqual(table.table.tableColumns.first?.headerToolTip,"Birthday date and advance reminder")
    }

    @MainActor func testVoiceDesktopPresentationLeavesRoutingAndRawDeviceNameAlone() throws {
        UiText.apply("en"); defer { UiText.apply("zh-CN") }
        let input=MacAudioInput(id:1,uid:"fixture",name:"DJI Original {0}{1}")
        let environment=MacVoiceEnvironment(inputs:[input],defaultInput:1,doubaoInstalled:true,doubaoEnabled:true,doubaoRunning:true,cable:true,speechPermission:true,microphonePermission:true,localRecognition:true)
        let value=MacVoiceSettings(provider:"local",source:.mac,input:"fixture",microphone:.device("fixture"))
        XCTAssertEqual(environment.expectedInput(for:value),"DJI microphone (DJI Original {0}{1})")
        XCTAssertEqual(try value.route(requested:"mac",inputs:[input],defaultInput:1).input?.uid,"fixture")
        let invalid=MacVoiceSettings(provider:"local",source:.mac,input:"",microphone:.invalid)
        XCTAssertEqual(environment.issue(for:invalid),UiText.get("voice.route_invalid"))
        XCTAssertEqual(MacVoiceRouteFailure.invalid.localizedDescription,UiText.get("voice.route_invalid",language:"zh-CN"))
        let voice=MacTab5Voice(enabled:{ false },backend:.init(start:{ _,_ in },feed:{ _ in },finish:{},cancel:{}))
        XCTAssertEqual(voice.microphoneStatus,"尚未启用")
        XCTAssertEqual(voice.microphoneUiStatus,"Not enabled")
    }
}
