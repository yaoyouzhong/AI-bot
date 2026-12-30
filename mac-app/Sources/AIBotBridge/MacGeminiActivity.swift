import Foundation

/// Owned by the serial metadata scanner. Cache event identities, never text.
final class MacGeminiActivity {
    private let desktop: MacGeminiDesktop
    private var started: Date
    private let appRunning: (() -> Bool)?
    struct Focus: Equatable {
        let id: String, directory: String, key: String, title: String?, sampled: Date

        func projection(now: Date, menu: [MacAntigravitySessionChoice], share: String?) -> [String:Any]? {
            guard (0..<10).contains(now.timeIntervalSince(sampled)) else { return nil }
            var value: [String:Any] = ["key":key]
            value["title"] = title
            let matches = menu.indices.filter { menu[$0].id == id && menu[$0].directory == directory }
            if matches.count == 1, let share, MacTab5Protocol.isHex(share, count: 32) {
                value["grant"] = String(share.prefix(16))
                value["row"] = matches[0]
            }
            return value
        }
    }
    private var previousRoot: (id: String, directory: String, key: String)?
    private var watched: MacGeminiDesktop.Entry?

    // A metadata difference is only a hint. Only capture() can grant focus.
    func focusChanged() -> Bool {
        guard let watched else { return false }
        let url = watched.url
        guard MacAntigravityAcp.validLocalDirectory(url.deletingLastPathComponent().path),
              let file = try? FileManager.default.attributesOfItem(atPath: url.path),
              file[.type] as? FileAttributeType == .typeRegular else { return true }
        return file[.systemFileNumber] as? UInt64 != watched.inode ||
            file[.size] as? Int != watched.length ||
            file[.modificationDate] as? Date != watched.choice.updatedAt
    }

    private var observedBusy = Set<String>()
    private enum Phase { case working, done, cancelled }
    private struct Event {
        let step: Int64, date: Date, phase: Phase, prompt: Date?

        func precedes(_ other: Event) -> Bool {
            step < other.step || date < other.date ||
                (step == other.step && phase == .working && other.phase != .working)
        }
    }
    private struct Sample {
        let size: Int, inode: UInt64, date: Date, event: Event
        var pending: Date?
    }
    private var samples = [String: Sample]()
    private var removed = [String: Date]()
    private var emitted = [String: Date]()
    private var completedAt: Int64 = 0, sequence: Int64 = 0
    private let plain = ISO8601DateFormatter()
    private let precise: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    init(desktop: MacGeminiDesktop, started: Date = Date(), appRunning: (() -> Bool)? = nil) {
        self.appRunning = appRunning
        self.desktop = desktop
        self.started = started
    }

    private func tail(_ entry: MacGeminiDesktop.Entry) -> Event? {
        var event: Event?, prompt: Date?
        let ok = desktop.lines(entry, limit: 65536, current: { true }) { row in
            guard let stamp = row["created_at"] as? String, let time = precise.date(from: stamp) ?? plain.date(from: stamp),
                  let step = MacTab5Protocol.integer(row["step_index"]), step >= 0 else { return }
            let cancelled = ["CANCELED", "CANCELLED", "FAILED", "ERROR"].contains(row["status"] as? String ?? "")
            guard cancelled || MacGeminiDesktop.user(row) || row["source"] as? String == "MODEL" else { return }
            let phase: Phase = cancelled ? .cancelled : MacGeminiDesktop.answer(row) ? .done : .working
            let input = MacGeminiDesktop.user(row) ? time : prompt
            let candidate = Event(step: step, date: time, phase: phase, prompt: input)
            if let event, candidate.precedes(event) { return }
            event = candidate
            prompt = phase == .working ? input : nil
        }
        return ok ? event : nil
    }

