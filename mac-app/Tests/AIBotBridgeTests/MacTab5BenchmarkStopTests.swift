import XCTest
import AppKit
import ServiceManagement
@testable import AIBotBridge

final class MacTab5BenchmarkStopTests: XCTestCase {
    @MainActor func testStopOnceAndPollUntilDeviceAcknowledges() async throws {
        var actions:[String] = [], tick = 0.0
        let result = try await MacTab5BenchmarkStop.run(gallery:false,request:{ action in
            actions.append(action)
            return ["result":actions.count < 3 ? "running;USB,up,1,8192/262144":"cancelled;USB,up,1,8192,100,0"]
        },now:{ tick },wait:{ tick += 1 })
        XCTAssertEqual(actions,["cancel","status","status"])
        XCTAssertTrue(result.hasPrefix("cancelled;"))
    }
    @MainActor func testGalleryAndCompletedResultsKeepTheirActualState() async throws {
        var actions:[String] = []
        let result = try await MacTab5BenchmarkStop.run(gallery:true,request:{ action in
            actions.append(action); return ["result":actions.count == 1 ? "running;starting":"complete;gallery,USB,8,100,100,0,0,0,0"]
        },wait:{})
        XCTAssertEqual(actions,["gallery_cancel","gallery_status"])
        XCTAssertTrue(result.hasPrefix("complete;"))
    }
    @MainActor func testRunningResultCannotBeReportedAsStoppedAfterDeadline() async throws {
        var tick = 0.0
        do {
            _ = try await MacTab5BenchmarkStop.run(gallery:false,request:{ _ in ["result":"running;starting"] },now:{ tick },wait:{ tick += 8 })
            XCTFail("Unconfirmed running device was accepted")
        } catch { XCTAssertEqual(error as? MacTab5Error,.timeout) }
    }
}

