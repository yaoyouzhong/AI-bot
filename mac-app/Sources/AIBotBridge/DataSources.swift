import CoreFoundation
import Foundation

struct MacDataExtras {
    let weather: WeatherSnapshot?
    let stocks: StockSnapshot?
    let systemMetrics: SystemMetricsSnapshot?
    let quotas: QuotaSnapshot?
    let music: MusicSnapshot?
    let musicCover: Data?
    var musicTab5Cover: Data? = nil
    var quotaTrend: MacQuotaTrend? = nil
    var quotaForecast: [String: MacQuotaEstimate]?
    var quotaReadings: [MacQuotaReading] = []
    var domesticQuotas: DomesticQuotaSnapshot? = nil

    static let empty = MacDataExtras(weather: nil, stocks: nil, systemMetrics: nil,
                                     quotas: nil, music: MusicSnapshot.empty(), musicCover: nil)
}

struct MacDataPreferences: Equatable {
    let city: String
    let latitude: Double?
    let longitude: Double?
    let symbols: [String]
    var automaticLocation = false
    var weatherProvider = "open-meteo"
    var qweatherHost = ""

    static func load(_ defaults: UserDefaults = .standard) -> MacDataPreferences {
        let city = defaults.string(forKey: "weather_city")?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let latitude = defaults.object(forKey: "weather_latitude") == nil
            ? nil : defaults.double(forKey: "weather_latitude")
        let longitude = defaults.object(forKey: "weather_longitude") == nil
            ? nil : defaults.double(forKey: "weather_longitude")
        let configured = defaults.stringArray(forKey: "stock_symbols") ?? ["sh000001"]
        return MacDataPreferences(city: city, latitude: latitude, longitude: longitude,
                                  symbols: configured.compactMap { MacDataService.normalizeStock($0) },
                                  automaticLocation: defaults.bool(forKey: "weather_automatic_location"),
                                  weatherProvider: defaults.string(forKey: "weather_provider") == "qweather" ? "qweather" : "open-meteo",
                                  qweatherHost: defaults.string(forKey: "qweather_api_host") ?? "")
    }

    func save(_ defaults: UserDefaults = .standard) {
        defaults.set(city, forKey: "weather_city")
        if let latitude { defaults.set(latitude, forKey: "weather_latitude") }
        else { defaults.removeObject(forKey: "weather_latitude") }
        if let longitude { defaults.set(longitude, forKey: "weather_longitude") }
        else { defaults.removeObject(forKey: "weather_longitude") }
        defaults.set(symbols, forKey: "stock_symbols")
        defaults.set(automaticLocation, forKey: "weather_automatic_location")
        defaults.set(weatherProvider, forKey: "weather_provider")
        defaults.set(qweatherHost, forKey: "qweather_api_host")
    }
}

final class MacDataStore {
    private let lock = NSLock()
    private let defaults: UserDefaults
    var weatherDefaults: UserDefaults { defaults }
    var quotaDefaults: UserDefaults { defaults }
    private let quotaHistory: MacQuotaHistory?
    private var weather: WeatherSnapshot?
    private var weatherNote = "天气：尚未刷新"
    var weatherDiagnostic: String { lock.lock(); defer { lock.unlock() }; return weatherNote }
    func weatherDiagnostic(_ note: String) { lock.lock(); weatherNote = note; lock.unlock() }
    private var stocks: StockSnapshot?
    private var systemMetrics: SystemMetricsSnapshot?
    var systemDiagnostic: String {
        lock.lock(); defer { lock.unlock() }
        guard let count = systemMetrics?.samples?.count, let sequence = systemMetrics?.sampleSequence else { return "网络曲线：等待采样" }
        return "网络曲线：\(count) 个样本 · 序号 \(sequence)"
    }
    private var quotas: QuotaSnapshot?
    private var domesticQuotas: DomesticQuotaSnapshot?
    private var domesticContent: [String: DomesticProviderQuotaSnapshot] = [:]
    private var forecast: MacQuotaForecast
    private var quotaRefreshes = 0
    // The three asynchronous collectors may finish on different UI ticks.
    // Defer only desktop alerts until this refresh has a complete result.
    func beginQuotaRefresh() { lock.lock(); quotaRefreshes += 1; lock.unlock() }
    func endQuotaRefresh() { lock.lock(); quotaRefreshes -= 1; lock.unlock() }
    private var claudeSession: Int?
    private var forecastIdentities = [String: String]()
    private var pendingCodexIdentity: (Date, String?)?
    private var domesticGenerations: [String: Int] = [:]
    private var initializedDomestic: Set<String> = []
    private var deepSeekUsageUpdatedAt: Date?
    private var deepSeekWeb: DomesticProviderQuotaSnapshot?
    private var music: MusicSnapshot = .empty()
    private var musicSampled = false
    private var musicCover: Data?
    private var musicTab5Cover: Data?
    private var musicArtworkNote = "音乐封面：等待采集"
    var musicArtworkDiagnostic: String { lock.lock(); defer { lock.unlock() }; return musicArtworkNote }
    func musicArtworkDiagnostic(_ note: String) { lock.lock(); musicArtworkNote = note; lock.unlock() }
    private let decoder: JSONDecoder = {
        let value = JSONDecoder()
        value.dateDecodingStrategy = .iso8601
        return value
    }()

