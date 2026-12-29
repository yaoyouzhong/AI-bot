import Foundation

// Display-only data. In particular, the account discriminator never reaches
// notification history, the system notification center or the device.
struct MacQuotaWarning {
    let provider: String, estimate: MacQuotaEstimate

    var name: String { provider == "codex" ? "Codex" : provider == "claude" ? "Claude" : "Gemini" }

    var summary: String {
        let status = estimate.exhausted == true ? "exhausted" : estimate.level?.rawValue ?? "normal"
        return UiText.get("quota.level." + estimate.window) + " · " + UiText.get("quota.level." + status)
    }

    var message: String {
        let tip = estimate.exhausted == true ? "spent" : estimate.level == .tight ? "switch" : "reserve"
        return name + " · " + summary + " — " + UiText.get("quota.level." + tip)
    }
}

final class MacQuotaWarnings {
    private struct Entry: Codable {
        let key: String, reset: Int64
        var highest: Int
    }
    private let file: MacProfileFile<[Entry]>

    init(directory: URL?) {
        file = MacProfileFile("quota-warning-levels-v1.json",directory:directory,initial:{ [] }) { records in
            guard records.allSatisfy({ $0.key.count == 64 && $0.reset > 0 && (1...4).contains($0.highest) })
            else { throw CocoaError(.fileReadCorruptFile) }
        }
    }

    // Consume even muted upgrades. A reset has a fixed anchor, so a sequence
    // of small clock corrections cannot drift into the next quota cycle.
    func consume(_ readings: [MacQuotaReading], at date: Date) throws -> [MacQuotaWarning] {
        guard !readings.isEmpty else { return [] }
        let now = Int64(date.timeIntervalSince1970)
        var records = try file.read()
        let initial = records.count
        records.removeAll { $0.reset < now - 60 }
        var changed = initial != records.count
        var pending = [String:MacQuotaWarning]()
        for reading in readings {
            let estimate = reading.estimate
            guard let level = estimate.level, estimate.reset > now else { continue }
            if let i = records.firstIndex(where:{ $0.key == reading.key && abs($0.reset - estimate.reset) <= 60 }) {
                guard level.rank > records[i].highest else { continue }
                records[i].highest = level.rank
            } else {
                records.append(.init(key:reading.key,reset:estimate.reset,highest:level.rank))
            }
            changed = true
            guard level.rank >= 3 else { continue }
            if let other = pending[reading.provider], !estimate.preferred(over:other.estimate) { continue }
            pending[reading.provider] = .init(provider:reading.provider,estimate:estimate)
        }
        if changed { try file.write(records) }
        return ["codex","claude","gemini"].compactMap { pending[$0] }
    }
}
