import Foundation

// Display summary only from the public cloud task list. Cloud task identifiers never enter the local
// conversation catalog, reply reader or control entitlement checks.
struct MacTab5CloudSummary: Equatable {
    let title: String, environment: String, state: String
    let updatedAt: Int64
    var wire: [String: Any] {
        ["title": title, "environment": environment, "state": state, "updatedAt": updatedAt]
    }
    var unknown: Self { .init(title: title, environment: environment, state: "unknown", updatedAt: updatedAt) }
}

final class MacTab5CloudActivity {
    private static let maximumBytes = 256 * 1024
    private let lock = NSLock(), queue = DispatchQueue(label: "AI-bot.tab5-cloud-activity", qos: .utility)
    private let executable: () -> String?
    private var enabled = false, running = false
    private var generation = 0, next: TimeInterval = -.infinity, sampledAt: TimeInterval = -.infinity
    private var last: MacTab5CloudSummary?
    private var owner: String?
    init(executable: @escaping () -> String?) { self.executable = executable }

    func snapshot(enabled requested: Bool) -> MacTab5CloudSummary? {
        lock.lock(); defer { lock.unlock() }
        if !requested {
            if enabled { generation += 1; last = nil; owner = nil; enabled = false; next = -.infinity }
            return nil
        }
        enabled = true
        let now = ProcessInfo.processInfo.systemUptime
        if !running && now >= next {
            running = true; last = nil; next = now + 30
            let current = generation
            queue.async { [weak self] in
                guard let self else { return }
                do { self.finish(try Self.parse(self.read(generation: current), now: Date()), success: true, generation: current) }
                catch { self.finish(nil, success: false, generation: current) }
            }
        }
        guard let last, now - sampledAt <= 90 else { return nil }
        return now - sampledAt > 45 ? last.unknown : last
    }

    private func finish(_ value: MacTab5CloudSummary?, success: Bool, generation current: Int) {
        lock.lock(); defer { lock.unlock() }
        running = false
        guard enabled, current == generation else { return }
        last = success ? value : nil
        if success { sampledAt = ProcessInfo.processInfo.systemUptime } else { owner = nil }
    }

    static func parse(_ data: Data, now: Date) throws -> MacTab5CloudSummary? {
        guard data.count <= maximumBytes,
              let root = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tasks = root["tasks"] as? [[String: Any]], tasks.count <= 20 else {
            throw CocoaError(.fileReadCorruptFile)
        }
        let date = ISO8601DateFormatter()
        let fractional = ISO8601DateFormatter(); fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        var candidates: [MacTab5CloudSummary] = []
        for task in tasks {
            guard let id = task["id"] as? String, !id.isEmpty, id.utf16.count <= 512,
                  let timestamp = task["updated_at"] as? String,
                  let updated = fractional.date(from: timestamp) ?? date.date(from: timestamp),
                  updated <= now.addingTimeInterval(300) else { continue }
            let state: String
            switch task["status"] as? String {
            case "pending": state = "pending" // queued and in-progress are not distinguished by the CLI
            case "ready", "applied": state = "completed"
            case "error": state = "error"
            default: continue
            }
            guard state == "pending" || now.timeIntervalSince(updated) <= 900 else { continue }
            let title = clean(task["title"] as? String ?? "", limit: 60)
            candidates.append(.init(title: title.isEmpty ? "Codex 云端任务" : title,
                                    environment: clean("Codex Cloud · " + (task["environment_label"] as? String ?? ""), limit: 32)
                                        .trimmingCharacters(in: CharacterSet(charactersIn: "· ")),
                                    state: state, updatedAt: Int64(updated.timeIntervalSince1970)))
        }
        return candidates.sorted {
            if ($0.state == "pending") != ($1.state == "pending") { return $0.state == "pending" }
            return $0.updatedAt > $1.updatedAt
        }.first
    }

    private static func clean(_ value: String, limit: Int) -> String {
        value.unicodeScalars.prefix(limit).map {
            CharacterSet.controlCharacters.contains($0) ? " " : String($0)
        }.joined().trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func observeOwner(_ value: String?, generation current: Int) {
        lock.lock(); defer { lock.unlock() }
        guard enabled, current == generation else { return }
        if value == nil || value != owner { last = nil }
        owner = value
    }

    private func read(generation current: Int) throws -> Data {
        try MacTab5CloudCli.read(executable: executable, observeOwner: { [weak self] value in
            self?.observeOwner(value, generation: current)
        })
    }
}