    init(defaults: UserDefaults = .standard, quotaHistory: MacQuotaHistory? = nil,
         habits: MacQuotaHabits = MacQuotaHabits()) {
        forecast = MacQuotaForecast(habits:habits)
        self.defaults = defaults
        self.quotaHistory = quotaHistory
        // A legacy QWeather snapshot cannot prove a host, point or credential revision.
        // Restore QWeather only after matching the live query to its typed cache.
        if defaults.string(forKey: "weather_provider") != "qweather",
           let data = defaults.data(forKey: "weather_cache"),
           let value = try? decoder.decode(WeatherSnapshot.self, from: data), value.source != "qweather" {
            weather = value
            weather?.stale = true
            weather?.pressureChange3hHpa = nil
        }
        if let data = defaults.data(forKey: "stock_cache"),
           let value = try? decoder.decode(StockSnapshot.self, from: data) {
            stocks = StockSnapshot(quotes: value.quotes, updatedAt: value.updatedAt, stale: true)
        }
        if let data = defaults.data(forKey: "quota_cache"),
           let value = try? decoder.decode(QuotaSnapshot.self, from: data) {
            quotas = QuotaSnapshot(claude: Self.stale(value.claude), codex: Self.stale(value.codex))
        }
        if let data = defaults.data(forKey: MacAntigravityQuota.displayKey), data.count <= 16384,
           let sample = try? decoder.decode(AntigravityQuotaSnapshot.self, from: data),
           let cached = MacAntigravityQuota.display(sample, now: Date()) {
            if quotas == nil { quotas = QuotaSnapshot(claude:nil, codex:nil) }
            quotas?.antigravity = cached
        }
        if let data = defaults.data(forKey: "domestic_quota_cache"),
           let value = try? decoder.decode(DomesticQuotaSnapshot.self, from: data) {
            domesticQuotas = value
            for provider in MacDeviceRegistry.providers.map(\.0) { domesticQuotas?[provider] = value[provider].map(Self.staleDomestic) }
            let paired = defaults.data(forKey:"glm_paired_quota_cache_v1").flatMap { try? decoder.decode(DomesticProviderQuotaSnapshot.self,from:$0) }
            if paired == nil || paired != value.zhipu { domesticQuotas?.zhipu?.usedCost = nil }
        }
        deepSeekUsageUpdatedAt = defaults.object(forKey:"deepseek_usage_updated_at") as? Date
        initializedDomestic = Set(defaults.stringArray(forKey:"domestic_content_initialized") ?? [])
        if let data = defaults.data(forKey:"domestic_content_cache"),
           let values = try? decoder.decode([String:DomesticProviderQuotaSnapshot].self,from:data) {
            domesticContent = values.mapValues(Self.staleDomestic)
        }
        for provider in MacModelAccountCatalog.all.map(\.id) where provider != "deepseek" && !initializedDomestic.contains(provider) {
            if let legacy = domesticQuotas?[provider], let mode = defaults.string(forKey:"domestic_source_"+provider) {
                // A previous release could leave a different source's data in its single cache.
                if !(provider == "xiaomi" && mode == "api"), Self.matchesContent(legacy,provider:provider,mode:mode) {
                    domesticContent[provider+"|"+mode] = Self.normalizedDomestic(legacy)
                }
                initializedDomestic.insert(provider)
            }
        }
        persistDomesticContent()
        if let data = defaults.data(forKey:"deepseek_web_quota_cache_v1"), let value = try? decoder.decode(DomesticProviderQuotaSnapshot.self,from:data) { deepSeekWeb = Self.staleDomestic(value) }
        if deepSeekWeb == nil { domesticQuotas?.deepSeek?.usedCost = nil; deepSeekUsageUpdatedAt = nil }
    }

