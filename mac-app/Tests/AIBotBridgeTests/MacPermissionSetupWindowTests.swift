import AppKit
import AVFoundation
import Speech
import XCTest
@testable import AIBotBridge

final class MacPermissionSetupWindowTests: XCTestCase {
    // Use the same voice RPC handler and permission window as a paired TAB5.
    // Only OS authorization, recognition and opening System Settings are
    // substituted; no system consent, microphone or device is touched.
    @MainActor private final class VoiceRepairFixture {
        typealias Step = MacPermissionSetup.Step
        typealias State = MacPermissionSetup.State
        var speech: SFSpeechRecognizerAuthorizationStatus = .authorized
        var microphone: AVAuthorizationStatus = .authorized
        var starts: [String] = []
        var guides: [[Step]] = []
        var requests: [Step] = []
        var prompts = 0
        var feeds = 0
        let task = UUID().uuidString.lowercased()
        lazy var controller = MacPermissionSetupWindow(readState: { [unowned self] step in
            if step == .speech { return self.speech == .authorized ? .allowed : .settings }
            if step == .microphone { return self.microphone == .authorized ? .allowed : .settings }
            return .settings
        }, request: { [unowned self] step, _ in
            self.requests.append(step)
            // The simulated Settings window does not grant access by itself.
        })
        lazy var voice: MacTab5Voice = {
            let voice = MacTab5Voice(backend: .init(start: { [unowned self] source, _ in self.starts.append(source) },
                feed: { [unowned self] _ in self.feeds += 1 }, finish: {}, cancel: {},
                blockedPermissions: { [unowned self] source in
                    MacTab5Speech.blockedPermissions(source: source, speech: self.speech, microphone: self.microphone)
                }, preparePermission: { [unowned self] _, _, _ in self.prompts += 1; return false }))
            voice.onPermissionRepair = { [unowned self] steps in
                self.guides.append(steps)
                self.controller.openVoiceRepair(steps: steps)
            }
            return voice
        }()
        func start(_ source: String) -> MacTab5RPCResult {
            voice.handle(["op": "start", "taskId": task, "session": "fixture", "source": source], device: "fixture")
        }
        func poll(_ result: MacTab5RPCResult) throws -> MacTab5RPCResult {
            voice.handle(["op": "poll", "voiceId": try XCTUnwrap(result.body["voiceId"] as? String), "session": "fixture"], device: "fixture")
        }
        func view<T: NSView>(_ id: String) throws -> T {
            func find(_ view: NSView) -> NSView? {
                if view.identifier?.rawValue == id { return view }
                return view.subviews.lazy.compactMap { find($0) }.first
            }
            return try XCTUnwrap(find(try XCTUnwrap(controller.window?.contentView)) as? T)
        }
        func assertBlocked(_ result: MacTab5RPCResult, steps: [Step], message: String) throws {
            XCTAssertEqual(result.status, 200)
            XCTAssertEqual(result.body["state"] as? String, "error")
            XCTAssertEqual(result.body["message"] as? String, message)
            XCTAssertEqual(result.body["ready"] as? Bool, false)
            XCTAssertEqual(result.body["canInsert"] as? Bool, false)
            XCTAssertEqual(result.body["text"] as? String, "")
            XCTAssertTrue(starts.isEmpty)
            XCTAssertEqual(prompts, 0)
            let earlyAudio: [String: Any] = ["op": "audio", "voiceId": try XCTUnwrap(result.body["voiceId"] as? String),
                "session": "fixture", "seq": 0, "pcm": Data(repeating: 0, count: 640).base64EncodedString()]
            let ignored = voice.handle(earlyAudio, device: "fixture")
            XCTAssertEqual(ignored.body["state"] as? String, "error")
            XCTAssertEqual(ignored.body["canInsert"] as? Bool, false)
            XCTAssertEqual(feeds, 0)
            XCTAssertEqual(guides.last, steps)
            XCTAssertTrue(controller.isVoiceRepair)
            let window = try XCTUnwrap(controller.window)
            XCTAssertTrue(window.isVisible)
            XCTAssertEqual(window.title, "AI-bot · 系统授权")
            let subtitle: NSTextField = try view("permission-subtitle")
            XCTAssertTrue(subtitle.stringValue.contains("回到 TAB5 重新点击麦克风"))
            XCTAssertTrue(subtitle.stringValue.contains("不会自动开始录音"))
            for step in Step.allCases {
                let status: NSTextField = try view("permission-status-\(step)")
                XCTAssertEqual(status.isHiddenOrHasHiddenAncestor, !steps.contains(step))
                if steps.contains(step) {
                    let button: NSButton = try view("permission-\(step)")
                    XCTAssertEqual(status.stringValue, "请在系统设置中确认")
                    XCTAssertEqual(button.title, "打开系统设置…")
                    XCTAssertTrue(button.isEnabled && !button.isHiddenOrHasHiddenAncestor)
                }
            }
            let close: NSButton = try view("permission-close")
            XCTAssertEqual(close.title, "稍后完成")
        }
        func checkPreview() throws {
            let window = try XCTUnwrap(controller.window)
            let content = try XCTUnwrap(window.contentView)
            let preview = FileManager.default.temporaryDirectory.appendingPathComponent("aibot-voice-repair-" + UUID().uuidString)
            try FileManager.default.createDirectory(at: preview, withIntermediateDirectories: true)
            print("Voice permission preview: \(preview.path)")
            for height in [CGFloat(650), CGFloat(470)] {
                window.setContentSize(NSSize(width: 680, height: height))
                content.layoutSubtreeIfNeeded()
                let rep = try XCTUnwrap(content.bitmapImageRepForCachingDisplay(in: content.bounds))
                content.effectiveAppearance.performAsCurrentDrawingAppearance { content.cacheDisplay(in: content.bounds, to: rep) }
                XCTAssertGreaterThan(rep.pixelsWide, 0)
                XCTAssertGreaterThan(rep.pixelsHigh, 0)
                let png = try XCTUnwrap(rep.representation(using: .png, properties: [:]))
                try png.write(to: preview.appendingPathComponent("system-permissions-\(Int(height)).png"))
                for step in guides.last ?? [] {
                    let button: NSButton = try view("permission-\(step)")
                    XCTAssertGreaterThanOrEqual(button.bounds.height, 32)
                    XCTAssertGreaterThanOrEqual(button.bounds.width, button.fittingSize.width - 1)
                    XCTAssertTrue(content.bounds.contains(button.convert(button.bounds, to: content)))
                }
                let close: NSButton = try view("permission-close")
                XCTAssertGreaterThanOrEqual(close.bounds.height, 32)
                XCTAssertTrue(content.bounds.contains(close.convert(close.bounds, to: content)))
            }
        }
    }

