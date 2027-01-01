import Foundation
import XCTest
@testable import AIBotBridge

private final class WeatherStub: URLProtocol {
    static let lock = NSLock()
    static var handler: ((URLRequest) -> (Int, [String: Any]))!
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        let (status, body) = Self.lock.withLock { Self.handler(request) }
        let http = HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: nil)!
        client?.urlProtocol(self, didReceive: http, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: try! JSONSerialization.data(withJSONObject: body))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

final class MacQWeatherCacheTests: XCTestCase {
    private let suite = "weather-test-" + UUID().uuidString
    private lazy var defaults = UserDefaults(suiteName: suite)!
    private var now = ISO8601DateFormatter().date(from: "2027-01-01T10:00:00+08:00")!
    private var point = (30.0, 115.0)
    private var prefs = MacDataPreferences(city: "Test", latitude: nil, longitude: nil, symbols: [],
        automaticLocation: true, weatherProvider: "qweather", qweatherHost: "test.qweatherapi.com")
    private var store: MacDataStore!
    private var service: MacDataService!
    private var calls = [String]()
    private var errors = [String: Int]()
    private var locationUnavailable = false
    private var days = 3
    private var lag = 0.0
    private var onCurrent: (() -> Void)?
    private var weather: WeatherSnapshot? { store.snapshot().weather }
    private var usage: [String: [String: [String: [String: Int]]]] {
        defaults.dictionary(forKey: "qweather_usage_v1") as? [String: [String: [String: [String: Int]]]] ?? [:]
    }

    override func setUp() {
        super.setUp()
        prefs.save(defaults)
        WeatherStub.handler = { [unowned self] in self.respond($0) }
        restart()
    }

    override func tearDown() {
        WeatherStub.handler = nil
        defaults.removePersistentDomain(forName: suite)
        super.tearDown()
    }

    private func restart() {
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [WeatherStub.self]
        store = MacDataStore(defaults: defaults)
        service = MacDataService(store: store, qweather: MacQWeatherService(session: URLSession(configuration: config)),
            clock: { [unowned self] in self.now }, locate: { [unowned self] _ in
                if self.locationUnavailable { throw URLError(.notConnectedToInternet) }
                return self.point
            },
            credential: { _ in "synthetic-weather-key" }, demanded: { $0 == "weather" })
    }

    private func respond(_ request: URLRequest) -> (Int, [String: Any]) {
        let path = request.url!.pathComponents
        let endpoint = path[1] == "geo" ? "geo" : path[1] == "airquality" ? "air" : path[3]
        calls.append(endpoint)
        if let status = errors[endpoint] { return (status, [:]) }
        let hour = MacWeatherForecast.formatter("yyyy-MM-dd'T'HH:mmXXXXX", offset: 28800)
        let date = MacWeatherForecast.formatter("yyyy-MM-dd", offset: 28800)
        func temperature(_ n: Int) -> [String: Any] { ["value": n, "unit": "°C"] }
        switch endpoint {
        case "geo":
            return (200, ["code": "200", "location": [["lat": "30", "lon": "115", "name": "测试区",
                                                      "adm1": "示例省", "country": "中国"]]])
        case "current":
            onCurrent?()
            return (200, ["validTime": hour.string(from: now.addingTimeInterval(-lag)),
                          "condition": ["code": "100", "text": "晴"], "temperature": temperature(21),
                          "humidity": 0.6, "pressure": ["unit": "hPa", "value": 1010]])
        case "daily":
            return (200, ["days": (0..<days).map { i -> [String: Any] in
                ["forecastStartTime": date.string(from: now.addingTimeInterval(Double(i)*86400)) + "T00:00+08:00",
                 "temperatureMin": temperature(10+i), "temperatureMax": temperature(25+i)]
            }])
        case "hourly":
            let start = floor(now.timeIntervalSince1970/3600)*3600
            return (200, ["hours": (0..<4).map { i -> [String: Any] in
                ["forecastTime": hour.string(from: Date(timeIntervalSince1970: start+Double(i)*3600)),
                 "temperature": temperature(20+i)]
            }])
        case "air": return (200, ["indexes": [["code": "cn-mee", "aqi": 42]]])
        default: XCTFail("Unexpected endpoint"); return (404, [:])
        }
    }

    private func advance(_ minutes: Int) async {
        now.addTimeInterval(Double(minutes)*60)
        await service.refreshDue()
    }

    func testCadenceRestartForceAndCounters() async {
        defaults.set(Dictionary(uniqueKeysWithValues: (1...30).map { (String(format: "2026-12-%02d", $0), ["geo": ["timer": ["started": 1]]]) }),
                     forKey: "qweather_usage_v1")
        await service.refreshDue(force: true, weatherReason: .startup)
        XCTAssertEqual(calls.count, 6)
        XCTAssertEqual(weather?.pressureHpa, 1010)
        for minute in 1...60 {
            let before = calls.count
            now.addTimeInterval(60)
            if minute == 5 { restart() }
            await service.refreshDue(force: true)
            XCTAssertEqual(calls.count-before, minute == 60 ? 4 : minute % 15 == 0 ? 1 : 0, "minute \(minute)")
            XCTAssertEqual(weather?.temperature, 21)
        }
        XCTAssertEqual(usage.count, 30)
        let stats = usage.sorted { $0.key < $1.key }.last!.value
        XCTAssertEqual(stats["current"]?["timer"]?["succeeded"], 4)
        XCTAssertEqual(stats["geoAdjusted"]?["startup"]?["started"], 1)
        XCTAssertEqual(stats.count, 6)
        for privateValue in ["115", "测试区", "qweatherapi", "synthetic"] {
            XCTAssertFalse(String(describing: stats).contains(privateValue))
        }
    }