    func snapshot(now: Date = Date()) -> MacDataExtras {
        lock.lock()
        defer { lock.unlock() }
        var visibleDomestic = domesticQuotas
        for provider in initializedDomestic.intersection(Set(MacDeviceRegistry.providers.map(\.0))) {
            let mode = selectedDomesticModeLocked(provider)
            if visibleDomestic == nil { visibleDomestic = DomesticQuotaSnapshot(alibaba:nil,kimi:nil,miniMax:nil,deepSeek:nil) }
            visibleDomestic?[provider] = Self.visibleDomesticContent(domesticContent[provider+"|"+mode],provider:provider,mode:mode,now:now)
        }
        for provider in MacDeviceRegistry.providers.map(\.0) {
            let normalized = visibleDomestic?[provider].map(Self.normalizedDomestic)
            visibleDomestic?[provider] = normalized
        }
        if !Self.usageFresh(deepSeekUsageUpdatedAt,now:now) { visibleDomestic?.deepSeek?.usedCost = nil }
        var identities = forecastIdentities
        for (provider, generation) in domesticGenerations {
            identities[provider == "qwen" ? "alibaba" : provider] = String(generation)
        }
        let estimates = forecast.capture(now: now, quotas: quotas, domestic: visibleDomestic, identities: identities)
        return MacDataExtras(weather: weather, stocks: stocks, systemMetrics: systemMetrics,
                             quotas: quotas, music: music, musicCover: musicCover, musicTab5Cover: musicTab5Cover, quotaTrend: quotaHistory?.snapshot(),
                             quotaForecast: estimates.isEmpty ? nil : estimates, quotaReadings:quotaRefreshes == 0 ? forecast.readings : [],
                             domesticQuotas: visibleDomestic)
    }
    // Devices always receive the web account observation, never an API balance
    // paired with a different account's spending.
    func deviceSnapshot(now: Date = Date()) -> MacDataExtras {
        var result = snapshot(now: now)
        let web = deepSeekWebSnapshot(now: now)
        if result.domesticQuotas == nil, web != nil {
            result.domesticQuotas = DomesticQuotaSnapshot(alibaba: nil, kimi: nil, miniMax: nil, deepSeek: nil)
        }
        result.domesticQuotas?.deepSeek = web
        return result
    }
    private static func usageFresh(_ date: Date?, now: Date) -> Bool {
        guard let date else { return false }
        return now.timeIntervalSince(date) >= 0 && now.timeIntervalSince(date) < 24*60*60
    }
    func deepSeekUsageDate(now: Date = Date()) -> Date? {
        lock.lock(); defer { lock.unlock() }
        return Self.usageFresh(deepSeekUsageUpdatedAt,now:now) ? deepSeekUsageUpdatedAt:nil
    }
    func history(days: Int) -> MacQuotaTrend? { lock.lock(); defer { lock.unlock() }; return quotaHistory?.history(days: days) }
    func hourlyHistory(days: Int) -> [MacQuotaHistory.Observation] { lock.lock(); defer { lock.unlock() }; return quotaHistory?.hourly(days:days) ?? [] }
    func updateDeepSeekWeb(_ value: DomesticProviderQuotaSnapshot) {
        guard value.provider == "deepseek", value.balance != nil else { return }
        lock.lock(); defer { lock.unlock() }
        deepSeekWeb = value
        if let data = Self.encode(value) { defaults.set(data,forKey:"deepseek_web_quota_cache_v1") }
    }
    func markDeepSeekWebStale() { lock.lock(); defer { lock.unlock() }; deepSeekWeb?.stale = true }
    func deepSeekWebSnapshot(now: Date = Date()) -> DomesticProviderQuotaSnapshot? {
        lock.lock(); defer { lock.unlock() }
        var value = deepSeekWeb
        if !Self.usageFresh(value?.updatedAt,now:now) { value?.usedCost = nil; value?.stale = true }
        return value
    }
    private func selectedDomesticModeLocked(_ provider: String) -> String {
        let saved = defaults.string(forKey:"domestic_source_"+provider)
        if let saved, MacDomesticSources.modes(provider).contains(where:{$0.0 == saved}) { return saved }
        return MacDomesticSources.defaultMode(provider,legacy:domesticQuotas?[provider])
    }
    func selectedDomesticMode(_ provider: String) -> String {
        lock.lock(); defer { lock.unlock() }; return selectedDomesticModeLocked(provider)
    }
    private func persistDomesticContent() {
        defaults.set(Array(initializedDomestic).sorted(),forKey:"domestic_content_initialized")
        if let bytes = Self.encode(domesticContent) { defaults.set(bytes,forKey:"domestic_content_cache") }
    }
    @discardableResult
    func selectDomesticContent(_ provider: String, mode: String) -> Int {
        lock.lock(); defer { lock.unlock() }
        guard MacDomesticSources.modes(provider).contains(where:{$0.0 == mode}) else { return -1 }
        if !initializedDomestic.contains(provider), let legacy = domesticQuotas?[provider] {
            let oldMode = selectedDomesticModeLocked(provider)
            if !(provider == "xiaomi" && oldMode == "api"), Self.matchesContent(legacy,provider:provider,mode:oldMode) {
                domesticContent[provider+"|"+oldMode] = Self.normalizedDomestic(legacy)
            }
        }
        if selectedDomesticModeLocked(provider) != mode || !initializedDomestic.contains(provider) {
            domesticGenerations[provider,default:0] += 1
        }
        initializedDomestic.insert(provider)
        defaults.set(mode,forKey:"domestic_source_"+provider)
        persistDomesticContent()
        return domesticGenerations[provider,default:0]
    }
    func domesticGeneration(_ provider: String) -> Int {
        lock.lock(); defer { lock.unlock() }; return domesticGenerations[provider,default:0]
    }
    func domesticContentSnapshot(_ provider: String, mode: String, now: Date = Date()) -> DomesticProviderQuotaSnapshot? {
        lock.lock(); defer { lock.unlock() }
        if let value = domesticContent[provider+"|"+mode] { return Self.visibleDomesticContent(value,provider:provider,mode:mode,now:now) }
        if !(provider == "xiaomi" && mode == "api"), !initializedDomestic.contains(provider), selectedDomesticModeLocked(provider) == mode,
           let legacy = domesticQuotas?[provider], Self.matchesContent(legacy,provider:provider,mode:mode) { return Self.normalizedDomestic(legacy) }
        return nil
    }
    @discardableResult
    func updateDomesticContent(_ value: DomesticProviderQuotaSnapshot, provider: String, mode: String, generation: Int) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard selectedDomesticModeLocked(provider) == mode, domesticGenerations[provider,default:0] == generation,
              Self.matchesContent(value,provider:provider,mode:mode) else { return false }
        initializedDomestic.insert(provider)
        domesticContent[provider+"|"+mode] = Self.normalizedDomestic(value)
        persistDomesticContent()
        return true
    }
    func markDomesticContentStale(_ provider: String, mode: String, generation: Int) {
        lock.lock(); defer { lock.unlock() }
        guard selectedDomesticModeLocked(provider) == mode, domesticGenerations[provider,default:0] == generation else { return }
        domesticContent[provider+"|"+mode]?.stale = true
        persistDomesticContent()
    }
    func clearDomesticContent(_ provider: String, mode: String) {
        lock.lock(); defer { lock.unlock() }
        domesticContent.removeValue(forKey:provider+"|"+mode)
        if selectedDomesticModeLocked(provider) == mode { domesticGenerations[provider,default:0] += 1 }
        initializedDomestic.insert(provider); persistDomesticContent()
    }
    private static func visibleDomesticContent(_ input: DomesticProviderQuotaSnapshot?, provider: String, mode: String, now: Date) -> DomesticProviderQuotaSnapshot? {
        guard var value = input else { return nil }
        if provider == "xiaomi", mode == "api", let end = value.planResetsAt, now >= end {
            value.planPercent = nil; value.planResetsAt = nil; value.planWindowSeconds = nil; value.stale = true
        }
        return value
    }
    private static func matchesContent(_ value: DomesticProviderQuotaSnapshot, provider: String, mode: String) -> Bool {
        guard value.provider == (provider == "qwen" ? "alibaba":provider) else { return false }
        let wallet = mode == "balance" || (provider == "zhipu" && mode == "console") || (provider == "stepfun" && mode == "api")
        if wallet { return value.balance != nil && value.primaryPercent == nil && value.weeklyPercent == nil && value.planPercent == nil }
        guard value.balance == nil, value.primaryPercent != nil || value.weeklyPercent != nil || value.planPercent != nil else { return false }
        if provider == "xiaomi", mode == "api" { return value.planPercent != nil && value.planResetsAt != nil && value.planWindowSeconds != nil }
        if provider == "qwen" { return (mode == "coding") == (MacDomesticSources.displayName(value.plan) == "Coding Plan") }
        return true
    }
    private static func normalizedDomestic(_ input: DomesticProviderQuotaSnapshot) -> DomesticProviderQuotaSnapshot {
        var value = input; value.plan = MacDomesticSources.displayName(value.plan); return value
    }

    func updateDomestic(_ value: DomesticProviderQuotaSnapshot, deepSeekAPI: Bool = false, validatedGLMPair: Bool = false) {
        lock.lock(); defer { lock.unlock() }
        var current = domesticQuotas ?? DomesticQuotaSnapshot(alibaba: nil, kimi: nil, miniMax: nil, deepSeek: nil)
        var value = value
        if value.provider == "deepseek" {
            // API and web identities cannot be matched from the balance API.
            // Never attach a web account's spending to an API account snapshot.
            if deepSeekAPI { value.usedCost = nil; deepSeekUsageUpdatedAt = nil }
            else if value.usedCost != nil { deepSeekUsageUpdatedAt = value.updatedAt }
            else { deepSeekUsageUpdatedAt = nil }
            defaults.set(deepSeekUsageUpdatedAt,forKey:"deepseek_usage_updated_at")
        }
        current[value.provider] = value
        domesticQuotas = current
        if let data = Self.encode(current) { defaults.set(data, forKey: "domestic_quota_cache") }
        if value.provider == "zhipu" {
            if validatedGLMPair, value.usedCost != nil, let data = Self.encode(value) { defaults.set(data,forKey:"glm_paired_quota_cache_v1") }
            else { defaults.removeObject(forKey:"glm_paired_quota_cache_v1") }
        }
    }
    /// Pause does not alter account/source identity, credentials or quota
    /// numbers. Mark only the retained observation stale.
    func markDomesticQuotaPaused(_ provider:String) {
        lock.lock(); defer { lock.unlock() }
        if let old=domesticQuotas?[provider], !old.stale { domesticQuotas?[provider]=Self.staleDomestic(old) }
        let key=provider+"|"+selectedDomesticModeLocked(provider)
        if let old=domesticContent[key], !old.stale {
            domesticContent[key]=Self.staleDomestic(old); persistDomesticContent()
        }
        if provider=="deepseek" { deepSeekWeb?.stale=true }
    }
    func markDomesticStale(_ provider: String) {
        lock.lock(); defer { lock.unlock() }
        guard var current = domesticQuotas else { return }
        current[provider] = current[provider].map(Self.staleDomestic)
        domesticQuotas = current
    }
    func clearDomestic(_ provider: String) {
        lock.lock(); defer { lock.unlock() }; domesticQuotas?[provider] = nil
        domesticGenerations[provider, default: 0] += 1
        if provider == "deepseek" { deepSeekUsageUpdatedAt = nil; defaults.removeObject(forKey:"deepseek_usage_updated_at") }
        if provider == "zhipu" { defaults.removeObject(forKey:"glm_paired_quota_cache_v1") }
        if let current = domesticQuotas, let data = Self.encode(current) { defaults.set(data,forKey:"domestic_quota_cache") }
    }
    func clearDeepSeekForNewAccount() {
        lock.lock(); defer { lock.unlock() }
        domesticQuotas?.deepSeek = nil
        deepSeekUsageUpdatedAt = nil; defaults.removeObject(forKey:"deepseek_usage_updated_at")
        if let current = domesticQuotas, let data = Self.encode(current) { defaults.set(data, forKey: "domestic_quota_cache") }
    }
    private static func staleDomestic(_ value: DomesticProviderQuotaSnapshot) -> DomesticProviderQuotaSnapshot {
        var value = value; value.stale = true; return value
    }

    func clearWeather() {
        lock.lock()
        weather = nil
        lock.unlock()
        defaults.removeObject(forKey: "weather_cache")
    }

    @discardableResult
    func update(weather value: WeatherSnapshot, reuseSeries: Bool = true, currentStale: Bool? = nil) -> WeatherSnapshot {
        lock.lock()
        var value = value
        let pressureIsStale = (currentStale ?? value.stale) || value.pressureHpa == nil
        if let old = weather, old.city == value.city, old.source == value.source,
           old.utcOffsetSeconds == value.utcOffsetSeconds {
            if reuseSeries, value.hourly?.isEmpty != false, old.hourly?.isEmpty == false {
                value.hourly = old.hourly; value.hourlyStale = true
            }
            if reuseSeries, value.daily?.isEmpty != false, old.daily?.isEmpty == false {
                value.daily = old.daily; value.dailyStale = true
            }
            if value.airQualityIndex == nil, old.airQualityIndex != nil {
                value.airQualityIndex = old.airQualityIndex
                value.airQualityLabel = old.airQualityLabel
                value.airQualityStandard = old.airQualityStandard
                value.stale = true
            }
            if value.pm25 == nil, old.pm25 != nil {
                value.pm25 = old.pm25; value.pm25Index = nil; value.pm25Standard = nil
                value.stale = true
            }
            if value.pressureHpa == nil, old.pressureHpa != nil {
                value.pressureHpa = old.pressureHpa; value.pressureKind = old.pressureKind; value.stale = true
            }
        }
        if pressureIsStale { value.pressureChange3hHpa = nil }
        weather = value
        lock.unlock()
        if value.source != "qweather", let data = Self.encode(value) { defaults.set(data, forKey: "weather_cache") }
        return value
    }

    func update(stocks value: StockSnapshot) {
        lock.lock()
        stocks = value
        lock.unlock()
        if let data = Self.encode(value) { defaults.set(data, forKey: "stock_cache") }
    }

    func markWeatherStale(now: Date = Date()) {
        lock.lock()
        defer { lock.unlock() }
        if let value = weather, value.source == "qweather", let offset = value.utcOffsetSeconds {
            let today = MacWeatherForecast.formatter("yyyy-MM-dd", offset: offset).string(from: now)
            // High and low are required fields. Never label yesterday's range as today's.
            guard value.daily?.first?.date == today else { weather = nil; return }
            let hours = value.hourly?.filter { MacWeatherForecast.isLiveHour($0, now: now) }
            weather?.hourly = hours?.isEmpty == false ? hours : nil
        }
        weather?.stale = true
        weather?.pressureChange3hHpa = nil
    }

    func markStocksStale() {
        lock.lock()
        if let value = stocks { stocks = StockSnapshot(quotes: value.quotes, updatedAt: value.updatedAt, stale: true) }
        lock.unlock()
    }

    func update(systemMetrics value: SystemMetricsSnapshot) {
        lock.lock()
        systemMetrics = value
        lock.unlock()
    }

    func update(music value: MusicSnapshot) {
        lock.lock()
        defer { lock.unlock() }
        guard !musicSampled || value.updatedAt >= music.updatedAt else { return }
        musicSampled = true
        if value.title.isEmpty || value.title != music.title || value.artist != music.artist || value.album != music.album { musicCover = nil; musicTab5Cover = nil }
        var next=value;next.hasArtwork = !value.title.isEmpty && musicCover?.isEmpty == false
        music = next
    }

    func update(music value: MusicSnapshot, cover: Data, tab5Cover: Data? = nil) {
        lock.lock()
        defer { lock.unlock() }
        // Artwork may finish after a newer poll or a confirmed control readback.
        // Retain that playback sample, and never attach an old track's cover.
        if musicSampled, value.updatedAt < music.updatedAt {
            guard music.title == value.title, music.artist == value.artist,
                  music.album == value.album else { return }
        }
        let sameTrack = music.title == value.title && music.artist == value.artist && music.album == value.album
        var next = musicSampled && value.updatedAt < music.updatedAt ? music : value
        musicSampled = true
        next.hasArtwork = !next.title.isEmpty && !cover.isEmpty
        music = next
        musicCover = cover
        musicTab5Cover = tab5Cover ?? (sameTrack ? musicTab5Cover : nil)
    }

    func mergeQuotas(claude: ProviderQuotaSnapshot?, codex: ProviderQuotaSnapshot?, claudeSession: Int? = nil,
                     claudeAccount: String? = nil) {
        lock.lock()
        if claude != nil {
            if self.claudeSession != claudeSession { forecast.clear("claude") }
            self.claudeSession = claudeSession
            forecastIdentities["claude"] = claudeAccount
        }
        if let codex {
            let identity = pendingCodexIdentity?.0 == codex.updatedAt ? pendingCodexIdentity?.1 : nil
            if !codex.stale, let identity, let quotaHistory,
               forecastIdentities["codex"] != identity || quotas?.codex?.plan != codex.plan {
                forecast.restore(quotaHistory,at:codex.updatedAt,account:identity,plan:codex.plan)
            }
            forecastIdentities["codex"] = identity
        }
        let next = QuotaSnapshot(claude: claude ?? Self.stale(quotas?.claude),
                                 codex: Self.mergeCodex(codex, previous: quotas?.codex), antigravity:quotas?.antigravity)
        guard next.claude != nil || next.codex != nil || next.antigravity != nil else { lock.unlock(); return }
        quotas = next
        lock.unlock()
        if claude?.stale == false || codex?.stale == false,
           let data = Self.encode(QuotaSnapshot(claude:next.claude,codex:next.codex)) { defaults.set(data, forKey: "quota_cache") }
    }

    func mergeAntigravityQuota(_ fresh: AntigravityQuotaSnapshot?) {
        lock.lock(); defer { lock.unlock() }
        if let fresh, fresh.status == "ok", !fresh.stale {
            if let cached = MacAntigravityQuota.display(fresh, now: Date()), let bytes = Self.encode(cached) {
                defaults.set(bytes, forKey:MacAntigravityQuota.displayKey)
            } else if let old = quotas?.antigravity, old.updatedAt != nil,
                      MacAntigravityQuota.display(fresh, now: fresh.updatedAt ?? Date()) == nil {
                quotas?.antigravity = MacAntigravityQuota.merge(MacAntigravityQuota.missing("unsupported_format"),
                                                               previous: old)
                return
            }
        }
        forecastIdentities["gemini"] = fresh?.usageIdentity
        let previous=quotas?.antigravity
        var next=quotas ?? QuotaSnapshot(claude:nil,codex:nil)
        next.antigravity=fresh.map { MacAntigravityQuota.merge($0,previous:previous) }
        quotas=(next.claude == nil && next.codex == nil && next.antigravity == nil) ? nil:next
    }

    func markLocalQuotaPaused(_ provider:String) {
        lock.lock(); defer { lock.unlock() }
        guard let old=quotas else { return }
        switch provider {
        case "codex":
            if old.codex?.stale == false { quotas=QuotaSnapshot(claude:old.claude,codex:Self.stale(old.codex),antigravity:old.antigravity) }
        case "claude":
            if old.claude?.stale == false { quotas=QuotaSnapshot(claude:Self.stale(old.claude),codex:old.codex,antigravity:old.antigravity) }
        default: break
        }
    }

    func markAntigravityQuotaPaused() {
        lock.lock(); defer { lock.unlock() }
        guard let old = quotas?.antigravity, !old.stale else { return }
        quotas?.antigravity = AntigravityQuotaSnapshot(source:old.source,status:old.status,updatedAt:old.updatedAt,stale:true,groups:old.groups)
    }

    func recordCodexQuota(_ value: ProviderQuotaSnapshot, account: String?) {
        lock.lock(); defer { lock.unlock() }
        pendingCodexIdentity = (value.updatedAt, account)
        quotaHistory?.record(value, account: account)
    }

    static func mergeCodex(_ fresh: ProviderQuotaSnapshot?, previous: ProviderQuotaSnapshot?) -> ProviderQuotaSnapshot? {
        guard let fresh else { return stale(previous) }
        guard let previous, (fresh.resetCreditsAvailable ?? 0) > 0,
              fresh.resetCreditsAvailable == previous.resetCreditsAvailable,
              fresh.resetCreditExpiresAt.isEmpty, !previous.resetCreditExpiresAt.isEmpty else { return fresh }
        return ProviderQuotaSnapshot(provider: fresh.provider, plan: fresh.plan,
                                     primaryPercent: fresh.primaryPercent, primaryResetsAt: fresh.primaryResetsAt,
                                     weeklyPercent: fresh.weeklyPercent, weeklyResetsAt: fresh.weeklyResetsAt,
                                     resetCreditsAvailable: fresh.resetCreditsAvailable,
                                     resetCreditExpiresAt: previous.resetCreditExpiresAt,
                                     updatedAt: fresh.updatedAt, stale: true,
                                     primaryWindowSeconds: fresh.primaryWindowSeconds,
                                     weeklyWindowSeconds: fresh.weeklyWindowSeconds)
    }

    private static func stale(_ value: ProviderQuotaSnapshot?) -> ProviderQuotaSnapshot? {
        guard let value else { return nil }
        return ProviderQuotaSnapshot(provider: value.provider, plan: value.plan,
                                     primaryPercent: value.primaryPercent,
                                     primaryResetsAt: value.primaryResetsAt,
                                     weeklyPercent: value.weeklyPercent,
                                     weeklyResetsAt: value.weeklyResetsAt,
                                     resetCreditsAvailable: value.resetCreditsAvailable,
                                     resetCreditExpiresAt: value.resetCreditExpiresAt,
                                     updatedAt: value.updatedAt, stale: true,
                                     primaryWindowSeconds: value.primaryWindowSeconds,
                                     weeklyWindowSeconds: value.weeklyWindowSeconds)
    }

    private static func encode<T: Encodable>(_ value: T) -> Data? {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return try? encoder.encode(value)
    }
}

