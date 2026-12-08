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
}
