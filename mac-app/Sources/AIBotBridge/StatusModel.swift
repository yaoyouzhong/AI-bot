import Foundation

struct ToolState: Codable, Equatable {
    var state: String
    var ageSeconds: Int64?
    var needsInput: Bool = false
    var completionActive: Bool = false
    var completionSequence: Int64 = 0
    var completionAt: Int64 = 0
    var tokensToday: Int64 = 0
    var running: Int? = nil
    // Local correlation only. Never serialize App IDs, paths or labels in a public snapshot.
    var geminiFocus: MacGeminiActivity.Focus? = nil
    private enum CodingKeys: String, CodingKey {
        case state, ageSeconds, needsInput, completionActive, completionSequence, completionAt, tokensToday, running
    }

    func withPresence(_ online: Bool?) -> Self {
        guard let online else { return self }
        var value = self
        if !online {
            value.state = "offline"
            value.running = nil
            value.geminiFocus = nil
            value.needsInput = false
            value.completionActive = false
        } else if state == "offline" {
            value.state = "idle"
        }
        return value
    }
}

struct WeatherSnapshot: Codable, Equatable {
    let city: String
    let condition: String
    let temperature: Double
    let high: Double
    let low: Double
    let humidity: Int
    let weatherCode: Int
    var pm25: Double?
    var airQualityIndex: Int?
    let source: String
    let updatedAt: Date
    var stale: Bool
    var utcOffsetSeconds: Int? = nil
    var hourly: [MacWeatherHour]? = nil
    var daily: [MacWeatherDay]? = nil
    var hourlyStale: Bool? = nil
    var dailyStale: Bool? = nil
    var airQualityLabel: String? = nil
    var airQualityStandard: String? = nil
    var pressureHpa: Double? = nil
    var pressureKind: String? = nil
    var pressureChange3hHpa: Double? = nil
    var pm25Index: Int? = nil
    var pm25Standard: String? = nil
    var animation: String? = nil
    var pressureObservedAt: Date? = nil
    var pressureLocation: String? = nil
    // Desktop display metadata; never serialize onto the existing device protocol.
    var weatherAttributions: [String] = []

    enum CodingKeys: String, CodingKey {
        case city, condition, temperature, high, low, humidity, weatherCode, pm25, airQualityIndex, source, updatedAt, stale
        case utcOffsetSeconds, hourly, daily, hourlyStale, dailyStale, airQualityLabel, airQualityStandard
        case pressureHpa, pressureKind, pressureChange3hHpa, pm25Index, pm25Standard, animation
    }
}

struct MacWeatherHour: Codable, Equatable {
    let time: String
    let condition: String
    let temperature: Double?
    let rainProbability: Double?
}

struct MacWeatherDay: Codable, Equatable {
    let date: String
    let condition: String
    let low: Double?
    let high: Double?
    let rainProbability: Double?
    let precipitationMm: Double?
    let sunrise: String?
    let sunset: String?
    let daylightSeconds: Double?
}

struct StockQuote: Codable, Equatable {
    let symbol: String
    let code: String
    let name: String
    let price: String
    let changePercent: String
    let trend: Int
}

struct StockSnapshot: Codable, Equatable {
    let quotes: [StockQuote]
    let updatedAt: Date
    let stale: Bool
}

struct SystemMetricsSnapshot: Codable, Equatable {
    let cpuPercent: Double
    let memoryPercent: Double
    let uploadBytesPerSecond: Int64
    let downloadBytesPerSecond: Int64
    let updatedAt: Date
    var sampleSession: String? = nil
    var sampleSequence: Int64? = nil
    var samples: [MacNetworkSample]? = nil
    // Internal freshness: network publication must not renew old CPU/VM data.
    var pressureObservedAt: Date? = nil
    var diskObservation: MacDiskObservation? = nil
    private enum CodingKeys: String, CodingKey {
        case cpuPercent, memoryPercent, uploadBytesPerSecond, downloadBytesPerSecond, updatedAt
        case sampleSession, sampleSequence, samples
    }
}

struct MacNetworkSample: Codable, Equatable {
    let upload: Int64
    let download: Int64
}

struct ProviderQuotaSnapshot: Codable, Equatable {
    let provider: String
    let plan: String?
    let primaryPercent: Double?
    let primaryResetsAt: Date?
    let weeklyPercent: Double?
    let weeklyResetsAt: Date?
    let resetCreditsAvailable: Int?
    let resetCreditExpiresAt: [Int64]
    let updatedAt: Date
    let stale: Bool
    var primaryWindowSeconds: Int64? = nil
    var weeklyWindowSeconds: Int64? = nil
}

