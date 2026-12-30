import Foundation
import CryptoKit
import Darwin

// Match the existing display interruption and its integer clock in MacDisplayPolicy.
private func codexCompletionVisible(_ completedAt: Int64, at now: Date) -> Bool {
    Int64(now.timeIntervalSince1970) - completedAt < 12
}

// Metadata only: never persist conversation text or credentials.
struct MacActivityTotals {
    var codex = ToolState(state: "offline", ageSeconds: nil)
    var claude = ToolState(state: "offline", ageSeconds: nil)
    var gemini: ToolState?
    var codexOnline: Bool?
    var claudeOnline: Bool?
    var claudeTerminalIdle = false
    var domestic: MacDomesticActivity? = nil
}
struct MacProviderActivity: Codable {
    var tokensToday: Int64
    var lastActivity: Int64
}

struct MacDomesticActivity: Codable {
    var activeProvider: String
    var state: String
    var needsInput: Bool
    var tokensToday: Int64
    var providers: [String: MacProviderActivity]? = nil
}

// Disk enumeration/parsing can take seconds for an active large session.
// Never make UI, Apple Events or transport snapshots wait for that scan.
final class MacActivitySampler {
    private let lock = NSLock()
    private let queue: DispatchQueue
    private let gemini: MacGeminiSampler?
    private let scan: (Date) -> MacActivityTotals
    private var latest = MacActivityTotals(codex: ToolState(state: "unknown", ageSeconds: nil),
                                           claude: ToolState(state: "unknown", ageSeconds: nil))
    private var sampledAt: Date?
    private var nextScan = Date.distantPast
    private var scanning = false

    init(queue: DispatchQueue = DispatchQueue(label: "AI-bot.activity-sampling", qos: .utility),
         gemini: MacGeminiSampler? = nil, detectClients: Bool = false, scan: ((Date) -> MacActivityTotals)? = nil) {
        self.queue = queue
        self.gemini = gemini
        let metadata = MacActivityMetadata()
        self.scan = scan ?? { now in
            var result = metadata.capture(now: now)
            if detectClients {
                (result.codexOnline, result.claudeOnline) = MacDesktopPresence.capture()
                if result.claudeTerminalIdle { result.claudeOnline = true }
            }
            return result
        }
    }

    func capture(now: Date) -> MacActivityTotals {
        lock.lock()
        var value = latest
        if let sampledAt {
            let elapsed = max(0, Int64(now.timeIntervalSince(sampledAt)))
            if let age = value.codex.ageSeconds {
                value.codex.ageSeconds = age + elapsed
                if age + elapsed > 900 && value.codexOnline != true { value.codex.state = "offline" }
            }
            if let age = value.claude.ageSeconds {
                value.claude.ageSeconds = age + elapsed
                if !value.claudeTerminalIdle {
                    value.claude.state = SessionActivityReader.classify(ageSeconds: age + elapsed)
                }
            }
            // An unfinished scan is not evidence that an old task is still active.
            if let gemini = value.gemini, Int64(now.timeIntervalSince1970) - gemini.completionAt >= 8 {
                value.gemini?.completionActive = false
            }
            if elapsed > 30 {
                value.gemini = nil; value.codexOnline = nil; value.claudeOnline = nil
                value.codex.state = "unknown"; value.claude.state = "unknown"
                value.domestic?.state = "unknown"
            }
        }
        // Do not introduce an already-expired log event into the monotonic
        // completion sequence. Signals preserves events it has seen before.
        if value.codex.completionAt > 0, !codexCompletionVisible(value.codex.completionAt, at: now) {
            value.codex.completionAt = 0
        }
        let shouldScan = !scanning && now >= nextScan
        if shouldScan { scanning = true; nextScan = now.addingTimeInterval(5) }
        lock.unlock()
        if shouldScan {
            queue.async { [self] in
                let result = scan(now)
                lock.lock()
                latest = result; sampledAt = now; scanning = false
                lock.unlock()
            }
        }
        if let gemini { value.gemini = gemini.read(now: now) }
        return value
    }
}