    func testConcurrentAndPreview() async throws {
        await withTaskGroup(of: Void.self) { group in
            for _ in 0..<10 { group.addTask { await self.service.refreshDue(force: true) } }
        }
        XCTAssertEqual(calls.count, 6)
        let cache = defaults.data(forKey: MacQWeatherCache.storageKey)
        _ = try await service.previewWeather(prefs, draftKey: "synthetic-draft")
        XCTAssertEqual(calls.count, 12)
        XCTAssertEqual(usage.values.first?["current"]?["preview"]?["succeeded"], 1)
        XCTAssertEqual(cache, defaults.data(forKey: MacQWeatherCache.storageKey))
    }

    func testMovementFailureAndConfiguration() async {
        await advance(0)
        point = (30.001, 114.999)
        restart()
        await advance(1)
        XCTAssertEqual(calls.count, 6)
        point = (30.03, 115)
        errors["geo"] = 503
        await advance(1)
        XCTAssertEqual(calls.count, 7)
        XCTAssertNil(weather)
        errors = [:]
        prefs.qweatherHost = "other.qweatherapi.com"
        prefs.save(defaults)
        await advance(0)
        XCTAssertEqual(calls.count, 13)
        defaults.set("next", forKey: "qweather_key_revision")
        await advance(0)
        XCTAssertEqual(calls.count, 19)
        XCTAssertEqual(weather?.temperature, 21)
    }

    func testChangeDuringRequestDiscardsLateResult() async {
        onCurrent = {
            self.onCurrent = nil
            self.prefs.qweatherHost = "other.qweatherapi.com"
            self.prefs.save(self.defaults)
            self.errors["geo"] = 503
        }
        await advance(0)
        XCTAssertEqual(calls.count, 7)
        XCTAssertNil(weather)
    }

    func testPartialRetryBackoffAndRateLimit() async {
        await advance(0)
        errors = ["hourly": 200, "air": 429]
        await advance(60)
        XCTAssertEqual(weather?.hourlyStale, true)
        XCTAssertEqual(weather?.hourly?.first?.temperature, 21)
        XCTAssertEqual(weather?.airQualityIndex, 42)
        restart()
        await advance(0)
        XCTAssertEqual(calls.count, 10)
        await advance(1)
        XCTAssertEqual(calls.last, "hourly")
        errors = [:]
        await advance(1)
        XCTAssertEqual(calls.count, 11)
        await advance(1)
        XCTAssertEqual(calls.count, 12)
        XCTAssertEqual(weather?.hourlyStale, false)
        await advance(12)
        XCTAssertEqual(calls.count, 14)
        XCTAssertEqual(weather?.stale, false)
        let retries = usage.values.first?["hourly"]?["retry"]
        XCTAssertEqual(retries?["started"], 2)
        XCTAssertEqual(retries?["succeeded"], 1)
    }

    func testLocalMidnightUsesNextDayAndTrimsHours() async {
        now.addTimeInterval(13*3600+55*60)
        await advance(0)
        await advance(5)
        XCTAssertEqual(weather?.daily?.first?.date, "2027-01-02")
        XCTAssertEqual(weather?.daily?.first?.low, 11)
        XCTAssertEqual(weather?.hourly?.first?.temperature, 21)
        XCTAssertEqual(calls.count, 6)
    }

    func testMissingNextDayCannotReuseYesterday() async {
        now.addTimeInterval(13*3600+55*60)
        days = 1
        await advance(0)
        errors["daily"] = 503
        await advance(5)
        XCTAssertNil(weather)
        XCTAssertEqual(calls.count, 7)
        errors = [:]
        await advance(1)
        XCTAssertEqual(weather?.daily?.first?.date, "2027-01-02")
    }

    func testOlderObservationDoesNotReplaceGoodCurrent() async {
        await advance(0)
        lag = 1800
        await advance(15)
        XCTAssertEqual(weather?.stale, true)
        XCTAssertEqual(weather?.temperature, 21)
        lag = 0
        await advance(1)
        XCTAssertEqual(calls.count, 8)
        XCTAssertEqual(weather?.stale, false)
    }

    func testManualCoordinatesCityAndProviderIsolation() async {
        prefs.automaticLocation = false
        prefs.save(defaults)
        await advance(0)
        XCTAssertEqual(calls.count, 5)
        await advance(15)
        XCTAssertEqual(calls.count, 6)
        for latitude in [20.0, 21.0] {
            prefs = MacDataPreferences(city: "Test", latitude: latitude, longitude: 110, symbols: [],
                                       weatherProvider: "qweather", qweatherHost: prefs.qweatherHost)
            prefs.save(defaults)
            await advance(0)
        }
        XCTAssertEqual(calls.count, 14)
        XCTAssertEqual(calls.filter { $0 == "geo" }.count, 1)
        locationUnavailable = true
        prefs.weatherProvider = "open-meteo"
        prefs.automaticLocation = true
        prefs.save(defaults)
        await advance(0)
        XCTAssertNil(weather)
        XCTAssertNil(defaults.data(forKey: MacQWeatherCache.storageKey))
    }

    func testPressureTrendDuringPartialFailureAndGeoRenewal() async {
        await advance(0)
        errors["air"] = 503
        await advance(180)
        XCTAssertEqual(weather?.stale, true)
        XCTAssertEqual(weather?.pressureChange3hHpa, 0)
        errors = [:]
        await advance(21*60)
        XCTAssertEqual(calls.filter { $0 == "geo" }.count, 4)
        XCTAssertEqual(weather?.stale, false)
        XCTAssertEqual(usage.count, 2)
    }
}
