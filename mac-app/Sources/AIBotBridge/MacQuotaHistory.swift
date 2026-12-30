import Foundation

struct MacQuotaTrend: Codable, Equatable {
    struct CoverageSample: Equatable { let at:Date?, weekly:Double? }
    struct Day: Codable, Equatable {
        let date: String
        let label: String
        let used: Double?
        let partial: Bool
        var carryOver: Double? = nil
        // Local detail fields are not sent to the display or persisted in status caches.
        var samples = 0, resets = 0, uncertainResets = 0, gaps = 0
        var coverage: String? = nil
        var coverageSamples:[CoverageSample]? = nil
        private enum CodingKeys: String, CodingKey { case date, label, used, partial, carryOver }
    }
    var provider = "codex"
    var unit = "weekly_percentage_points"
    var timezone = "Asia/Shanghai"
    let days: [Day]
    let storageWarning: Bool
}

// Same observed-increment contract as Windows QuotaHistory; never token totals.
// Access is serialized by MacDataStore. Only display values and a hashed account
// discriminator are persisted, never credentials or supplier response bodies.
final class MacQuotaHistory {
    struct Observation: Codable {
        let at: Date
        let plan: String?
        let weekly: Double?
        let reset: Date?
        let account: String?
        var primary: Double? = nil
        var primaryReset: Date? = nil
    }
    private let file: URL
    private var rows: [Observation] = []
    private var preserveOriginal = false
    private var warning = false
    private var cached: (at: Date, trend: MacQuotaTrend)?
    private static var calendar: Calendar {
        var value = Calendar(identifier: .gregorian)
        value.timeZone = TimeZone(identifier: "Asia/Shanghai")!
        return value
    }

    init(file: URL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Application Support/AI-bot/codex-quota-history.json")) {
        self.file = file
        guard FileManager.default.fileExists(atPath: file.path) else { return }
        do {
            let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard size <= 64 * 1024 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            let loaded = try JSONDecoder().decode([Observation].self, from: Data(contentsOf: file))
            guard loaded.allSatisfy(Self.valid) else { throw CocoaError(.fileReadCorruptFile) }
            var seen = Set<Date>()
            rows = Array(loaded.sorted { $0.at < $1.at }.filter { seen.insert($0.at).inserted }.suffix(140_000))
        } catch { preserveOriginal = true; warning = true }
    }

