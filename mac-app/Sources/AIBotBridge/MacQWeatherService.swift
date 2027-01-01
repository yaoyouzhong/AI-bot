import Foundation
import Security

final class MacWeatherCredentialStore {
    static let shared = MacWeatherCredentialStore()
    private let lock = NSLock()
    private var cached: [String: String] = [:]
    func save(_ raw: String, host: String) throws {
        guard MacQWeatherService.validHost(host) else { throw MacQWeatherService.Failure.configuration }
        let key = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (8...512).contains(key.utf8.count), key.utf8.allSatisfy({ (33...126).contains($0) }) else {
            throw MacQWeatherService.Failure.configuration
        }
        lock.lock(); defer { lock.unlock() }
        try MacKeychainAccess.save("qweather-api-key-v1:" + host, Data(key.utf8))
        cached[host] = key
    }
    func read(host: String) throws -> String {
        guard MacQWeatherService.validHost(host) else { throw MacQWeatherService.Failure.configuration }
        lock.lock(); defer { lock.unlock() }
        if let key = cached[host] { return key }
        guard let data = try MacKeychainAccess.read("qweather-api-key-v1:" + host),
              let key = String(data: data, encoding: .utf8), !key.isEmpty else {
            throw MacQWeatherService.Failure.credential
        }
        cached[host] = key; return key
    }
}

private final class MacWeatherNoRedirect: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