final class MacTab5BenchmarkRecoveryTests: XCTestCase {
    private let pair = MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:Data(repeating:1,count:32),confirmed:true)
    private func reply(_ value:String, device:String? = nil) -> [String:Any] {
        ["type":"tab5_benchmark","version":1,"deviceId":device ?? pair.deviceId,"result":value]
    }
    func testExpiredStatusReadsBothModesWithoutStarting() throws {
        for action in ["status","gallery_status"] {
            var calls:[String] = []
            let result = try MacTab5BenchmarkCommand.run(action,pair:pair,currentPairing:{ self.pair },exchange:{ command in
                calls.append(command)
                if calls.count == 1 { throw MacTab5USBAuthenticationRequired() }
                return self.reply("running;starting")
            },recover:{ calls.append("authenticate") })
            XCTAssertEqual(calls,[action,"authenticate",action])
            XCTAssertEqual(result["result"] as? String,"running;starting")
        }
    }
    func testLostStartReplyJoinsRunningBenchmark() throws {
        for action in ["start","gallery_start"] {
            var calls:[String] = []
            let result = try MacTab5BenchmarkCommand.run(action,pair:pair,currentPairing:{ self.pair },exchange:{ command in
                calls.append(command)
                if command == action { throw MacTab5Error.timeout }
                return self.reply("running;starting")
            },recover:{ calls.append("authenticate") })
            XCTAssertEqual(calls,[action,"authenticate",action == "start" ? "status":"gallery_status"])
            XCTAssertEqual(result["result"] as? String,"running;starting")
        }
    }
    func testLostStartReplyDoesNotAcceptOldFinishedRecord() {
        var calls:[String] = []
        XCTAssertThrowsError(try MacTab5BenchmarkCommand.run("start",pair:pair,currentPairing:{ self.pair },exchange:{ command in
            calls.append(command)
            if command == "start" { throw MacTab5Error.serial }
            return self.reply("complete;USB,up,1,262144,100,0")
        },recover:{ calls.append("authenticate") })) { error in
            XCTAssertEqual(error.localizedDescription,MacTab5BenchmarkCommand.unknown)
        }
        XCTAssertEqual(calls,["start","authenticate","status"])
    }
    func testLostStartReplyWithUnknownStatusNeverResends() {
        for status in ["invalid","timeout"] {
            var calls:[String] = []
            XCTAssertThrowsError(try MacTab5BenchmarkCommand.run("gallery_start",pair:pair,currentPairing:{ self.pair },exchange:{ command in
                calls.append(command)
                if command == "gallery_start" || status == "timeout" { throw MacTab5Error.timeout }
                return self.reply(status)
            },recover:{ calls.append("authenticate") })) { error in
                XCTAssertEqual(error.localizedDescription,MacTab5BenchmarkCommand.unknown)
            }
            XCTAssertEqual(calls,["gallery_start","authenticate","gallery_status"])
        }
    }
    func testExplicitRejectionReadsRunningButDoesNotRestartStoppedOrUnknown() throws {
        for state in ["running;starting","idle","invalid","rejected"] {
            var calls:[String] = []
            let operation = Result { try MacTab5BenchmarkCommand.run("start",pair:pair,currentPairing:{ self.pair },exchange:{ command in
                calls.append(command)
                if command == "start" || state == "rejected" { throw MacTab5USBAuthenticationRequired() }
                return self.reply(state)
            },recover:{ calls.append("authenticate") }) }
            if state.hasPrefix("running;") { XCTAssertEqual(try operation.get()["result"] as? String,state) }
            else { XCTAssertThrowsError(try operation.get()) }
            XCTAssertEqual(calls,["start","authenticate","status"])
        }
    }
    func testStopRejectionPreservesExistingFailureBoundary() {
        for state in ["running;starting","cancelled;starting"] {
            var calls:[String] = []
            XCTAssertThrowsError(try MacTab5BenchmarkCommand.run("cancel",pair:pair,currentPairing:{ self.pair },exchange:{ command in
                calls.append(command)
                if command == "cancel" { throw MacTab5USBAuthenticationRequired() }
                return self.reply(state)
            },recover:{ calls.append("authenticate") })) { error in
                XCTAssertTrue(error is MacTab5USBAuthenticationRequired)
            }
            XCTAssertEqual(calls,["cancel"])
        }
    }
    func testRecoveryDoesNotUseChangedPairingOrForeignReply() {
        var calls:[String] = [], pairing = pair
        XCTAssertThrowsError(try MacTab5BenchmarkCommand.run("status",pair:pair,currentPairing:{ pairing },exchange:{ command in
            calls.append(command); throw MacTab5USBAuthenticationRequired()
        },recover:{
            pairing = .init(deviceId:"aabbccddeeff",usbPath:self.pair.usbPath,key:self.pair.key,confirmed:true)
        })) { XCTAssertEqual($0 as? MacTab5Error,.identity) }
        XCTAssertEqual(calls,["status"])
        calls = []
        XCTAssertThrowsError(try MacTab5BenchmarkCommand.run("start",pair:pair,currentPairing:{ self.pair },exchange:{ command in
            calls.append(command)
            if command == "start" { throw MacTab5Error.timeout }
            return self.reply("running;starting",device:"aabbccddeeff")
        },recover:{})) { XCTAssertEqual($0 as? MacTab5Error,.identity) }
        XCTAssertEqual(calls,["start","status"])
    }
    func testBenchmarkCommandScopeExcludesFirmwareProbeActions() {
        XCTAssertEqual(Set(MacTab5BenchmarkCommand.actions),Set(["start","status","cancel","gallery_start","gallery_status","gallery_cancel"]))
        XCTAssertFalse(MacTab5BenchmarkCommand.actions.contains("ble_firmware_probe"))
        XCTAssertFalse(MacTab5BenchmarkCommand.actions.contains("ble_ota_probe"))
        // The USB link diagnostic still requires both completed RAM samples.
        XCTAssertFalse(MacTab5USBLinkCheck.verified("running;USB,up,1,262144,100,0"))
        XCTAssertTrue(MacTab5USBLinkCheck.verified("complete;USB,up,1,262144,100,0;USB,down,1,262144,100,0"))
        XCTAssertFalse(MacTab5USBLinkCheck.verified("complete;USB,up,1,262144,100,0"))
    }
    @MainActor func testWaitingAndUnconfirmedLabelsReplaceOldResult() throws {
        _ = NSApplication.shared
        let label = MacBridgeSettingsStyle.label(MacTab5Benchmark.format("complete;USB,up,1,262144,100,0",details:false))
        XCTAssertTrue(label.stringValue.contains("测速完成"))
        label.stringValue = MacTab5Benchmark.format(MacTab5BenchmarkCommand.waiting,details:false)
        XCTAssertEqual(label.stringValue,"等待设备确认本次测速…")
        for text in [MacTab5BenchmarkCommand.unknown,"running;starting"] {
            label.stringValue = MacTab5Benchmark.format(text,details:false)
            XCTAssertFalse(label.stringValue.contains("测速完成"))
            label.frame = NSRect(x:0,y:0,width:550,height:48)
            XCTAssertLessThanOrEqual(label.fittingSize.height,48)
            let bitmap = try XCTUnwrap(label.bitmapImageRepForCachingDisplay(in:label.bounds))
            label.cacheDisplay(in:label.bounds,to:bitmap)
            XCTAssertGreaterThan(bitmap.pixelsWide,0)
            XCTAssertGreaterThan(bitmap.pixelsHigh,0)
        }
        label.stringValue = MacTab5Benchmark.format("complete;USB,up,1,262144,100,0",details:false)
        XCTAssertTrue(label.stringValue.contains("测速完成"))
    }
}

