import Foundation

// Access serialized by MacDataStore. Only estimates leave the store. Repeated
// UI/transport snapshots of a single observation never count as new evidence.
struct MacQuotaEstimate: Codable, Equatable {
    let window: String
    let reset: Int64
    var emptyAt: Int64?
    var daily: Double?
    var risk = false
}

struct MacQuotaForecast {
    private struct Key: Hashable { let provider: String, window: String }
    private struct Series {
        let plan: String?, identity: String?, end: Int64
        var points: [(date: Date, used: Double)] = []
        var early = 0
    }
    private var series: [Key: Series] = [:]

    // Restore only Codex history. Risk still requires two fresh samples.
    mutating func restore(_ baseline: [MacQuotaHistory.Observation], account: String) {
        for item in baseline {
            _ = observe(Key(provider:"codex", window:"week"), plan:item.plan, identity:account,
                        now:item.at, at:item.at, used:item.weekly, reset:item.reset)
            if item.plan?.uppercased() == "PLUS" {
                _ = observe(Key(provider:"codex", window:"short"), plan:item.plan, identity:account,
                            now:item.at, at:item.at, used:item.primary, reset:item.primaryReset)
            }
        }
        for key in series.keys where key.provider == "codex" { series[key]?.early = 0 }
    }

    private mutating func observe(_ key: Key, plan: String?, identity: String?, now: Date, at: Date,
                                  used: Double?, reset: Date?) -> MacQuotaEstimate? {
        let age = now.timeIntervalSince(at)
        guard let used, (0...100).contains(used), let reset, reset > now,
              reset <= Date.distantFuture, (-30...660).contains(age) else {
            series[key] = nil
            return nil
        }
        let end = Int64(reset.timeIntervalSince1970)
        let weekly = key.window == "week"
        let fresh = Series(plan: plan, identity: identity, end: end)
        var window = series.removeValue(forKey: key) ?? fresh
        if let last = window.points.last,
           window.identity != identity || window.plan != plan || window.end != end ||
            !(0...660).contains(at.timeIntervalSince(last.date)) || used < last.used {
            window = fresh
        }
        let added = window.points.last?.date != at
        if added {
            window.points.append((at, used))
            window.points.removeAll { at.timeIntervalSince($0.date) > (weekly ? 86400 : 7200) }
            if window.points.count > 1441 { window.points.removeFirst(window.points.count - 1441) }
        }
        defer { series[key] = window }
        var result = MacQuotaEstimate(window: key.window, reset: end)
        guard let first = window.points.first, let last = window.points.last, window.points.count >= 4,
              at.timeIntervalSince(first.date) >= (weekly ? 1800 : 900), last.used - first.used >= 0.25 else {
            window.early = 0
            return result
        }
        let left = 100 - last.used
        let seconds = ceil(at.timeIntervalSince(first.date) * left / (last.used - first.used))
        let empty = Int64(at.timeIntervalSince1970 + seconds)
        let early = empty + 300 < end
        if added { window.early = early ? min(2, window.early + 1) : 0 }
        result.emptyAt = empty
        result.risk = early && window.early >= 2
        if weekly { result.daily = floor(left / max(1, reset.timeIntervalSince(now) / 86400) * 10) / 10 }
        return result
    }

    mutating func capture(now: Date, quotas: QuotaSnapshot?, domestic: DomesticQuotaSnapshot?,
                          identities: [String: String] = [:]) -> [String: MacQuotaEstimate] {
        var output = [String: MacQuotaEstimate]()
        func add(_ id: String, _ plan: String?, _ at: Date, _ week: Double?, _ weekEnd: Date?,
                 _ short: Double?, _ shortEnd: Date?) {
            for (name, value, reset) in [("week", week, weekEnd), ("short", short, shortEnd)] {
                guard let next = observe(Key(provider: id, window: name), plan: plan, identity: identities[id],
                                         now: now, at: at, used: value, reset: reset) else { continue }
                if let best = output[id] {
                    if best.risk && !next.risk { continue }
                    if best.risk == next.risk {
                        if !next.risk && best.emptyAt != nil || next.emptyAt == nil { continue }
                        if next.risk && (best.emptyAt ?? .max) <= (next.emptyAt ?? .max) { continue }
                    }
                }
                output[id] = next
            }
        }
        for (id, q) in [("codex", quotas?.codex), ("claude", quotas?.claude)] {
            guard let q, !q.stale else { continue }
            add(id, q.plan, q.updatedAt, q.weeklyPercent, q.weeklyResetsAt,
                id == "codex" && q.plan?.uppercased() != "PLUS" ? nil : q.primaryPercent, q.primaryResetsAt)
        }
        if let google = quotas?.antigravity, !google.stale, google.status == "ok", let at = google.updatedAt,
           let group = google.groups.first(where: { $0.id == "gemini" }) {
            let week = group.windows.first { $0.durationSeconds == 604800 && $0.disabled != true }
            let short = group.windows.first { $0.durationSeconds == 18000 && $0.disabled != true }
            add("gemini", google.source, at, week?.remainingPercent.map { 100 - $0 }, week?.resetAt,
                short?.remainingPercent.map { 100 - $0 }, short?.resetAt)
        }
        for id in ["alibaba", "kimi", "minimax", "zhipu", "stepfun", "baidu", "xiaomi"] {
            guard let q = domestic?[id], !q.stale, q.usedCost == nil, q.balance == nil,
                  q.plan?.uppercased().contains("PAYG") != true else { continue }
            add(id, q.plan, q.updatedAt, q.weeklyPercent, q.weeklyResetsAt, q.primaryPercent, q.primaryResetsAt)
        }
        series = series.filter { output[$0.key.provider] != nil }
        return output
    }
}
