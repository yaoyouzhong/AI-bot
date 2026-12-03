import Foundation

// Display metadata only. Cloud task identifiers never enter the local
// conversation catalog, reply reader or control entitlement checks.
struct MacTab5CloudSummary: Equatable {
    let title: String, environment: String, state: String
    let updatedAt: Int64
    var wire: [String: Any] { ["title": title, "environment": environment, "state": state, "updatedAt": updatedAt] }
    var unknown: Self { .init(title: title, environment: environment, state: "unknown", updatedAt: updatedAt) }
}

final class MacTab5CloudActivity {
    private static let maximumBytes = 256 * 1024
    private let lock = NSLock(), queue = DispatchQueue(label: "AI-bot.tab5-cloud-activity", qos: .utility)
    private let executable: () -> String?
    private var enabled = false, running = false, failed = false
    private var generation = 0, next: TimeInterval = -.infinity, sampledAt: TimeInterval = -.infinity
    private var last: MacTab5CloudSummary?
    init(executable: @escaping () -> String?) { self.executable = executable }

    func snapshot(enabled requested: Bool) -> MacTab5CloudSummary? {
        lock.lock(); defer { lock.unlock() }
        if !requested {
            if enabled { generation += 1; last = nil; enabled = false; next = -.infinity }
            return nil
        }
        enabled = true
        let now = ProcessInfo.processInfo.systemUptime
        if !running && now >= next {
            running = true; next = now + 30
            let current = generation
            queue.async { [weak self] in
                guard let self else { return }
                do { self.finish(try Self.parse(self.read(), now: Date()), success: true, generation: current) }
                catch { self.finish(nil, success: false, generation: current) }
            }
        }
        guard let last, now - sampledAt <= 90 else { return nil }
        return failed || now - sampledAt > 45 ? last.unknown : last
    }

    private func finish(_ value: MacTab5CloudSummary?, success: Bool, generation current: Int) {
        lock.lock(); defer { lock.unlock() }
        running = false
        guard enabled, current == generation else { return }
        failed = !success
        if success { last = value; sampledAt = ProcessInfo.processInfo.systemUptime }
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
                                    environment: clean(task["environment_label"] as? String ?? "", limit: 32),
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

    private func read() throws -> Data {
        guard let path = executable() else { throw CocoaError(.fileNoSuchFile) }
        let child = Process(), stdout = Pipe()
        child.executableURL = URL(fileURLWithPath: path)
        child.arguments = ["cloud", "list", "--json", "--limit", "20"]
        child.standardInput = FileHandle.nullDevice
        child.standardOutput = stdout
        child.standardError = FileHandle.nullDevice
        let started = ProcessInfo.processInfo.systemUptime
        try child.run()
        let timeout = DispatchWorkItem { if child.isRunning { child.terminate() } }
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 12, execute: timeout)
        defer { timeout.cancel(); if child.isRunning { child.terminate() } }
        var data = Data()
        while let bytes = try stdout.fileHandleForReading.read(upToCount: 8192), !bytes.isEmpty {
            guard data.count + bytes.count <= Self.maximumBytes else { throw CocoaError(.fileReadTooLarge) }
            data.append(bytes)
        }
        child.waitUntilExit()
        guard child.terminationStatus == 0, ProcessInfo.processInfo.systemUptime - started <= 12 else { throw CocoaError(.fileReadUnknown) }
        return data
    }
}
