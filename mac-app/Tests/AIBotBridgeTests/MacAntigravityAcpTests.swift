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
    private func makeSyntheticPeer(body: String, version: String = "1.5.28") throws -> URL {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
            "aibot-acp-fixture-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let header = #"""
        #!/bin/sh
        if [ "$#" -eq 1 ] && [ "$1" = --version ]; then
            printf '%s\n' 'FIXTURE_VERSION'
            exit 0
        fi
        [ "$#" -eq 1 ] && [ "$1" = acp ] || exit 90
        cd -P "$(dirname "$0")" || exit 89
        printf '%s\n' "$$" > fixture.pid
        # Decode the JSON scalar, not its spelling on the wire. Foundation on
        # macOS may legally serialize session/new as session\/new.
        method_is() {
            actual=$(printf '%s\n' "$request" | /usr/bin/plutil -extract method raw -expect string -o - - 2>/dev/null) || return 1
            [ "$actual" = "$1" ]
        }
        IFS= read -r request || exit 91
        method_is initialize || exit 92
        """#.replacingOccurrences(of:"FIXTURE_VERSION",with:version)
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

    private let listInitialize = #"{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server"},"agentCapabilities":{"loadSession":true,"sessionCapabilities":{"list":{},"resume":{}}}}}"#
    private let listResult = #"{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"A selected conversation"},{"sessionId":"other-fixture","cwd":"/Other","title":"Other private workspace"},{"sessionId":"multiple-roots","cwd":"/Synthetic/Workspace","additionalDirectories":["/Other"],"title":"Multi-root"},{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"Duplicate"},{"sessionId":"title-filtered","cwd":"/Synthetic/Workspace","title":"Private token fixture"}]}}"#
    private let loadResult = #"{"jsonrpc":"2.0","id":1,"result":{}}"#
    private func chunk(_ kind:String,_ id:String,_ text:String,session:String="selected-fixture") -> String {
        let frame:[String:Any]=["jsonrpc":"2.0","method":"session/update","params":["sessionId":session,
            "update":["sessionUpdate":kind,"messageId":id,"content":["type":"text","text":text]]]]
        return String(decoding:try! JSONSerialization.data(withJSONObject:frame),as:UTF8.self)
    }
    private func fixtureFrames(_ lines:[String])->MacAntigravityAcp.Frames{
        var pending=Data((lines.joined(separator:"\n")+"\n").utf8)
        return MacAntigravityAcp.Frames{let next=Data(pending.prefix(43));pending=Data(pending.dropFirst(next.count));return next}
    }
    private func browseFixture(_ lines:[String])->(MacAntigravitySessionList,[[String:Any]]){
        var requests=[[String:Any]]()
        let result=MacAntigravityAcp.list(frames:fixtureFrames(lines),write:{data in
            requests.append(try XCTUnwrap(JSONSerialization.jsonObject(with:data) as? [String:Any]))
        },directory:"/Synthetic/Workspace")
        return(result,requests)
    }
    private func replayFixture(_ lines:[String])->(MacAntigravitySessionReplay,[[String:Any]]){
        var requests=[[String:Any]]()
        let choice=MacAntigravitySessionChoice(id:"selected-fixture",directory:"/Synthetic/Workspace",title:"A selected conversation")
        let result=MacAntigravityAcp.load(frames:fixtureFrames(lines),write:{data in
            requests.append(try XCTUnwrap(JSONSerialization.jsonObject(with:data) as? [String:Any]))
        },directory:"/Synthetic/Workspace",choice:choice)
        return(result,requests)
    }
    private var replayNotifications:[String]{[
        chunk("user_message_chunk","u1","Hello "),chunk("user_message_chunk","u1","world"),
        chunk("agent_thought_chunk","thought","private reasoning"),
        chunk("tool_call_update","tool","tool output must not appear"),
        chunk("agent_message_chunk","a1","A calm reply"),
        chunk("agent_message_chunk","a2","api "),chunk("agent_message_chunk","a2","key example"),
        chunk("user_message_chunk","u2","A local path /Synthetic/private")
    ]}
    func testOfficialUpdatedAtSortingIsLocalAndStable() {
        let rows=#"{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"older","cwd":"/Synthetic/Workspace","title":"Older","updatedAt":"2026-12-10T12:00:00Z"},{"sessionId":"absent","cwd":"/Synthetic/Workspace","title":"Unknown"},{"sessionId":"newer","cwd":"/Synthetic/Workspace","title":"Newer","updatedAt":"2026-12-11T12:00:00.123Z"},{"sessionId":"bad","cwd":"/Synthetic/Workspace","title":"Malformed","updatedAt":"not timestamp"},{"sessionId":"other","cwd":"/Other","title":"Other","updatedAt":"2027-01-01T00:00:00Z"}]}}"#
        let (result,requests)=browseFixture([listInitialize,rows])
        XCTAssertEqual(result.state,.connected)
        XCTAssertEqual(result.choices.map(\.id),["newer","absent","older","bad"])
        XCTAssertNil(result.choices[1].updatedAt);XCTAssertNil(result.choices[3].updatedAt)
        XCTAssertEqual(requests.compactMap{$0["method"] as? String},["initialize","session/list"])
    }

    @MainActor func testRequestedReadOnlyChooserHasNoComposeOrCreateControl() throws {
        _ = NSApplication.shared
        let panel=MacAntigravitySessionWindow(previewOnly:true,requestedReadOnly:true)
        defer {panel.window?.close()}
        let content=try XCTUnwrap(panel.window?.contentView)
        func descendants(_ view:NSView)->[NSView]{[view]+view.subviews.flatMap(descendants)}
        let views=descendants(content)
        XCTAssertFalse(views.contains{$0.identifier?.rawValue=="antigravity-start" || $0.identifier?.rawValue=="antigravity-copy"})
        XCTAssertFalse(views.contains{$0 is NSTextView})
        XCTAssertNotNil(views.first{$0.identifier?.rawValue=="antigravity-browse-saved"})
        XCTAssertNotNil(views.first{$0.identifier?.rawValue=="antigravity-review-history"})
        XCTAssertEqual(MacAntigravitySessionWindow.projectTitle(workspace:"/Synthetic/Workspace",english:true),"Workspace")
        XCTAssertEqual(MacAntigravitySessionWindow.projectTitle(workspace:"/Synthetic/private token",english:true),"Project")
        XCTAssertEqual(MacAntigravitySessionWindow.projectTitle(workspace:"/Synthetic/secret",english:false),"项目")
        XCTAssertEqual(MacAntigravitySessionWindow.projectTitle(workspace:"/Synthetic/"+String(repeating:"界",count:16),english:false).utf8.count,48)
        XCTAssertLessThanOrEqual(MacAntigravitySessionWindow.projectTitle(workspace:"/Synthetic/"+String(repeating:"界",count:17),english:false).utf8.count,48)
    }

    func testExplicitListCapabilityAndWorkspaceScope() throws{
        let (result,requests)=browseFixture([listInitialize,listResult])
        XCTAssertEqual(result.state,.connected);XCTAssertTrue(result.partial);XCTAssertEqual(result.choices.count,2)
        XCTAssertEqual(result.choices[0].title,"A selected conversation");XCTAssertNil(result.choices[1].title)
        XCTAssertEqual(requests.compactMap{$0["method"] as? String},["initialize","session/list"])
        let params=try XCTUnwrap(requests.last?["params"] as? [String:Any])
        XCTAssertEqual(params.count,1);XCTAssertEqual(params["cwd"] as? String,"/Synthetic/Workspace")
        XCTAssertEqual(browseFixture([initialize,listResult]).1.count,1)
        XCTAssertEqual(browseFixture([listInitialize.replacingOccurrences(of:#""loadSession":true"#,with:#""loadSession":false"#),listResult]).1.count,1)
        XCTAssertEqual(browseFixture([listInitialize.replacingOccurrences(of:#""list":{}"#,with:#""list":true"#),listResult]).1.count,1)
    }
    func testBoundedCursorBatchAndExactTurnHistory() throws{
        let first = #"{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"First"}],"nextCursor":"cursor-fixture"}}"#
        let second = #"{"jsonrpc":"2.0","id":2,"result":{"sessions":[{"sessionId":"second-fixture","cwd":"/Synthetic/Workspace","title":"Second"}]}}"#
        let (list,requests)=browseFixture([listInitialize,first,second])
        XCTAssertEqual(list.state,.connected);XCTAssertEqual(list.choices.count,2);XCTAssertFalse(list.partial)
        XCTAssertEqual(requests.count,3)
        let params=try XCTUnwrap(requests.last?["params"] as? [String:Any])
        XCTAssertEqual(params["cursor"] as? String,"cursor-fixture")
        XCTAssertEqual(params["cwd"] as? String,"/Synthetic/Workspace")
        let error = #"{"jsonrpc":"2.0","id":1,"error":{"code":-32603,"message":"fixture"}}"#
        XCTAssertEqual(browseFixture([listInitialize,error]).0.state,.unavailable)
        let long=String(repeating:"A calm sentence.\n\t",count:64)
        let expanded=replayFixture([listInitialize,chunk("agent_message_chunk","initial","Welcome"),
            chunk("user_message_chunk","u1",long),chunk("agent_message_chunk","a1","A first reply"),
            chunk("user_message_chunk","u2","A private path /fixture"),chunk("agent_message_chunk","a2","A second reply"),
            chunk("user_message_chunk","u3","Last question"),loadResult]).0
        XCTAssertTrue(expanded.filtered);XCTAssertFalse(expanded.truncated)
        XCTAssertEqual(expanded.messages.map(\.turn),[0,1,1,2,3]);XCTAssertEqual(expanded.messages[1].text,long)
        let oversized=replayFixture([listInitialize,chunk("user_message_chunk","u1",String(repeating:"text ",count:3400)),chunk("agent_message_chunk","a1","A reply"),loadResult]).0
        XCTAssertTrue(oversized.truncated);XCTAssertEqual(oversized.messages,[.init(role:"assistant",text:"A reply")])
        let many=replayFixture([listInitialize]+(0..<513).map{chunk("user_message_chunk","u"+String($0),"Text "+String($0))}+[loadResult]).0
        XCTAssertTrue(many.truncated);XCTAssertEqual(many.messages.count,512);XCTAssertEqual(many.messages.last?.turn,511)
        var loadRequests=[[String:Any]]()
        let batch=MacAntigravityAcp.loadBatch(frames:fixtureFrames([listInitialize,chunk("user_message_chunk","u1","First"),loadResult,
            chunk("agent_message_chunk","a1","Second",session:"second-fixture"),loadResult.replacingOccurrences(of:#""id":1"#,with:#""id":2"#)]),
            write:{data in loadRequests.append(try XCTUnwrap(JSONSerialization.jsonObject(with:data) as? [String:Any]))},
            directory:"/Synthetic/Workspace",choices:list.choices)
        XCTAssertEqual(batch.state,.connected);XCTAssertEqual(batch.replays.map{$0.messages.first?.text},["First","Second"])
        XCTAssertEqual(loadRequests.compactMap{$0["method"] as? String},["initialize","session/load","session/load"])
    }
    func testExactSelectedLoadReplayFiltersAndNoResumeOrApproval() throws{
        let (replay,requests)=replayFixture([listInitialize]+replayNotifications+[loadResult])
        XCTAssertEqual(replay.state,.connected);XCTAssertTrue(replay.partial)
        XCTAssertEqual(replay.messages,[.init(role:"user",text:"Hello world"),.init(role:"assistant",text:"A calm reply")])
        XCTAssertEqual(requests.compactMap{$0["method"] as? String},["initialize","session/load"])
        let params=try XCTUnwrap(requests.last?["params"] as? [String:Any])
        XCTAssertEqual(params["sessionId"] as? String,"selected-fixture")
        XCTAssertEqual(params["cwd"] as? String,"/Synthetic/Workspace")
        XCTAssertTrue(try XCTUnwrap(params["mcpServers"] as? [Any]).isEmpty)
        XCTAssertEqual(replayFixture([listInitialize,chunk("agent_message_chunk","a","Unrelated",session:"other-fixture"),loadResult]).0.messages,[])
        XCTAssertEqual(replayFixture([listInitialize,chunk("agent_message_chunk","a","First"),chunk("user_message_chunk","u","Second"),chunk("agent_message_chunk","a","Third"),loadResult]).0.state,.incompatible)
        let reverse=replayFixture([listInitialize,chunk("agent_message_chunk","a","Hello"),#"{"jsonrpc":"2.0","id":9,"method":"session/request_permission","params":{}}"#,loadResult])
        XCTAssertEqual(reverse.0.state,.incompatible);XCTAssertTrue(reverse.0.messages.isEmpty);XCTAssertEqual(reverse.1.count,2)
        let noLoad=replayFixture([listInitialize.replacingOccurrences(of:#""loadSession":true"#,with:#""loadSession":false"#),loadResult])
        XCTAssertEqual(noLoad.0.state,.incompatible);XCTAssertEqual(noLoad.1.count,1)
        let bounded=try XCTUnwrap(MacAntigravityPreviewText.safe(String(repeating:"合成文本 ",count:100),limit:384))
        XCTAssertLessThanOrEqual(bounded.utf8.count,384);XCTAssertTrue(bounded.hasSuffix("…"))
        XCTAssertNil(MacAntigravityPreviewText.safe("Authorization: example",limit:384))
    }
    @MainActor func testVersionFenceRefusesOldPeerBeforeACPLaunch() throws{
        XCTAssertFalse(MacAntigravityAcp.supportedVersion("1.5.27"))
        XCTAssertTrue(MacAntigravityAcp.supportedVersion("agy version 1.5.28"))
        XCTAssertTrue(MacAntigravityAcp.supportedVersion("v2.0.0"))
        XCTAssertFalse(MacAntigravityAcp.supportedVersion("1.5.28-rc"))
        XCTAssertFalse(MacAntigravityAcp.supportedVersion("unrelated version 1.5.29"))
        let directory=try makeSyntheticPeer(body:liveHandshake+awaitNoAdditionalRequests,version:"1.5.27")
        let connection=MacAntigravityAcpConnection(changed:{})
        defer{connection.disconnect();try? FileManager.default.removeItem(at:directory)}
        connection.open(executable:directory.appendingPathComponent("agy").path,directory:directory.path)
        XCTAssertTrue(waitUntil(timeout:4){connection.state == .incompatible})
        XCTAssertFalse(FileManager.default.fileExists(atPath:directory.appendingPathComponent("fixture.pid").path),"ACP must not start below 1.5.28")
    }
    @MainActor func testDirectCatalogLoadsOnlySelectedLocalSession() throws {
        let body="printf '%s\\n' '\(listInitialize)'\n" + #"""
        IFS= read -r request || exit 93
        if method_is session/list; then
            printf 'list\n' >> calls
            printf '{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"%s","title":"First"},{"sessionId":"second","cwd":"%s","title":"Second"},{"sessionId":"remote","cwd":"https://invalid"}]}}\n' "$PWD" "$PWD"
        elif method_is session/load; then
            sid=$(printf '%s\n' "$request" | /usr/bin/plutil -extract params.sessionId raw -o - -)
            [ "$sid" = selected-fixture ] || exit 95
            printf 'load\n' >> calls
        """# + "\n" + (replayNotifications+[loadResult]).map{"printf '%s\\n' '\($0)'\n"}.joined() +
        "else\n echo unexpected >> calls\n exit 99\nfi\n" + awaitNoAdditionalRequests
        let dir=try makeSyntheticPeer(body:body)
        let cli=dir.appendingPathComponent("agy").path
        var registered=true
        let browser=MacAntigravityBrowser(executable:cli,current:{registered})
        defer{browser.cancel();try? FileManager.default.removeItem(at:dir)}
        func calls() throws ->String {try String(contentsOf:dir.appendingPathComponent("calls"),encoding:.utf8)}
        browser.start()
        XCTAssertTrue(waitUntil(timeout:5){browser.catalog() != nil})
        let rows=try XCTUnwrap(browser.catalog())
        XCTAssertEqual(rows.count,2)
        let row=try XCTUnwrap(rows.first)
        XCTAssertNotEqual(row.id,"selected-fixture")
        XCTAssertFalse(browser.select(project:"wrong",id:row.id))
        XCTAssertFalse(browser.select(project:row.projectID,id:"selected-fixture"))
        XCTAssertNil(browser.detail(project:row.projectID,id:row.id))
        XCTAssertEqual(try calls(),"list\n")
        XCTAssertTrue(browser.select(project:row.projectID,id:row.id))
        XCTAssertTrue(waitUntil(timeout:6){browser.detail(project:row.projectID,id:row.id) != nil})
        XCTAssertEqual(browser.detail(project:row.projectID,id:row.id)?.messages.first?.text,"Hello world")
        XCTAssertNil(browser.detail(project:row.projectID,id:rows.last!.id))
        registered=false
        XCTAssertNil(browser.detail(project:row.projectID,id:row.id))
        registered=true
        XCTAssertNil(browser.catalog())
        XCTAssertFalse(browser.select(project:row.projectID,id:row.id))
        XCTAssertEqual(try calls(),"list\nlist\nload\n")
        try assertPeerReaped(dir)
    }
    @MainActor func testLiveSyntheticListAndSelectedLoadNeverPrompt() throws{
        let listBody="printf '%s\\n' '\(listInitialize)'\n" + #"""
        IFS= read -r request || exit 93
        method_is session/list || exit 94
        cwd=$(printf '%s\n' "$request" | /usr/bin/plutil -extract params.cwd raw -expect string -o - - 2>/dev/null) || exit 95
        printf '{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"%s","title":"A selected conversation"}]}}\n' "$cwd"
        """# + "\n" + awaitNoAdditionalRequests
        let listDir=try makeSyntheticPeer(body:listBody)
        let browser=MacAntigravityAcpConnection(changed:{})
        defer{browser.disconnect();try? FileManager.default.removeItem(at:listDir)}
        var result:MacAntigravitySessionList?
        browser.browse(executable:listDir.appendingPathComponent("agy").path,directory:listDir.path){result=$0}
        XCTAssertTrue(waitUntil(timeout:4){result != nil})
        XCTAssertEqual(result?.state,.connected);XCTAssertEqual(result?.choices.count,1)
        try assertPeerReaped(listDir)

        let loadBody="printf '%s\\n' '\(listInitialize)'\n" + #"""
        IFS= read -r request || exit 93
        method_is session/load || exit 94
        """# + "\n" + (replayNotifications+[loadResult]).map{"printf '%s\\n' '\($0)'\n"}.joined() + awaitNoAdditionalRequests
        let loadDir=try makeSyntheticPeer(body:loadBody)
        let connection=MacAntigravityAcpConnection(changed:{})
        defer{connection.disconnect();try? FileManager.default.removeItem(at:loadDir)}
        let selected=MacAntigravitySessionChoice(id:"selected-fixture",directory:loadDir.path,title:"A selected conversation")
        connection.openSelected(executable:loadDir.appendingPathComponent("agy").path,directory:loadDir.path,choice:selected)
        XCTAssertTrue(waitUntil(timeout:4){connection.state == .connected})
        XCTAssertEqual(connection.replay?.messages,[.init(role:"user",text:"Hello world"),.init(role:"assistant",text:"A calm reply")])
        connection.disconnect();XCTAssertNil(connection.replay);try assertPeerReaped(loadDir)
    }

    private final class PublicationClock: @unchecked Sendable {
        private let lock=NSLock()
        private var value:TimeInterval=100
        func read()->TimeInterval {lock.lock();defer{lock.unlock()};return value}
        func set(_ next:TimeInterval){lock.lock();value=next;lock.unlock()}
    }
    // No credentials, native provider traffic, local user drafts, or hardware.
    // Only synthetic registration/pairing and normal in-process status projection.
    private struct PublicationFixture {
        let service:MacTab5Service, registry:MacDeviceRegistry
        let pair:MacTab5Pairing, clock:PublicationClock, snapshot:MacStatusSnapshot
        let directory:URL, defaults:UserDefaults, suite:String
        func close(){service.stop();defaults.removePersistentDomain(forName:suite);try? FileManager.default.removeItem(at:directory)}
    }
    @MainActor private func publicationFixture(blockAt:TimeInterval?=nil,entered:DispatchSemaphore?=nil,release:DispatchSemaphore?=nil) throws -> PublicationFixture {
        _=NSApplication.shared
        let directory=FileManager.default.temporaryDirectory.appendingPathComponent("GoogleSessionStatus-"+UUID().uuidString)
        let suite="GoogleSessionStatus-"+UUID().uuidString,defaults=try XCTUnwrap(UserDefaults(suiteName:suite))
        let registry=MacDeviceRegistry(directory:directory.appendingPathComponent("registry"))
        let key=Data(repeating:7,count:32),pair=MacTab5Pairing(deviceId:"001122334455",usbPath:"/dev/cu.fixture",key:key,confirmed:true)
        try registry.add("tab5",hardwareID:pair.deviceId)
        let clock=PublicationClock()
        let privateStore=MacTab5PrivateStore(root:directory.appendingPathComponent("codex"),key:{key})
        let claudeStore=MacTab5PrivateStore(root:directory.appendingPathComponent("claude"),key:{key})
        let claudeRoot=directory.appendingPathComponent("empty-projects")
        let codex=MacTab5Codex(store:privateStore,enabled:{false},sendEnabled:{false},call:{_,_ in throw MacTab5Error.unavailable})
        let claude=MacClaudeWorkspace(store:claudeStore,backend:MacClaudeWorkspaceBackend(root:claudeRoot,store:claudeStore,key:{key},executable:{nil},legacyFixture:true),enabled:{false})
        let computer=MacTab5Computer(defaults:defaults,backend:.init(read:{[:]},perform:{_,_,_ in false}))
        let unlock=MacHostUnlock(defaults:defaults,read:{nil},write:{_ in},remove:{},locked:{nil})
        let service=MacTab5Service(port:0,host:{nil},gallery:MacTab5Gallery(directory:directory),
            computer:computer,codex:codex,voice:MacTab5Voice(enabled:{false}),birthdays:MacBirthdays(directory:directory),
            agenda:MacAgenda(directory:directory),unlock:unlock,enabled:{registry.enabled("tab5")},
            sourceEnabled:{ $0 == "activity" && registry.source($0,kind:"tab5") },
            claudeReplies:MacClaudeReplyReader(root:claudeRoot,enabled:{false}),load:{pair},save:{_ in},
            claudeWorkspace:claude,hostInput:{
                let tick=clock.read()
                if let blockAt, tick == blockAt {entered?.signal();_ = release?.wait(timeout:.now()+5)}
                return (tick,0)
            },wifiClock:{clock.read()},antigravityOwner:{registry.antigravityOwner(deviceID:$0)})
        let date=Date(timeIntervalSince1970:1_800_000_000)
        let snapshot=MacStatusSnapshot(version:1,time:"12:00:00",epochUtc:Int64(date.timeIntervalSince1970),utcOffsetSeconds:0,capturedAt:date,
            codex:.init(state:"idle",ageSeconds:0),claude:.init(state:"idle",ageSeconds:0),musicPlaying:nil,weather:nil,stocks:nil,
            systemMetrics:nil,quotas:nil,music:nil)
        service.publish(snapshot)
        return .init(service:service,registry:registry,pair:pair,clock:clock,snapshot:snapshot,directory:directory,defaults:defaults,suite:suite)
    }
    private func sessionWire(_ bytes:Data) throws -> [String:String]? {
        let root=try MacTab5Protocol.object(bytes)
        let data=try XCTUnwrap(root["data"] as? [String:Any])
        guard let value=data["antigravitySession"] else {return nil}
        let wire=try XCTUnwrap(value as? [String:String])
        XCTAssertEqual(Set(wire.keys),Set(["scope","state"]))
        return wire
    }
    @MainActor func testTAB5SessionPublicationConsentAndRevocation() throws {
        let f=try publicationFixture(),bridge=f.service
        defer {f.close()}
        func frame()throws->MacTab5Service.StatusFrame {try bridge.statusFrame(includeResources:false)}
        XCTAssertNil(try sessionWire(frame().data),"explicit consent is off by default")
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected),"passive observations cannot grant it")
        XCTAssertTrue(bridge.canShareAntigravityStatus)
        let states:[(MacAntigravitySessionState,String)]=[(.idle,"idle"),(.connecting,"connecting"),(.connected,"connected"),(.missingExecutable,"missing_executable"),
            (.missingWorkspace,"missing_workspace"),(.loginRequired,"login_required"),(.incompatible,"incompatible"),(.unavailable,"unavailable"),(.disconnected,"disconnected")]
        XCTAssertTrue(bridge.enableAntigravityStatus(.idle))
        var previous:MacTab5Service.StatusFrame?
        for (state,name) in states {
            XCTAssertTrue(bridge.updateAntigravityStatus(state))
            let current=try frame()
            XCTAssertEqual(try sessionWire(current.data),["scope":"owned_cli_acp","state":name])
            XCTAssertTrue(current.carriesAntigravitySession)
            XCTAssertTrue(bridge.isCurrentStatusFrame(current,pair:f.pair))
            if let previous {XCTAssertFalse(bridge.isCurrentStatusFrame(previous,pair:f.pair),"queued old state cannot be sent")}
            previous=current
        }
        let connected=try frame()
        bridge.revokeAntigravityStatus()
        XCTAssertFalse(bridge.isCurrentStatusFrame(connected,pair:f.pair))
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertNil(try sessionWire(frame().data))
        // Explicit new consent cannot outlive owner/access replacement, even
        // if a disable and re-enable occurred between all transport polls.
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        var entry=try XCTUnwrap(f.registry.device("tab5"))
        entry.sources.removeAll{$0=="activity"};try f.registry.update(entry)
        XCTAssertFalse(bridge.canShareAntigravityStatus)
        XCTAssertFalse(bridge.enableAntigravityStatus(.connected))
        entry.sources.append("activity");try f.registry.update(entry)
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertNil(try sessionWire(frame().data))
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        let preDisable=try frame()
        entry.enabled=false;try f.registry.update(entry)
        entry.enabled=true;try f.registry.update(entry)
        XCTAssertFalse(bridge.isCurrentStatusFrame(preDisable,pair:f.pair))
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        let prePair=try frame()
        let unconfirmed=try bridge.preparePairing(device:f.pair.deviceId,path:f.pair.usbPath)
        XCTAssertFalse(bridge.canShareAntigravityStatus)
        XCTAssertFalse(bridge.enableAntigravityStatus(.connected))
        try bridge.confirmPairing(unconfirmed)
        XCTAssertFalse(bridge.isCurrentStatusFrame(prePair,pair:f.pair))
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertNil(try sessionWire(frame().data))
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        let preExpiry=try frame()
        f.clock.set(106.1)
        XCTAssertFalse(bridge.isCurrentStatusFrame(preExpiry,pair:f.pair))
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertNil(try sessionWire(frame().data))
        bridge.publish(f.snapshot)
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        XCTAssertTrue(try frame().carriesAntigravitySession)
        try f.registry.remove("tab5");try f.registry.add("tab5",hardwareID:"ffffffffffff")
        XCTAssertFalse(bridge.canShareAntigravityStatus)
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        XCTAssertNil(try sessionWire(frame().data),"a mismatched registration cannot receive metadata")
        let raw=try JSONEncoder().encode(f.snapshot)
        XCTAssertNil((try MacTab5Protocol.object(raw))["antigravitySession"],"shared/public status is unchanged")
        let esp=try XCTUnwrap(SerialBridge.statusFrame(f.snapshot))
        let espRoot=try MacTab5Protocol.object(Data(esp.dropFirst(7).dropLast()))
        XCTAssertNil((espRoot["data"] as? [String:Any])?["antigravitySession"],"never export to ESP")
        let generic=try MacTab5Protocol.snapshot(f.snapshot,device:f.pair.deviceId,session:"fixture",sequence:1,command:nil)
        XCTAssertNil(try sessionWire(generic),"generic serialization has no session projection")
    }
    @MainActor func testTAB5SessionPublicationCachedWiFiRevocation() throws {
        let entered=DispatchSemaphore(value:0),release=DispatchSemaphore(value:0)
        let f=try publicationFixture(blockAt:101,entered:entered,release:release),bridge=f.service
        defer {f.clock.set(200);release.signal();f.close()}
        bridge.setLANReady(true)
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected))
        func poll()throws->(Int,[String:String]?) {
            let nonce=MacTab5Protocol.identifier()
            let proof=MacTab5Protocol.proof(key:f.pair.key,message:"GET|\(f.pair.deviceId)|\(nonce)")
            let (code,bytes)=bridge.status(device:f.pair.deviceId,nonce:nonce,proof:proof)
            if code != 200 {return (code,nil)}
            return (code,try sessionWire(MacTab5Protocol.decrypt(bytes,key:f.pair.key,challenge:nonce)))
        }
        func awaitValue(_ expected:String?) throws {
            let deadline=ProcessInfo.processInfo.systemUptime+3
            while ProcessInfo.processInfo.systemUptime<deadline {
                let (code,value)=try poll()
                if code==200,value?["state"]==expected {return}
                Thread.sleep(forTimeInterval:0.01)
            }
            XCTFail("Expected current authenticated status publication")
        }
        try awaitValue("connected")
        XCTAssertEqual(bridge.status(device:f.pair.deviceId,nonce:MacTab5Protocol.identifier(),proof:"invalid").0,401)
        f.clock.set(101)
        _=try poll()
        XCTAssertEqual(entered.wait(timeout:.now()+2),.success,"fixture builder blocked while cache still exists")
        bridge.revokeAntigravityStatus() // independent generation lock, not the blocked builder
        XCTAssertEqual(try poll().0,503,"revocation refuses cached connected frame immediately")
        f.clock.set(102);release.signal()
        try awaitValue(nil)
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        // New observation and publication needed after six seconds; never send an expired cache.
        bridge.publish(f.snapshot)
        XCTAssertTrue(bridge.enableAntigravityStatus(.connected));try awaitValue("connected")
        f.clock.set(108.1)
        XCTAssertEqual(try poll().0,503)
        XCTAssertFalse(bridge.updateAntigravityStatus(.connected))
        bridge.publish(f.snapshot);try awaitValue(nil)
    }
    @MainActor func testReviewConsentCapturesRecipientBeforeModalAndNeverRecaptures() {
        let first=NSObject(),second=NSObject()
        var current:AnyObject=first,captures=0,begins=0
        func capture()->AnyObject?{captures+=1;return current}
        func begin(_ recipient:AnyObject)->Bool{begins+=1;return recipient === current}
        let stale=MacAntigravitySessionWindow.confirmBoundPreview(capture:capture,
            confirm:{current=second;return true},stillSelected:{true},begin:begin)
        XCTAssertEqual(stale,.unavailable);XCTAssertEqual(captures,1);XCTAssertEqual(begins,1)
        let changed=MacAntigravitySessionWindow.confirmBoundPreview(capture:capture,confirm:{true},stillSelected:{false},begin:begin)
        let cancelled=MacAntigravitySessionWindow.confirmBoundPreview(capture:capture,confirm:{false},stillSelected:{true},begin:begin)
        let unchanged=MacAntigravitySessionWindow.confirmBoundPreview(capture:capture,confirm:{true},stillSelected:{true},begin:begin)
        XCTAssertEqual(changed,.unavailable);XCTAssertEqual(cancelled,.cancelled);XCTAssertEqual(unchanged,.granted)
        XCTAssertEqual(captures,4);XCTAssertEqual(begins,2)
    }

    @MainActor func testBilingualSyntheticWindowPreviews() throws {
        _ = NSApplication.shared
        let original = UiText.language
        defer { UiText.apply(original) }
        let output = ProcessInfo.processInfo.environment["AIBOT_ANTIGRAVITY_UI_PREVIEW_DIR"].map { URL(fileURLWithPath: $0) }
        if let output { try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true) }
        var geometry:[[String:Any]]=[]
        func rect(_ value:NSRect)->[String:Double] {
            ["x":Double(value.minX),"y":Double(value.minY),"width":Double(value.width),"height":Double(value.height)]
        }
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
            let share = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-share-tab5-status" } as? NSButton)
            let note = try XCTUnwrap(controls.first { $0.identifier?.rawValue == "antigravity-share-tab5-note" } as? NSTextField)
            let reviewed=try XCTUnwrap(controls.first{$0.identifier?.rawValue=="antigravity-share-reviewed"} as? NSButton)
            let reviewedNote=try XCTUnwrap(controls.first{$0.identifier?.rawValue=="antigravity-share-preview-note"} as? NSTextField)
            let browse=try XCTUnwrap(controls.first{$0.identifier?.rawValue=="antigravity-browse-saved"} as? NSButton)
            let review=try XCTUnwrap(controls.first{$0.identifier?.rawValue=="antigravity-review-history"} as? NSButton)
            XCTAssertEqual(reviewed.title,UiText.get("antigravity.session.share_reviewed"))
            XCTAssertEqual(reviewedNote.stringValue,UiText.get("antigravity.session.share_reviewed_note"))
            XCTAssertEqual(share.title,UiText.get("antigravity.session.share_tab5_status"))
            XCTAssertEqual(note.stringValue,UiText.get("antigravity.session.share_tab5_status_note"))
            XCTAssertEqual(share.state,.off)
            let states: [MacAntigravitySessionState] = [.idle,.connected,.loginRequired]
            for state in states {
                panel.setPreview(state)
                XCTAssertEqual(status.stringValue,UiText.get("antigravity.session.state."+state.rawValue))
                XCTAssertEqual(start.isEnabled,state != .connected)
                XCTAssertEqual(disconnect.isEnabled,state == .connected)
                XCTAssertTrue(copy.isEnabled)
                XCTAssertEqual(share.isEnabled,state != .idle)
                XCTAssertEqual(share.state,.off,"consent is off for every new context")
                if share.isEnabled {share.performClick(nil);XCTAssertEqual(share.state,.off,"preview must not trigger real sharing")}
                XCTAssertEqual(browse.isEnabled,state != .connected)
                XCTAssertEqual(review.isEnabled,state == .connected)
                XCTAssertEqual(reviewed.isEnabled,state == .connected)
                XCTAssertEqual(reviewed.state,.off)
                if reviewed.isEnabled{reviewed.performClick(nil);XCTAssertEqual(reviewed.state,.off,"preview must not authorize excerpts")}
                for (size,dimensions) in [("normal",NSSize(width:700,height:760)),("minimum",NSSize(width:620,height:710))] {
                    window.setContentSize(dimensions);window.appearance=NSAppearance(named:.aqua);window.displayIfNeeded();content.layoutSubtreeIfNeeded()
                    let context="\(language)-\(state.rawValue)-\(size)"
                    XCTAssertEqual(content.bounds.width,dimensions.width,accuracy:1,context)
                    XCTAssertEqual(content.bounds.height,dimensions.height,accuracy:1,context)
                    for button in [start,disconnect,copy,share,reviewed,browse,review] {
                        XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(button.convert(button.bounds,to:content)),context+" button outside viewport")
                        XCTAssertGreaterThanOrEqual(button.bounds.height,(button === share || button === reviewed) ? 24:32)
                        XCTAssertGreaterThanOrEqual(button.bounds.width+2,button.intrinsicContentSize.width,context+" clipped button text")
                    }
                    let noteFrame=note.convert(note.bounds,to:content)
                    let needed=note.cell?.cellSize(forBounds:NSRect(x:0,y:0,width:note.bounds.width,height:1024)).height ?? 0
                    XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(noteFrame),context+" privacy note outside viewport")
                    XCTAssertGreaterThanOrEqual(note.bounds.height+2,needed,context+" privacy note clipped")
                    XCTAssertGreaterThanOrEqual(note.visibleRect.height+2,note.bounds.height,context+" privacy note not visible")
                    let previewNoteFrame=reviewedNote.convert(reviewedNote.bounds,to:content)
                    let previewNeeded=reviewedNote.cell?.cellSize(forBounds:NSRect(x:0,y:0,width:reviewedNote.bounds.width,height:1024)).height ?? 0
                    XCTAssertTrue(content.bounds.insetBy(dx:-1,dy:-1).contains(previewNoteFrame),context+" excerpt note outside viewport")
                    XCTAssertGreaterThanOrEqual(reviewedNote.bounds.height+2,previewNeeded,context+" excerpt note clipped")
                    geometry.append(["language":language,"state":state.rawValue,"size":size,"content":rect(content.bounds),
                        "checkbox":rect(share.convert(share.bounds,to:content)),"checkboxNeededWidth":Double(share.intrinsicContentSize.width),
                        "note":rect(noteFrame),"noteNeededHeight":Double(needed),"checkboxOff":share.state == .off,
                        "reviewedCheckbox":rect(reviewed.convert(reviewed.bounds,to:content)),"reviewedOff":reviewed.state == .off,
                        "reviewedNote":rect(previewNoteFrame),"reviewedNoteNeededHeight":Double(previewNeeded)])
                    if let output {try MacTab5UIValidation.render(content,to:output.appendingPathComponent("antigravity-session-\(context).png"))}
                }
            }
        }
        if let output {
            try JSONSerialization.data(withJSONObject:geometry,options:[.prettyPrinted,.sortedKeys]).write(to:output.appendingPathComponent("antigravity-session-layout.json"),options:.atomic)
        }
    }

    @MainActor func testMissingExecutableDoesNotInvokeAnything() {
        let connection = MacAntigravityAcpConnection(changed: {})
        connection.open(executable:"",directory:"")
        XCTAssertEqual(connection.state,.missingExecutable)
    }
}
