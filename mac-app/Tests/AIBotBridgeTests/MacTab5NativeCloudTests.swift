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

    func testRecentAssistantProgressIsBoundedAndReadOnly() throws {
        let thread = "00000000-0000-4000-8000-000000000001"
        let mixed = Data(base64Encoded: "Cu8CCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKNwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEg8KDTILdXNlciBzZWNyZXQKPAokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhQyEgoQcmVhc29uaW5nIHNlY3JldAo6CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESEjoQCg5jb21tYW5kIHNlY3JldAo8CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESFKIBERoPMg1mdXR1cmUgc2VjcmV0CjsKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRITGhESA29sZDIKb2xkZXIKbGluZQ==")!
        let first = Data(base64Encoded: "CrICCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKNwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEg8KDTILdXNlciBzZWNyZXQKPAokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhQyEgoQcmVhc29uaW5nIHNlY3JldAo6CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESEjoQCg5jb21tYW5kIHNlY3JldAo8CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESFKIBERoPMg1mdXR1cmUgc2VjcmV0EgRuZXh0")!, second = Data(base64Encoded: "CscBCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKOwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhMaERIDb2xkMgpvbGRlcgpsaW5lCkcKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIfGh0SBXRoaXJkMhRtdXN0IG5vdCBiZSBzZWxlY3RlZBIKc3RpbGwtbW9yZQ==")!
        var calls = 0
        let text = try MacTab5NativeCloud.readProgress(thread) { request in
            calls += 1
            let fields = try MacTab5NativeCloud.Proto.read(request)
            XCTAssertEqual(try MacTab5NativeCloud.Proto.text(fields, 1), thread)
            XCTAssertEqual(try MacTab5NativeCloud.Proto.number(fields, 4), 8)
            XCTAssertEqual(try MacTab5NativeCloud.Proto.number(fields, 5), 2)
            XCTAssertTrue(fields.allSatisfy { $0.tag != 2 && $0.tag != 6 })
            return mixed
        }
        XCTAssertEqual(calls, 1)
        XCTAssertEqual(text, "older\nline\n\nnewer\nline")
        XCTAssertFalse(text?.contains("secret") ?? true)

        XCTAssertEqual(try MacTab5NativeCloud.readProgress(thread) { _ in
            Data(base64Encoded: "CksKBRIDCgH/CgUSAzIB/woGEgSiAQH/CggKAf8SAzoB/wopEicaJRIMd2l0aG91dC10dXJuMhVyZWFkYWJsZSB3aXRob3V0IHR1cm4=")!
        }, "readable without turn")
        XCTAssertEqual(try MacTab5NativeCloud.readProgress(thread) { _ in
            Data(base64Encoded: "CikKJwoAEiMaIRIKZW1wdHktdHVybjITZW1wdHkgdHVybiBhY2NlcHRlZA==")!
        }, "empty turn accepted")
        XCTAssertEqual(try MacTab5NativeCloud.readProgress(thread) { _ in
            Data(base64Encoded: "Co8BChESDxoNEgRzYW1lMgVuZXdlcgo3CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESDxoNEgRzYW1lMgVvbGRlcgpBCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESGRoXEgVvdGhlcjIOb2xkZXIgZGlzdGluY3Q=")!
        }, "older distinct\n\nnewer")
        for malformed in ["CikKJwoKbm90LWEtdXVpZBIZGhcSCGJhZC10dXJuMgttdXN0IHJlamVjdA=="] {
            XCTAssertThrowsError(try MacTab5NativeCloud.parseProgressPage(Data(base64Encoded: malformed)!))
        }
        // Newer envelopes must not poison the remaining independent history rows.
        XCTAssertEqual(try MacTab5NativeCloud.readProgress(thread) { _ in
            Data(base64Encoded: "CrcBCg8SDToB/6IBB2lnbm9yZWQKJxIlGhoSBW1peGVkIgIIATINZG8gbm90IGV4cG9zZaIBBmZ1dHVyZQonEiUaGxIGbWl4ZWQyIgIIATINZG8gbm90IGV4cG9zZToGb3BhcXVlCiISIKIBHRobEgZoaWRkZW4iAggBMg1kbyBub3QgZXhwb3NlCgQSAhgBCigSJhokEgpjb21tZW50YXJ5IgIIATISdmlzaWJsZSBjb21tZW50YXJ5")!
        }, "visible commentary")
        XCTAssertNil(try MacTab5NativeCloud.readProgress(thread) { _ in
            Data(base64Encoded: "Co0BCg8SDToB/6IBB2lnbm9yZWQKJxIlGhoSBW1peGVkIgIIATINZG8gbm90IGV4cG9zZaIBBmZ1dHVyZQonEiUaGxIGbWl4ZWQyIgIIATINZG8gbm90IGV4cG9zZToGb3BhcXVlCiISIKIBHRobEgZoaWRkZW4iAggBMg1kbyBub3QgZXhwb3NlCgQSAhgB")!
        })
        XCTAssertTrue(try MacTab5NativeCloud.parseProgressPage(Data(base64Encoded: "Ch0KGxIZGhQSBWtub3duMgttdXN0IHJlamVjdKIBAA==")!).messages.isEmpty)
        XCTAssertTrue(try MacTab5NativeCloud.parseProgressPage(Data(base64Encoded: "CgkKBxIFOgCiAQA=")!).messages.isEmpty)
        XCTAssertTrue(try MacTab5NativeCloud.parseProgressPage(Data(base64Encoded: "CkwKSgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEiIaDhIDYmFkMgd2aXNpYmxlOhAKDmNvbW1hbmQgc2VjcmV0")!).messages.isEmpty)
        XCTAssertThrowsError(try MacTab5NativeCloud.parseProgressPage(
            Data(repeating: 0, count: MacTab5NativeCloud.maximumBytes + 1)))

        calls = 0
        let paged = try MacTab5NativeCloud.readProgress(thread) { request in
            let fields = try MacTab5NativeCloud.Proto.read(request)
            XCTAssertEqual(try MacTab5NativeCloud.Proto.text(fields, 3, optional: true), calls == 0 ? "" : "next")
            defer { calls += 1 }
            return calls == 0 ? first : second
        }
        XCTAssertEqual(calls, 2)
        XCTAssertEqual(paged, "older\nline\n\nnewer\nline")
        calls = 0
        XCTAssertNil(try MacTab5NativeCloud.readProgress(thread) { _ in
            calls += 1
            return Data(base64Encoded: "CgASBG5leHQ=")!
        })
        XCTAssertEqual(calls, 2)
        XCTAssertEqual(try MacTab5NativeCloud.Proto.string(3, String(repeating: "x", count: 200)),
                       Data([26,200,1]) + Data(repeating: 120, count: 200))
        XCTAssertNil(try MacTab5NativeCloud.readProgress(thread) { _ in Data(base64Encoded: "CgA=")! })
        calls = 0
        XCTAssertNil(try MacTab5NativeCloud.readProgress(thread) { _ in
            calls += 1
            if calls == 1 { return first }
            throw MacNativeCloudFailure.transport
        })
        XCTAssertEqual(calls, 2)
        XCTAssertThrowsError(try MacTab5NativeCloud.readProgress(thread) { _ in throw MacNativeCloudFailure.authentication }) { error in
            guard case MacNativeCloudFailure.authentication = error else { return XCTFail("Expected account purge") }
        }
        for malformed in ["CjEKLwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgcaBRIDYmFk", "CjQKMgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgoaCBIDYmFkMgH/", "CjsKOQokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhEaDxIDYmFkMgNvbmUyA3R3bw==", "CowDCioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoACioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoACioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoA"] {
            XCTAssertThrowsError(try MacTab5NativeCloud.parseProgressPage(Data(base64Encoded: malformed)!))
        }
        XCTAssertThrowsError(try MacTab5NativeCloud.parseProgressPage(Data([10,0,18,129,8]) + Data(repeating: 0, count: 1025)))
        XCTAssertEqual(MacTab5NativeCloud.cleanProgress("\u{1}first\r\nsecond\rthird\tline"), "first\nsecond\nthird\tline")
        XCTAssertNil(MacTab5NativeCloud.cleanProgress("\u{0} \r\n"))
        let bounded = try XCTUnwrap(MacTab5NativeCloud.cleanProgress(String(repeating: "\u{4e91}", count: 1500)))
        XCTAssertLessThanOrEqual(bounded.utf8.count, 4096)
        XCTAssertTrue(bounded.hasSuffix("\u{2026}"))
        XCTAssertFalse(bounded.contains("\u{fffd}"))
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
        var expectedFields = Set(["title", "environment", "state", "updatedAt"])
        if value.progress != nil { expectedFields.insert("progress") }
        let fieldsMatch = Set(value.wire.keys) == expectedFields
        XCTAssertTrue(titleMatches, "Real cloud title must match the requested target.")
        XCTAssertTrue(stateMatches, "Expected cloud activity must be pending.")
        XCTAssertTrue(fieldsMatch, "Only display metadata may enter the wire.")
        let cleared = monitor.snapshot(enabled: false) == nil
        XCTAssertTrue(cleared, "Disabling activity must clear the summary.")
        guard titleMatches, stateMatches, fieldsMatch, cleared else { return }
        print("AIBOT_CLOUD_LIVE expectedTitleMatched=true expectedStateMatched=true wireFields=\(value.wire.count) disabledClears=true")
    }
}
