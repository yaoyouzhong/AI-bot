import AppKit
import UserNotifications
import XCTest
@testable import AIBotBridge

final class MacFirmwareUpdateConnectionTests: XCTestCase {
    @MainActor func testConnectedReportsDriveUpdateCenterAndNotifications() async throws {
        _ = NSApplication.shared
        let language = UiText.language
        defer { UiText.apply(language) }
        UiText.apply("zh-CN")
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let suite = "AI-bot-firmware-update-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let pair = MacTab5Pairing(deviceId: "001122334455", usbPath: "/dev/cu.fixture", key: Data(repeating: 1, count: 32), confirmed: true)
        let codex = MacTab5Codex(store: .init(root: root, key: { pair.key }), enabled: { false }, call: { _, _ in [:] })
        let computer = MacTab5Computer(defaults: defaults, backend: .init(read: { [:] }, perform: { _, _, _ in false }))
        let voice = MacTab5Voice(enabled: { false }, backend: .init(start: { _, _ in }, feed: { _ in }, finish: {}, cancel: {}))
        let service = MacTab5Service(port: 0, host: { nil }, gallery: .init(directory: root), computer: computer, codex: codex, voice: voice,
                                     birthdays: MacBirthdays(directory: root), agenda: MacAgenda(directory: root), load: { pair }, save: { _ in })
        defer { service.stop() }
        let registry = MacDeviceRegistry(directory: root)
        try registry.add("tab5"); try registry.add("esp8266")
        var esp = MacUpdateWindow.ESPConnection()
        let tag = "v1.0.53"
        let names = ["AI-bot-tab5-0.2.328-ui-upgrade.zip", "AI-bot-esp8266-0.5.9-firmware.zip", "AI-bot-bridge-v0.6.45-macos-arm64.zip"]
        let assets = names.flatMap { [$0, $0 + ".sha256"] }.map {
            ["name": $0, "size": 100, "browser_download_url": "https://github.com/yaoyouzhong/AI-bot/releases/download/\(tag)/\($0)"] as [String: Any]
        }
        let catalog = try JSONSerialization.data(withJSONObject: [["tag_name": tag, "draft": false, "prerelease": false, "assets": assets]])
        var catalogRequests = 0, notifications: [String] = []
        defaults.set(true, forKey: MacUpdateWindow.automaticKey)
        defaults.set("0.1.0", forKey: "update_notified_bridge")
        let updates = MacUpdateWindow(tab5: service, registry: registry, defaults: defaults, espConnection: { esp },
                                      upgradeTools: { XCTFail("Unexpected upgrade") }, espTools: { _, _, _, _ in XCTFail("Unexpected upgrade") },
                                      installDesktop: { _, _ in XCTFail("Unexpected install") }, catalogPage: { _ in catalogRequests += 1; return catalog },
                                      notificationSender: { request, completed in notifications.append(request.identifier); completed(nil) }, installedBridgeVersion: { "0.6.45" })
        defer { updates.window?.close() }
        let content = try XCTUnwrap(updates.window?.contentView)
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        let table = try XCTUnwrap(descendants(content).compactMap { $0 as? MacSettingsTable }.first)
        func row(_ key: String) throws -> [String] {
            try XCTUnwrap(table.rows.first { $0.first == UiText.get(key) })
        }
        func usb(_ version: String?) {
            service.usbState("fixture", confirmed: true)
            var report: [String: Any] = ["deviceId": pair.deviceId]
            if let version { report["firmware"] = version }
            service.observeUSBInfo(report, requestStarted: ProcessInfo.processInfo.systemUptime, sequence: 1)
        }
        func check(_ count: Int, _ pending: [String]) {
            updates.open(component: "tab5")
            XCTAssertEqual(updates.availableUpdateCount, count)
            XCTAssertEqual(updates.pendingUpdateComponents, pending)
        }
        updates.open(component: "tab5")
        for _ in 0..<100 where updates.busy { try await Task.sleep(nanoseconds: 20_000_000) }
        XCTAssertFalse(updates.busy)
        check(0, [])
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            XCTAssertEqual(try row("updates.bridge_mac").last,UiText.get("updates.current_status"))
            XCTAssertEqual(try row("updates.tab5")[1],UiText.get("updates.connect_version"))
            XCTAssertEqual(try row("updates.esp")[1],UiText.get("updates.connect_version"))
        }
        UiText.apply("zh-CN")
        XCTAssertNil(MacReleaseCatalog.version("0.5.11-R2"))
        for (version, status) in [("0.5.11-R2", "updates.newer_status"), ("0.5.9-R10", "updates.current_status")] {
            esp = .init(port: "/dev/cu.esp", id: "esp8266-001122334455", firmware: version)
            check(0, [])
            XCTAssertEqual(try row("updates.esp")[1], version)
            XCTAssertEqual(try row("updates.esp").last, UiText.get(status))
            updates.notifyAvailableUpdates()
            XCTAssertTrue(notifications.isEmpty)
        }
        esp = .init(firmware: "0.5.11-R2")
        check(0, [])
        XCTAssertEqual(try row("updates.esp")[1], UiText.format("updates.last_report", "0.5.11-R2"))
        for bad in ["0.5.11-R0", "0.5.11-R01", "0.5.11-R", "0.5.11-r2", "0.5.11-R-1",
            "0.5.11-R2-ui", "0.5.11-R2\n", "0.5.11-R２", "0.5.11-R2+meta", "0.5.11-ui",
            "0.5.11-R2-R3", "0.5.11-R2 ", "0.5.11-R2/extra", "2147483648.0.0-R1", "0.5.11-R1234567890123456789012345"] {
            esp = .init(firmware: bad, lanOnline: true)
            check(0, [])
            XCTAssertEqual(try row("updates.esp")[1], UiText.get("updates.invalid_version"))
        }
        esp = .init(firmware: "0.5.8-R2", lanOnline: true)
        check(1, ["esp8266"])
        XCTAssertEqual(try row("updates.esp")[1], "0.5.8-R2")
        usb("0.2.327-ui")
        esp = .init(port: "/dev/cu.esp", id: "esp8266-001122334455", firmware: "0.5.8")
        check(2, ["esp8266", "tab5"])
        XCTAssertEqual(try row("updates.tab5").last, UiText.get("updates.available_status"))
        service.usbState("disconnected")
        esp = .init(firmware: "0.5.8")
        check(0, [])
        updates.notifyAvailableUpdates()
        XCTAssertTrue(notifications.isEmpty)
        XCTAssertNil(defaults.string(forKey: "update_notified_tab5"))
        XCTAssertNil(defaults.string(forKey: "update_notified_esp8266"))
        XCTAssertEqual(defaults.string(forKey: "update_notified_bridge"), "0.1.0")
        XCTAssertEqual(service.connectionStatus.reportedFirmware, "0.2.327-ui")
        for language in ["zh-CN", "en"] {
            UiText.apply(language)
            XCTAssertEqual(try row("updates.tab5")[1], UiText.format("updates.last_report", "0.2.327-ui"))
            XCTAssertEqual(try row("updates.tab5").last, UiText.get("updates.offline_status"))
            XCTAssertEqual(try row("updates.esp").last, UiText.get("updates.offline_status"))
            XCTAssertEqual(try row("updates.esp")[1], UiText.format("updates.last_report", "0.5.8"))
            let preview = ProcessInfo.processInfo.environment["RUNNER_TEMP"].map { URL(fileURLWithPath: $0).appendingPathComponent("firmware-update-macos") } ?? root
            try FileManager.default.createDirectory(at: preview, withIntermediateDirectories: true)
            content.layoutSubtreeIfNeeded()
            try MacTab5UIValidation.render(content, to: preview.appendingPathComponent("firmware-offline-\(language).png"))
        }
        UiText.apply("zh-CN")
        usb(nil)
        esp = .init(lanOnline: true)
        check(0, [])
        XCTAssertEqual(try row("updates.tab5").last, UiText.get("updates.unknown_status"))
        XCTAssertEqual(try row("updates.esp").last, UiText.get("updates.unknown_status"))
        usb("invalid")
        esp = .init(firmware: "01.2.3", lanOnline: true)
        check(0, [])
        XCTAssertEqual(try row("updates.esp")[1], UiText.get("updates.invalid_version"))
        usb("0.2.329-ui")
        check(0, [])
        XCTAssertEqual(try row("updates.tab5").last, UiText.get("updates.newer_status"))
        usb("0.2.328-ui")
        check(0, [])
        XCTAssertEqual(try row("updates.tab5").last, UiText.get("updates.current_status"))
        service.usbState("disconnected")
        let nonce = String(repeating: "a", count: 32), version = "0.2.327-ui"
        let signed: [String: Any] = ["firmware": version, "firmwareProof": MacTab5Protocol.proof(key: pair.key, message: "FIRMWARE|\(nonce)|\(version)")]
        service.observeBLEInfo(signed, nonce: nonce) // identity handshake alone is not a status ACK
        service.bleState("fixture", confirmed: true)
        check(0, [])
        service.observeBLEInfo(signed, nonce: nonce, statusConfirmed: true)
        esp = .init(firmware: "0.5.8", lanOnline: true)
        check(2, ["esp8266", "tab5"])
        XCTAssertEqual(catalogRequests, 1, "Reconnect must reuse the successful release catalog")
        updates.notifyAvailableUpdates()
        XCTAssertEqual(notifications, ["update_notified_esp8266", "update_notified_tab5"])
        for _ in 0..<100 where defaults.string(forKey: "update_notified_tab5") == nil {
            try await Task.sleep(nanoseconds: 20_000_000)
        }
        XCTAssertEqual(defaults.string(forKey: "update_notified_tab5"), "0.2.328-ui")
        XCTAssertEqual(defaults.string(forKey: "update_notified_esp8266"), "0.5.9")
        check(2, [])
        updates.notifyAvailableUpdates()
        XCTAssertEqual(notifications.count, 2, "Do not repeat a component/version notice")
        service.bleState("disconnected")
        check(1, [])
    }
}
