import XCTest
import Darwin
@testable import AIBotBridge

final class MacGeminiLinkTests: XCTestCase {
    func testOfficialReceiptNeedsExactlyTheTargetAndNoOtherID() {
        let id = UUID()
        XCTAssertEqual(MacGeminiLink.accepted(Data("accepted: \(id.uuidString.lowercased())\n".utf8), conversation:id.uuidString),id)
        for invalid in ["", "sent", UUID().uuidString, id.uuidString + " " + UUID().uuidString,
                        String(repeating:" ",count:4100) + id.uuidString] {
            XCTAssertNil(MacGeminiLink.accepted(Data(invalid.utf8),conversation:id.uuidString))
        }
        XCTAssertFalse(MacGeminiLink.managed())
    }

    func testSignedSocketHandshakeAndFinalRevocation() throws {
        let folder = URL(fileURLWithPath:"/private/tmp/\(UUID().uuidString)")
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        defer { try? FileManager.default.removeItem(at:folder) }
        let file = folder.appendingPathComponent("link")
        let listener = try MacClaudeLocalSocket.listen(at:file)
        defer { close(listener) }
        let id = UUID().uuidString.lowercased(), text = "测试，请只回复 OK"
        for test in 0...4 {
            let done = expectation(description:"one connection")
            let socket = try MacClaudeLocalSocket(path:file,peerPID:getpid(),until:ProcessInfo.processInfo.systemUptime+2)
            let peer = try MacClaudeLocalSocket(accepting:listener)
            try MacTab5ResidentIPC.verify(peer)
            try MacTab5ResidentIPC.verify(socket)
            DispatchQueue.global().async {
                var calls = 0
                let helper = MacGeminiSidecar(managed:{true}) { args in
                    calls += 1
                    XCTAssertEqual(args,["agentapi","send-message","--as-user","--",id,text])
                    if test == 1 { return .uncertain }
                    if test == 2 { return .notStarted }
                    return .finished(exit:0,acceptedConversation:UUID(uuidString:id))
                }
                try? MacGeminiLink.handle(peer,helper)
                XCTAssertEqual(calls,test >= 3 ? 0 : 1)
                done.fulfill()
            }
            let greeting = try socket.reply(until:ProcessInfo.processInfo.systemUptime+2)
            XCTAssertEqual(greeting["hello"] as? String,"gemini-1")
            var checks = 0
            let result = MacGeminiLink.exchange(socket,id,test == 4 ? " " : text) {
                checks += 1
                return test != 3 || checks < 2
            }
            XCTAssertEqual(result,[.sent,.unknown,.failed,.failed,.failed][test])
            wait(for:[done],timeout:4)
        }
    }
}
