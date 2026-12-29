import Foundation

// Accessed under the service lock. A cache hit supplies titles only.
struct MacGeminiCatalogIndex {
    private var rows = [MacAntigravitySessionChoice]()
    private var version = 0
    private var sampled = -TimeInterval.infinity
    private var next = -TimeInterval.infinity

    mutating func clear() {
        rows.removeAll()
        sampled = -.infinity
        next = -.infinity
    }

    // A completed empty or failed lookup still permits an explicit foreground read.
    var hasCompletedScan: Bool { next.isFinite }

    func due(_ now: TimeInterval) -> Bool { now >= next || now < sampled }
    func revision(at now: TimeInterval) -> Int {
        !rows.isEmpty && (0..<30).contains(now - sampled) ? version : 0
    }
    func choices(at now: TimeInterval) -> [MacAntigravitySessionChoice]? {
        revision(at: now) > 0 ? rows : nil
    }

    mutating func record(_ values: [MacAntigravitySessionChoice]?, at now: TimeInterval) {
        next = now + (values == nil ? 1.5 : 10)
        guard let values else {
            if revision(at: now) == 0 { rows.removeAll() }
            return
        }
        if !values.isEmpty && (revision(at: now) == 0 || !rows.elementsEqual(values, by: {
            $0.id == $1.id && $0.directory == $1.directory && $0.groupKey == $1.groupKey && $0.title == $1.title
        })) { version += 1 }
        rows = values
        sampled = now
    }
}