    func capture(now: Date) -> ToolState {
        watched = nil
        let epoch = Int64(now.timeIntervalSince1970)
        emitted = emitted.filter { now.timeIntervalSince($0.value) < 15 }
        let online = appRunning?()
        guard online != false, let entries = desktop.entries(names: false) else {
            started = now
            samples.removeAll()
            observedBusy.removeAll()
            previousRoot = nil
            return ToolState(state: online == true ? "idle" : "offline", ageSeconds: nil, completionSequence: sequence, completionAt: completedAt)
        }
        // Reappearing roots must not restart a still-fresh turn after archival.
        removed = removed.filter { now.timeIntervalSince($0.value) < 600 }
        let visible = Set(entries.map { $0.choice.id })
        for id in samples.keys where !visible.contains(id) { removed[id] = now }
        var next = [String: Sample](), newest: Date?
        var active = Set<String>(), inferred = Set<String>()
        let keepQuietTurns = online == true
        for entry in entries {
            let id = entry.choice.id
            let since = max(started, removed[id] ?? started)
            guard let modified = entry.choice.updatedAt, now.timeIntervalSince(modified) >= -5 else { continue }
            let age = now.timeIntervalSince(modified)
            // A busy index entry is independent of whether a complete JSONL
            // record arrived on this poll. Never infer success from silence.
            if entry.active && (age < 600 || keepQuietTurns && observedBusy.contains(id)) {
                active.insert(id)
            }
            newest = max(newest ?? modified, modified)
            let old = samples[id].flatMap { $0.inode == entry.inode && $0.size <= entry.length ? $0 : nil }
            guard age < 900 || active.contains(id) || old?.pending != nil else { continue }
            let event: Event
            if let old, old.size == entry.length, old.date == modified {
                event = old.event
            } else {
                guard let latest = tail(entry), now.timeIntervalSince(latest.date) >= -5 else {
                    next[id] = old
                    continue
                }
                event = latest
            }
            if let prior = old?.event, event.precedes(prior) {
                next[id] = old
                continue
            }
            let sample = Sample(size: entry.length, inode: entry.inode, date: modified, event: event)
            next[id] = sample
            guard entry.idle || entry.active, event.phase != .cancelled, event.date > since,
                  event.date <= now else { continue }

            // An indexed root's own explicit input can precede the busy flag.
            // Keep the turn identity longer than the visible running indicator.
            var pending = old?.pending
            if let input = event.prompt, input != pending {
                pending = nil
                if input > max(since, old?.event.date ?? since),
                   (0..<(entry.active ? 600.0 : 15.0)).contains(now.timeIntervalSince(input)) {
                    pending = input
                }
            }
            if let input = pending, now.timeIntervalSince(input) < 86400, event.date >= input {
                next[id]?.pending = input
                if event.phase == .working, entry.idle, now.timeIntervalSince(event.date) < 600 {
                    inferred.insert(id)
                }
            }
            guard event.phase == .done, entry.idle else { continue }
            // created_at marks generation start. A late flush needs an observed
            // input or a new input/answer pair advancing an existing transcript.
            let linked = next[id]?.pending != nil
            next[id]?.pending = nil
            let batch: Bool
            if let old, let input = event.prompt {
                let prior = old.event
                batch = entry.length > old.size && event.step > prior.step && input > max(since, prior.date)
                    && now.timeIntervalSince(input) < 600 && (0..<15).contains(age)
            } else { batch = false }
            guard linked || batch || now.timeIntervalSince(event.date) < 15 else { continue }
            let key = id + ":" + String(event.step) + ":" + String(event.date.timeIntervalSince1970)
            if emitted.updateValue(now, forKey: key) == nil {
                sequence += 1
                completedAt = epoch
            }
        }
        // Only the live root's own metadata can name it. A failed lookup never borrows a cached title.
        let running = active.count + inferred.count
        let previous = previousRoot
        previousRoot = nil
        var focus: Focus?
        if running == 1, let id = active.first ?? inferred.first, let original = entries.first(where: { $0.choice.id == id }),
           let named = desktop.entries(names: true, activeID: id)?.first,
           named.inode == original.inode, named.choice.id == id,
           named.active || (inferred.contains(id) && named.idle && named.length == original.length &&
                            named.choice.updatedAt == original.choice.updatedAt) {
            watched = original
            let directory = named.choice.directory
            let key = previous.flatMap { $0.id == id && $0.directory == directory ? $0.key : nil } ?? MacTab5Protocol.identifier()
            previousRoot = (id, directory, key)
            focus = Focus(id: id, directory: directory, key: key,
                          title: named.choice.title == "Gemini" ? nil : named.choice.title, sampled: now)
        }
        samples = next
        observedBusy = active
        let age = newest.map { max(0, Int64(now.timeIntervalSince($0))) }
        let state = running > 0 ? "working" : online == true || (age ?? 901) <= 900 ? "idle" : "offline"
        return ToolState(state: state, ageSeconds: age,
                         completionActive: state != "offline" && sequence > 0 && (0..<8).contains(epoch - completedAt),
                         completionSequence: sequence, completionAt: completedAt, running: running == 0 ? nil : running,
                         geminiFocus: focus)
    }
}

/// Separate serial owner so a large Codex/Claude scan never delays a Gemini poll.
final class MacGeminiSampler {
    private let queue = DispatchQueue(label: "AI-bot.gemini-sampling", qos: .utility)
    private let lock = NSLock()
    private var latest: ToolState?
    private var sampledAt = Date.distantPast
    private let capture: (Date) -> ToolState
    private let changed: () -> Bool

    convenience init(activity: MacGeminiActivity) {
        self.init(capture: activity.capture, changed: activity.focusChanged)
    }

    init(capture: @escaping (Date) -> ToolState, changed: @escaping () -> Bool) {
        self.capture = capture
        self.changed = changed
    }

    func read(now: Date) -> ToolState? {
        lock.lock()
        defer { lock.unlock() }
        guard now.timeIntervalSince(sampledAt) <= 30, var value = latest else { return nil }
        if Int64(now.timeIntervalSince1970) - value.completionAt >= 8 { value.completionActive = false }
        return value
    }

    private var started = false
    func start(refresh: @escaping @MainActor () -> Void) {
        queue.async { [weak self] in
            guard let self, !self.started else { return }
            self.started = true
            self.poll(refresh: refresh)
        }
    }

    // Only the worker mutates the schedule. Chain work after each pass to
    // avoid piling up timers while the index is slow or the Mac sleeps.
    private var recheck = DispatchTime.now()
    private var follow = false
    private func poll(refresh: @escaping @MainActor () -> Void) {
        let before = latest
        let dirty = before?.geminiFocus != nil && changed()
        if dirty || follow || DispatchTime.now() >= recheck {
            let now = Date()
            let result = capture(now)
            lock.lock()
            latest = result
            sampledAt = now
            lock.unlock()
            recheck = .now() + 5
            // The transcript may flush just before busy clears. One extra
            // index pass per change, never a loop waiting for a reply.
            follow = dirty && result.geminiFocus != nil
            if result.completionSequence != (before?.completionSequence ?? 0) ||
                result.geminiFocus?.key != before?.geminiFocus?.key {
                DispatchQueue.main.async { refresh() }
            }
        }
        let interval = latest?.geminiFocus == nil ? 5 : 1
        queue.asyncAfter(deadline: .now() + .seconds(interval)) { [weak self] in
            self?.poll(refresh: refresh)
        }
    }
}
