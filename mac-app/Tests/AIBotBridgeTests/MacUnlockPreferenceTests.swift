import AppKit
import XCTest
@testable import AIBotBridge

final class MacUnlockPreferenceTests: XCTestCase {
    func testSyntheticUnlockAndLocalPreference() throws {
        XCTAssertGreaterThan(try MacHostUnlockValidation.run(), 0)
    }

    @MainActor
    func testSettingsCheckboxesWithoutCredentialAccess() throws {
        _ = NSApplication.shared
        let domain = "AI-bot.local-preference." + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(domain)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        defer { defaults.removePersistentDomain(forName: domain); try? FileManager.default.removeItem(at: root) }
        let pair = MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:Data(repeating:7,count:32),confirmed:true)
        let unlock = MacHostUnlock(defaults:defaults,read:{XCTFail("credential read");return nil},write:{_ in XCTFail("credential write")},remove:{XCTFail("credential delete")},locked:{true},execute:{_,_,_,_ in false},schedule:{_ in})
        let computer = MacTab5Computer(defaults:defaults,backend:.init(read:{ ["locked":true] },perform:{_,_,_ in false}))
        let codex = MacTab5Codex(store:.init(root:root,key:{pair.key}),enabled:{false},call:{_,_ in [:]})
        let voice = MacTab5Voice(enabled:{false},backend:.init(start:{_,_ in},feed:{_ in},finish:{},cancel:{}))
        let service = MacTab5Service(port:8765,host:{nil},gallery:.init(directory:root),computer:computer,codex:codex,voice:voice,birthdays:.init(directory:root),agenda:.init(directory:root),unlock:unlock,load:{pair},save:{_ in})
        defer { service.stop() }
        XCTAssertEqual(service.currentPairing, pair)
        func controls(_ view: NSView) -> [NSButton] {
            [view as? NSButton].compactMap { $0 } + view.subviews.flatMap { controls($0) }
        }
        for fresh in [true,false] {
            if !fresh { try unlock.setLocalEnabled(false,pair:pair) }
            let controller = MacUnlockSettingsWindow(service:service,diagnostics:{("Fixture","")})
            let content = try XCTUnwrap(controller.window?.contentView)
            controller.window?.appearance = NSAppearance(named: .aqua)
            controller.window?.displayIfNeeded()
            content.layoutSubtreeIfNeeded()
            let buttons = controls(content)
            XCTAssertEqual(try XCTUnwrap(buttons.first { $0.title == UiText.get("unlock.mac_wifi") }).state,.off)
            XCTAssertEqual(try XCTUnwrap(buttons.first { $0.title == UiText.get("unlock.mac_local") }).state,fresh ? .on : .off)
            XCTAssertFalse(unlock.configured(pair,transport:"USB"))
            if fresh, ProcessInfo.processInfo.environment["AIBOT_TEST_LAYOUT"] == "1" {
                try MacTab5UIValidation.render(content, to:root.deletingLastPathComponent().appendingPathComponent(domain+".png"))
                print("SYNTHETIC_LAYOUT",root.deletingLastPathComponent().appendingPathComponent(domain+".png").path)
            }
        }
    }
}