    @MainActor private func withVoiceRepairFixture(_ run: (VoiceRepairFixture) async throws -> Void) async throws {
        _ = NSApplication.shared
        let priorPolicy = NSApp.activationPolicy()
        if priorPolicy != .prohibited { XCTAssertTrue(NSApp.setActivationPolicy(.prohibited)) }
        let fixture = VoiceRepairFixture()
        let window = try XCTUnwrap(fixture.controller.window)
        window.alphaValue = 0
        defer {
            fixture.voice.stop()
            window.close()
            if priorPolicy != .prohibited { NSApp.setActivationPolicy(priorPolicy) }
        }
        try await run(fixture)
    }

    @MainActor func testMacMicrophoneDeniedOrRestrictedRepairsOnlyMicrophoneAndPreservesDraft() async throws {
        for status in [AVAuthorizationStatus.denied, .restricted] {
            try await withVoiceRepairFixture { fixture in
                fixture.microphone = status
                let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
                defer { try? FileManager.default.removeItem(at: root) }
                let codex = MacTab5Codex(store: MacTab5PrivateStore(root: root, key: { Data(repeating: 7, count: 32) }),
                    enabled: { true }, call: { _, _ in ["data": []] })
                let draft = "待发送的原草稿"
                let image = UUID().uuidString.lowercased()
                let png = try XCTUnwrap(Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8S0AAAAASUVORK5CYII="))
                XCTAssertEqual(codex.photos.upload(["taskId": fixture.task, "requestId": image], bytes: png, device: "fixture").status, 200)
                let save: [String: Any] = ["op": "draft-save", "taskId": fixture.task, "requestId": UUID().uuidString, "message": draft, "images": [image]]
                XCTAssertEqual(codex.handle(save, device: "fixture").status, 200)
                let result = fixture.start("pc")
                try fixture.assertBlocked(result, steps: [.microphone], message: "请在 Mac 补办麦克风权限后重试")
                try fixture.checkPreview()
                let load: [String: Any] = ["op": "draft-load", "taskId": fixture.task, "requestId": UUID().uuidString]
                XCTAssertEqual(codex.handle(load, device: "fixture").status, 200)
                let restored = try XCTUnwrap(codex.snapshot(device: "fixture")?["draftView"] as? [String: Any])
                XCTAssertEqual(restored["text"] as? String, draft)
                XCTAssertEqual(restored["images"] as? [String], [image])
                XCTAssertEqual(try codex.photos.inputs([image], device: "fixture", task: fixture.task).first?["url"] as? String,
                               "data:image/png;base64," + png.base64EncodedString())
            }
        }
    }

    @MainActor func testMacMicrophoneSpeechDeniedOrRestrictedRepairsOnlySpeech() async throws {
        for status in [SFSpeechRecognizerAuthorizationStatus.denied, .restricted] {
            try await withVoiceRepairFixture { fixture in
                fixture.speech = status
                try fixture.assertBlocked(fixture.start("pc"), steps: [.speech], message: "请在 Mac 补办语音识别权限后重试")
            }
        }
    }

    @MainActor func testTab5MicrophoneSpeechDeniedOrRestrictedDoesNotAskForMacMicrophone() async throws {
        for status in [SFSpeechRecognizerAuthorizationStatus.denied, .restricted] {
            try await withVoiceRepairFixture { fixture in
                fixture.speech = status
                fixture.microphone = .denied
                try fixture.assertBlocked(fixture.start("tab5"), steps: [.speech], message: "请在 Mac 补办语音识别权限后重试")
            }
        }
    }

    @MainActor func testTab5MicrophoneStartsWhenSpeechAllowedDespiteMacMicrophoneDenial() async throws {
        try await withVoiceRepairFixture { fixture in
            fixture.microphone = .denied
            let result = fixture.start("tab5")
            XCTAssertEqual(result.status, 200)
            XCTAssertEqual(result.body["state"] as? String, "recording")
            XCTAssertEqual(result.body["ready"] as? Bool, true)
            XCTAssertEqual(fixture.starts, ["tab5"])
            XCTAssertTrue(fixture.guides.isEmpty)
            XCTAssertFalse(try XCTUnwrap(fixture.controller.window).isVisible)
            var audio: [String: Any] = ["op": "audio", "voiceId": try XCTUnwrap(result.body["voiceId"] as? String), "session": "fixture"]
            audio["seq"] = 0; audio["pcm"] = Data(repeating: 0, count: 640).base64EncodedString()
            XCTAssertEqual(fixture.voice.handle(audio, device: "fixture").status, 200)
            XCTAssertEqual(fixture.feeds, 1)
        }
    }

    @MainActor func testVoiceRepairCloseAndGrantRequireExplicitNextClick() async throws {
        try await withVoiceRepairFixture { fixture in
            fixture.speech = .denied
            fixture.microphone = .restricted
            let first = fixture.start("pc")
            try fixture.assertBlocked(first, steps: [.speech, .microphone], message: "请在 Mac 补办语音识别和麦克风权限后重试")
            try fixture.checkPreview()
            let close: NSButton = try fixture.view("permission-close")
            close.performClick(nil)
            XCTAssertFalse(try XCTUnwrap(fixture.controller.window).isVisible)
            XCTAssertEqual(try fixture.poll(first).body["state"] as? String, "error")

            let second = fixture.start("pc")
            try fixture.assertBlocked(second, steps: [.speech, .microphone], message: "请在 Mac 补办语音识别和麦克风权限后重试")
            XCTAssertEqual(fixture.guides.count, 2)
            let settings: NSButton = try fixture.view("permission-speech")
            settings.performClick(nil)
            for _ in 0..<100 where fixture.requests.isEmpty { try await Task.sleep(for: .milliseconds(10)) }
            XCTAssertEqual(fixture.requests, [.speech])
            XCTAssertEqual(try fixture.poll(second).body["state"] as? String, "error")
            fixture.speech = .authorized; fixture.microphone = .authorized
            let speechStatus: NSTextField = try fixture.view("permission-status-speech")
            let micStatus: NSTextField = try fixture.view("permission-status-microphone")
            for _ in 0..<150 {
                if speechStatus.stringValue == "已授权", micStatus.stringValue == "已授权" { break }
                try await Task.sleep(for: .milliseconds(20))
            }
            XCTAssertEqual(speechStatus.stringValue, "已授权")
            XCTAssertEqual(micStatus.stringValue, "已授权")
            XCTAssertEqual(close.title, "完成")
            XCTAssertTrue(fixture.starts.isEmpty)
            XCTAssertEqual(try fixture.poll(second).body["state"] as? String, "error")
            close.performClick(nil)
            XCTAssertFalse(try XCTUnwrap(fixture.controller.window).isVisible)
            XCTAssertTrue(fixture.starts.isEmpty)

            let third = fixture.start("pc")
            XCTAssertEqual(third.body["state"] as? String, "recording")
            XCTAssertEqual(third.body["ready"] as? Bool, true)
            XCTAssertEqual(fixture.starts, ["pc"])
            XCTAssertEqual(fixture.guides.count, 2)
        }
    }

    @MainActor func testInitialGuideOffersNotificationsAfterAccessibilityFollowUpWithoutWaiting() async throws {
        typealias Step = MacPermissionSetup.Step
        typealias State = MacPermissionSetup.State
        _ = NSApplication.shared
        let priorPolicy = NSApp.activationPolicy()
        if priorPolicy != .prohibited, !NSApp.setActivationPolicy(.prohibited) {
            throw XCTSkip("The test process cannot disable window activation")
        }
        defer { if priorPolicy != .prohibited { NSApp.setActivationPolicy(priorPolicy) } }

        var states: [Step: State] = [.notifications: .request, .systemEvents: .request, .accessibility: .settings]
        var sequence: [Step] = []
        var idleCount = 0
        var notificationDecision: CheckedContinuation<Void, Never>?
        let controller = MacPermissionSetupWindow(readState: { states[$0] ?? .unused }, request: { step, state in
            sequence.append(step)
            if step == .accessibility, state == .settings { return }
            if step == .notifications {
                await withCheckedContinuation { notificationDecision = $0 }
            }
            states[step] = .allowed
        })
        controller.onIdle = { idleCount += 1 }
        let window = try XCTUnwrap(controller.window)
        window.alphaValue = 0
        defer { notificationDecision?.resume(); window.close() }
        controller.open(initial: states, steps: [.notifications, .systemEvents, .accessibility], mode: .upgrade)
        for _ in 0..<100 where idleCount == 0 { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(sequence, [.systemEvents, .accessibility])
        XCTAssertEqual(idleCount, 1)
        XCTAssertNil(notificationDecision)

        states[.accessibility] = .request
        XCTAssertTrue(controller.resumeIfOpen())
        for _ in 0..<100 where notificationDecision == nil { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(sequence, [.systemEvents, .accessibility, .accessibility, .notifications])
        XCTAssertEqual(idleCount, 2)
        XCTAssertNotNil(notificationDecision)
        let finished = notificationDecision
        notificationDecision = nil
        finished?.resume()
    }

    @MainActor func testNotificationWaitDoesNotBlockSystemEvents() async throws {
        typealias Step = MacPermissionSetup.Step
        typealias State = MacPermissionSetup.State
        _ = NSApplication.shared
        let priorPolicy = NSApp.activationPolicy()
        if priorPolicy != .prohibited, !NSApp.setActivationPolicy(.prohibited) {
            throw XCTSkip("The test process cannot disable window activation")
        }
        defer { if priorPolicy != .prohibited { NSApp.setActivationPolicy(priorPolicy) } }

        var states: [Step: State] = [.notifications: .request, .systemEvents: .request]
        var notificationDecision: CheckedContinuation<Void, Never>?
        var requests: [Step] = []
        let controller = MacPermissionSetupWindow(readState: { states[$0] ?? .unused }, request: { step, _ in
            requests.append(step)
            if step == .notifications {
                await withCheckedContinuation { notificationDecision = $0 }
            }
            states[step] = .allowed
        })
        let window = try XCTUnwrap(controller.window)
        defer {
            notificationDecision?.resume()
            window.close()
        }
        func find(_ view: NSView, id: String) -> NSView? {
            if view.identifier?.rawValue == id { return view }
            return view.subviews.lazy.compactMap { find($0, id: id) }.first
        }
        let content = try XCTUnwrap(window.contentView)
        let notifications = try XCTUnwrap(find(content, id: "permission-notifications") as? NSButton)
        let settings = try XCTUnwrap(find(content, id: "permission-notification-settings") as? NSButton)
        let systemEvents = try XCTUnwrap(find(content, id: "permission-systemEvents") as? NSButton)
        let notificationStatus = try XCTUnwrap(find(content, id: "permission-status-notifications") as? NSTextField)
        controller.configurePresentation(mode: .upgrade, steps: [.notifications, .systemEvents])
        controller.display(states)
        window.alphaValue = 0
        window.orderFrontRegardless()
        notifications.performClick(nil)
        for _ in 0..<100 where notificationDecision == nil { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(requests, [.notifications])
        XCTAssertEqual(notificationStatus.stringValue, "请到右上角确认")
        XCTAssertTrue(settings.isEnabled && !settings.isHidden)
        XCTAssertTrue(systemEvents.isEnabled)

        systemEvents.performClick(nil)
        for _ in 0..<100 where !systemEvents.isHidden { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertEqual(requests, [.notifications, .systemEvents])
        XCTAssertNotNil(notificationDecision)
        XCTAssertEqual(notificationStatus.stringValue, "请到右上角确认")
        let finished = notificationDecision
        notificationDecision = nil
        finished?.resume()
    }

    @MainActor func testReturnsToSameWindowAndRefreshesAfterAccessibilityApproval() async throws {
        typealias State = MacPermissionSetup.State
        _ = NSApplication.shared
        let priorPolicy = NSApp.activationPolicy()
        if priorPolicy != .prohibited {
            guard NSApp.setActivationPolicy(.prohibited) else {
                throw XCTSkip("The test process cannot disable window activation")
            }
        }
        defer {
            if priorPolicy != .prohibited { NSApp.setActivationPolicy(priorPolicy) }
        }

        var accessibility = State.settings
        var requests: [State] = []
        let controller = MacPermissionSetupWindow(readState: {
            $0 == .accessibility ? accessibility : .allowed
        }, request: { step, state in
            if step == .accessibility { requests.append(state) }
        })
        let window = try XCTUnwrap(controller.window)
        let content = try XCTUnwrap(window.contentView)
        func descendants(_ view: NSView) -> [NSView] {
            [view] + view.subviews.flatMap(descendants)
        }
        let views = descendants(content)
        let button = try XCTUnwrap(views.first { $0.identifier?.rawValue == "permission-accessibility" } as? NSButton)
        let status = try XCTUnwrap(views.first { $0.identifier?.rawValue == "permission-status-accessibility" } as? NSTextField)
        func waitUntil(_ condition: () -> Bool) async throws {
            for _ in 0..<100 {
                if condition() { return }
                try await Task.sleep(for: .milliseconds(20))
            }
            XCTFail("Expected the permission window to update")
        }

        controller.configurePresentation(mode: .upgrade, steps: [.accessibility])
        controller.display([.accessibility: .settings])
        XCTAssertFalse(controller.resumeIfOpen())
        window.alphaValue = 0
        window.orderFrontRegardless()
        defer { if window.isVisible { window.close() } }
        XCTAssertTrue(window.isVisible)
        button.performClick(nil)
        try await waitUntil { requests == [.settings] && button.isEnabled }
        XCTAssertEqual(status.stringValue, "当前 App 未授权")

        // Keep the same checklist pending while the simulated system sheet is in use.
        // Native acceptance can exercise a real-time wait with this isolated fixture.
        if ProcessInfo.processInfo.environment["AIBOT_TEST_SLOW_PERMISSION_APPROVAL"] == "1" {
            try await Task.sleep(for: .seconds(35))
        }
        XCTAssertTrue(window.isVisible)
        XCTAssertEqual(requests, [.settings])

        accessibility = .allowed
        XCTAssertTrue(controller.resumeIfOpen())
        XCTAssertTrue(controller.window === window)
        try await waitUntil { status.stringValue == "已授权" }
        XCTAssertTrue(button.isHidden)
        XCTAssertEqual(requests, [.settings])
        window.close()
        XCTAssertFalse(controller.resumeIfOpen())
    }
}
