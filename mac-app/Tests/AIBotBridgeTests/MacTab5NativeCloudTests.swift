import Foundation
import XCTest
@testable import AIBotBridge

final class MacTab5NativeCloudTests: XCTestCase {
    private let fixture = "Cq8BCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBlCkFyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMooBDOepuumXsuS7u+WKoeoBAhIAgAKAhcjYBg=="
    private let now = Date(timeIntervalSince1970: 1796342400)
    func testRuntimeMetadataAndUnknownIdle() throws {
        let rows = try MacTab5NativeCloud.parseThreads(Data(base64Encoded: fixture)!, now: now)
        XCTAssertEqual(rows.count, 2)
        XCTAssertEqual(rows[0].title, "云端测试\n执行")
        XCTAssertEqual(rows.map(\.state), ["pending", "unknown"])
        XCTAssertFalse(String(describing: rows).contains("private preview"))
        XCTAssertThrowsError(try MacTab5NativeCloud.parseThreads(Data(base64Encoded: "CtgBCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBlCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBl")!, now: now))
        XCTAssertThrowsError(try MacTab5NativeCloud.parseThreads(Data(base64Encoded: "Cj8KPXIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDAzigEDYmFk6gECIgCAAoCFyNgG6gECEgA=")!, now: now))
        XCTAssertThrowsError(try MacTab5NativeCloud.parseThreads(Data(Data(base64Encoded: fixture)!.dropLast()), now: now))
        XCTAssertThrowsError(try MacTab5NativeCloud.Proto.read(Data([128,128,128,128,128,128,128,128,128,2])))
    }
    func testOnlyStoredTurnMetadataProvesCompletion() throws {
        let turns = ["CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAE=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAI=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAM=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAQ="]
        let states = ["completed", "unknown", "error", "unknown"]
        for (turn, state) in zip(turns, states) {
            XCTAssertEqual(try MacTab5NativeCloud.parseTurn(Data(base64Encoded: turn)!), state)
        }
    }
    func testHTTP2UnaryRequiresSuccessfulTrailers() throws {
        let payload = Data(base64Encoded: fixture)!
        func response(status: String = "HTTP/2 200 ", code: String = "grpc-status: 0\r\n", compressed: UInt8 = 0, type: String = "application/grpc") -> Data {
            var bytes = Data((status + "\r\ncontent-type: " + type + "\r\n\r\n").utf8)
            bytes.append(compressed); var length = UInt32(payload.count).bigEndian
            withUnsafeBytes(of: &length) { bytes.append(contentsOf: $0) }
            bytes.append(payload); bytes.append(Data(code.utf8)); return bytes
        }
        XCTAssertEqual(try MacTab5NativeCloud.unframeHTTP(response()), payload)
        for bytes in [response(status: "HTTP/1.1 200 OK"), response(status: "HTTP/2 302"),
                      response(status: "HTTP/2 401"), response(code: ""), response(code: "grpc-status: 7\r\n"),
                      response(code: "grpc-status: 0\r\ngrpc-status: 0\r\n"), response(compressed: 1),
                      response(type: ""), response(type: ";"), response(type: " ; ")] {
            XCTAssertThrowsError(try MacTab5NativeCloud.unframeHTTP(bytes))
        }
        for code in ["7", "16"] {
            let headerOnly = Data(("HTTP/2 200\r\ngrpc-status: " + code + "\r\n\r\n").utf8)
            let trailerOnly = Data(("HTTP/2 200\r\ncontent-type: application/grpc\r\n\r\ngrpc-status: " + code + "\r\n").utf8)
            for bytes in [headerOnly, trailerOnly, response(code: "grpc-status: " + code + "\r\n")] {
                XCTAssertThrowsError(try MacTab5NativeCloud.unframeHTTP(bytes)) { error in
                    guard case MacNativeCloudFailure.authentication = error else { return XCTFail("Expected authentication cache purge") }
                }
            }
        }
        XCTAssertThrowsError(try MacTab5NativeCloud.unframeHTTP(Data(response().dropLast(30))))
    }
    func testAuthenticationReaderCannotBeUsedAsLocalHistoryOrControl() {
        var launches = 0
        let history = MacTab5CodexRPC(executable: { launches += 1; return nil })
        for method in ["account/read", "getAuthStatus", "turn/start"] {
            XCTAssertThrowsError(try history.call(method, [:]))
        }
        let auth = MacTab5CodexRPC(executable: { launches += 1; return nil }, cloudAuthentication: true)
        for method in ["thread/list", "thread/read", "turn/start", "turn/interrupt"] {
            XCTAssertThrowsError(try auth.call(method, [:]))
        }
        XCTAssertNil(auth.queueReceipt(task: UUID().uuidString, expected: UUID().uuidString))
        XCTAssertEqual(launches, 0)
        XCTAssertFalse(auth.canMutate)
    }
    func testLiveInstalledCloudCollector() throws {
        let environment = ProcessInfo.processInfo.environment
        guard environment["AIBOT_CLOUD_LIVE_ACCEPTANCE"] == "1" else {
            throw XCTSkip("Real-account acceptance is explicit and never enabled by CI.")
        }
        let expected = try XCTUnwrap(environment["AIBOT_CLOUD_LIVE_EXPECTED_TITLE"])
        XCTAssertNotNil(MacTab5CodexRPC.locate())
        let monitor = MacTab5CloudActivity(executable: MacTab5CodexRPC.locate)
        let deadline = Date().addingTimeInterval(18)
        var summary: MacTab5CloudSummary?
        repeat {
            summary = monitor.snapshot(enabled: true)
            if summary == nil { Thread.sleep(forTimeInterval: 0.05) }
        } while summary == nil && Date() < deadline
        let value = try XCTUnwrap(summary, "Installed bridge collector did not produce a real cloud summary.")
        let titleMatches = value.title == expected
        let stateMatches = value.state == "pending"
        let fieldsMatch = Set(value.wire.keys) == Set(["title", "environment", "state", "updatedAt"])
        XCTAssertTrue(titleMatches, "Real cloud title must match the requested target.")
        XCTAssertTrue(stateMatches, "Expected cloud activity must be pending.")
        XCTAssertTrue(fieldsMatch, "Only display metadata may enter the wire.")
        let cleared = monitor.snapshot(enabled: false) == nil
        XCTAssertTrue(cleared, "Disabling activity must clear the summary.")
        guard titleMatches, stateMatches, fieldsMatch, cleared else { return }
        print("AIBOT_CLOUD_LIVE expectedTitleMatched=true expectedStateMatched=true wireFields=4 disabledClears=true")
    }
}