struct MacWeatherRefreshSchedule {
    struct Query: Equatable {
        let settings: MacDataPreferences
        let latitude: Double?
        let longitude: Double?

        init(_ preferences: MacDataPreferences, _ point: (Double, Double)?) {
            settings = .init(city: preferences.city, latitude: preferences.latitude, longitude: preferences.longitude,
                             symbols: [], automaticLocation: preferences.automaticLocation,
                             weatherProvider: preferences.weatherProvider, qweatherHost: preferences.qweatherHost)
            latitude = point?.0
            longitude = point?.1
        }
    }

    private var lastSuccess: (query: Query, tick: TimeInterval)?
    private var locationLost = false

    mutating func failed() { locationLost = true }
    func shouldFetch(_ query: Query, now: TimeInterval, force: Bool) -> Bool {
        guard let lastSuccess, !force, !locationLost else { return true }
        return query != lastSuccess.query || now - lastSuccess.tick >= 900
    }
    mutating func succeeded(_ query: Query, now: TimeInterval) {
        lastSuccess = (query, now)
        locationLost = false
    }
}

actor MacDataService {
    private let store: MacDataStore
    private let session: URLSession
    private var lastWeatherAttempt: TimeInterval = -.infinity
    private var wasQWeather = false
    private var weatherSchedule = MacWeatherRefreshSchedule()
    private var pressureHistory = MacWeatherPressureHistory()
    private var lastStockAttempt = Date.distantPast
    private var weatherTask: Task<Void, Never>?
    private var weatherPaused = false
    private var weatherGeneration = 0
    private var weatherScope: Data?
    private var parts: MacQWeatherCache
    private let clock: () -> Date
    private let locate: (Bool) async throws -> (Double, Double)
    private let systemPlace: (Double, Double, Date) async -> MacWeatherLocation.SystemPlace
    private let credential: (String) throws -> String
    private let qweather: MacQWeatherService
    private let demanded: (String) -> Bool

    init(store: MacDataStore, qweather: MacQWeatherService = MacQWeatherService(),
         clock: @escaping () -> Date = Date.init,
         locate: @escaping (Bool) async throws -> (Double, Double) = { try await MacWeatherLocation.shared.locate(prompt: $0) },
         systemPlace: @escaping (Double, Double, Date) async -> MacWeatherLocation.SystemPlace = {
             await MacWeatherLocation.shared.systemPlace(latitude: $0, longitude: $1, now: $2)
         },
         credential: @escaping (String) throws -> String = { try MacWeatherCredentialStore.shared.read(host: $0) },
         weatherSession: URLSession? = nil,
         demanded: @escaping (String) -> Bool = { _ in true }) {
        self.clock = clock
        self.locate = locate
        self.systemPlace = systemPlace
        self.credential = credential
        parts = MacQWeatherCache.restore(store.weatherDefaults)
        self.store = store
        self.qweather = qweather
        self.demanded = demanded
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 8
        configuration.timeoutIntervalForResource = 12
        session = weatherSession ?? URLSession(configuration: configuration)
    }

    func refreshDue(force: Bool = false, weatherReason: MacQWeatherCache.Reason = .timer) async {
        await refreshWeather(force: force, reason: weatherReason)
        let now = Date()
        if demanded("stocks") && (force || now.timeIntervalSince(lastStockAttempt) >= 5) {
            lastStockAttempt = now
            await refreshStocks()
        }
    }

    func weatherAuthorizationGranted() async {
        guard MacDataPreferences.load(store.weatherDefaults).automaticLocation else { return }
        await refreshWeather(force: true, reason: .authorization)
    }

    private func scope(_ preferences: MacDataPreferences) -> Data {
        let revision = store.weatherDefaults.string(forKey: "qweather_key_revision") ?? ""
        return MacQWeatherCache.scope(preferences, revision: revision)
    }

    private func refreshWeather(force: Bool, reason: MacQWeatherCache.Reason) async {
        guard demanded("weather") else {
            weatherPaused = true
            weatherTask?.cancel()
            weatherTask = nil
            return
        }
        if let running = weatherTask { await running.value; return }
        let resumed = weatherPaused
        weatherPaused = false
        if resumed { lastWeatherAttempt = -.infinity }
        weatherGeneration &+= 1
        let generation = weatherGeneration
        let task = Task {
            defer { if generation == weatherGeneration { weatherTask = nil } }
            var trigger: MacQWeatherCache.Reason = resumed ? .reconnect : reason
            while !Task.isCancelled && demanded("weather") {
                let p = MacDataPreferences.load(store.weatherDefaults)
                let identity = scope(p)
                await refresh(p, scope: identity, force: force, reason: trigger)
                guard !Task.isCancelled else { return }
                if !demanded("weather") { weatherPaused = true; return }
                if identity == scope(MacDataPreferences.load(store.weatherDefaults)) { return }
                trigger = .settings
            }
        }
        weatherTask = task
        await task.value
    }

    private func refresh(_ preferences: MacDataPreferences, scope identity: Data,
                         force: Bool, reason: MacQWeatherCache.Reason) async {
        let now = clock()
        let tick = now.timeIntervalSinceReferenceDate
        let q = preferences.weatherProvider == "qweather"
        let changed = weatherScope != identity
        // Stock/configuration refreshes must not reset the provider's cadence.
        guard changed || (force && !q) || reason == .authorization || !(0..<60).contains(tick - lastWeatherAttempt) else { return }
        if changed && (q || wasQWeather) {
            store.clearWeather()
            pressureHistory = MacWeatherPressureHistory()
        }
        if !q && !parts.scope.isEmpty {
            parts = MacQWeatherCache()
            store.weatherDefaults.removeObject(forKey: MacQWeatherCache.storageKey)
        }
        lastWeatherAttempt = tick
        wasQWeather = q
        weatherScope = identity
        func stillCurrent() -> Bool {
            !Task.isCancelled && demanded("weather") && identity == scope(MacDataPreferences.load(store.weatherDefaults))
        }
        do {
            let point = preferences.automaticLocation ? try await locate(false) : nil
            guard stillCurrent() else { return }
            let query = MacWeatherRefreshSchedule.Query(preferences, point)
            var value: WeatherSnapshot
            if q {
                let previous = parts.anchor
                let stable = try parts.select(scope: identity, point: point)
                let moved = previous != nil && previous != parts.anchor
                if moved {
                    store.clearWeather()
                    pressureHistory = MacWeatherPressureHistory()
                }
                let context = MacQWeatherService.Context(host: preferences.qweatherHost,
                    key: try credential(preferences.qweatherHost), now: now,
                    reason: moved && !changed ? .movement : reason, store: store,
                    allowed: { [demanded] in demanded("weather") })
                let place = await displayPlace(preferences, stable, now)
                guard stillCurrent() else { return }
                let next = try await qweather.collect(parts, settings: preferences, point: stable,
                                                      mainland: place.mainland, context: context)
                guard stillCurrent() else { return }
                parts = next
                parts.save(store.weatherDefaults)
                value = try parts.snapshot(now: now, label: place.name)
            } else {
                guard weatherSchedule.shouldFetch(query, now: tick, force: changed) else { return }
                store.weatherDiagnostic("天气：正在查询…")
                value = try await fetchMeteo(preferences, point: point, automatic: true)
                guard stillCurrent() else { return }
                weatherSchedule.succeeded(query, now: tick)
            }
            // Weather scope and movement already reset history. No provider coordinates in the key.
            let pressureKey = q ? "qweather" : value.pressureLocation.map { "\(value.source)|\(value.pressureKind ?? "")|\($0)" } ?? ""
            if !q || !parts.currentStale {
                value.pressureChange3hHpa = pressureHistory.observe(identity: pressureKey, at: value.pressureObservedAt,
                                                                    pressure: value.pressureHpa, now: now)
            }
            let saved = store.update(weather: value, reuseSeries: !q, currentStale: q ? parts.currentStale : nil)
            store.weatherDiagnostic(Self.forecastNote(saved))
        } catch {
            guard stillCurrent() else { return }
            weatherSchedule.failed()
            store.markWeatherStale(now: now)
            let note = (error as? MacWeatherLocation.Failure)?.errorDescription ??
                (error as? MacQWeatherService.Failure)?.errorDescription ??
                "天气：查询失败，已保留上次成功数据。"
            store.weatherDiagnostic(note)
        }
    }

    /// Always exercise the draft. Preview never changes the live baselines or retry deadlines.
    func previewWeather(_ preferences: MacDataPreferences, draftKey: String? = nil) async throws -> WeatherSnapshot {
        let point = preferences.automaticLocation ? try await locate(true) : nil
        guard preferences.weatherProvider == "qweather" else { return try await fetchMeteo(preferences, point: point) }
        let host = preferences.qweatherHost
        let context = MacQWeatherService.Context(host: host, key: try draftKey ?? credential(host),
                                                 now: clock(), reason: .preview, store: store)
        let place = await displayPlace(preferences, point, context.now)
        let cache = try await qweather.collect(MacQWeatherCache(), settings: preferences, point: point,
                                               mainland: place.mainland, context: context)
        return try cache.snapshot(now: context.now, label: place.name)
    }

    private func displayPlace(_ preferences: MacDataPreferences, _ point: (Double, Double)?,
                              _ now: Date) async -> MacWeatherLocation.SystemPlace {
        if let point { return await systemPlace(point.0, point.1, now) }
        return .init(name: preferences.city.isEmpty ? "当前位置" : preferences.city)
    }

    private func fetchMeteo(_ preferences: MacDataPreferences, point: (Double, Double)?, automatic: Bool = false) async throws -> WeatherSnapshot {
        func checkDemand() throws {
            if automatic && (Task.isCancelled || !demanded("weather")) { throw CancellationError() }
        }
        try checkDemand()
        let location: (latitude: Double, longitude: Double, label: String)
        if let (latitude, longitude) = point {
            location = (latitude, longitude, await MacWeatherLocation.shared.placeName(latitude: latitude, longitude: longitude))
        } else if let resolved = try await resolveLocation(preferences) {
            location = resolved
        } else {
            throw MacTab5LocalError.invalid("请选择自动定位或填写城市。")
        }
        let coordinate = String(format: "latitude=%.6f&longitude=%.6f", locale: Locale(identifier: "en_US_POSIX"),
                                location.latitude, location.longitude)
        let forecast = URL(string: "https://api.open-meteo.com/v1/forecast?\(coordinate)&current=temperature_2m,relative_humidity_2m,weather_code,pressure_msl&hourly=temperature_2m,weather_code,precipitation_probability&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,precipitation_sum,sunrise,sunset,daylight_duration&forecast_days=7&timezone=auto")!
        let air = URL(string: "https://air-quality-api.open-meteo.com/v1/air-quality?\(coordinate)&current=us_aqi,pm2_5,us_aqi_pm2_5")!
        try checkDemand()
        let (forecastData, forecastResponse) = try await session.data(from: forecast)
        guard (forecastResponse as? HTTPURLResponse)?.statusCode == 200 else {
            throw DataError.invalidResponse
        }
        try checkDemand()
        var airData: Data?
        if let (data, response) = try? await session.data(from: air),
           (response as? HTTPURLResponse)?.statusCode == 200 {
            airData = data
        }
        return try Self.parseWeather(forecast: forecastData, air: airData, city: location.label)
    }

    private static func forecastNote(_ value: WeatherSnapshot) -> String {
        "天气：\(value.source == "qweather" ? "和风天气" : "Open-Meteo") 已更新 · \(value.hourly?.count ?? 0) 小时 / \(value.daily?.count ?? 0) 天" +
        ((value.stale || value.hourlyStale == true || value.dailyStale == true) ? " · 部分数据为缓存" : "") +
        value.weatherAttributions.map { "\n" + $0 }.joined()
    }

    private func refreshStocks() async {
        let symbols = MacDataPreferences.load().symbols.prefix(20)
        guard !symbols.isEmpty,
              let url = URL(string: "https://qt.gtimg.cn/q=" + symbols.joined(separator: ",")) else { return }
        do {
            var request = URLRequest(url: url)
            request.setValue("AI-bot/0.1", forHTTPHeaderField: "User-Agent")
            let (data, response) = try await session.data(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw DataError.invalidResponse }
            let encoding = String.Encoding(rawValue:
                CFStringConvertEncodingToNSStringEncoding(
                    CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue)))
            guard let text = String(data: data, encoding: encoding) else { throw DataError.invalidResponse }
            let quotes = Self.parseStocks(text, order: Array(symbols))
            guard !quotes.isEmpty else { throw DataError.invalidResponse }
            store.update(stocks: StockSnapshot(quotes: quotes, updatedAt: Date(), stale: false))
        } catch {
            store.markStocksStale()
        }
    }

    private func resolveLocation(_ preferences: MacDataPreferences) async throws
        -> (latitude: Double, longitude: Double, label: String)? {
        if let latitude = preferences.latitude, let longitude = preferences.longitude,
           (-90...90).contains(latitude), (-180...180).contains(longitude) {
            return (latitude, longitude, preferences.city.isEmpty ? "当前位置" : preferences.city)
        }
        guard !preferences.city.isEmpty else { return nil }
        var components = URLComponents(string: "https://geocoding-api.open-meteo.com/v1/search")!
        components.queryItems = [
            URLQueryItem(name: "count", value: "1"), URLQueryItem(name: "language", value: "zh"),
            URLQueryItem(name: "format", value: "json"), URLQueryItem(name: "name", value: preferences.city)
        ]
        let (data, response) = try await session.data(from: components.url!)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw DataError.invalidResponse }
        let decoded = try JSONDecoder().decode(GeocodingResponse.self, from: data)
        guard let result = decoded.results?.first else { return nil }
        return (result.latitude, result.longitude, result.name)
    }

    static func parseWeather(forecast: Data, air: Data?, city: String, now: Date = Date()) throws
        -> WeatherSnapshot {
        let weather = try JSONDecoder().decode(ForecastResponse.self, from: forecast)
        guard let high = weather.daily.temperatureMax.first,
              let low = weather.daily.temperatureMin.first else { throw DataError.invalidResponse }
        var value = WeatherSnapshot(city: city, condition: condition(weather.current.code),
                               temperature: weather.current.temperature, high: high, low: low,
                               humidity: Int(weather.current.humidity.rounded()), weatherCode: weather.current.code,
                               pm25: nil, airQualityIndex: nil,
                               source: "open-meteo", updatedAt: now, stale: false)
        MacWeatherForecast.addMeteoAir(air, to: &value)
        try MacWeatherForecast.addMeteo(forecast, to: &value, now: now)
        return value
    }

    static func parseStocks(_ text: String, order: [String]) -> [StockQuote] {
        var values: [String: StockQuote] = [:]
        for rawLine in text.split(whereSeparator: \.isNewline) {
            let line = String(rawLine).trimmingCharacters(in: .whitespacesAndNewlines)
            guard line.hasPrefix("v_"), let equals = line.firstIndex(of: "=") else { continue }
            guard let symbol = normalizeStock(String(line[line.index(line.startIndex, offsetBy: 2)..<equals])) else { continue }
            let body = line[line.index(after: equals)...].trimmingCharacters(in: CharacterSet(charactersIn: "\";\r"))
            let fields = body.split(separator: "~", omittingEmptySubsequences: false).map(String.init)
            guard fields.count > 32, let price = Double(fields[3]), let change = Double(fields[31]),
                  let percent = Double(fields[32]) else { continue }
            let trend = change > 0 ? 1 : change < 0 ? -1 : 0
            let percentText = trend > 0 ? String(format: "+%.2f%%", percent)
                : String(format: "%.2f%%", percent)
            values[symbol] = StockQuote(symbol: symbol, code: String(symbol.dropFirst(2)),
                                        name: fields[1].trimmingCharacters(in: .whitespaces),
                                        price: String(format: abs(price) < 1 ? "%.3f" : "%.2f", price),
                                        changePercent: percentText, trend: trend)
        }
        return order.compactMap { normalizeStock($0) }.compactMap { values[$0] }.prefix(20).map { $0 }
    }

    static func normalizeStock(_ input: String) -> String? {
        var value = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if value.count == 6 && value.allSatisfy(\.isNumber) {
            if value.first == "6" { value = "sh" + value }
            else if value.first == "0" || value.first == "3" { value = "sz" + value }
            else if value.first == "4" || value.first == "8" { value = "bj" + value }
        }
        guard value.count > 2 else { return nil }
        let market = value.prefix(2).lowercased()
        guard ["sh", "sz", "bj", "hk", "us"].contains(market) else { return nil }
        return market + value.dropFirst(2).uppercased()
    }

    static func condition(_ code: Int) -> String {
        switch code {
        case 0: return "晴"
        case 1, 2: return "多云"
        case 3: return "阴"
        case 45, 48: return "雾"
        case 51, 53, 55, 56, 57: return "毛毛雨"
        case 61, 63, 65, 66, 67, 80, 81, 82: return "雨"
        case 71, 73, 75, 77, 85, 86: return "雪"
        case 95, 96, 99: return "雷雨"
        default: return "未知"
        }
    }

    private enum DataError: Error { case invalidResponse }
    private struct ForecastResponse: Decodable {
        let current: Current
        let daily: Daily
        struct Current: Decodable {
            let temperature: Double
            let humidity: Double
            let code: Int
            enum CodingKeys: String, CodingKey {
                case temperature = "temperature_2m", humidity = "relative_humidity_2m", code = "weather_code"
            }
        }
        struct Daily: Decodable {
            let temperatureMax: [Double]
            let temperatureMin: [Double]
            enum CodingKeys: String, CodingKey {
                case temperatureMax = "temperature_2m_max", temperatureMin = "temperature_2m_min"
            }
        }
    }
    private struct GeocodingResponse: Decodable {
        let results: [Result]?
        struct Result: Decodable { let name: String; let latitude: Double; let longitude: Double }
    }
}
