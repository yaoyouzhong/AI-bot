import Foundation
import XCTest
@testable import AIBotBridge

final class DesktopWireTests: XCTestCase {
    private struct Contract: Decodable {
        struct Line: Decodable { let bytes: Int, accepted: Bool }
        struct RPC: Decodable { let mailbox: Int, request: Int, bulk: Int }
        let prefix: String, sample: String
        let statusLines: [Line]
        let rpc: RPC
    }

    func testDesktopWireContract() throws {
        let repo = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        let data = try Data(contentsOf: repo.appendingPathComponent("protocol/fixtures/desktop-wire-v1.json"))
        let spec = try JSONDecoder().decode(Contract.self, from: data)
        XCTAssertEqual(MacTab5Binary.maximumMailbox, spec.rpc.mailbox)
        XCTAssertEqual(MacTab5Binary.maximumRequest, spec.rpc.request)
        XCTAssertEqual(MacTab5Binary.bulk, spec.rpc.bulk)
        var payload = Data(repeating: 0, count: spec.rpc.bulk)
        payload[payload.count - 1] = 0x5a
        let packet = try MacTab5Binary.pack([:], bytes: payload, bulk: true, response: false)
        XCTAssertEqual(try MacTab5Binary.open(packet).1, payload)
        payload.append(0)
        XCTAssertThrowsError(try MacTab5Binary.pack([:], bytes: payload, bulk: true, response: false))
        var snapshot = MacStatusSnapshot(version: 1, time: "00:00:00", epochUtc: 0, utcOffsetSeconds: 0,
            capturedAt: Date(timeIntervalSince1970: 0), codex: ToolState(state: "working", ageSeconds: 0),
            claude: ToolState(state: "idle", ageSeconds: 0), musicPlaying: false, weather: nil,
            stocks: nil, systemMetrics: nil, quotas: nil, music: nil)
        snapshot.followApp = spec.sample
        let base = try XCTUnwrap(SerialBridge.statusFrame(snapshot)).dropLast().count
        XCTAssertGreaterThanOrEqual(spec.statusLines.count, 3)
        for row in spec.statusLines {
            let value = spec.sample + String(repeating: "x", count: max(0, row.bytes - base))
            snapshot.followApp = value
            let result = SerialBridge.statusFrame(snapshot)
            if !row.accepted {
                XCTAssertNil(result)
                continue
            }
            let frame = try XCTUnwrap(result)
            XCTAssertTrue(frame.starts(with: spec.prefix.utf8))
            XCTAssertEqual(frame.last, 10)
            XCTAssertEqual(frame.count, row.bytes + 1)
            let payload = Data(frame.dropFirst(spec.prefix.utf8.count).dropLast())
            let root = try XCTUnwrap(JSONSerialization.jsonObject(with: payload) as? [String: Any])
            let status = try XCTUnwrap(root["data"] as? [String: Any])
            XCTAssertEqual(status["followApp"] as? String, value)
        }
    }
}