final class MacActivitySignals {
    let claudeIdentity = MacClaudeIdentity()
    private let lock = NSLock()
    private var states: [String: (String, Date)] = [:]
    private var attention: [String: Date] = [:]
    private var completedAt: Int64 = 0
    private var acknowledged: Int64 = 0
    private var baselineLoaded = false
    @discardableResult func record(agent: String, event: String, message: String = "", now: Date = Date()) -> Bool {
        guard ["claude", "codex"].contains(agent) else { return false }
        if agent == "claude" { claudeIdentity.invalidate() }
        lock.lock(); defer { lock.unlock() }
        if event == "PermissionRequest" || event == "Elicitation" || event == "Notification" && ["permission", "approve", "approval"].contains(where: { message.lowercased().contains($0) }) {
            attention[agent] = now; return true
        }
        if agent == "codex", event == "TaskComplete" {
            completedAt = Int64(now.timeIntervalSince1970); states[agent] = ("idle", now); attention[agent] = nil; return true
        }
        if agent == "claude", event == "Stop" {
            // Stop is emitted before other hooks can resume the same turn.
            // Keep pending attention and mark the lifecycle unconfirmed.
            states[agent] = ("unknown", now); return true
        }
        let working = ["UserPromptSubmit", "PreToolUse", "PostToolUse", "SubagentStart", "SubagentStop", "PreCompact", "PostCompact", "WorktreeCreate"].contains(event)
        guard working || ["Stop", "SessionStart", "SessionEnd"].contains(event) else { return false }
        states[agent] = (working ? "working" : "idle", now)
        // A legacy Claude Stop or subagent hook has no turn identity and cannot
        // prove the user's pending question or authorization was resolved.
        if agent != "claude" || ["UserPromptSubmit", "SessionEnd"].contains(event) { attention[agent] = nil }
        if agent == "codex", working { acknowledged = max(acknowledged, completedAt) }
        return true
    }
    // Only overlay a provider observation when the explicit client hook is
    // newer than that provider's log; old cached providers cannot steal it.
    func recentClaudeState(after epoch: Int64, now: Date) -> (state: String, needsInput: Bool)? {
        lock.lock(); defer { lock.unlock() }
        if let attentionAt = attention["claude"], Int64(attentionAt.timeIntervalSince1970) > epoch,
           (0..<300).contains(now.timeIntervalSince(attentionAt)) { return ("working", true) }
        guard let state = states["claude"], Int64(state.1.timeIntervalSince1970) > epoch,
              (0..<(state.0 == "working" ? 600.0 : 60.0)).contains(now.timeIntervalSince(state.1)) else { return nil }
        return (state.0, false)
    }
    func acknowledge() { claudeIdentity.acknowledge(); lock.lock(); acknowledged = max(acknowledged, completedAt); lock.unlock() }
    func apply(_ agent: String, raw: ToolState, now: Date) -> ToolState {
        if agent == "claude", let selected = claudeIdentity.selection(now:now) {
            var result = selected.tool; result.tokensToday = raw.tokensToday
            result.ageSeconds = max(0,Int64(now.timeIntervalSince(selected.activity))); return result
        }
        lock.lock(); defer { lock.unlock() }
        var result = raw
        if agent == "codex" {
            if !baselineLoaded { baselineLoaded=true; if completedAt==0 { acknowledged=raw.completionAt } }
            completedAt = max(completedAt, raw.completionAt)
            result.completionAt = completedAt; result.completionSequence = completedAt
            result.completionActive = completedAt > acknowledged
            if let state = states[agent], state.0 == "working", Int64(state.1.timeIntervalSince1970) >= completedAt { acknowledged = completedAt; result.completionActive = false }
            if raw.state == "working", let age = raw.ageSeconds, Int64(now.timeIntervalSince1970) - age > completedAt { acknowledged = completedAt; result.completionActive = false }
        }
        if let state = states[agent], (0..<(state.0 == "working" ? 600.0 : 60.0)).contains(now.timeIntervalSince(state.1)) { result = withState(result, state.0); result.ageSeconds = max(0, Int64(now.timeIntervalSince(state.1))) }
        if let at = attention[agent] { result.needsInput = (0..<300).contains(now.timeIntervalSince(at)) }
        return result
    }
    private func withState(_ value: ToolState, _ state: String) -> ToolState {
        ToolState(state: state, ageSeconds: value.ageSeconds, needsInput: value.needsInput,
                  completionActive: value.completionActive, completionSequence: value.completionSequence,
                  completionAt: value.completionAt, tokensToday: value.tokensToday)
    }
}

