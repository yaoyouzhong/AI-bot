import Foundation

/// One channel per selection epoch. Production has no submitter until an
/// App-managed Mac Sidecar has been verified. There is no CLI fallback.
final class MacGeminiReply {
    enum Receipt { case sent, failed, unknown, offline }
    typealias Submit = (String, String, () -> Bool) -> Receipt
    private let desktop: MacGeminiDesktop?
    private let target: MacGeminiDesktop.Selection?
    private let submit: Submit?
    private let lock = NSLock()
    private var state: String

    init(desktop: MacGeminiDesktop?, target: MacGeminiDesktop.Selection?, submit: Submit?) {
        self.desktop = desktop
        self.target = target
        self.submit = submit
        if let target, desktop != nil, submit != nil {
            state = target.entry.idle && target.lastStep != nil ? "ready" : "busy"
        } else { state = "readonly" }
    }

    static func valid(_ value: Any?) -> Bool {
        guard let text = value as? String, text.utf8.count <= 2000,
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return false }
        return text.unicodeScalars.allSatisfy {
            $0.properties.generalCategory != .control || [9, 10, 13].contains($0.value)
        }
    }

    // Reserve before the HTTP response. No path back to ready, even after a
    // timeout. The provider must recheck the live grant at the final handoff.
    func reserve(_ message: String?, current: @escaping () -> Bool) -> String {
        lock.lock()
        defer { lock.unlock() }
        guard let message, Self.valid(message), state == "ready", let desktop, let target, let submit else { return state }
        state = "pending"
        DispatchQueue.global(qos: .userInitiated).async { [self] in
            var result = "failed"
            defer { lock.lock(); state = result; lock.unlock() }
            // A peer probe may take time. Recheck the grant, project, inode,
            // length, timestamp and idle state immediately before dispatch.
            func ready() -> Bool {
                guard current(), let live = desktop.resolve(target.entry.choice, current: current) else { return false }
                return live.idle && target.entry.matches(live) && current()
            }
            guard ready() else { return }
            switch submit(target.entry.choice.id, message, ready) {
            case .offline: result = "offline"
            case .sent: result = "sent"
            case .failed: break
            case .unknown:
                result = "unknown"
                for attempt in 0...12 {
                    if attempt > 0 { Thread.sleep(forTimeInterval: 0.4) }
                    guard current() else { return }
                    if desktop.confirmed(target, text: message, current: current) {
                        result = "sent"
                        return
                    }
                }
            }
        }
        return state
    }
}
