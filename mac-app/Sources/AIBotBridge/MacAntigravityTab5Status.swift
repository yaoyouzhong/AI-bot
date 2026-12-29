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
        let titlesOnly: Bool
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
    private var titleLeaseAt: TimeInterval?
    static let maximumAge: TimeInterval = 6

    init(clock: @escaping () -> TimeInterval) { self.clock = clock }

    @discardableResult func enable(owner: Owner?, state: MacAntigravitySessionState, connection: AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard let owner else { clearLocked(); return false }
        self.owner = owner; self.connection = connection; self.state = state; observedAt = clock(); titleLeaseAt = nil; generation &+= 1
        return true
    }

    /// Refresh only existing consent. A new owner, expiry or closed selection
    /// cannot silently re-enable it through a periodic main-window tick.
    @discardableResult func update(owner: Owner?, state: MacAntigravitySessionState, connection: AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        let now = clock()
        validateLocked(owner: owner, now: now)
        guard titleLeaseAt == nil, self.owner != nil, self.state != nil, self.connection === connection else { return false }
        if self.state != state { generation &+= 1; self.state = state }
        observedAt = now
        return true
    }

    func connectedGeneration(owner: Owner?, connection: AnyObject) -> UInt64? {
        lock.lock(); defer { lock.unlock() }
        validateLocked(owner:owner,now:clock())
        guard titleLeaseAt == nil, self.owner != nil, self.connection === connection, state == .connected else { return nil }
        return generation
    }

    // Keep only the existing local browser's liveness, never a read capability.
    // Neither expiry is refreshed here. Invalidate every previously built frame.
    func detachTitles(owner: Owner, connection: AnyObject, lastLease: TimeInterval) -> Bool {
        lock.lock(); defer { lock.unlock() }
        let now = clock()
        validateLocked(owner: owner, now: now)
        guard titleLeaseAt == nil, self.connection === connection, state == .connected,
              (0..<Self.maximumAge).contains(now - lastLease) else { return false }
        titleLeaseAt = lastLease
        generation &+= 1
        return true
    }

    func holdsTitles(owner: Owner?, connection: AnyObject) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard titleLeaseAt != nil, self.connection === connection else { return false }
        validateLocked(owner: owner, now: clock())
        return titleLeaseAt != nil
    }

    func dropTitles() {
        lock.lock(); defer { lock.unlock() }
        if titleLeaseAt != nil { clearLocked() }
    }

    func access(owner: @autoclosure () -> Owner?) -> Access {
        lock.lock(); defer { lock.unlock() }
        if self.owner != nil { validateLocked(owner: owner(), now: clock()) }
        return Access(generation: generation, state: state, titlesOnly: titleLeaseAt != nil)
    }

    func revoke() { lock.lock(); defer { lock.unlock() }; clearLocked() }

    private func validateLocked(owner: Owner?, now: TimeInterval) {
        guard self.owner != nil else { return }
        let age = now - observedAt
        if owner != self.owner || !age.isFinite || age < 0 || age >= Self.maximumAge ||
            titleLeaseAt.map({ !(0..<Self.maximumAge).contains(now - $0) }) == true { clearLocked() }
    }
    private func clearLocked() {
        if owner != nil || state != nil { generation &+= 1 }
        owner = nil; connection = nil; state = nil; observedAt = -.infinity; titleLeaseAt = nil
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
