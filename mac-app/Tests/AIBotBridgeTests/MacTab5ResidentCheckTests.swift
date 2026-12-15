import XCTest
@testable import AIBotBridge

final class MacTab5ResidentCheckTests: XCTestCase {
    func testPairedUSBOnly() throws {
        let control=MacTab5UIAutomation()
        var pair=MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:Data(repeating:1,count:32),confirmed:false)
        XCTAssertThrowsError(try control.beginCheck(owner:pair,step:nil,ticket:nil))
        pair.confirmed=true
        for op in ["tap","ota","wifi-test","quota.select.01","quota.select.12","quota.select.-1"] {
            XCTAssertThrowsError(try MacTab5ResidentCheck.Step(op))
        }
        let id=try control.beginCheck(owner:pair,step:nil,ticket:nil)
        let now=Int64(Date().timeIntervalSince1970*1000)
        XCTAssertNil(control.command(frameEpoch:now,owner:nil))
        XCTAssertEqual(control.command(frameEpoch:now,owner:pair)?["op"] as? String,"inspect")
        let ack="1,\(id),2,1280,720,0"
        control.observe(ack,owner:pair)
        XCTAssertNil(control.snapshot())
        control.observe(ack+",1,1,1",owner:nil)
        XCTAssertNil(control.snapshot())
        control.observe(ack+",1,1,1",owner:pair)
        XCTAssertTrue(control.snapshot()?.open == true)
        control.cancelCheck(id)
        let step=try MacTab5ResidentCheck.Step("quota.select.11")
        let next=try control.beginCheck(owner:pair,step:step,ticket:id)
        let fields=try XCTUnwrap(control.command(frameEpoch:now,owner:pair))
        XCTAssertEqual(fields["transport"] as? String,"USB")
        XCTAssertEqual(fields["ticket"] as? String,id)
        XCTAssertEqual(fields["provider"] as? Int,11)
        XCTAssertNil(fields["x"])
        control.observe("1,\(next),2,1280,720,0,1,0,11",owner:pair)
        XCTAssertEqual(control.snapshot()?.provider,11)
        XCTAssertFalse(control.snapshot()?.open ?? true)
    }
}

extension MacTab5ResidentCheckTests {
    func testLocalSocketToSemanticCheck() async throws {
        let device = "001122334455"
        let pair = MacTab5Pairing(deviceId: device, usbPath: "/dev/cu.fixture",
                                  key: Data(repeating: 1, count: 32), confirmed: true)
        let control = MacTab5UIAutomation()
        let server = try MacTab5ResidentIPC { op, target, live in
            try await MacTab5ResidentCheck.run(op, device: target, control: control) {
                live() ? .init(pair: pair, generation: 1, page: 1) : nil
            }
        }
        defer { server.stop() }
        XCTAssertThrowsError(try MacTab5ResidentIPC.call("nav.quota", device, pid: getpid()))
        XCTAssertThrowsError(try MacTab5ResidentIPC.call("inspect", "ffeeddccbbaa", pid: getpid())) {
            XCTAssertEqual($0 as? MacTab5ResidentCheck.Denial, .device_mismatch)
        }
        XCTAssertThrowsError(try MacTab5ResidentIPC.call("tap", device, pid: getpid()))
        XCTAssertNil(control.command(frameEpoch: 1, owner: pair))
        let client = Task.detached {
            try MacTab5ResidentIPC.call("quota.open", device, pid: getpid())["request"] as? String
        }
        var previous = ""
        for op in ["inspect", "control"] {
            var frame: [String:Any]?
            for _ in 0..<250 {
                let epoch = Int64(Date().timeIntervalSince1970 * 1000)
                if let cmd = control.command(frameEpoch: epoch, owner: pair) { frame = cmd; break }
                try await Task.sleep(nanoseconds: 10_000_000)
            }
            let command = try XCTUnwrap(frame)
            let id = try XCTUnwrap(command["requestId"] as? String)
            XCTAssertEqual(command["op"] as? String, op)
            XCTAssertNotEqual(id, previous)
            if op == "control" {
                XCTAssertEqual(command["ticket"] as? String, previous)
                XCTAssertEqual(command["expectedPage"] as? Int, 1)
                XCTAssertEqual(command["target"] as? String, "quota.open")
                control.observe("1,\(previous),2,1280,720,0,1,1,1", owner: pair)
                XCTAssertNil(control.snapshot())
            }
            let opened = op == "control" ? 1 : 0
            control.observe("1,\(id),2,1280,720,0,1,\(opened),1", owner: pair)
            previous = id
        }
        let completed = try await client.value
        XCTAssertEqual(completed, previous)
        XCTAssertNil(control.command(frameEpoch: 1, owner: pair))
    }
}

extension MacTab5ResidentCheckTests {
    func testCompactAckRequiresActualPageAndOwner() throws {
        let ack: [String:Any] = ["currentHostId":"fixture", "usbHostAuthenticated":true,
                                 "galleryDiag":"1,0,0", "uiPage":1]
        func read(_ fields: [String:Any]) throws -> Int {
            try MacTab5ResidentCheck.page(fields, owner:"fixture").get()
        }
        XCTAssertEqual(try read(ack), 1)
        let cases: [(String, Any?, MacTab5ResidentCheck.Denial)] = [
            ("uiPage",nil,.page_missing), ("uiPage",true,.page_missing),
            ("uiPage",2,.wrong_page), ("galleryDiag",nil,.busy),
            ("galleryDiag","1,1,0",.busy), ("currentHostId","other",.host_unverified),
            ("usbHostAuthenticated",false,.host_unverified)
        ]
        for (key,value,expected) in cases {
            var row = ack
            row[key] = value
            XCTAssertThrowsError(try read(row)) { XCTAssertEqual($0 as? MacTab5ResidentCheck.Denial,expected) }
        }
    }
}
