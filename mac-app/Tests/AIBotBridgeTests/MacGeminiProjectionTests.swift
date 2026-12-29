import AppKit
import XCTest
@testable import AIBotBridge

final class MacGeminiProjectionTests: XCTestCase {
    private func sample(_ gemini: ToolState, codex: ToolState = .init(state:"idle",ageSeconds:1),
                        claude: ToolState = .init(state:"idle",ageSeconds:2)) -> MacStatusSnapshot {
        MacStatusSnapshot(version:1,time:"00:00:00",epochUtc:1700000001,utcOffsetSeconds:0,
            capturedAt:Date(timeIntervalSince1970:1700000001),codex:codex,claude:claude,musicPlaying:nil,
            weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil,
            displayPolicy:MacDisplayPolicy(selectedMode:"pet",cycleEnabled:false,intervalSeconds:15,pages:["weather"]),
            gemini:gemini)
    }

    func testActualStatusFramesAndThreeClientOverview() throws {
        let snapshot = sample(.init(state:"working",ageSeconds:0,completionActive:true,completionSequence:2,
                                    completionAt:1700000000,running:3),
                              codex:.init(state:"working",ageSeconds:3,needsInput:true),
                              claude:.init(state:"working",ageSeconds:2))
        let lists: [String: Any] = ["codexTasks":["tasks":[["state":"waiting"],["state":"working"]]],
                                   "claudeTasks":["tasks":[["state":"working"],["state":"working"]]]]
        let frame = try MacTab5Protocol.snapshot(snapshot,device:"fixture",session:"test",sequence:1,command:nil,additions:lists)
        let root = try MacTab5Protocol.object(frame)
        XCTAssertEqual(root["version"] as? Int,1)
        let body = try XCTUnwrap(root["data"] as? [String:Any])
        func summary(_ body:[String:Any]) -> [String] {
            // R7 consumes each client's list separately, then ranks without mutating tasks.
            var result = [(String,Int,Int)]()
            for id in ["codex","claude","gemini"] {
                let tool = body[id] as? [String:Any] ?? [:]
                let tasks = (body[id+"Tasks"] as? [String:[[String:Any]]])?["tasks"] ?? []
                let waiting = tasks.contains { ["waiting","blocked"].contains($0["state"] as? String ?? "") }
                let running = max(tool["running"] as? Int ?? 0,tasks.filter { $0["state"] as? String == "working" }.count)
                let rank = waiting || tool["needsInput"] as? Bool == true ? 0 : running > 0 ? 1 :
                    tool["completionActive"] as? Bool == true ? 2 : tool["state"] as? String == "idle" ? 3 : 4
                result.append((id,rank,running))
            }
            return result.sorted { $0.1 < $1.1 }.map { "\($0.0)/\($0.1)/\($0.2)" }
        }
        XCTAssertEqual(summary(body),["codex/0/1","claude/1/2","gemini/1/3"])
        var ended = body
        ended["gemini"] = ["state":"idle","completionActive":true]
        XCTAssertEqual(summary(ended),["codex/0/1","claude/1/2","gemini/2/0"])
        let serial = try XCTUnwrap(SerialBridge.statusFrame(snapshot))
        let small = try MacTab5Protocol.object(Data(serial.dropFirst(7).dropLast()))
        let esp = try XCTUnwrap(small["data"] as? [String:Any])
        let orbit = try XCTUnwrap(esp["gemini"] as? [String:Any])
        XCTAssertEqual(Set(orbit.keys),["state","completionActive"])
        XCTAssertEqual(orbit["state"] as? String,"working")
        XCTAssertEqual(orbit["completionActive"] as? Bool,true)
        XCTAssertNil(esp["geminiReplyVersion"])
        XCTAssertNil(esp["quotaForecast"])
        XCTAssertNil(esp["codexTasks"])
        XCTAssertFalse(MacMirrorView.orbitVisible(snapshot))
        let policy = MacDisplayPolicy(selectedMode:"auto",cycleEnabled:true,intervalSeconds:15,pages:["weather"])
        XCTAssertEqual(policy.resolve(snapshot),"codex")
        XCTAssertEqual(policy.resolve(sample(.init(state:"idle",ageSeconds:0,completionActive:true,completionAt:1700000000))),"pet")
        XCTAssertEqual(policy.resolve(sample(.init(state:"offline",ageSeconds:nil))),"weather")
        XCTAssertEqual(policy.pages,["weather"])
    }

    func testNotificationDedupDisabledAndQuiet() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:dir) }
        let service = MacNotifications(directory:dir)
        try service.file.write(.init(completion:false))
        func observe(_ sequence:Int64) {
            service.observe(sample(.init(state:"idle",ageSeconds:0,completionActive:true,
                completionSequence:sequence,completionAt:1700000000)),deviceOnline:true,healthKeys:[])
        }
        observe(1)
        XCTAssertTrue(service.history.isEmpty)
        observe(2)
        observe(2)
        XCTAssertEqual(service.history.count,1)
        XCTAssertTrue(service.history[0][1].contains("Gemini"))
        let minute = Calendar.current.component(.minute,from:Date()) + 60*Calendar.current.component(.hour,from:Date())
        try service.file.write(.init(sound:false,quiet:true,quietStart:(minute+1430)%1440,quietEnd:(minute+10)%1440))
        observe(3)
        XCTAssertEqual(service.history.count,2)
        XCTAssertNotEqual(service.history[0][2],service.history[1][2])
    }

    @MainActor func testNativeOrbitFramesAndDisconnect() throws {
        let view = MacMirrorView(frame:NSRect(x:0,y:0,width:240,height:240))
        let states = [ToolState(state:"idle",ageSeconds:0),ToolState(state:"working",ageSeconds:0,running:2),
                      ToolState(state:"idle",ageSeconds:0,completionActive:true,completionAt:1700000000),
                      ToolState(state:"offline",ageSeconds:nil)]
        let output = ProcessInfo.processInfo.environment["AIBOT_ORBIT_PREVIEWS"]
        XCTAssertEqual(Set([0,200,240,360,480,720].flatMap { ms in
            states.prefix(3).map { MacMirrorView.orbitFrame($0,ms:ms) }
        }), Set(0...5))
        for language in ["en","zh"] {
            var frames = Set<Data>()
            for (i,state) in states.enumerated() {
                let value = sample(state)
                XCTAssertEqual(MacMirrorView.orbitVisible(value),i != 3)
                view.capture = { value }
                view.deviceLanguage = { language }
                view.needsDisplay = true
                let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in:view.bounds))
                view.cacheDisplay(in:view.bounds,to:bitmap)
                let png = try XCTUnwrap(bitmap.representation(using:.png,properties:[:]))
                if i < 3 {
                    // Find both edges of the head on the central scanline.
                    // Wrong DPI crops an adjacent frame or leaves the strip blank.
                    let line = (0..<bitmap.pixelsWide).filter { x in
                        guard let pixel = bitmap.colorAt(x:x,y:bitmap.pixelsHigh / 2)?.usingColorSpace(.deviceRGB) else { return false }
                        return pixel.blueComponent > 0.12
                    }
                    let scale = Double(bitmap.pixelsWide) / 240
                    XCTAssertEqual(Double(try XCTUnwrap(line.first)) / scale, 73, accuracy: 6)
                    XCTAssertEqual(Double(try XCTUnwrap(line.last)) / scale, 166, accuracy: 6)
                }
                XCTAssertTrue(frames.insert(png).inserted)
                if let output { try png.write(to:URL(fileURLWithPath:output).appendingPathComponent("orbit-\(language)-\(i).png")) }
            }
        }
    }
}