actor MacQWeatherService {
    enum Failure: LocalizedError {
        case configuration, credential, response, http(Int)
        var errorDescription: String? {
            switch self {
            case .configuration: return "和风天气：请填写控制台分配的 API Host 和 API Key。"
            case .credential: return "和风天气：请在设置中保存该 Host 的 API Key，或允许钥匙串访问。"
            case .response: return "和风天气：数据暂不可用，已保留上次成功天气。"
            case .http(let code): return "和风天气：请求失败（HTTP \(code)），已保留上次成功天气。"
            }
        }
    }
    private let session: URLSession
    init(session: URLSession? = nil) {
        if let session { self.session = session; return }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.timeoutIntervalForRequest = 10; configuration.timeoutIntervalForResource = 15
        self.session = URLSession(configuration: configuration, delegate: MacWeatherNoRedirect(), delegateQueue: nil)
    }
    nonisolated static func validHost(_ host: String) -> Bool {
        let parts = host.split(separator: ".", omittingEmptySubsequences: false)
        guard host.utf8.count <= 253, parts.count >= 3,
              parts.suffix(2) == ["qweatherapi", "com"] else { return false }
        return parts.dropLast(2).allSatisfy { part in
            (1...63).contains(part.count) && part.first != "-" && part.last != "-" &&
            part.utf8.allSatisfy { (97...122).contains($0) || (48...57).contains($0) || $0 == 45 }
        }
    }
    enum WeatherEndpoint: String {
        case current, hourly, daily
    }

    private nonisolated static func makeRequest(host: String, key: String, path: String,
                                                  query: [URLQueryItem]) throws -> URLRequest {
        guard validHost(host), !key.isEmpty,
              key.utf8.allSatisfy({ (33...126).contains($0) }) else { throw Failure.configuration }
        var components = URLComponents()
        components.scheme = "https"; components.host = host; components.path = path
        components.queryItems = query
        guard let url = components.url else { throw Failure.configuration }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData)
        request.setValue("no-store", forHTTPHeaderField: "Cache-Control")
        request.setValue(key, forHTTPHeaderField: "X-QW-Api-Key")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        return request
    }

    nonisolated static func geoRequest(host: String, key: String, location: String) throws -> URLRequest {
        try makeRequest(host: host, key: key, path: "/geo/v2/city/lookup", query: [
            URLQueryItem(name: "location", value: location), URLQueryItem(name: "lang", value: "zh"),
            URLQueryItem(name: "number", value: "1"),
        ])
    }

    private nonisolated static func coordinates(_ latitude: Double, _ longitude: Double) throws -> String {
        guard latitude.isFinite, longitude.isFinite, (-90...90).contains(latitude), (-180...180).contains(longitude) else {
            throw Failure.configuration
        }
        return String(format: "%.2f/%.2f", locale: Locale(identifier: "en_US_POSIX"), latitude, longitude)
    }

    nonisolated static func weatherRequest(_ endpoint: WeatherEndpoint, host: String, key: String,
                                            latitude: Double, longitude: Double) throws -> URLRequest {
        let location = try coordinates(latitude, longitude)
        var query = [URLQueryItem(name: "lang", value: "zh"), URLQueryItem(name: "localTime", value: "true")]
        switch endpoint {
        case .current: break
        case .hourly: query.append(URLQueryItem(name: "hours", value: "24"))
        case .daily: query.append(URLQueryItem(name: "days", value: "7"))
        }
        return try makeRequest(host: host, key: key, path: "/weather/v1/\(endpoint.rawValue)/\(location)", query: query)
    }

    nonisolated static func airRequest(host: String, key: String, latitude: Double, longitude: Double) throws -> URLRequest {
        let location = try coordinates(latitude, longitude)
        return try makeRequest(host: host, key: key, path: "/airquality/v1/current/\(location)",
                               query: [URLQueryItem(name: "lang", value: "zh")])
    }

    private func get(_ request: URLRequest) async throws -> Data {
        let (data, response) = try await session.data(for: request)
        guard let status = (response as? HTTPURLResponse)?.statusCode else { throw Failure.response }
        guard status == 200 else { throw Failure.http(status) }
        guard data.count <= 2_000_000 else { throw Failure.response }
        return data
    }
    // Only extract the field needed by this request. No Geo label or ID enters the model.
    private nonisolated static func geoRow(_ data: Data) throws -> [String: Any] {
        let root = try MacWeatherForecast.qRoot(data)
        guard let rows = root["location"] as? [[String: Any]], let row = rows.first else { throw Failure.response }
        return row
    }

    nonisolated static func geoMainland(_ data: Data) throws -> Bool {
        let row = try geoRow(data)
        guard let country = row["country"] as? String, !country.isEmpty else { throw Failure.response }
        let region = row["adm1"] as? String
        if country == "中国" || country == "China" {
            guard let region, !region.isEmpty else { throw Failure.response }
        }
        return isMainland(country: country, region: region)
    }

    private nonisolated static func geoCentre(_ data: Data) throws -> (Double, Double) {
        let row = try geoRow(data)
        guard let lat = MacWeatherForecast.number(row["lat"], range: -90...90),
              let lon = MacWeatherForecast.number(row["lon"], range: -180...180) else { throw Failure.response }
        return (lat, lon)
    }

    nonisolated static func isMainland(country: String?, region: String?) -> Bool {
        guard country == "中国" || country == "China", let region, !region.isEmpty else { return false }
        return !["香港", "澳门", "台湾", "Hong Kong", "Macao", "Macau", "Taiwan"].contains {
            region.lowercased().hasPrefix($0.lowercased())
        }
    }

    // Provider boundary only: callers and Open-Meteo retain WGS-84.
    // Same transform and regional guard as the Windows implementation.
    nonisolated static func mainlandCoordinate(_ latitude: Double, _ longitude: Double) -> (Double, Double) {
        guard (0.8293...55.8271).contains(latitude), (72.004...137.8347).contains(longitude) else {
            return (latitude, longitude)
        }
        let x = longitude - 105, y = latitude - 35
        func wave(_ angle: Double) -> Double { sin(angle * .pi) }
        let shared = (20 * wave(6*x) + 20 * wave(2*x)) * 2/3
        let northBase = -100 + 2*x + 3*y + 0.2*y*y + 0.1*x*y + 0.2*sqrt(abs(x))
        let eastBase = 300 + x + 2*y + 0.1*x*x + 0.1*x*y + 0.1*sqrt(abs(x))
        let north = northBase + shared + (20*wave(y) + 40*wave(y/3))*2/3 + (160*wave(y/12) + 320*wave(y/30))*2/3
        let east = eastBase + shared + (20*wave(x) + 40*wave(x/3))*2/3 + (150*wave(x/12) + 300*wave(x/30))*2/3
        let axis = 6378245.0, eccentricity = 0.006693421622965943
        let radians = latitude * .pi / 180
        let scale = 1 - eccentricity * pow(sin(radians), 2), root = sqrt(scale)
        return (latitude + north*180/(axis*(1-eccentricity)/(scale*root) * .pi),
                longitude + east*180/(axis/root*cos(radians) * .pi))
    }

    typealias Cache = MacQWeatherCache
    typealias Forecast = MacWeatherForecast

    struct Context {
        let host: String
        let key: String
        let now: Date
        let reason: Cache.Reason
        let store: MacDataStore?
        var allowed: () -> Bool = { true }
    }

    // Actor isolation serializes the two updates, even for overlapping HTTP calls.
    // Use a closed vocabulary. Never persist the URL, request, response or error.
    private func count(_ defaults: UserDefaults, day: String, endpoint: Cache.Endpoint,
                       reason: Cache.Reason, field: String) {
        let key = "qweather_usage_v1"
        var history = defaults.dictionary(forKey: key) as? [String: [String: [String: [String: Int]]]] ?? [:]
        history[day, default: [:]][endpoint.rawValue, default: [:]][reason.rawValue, default: ["started": 0, "succeeded": 0]][field, default: 0] += 1
        for old in history.keys.sorted().dropLast(30) { history.removeValue(forKey: old) }
        defaults.set(history, forKey: key)
    }

    private func request<T>(_ endpoint: Cache.Endpoint, _ url: URLRequest, _ context: Context,
                            retry: Bool, parse: (Data) throws -> T) async throws -> T {
        let reason = retry ? Cache.Reason.retry : context.reason
        let day = MacWeatherForecast.formatter("yyyy-MM-dd", offset: TimeZone.current.secondsFromGMT(for: context.now))
            .string(from: context.now)
        func record(_ field: String) {
            if let store = context.store {
                count(store.weatherDefaults, day: day, endpoint: endpoint, reason: reason, field: field)
            }
        }
        guard !Task.isCancelled, context.allowed() else { throw CancellationError() }
        record("started")
        let result = try parse(await get(url))
        record("succeeded")
        return result
    }

    private func resolve(_ settings: MacDataPreferences, point: (Double, Double)?, mainland: Bool?, context: Context,
                         retry: Bool) async throws -> (Double, Double) {
        func lookup<T>(_ location: String, _ endpoint: Cache.Endpoint, parse: (Data) throws -> T) async throws -> T {
            guard !location.isEmpty else { throw Failure.configuration }
            let url = try Self.geoRequest(host: context.host, key: context.key, location: location)
            return try await request(endpoint, url, context, retry: retry, parse: parse)
        }
        func query(_ lat: Double, _ lon: Double) -> String {
            String(format: "%.4f,%.4f", locale: Locale(identifier: "en_US_POSIX"), lon, lat)
        }
        if let (lat, lon) = point {
            let shifted = Self.mainlandCoordinate(lat, lon)
            guard shifted != (lat, lon) else { return (lat, lon) }
            if let mainland { return mainland ? shifted : (lat, lon) }
            // Without a system region, confirm both sides of a possible border.
            guard try await lookup(query(lat, lon), .geo, parse: Self.geoMainland) else { return (lat, lon) }
            let second = try await lookup(query(shifted.0, shifted.1), .geoAdjusted, parse: Self.geoMainland)
            return second ? shifted : (lat, lon)
        }
        // Manual coordinates and Geo city centres already use the provider's grid.
        if let lat = settings.latitude, let lon = settings.longitude { return (lat, lon) }
        return try await lookup(settings.city, .geo, parse: Self.geoCentre)
    }

    private func load<T>(_ part: Cache.Part<T>, _ endpoint: Cache.Endpoint,
                         _ url: URLRequest, _ context: Context, parse: (Data) throws -> T) async -> Cache.Part<T> {
        guard part.due(at: context.now, ttl: endpoint == .current ? 900 : 3600) else { return part }
        do {
            let value = try await request(endpoint, url, context, retry: part.failures > 0, parse: parse)
            return Cache.Part(value: value, updated: context.now)
        } catch {
            var result = part
            result.retry.failed(error, now: context.now)
            return result
        }
    }

    func collect(_ previous: Cache, settings: MacDataPreferences, point: (Double, Double)?,
                 mainland: Bool? = nil, context c: Context) async throws -> Cache {
        var cache = previous
        if let days = cache.daily.value, let offset = cache.current.value?.data.offset {
            let today = Forecast.formatter("yyyy-MM-dd", offset: offset).string(from: c.now)
            if !days.data.contains(where: { $0.date == today && $0.high != nil && $0.low != nil }) {
                cache.daily.value = nil
            }
        }
        if let hours = cache.hourly.value, let last = hours.data.last, !Forecast.isLiveHour(last, now: c.now) {
            cache.hourly.value = nil
        }
        guard cache.lookupRetry.ready(c.now),
              cache.current.due(at: c.now, ttl: 900) || cache.daily.due(at: c.now, ttl: 3600) ||
              cache.hourly.due(at: c.now, ttl: 3600) || cache.air.due(at: c.now, ttl: 3600) else { return cache }
        let lat: Double, lon: Double
        do {
            (lat, lon) = try await resolve(settings, point: point, mainland: mainland, context: c,
                                           retry: cache.lookupRetry.failures > 0)
            cache.lookupRetry = .init()
        } catch {
            cache.lookupRetry.failed(error, now: c.now)
            return cache
        }
        let currentRequest = try Self.weatherRequest(.current, host: c.host, key: c.key, latitude: lat, longitude: lon)
        let dailyRequest = try Self.weatherRequest(.daily, host: c.host, key: c.key, latitude: lat, longitude: lon)
        let hourlyRequest = try Self.weatherRequest(.hourly, host: c.host, key: c.key, latitude: lat, longitude: lon)
        let airRequest = try Self.airRequest(host: c.host, key: c.key, latitude: lat, longitude: lon)
        let parts = cache
        async let current = load(parts.current, .current, currentRequest, c) { data in
            let reading = try Forecast.qCurrent(data)
            if let previous = parts.current.value, reading.data.observed < previous.data.observed,
               previous.data.observed <= c.now {
                throw Failure.response
            }
            return reading
        }
        async let daily = load(parts.daily, .daily, dailyRequest, c) { try Forecast.qDays($0, now: c.now) }
        async let hourly = load(parts.hourly, .hourly, hourlyRequest, c) { try Forecast.qHours($0, now: c.now) }
        async let air = load(parts.air, .air, airRequest, c, parse: Forecast.qAir)
        (cache.current, cache.daily, cache.hourly, cache.air) = await (current, daily, hourly, air)
        return cache
    }

    func fetch(host: String, key: String, latitude: Double, longitude: Double, label: String,
               now: Date = Date()) async throws -> WeatherSnapshot {
        let settings = MacDataPreferences(city: label, latitude: latitude, longitude: longitude, symbols: [],
                                          weatherProvider: "qweather", qweatherHost: host)
        let cache = try await collect(Cache(), settings: settings, point: nil,
            context: Context(host: host, key: key, now: now, reason: .preview, store: nil))
        return try cache.snapshot(now: now, label: label)
    }
}