struct QuotaSnapshot: Codable, Equatable {
    let claude: ProviderQuotaSnapshot?
    let codex: ProviderQuotaSnapshot?
    var antigravity: AntigravityQuotaSnapshot? = nil
}

// Account observations from official read-only endpoints or authorized consoles.
struct DomesticProviderQuotaSnapshot: Codable, Equatable {
    let provider: String
    var plan: String?
    let primaryPercent: Double?
    let primaryResetsAt: Date?
    let weeklyPercent: Double?
    let weeklyResetsAt: Date?
    let balance: Double?
    var usedCost: Double?
    let currency: String?
    let updatedAt: Date
    var stale: Bool
    var planPercent: Double? = nil
    var planResetsAt: Date? = nil
    var primaryWindowSeconds: Int64? = nil
    var weeklyWindowSeconds: Int64? = nil
    var planWindowSeconds: Int64? = nil
    var planExpiresAt: Date? = nil
}

struct DomesticQuotaSnapshot: Codable, Equatable {
    var alibaba: DomesticProviderQuotaSnapshot?
    var kimi: DomesticProviderQuotaSnapshot?
    var miniMax: DomesticProviderQuotaSnapshot?
    var deepSeek: DomesticProviderQuotaSnapshot?
    var zhipu: DomesticProviderQuotaSnapshot? = nil
    var stepFun: DomesticProviderQuotaSnapshot? = nil
    var baidu: DomesticProviderQuotaSnapshot? = nil
    var xiaomi: DomesticProviderQuotaSnapshot? = nil
    subscript(_ provider: String) -> DomesticProviderQuotaSnapshot? {
        get { switch provider { case "qwen", "alibaba": return alibaba; case "kimi": return kimi; case "minimax": return miniMax; case "deepseek": return deepSeek; case "zhipu": return zhipu; case "stepfun": return stepFun; case "baidu": return baidu; case "xiaomi": return xiaomi; default: return nil } }
        set { switch provider { case "qwen", "alibaba": alibaba = newValue; case "kimi": kimi = newValue; case "minimax": miniMax = newValue; case "deepseek": deepSeek = newValue; case "zhipu": zhipu = newValue; case "stepfun": stepFun = newValue; case "baidu": baidu = newValue; case "xiaomi": xiaomi = newValue; default: break } }
    }
}

struct MusicSnapshot: Codable, Equatable {
    var hasArtwork: Bool? = nil
    let title: String
    let artist: String
    let album: String
    let playing: Bool
    let elapsedSeconds: Double
    let durationSeconds: Double
    let updatedAt: Date

    // The device advances between status frames. Anchor every outgoing clock
    // to its actual sample, never to the age of the surrounding status cache.
    func timeline(at now: Date) -> (elapsed: Double, available: Bool) {
        let age = now.timeIntervalSince(updatedAt)
        guard age >= 0, age <= 3 else { return (elapsedSeconds, false) }
        let elapsed = elapsedSeconds + (playing ? age : 0)
        return (durationSeconds > 0 ? min(durationSeconds, elapsed) : elapsed, true)
    }

    static func changedUrgently(from previous: MusicSnapshot?, to current: MusicSnapshot?) -> Bool {
        guard let previous, let current else { return (previous == nil) != (current == nil) }
        guard previous.title == current.title, previous.artist == current.artist,
              previous.album == current.album, previous.playing == current.playing,
              previous.durationSeconds == current.durationSeconds else { return true }
        let expected = previous.elapsedSeconds + (previous.playing ? max(0, current.updatedAt.timeIntervalSince(previous.updatedAt)) : 0)
        let bounded = previous.durationSeconds > 0 ? min(previous.durationSeconds, expected) : expected
        return abs(current.elapsedSeconds - bounded) > 2
    }

    static func empty(at date: Date = Date()) -> MusicSnapshot {
        MusicSnapshot(title: "", artist: "", album: "", playing: false,
                      elapsedSeconds: 0, durationSeconds: 0, updatedAt: date)
    }
}

struct MacStatusSnapshot: Codable {
    let version: Int
    let time: String
    let epochUtc: Int64
    let utcOffsetSeconds: Int
    let capturedAt: Date
    let codex: ToolState
    let claude: ToolState
    let musicPlaying: Bool?
    let weather: WeatherSnapshot?
    let stocks: StockSnapshot?
    let systemMetrics: SystemMetricsSnapshot?
    let quotas: QuotaSnapshot?
    let music: MusicSnapshot?
    var displayPolicy: MacDisplayPolicy? = nil
    var domesticActivity: MacDomesticActivity? = nil
    var domesticQuotas: DomesticQuotaSnapshot? = nil
    var followApp: String? = nil
    var quotaTrend: MacQuotaTrend? = nil
    var tab5Configuration: [String:Bool]? = nil
    var gemini: ToolState?
    var quotaForecast: [String: MacQuotaEstimate]?

