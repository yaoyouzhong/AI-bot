import CryptoKit
import Foundation

// Exactly one active location. A location change discards all four baselines,
// including retry deadlines. A preview works on its own unsaved copy.
struct MacQWeatherCache: Codable {
    typealias Forecast = MacWeatherForecast
    enum Reason: String { case startup, timer, settings, authorization, movement, retry, preview }
    enum Endpoint: String { case geo, geoAdjusted, current, hourly, daily, air }

    struct Part<T: Codable>: Codable {
        var value: T?
        var updated: Date?
        var failures = 0
        var retryAt: Date?
        var error: MacQWeatherService.Failure?
        enum CodingKeys: CodingKey { case value, updated, failures, retryAt }

        func due(at now: Date, ttl: TimeInterval) -> Bool {
            if let retryAt, (0...900).contains(retryAt.timeIntervalSince(now)), now < retryAt { return false }
            guard let updated, value != nil else { return true }
            return !(0..<ttl).contains(now.timeIntervalSince(updated))
        }

        mutating func failed(_ failure: Error, now: Date) {
            error = failure as? MacQWeatherService.Failure ?? .response
            failures = min(5, failures + 1)
            let delay = min(900, 60 << (failures - 1))
            if case .http(429) = error { retryAt = now.addingTimeInterval(900) }
            else { retryAt = now.addingTimeInterval(Double(delay)) }
        }
    }

    // Only city-name searches need the coordinates returned by Geo on disk.
    // Automatic fixes are reconstructed from a new location reading.
    struct Place: Codable, Equatable {
        let label: String
        var adjusted = false
        var latitude: Double?
        var longitude: Double?
    }
    var scope = Data()
    var anchor: Data?
    var geo = Part<Place>()
    var current = Part<Forecast.Reading<Forecast.Current>>()
    var daily = Part<Forecast.Reading<[MacWeatherDay]>>()
    var hourly = Part<Forecast.Reading<[MacWeatherHour]>>()
    var air = Part<Forecast.Reading<Forecast.Air>>()

    static let storageKey = "qweather_parts_v1"
    static func restore(_ defaults: UserDefaults) -> Self {
        guard let data = defaults.data(forKey: storageKey), data.count <= 512_000,
              let cache = try? PropertyListDecoder().decode(Self.self, from: data) else { return Self() }
        return cache
    }
    func save(_ defaults: UserDefaults) {
        if let data = try? PropertyListEncoder().encode(self), data.count <= 512_000,
           defaults.data(forKey: Self.storageKey) != data {
            defaults.set(data, forKey: Self.storageKey)
        }
    }

    static func scope(_ p: MacDataPreferences, revision: String) -> Data {
        var fields = [p.weatherProvider]
        if p.weatherProvider == "qweather" { fields += [p.qweatherHost, revision] }
        fields += p.automaticLocation ? ["auto"] :
            ["manual", p.city, String(describing: p.latitude), String(describing: p.longitude)]
        return Data(SHA256.hash(data: Data(fields.map { "\($0.utf8.count):\($0)" }.joined().utf8)))
    }

    mutating func select(scope next: Data, point: (Double, Double)?) throws -> (Double, Double)? {
        if scope != next { self = Self(scope: next) }
        guard let point else { return nil }
        let (lat, lon) = try MacWeatherLocation.stableGrid(point, matching: anchor)
        let id = MacWeatherLocation.gridID(lat, lon)
        if id != anchor { self = Self(scope: next, anchor: id) }
        return (Double(lat)/1000, Double(lon)/1000)
    }

    func snapshot(now: Date) throws -> WeatherSnapshot {
        guard let place = geo.value else { throw geo.error ?? MacQWeatherService.Failure.response }
        guard let observation = current.value, let updated = current.updated else {
            throw current.error ?? MacQWeatherService.Failure.response
        }
        guard let days = daily.value else { throw daily.error ?? MacQWeatherService.Failure.response }
        var result = try Forecast.snapshot(current: observation, daily: days, hourly: hourly.value,
                                           city: place.label, now: now, updated: updated)
        if let reading = air.value { Forecast.apply(reading, to: &result) }
        result.stale = geo.failures > 0 || current.failures > 0 || (air.failures > 0 && air.value != nil)
        result.dailyStale = daily.failures > 0
        if result.hourly != nil { result.hourlyStale = hourly.failures > 0 }
        return result
    }
}
