import CryptoKit
import Foundation

enum MacQuotaLevel: String, Codable {
    case normal, watch, tight, critical

    var rank: Int {
        switch self { case .normal: return 1; case .watch: return 2; case .tight: return 3; case .critical: return 4 }
    }

    static func assess(left: Double, now: Int64, reset: Int64, emptyAt: Int64?, earliest: Int64?,
                       latest: Int64?, consecutive: Int) -> Self {
        if left == 0 { return .critical }
        if reset - now <= 300 { return left > 30 ? .normal : .watch }
        if left > 30 { return (earliest ?? emptyAt ?? .max) < reset ? .watch : .normal }
        let confirmed = consecutive >= 2 && (latest ?? emptyAt ?? .max) < reset - 300
        if left > 15 { return confirmed ? .tight : .watch }
        if left > 5 { return confirmed && (emptyAt ?? .max) <= now + 3600 ? .critical : .tight }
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
        var cached: MacQuotaEstimate?
    }
    private var series: [Key: Series] = [:]
    private(set) var readings: [MacQuotaReading] = []
    private let habits: MacQuotaHabits

    init(habits: MacQuotaHabits = MacQuotaHabits()) { self.habits = habits }

    mutating func clear(_ provider: String) {
        series = series.filter { $0.key.provider != provider }
    }

    // Restore only an uninterrupted tail. Habit aggregates can cover other
    // cycles, but cannot count as two fresh early-depletion observations.
    mutating func restore(_ history: MacQuotaHistory, at: Date, account: String, plan: String?) {
        clear("codex")
        habits.advance(to:at)
        history.seedHabits(habits, at:at, account:account, plan:plan)
        for item in history.forecastBaseline(at:at, account:account) {
            _ = observe(Key(provider:"codex", window:"week"), plan:item.plan, identity:account,
                        now:item.at, at:item.at, used:item.weekly, reset:item.reset, restoring:true)
            if item.plan?.uppercased() == "PLUS" {
                _ = observe(Key(provider:"codex", window:"short"), plan:item.plan, identity:account,
                            now:item.at, at:item.at, used:item.primary, reset:item.primaryReset, restoring:true)
            }
        }
    }

    // R10 blends recent, two-hour and daily speeds in percentage points/hour.
    // Other providers keep the older single-interval estimate.
    private func predict(_ points: [Point], weekly: Bool, scope: String?, result: inout MacQuotaEstimate) {
        guard points.count >= 4, let first = points.first, let last = points.last, last.used < 100 else { return }
        let span = last.date.timeIntervalSince(first.date)
        let delta = last.used - first.used, left = 100 - last.used
        guard span >= (weekly ? 1800 : 900), delta >= 0.25 else { return }
        guard let scope else {
            result.emptyAt = Int64(last.date.timeIntervalSince1970 + ceil(span * left / delta))
            return
        }
        func speed(_ seconds: TimeInterval) -> Double {
            let start = points.last(where: { last.date.timeIntervalSince($0.date) >= seconds }) ?? first
            return (last.used - start.used) * 3600 / last.date.timeIntervalSince(start.date)
        }
        let fast = speed(1800), medium = speed(7200), long = speed(86400)
        let urgency = min(1, max(0, 1 - left / max(medium,0.01) / 4))
        let a = (0.20 + 0.25 * urgency) * min(1,fast / 4)
        let b = 0.45 * min(1,span / 21600)
        let rate = max(0.2 * long, a * fast + (1 - a - b) * medium + b * long)
        var spread = (abs(medium - long) + 0.4 * abs(fast - medium)) / max(rate,0.01)
        let table = habits.rates(scope,at:last.date)
        let start = Int64(last.date.timeIntervalSince1970)
        let horizon = min(168, Double(result.reset - start) / 3600)
        var hours = 0.0, remaining = left
        while !table.slots.isEmpty, hours < horizon, remaining > 0 {
            let step = min(0.5, horizon - hours)
            let t = hours + step / 2
            let typical = table.rate(at:last.date.addingTimeInterval(t * 3600)) ?? rate
            let pace = rate + (min(typical,max(3 * rate,1)) - rate) * 0.60 * t / (t + 3)
            spread = max(spread,abs(rate - typical) / max(rate,typical,0.01))
            if remaining <= pace * step {
                hours += remaining / pace
                remaining = 0
                break
            }
            remaining -= pace * step
            hours += step
        }
        hours += remaining / rate
        let roundedSeconds = (hours * 3600 * 1e6).rounded(.toNearestOrEven) / 1e6
        let seconds = Int64(ceil(min(365 * 86400,roundedSeconds)))
        result.emptyAt = start + seconds
        if spread >= 0.30, seconds >= 120, hours <= 192 {
            let margin = Int64(ceil(Double(seconds) * min(0.65,max(0.12,0.28 * spread))))
            result.earliestAt = start + seconds - margin
            result.latestAt = start + min(seconds + margin,192 * 3600)
        }
    }

    private mutating func observe(_ key: Key, plan: String?, identity: String?, now: Date, at: Date,
                                  used: Double?, reset: Date?, restoring: Bool = false) -> MacQuotaEstimate? {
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
        let fresh = Series(plan:plan,identity:identity,end:end)
        var window = series.removeValue(forKey:key) ?? fresh
        if let last = window.points.last,
           window.identity != identity || window.plan != plan || abs(window.end - end) > 60 ||
            !(0...660).contains(at.timeIntervalSince(last.date)) || used < last.used {
            window = fresh
        }
        guard window.end > current else { return nil }
        defer { series[key] = window }
        if window.points.last?.date == at, var cached = window.cached {
            if graded, window.end - current <= 300, let last = window.points.last, last.used < 100 {
                cached.level = last.used < 70 ? .normal : .watch
                cached.risk = false
            }
            return cached
        }
        let previous = window.points.last
        window.points.append((at,used))
        let horizon: TimeInterval = graded || weekly ? 86400 : 7200
        window.points.removeAll { at.timeIntervalSince($0.date) > horizon }
        if window.points.count > 1441 { window.points.removeFirst(window.points.count - 1441) }
        guard !restoring else { return nil }
        let scope = graded ? MacQuotaHabits.scope(provider:key.provider,window:key.window,identity:identity,plan:plan) : nil
        if let scope, let previous {
            habits.record(scope,from:previous.date,used:previous.used,to:at,next:used)
        }
        var result = MacQuotaEstimate(window:key.window,reset:graded ? window.end : end)
        predict(window.points,weekly:weekly,scope:scope,result:&result)
        let left = 100 - used
        if weekly, graded || result.emptyAt != nil {
            result.daily = floor(left / max(1,Double(result.reset - current) / 86400) * 10) / 10
        }
        let upper = result.latestAt ?? result.emptyAt
        window.early = (upper ?? .max) < result.reset - 300 ? min(2,window.early + 1) : 0
        if graded {
            let level = MacQuotaLevel.assess(left:left,now:current,reset:result.reset,emptyAt:result.emptyAt,
                earliest:result.earliestAt,latest:result.latestAt,consecutive:window.early)
            result.level = level
            result.risk = level.rank >= 3
            result.exhausted = left == 0 ? true : nil
        } else {
            result.risk = window.early >= 2
        }
        window.cached = result
        return result
    }

    mutating func capture(now: Date, quotas: QuotaSnapshot?, domestic: DomesticQuotaSnapshot?,
                          identities: [String: String] = [:]) -> [String: MacQuotaEstimate] {
        var output = [String: MacQuotaEstimate]()
        habits.advance(to:now)
        defer { habits.flush() }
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
