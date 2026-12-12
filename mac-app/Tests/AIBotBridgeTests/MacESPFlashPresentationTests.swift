import XCTest
import AppKit
@testable import AIBotBridge

final class MacESPFlashPresentationTests: XCTestCase {
    private func testDirectory(_ check: (URL, UserDefaults) throws -> Void) throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let suite = "AI-bot-esp-flash-test-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer {
            defaults.removePersistentDomain(forName: suite)
            try? FileManager.default.removeItem(at: root)
        }
        try check(root, defaults)
    }

    func testBackupFolderRememberedOnlyAfterValidExplicitSelection() throws {
        try testDirectory { root, defaults in
            let original = root.appendingPathComponent("default"), chosen = root.appendingPathComponent("chosen")
            try FileManager.default.createDirectory(at: chosen, withIntermediateDirectories: true)
            var picks = 0, validates = 0
            let location = MacESPBackupDirectory(defaults: defaults, original: original, prepare: { url in
                validates += 1
                guard url.path == original.path || url.path == chosen.path else { throw CocoaError(.fileWriteNoPermission) }
                try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
                return url
            })
            XCTAssertEqual(location.remembered.path, original.path)
            XCTAssertNil(try location.choose(required: false, picker: { _ in picks += 1; return chosen }))
            XCTAssertEqual(picks, 0); XCTAssertEqual(validates, 0)
            XCTAssertThrowsError(try location.choose(required: true, picker: { url in
                picks += 1; XCTAssertEqual(url, original); return nil
            })) { XCTAssertTrue($0 is CancellationError) }
            XCTAssertNil(defaults.string(forKey: MacESPBackupDirectory.preferenceKey))
            XCTAssertEqual(try location.choose(required: true, picker: { url in
                XCTAssertEqual(url, original); return chosen
            }), chosen)
            XCTAssertEqual(location.remembered.path, chosen.path)
            XCTAssertEqual(try location.folderToOpen().path, chosen.path)
            XCTAssertThrowsError(try location.choose(required: true, picker: { url in
                XCTAssertEqual(url.path, chosen.path); return root.appendingPathComponent("denied")
            }))
            XCTAssertEqual(location.remembered.path, chosen.path)
            XCTAssertThrowsError(try location.choose(required: true, picker: { _ in nil })) { XCTAssertTrue($0 is CancellationError) }
            XCTAssertEqual(location.remembered.path, chosen.path)
            // The local backup destination is not a configuration-transfer field.
            XCTAssertFalse(MacConfigurationArchive.fields.map { $0.0 }.contains(MacESPBackupDirectory.preferenceKey))
            XCTAssertThrowsError(try MacConfigurationArchive(settings:[MacESPBackupDirectory.preferenceKey:chosen.path],birthdays:[]).validate())
        }
    }

    func testReconnectIsFreshMatchedPongOrBoundedUnconfirmed() throws {
        let id = "esp8266-123456789abc", other = "esp8266-123456789abd"
        let monitor = MacESPFlashReconnect(expectedDevice:id, verifiedWriteAt:100)
        func handshake(_ device: String, _ time: TimeInterval) -> MacESPVerifiedHandshake {
            .init(port:"/dev/cu.fixture", deviceId:device, verifiedAt:time)
        }
        XCTAssertEqual(monitor.state(now:100,handshake:nil),.confirming)
        XCTAssertEqual(monitor.state(now:110,handshake:handshake(id,99)),.confirming) // stale
        XCTAssertEqual(monitor.state(now:110,handshake:handshake(id,100)),.confirming) // equal watermark
        XCTAssertEqual(monitor.state(now:110,handshake:handshake(other,108)),.confirming)
        XCTAssertEqual(monitor.state(now:110,handshake:handshake(id,111)),.confirming) // invalid future
        XCTAssertEqual(monitor.state(now:110,handshake:handshake(id,108)),.connected)
        XCTAssertEqual(monitor.state(now:120,handshake:nil),.unconfirmed)
        XCTAssertEqual(monitor.state(now:121,handshake:handshake(other,121)),.unconfirmed)
        XCTAssertEqual(monitor.state(now:121,handshake:handshake(id,121)),.connected) // late real handshake
        XCTAssertEqual(MacESPFlashReconnect(expectedDevice:nil,verifiedWriteAt:100).state(now:101,handshake:handshake(id,101)),.unconfirmed)

        let serial = MacSerialConnectionState()
        serial.setConnection(port:"/dev/cu.fixture",host:nil)
        XCTAssertNil(serial.verifiedHandshake()) // OS enumeration is not a pong
        let pong = try XCTUnwrap(SerialBridge.parsePong("@AIBOT {\"version\":1,\"type\":\"pong\",\"device\":\"esp8266\",\"device_id\":\"esp8266-123456789abc\"}"))
        serial.setConnection(port:"/dev/cu.fixture",host:nil,handshake:pong)
        let observation = try XCTUnwrap(serial.verifiedHandshake())
        XCTAssertEqual(observation.deviceId,id)
        XCTAssertGreaterThan(observation.verifiedAt,0)
        serial.setConnection(port:nil,host:nil)
        XCTAssertNil(serial.verifiedHandshake())
    }

    @MainActor func testActualBackupEntryCancelAndCheckedWriteNeverBeginOnInvalidFolder() throws {
        _ = NSApplication.shared
        try testDirectory { root, defaults in
            let port = "/dev/cu.fixture", id = "esp8266-123456789abc"
            let location = MacESPBackupDirectory(defaults:defaults,original:root,prepare:{ url in
                guard url.path == root.path else { throw CocoaError(.fileWriteNoPermission) }
                return url
            })
            var pickCount = 0, beginCount = 0
            var folder: URL? = nil
            // All operation starts are deliberately refused. No mock can open
            // a serial port/tool or create a backup/firmware output.
            let controller = MacFirmwareFlashWindow(bridgePort:port,begin:{beginCount += 1;return false},
                suspend:{XCTFail("Unexpected suspend")},finish:{_ in XCTFail("Unexpected finish")},
                discover:{[port]},watchDevices:false,backupDirectory:location,chooseBackupFolder:{ initial in
                    pickCount += 1; XCTAssertEqual(initial.path,root.path); return folder
                })
            let window = try XCTUnwrap(controller.window), view = try XCTUnwrap(window.contentView)
            defer { window.orderOut(nil) }
            func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
            func button(_ id: String) throws -> NSButton {
                try XCTUnwrap(descendants(view).compactMap{$0 as? NSButton}.first{$0.identifier?.rawValue==id})
            }
            let backup = try button("esp8266-flash-backup")
            let start = try button("esp8266-flash-start")
            let check = try button("esp8266-flash-backup-before")
            let receipt = try XCTUnwrap(descendants(view).compactMap{$0 as? NSTextField}.first{$0.identifier?.rawValue=="esp8266-flash-status"})
            let package = root.appendingPathComponent("fixture.zip") // never opened
            controller.setBackupOnly(true)
            XCTAssertTrue(start.isHidden && !start.isEnabled && check.isHidden)
            XCTAssertTrue(backup.isEnabled && !backup.isHidden)
            backup.performClick(nil)
            XCTAssertEqual(pickCount,1); XCTAssertEqual(beginCount,0)
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.cancelled"))
            controller.setBackupOnly(false)
            XCTAssertFalse(start.isHidden || check.isHidden)
            pickCount = 0
            backup.performClick(nil)
            XCTAssertEqual(pickCount,1); XCTAssertEqual(beginCount,0)
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.cancelled"))
            folder = root.appendingPathComponent("not-writable")
            backup.performClick(nil)
            XCTAssertEqual(pickCount,2); XCTAssertEqual(beginCount,0)
            XCTAssertTrue(receipt.stringValue.contains(UiText.get("flash.backup_directory_invalid")))
            try controller.installDownloaded(package,port:port,automaticDevice:nil)
            XCTAssertEqual(check.state,.off)
            start.performClick(nil)
            XCTAssertEqual(pickCount,2); XCTAssertEqual(beginCount,1) // unchecked means no picker
            folder = nil; check.state = .on; start.performClick(nil)
            XCTAssertEqual(pickCount,3); XCTAssertEqual(beginCount,1)
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.cancelled"))
            // Downloaded automatic/legacy share the same runtime preflight.
            XCTAssertThrowsError(try controller.installDownloaded(package,port:port,automaticDevice:id,backupBefore:true)) {
                XCTAssertTrue($0 is CancellationError)
            }
            XCTAssertEqual(pickCount,4); XCTAssertEqual(beginCount,1)
            XCTAssertThrowsError(try controller.installDownloaded(package,port:port,automaticDevice:id,backupBefore:false))
            XCTAssertEqual(pickCount,4); XCTAssertEqual(beginCount,2)
            folder = root
            backup.performClick(nil)
            XCTAssertEqual(pickCount,5); XCTAssertEqual(beginCount,3)
            XCTAssertEqual(defaults.string(forKey:MacESPBackupDirectory.preferenceKey),root.path)
        }
    }

    @MainActor func testActualReceiptUsesBilingualReconnectStateWithoutAnyOperation() throws {
        _ = NSApplication.shared
        let originalLanguage = UiText.language
        defer { UiText.apply(originalLanguage) }
        var time: TimeInterval = 100
        var observation: MacESPVerifiedHandshake? = nil
        let id = "esp8266-123456789abc"
        let controller = MacFirmwareFlashWindow(bridgePort:"/dev/cu.fixture",begin:{XCTFail("Unexpected begin");return false},
            suspend:{XCTFail("Unexpected suspend")},finish:{_ in XCTFail("Unexpected finish")},discover:{[]},watchDevices:false,
            connectionObservation:{observation},uptime:{time})
        let window = try XCTUnwrap(controller.window), view = try XCTUnwrap(window.contentView)
        defer { window.orderOut(nil) }
        func descendants(_ view:NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        let receipt = try XCTUnwrap(descendants(view).compactMap{$0 as? NSTextField}.first{$0.identifier?.rawValue=="esp8266-flash-status"})
        let output = ProcessInfo.processInfo.environment["AIBOT_ESP_BACKUP_UI_PREVIEW_DIR"].map { URL(fileURLWithPath:$0) }
        if let output { try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true) }
        func inspect(_ key: String, language: String) throws {
            XCTAssertEqual(receipt.stringValue,UiText.get(key))
            XCTAssertNotEqual(receipt.stringValue,key)
            for (name,size) in [("normal",NSSize(width:680,height:560)),("minimum",NSSize(width:600,height:440))] {
                window.setContentSize(size); view.layoutSubtreeIfNeeded()
                let font = receipt.font ?? NSFont.systemFont(ofSize:12)
                let width = ceil((receipt.stringValue as NSString).size(withAttributes:[.font:font]).width)
                XCTAssertGreaterThanOrEqual(receipt.bounds.width,width)
                XCTAssertGreaterThanOrEqual(receipt.bounds.height,font.ascender-font.descender)
                if let output { try MacTab5UIValidation.render(view,to:output.appendingPathComponent("esp8266-\(key)-\(language)-\(name).png")) }
            }
        }
        for language in ["zh-CN","en"] {
            UiText.apply(language); time=100; observation=nil
            controller.presentVerifiedWrite(expectedDevice:id,verifiedAt:100)
            try inspect("flash.write_confirming",language:language)
            time=108
            observation = .init(port:"/dev/cu.reenumerated",deviceId:id,verifiedAt:107)
            controller.updateReconnect()
            try inspect("flash.write_connected",language:language)
            time=200; observation=nil
            controller.presentVerifiedWrite(expectedDevice:id,verifiedAt:200)
            time=220; controller.updateReconnect()
            try inspect("flash.write_unconfirmed",language:language)
            time=225; observation = .init(port:"/dev/cu.reenumerated",deviceId:id,verifiedAt:224)
            controller.updateReconnect()
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.write_connected"))
            // Closing a pending receipt ends the monitor: subsequent real
            // handshake must not update a stale operation on reopening.
            time=300; observation=nil
            controller.presentVerifiedWrite(expectedDevice:id,verifiedAt:300)
            XCTAssertTrue(controller.windowShouldClose(window))
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.write_unconfirmed"))
            time=305; observation = .init(port:"/dev/cu.reenumerated",deviceId:id,verifiedAt:304)
            controller.updateReconnect()
            XCTAssertEqual(receipt.stringValue,UiText.get("flash.write_unconfirmed"))
        }
    }
}
