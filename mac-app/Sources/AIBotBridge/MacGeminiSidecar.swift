import Foundation

// Only for a pre-authenticated, App-managed connection. The app does not
// discover peers, install helpers, launch agentapi or register a Mach service.
// The isolated tests use an anonymous endpoint and an injected client.
@objc protocol MacGeminiSidecarRPC {
    func prepare(_ conversation: String, reply: @escaping (String) -> Void)
    func deliver(_ ticket: String, conversation: String, message: String,
                 reply: @escaping (String, String, Int) -> Void)
}

final class MacGeminiSidecar: NSObject, MacGeminiSidecarRPC {
    // Registration preview only. Never derive a command from the device.
    struct Manifest: Encodable {
        let display_name = "AI-bot · Gemini 会话"
        let command = "/Applications/AIBotBridge.app/Contents/Helpers/AIBotGeminiSidecar"
        let args: [String] = []
        let restart_policy = "always"
    }

    enum Outcome {
        case notStarted
        case finished(exit: Int32, acceptedConversation: UUID?)
        case uncertain
    }
    typealias Runner = ([String]) -> Outcome
    private let run: Runner
    private let managed: () -> Bool
    private let clock: () -> TimeInterval
    private let lock = NSLock()
    private var reserved: (ticket: String, conversation: String, issued: TimeInterval)?

    // A path or an environment variable alone is not proof of a managed peer.
    // Supply a separate live trust check and a typed, local receipt adapter.
    init(managed: @escaping () -> Bool, clock: @escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime },
         run: @escaping Runner) {
        self.managed = managed
        self.clock = clock
        self.run = run
    }

    private static func validID(_ text: String) -> Bool {
        guard let uuid = UUID(uuidString: text) else { return false }
        return uuid.uuidString.lowercased() == text.lowercased() && text != "00000000-0000-0000-0000-000000000000"
    }

    func prepare(_ conversation: String, reply: @escaping (String) -> Void) {
        guard Self.validID(conversation), managed() else { reply(""); return }
        let ticket = UUID().uuidString
        lock.lock()
        reserved = (ticket, conversation, clock())
        lock.unlock()
        reply(ticket)
    }

    func deliver(_ ticket: String, conversation: String, message: String,
                 reply: @escaping (String, String, Int) -> Void) {
        lock.lock()
        let item = reserved
        if item?.ticket == ticket { reserved = nil }
        lock.unlock()
        guard let item, item.ticket == ticket, item.conversation == conversation,
              MacGeminiReply.valid(message), managed(), (0..<2.5).contains(clock() - item.issued) else {
            reply(ticket, conversation, 0)
            return
        }
        // Never use a shell. No raw output, paths or message contents in the receipt.
        let outcome = run(["agentapi", "send-message", "--as-user", "--", conversation, message])
        let result: Int
        switch outcome {
        case .notStarted: result = 0
        case let .finished(0, .some(id)) where id == UUID(uuidString: conversation): result = 1
        default: result = 2
        }
        reply(ticket, conversation, result)
    }

    private final class ResultBox<T> {
        private var value: T?
        private let lock = NSLock()
        private let signal = DispatchSemaphore(value: 0)
        func finish(_ result: T) {
            lock.lock()
            defer { lock.unlock() }
            if value == nil { value = result; signal.signal() }
        }
        func wait(_ seconds: TimeInterval) -> T? {
            guard signal.wait(timeout: .now() + seconds) == .success else { return nil }
            lock.lock()
            defer { lock.unlock() }
            return value
        }
    }

    // Called only on the reply worker. Never retry after dispatch, even when
    // the endpoint disappears before the acknowledgement reaches the bridge.
    static func submitter(connection: NSXPCConnection, timeout: TimeInterval = 16) -> MacGeminiReply.Submit {
        { conversation, message, current in
            guard validID(conversation), MacGeminiReply.valid(message), current() else { return .failed }
            let probe = ResultBox<String>()
            guard let peer = connection.remoteObjectProxyWithErrorHandler({ _ in probe.finish("") })
                    as? MacGeminiSidecarRPC else { return .offline }
            peer.prepare(conversation, reply: probe.finish)
            guard let ticket = probe.wait(1.2), validID(ticket) else { return .offline }
            let answer = ResultBox<MacGeminiReply.Receipt>()
            guard let live = connection.remoteObjectProxyWithErrorHandler({ _ in answer.finish(.unknown) })
                    as? MacGeminiSidecarRPC else { return .offline }
            guard current() else { return .failed }
            live.deliver(ticket, conversation: conversation, message: message) { echo, target, result in
                guard ticket == echo, target == conversation else { answer.finish(.unknown); return }
                answer.finish(result == 1 ? .sent : result == 0 ? .failed : .unknown)
            }
            return answer.wait(timeout) ?? .unknown
        }
    }
}
