import Foundation

/// Owned by the serial metadata scanner. Cache event identities, never text.
final class MacGeminiActivity {
    private let desktop: MacGeminiDesktop
    private let started: Date
    private let appRunning: (() -> Bool)?
    private var observedBusy = Set<String>()
    private struct Event {
        let step: Int64, date: Date, done: Bool
    }
    private struct Sample {
        let size: Int, inode: UInt64, date: Date, event: Event?
    }
    private var samples = [String: Sample]()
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
        var event: Event?
        let ok = desktop.lines(entry, limit: 65536, current: { true }) { row in
            guard let stamp = row["created_at"] as? String, let time = precise.date(from: stamp) ?? plain.date(from: stamp),
                  let step = MacTab5Protocol.integer(row["step_index"]), step >= 0 else { return }
            let cancelled = ["CANCELED", "CANCELLED", "FAILED", "ERROR"].contains(row["status"] as? String ?? "")
            guard cancelled || MacGeminiDesktop.user(row) || row["source"] as? String == "MODEL" else { return }
            event = Event(step: step, date: time, done: !cancelled && MacGeminiDesktop.answer(row))
        }
        return ok ? event : nil
    }

    func capture(now: Date) -> ToolState {
        let epoch = Int64(now.timeIntervalSince1970)
        emitted = emitted.filter { now.timeIntervalSince($0.value) < 15 }
        let online = appRunning?()
        guard online != false, let entries = desktop.entries(names: false) else {
            samples.removeAll()
            observedBusy.removeAll()
            return ToolState(state: online == true ? "idle" : "offline", ageSeconds: nil, completionSequence: sequence, completionAt: completedAt)
        }
        var next = [String: Sample](), newest: Date?, running = 0
        var active = Set<String>()
        let keepQuietTurns = online == true
        for entry in entries {
            let id = entry.choice.id
            guard let modified = entry.choice.updatedAt, now.timeIntervalSince(modified) >= -5 else { continue }
            let age = now.timeIntervalSince(modified)
            // A busy index entry is independent of whether a complete JSONL
            // record arrived on this poll. Never infer success from silence.
            if entry.active && (age < 600 || keepQuietTurns && observedBusy.contains(id)) {
                active.insert(id)
                running += 1
            }
            newest = max(newest ?? modified, modified)
            guard age < 900 else { continue }
            let old = samples[id]
            let event: Event?
            if let old, old.size == entry.length, old.date == modified, old.inode == entry.inode {
                event = old.event
            } else {
                event = tail(entry)
            }
            next[id] = Sample(size: entry.length, inode: entry.inode, date: modified, event: event)
            guard entry.idle, let event, event.done, event.date > started,
                  (0..<15).contains(now.timeIntervalSince(event.date)) else { continue }
            let key = id + ":" + String(event.step) + ":" + String(event.date.timeIntervalSince1970)
            if emitted.updateValue(event.date, forKey: key) == nil {
                sequence += 1
                completedAt = epoch
            }
        }
        samples = next
        observedBusy = active
        let age = newest.map { max(0, Int64(now.timeIntervalSince($0))) }
        let state = running > 0 ? "working" : online == true || (age ?? 901) <= 900 ? "idle" : "offline"
        return ToolState(state: state, ageSeconds: age,
                         completionActive: state != "offline" && sequence > 0 && (0..<8).contains(epoch - completedAt),
                         completionSequence: sequence, completionAt: completedAt, running: running == 0 ? nil : running)
    }
}