    private static func valid(_ row: Observation) -> Bool {
        row.at.timeIntervalSince1970.isFinite && row.at.timeIntervalSince1970 > 0 &&
        (row.weekly.map { $0.isFinite && (0...100).contains($0) } ?? true) &&
        (row.primary.map { $0.isFinite && (0...100).contains($0) } ?? true) &&
        (row.account.map { $0.count == 64 && $0.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) } } ?? true)
    }

    func record(_ quota: ProviderQuotaSnapshot, account: String?) {
        guard quota.provider == "codex", !quota.stale, quota.weeklyPercent != nil || quota.primaryPercent != nil else { return }
        let row = Observation(at: quota.updatedAt, plan: quota.plan, weekly: quota.weeklyPercent,
                              reset: quota.weeklyResetsAt, account: account, primary:quota.primaryPercent, primaryReset:quota.primaryResetsAt)
        guard Self.valid(row), rows.last.map({ row.at > $0.at }) ?? true else { return }
        rows.append(row)
        rows.removeAll { $0.at < row.at.addingTimeInterval(-90 * 86400) }
        rows = Array(rows.suffix(140_000)); cached = nil
        guard !preserveOriginal else { return }
        do {
            try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try JSONEncoder().encode(rows).write(to: file, options: .atomic)
            warning = false
        } catch { warning = true }
    }

    // Keep adjacent samples adjacent. Filtering out another account first
    // could invent consumption across a switch or across two reset windows.
    func seedHabits(_ habits: MacQuotaHabits, at: Date, account: String, plan: String?) {
        guard let tip = rows.last, tip.at == at, tip.account == account, tip.plan == plan else { return }
        let week = MacQuotaHabits.scope(provider:"codex",window:"week",identity:account,plan:plan)
        let short = MacQuotaHabits.scope(provider:"codex",window:"short",identity:account,plan:plan)
        func add(_ key: String, _ a: Observation, _ b: Observation, _ old: Double?, _ new: Double?,
                 _ reset: Date?, _ nextReset: Date?) {
            guard let old, let new, let reset, let nextReset, reset > a.at, nextReset > b.at,
                  abs(nextReset.timeIntervalSince(reset)) <= 60 else { return }
            habits.record(key,from:a.at,used:old,to:b.at,next:new)
        }
        let recent = rows.suffix(from:rows.firstIndex { at.timeIntervalSince($0.at) <= 31 * 86400 } ?? rows.endIndex)
        for (a,b) in zip(recent,recent.dropFirst()) where
            a.account == account && b.account == account && a.plan == plan && b.plan == plan {
            add(week,a,b,a.weekly,b.weekly,a.reset,b.reset)
            if plan?.uppercased() == "PLUS" { add(short,a,b,a.primary,b.primary,a.primaryReset,b.primaryReset) }
        }
    }

    // The fresh sample must be the tip. Never search past a different
    // account, an invalid reading, a reset or a gap for a convenient baseline.
    func forecastBaseline(at: Date, account: String) -> [Observation] {
        guard let last = rows.last, last.at == at, last.account == account, !account.isEmpty else { return [] }
        return rows.dropLast().reversed().prefix(1440).prefix {
            $0.plan == last.plan && $0.account == account && at.timeIntervalSince($0.at) <= 86400
        }.reversed()
    }

    func snapshot(now: Date = Date()) -> MacQuotaTrend {
        if let cached, now >= cached.at, now.timeIntervalSince(cached.at) < 30,
           Self.calendar.isDate(now, inSameDayAs: cached.at) { return cached.trend }
        let value = Self.build(rows, now: now, warning: warning)
        cached = (now, value)
        return value
    }

    func history(days: Int, now: Date = Date()) -> MacQuotaTrend { Self.build(rows, now: now, warning: warning, days: days) }
    func hourly(days: Int, now: Date = Date()) -> [Observation] {
        let recent = rows.filter { $0.at >= now.addingTimeInterval(-Double(min(30,max(1,days))) * 86400) && $0.at <= now && $0.primary != nil }
        return Dictionary(grouping:recent,by:{ Int64($0.at.timeIntervalSince1970) / 3600 }).values.compactMap { $0.max(by: { $0.at < $1.at }) }.sorted { $0.at < $1.at }
    }

    static func build(_ rows: [Observation], now: Date, warning: Bool = false, days count: Int = 7) -> MacQuotaTrend {
        let calendar = Self.calendar, today = calendar.startOfDay(for: now)
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.calendar = calendar; formatter.timeZone = calendar.timeZone
        formatter.dateFormat = "yyyy-MM-dd"
        let replays = replayedReadings(rows)
        let days = (0..<min(30, max(1, count))).reversed().map { offset -> MacQuotaTrend.Day in
            let start = calendar.date(byAdding: .day, value: -offset, to: today)!
            let end = calendar.date(byAdding: .day, value: 1, to: start)!
            let indices = rows.indices.filter { rows[$0].at >= start && rows[$0].at < end }
            var partial = indices.isEmpty || start >= today || !covered(rows, start) || !covered(rows, end)
            var total = 0.0, carryOver = 0.0
            var comparable = 0, resets = 0, uncertainResets = 0, gaps = 0
            for i in indices where i > 0 {
                if replays.contains(i) { partial = true; continue }
                let after = rows[i]
                var baseline = i - 1
                while baseline > 0 && (replays.contains(baseline) || rows[baseline].weekly == nil) && after.account != nil &&
                    rows[baseline].account == after.account && rows[baseline].plan == after.plan { baseline -= 1 }
                let before = rows[baseline]
                let sameIdentity = before.account != nil && before.account == after.account
                if !sameIdentity { partial = true }
                if let old = before.account, let new = after.account, old != new { gaps += 1; continue }
                let age = after.at.timeIntervalSince(before.at)
                let carried = before.at < start && age > 300 && (baseline != i - 1 || !coversMidnight(before, after))
                if before.at < start && !sameIdentity { partial = true; continue }
                guard age > 0, let old = before.weekly, let new = after.weekly, before.plan == after.plan else {
                    gaps += 1; partial = true; continue
                }
                let same = sameWindow(before, after)
                var reset = false
                if !same, let oldReset = before.reset, let newReset = after.reset {
                    reset = (oldReset > before.at && oldReset <= after.at && newReset > oldReset) ||
                        (new < old && before.account != nil && newReset > oldReset && newReset > after.at)
                }
                if age > 300 {
                    gaps += 1
                    if !sameIdentity || ((!same || new < old) && !reset) { partial = true; continue }
                }
                if reset {
                    total += new; comparable += 1; resets += 1
                    if age > 300 { partial = true }
                    if carried { carryOver += new }
                } else if (same && new >= old) || (old == 0 && new == 0 && before.account != nil) {
                    total += new - old; comparable += 1
                    if carried { carryOver += new - old }
                } else { uncertainResets += 1; partial = true }
            }
            let date = formatter.string(from: start)
            let clock = DateFormatter(); clock.timeZone = calendar.timeZone; clock.dateFormat = "MM-dd HH:mm:ss"
            func sample(_ row: Observation?) -> String {
                guard let row else { return "—" }
                return clock.string(from: row.at) + "（" + (row.weekly.map { String(format: "%.2f%%", $0) } ?? "未知") + "）"
            }
            let first = indices.first.map { rows[$0] }, last = indices.last.map { rows[$0] }
            let coverage = "首末采样：\(sample(first)) → \(sample(last))；前一采样：\(sample(rows.last { $0.at < start }))；后一采样：\(sample(rows.first { $0.at >= end }))"
            return .init(date: date, label: String(date.suffix(5)),
                         used: comparable == 0 ? nil : (total * 100).rounded() / 100, partial: partial || carryOver > 0,
                         carryOver: carryOver > 0 ? (carryOver * 100).rounded() / 100 : nil,
                         samples: indices.count, resets: resets, uncertainResets: uncertainResets, gaps: gaps, coverage: coverage, coverageSamples:[first,last,rows.last { $0.at < start },rows.first { $0.at >= end }].map { .init(at:$0?.at,weekly:$0?.weekly) })
        }
        return MacQuotaTrend(days: days, storageWarning: warning)
    }

    // After a reset to zero the provider can briefly return the exact previous
    // reading. Keep it for coverage, but never use it as a second reset baseline.
    private static func replayedReadings(_ rows: [Observation]) -> Set<Int> {
        var replays = Set<Int>()
        var lastPositive: Observation?
        var sawZero = false
        for (i, row) in rows.enumerated() {
            if let old = lastPositive, old.account == row.account, old.plan == row.plan,
               let expiry = old.reset, expiry > row.at, let next = row.reset, next > row.at {
                if row.weekly == 0, next > expiry, !sameWindow(old, row) {
                    sawZero = true
                    continue
                }
                if sawZero, row.weekly == old.weekly, sameWindow(old, row) {
                    replays.insert(i)
                    continue
                }
            }
            sawZero = false
            lastPositive = row.account?.isEmpty == false && (row.weekly ?? 0) > 0 ? row : nil
        }
        return replays
    }

    private static func sameWindow(_ a: Observation, _ b: Observation) -> Bool {
        guard let x = a.reset, let y = b.reset else { return false }
        return x == y || (x > b.at && y > b.at && abs(y.timeIntervalSince(x)) <= 60)
    }
    private static func coversMidnight(_ a: Observation, _ b: Observation) -> Bool {
        guard a.account != nil, a.account == b.account, a.plan == b.plan,
              let old = a.weekly, let new = b.weekly, new >= old, sameWindow(a, b) else { return false }
        let age = b.at.timeIntervalSince(a.at)
        return new == old || age <= 300 ||
            (age <= 600 && a.plan?.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty == false &&
             a.reset.map { $0 > b.at } == true && b.reset.map { $0 > b.at } == true)
    }
    private static func covered(_ rows: [Observation], _ boundary: Date) -> Bool {
        if rows.contains(where: { $0.at == boundary && $0.weekly != nil && $0.account != nil }) { return true }
        guard let a = rows.last(where: { $0.at < boundary }), let b = rows.first(where: { $0.at > boundary }),
              coversMidnight(a, b) else { return false }
        return true
    }
}
