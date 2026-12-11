import AppKit
import Darwin
import XCTest
@testable import AIBotBridge

final class MacAntigravityAcpTests: XCTestCase {
    private let initialize = #"{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server","title":"Antigravity ACP Server"},"agentCapabilities":{"loadSession":true}}}"#
    private let session = #"{"jsonrpc":"2.0","id":1,"result":{"sessionId":"fixture-only","contents":"private fixture"}}"#
    private func simulate(_ lines: [String]) -> (MacAntigravitySessionState, [[String: Any]]) {
        var pending = Data((lines.joined(separator: "\n") + "\n").utf8)
        let frames = MacAntigravityAcp.Frames {
            let chunk = pending.prefix(47); pending = Data(pending.dropFirst(chunk.count)); return Data(chunk)
        }
        var requests = [[String: Any]]()
        let state = MacAntigravityAcp.connect(frames: frames, write: { data in
            requests.append(try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any]))
        }, directory: "/tmp/Synthetic Workspace")
        return (state, requests)
    }

    func testOnlySetupIsSentAndIdentifierDiscarded() throws {
        let (state, requests) = simulate([initialize,session])
        XCTAssertEqual(state, .connected)
        XCTAssertEqual(requests.compactMap { $0["method"] as? String }, ["initialize","session/new"])
        let p = try XCTUnwrap(requests[0]["params"] as? [String: Any])
        XCTAssertTrue(try XCTUnwrap(p["clientCapabilities"] as? [String: Any]).isEmpty)
        let q = try XCTUnwrap(requests[1]["params"] as? [String: Any])
        XCTAssertEqual(q["cwd"] as? String, "/tmp/Synthetic Workspace")
        XCTAssertTrue(try XCTUnwrap(q["mcpServers"] as? [Any]).isEmpty)
        let output = try JSONSerialization.data(withJSONObject: requests)
        XCTAssertFalse(String(decoding:output,as:UTF8.self).contains("fixture-only"))
    }

    func testFailClosedOnIncompatibleAuthAndReverseRequests() {
        XCTAssertEqual(simulate([initialize,#"{"jsonrpc":"2.0","id":1,"error":{"code":-32000,"message":"Authentication required"}} "#]).0,.loginRequired)
        let wrong = initialize.replacingOccurrences(of: #""protocolVersion":1"#, with: #""protocolVersion":2"#)
        XCTAssertEqual(simulate([wrong,session]).0,.incompatible)
        XCTAssertEqual(simulate([wrong,session]).1.count,1)
        XCTAssertEqual(simulate([initialize.replacingOccurrences(of:"Antigravity ACP Server",with:"Other").replacingOccurrences(of:"antigravity-acp-server",with:"other"),session]).0,.incompatible)
        XCTAssertEqual(simulate([initialize,#"{"jsonrpc":"2.0","id":1,"result":{"sessionId":""}}"#]).0,.incompatible)
        XCTAssertEqual(simulate([initialize,#"{"jsonrpc":"2.0","id":9,"method":"session/request_permission","params":{}}"#,session]).0,.incompatible)
        XCTAssertEqual(simulate([initialize,#"{"jsonrpc":"2.0","method":"session/update","params":{"text":"fixture"}}"#,session]).0,.connected)
        XCTAssertEqual(simulate([initialize,session.replacingOccurrences(of:#""id":1"#,with:#""id":2"#)]).0,.incompatible)
        XCTAssertEqual(simulate([String(repeating:"x",count:MacAntigravityAcp.maxFrame+1)]).0,.incompatible)
    }

    func testFramesHandleFragmentedCoalescedAndEOF() throws {
        let coalesced = Data((initialize + "\n" + session + "\n").utf8)
        let chunks = [Data(coalesced.prefix(17)), Data(coalesced.dropFirst(17))]
        var reads = 0
        let frames = MacAntigravityAcp.Frames {
            defer { reads += 1 }
            return reads < chunks.count ? chunks[reads] : Data()
        }
        XCTAssertEqual(try frames.next()["id"] as? Int, 0)
        XCTAssertEqual(reads, 2)
        XCTAssertEqual(try frames.next()["id"] as? Int, 1)
        XCTAssertEqual(reads, 2, "second frame was already in the bounded buffer")
        XCTAssertThrowsError(try frames.next()) { error in
            guard let wire = error as? MacAntigravityAcp.WireError, case .eof = wire else { return XCTFail("Expected EOF") }
        }
        let truncated = Data("{\"jsonrpc\":\"2.0\"".utf8)
        var first = true
        let incomplete = MacAntigravityAcp.Frames {
            defer { first = false }
            return first ? truncated : Data()
        }
        XCTAssertThrowsError(try incomplete.next()) { error in
            guard let wire = error as? MacAntigravityAcp.WireError, case .eof = wire else { return XCTFail("Expected EOF on incomplete frame") }
        }
    }

    // The executable is a disposable, owner-only shell fixture named agy solely
    // to exercise the production executable-selection/pipe path. It does not
    // invoke a vendor CLI, login, model, private endpoint, subprocess agent or
    // network service. All JSON and shell bodies are constants in this test.
    private func makeSyntheticPeer(body: String) throws -> URL {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
            "aibot-acp-fixture-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let header = #"""
        #!/bin/sh
        [ "$#" -eq 1 ] && [ "$1" = acp ] || exit 90
        printf '%s\n' "$$" > fixture.pid
        # Decode the JSON scalar, not its spelling on the wire. Foundation on
        # macOS may legally serialize session/new as session\/new.
        method_is() {
            actual=$(printf '%s\n' "$request" | /usr/bin/plutil -extract method raw -expect string -o - - 2>/dev/null) || return 1
            [ "$actual" = "$1" ]
        }
        IFS= read -r request || exit 91
        method_is initialize || exit 92
        """#
        let executable = directory.appendingPathComponent("agy")
        guard FileManager.default.createFile(atPath: executable.path, contents: Data((header + "\n" + body + "\n").utf8),
                                             attributes: [.posixPermissions: 0o700]) else {
            try? FileManager.default.removeItem(at: directory)
            throw CocoaError(.fileWriteUnknown)
        }
        return directory
    }

    // Spin the test main run loop, just like the UI: the connection posts fixed
    // state transitions back to DispatchQueue.main, independently of pipe reads.
    @MainActor private func waitUntil(timeout: TimeInterval, _ predicate: () -> Bool) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while !predicate() && Date() < deadline {
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.01))
        }
        return predicate()
    }

    @MainActor private func assertPeerReaped(_ directory: URL, file: StaticString = #filePath, line: UInt = #line) throws {
        let pidText = try String(contentsOf: directory.appendingPathComponent("fixture.pid"), encoding: .utf8)
        let pid = try XCTUnwrap(Int32(pidText.trimmingCharacters(in: .whitespacesAndNewlines)), file: file, line: line)
        guard pid > 0 else { return XCTFail("Invalid fixture PID", file: file, line: line) }
        // Signal zero checks this fixture's PID only; no process is signalled.
        XCTAssertTrue(waitUntil(timeout: 3) { Darwin.kill(pid, 0) == -1 && errno == ESRCH },
                      "Synthetic peer did not exit/reap", file: file, line: line)
        XCTAssertFalse(FileManager.default.fileExists(atPath: directory.appendingPathComponent("unexpected-request").path),
                       "Bridge sent an additional request or approval", file: file, line: line)
    }

    private var liveHandshake: String {
        // Both replies are intentionally much shorter than 4096 bytes. The
        // initialize response is fragmented; session/new is coalesced with a
        // benign notification; the peer waits on stdin between and after them.
        let split = initialize.index(initialize.startIndex, offsetBy: 19)
        return "printf '%s' '\(initialize[..<split])'\n" +
            "/bin/sleep 0.04\n" +
            "printf '%s\\n' '\(initialize[split...])'\n" +
            #"""
            IFS= read -r request || exit 93
            method_is session/new || exit 94
            """# + "\n" +
            "printf '%s\\n%s\\n' '{\"jsonrpc\":\"2.0\",\"method\":\"session/update\",\"params\":{}}' '\(session)'\n"
    }

    private let awaitNoAdditionalRequests = #"""
        if IFS= read -r unexpected; then
            printf '%s\n' unexpected > unexpected-request
        fi
        """#

    @MainActor func testLiveSyntheticPeerShortRepliesAndExplicitDisconnect() throws {
        let directory = try makeSyntheticPeer(body: liveHandshake + awaitNoAdditionalRequests)
        let connection = MacAntigravityAcpConnection(changed: {})
        defer { connection.disconnect(); try? FileManager.default.removeItem(at: directory) }
        connection.open(executable: directory.appendingPathComponent("agy").path, directory: directory.path)
        XCTAssertTrue(waitUntil(timeout: 3) { connection.state == .connected }, "Short replies must complete before timeout")
        XCTAssertEqual(connection.state, .connected)
        connection.disconnect()
        XCTAssertEqual(connection.state, .disconnected)
        try assertPeerReaped(directory)
    }

    @MainActor func testLiveSyntheticPeerReversePermissionRequestDisconnectsWithoutReply() throws {
        let reverse = #"""
        while [ ! -f release-reverse ]; do /bin/sleep 0.02; done
        printf '%s\n' '{"jsonrpc":"2.0","id":9,"method":"session/request_permission","params":{}}'
        """#
        let directory = try makeSyntheticPeer(body: liveHandshake + reverse + "\n" + awaitNoAdditionalRequests)
        let connection = MacAntigravityAcpConnection(changed: {})
        defer { connection.disconnect(); try? FileManager.default.removeItem(at: directory) }
        connection.open(executable: directory.appendingPathComponent("agy").path, directory: directory.path)
        XCTAssertTrue(waitUntil(timeout: 3) { connection.state == .connected })
        try Data().write(to: directory.appendingPathComponent("release-reverse"))
        XCTAssertTrue(waitUntil(timeout: 3) { connection.state == .disconnected })
        try assertPeerReaped(directory)
    }

    @MainActor func testLiveSyntheticPeerEOFDisconnectsAndReaps() throws {
        // Keep the peer alive until the test has observed the actual connected
        // state, then close stdout and wait for the bridge to close stdin.
        let eof = #"""
        while [ ! -f release-eof ]; do /bin/sleep 0.02; done
        exec 1>&-
        """#
        let directory = try makeSyntheticPeer(body: liveHandshake + eof + "\n" + awaitNoAdditionalRequests)
        let connection = MacAntigravityAcpConnection(changed: {})
        defer { connection.disconnect(); try? FileManager.default.removeItem(at: directory) }
        connection.open(executable: directory.appendingPathComponent("agy").path, directory: directory.path)
        XCTAssertTrue(waitUntil(timeout: 3) { connection.state == .connected })
        try Data().write(to: directory.appendingPathComponent("release-eof"))
        XCTAssertTrue(waitUntil(timeout: 3) { connection.state == .disconnected })
        try assertPeerReaped(directory)
    }

    @MainActor func testLiveSyntheticPeerTimeoutTerminatesIncompleteFrame() throws {
        let partial = #"""
        printf '%s' '{"jsonrpc":"2.0","id":0'
        """#
        let directory = try makeSyntheticPeer(body: partial + "\n" + awaitNoAdditionalRequests)
        let connection = MacAntigravityAcpConnection(changed: {})
        defer { connection.disconnect(); try? FileManager.default.removeItem(at: directory) }
        connection.open(executable: directory.appendingPathComponent("agy").path, directory: directory.path)
        XCTAssertEqual(connection.state, .connecting)
        XCTAssertTrue(waitUntil(timeout: 14) { connection.state == .unavailable }, "Incomplete reply must honor existing 12-second deadline")
        try assertPeerReaped(directory)
    }

    @MainActor func testBilingualSyntheticWindowPreviews() throws {
        _ = NSApplication.shared
        let original = UiText.language
        defer { UiText.apply(original) }
        let output = ProcessInfo.processInfo.environment["AIBOT_ANTIGRAVITY_UI_PREVIEW_DIR"].map { URL(fileURLWithPath: $0) }
        if let output { try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true) }
        for language in ["zh-CN","en"] {
            UiText.apply(language)
            let panel = MacAntigravitySessionWindow(previewOnly:true)
            defer { panel.window?.close() }
            let window = try XCTUnwrap(panel.window), content = try XCTUnwrap(window.contentView)
            XCTAssertEqual(window.title,UiText.get("antigravity.session.title"))
            func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
            let controls = descendants(content)
            let status = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-status" } as? NSTextField)
            let start = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-start" } as? NSButton)
            let disconnect = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-disconnect" } as? NSButton)
            let copy = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-copy" } as? NSButton)
            let states: [MacAntigravitySessionState] = [.idle,.connected,.loginRequired]
            for state in states {
                panel.setPreview(state)
                content.layoutSubtreeIfNeeded()
                XCTAssertEqual(status.stringValue,UiText.get("antigravity.session.state."+state.rawValue))
                XCTAssertEqual(start.isEnabled,state != .connected)
                XCTAssertEqual(disconnect.isEnabled,state == .connected)
                XCTAssertTrue(copy.isEnabled)
                for button in [start,disconnect,copy] {
                    XCTAssertTrue(content.bounds.contains(button.convert(button.bounds,to:content)))
                    XCTAssertGreaterThanOrEqual(button.bounds.height,32)
                }
                let bitmap = try XCTUnwrap(content.bitmapImageRepForCachingDisplay(in:content.bounds))
                content.effectiveAppearance.performAsCurrentDrawingAppearance { content.cacheDisplay(in:content.bounds,to:bitmap) }
                if let output {
                    let png = try XCTUnwrap(bitmap.representation(using:.png,properties:[:]))
                    try png.write(to:output.appendingPathComponent("antigravity-session-\(language)-\(state.rawValue).png"))
                }
            }
        }
    }

    @MainActor func testMissingExecutableDoesNotInvokeAnything() {
        let connection = MacAntigravityAcpConnection(changed: {})
        connection.open(executable:"",directory:"")
        XCTAssertEqual(connection.state,.missingExecutable)
    }
}
