import Foundation

/// Ephemeral, status-only consent for the single locally created ACP connection.
/// A distinct registration revision invalidates consent even after a disable /
/// re-enable; no identity, credentials or connection contents enter the wire.
final class MacAntigravityTab5Status {
    struct Owner: Equatable {
        let registration: String
        let device: String
        let revision: UInt64
    }
    struct Access {
        let generation: UInt64
        let state: MacAntigravitySessionState?
        var wire: [String:String]? {
            state.map { ["scope":"owned_cli_acp","state":$0.publicationValue] }
        }
    }
    private let clock: () -> TimeInterval
    private let lock = NSLock()
    private var owner: Owner?
    private var connection: AnyObject?
    private var state: MacAntigravitySessionState?
    private var generation: UInt64 = 0
    private var observedAt: TimeInterval = -.infinity
    static let maximumAge: TimeInterval = 6

    init(clock: @escaping () -> TimeInterval) { self.clock = clock }

    @discardableResult func enable(owner: Owner?, state: MacAntigravitySessionState, connection: AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard let owner else { clearLocked(); return false }
        self.owner = owner; self.connection = connection; self.state = state; observedAt = clock(); generation &+= 1
        return true
    }

    /// Refresh only existing consent. A new owner, expiry or closed selection
    /// cannot silently re-enable it through a periodic main-window tick.
    @discardableResult func update(owner: Owner?, state: MacAntigravitySessionState, connection: AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        let now = clock()
        validateLocked(owner: owner, now: now)
        guard self.owner != nil, self.state != nil, self.connection === connection else { return false }
        if self.state != state { generation &+= 1; self.state = state }
        observedAt = now
        return true
    }

    func connectedGeneration(owner: Owner?, connection: AnyObject) -> UInt64? {
        lock.lock(); defer { lock.unlock() }
        validateLocked(owner:owner,now:clock())
        guard self.owner != nil, self.connection === connection, state == .connected else { return nil }
        return generation
    }

    func access(owner: @autoclosure () -> Owner?) -> Access {
        lock.lock(); defer { lock.unlock() }
        if self.owner != nil { validateLocked(owner: owner(), now: clock()) }
        return Access(generation: generation, state: state)
    }

    func revoke() { lock.lock(); defer { lock.unlock() }; clearLocked() }

    private func validateLocked(owner: Owner?, now: TimeInterval) {
        guard self.owner != nil else { return }
        let age = now - observedAt
        if owner != self.owner || !age.isFinite || age < 0 || age >= Self.maximumAge { clearLocked() }
    }
    private func clearLocked() {
        if owner != nil || state != nil { generation &+= 1 }
        owner = nil; connection = nil; state = nil; observedAt = -.infinity
    }
}

extension MacAntigravitySessionState {
    var publicationValue: String {
        switch self {
        case .missingExecutable: return "missing_executable"
        case .missingWorkspace: return "missing_workspace"
        case .loginRequired: return "login_required"
        case .idle: return "idle"
        case .connecting: return "connecting"
        case .connected: return "connected"
        case .incompatible: return "incompatible"
        case .unavailable: return "unavailable"
        case .disconnected: return "disconnected"
        }
    }
}
