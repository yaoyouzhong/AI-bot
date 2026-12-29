import XCTest
@testable import AIBotBridge

// Anonymous same-process fixture. There is no named service or discoverable socket.
final class LocalGeminiPeer: NSObject, NSXPCListenerDelegate {
    private let listener = NSXPCListener.anonymous()
    private let handler: MacGeminiSidecarRPC
    let connection: NSXPCConnection

    init(_ handler: MacGeminiSidecarRPC) {
        self.handler = handler
        connection = NSXPCConnection(listenerEndpoint: listener.endpoint)
        super.init()
        listener.delegate = self
        listener.resume()
        connection.remoteObjectInterface = NSXPCInterface(with: MacGeminiSidecarRPC.self)
        connection.resume()
    }
    func listener(_ listener: NSXPCListener, shouldAcceptNewConnection candidate: NSXPCConnection) -> Bool {
        guard candidate.processIdentifier == getpid(), candidate.effectiveUserIdentifier == geteuid() else { return false }
        candidate.exportedInterface = NSXPCInterface(with: MacGeminiSidecarRPC.self)
        candidate.exportedObject = handler
        candidate.resume()
        return true
    }
    func stop() { connection.invalidate(); listener.invalidate() }
}

final class MacGeminiSidecarTests: XCTestCase {
    private let id = UUID().uuidString.lowercased()

    func testManifestPointsAtSameBinaryWithoutPermissions() throws {
        let bytes = try JSONEncoder().encode(MacGeminiSidecar.Manifest())
        let value = try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        XCTAssertEqual(Set(value.keys), ["display_name", "command", "args", "restart_policy"])
        XCTAssertEqual(value["command"] as? String, "/Applications/AIBotBridge.app/Contents/MacOS/AIBotBridge")
        XCTAssertEqual(value["args"] as? [String], ["--gemini-sidecar"])
        XCTAssertEqual(value["restart_policy"] as? String, "always")
    }

    func testSingleUseTicketExpiryWrongTargetAndRevocation() throws {
        var now = 0.0, active = true, calls = 0
        let helper = MacGeminiSidecar(managed: { active }, clock: { now }) { args in
            calls += 1
            return .finished(exit: 0, acceptedConversation: UUID(uuidString: args[4]))
        }
        func reserve(_ target: String) -> String {
            var token = ""
            helper.prepare(target) { token = $0 }
            return token
        }
        func deliver(_ token: String, _ target: String, _ message: String = "fixture") -> Int {
            var response = -1
            helper.deliver(token, conversation: target, message: message) { _, _, status in response = status }
            return response
        }
        for invalid in ["", "new-conversation", "00000000-0000-0000-0000-000000000000"] {
            XCTAssertEqual(reserve(invalid), "")
        }
        let switched = reserve(id)
        XCTAssertEqual(deliver(switched, UUID().uuidString), 0)
        XCTAssertEqual(deliver(switched, id), 0)
        let expired = reserve(id)
        now += 2.5
        XCTAssertEqual(deliver(expired, id), 0)
        let revoked = reserve(id)
        active = false
        XCTAssertEqual(deliver(revoked, id), 0)
        XCTAssertEqual(reserve(id), "")
        active = true
        let ticket = reserve(id)
        XCTAssertEqual(deliver(ticket, id), 1)
        XCTAssertEqual(deliver(ticket, id), 0)
        for invalid in ["", " ", "a\u{0}b", String(repeating:"中",count:667)] {
            XCTAssertEqual(deliver(reserve(id), id, invalid), 0)
        }
        XCTAssertEqual(calls, 1)
    }

    func testNativeXPCRequiresExactAcceptedConversation() {
        let target = id
        let sample = "--new-conversation\t中文\n' $(fixture) " + String(repeating: "x", count: 20)
        let text = sample + String(repeating:"a", count: 2000 - sample.utf8.count)
        let outcomes: [(MacGeminiSidecar.Outcome, MacGeminiReply.Receipt)] = [
            (.notStarted, .failed), (.uncertain, .unknown),
            (.finished(exit: 1, acceptedConversation: UUID(uuidString: id)), .unknown),
            (.finished(exit: 0, acceptedConversation: nil), .unknown),
            (.finished(exit: 0, acceptedConversation: UUID()), .unknown),
            (.finished(exit: 0, acceptedConversation: UUID(uuidString: id)), .sent)
        ]
        for (outcome, expected) in outcomes {
            let peer = LocalGeminiPeer(MacGeminiSidecar(managed: { true }) { args in
                XCTAssertEqual(args, ["agentapi", "send-message", "--as-user", "--", target, text])
                return outcome
            })
            defer { peer.stop() }
            let submit = MacGeminiSidecar.submitter(connection: peer.connection)
            XCTAssertEqual(submit(id, text, { true }), expected)
        }
    }

