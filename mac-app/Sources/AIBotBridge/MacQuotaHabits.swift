import Foundation

// Aggregates only. No account names, raw samples, notification state or tokens.
// Access is serialized with the forecast by MacDataStore.
final class MacQuotaHabits {
    private struct Bucket: Codable {
        let day: Date
        let slot: Int
        var seconds = 0.0, delta = 0.0
    }
    private struct Profile: Codable {
        var buckets: [Bucket] = []
        var through = Date.distantPast
    }
    private struct Total {
        var days = Set<Date>()
        var seconds = 0.0, delta = 0.0
        var hours: Double { seconds / 3600 }
        mutating func add(_ bucket: Bucket) {
            days.insert(bucket.day)
            seconds += bucket.seconds
            delta += bucket.delta
        }
    }
    struct Rates {
        let calendar: Calendar
        let slots: [Int: Double]
        func rate(at date: Date) -> Double? {
            guard !slots.isEmpty else { return nil }
            let slot = calendar.component(.hour, from: date) / 2
            return slots[slot + (calendar.isDateInWeekend(date) ? 12 : 0)]
        }
    }

    private let calendar: Calendar
    private let file: MacProfileFile<[String: Profile]>?
    private var profiles = [String: Profile]()
    private var dirty = false
    private var day: Date?
    private var cutoff = Date.distantPast

    static func live() -> MacQuotaHabits {
        MacQuotaHabits(directory:MacProfileFile<[String:Profile]>.directory)
    }

    // Tests and non-live stores have no persistence unless explicitly supplied a directory.
    init(directory: URL? = nil, calendar: Calendar = .current) {
        self.calendar = calendar
        file = directory.map { dir in
            MacProfileFile<[String:Profile]>("quota-habits-v1.json", directory: dir, initial: { [:] }) { values in
                guard values.allSatisfy({ key, value in
                    key.count == 64 && value.buckets.count <= 360 && value.buckets.allSatisfy {
                        (0..<12).contains($0.slot) && $0.seconds > 0 && $0.delta >= 0
                    }
                }) else { throw CocoaError(.fileReadCorruptFile) }
            }
        }
        profiles = (try? file?.read()) ?? [:]
    }

    static func scope(provider: String, window: String, identity: String?, plan: String?) -> String {
        MacQuotaReading.fingerprint([provider,window,identity ?? "",plan ?? ""].joined(separator:"\0"))!
    }

    func advance(to date: Date) {
        let today = calendar.startOfDay(for: date)
        guard today != day else { return }
        day = today
        cutoff = calendar.date(byAdding:.day, value:-29, to:today)!
        for key in Array(profiles.keys) {
            let count = profiles[key]?.buckets.count
            profiles[key]?.buckets.removeAll { $0.day < cutoff || $0.day > today }
            if profiles[key]?.buckets.isEmpty == true { profiles[key] = nil }
            if count != profiles[key]?.buckets.count { dirty = true }
        }
    }

    func record(_ scope: String, from: Date, used: Double, to: Date, next: Double) {
        let elapsed = to.timeIntervalSince(from), delta = next - used
        guard used >= 0, used < 100, next <= 100, (0...100).contains(delta),
              elapsed > 0, elapsed <= 660, to > (profiles[scope]?.through ?? .distantPast) else { return }
        let midpoint = from.addingTimeInterval(elapsed / 2)
        guard midpoint >= cutoff, let day else { return }
        let start = calendar.startOfDay(for:midpoint)
        guard start <= day else { return }
        let slot = calendar.component(.hour,from:midpoint) / 2
        profiles[scope,default:Profile()].through = to
        if let index = profiles[scope]?.buckets.lastIndex(where:{ $0.day == start && $0.slot == slot }) {
            profiles[scope]?.buckets[index].seconds += elapsed
            profiles[scope]?.buckets[index].delta += delta
        } else {
            profiles[scope]?.buckets.append(Bucket(day:start,slot:slot,seconds:elapsed,delta:delta))
        }
        dirty = true
    }

    func flush() {
        guard dirty, let file else { return }
        // On failure preserve the original and retry with the next new sample,
        // not on every status refresh.
        dirty = false
        try? file.write(profiles)
    }

    // Build one table per new observation. A forecast can look up to 336 steps ahead.
    func rates(_ scope: String, at date: Date) -> Rates {
        let today = calendar.startOfDay(for: date)
        var slots = [Int:Total](), periods = [Int:Total]()
        func period(_ index: Int) -> Int {
            (index >= 12 ? 2 : 0) + ((4...10).contains(index % 12) ? 1 : 0)
        }
        for bucket in profiles[scope]?.buckets ?? [] where bucket.seconds >= 900 && bucket.day < today {
            let slot = bucket.slot + (calendar.isDateInWeekend(bucket.day) ? 12 : 0)
            slots[slot,default:Total()].add(bucket)
            periods[period(slot),default:Total()].add(bucket)
        }
        var result = [Int:Double]()
        for i in 0..<24 {
            guard let broad = periods[period(i)], broad.days.count >= 2, broad.seconds >= 7200 else { continue }
            let average = broad.delta / broad.hours
            if let local = slots[i], local.days.count >= 2, local.seconds >= 3600 {
                result[i] = (local.delta + 0.5 * average) / (local.hours + 0.5)
            } else {
                result[i] = average
            }
        }
        return Rates(calendar:calendar,slots:result)
    }
}