final class MacActivityMetadata {
    private let home: URL
    private let openFile: (URL) throws -> FileHandle
    private let readChunk: (FileHandle, Int) throws -> Data?
    private let uptime: () -> TimeInterval
    init(home: URL = FileManager.default.homeDirectoryForCurrentUser,
         openFile: @escaping (URL) throws -> FileHandle = { try FileHandle(forReadingFrom: $0) },
         readChunk: @escaping (FileHandle, Int) throws -> Data? = { try $0.read(upToCount: $1) },
         uptime: @escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime }) {
        self.home = home; self.openFile = openFile; self.readChunk = readChunk; self.uptime = uptime
    }

    // Identity is obtained from the open file, not just its pathname or mtime.
    private struct FileStamp: Equatable {
        let device: Int32, inode: UInt64, size: UInt64
        let modifiedSeconds: Int64, modifiedNanos: Int64
        let changedSeconds: Int64, changedNanos: Int64
        init(_ handle: FileHandle) throws {
            var info = stat()
            guard fstat(handle.fileDescriptor, &info) == 0 else {
                throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
            }
            try self.init(info)
        }
        private init(_ info: stat) throws {
            guard info.st_mode & mode_t(S_IFMT) == mode_t(S_IFREG), info.st_size >= 0 else {
                throw CocoaError(.fileReadUnknown)
            }
            device = info.st_dev; inode = info.st_ino; size = UInt64(info.st_size)
            modifiedSeconds = Int64(info.st_mtimespec.tv_sec); modifiedNanos = Int64(info.st_mtimespec.tv_nsec)
            changedSeconds = Int64(info.st_ctimespec.tv_sec); changedNanos = Int64(info.st_ctimespec.tv_nsec)
        }
        static func at(_ url: URL) throws -> FileStamp? {
            var info = stat()
            let error = url.withUnsafeFileSystemRepresentation { path -> Int32 in
                guard let path else { return EINVAL }
                return lstat(path, &info) == 0 ? 0 : errno
            }
            guard error == 0 else { throw POSIXError(POSIXErrorCode(rawValue: error) ?? .EIO) }
            guard info.st_mode & mode_t(S_IFMT) == mode_t(S_IFREG) else { return nil }
            return try FileStamp(info)
        }
        func sameFile(as other: FileStamp) -> Bool { device == other.device && inode == other.inode }
        var modified: Date { Date(timeIntervalSince1970: Double(modifiedSeconds) + Double(modifiedNanos) / 1e9) }
    }

    private struct FileValue {
        let stamp: FileStamp
        let day: Date
        let offset: UInt64
        let oversized: Bool
        let fingerprints: [Data]
        var reconcileAt: Date
        var completionRetryAt: Date?
        var confirmedCompletion: Date
        let complete: ParseValue, visible: ParseValue
        func canReuse(at now: Date) -> Bool {
            guard now < visible.recheckAt, now < reconcileAt else { return false }
            guard let completionRetryAt, now >= completionRetryAt else { return true }
            return !codexCompletionVisible(visible.completed, at: now)
        }
    }
    private var cache: [URL: FileValue] = [:]
    private static let scanInterval: TimeInterval = 5
    private var nextScan = Date.distantPast
    private var snapshotDay = Date.distantPast
    private var snapshot = MacActivityTotals()
    // Actual bytes delivered by FileHandle, including the boundary probes.
    private(set) var bytesRead = 0

    func capture(now: Date) -> MacActivityTotals {
        bytesRead = 0
        let day = Calendar.current.startOfDay(for: now)
        guard now >= nextScan || day != snapshotDay else { return snapshot }
        nextScan = now.addingTimeInterval(Self.scanInterval); snapshotDay = day
        let beganAt = uptime()
        let manager = FileManager.default
        let cutoff = min(day, now.addingTimeInterval(-900))
        var usage: [String:Int64] = [:], latest: [String:Date] = [:], newest = Date.distantPast, claudeAt = Date.distantPast, codexState = "offline", completion: Int64 = 0
        var seen = Set<URL>()
        for (path, codex) in [(".claude/projects", false), (".codex/sessions", true)] {
            let root = home.appendingPathComponent(path)
            guard let files = manager.enumerator(at: root, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) else { continue }
            for case let file as URL in files where file.pathExtension == "jsonl" {
                let prior = cache[file].flatMap { $0.day == day ? $0 : nil }
                // A failed open/read is not a successful empty sample. Keep the
                // last observation for this day, and retry from its checkpoint.
                var opened = false
                do {
                    guard let stamp = try FileStamp.at(file), stamp.modified >= cutoff else { continue }
                    seen.insert(file)
                    if let prior, stamp == prior.stamp, prior.canReuse(at: observedTime(now, beganAt: beganAt)) {
                        cache[file] = prior
                    } else {
                        let handle = try openFile(file)
                        opened = true
                        defer { try? handle.close() }
                        var sample = try readFile(handle, prior: prior, day: day, codex: codex, now: now, beganAt: beganAt)
                        // A readable descriptor is not proof the log is still
                        // at this path (for example, the whole tree was moved).
                        guard let current = try FileStamp.at(file) else {
                            cache[file] = nil; continue
                        }
                        // A replacement exists but has not been read yet.
                        // Retry it without publishing the detached handle.
                        guard current.sameFile(as: sample.stamp) else { throw CocoaError(.fileReadUnknown) }
                        let previous = prior.flatMap { $0.stamp.sameFile(as: current) ? $0.confirmedCompletion : nil } ?? .distantPast
                        if sample.confirmedCompletion > previous, current != sample.stamp {
                            let retry = max(now.addingTimeInterval(Self.scanInterval), observedTime(now, beganAt: beganAt))
                            if codexCompletionVisible(Int64(sample.confirmedCompletion.timeIntervalSince1970), at: retry) {
                                sample.completionRetryAt = retry
                            }
                            sample.confirmedCompletion = previous
                            sample.reconcileAt = min(sample.reconcileAt, now.addingTimeInterval(120))
                        }
                        cache[file] = sample
                    }
                } catch {
                    let missing: Bool
                    if opened || Self.pathMissing(error as NSError) {
                        // An open descriptor can outlive its directory entry,
                        // and a rotation can replace it immediately after ENOENT.
                        do { missing = try FileStamp.at(file) == nil }
                        catch { missing = Self.pathMissing(error as NSError) }
                    } else {
                        missing = false
                    }
                    if !missing, let prior, prior.stamp.modified >= cutoff {
                        seen.insert(file)
                        cache[file] = prior
                    } else { cache[file] = nil }
                }
                guard let saved = cache[file], saved.day == day else { continue }
                let value = saved.visible
                for (provider, count) in value.usage { usage[provider, default:0] += count }
                for (provider, date) in value.latest where date >= cutoff {
                    // A token update from an ended task is still useful for
                    // usage, but cannot make an expired session active again.
                    if codex, value.state == "idle", value.eventAt < cutoff { continue }
                    latest[provider] = max(latest[provider] ?? .distantPast, date)
                }
                if codex {
                    // Long-running tasks can emit token updates long after the
                    // start event. Only that same still-running session may
                    // renew its activity time; a completed task cannot.
                    let at = value.state == "working" && value.eventAt != .distantPast
                        ? max(value.eventAt,value.latest["codex"] ?? .distantPast) : value.eventAt
                    if at >= cutoff, at > newest { newest = at; codexState = value.state }
                }
                if !codex, value.clientAt >= cutoff, !file.pathComponents.contains("subagents") {
                    claudeAt = max(claudeAt, value.clientAt)
                }
                if saved.confirmedCompletion >= cutoff {
                    completion = max(completion, Int64(saved.confirmedCompletion.timeIntervalSince1970))
                }
            }
        }
        cache = cache.filter { seen.contains($0.key) }
        func tool(_ provider: String) -> ToolState {
            guard let date = latest[provider] else { return ToolState(state:"offline",ageSeconds:nil,tokensToday:usage[provider] ?? 0) }
            let age = max(0,Int64(now.timeIntervalSince(date)))
            return ToolState(state:SessionActivityReader.classify(ageSeconds:age),ageSeconds:age,tokensToday:usage[provider] ?? 0)
        }
        snapshot = MacActivityTotals(codex:tool("codex"),claude:tool("claude"))
        if claudeAt != .distantPast {
            let age = max(0, Int64(now.timeIntervalSince(claudeAt)))
            snapshot.claude = ToolState(state: SessionActivityReader.classify(ageSeconds: age), ageSeconds: age, tokensToday: usage["claude"] ?? 0)
        }
        snapshot.claudeTerminalIdle = MacClaudeNativeClient.allLiveTerminalsIdle(config: home.appendingPathComponent(".claude"))
        if snapshot.claudeTerminalIdle { snapshot.claude.state = "idle" }
        if newest != .distantPast { snapshot.codex = ToolState(state: now.timeIntervalSince(newest)>900 && codexState != "working" ? "offline":codexState,ageSeconds:max(0,Int64(now.timeIntervalSince(newest))),completionAt:completion,tokensToday:usage["codex"] ?? 0) }
        if let domestic = latest.filter({ !["claude","codex"].contains($0.key) }).max(by: { $0.value < $1.value }), now.timeIntervalSince(domestic.value) <= 900 {
            let providers = Dictionary(uniqueKeysWithValues: latest.filter { !["claude", "codex"].contains($0.key) && now.timeIntervalSince($0.value) <= 900 }.map { key, date in
                (key, MacProviderActivity(tokensToday: usage[key] ?? 0, lastActivity: Int64(date.timeIntervalSince1970)))
            })
            snapshot.domestic = MacDomesticActivity(activeProvider:domestic.key,state:now.timeIntervalSince(domestic.value)<90 ? "working":"idle",needsInput:false,tokensToday:usage[domestic.key] ?? 0,providers:providers)
        }
        return snapshot
    }
    private static func pathMissing(_ error: NSError) -> Bool {
        if error.domain == NSPOSIXErrorDomain { return error.code == Int(ENOENT) || error.code == Int(ENOTDIR) }
        if error.domain == NSCocoaErrorDomain,
           [CocoaError.fileNoSuchFile.rawValue, CocoaError.fileReadNoSuchFile.rawValue].contains(error.code) { return true }
        if let underlying = error.userInfo[NSUnderlyingErrorKey] as? NSError { return pathMissing(underlying) }
        return false
    }

    private func readExactly(_ handle: FileHandle, count: Int) throws -> Data {
        var result = Data()
        while result.count < count {
            guard let chunk = try readChunk(handle, count - result.count), !chunk.isEmpty else {
                throw CocoaError(.fileReadUnknown)
            }
            bytesRead += chunk.count
            result.append(chunk)
        }
        return result
    }

    private func fingerprints(_ handle: FileHandle, length: UInt64) throws -> [Data] {
        let count = Int(min(64, length)), last = length - UInt64(count)
        return try Set([0, last / 2, last]).sorted().map { offset in
            try handle.seek(toOffset: offset)
            return Data(SHA256.hash(data: try readExactly(handle, count: count)))
        }
    }

    private func observedTime(_ now: Date, beganAt: TimeInterval) -> Date {
        now.addingTimeInterval(max(0, uptime() - beganAt))
    }

    private func readFile(_ handle: FileHandle, prior: FileValue?, day: Date, codex: Bool, now: Date,
                          beganAt: TimeInterval, confirmedThrough: Date? = nil, retryCompletion: Bool = true) throws -> FileValue {
        let stamp = try FileStamp(handle)
        let confirmedBefore = confirmedThrough
            ?? prior.flatMap { $0.stamp.sameFile(as: stamp) ? $0.confirmedCompletion : nil } ?? .distantPast
        var offset: UInt64 = 0, oversized = false
        var complete = ParseValue()
        var reconcileAt = Date.distantFuture
        var resumed: FileValue?
        if let prior, stamp.sameFile(as: prior.stamp), prior.canReuse(at: observedTime(now, beganAt: beganAt)) {
            if stamp == prior.stamp { return prior }
            // Same-inode regrowth can look like an append. Validate the old
            // extent at bounded offsets, then periodically reconcile the whole
            // file: sparse fingerprints alone cannot prove arbitrary bytes unchanged.
            if stamp.size > prior.stamp.size,
               try fingerprints(handle, length: prior.stamp.size) == prior.fingerprints {
                offset = prior.offset; oversized = prior.oversized; complete = prior.complete
                resumed = prior
                reconcileAt = min(prior.reconcileAt, now.addingTimeInterval(120))
            }
        }
        let checkpoints = try fingerprints(handle, length: stamp.size)
        try handle.seek(toOffset: offset)
        var position = offset, pending = Data()
        let dates = LineDates()
        while position < stamp.size {
            let chunk = try readExactly(handle, count: Int(min(65536, stamp.size - position)))
            var start = chunk.startIndex
            while start < chunk.endIndex {
                let newline = chunk[start...].firstIndex(of: 10)
                let end = newline ?? chunk.endIndex
                let part = chunk[start..<end]
                if !oversized {
                    if part.count > 2_000_000 - pending.count {
                        oversized = true; pending.removeAll(keepingCapacity: true)
                    } else {
                        pending.append(contentsOf: part)
                    }
                }
                guard let newline else { break }
                if !oversized { complete.consume(pending, codex: codex, now: now, dates: dates) }
                pending.removeAll(keepingCapacity: true); oversized = false
                start = newline + 1
                offset = position + UInt64(start - chunk.startIndex)
            }
            position += UInt64(chunk.count)
        }

        // A valid unterminated record is visible now, but remains provisional:
        // commit only newline-terminated records to the append checkpoint.
        var visible = complete
        if oversized { offset = stamp.size }
        else if !pending.isEmpty {
            visible.consume(pending, codex: codex, now: now, dates: dates, acceptLifecycle: false)
        }
        let after = try FileStamp(handle)
        if after != stamp {
            // Publish the bounded prefix even while a writer appends. On
            // concurrent growth, revalidate both the scanned extent and any
            // older checkpoint reused by this scan before keeping either.
            var checking = after, verified = false
            for _ in 0..<2 {
                guard checking.size > stamp.size,
                      try fingerprints(handle, length: stamp.size) == checkpoints else {
                    throw CocoaError(.fileReadUnknown)
                }
                if let resumed, try fingerprints(handle, length: resumed.stamp.size) != resumed.fingerprints {
                    throw CocoaError(.fileReadUnknown)
                }
                let confirmed = try FileStamp(handle)
                if confirmed == checking { verified = true; break }
                guard confirmed.size > checking.size else { throw CocoaError(.fileReadUnknown) }
                checking = confirmed
            }
            guard verified else { throw CocoaError(.fileReadUnknown) }
            reconcileAt = min(reconcileAt, now.addingTimeInterval(120))
        }
        let cutoff = min(day, now.addingTimeInterval(-900))
        let observed = observedTime(now, beganAt: beganAt)
        let inDisplayWindow = visible.completedAt >= cutoff && codexCompletionVisible(visible.completed, at: observed)
        if codex, inDisplayWindow, let resumed, visible.completedAt > resumed.visible.completedAt {
            // Completion can trigger an irreversible notification. Check the
            // current lifecycle and identity, not a sparsely validated prefix.
            return try readFile(handle, prior: nil, day: day, codex: codex, now: now, beganAt: beganAt,
                                confirmedThrough: confirmedBefore)
        }
        var completion = visible.completedAt
        var completionRetryAt: Date?
        if completion > confirmedBefore, resumed != nil || after != stamp {
            if inDisplayWindow, resumed == nil, retryCompletion {
                // One immediate retry can use the remainder of the same
                // asynchronous sampling turn instead of losing a UI tick.
                return try readFile(handle, prior: nil, day: day, codex: codex, now: now, beganAt: beganAt,
                                    confirmedThrough: confirmedBefore, retryCompletion: false)
            }
            // Continue publishing verified usage, but only a stable complete
            // scan can confirm a new completion. Only a still-visible event
            // needs a fast retry; history follows the regular reconciliation.
            completion = confirmedBefore
            let retry = max(now.addingTimeInterval(Self.scanInterval), observed)
            if inDisplayWindow, codexCompletionVisible(visible.completed, at: retry) {
                completionRetryAt = retry
            }
        }
        return FileValue(stamp: stamp, day: day, offset: offset, oversized: oversized,
                         fingerprints: checkpoints, reconcileAt: reconcileAt, completionRetryAt: completionRetryAt,
                         confirmedCompletion: completion,
                         complete: complete, visible: visible)
    }

    private final class LineDates {
        let fractional = ISO8601DateFormatter(), plain = ISO8601DateFormatter()
        init() { fractional.formatOptions = [.withInternetDateTime,.withFractionalSeconds] }
    }

    private struct ParseValue {
        var usage: [String:Int64] = [:], latest: [String:Date] = [:]
        var state = "offline", eventAt = Date.distantPast, completedAt = Date.distantPast
        var clientAt = Date.distantPast, subagent = false
        var completed: Int64 { completedAt == .distantPast ? 0 : Int64(completedAt.timeIntervalSince1970) }
        // Only not-yet-eligible future records need reconsideration; expiry of
        // recent activity from yesterday is applied to the aggregates above.
        var recheckAt = Date.distantFuture

        mutating func consume(_ data: Data, codex: Bool, now: Date, dates: LineDates, acceptLifecycle: Bool = true) {
            guard let line = String(data: data, encoding: .utf8),
                  line.contains("usage") || line.contains("session_meta") || line.contains("task_") else { return }
            consume(line, codex: codex, now: now, dates: dates, acceptLifecycle: acceptLifecycle)
        }

        mutating func consume(_ line: String, codex: Bool, now: Date, dates: LineDates, acceptLifecycle: Bool = true) {
            guard let data = line.data(using: .utf8),
                  let root = (try? JSONSerialization.jsonObject(with: data)) as? [String:Any] else { return }
            let payload = root["payload"] as? [String:Any] ?? [:]
            if root["type"] as? String == "session_meta" {
                let source = payload["source"]
                subagent = (source as? [String:Any])?["subagent"] != nil || (source as? String)?.contains("subagent") == true
            }
            guard let stamp = root["timestamp"] as? String,
                  let date = dates.fractional.date(from: stamp) ?? dates.plain.date(from: stamp) else { return }
            guard date <= now.addingTimeInterval(60) else {
                recheckAt = min(recheckAt, date.addingTimeInterval(-60)); return
            }
            let today = Calendar.current.isDate(date, inSameDayAs: now)
            // Midnight resets usage, not a recently active client's identity.
            let recent = today || now.timeIntervalSince(date) <= 900
            if codex {
                if recent, payload["type"] as? String == "token_count", let info = payload["info"] as? [String:Any],
                   let total = info["total_token_usage"] as? [String:Any] {
                    if today { usage["codex"] = max(usage["codex"] ?? 0, (total["total_tokens"] as? NSNumber)?.int64Value ?? 0) }
                    latest["codex"] = max(latest["codex"] ?? .distantPast, date)
                }
                // Keep the last lifecycle event even on a fresh scan: an old
                // start may be renewed by this session's recent token event.
                if acceptLifecycle, !subagent, let kind = payload["type"] as? String,
                   ["task_started","task_complete","task_aborted"].contains(kind), date >= eventAt {
                    eventAt = date; state = kind == "task_started" ? "working" : "idle"
                    if kind == "task_complete" { completedAt = max(completedAt, date) }
                }
            } else if recent, let message = root["message"] as? [String:Any], let value = message["usage"] as? [String:Any],
                      let model = message["model"] as? String {
                if root["isSidechain"] as? Bool != true, root["type"] == nil || root["type"] as? String == "assistant" {
                    clientAt = max(clientAt, date)
                }
                guard let provider = MacActivityMetadata.provider(model) else { return }
                if today {
                    usage[provider, default:0] += ["input_tokens","output_tokens","cache_creation_input_tokens","cache_read_input_tokens"].reduce(Int64(0)) { $0 + max(0, (value[$1] as? NSNumber)?.int64Value ?? 0) }
                }
                latest[provider] = max(latest[provider] ?? .distantPast, date)
            }
        }
    }

    static func parse(_ lines: [String], codex: Bool, now: Date) -> (usage:[String:Int64],latest:[String:Date],state:String,eventAt:Date,completed:Int64,clientAt:Date) {
        var value = ParseValue()
        let dates = LineDates()
        for line in lines { value.consume(line, codex: codex, now: now, dates: dates) }
        return (value.usage, value.latest, value.state, value.eventAt, value.completed, value.clientAt)
    }
    static func provider(_ name:String)->String? {
        let name=String(name.lowercased().split(separator:"/").last ?? "")
        if name.hasPrefix("claude-"){return "claude"};if name.hasPrefix("qwen"){return "alibaba"};if name.hasPrefix("mimo"){return "xiaomi"}
        if name.hasPrefix("kimi")||name.hasPrefix("moonshot")||name=="k3"{return "kimi"};if name.hasPrefix("minimax")||name.hasPrefix("abab"){return "minimax"};if name.hasPrefix("deepseek"){return "deepseek"};return nil
    }
}
