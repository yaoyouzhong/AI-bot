import CryptoKit
import Foundation

enum MacQuotaLevel: String, Codable {
    case normal, watch, tight, critical

    var rank: Int {
        switch self { case .normal: return 1; case .watch: return 2; case .tight: return 3; case .critical: return 4 }
    }

    static func assess(left: Double, now: Int64, reset: Int64, earliest: Int64?,
                       latest: Int64?, consecutive: Int) -> Self {
        if left == 0 { return .critical }
        if left > 30 { return (earliest ?? .max) < reset ? .watch : .normal }
        if reset - now <= 300 { return .watch }
        let confirmed = consecutive >= 2 && (latest ?? .max) < reset - 300
        if left > 15 { return confirmed ? .tight : .watch }
        if left > 5 { return confirmed && (latest ?? .max) <= now + 3600 ? .critical : .tight }
        return .critical
    }
}

// Only the paired TAB5 projection encodes these fields. Older snapshots and
// domestic providers can still supply the original risk-only forecast.
struct MacQuotaEstimate: Codable, Equatable {
    let window: String
    let reset: Int64
    var emptyAt: Int64?
    var daily: Double?
    var risk = false
    var level: MacQuotaLevel?
    var earliestAt: Int64?
    var latestAt: Int64?
    var exhausted: Bool?

    func preferred(over other: Self) -> Bool {
        let rank = level?.rank ?? (risk ? 3 : 1)
        let prior = other.level?.rank ?? (other.risk ? 3 : 1)
        if rank != prior { return rank > prior }
        if (exhausted == true) != (other.exhausted == true) { return exhausted == true }
        if (emptyAt != nil) != (other.emptyAt != nil) { return emptyAt != nil }
        return risk && (emptyAt ?? .max) < (other.emptyAt ?? .max)
    }
}

// Non-Codable, never attached to a status packet or a notification body.
struct MacQuotaReading {
    let provider: String, key: String
    let estimate: MacQuotaEstimate
    static func fingerprint(_ value: String?) -> String? {
        guard let value = value?.trimmingCharacters(in:.whitespacesAndNewlines), !value.isEmpty else { return nil }
        return SHA256.hash(data:Data(value.utf8)).map { String(format:"%02x",$0) }.joined()
    }
    init(provider: String, identity: String?, plan: String?, estimate: MacQuotaEstimate) {
        self.provider = provider
        self.estimate = estimate
        let account = identity.flatMap { $0.isEmpty ? nil : "account|" + $0 } ?? "source|" + (plan ?? provider)
        key = Self.fingerprint(provider + "|" + estimate.window + "|" + account)!
    }
}

// Access serialized by MacDataStore. A UI refresh is not a fresh observation.
struct MacQuotaForecast {
    private struct Key: Hashable { let provider: String, window: String }
    private typealias Point = (date: Date, used: Double)
    private struct Series {
        let plan: String?, identity: String?, end: Int64
        var points: [Point] = []
        var early = 0
        var estimates: [Int64] = []
    }
    private var series: [Key: Series] = [:]
    private(set) var readings: [MacQuotaReading] = []

    mutating func clear(_ provider: String) {
        series = series.filter { $0.key.provider != provider }
    }

    // Restore only Codex history. Escalation still requires two fresh samples.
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

    // Use the longest supported interval for the point estimate. Recent pace
    // and longer usage patterns bound it only if they have independent coverage.
    private static func times(_ points: [Point], weekly: Bool, graded: Bool) -> [Int64] {
        guard points.count >= 4, let last = points.last, last.used < 100 else { return [] }
        let horizon: TimeInterval = weekly ? 86400 : 7200
        let spans: [TimeInterval] = !graded ? [horizon] : weekly ? [86400,7200,1800] : [7200,1800]
        var times: [Int64] = []
        for span in spans {
            guard let i = points.firstIndex(where: { last.date.timeIntervalSince($0.date) <= span }),
                  points.count - i >= 4 else { continue }
            let dt = last.date.timeIntervalSince(points[i].date), delta = last.used - points[i].used
            guard dt >= (weekly ? 1800 : 900), delta >= 0.25 else { continue }
            let empty = Int64(last.date.timeIntervalSince1970 + ceil(dt * (100 - last.used) / delta))
            if !times.contains(empty) { times.append(empty) }
        }
        // After three non-overlapping half-hour samples, include a typical
        // pace. A single burst must not count as an established habit.
        if graded, !times.isEmpty, last.date.timeIntervalSince(points[0].date) >= 5400 {
            var rates = [Double](), start = 0
            for i in points.indices {
                let elapsed = points[i].date.timeIntervalSince(points[start].date)
                guard elapsed >= 1800, i-start >= 3 else { continue }
                rates.append((points[i].used-points[start].used) / elapsed)
                start = i
            }
            if rates.count >= 3 {
                let rate = rates.sorted()[(rates.count-1)/2]
                if rate * 1800 >= 0.25 {
                    let typical = Int64(last.date.timeIntervalSince1970 + ceil((100-last.used) / rate))
                    if !times.contains(typical) { times.append(typical) }
                }
            }
        }
        return times
    }

