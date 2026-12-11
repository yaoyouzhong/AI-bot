import AppKit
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
