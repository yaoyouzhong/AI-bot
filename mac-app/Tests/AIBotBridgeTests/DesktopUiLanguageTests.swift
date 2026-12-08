import AppKit
import XCTest
@testable import AIBotBridge

final class DesktopUiLanguageTests: XCTestCase {
    func testExplicitResourcesAndOpaqueContent() {
        XCTAssertEqual(UiText.normalize(nil), "zh-CN")
        XCTAssertEqual(UiText.normalize("de"), "zh-CN")
        XCTAssertEqual(UiText.get("common.save", language: "en"), "Save")
        XCTAssertEqual(UiText.get("common.save", language: "zh-CN"), "保存")
        let content = "保存 / 会话 {1} / 曲目 🎵"
        XCTAssertTrue(UiText.formatted("devices.remove_confirm", language: "en", arguments: [content]).contains(content))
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

}