    private mutating func observe(_ key: Key, plan: String?, identity: String?, now: Date, at: Date,
                                  used: Double?, reset: Date?) -> MacQuotaEstimate? {
        let age = now.timeIntervalSince(at)
        guard let used, (0...100).contains(used), let reset, reset > now, reset > at,
              reset <= Date.distantFuture, at.timeIntervalSince1970 > 0, (-30...660).contains(age) else {
            series[key] = nil
            return nil
        }
        let end = Int64(reset.timeIntervalSince1970), current = Int64(now.timeIntervalSince1970)
        guard end > current else { series[key] = nil; return nil }
        let weekly = key.window == "week"
        let graded = ["codex","claude","gemini"].contains(key.provider)
        let fresh = Series(plan: plan, identity: identity, end: end)
        var window = series.removeValue(forKey: key) ?? fresh
        if let last = window.points.last,
           window.identity != identity || window.plan != plan || abs(window.end - end) > 60 ||
            !(0...660).contains(at.timeIntervalSince(last.date)) || used < last.used {
            window = fresh
        }
        if window.points.last?.date != at {
            window.points.append((at, used))
            window.points.removeAll { at.timeIntervalSince($0.date) > (weekly ? 86400 : 7200) }
            if window.points.count > 1441 { window.points.removeFirst(window.points.count - 1441) }
            window.estimates = Self.times(window.points,weekly:weekly,graded:graded)
            window.early = (window.estimates.max() ?? .max) < end - 300 ? min(2,window.early + 1) : 0
        }
        defer { series[key] = window }
        var result = MacQuotaEstimate(window:key.window, reset:end)
        let left = 100 - used
        if left > 0, let time = window.estimates.first {
            result.emptyAt = time
            if window.estimates.count > 1 {
                result.earliestAt = window.estimates.min()
                result.latestAt = window.estimates.max()
            }
            if weekly { result.daily = floor(left / max(1, reset.timeIntervalSince(now) / 86400) * 10) / 10 }
        }
        if graded {
            let level = MacQuotaLevel.assess(left:left, now:current, reset:end,
                earliest:result.earliestAt ?? result.emptyAt, latest:result.latestAt ?? result.emptyAt, consecutive:window.early)
            result.level = level
            result.risk = level.rank >= 3
            result.exhausted = left == 0 ? true : nil
        } else {
            result.risk = window.early >= 2 && (result.emptyAt ?? .max) < end - 300
        }
        return result
    }

    mutating func capture(now: Date, quotas: QuotaSnapshot?, domestic: DomesticQuotaSnapshot?,
                          identities: [String: String] = [:]) -> [String: MacQuotaEstimate] {
        var output = [String: MacQuotaEstimate]()
        readings.removeAll(keepingCapacity:true)
        func add(_ id: String, _ plan: String?, _ at: Date, _ week: Double?, _ weekEnd: Date?,
                 _ short: Double?, _ shortEnd: Date?) {
            for (name, value, reset) in [("week", week, weekEnd), ("short", short, shortEnd)] {
                guard let next = observe(Key(provider:id, window:name), plan:plan, identity:identities[id],
                                         now:now, at:at, used:value, reset:reset) else { continue }
                if next.level != nil {
                    readings.append(.init(provider:id,identity:identities[id],plan:plan,estimate:next))
                }
                if let best = output[id], !next.preferred(over:best) { continue }
                output[id] = next
            }
        }
        for (id, q) in [("codex", quotas?.codex), ("claude", quotas?.claude)] {
            guard let q, !q.stale, q.provider == id else { continue }
            let week = q.weeklyWindowSeconds == nil || q.weeklyWindowSeconds == 604800
            let short = (id != "codex" || q.plan?.uppercased() == "PLUS") &&
                (q.primaryWindowSeconds == nil || q.primaryWindowSeconds == 18000)
            add(id,q.plan,q.updatedAt,week ? q.weeklyPercent : nil,q.weeklyResetsAt,
                short ? q.primaryPercent : nil,q.primaryResetsAt)
        }
        if let google = quotas?.antigravity, !google.stale, google.status == "ok", let at = google.updatedAt,
           let group = google.groups.first(where: { $0.id == "gemini" }) {
            let week = group.windows.first { $0.durationSeconds == 604800 && $0.disabled != true }
            let short = group.windows.first { $0.durationSeconds == 18000 && $0.disabled != true }
            func used(_ value: Double?) -> Double? {
                guard let value, (0...100).contains(value) else { return nil }
                return value == 0 ? 100 : min(Double(100).nextDown,100 - value)
            }
            add("gemini",google.source,at,used(week?.remainingPercent),week?.resetAt,
                used(short?.remainingPercent),short?.resetAt)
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
