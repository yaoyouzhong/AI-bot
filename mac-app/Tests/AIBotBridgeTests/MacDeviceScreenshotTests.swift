import AppKit
import XCTest
@testable import AIBotBridge

final class MacDeviceScreenshotTests: XCTestCase {
    private let context = MacTab5ScreenPreview.Context(device:"fixture",host:"a",transports:["USB"])

    func testTemporaryAndExistingPreview() async throws {
        for existing in [false, true] {
            let preview = MacTab5ScreenPreview()
            let token = existing ? preview.start(context) : ""
            if existing { preview.renew(token, context:context) }
            let data = MacTab5ScreenPreviewValidation.constant(640*360)
            var calls = 0
            let frame = try await preview.captureNext(context: {
                calls += 1
                if calls == 3, let command = preview.command {
                    let root: [String:Any] = ["streamId":command["streamId"]!, "requestId":command["requestId"]!,
                        "op":"frame","width":640,"height":360,"size":data.count,"encoding":"rgb565-rle1",
                        "sha256":MacTab5Protocol.sha256(data),"offset":0]
                    XCTAssertEqual(preview.receive(root,bytes:data,context:self.context,device:"fixture",transport:"USB").status,200)
                }
                return self.context
            }, live:{true},timeout:2)
            XCTAssertEqual(frame.width,640)
            if existing {
                preview.renew(token,context:context)
                XCTAssertNotNil(preview.snapshot(token).0)
                do {
                    _ = try await preview.captureNext(context:{ self.context }, live:{ true },timeout:0.15)
                    XCTFail("Reused an old frame")
                } catch MacTab5Error.timeout {}
                XCTAssertNotNil(preview.snapshot(token).0)
            } else { XCTAssertNil(preview.command) }
            let png = try await MacDeviceScreenshot.encode(frame)
            try verifyExport(png, "tab5", "device-preview", 640, 360)
        }
    }

    func testOfflineSwitchDisconnectAndTimeout() async {
        for fault in ["offline","switch","disconnect","timeout"] {
            let preview = MacTab5ScreenPreview()
            var calls = 0
            do {
                _ = try await preview.captureNext(context: {
                    calls += 1
                    var c = self.context
                    c.available = fault != "offline"
                    if calls > 2 && fault == "switch" { return .init(device:c.device,host:"b",transports:c.transports) }
                    return c
                },live:{fault != "disconnect" || calls < 2},timeout:0.3)
                XCTFail(fault)
            } catch MacTab5Error.timeout { XCTAssertEqual(fault,"timeout") }
            catch { XCTAssertNotEqual(fault,"timeout") }
            XCTAssertNil(preview.command)
        }
    }

    private func verifyExport(_ png:Data,_ kind:String,_ source:String,_ width:Int,_ height:Int) throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString+".png")
        defer { try? FileManager.default.removeItem(at:file) }
        let args = [kind,file.path]
        let info = try MacTab5Protocol.object(MacDeviceScreenshot.export(args) { _ in png })
        XCTAssertEqual(info["source"] as? String,source)
        XCTAssertEqual(info["width"] as? Int,width)
        XCTAssertEqual(info["height"] as? Int,height)
        XCTAssertEqual(info["bytes"] as? Int,png.count)
        XCTAssertThrowsError(try MacDeviceScreenshot.export(args) { _ in XCTFail(); return Data() })
        XCTAssertEqual(try Data(contentsOf:file),png)
    }

    @MainActor func testMirrorAndLocalIPC() async throws {
        _ = NSApplication.shared
        var snapshot = MacStatusSnapshot(version:1,time:"00:00:00",epochUtc:1796774400,utcOffsetSeconds:0,capturedAt:Date(),
            codex:.init(state:"idle",ageSeconds:nil),claude:.init(state:"idle",ageSeconds:nil),
            musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil)
        snapshot.displayPolicy = .init(selectedMode:"codex",cycleEnabled:false,intervalSeconds:15,pages:["codex"])
        let png = try MacDeviceScreenshot.mirror(snapshot,resources:[],language:"en")
        XCTAssertGreaterThan(png.count,1000)
        let server = try MacTab5ResidentIPC(capture:{ kind,live in
            guard kind == "esp8266",live() else { throw MacTab5Error.unavailable }
            return png
        }) { _,_,_ in throw MacTab5Error.unavailable }
        defer { server.stop() }
        let received = try await Task.detached { try MacTab5ResidentIPC.screenshot("esp8266",pid:getpid()) }.value
        XCTAssertEqual(png,received)
        try verifyExport(received,"esp8266","desktop-mirror",240,240)
    }
}