    // Forecasts are added only to the paired TAB5 projection.
    private enum CodingKeys: String, CodingKey {
        case version, time, epochUtc, utcOffsetSeconds, capturedAt, codex, claude, musicPlaying
        case weather, stocks, systemMetrics, quotas, music, displayPolicy, domesticActivity
        case domesticQuotas, followApp, quotaTrend, tab5Configuration, gemini
    }
}

final class SessionActivityReader {
    let signals = MacActivitySignals()
    private let metadata: MacActivitySampler
    private let lock = NSLock()
    private var selectedMode: String?
    private let follow=MacAutoFollowTracker()
    init(metadata: MacActivitySampler = MacActivitySampler()) { self.metadata = metadata }
    func select(_ mode: String) { lock.lock(); selectedMode=mode; lock.unlock() }
    private let fileManager = FileManager.default
    private let encoder: JSONEncoder = {
        let value = JSONEncoder()
        value.dateEncodingStrategy = .iso8601
        return value
    }()

    func capture(extras: MacDataExtras = .empty) -> MacStatusSnapshot {
        lock.lock(); defer { lock.unlock() }
        let now = Date()
        let activity = metadata.capture(now: now)
        var domestic=activity.domestic
        let claude=signals.apply("claude",raw:activity.claude,now:now)
        if let active = domestic?.activeProvider,
           let observed = domestic?.providers?[active]?.lastActivity,
           let recent = signals.recentClaudeState(after: observed, now: now) {
            domestic?.state = recent.state; domestic?.needsInput = recent.needsInput
        }
        var snapshot = MacStatusSnapshot(
            version: 1,
            time: Self.clockString(now),
            epochUtc: Int64(now.timeIntervalSince1970),
            utcOffsetSeconds: TimeZone.current.secondsFromGMT(for: now),
            capturedAt: now,
            codex: MacDisplayPolicy.displayCodexState(signals.apply("codex", raw: activity.codex, now: now), epoch:Int64(now.timeIntervalSince1970)).withPresence(activity.codexOnline),
            claude: claude.withPresence(activity.claudeOnline),
            musicPlaying: extras.music?.playing ?? false,
            weather: extras.weather,
            stocks: extras.stocks,
            systemMetrics: extras.systemMetrics,
            quotas: extras.quotas,
            music: extras.music,
            displayPolicy: MacDisplayPolicy.load(selected: selectedMode),
            domesticActivity: domestic
        )
        snapshot.followApp=follow.update(snapshot,milliseconds:Int64(ProcessInfo.processInfo.systemUptime*1000))
        snapshot.quotaTrend = extras.quotaTrend
        snapshot.quotaForecast = extras.quotaForecast
        snapshot.gemini = activity.gemini
        snapshot.domesticQuotas = extras.domesticQuotas
        return snapshot
    }

    func json(extras: MacDataExtras = .empty) -> Data {
        (try? encoder.encode(capture(extras: extras))) ?? Data("{\"version\":1}".utf8)
    }

    private func state(in root: URL, now: Date) -> ToolState {
        guard let enumerator = fileManager.enumerator(
            at: root,
            includingPropertiesForKeys: [.contentModificationDateKey, .isRegularFileKey],
            options: [.skipsHiddenFiles]
        ) else { return ToolState(state: "offline", ageSeconds: nil) }

        var newest: Date?
        for case let file as URL in enumerator where file.pathExtension == "jsonl" {
            guard let values = try? file.resourceValues(forKeys: [.contentModificationDateKey, .isRegularFileKey]),
                  values.isRegularFile == true,
                  let modified = values.contentModificationDate else { continue }
            if newest == nil || modified > newest! { newest = modified }
        }
        guard let newest else { return ToolState(state: "offline", ageSeconds: nil) }
        let age = max(0, Int64(now.timeIntervalSince(newest)))
        return ToolState(state: Self.classify(ageSeconds: age), ageSeconds: age)
    }

    static func classify(ageSeconds: Int64) -> String {
        if ageSeconds < 90 { return "working" }
        if ageSeconds <= 900 { return "idle" }
        return "offline"
    }

    private func home(_ relativePath: String) -> URL {
        fileManager.homeDirectoryForCurrentUser.appendingPathComponent(relativePath)
    }

    private static func clockString(_ date: Date) -> String {
        let values = Calendar.current.dateComponents([.hour, .minute, .second], from: date)
        return String(format: "%02d:%02d:%02d", values.hour ?? 0, values.minute ?? 0, values.second ?? 0)
    }
}