final class MacTab5AlignmentObservationTests: XCTestCase {
    private let pair = MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:Data(repeating:1,count:32),confirmed:true)
    func testLoginItemReportsSystemRegistrationStateWithoutChangingIt() {
        let status = SMAppService.mainApp.status
        XCTAssertEqual(MacLoginItem.enabled,status == .enabled)
        switch status {
        case .enabled: XCTAssertEqual(MacLoginItem.description,"已设为登录后启动")
        case .requiresApproval: XCTAssertTrue(MacLoginItem.description.contains("等待系统批准"))
        case .notFound: XCTAssertTrue(MacLoginItem.description.contains("应用包"))
        default: XCTAssertEqual(MacLoginItem.description,"未启用登录后启动")
        }
    }
    func testOfflineSettingsReadFailsAndExplicitReadAfterReconnectIsAdmitted() {
        let service = MacTab5Service(port:8765,load:{ self.pair },save:{ _ in })
        defer { service.stop() }
        var failures = 0
        service.displaySettings(nil) { result in
            if case .failure(let error) = result {
                XCTAssertEqual(error as? MacTab5Error,.unavailable)
                failures += 1
            }
        }
        XCTAssertEqual(failures,1)
        XCTAssertFalse(service.configurationBusy)
        service.usbState("confirmed",confirmed:true)
        XCTAssertFalse(service.configurationBusy) // no automatic retry was queued
        service.displaySettings(nil) { _ in }
        XCTAssertTrue(service.configurationBusy) // a fresh read can be admitted
    }
    func testExpiredProbeRequiresFreshRequestAndIgnoresOldReceipt() throws {
        let automation = MacTab5UIAutomation(), now: Int64 = 100_000
        let first = try automation.begin(["op":"probe"],owner:pair,now:now)
        XCTAssertNotNil(automation.command(frameEpoch:now,owner:pair,now:now))
        XCTAssertNil(automation.command(frameEpoch:now,owner:pair,now:now+5000))
        XCTAssertNil(automation.snapshot())
        automation.cancel()
        let second = try automation.begin(["op":"probe"],owner:pair,now:now+8000)
        XCTAssertNotEqual(first,second)
        automation.observe("1,\(first),2,720,1280,0",owner:pair,now:now+8100)
        XCTAssertNil(automation.snapshot())
        automation.observe("1,\(second),2,1280,720,1",owner:pair,now:now+8100)
        XCTAssertEqual(automation.snapshot()?.width,1280)
        XCTAssertEqual(automation.snapshot()?.height,720)
        XCTAssertEqual(automation.snapshot()?.rotation,1)
    }
}