    func testOfflineAndRevocationAfterProbeNeverSubmit() {
        for managed in [false, true] {
            let peer = LocalGeminiPeer(MacGeminiSidecar(managed: { managed }) { _ in
                XCTFail("No handoff permitted")
                return .uncertain
            })
            defer { peer.stop() }
            let submit = MacGeminiSidecar.submitter(connection: peer.connection)
            var probes = 0
            let outcome = submit(id, "sample") { probes += 1; return probes == 1 }
            XCTAssertEqual(outcome, managed ? .failed : .offline)
            XCTAssertEqual(probes, managed ? 2 : 1)
        }
    }

    func testNativeXPCTimeoutIsUncertainAndNeverRetried() {
        let once = expectation(description: "one handoff")
        once.assertForOverFulfill = true
        let peer = LocalGeminiPeer(MacGeminiSidecar(managed: { true }) { args in
            once.fulfill()
            Thread.sleep(forTimeInterval:0.15)
            return .finished(exit:0,acceptedConversation:UUID(uuidString:args[4]))
        })
        defer { peer.stop() }
        let submit = MacGeminiSidecar.submitter(connection:peer.connection, timeout:0.05)
        XCTAssertEqual(submit(id,"sample",{true}), .unknown)
        wait(for:[once],timeout:1)
        Thread.sleep(forTimeInterval:0.2)
    }
}

extension MacGeminiSidecarTests {
    private func selected() throws -> (GeminiFixture, String, MacGeminiDesktop.Selection) {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        addTeardownBlock { try FileManager.default.removeItem(at: dir) }
        let fixture = try GeminiFixture(dir)
        let id = try fixture.add()
        let choice = try XCTUnwrap(fixture.desktop.entries(names:true)?.first?.choice)
        return (fixture,id,try XCTUnwrap(fixture.desktop.load(choice,current:{true})))
    }

    func testCommittedInputFollowedByPartialAssistantRecord() throws {
        let (f,id,selection) = try selected()
        try f.append(id, 2, "first")
        try f.append(id, 3, "in progress", user:false, complete:false)
        XCTAssertTrue(f.desktop.confirmed(selection,text:"first",current:{true}))
        XCTAssertFalse(f.desktop.confirmed(selection,text:"Hello",current:{true}))
    }

    func testRewrittenPrefixAndReusedStepCannotConfirm() throws {
        let (f,id,selection) = try selected()
        let handle = try FileHandle(forWritingTo:f.log(id))
        try handle.truncate(atOffset:0)
        try handle.close()
        try f.append(id, 1, "Other")
        try f.append(id, 2, "match")
        XCTAssertFalse(f.desktop.confirmed(selection,text:"match",current:{true}))
        let (g,other,fresh) = try selected()
        try g.append(other, 1, "wrong first")
        try g.append(other, 2, "match")
        XCTAssertFalse(g.desktop.confirmed(fresh,text:"match",current:{true}))
    }

    func testStateChangedDuringProbeNeverReachesRunner() throws {
        let (f,id,selection) = try selected()
        let peer = LocalGeminiPeer(MacGeminiSidecar(managed: {
            try? f.sql("UPDATE conversation_summaries SET not_fully_idle=1")
            return true
        }) { _ in XCTFail("Changed conversation reached the client"); return .uncertain })
        defer { peer.stop() }
        let channel = MacGeminiReply(desktop:f.desktop,target:selection,
                                     submit:MacGeminiSidecar.submitter(connection:peer.connection))
        XCTAssertEqual(id, selection.entry.choice.id)
        XCTAssertEqual(channel.reserve("one",current:{true}),"pending")
        let end = Date().addingTimeInterval(3)
        while channel.reserve(nil,current:{true}) == "pending" && Date() < end { Thread.sleep(forTimeInterval:0.01) }
        XCTAssertEqual(channel.reserve("two",current:{true}),"failed")
    }
}
