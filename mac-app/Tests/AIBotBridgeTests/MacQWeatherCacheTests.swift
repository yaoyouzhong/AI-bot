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
    private var system = MacWeatherLocation.SystemPlace(name: "系统市 系统区", mainland: true)
    private var regions = [String]()
    private var geoQueries = [String]()
    private var paths = [String]()
    private var online: () -> Bool = { true }
    private var locationCalls = 0
    private var nameCalls = 0
    private var waitForFix: (() async -> Void)?
    private var afterFix: (() -> Void)?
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
                self.locationCalls += 1
                await self.waitForFix?()
                self.afterFix?()
                if self.locationUnavailable { throw URLError(.notConnectedToInternet) }
                return self.point
            },
            systemPlace: { [unowned self] _, _, _ in self.nameCalls += 1; return self.system },
            credential: { _ in "synthetic-weather-key" }, weatherSession: URLSession(configuration: config),
            demanded: { [unowned self] in $0 == "weather" && self.online() })
    }

    private func respond(_ request: URLRequest) -> (Int, [String: Any]) {
        if request.url?.host?.hasSuffix("open-meteo.com") == true {
            calls.append(request.url!.path)
            return (200, ["current": ["temperature_2m": 20, "relative_humidity_2m": 50, "weather_code": 1],
                          "daily": ["temperature_2m_max": [23], "temperature_2m_min": [15]]])
        }
        let path = request.url!.pathComponents
        let endpoint = path[1] == "geo" ? "geo" : path[1] == "airquality" ? "air" : path[3]
        calls.append(endpoint)
        XCTAssertEqual(request.cachePolicy, .reloadIgnoringLocalCacheData)
        XCTAssertEqual(request.value(forHTTPHeaderField: "Cache-Control"), "no-store")
        if endpoint != "geo" { paths.append(request.url!.path) }
        if let status = errors[endpoint] { return (status, [:]) }
        let hour = MacWeatherForecast.formatter("yyyy-MM-dd'T'HH:mmXXXXX", offset: 28800)
        let date = MacWeatherForecast.formatter("yyyy-MM-dd", offset: 28800)
        func temperature(_ n: Int) -> [String: Any] { ["value": n, "unit": "°C"] }
        switch endpoint {
        case "geo":
            let query = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!.queryItems!
            geoQueries.append(query.first { $0.name == "location" }!.value!)
            let region = regions.isEmpty ? "示例省" : regions.removeFirst()
            return (200, ["code": "200", "location": [["lat": "31.87654", "lon": "118.54321",
                "name": "Geo独有区", "adm2": "Geo独有市", "id": "Geo-unique-317",
                "adm1": region, "country": "中国"]]])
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
        XCTAssertEqual(calls.count, 4)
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
        XCTAssertNil(stats["geoAdjusted"])
        XCTAssertEqual(stats.count, 4)
        for privateValue in ["115", "测试区", "qweatherapi", "synthetic"] {
            XCTAssertFalse(String(describing: stats).contains(privateValue))
        }
    }

    func testConcurrentAndPreview() async throws {
        await withTaskGroup(of: Void.self) { group in
            for _ in 0..<10 { group.addTask { await self.service.refreshDue(force: true) } }
        }
        XCTAssertEqual(calls.count, 4)
        let cache = defaults.data(forKey: MacQWeatherCache.storageKey)
        _ = try await service.previewWeather(prefs, draftKey: "synthetic-draft")
        XCTAssertEqual(calls.count, 8)
        XCTAssertEqual(usage.values.first?["current"]?["preview"]?["succeeded"], 1)
        XCTAssertEqual(cache, defaults.data(forKey: MacQWeatherCache.storageKey))
    }

    func testMovementFailureAndConfiguration() async {
        system = .init()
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
        system = .init()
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
        XCTAssertEqual(calls.count, 8)
        await advance(1)
        XCTAssertEqual(calls.last, "hourly")
        errors = [:]
        await advance(1)
        XCTAssertEqual(calls.count, 9)
        await advance(1)
        XCTAssertEqual(calls.count, 10)
        XCTAssertEqual(weather?.hourlyStale, false)
        await advance(12)
        XCTAssertEqual(calls.count, 12)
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
        XCTAssertEqual(calls.count, 4)
    }

    func testMissingNextDayCannotReuseYesterday() async {
        now.addTimeInterval(13*3600+55*60)
        days = 1
        await advance(0)
        errors["daily"] = 503
        await advance(5)
        XCTAssertNil(weather)
        XCTAssertEqual(calls.count, 5)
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
        XCTAssertEqual(calls.count, 6)
        XCTAssertEqual(weather?.stale, false)
    }

    func testManualCoordinatesCityAndProviderIsolation() async {
        prefs.automaticLocation = false
        prefs.save(defaults)
        await advance(0)
        XCTAssertEqual(calls.count, 5)
        await advance(15)
        XCTAssertEqual(calls.count, 7)
        for latitude in [20.0, 21.0] {
            prefs = MacDataPreferences(city: "Test", latitude: latitude, longitude: 110, symbols: [],
                                       weatherProvider: "qweather", qweatherHost: prefs.qweatherHost)
            prefs.save(defaults)
            await advance(0)
        }
        XCTAssertEqual(calls.count, 15)
        XCTAssertEqual(calls.filter { $0 == "geo" }.count, 2)
        XCTAssertTrue(paths.last!.hasSuffix("/21.00/110.00"))
        locationUnavailable = true
        prefs.weatherProvider = "open-meteo"
        prefs.automaticLocation = true
        prefs.save(defaults)
        await advance(0)
        XCTAssertNil(weather)
        XCTAssertNil(defaults.data(forKey: MacQWeatherCache.storageKey))
    }

    func testPressureTrendDuringPartialFailureAndLiveGeo() async {
        system = .init()
        await advance(0)
        errors["air"] = 503
        await advance(180)
        XCTAssertEqual(weather?.stale, true)
        XCTAssertEqual(weather?.pressureChange3hHpa, 0)
        errors = [:]
        await advance(21*60)
        XCTAssertEqual(calls.filter { $0 == "geo" }.count, 6)
        XCTAssertEqual(weather?.stale, false)
        XCTAssertEqual(usage.count, 2)
    }

    private func checkPersistence() throws {
        let data = try XCTUnwrap(defaults.data(forKey: MacQWeatherCache.storageKey))
        let parts = try PropertyListSerialization.propertyList(from: data, format: nil) as! [String: Any]
        XCTAssertNil(parts["geo"])
        let output = try JSONEncoder().encode(XCTUnwrap(weather))
        let visible = String(decoding: output, as: UTF8.self)
        let stored = String(describing: parts) + String(describing: usage) + visible + store.weatherDiagnostic
        for forbidden in ["Geo独有", "Geo-unique-317", "示例省", "31.87654", "118.54321",
                          "31.88", "118.54", "adjusted", "mainland", "synthetic-weather-key"] {
            XCTAssertFalse(stored.contains(forbidden), forbidden)
        }
        XCTAssertNil(weather?.pressureLocation)
    }

    func testManualCityOfflineRestartNoGeoResidue() async throws {
        prefs.automaticLocation = false
        prefs.save(defaults)
        defaults.set(Data("Geo独有区".utf8), forKey: "qweather_parts_v1")
        restart()
        XCTAssertNil(defaults.object(forKey: "qweather_parts_v1"))
        await advance(0)
        XCTAssertEqual(geoQueries, ["Test"])
        XCTAssertTrue(paths.allSatisfy { $0.hasSuffix("/31.88/118.54") })
        XCTAssertEqual(weather?.city, "Test")
        try checkPersistence()
        restart()
        errors["geo"] = 503
        await advance(5)
        XCTAssertEqual(calls.count, 5)
        XCTAssertEqual(weather?.temperature, 21)
        await advance(10)
        XCTAssertEqual(calls.count, 6)
        XCTAssertEqual(weather?.stale, true)
        restart()
        await advance(0)
        XCTAssertEqual(calls.count, 6)
        XCTAssertEqual(weather?.city, "Test")
        errors = [:]
        await advance(1)
        XCTAssertEqual(calls.count, 8)
        XCTAssertEqual(geoQueries, ["Test", "Test"])
        try checkPersistence()
    }

    func testSystemAndFallbackBorderAndOverseas() async throws {
        point = (39.909, 116.397)
        await advance(0)
        XCTAssertEqual(weather?.city, "系统市 系统区")
        XCTAssertTrue(paths.allSatisfy { $0.hasSuffix("/39.91/116.40") })
        XCTAssertEqual(geoQueries, [])
        system = .init()
        regions = ["示例省", "香港特别行政区"]
        point = (22.301, 114.171)
        await advance(1)
        XCTAssertEqual(geoQueries.first, "114.1710,22.3010")
        XCTAssertEqual(geoQueries.count, 2)
        XCTAssertEqual(weather?.city, "当前位置")
        XCTAssertTrue(paths.suffix(4).allSatisfy { $0.hasSuffix("/22.30/114.17") })
        try checkPersistence()
        await advance(14)
        XCTAssertEqual(geoQueries.count, 2)
        await advance(1)
        XCTAssertEqual(geoQueries.count, 4)
        let shifted = MacQWeatherService.mainlandCoordinate(point.0, point.1)
        XCTAssertTrue(paths.last!.hasSuffix(String(format: "%.2f/%.2f", locale: Locale(identifier: "en_US_POSIX"), shifted.0, shifted.1)))
        point = (48.8, 2.3)
        await advance(1)
        XCTAssertEqual(geoQueries.count, 4)
        XCTAssertTrue(paths.last!.hasSuffix("/48.80/2.30"))
        point = (25.041, 121.531)
        system = .init(name: "系统地名", mainland: false)
        await advance(1)
        XCTAssertEqual(geoQueries.count, 4)
        XCTAssertTrue(paths.last!.hasSuffix("/25.04/121.53"))
        XCTAssertEqual(MacWeatherLocation.mainland(iso: "CN", region: "香港特别行政区"), false)
        XCTAssertEqual(MacWeatherLocation.mainland(iso: "CN", region: "示例省"), true)
        XCTAssertNil(MacWeatherLocation.mainland(iso: nil, region: nil))
    }

    func testStable24HoursWithAndWithoutSystemRegion() async throws {
        for scenario in 0...2 {
            calls = []
            if scenario == 1 { system = .init() }
            if scenario == 2 { prefs.automaticLocation = false; prefs.save(defaults) }
            defaults.set("scenario-\(scenario)", forKey: "qweather_key_revision")
            var first = [Int]()
            for slot in 0..<96 {
                let before = calls.count
                await advance(slot == 0 ? 0 : 15)
                if slot < 5 { first.append(calls.count - before) }
            }
            let expected = [[4,1,1,1,4], [6,3,3,3,6], [5,2,2,2,5]]
            XCTAssertEqual(first, expected[scenario])
            XCTAssertEqual(calls.count, [168, 360, 264][scenario])
            XCTAssertEqual(calls.filter { $0 == "current" }.count, 96)
            for item in ["daily", "hourly", "air"] { XCTAssertEqual(calls.filter { $0 == item }.count, 24) }
            try checkPersistence()
        }
    }

    func testOnlineDemandPerScreenAndReconnectTTL() async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let registry = MacDeviceRegistry(directory: directory, defaults: defaults)
        var tab = false, usb = false, wifi = false
        online = { registry.weatherDemanded(tab5: { _ in tab }, usb: { _ in usb }, wifi: { _ in wifi }) }
        await service.refreshDue(force: true, weatherReason: .startup)
        try registry.add("tab5")
        try registry.add("esp8266")
        await advance(90)
        var esp = try XCTUnwrap(registry.device("esp8266"))
        esp.sources.removeAll { $0 == "weather" }
        try registry.update(esp)
        usb = true
        await service.weatherAuthorizationGranted()
        await service.refreshDue(force: true, weatherReason: .settings)
        XCTAssertEqual(locationCalls, 0)
        XCTAssertEqual(nameCalls, 0)
        XCTAssertTrue(calls.isEmpty)
        XCTAssertTrue(registry.demanded("stocks"))
        XCTAssertTrue(usage.isEmpty)
        esp.sources.append("weather")
        esp.enabled = false
        try registry.update(esp)
        await advance(1)
        XCTAssertEqual(locationCalls, 0)
        esp.enabled = true
        esp.connection = "wifi"
        try registry.update(esp)
        await advance(1)
        XCTAssertEqual(locationCalls, 0)
        wifi = true
        await advance(0)
        XCTAssertEqual(calls.count, 4)
        XCTAssertEqual(usage.values.first?["current"]?["reconnect"]?["started"], 1)
        tab = true
        esp.connection = "auto"
        try registry.update(esp)
        await advance(1)
        usb = false
        await advance(1)
        wifi = false
        await advance(1)
        tab = false
        await advance(1)
        usb = true
        await advance(1)
        XCTAssertEqual(calls.count, 4)
        usb = false
        await advance(0)
        let fixes = locationCalls
        await advance(10)
        XCTAssertEqual(locationCalls, fixes)
        tab = true
        await advance(0)
        XCTAssertEqual(calls.count, 5)
        XCTAssertEqual(calls.last, "current")
        tab = false
        await advance(0)
        await advance(60)
        XCTAssertEqual(calls.count, 5)
        usb = true; wifi = true; tab = true
        await advance(0)
        XCTAssertEqual(calls.count, 9)
    }

    func testOfflinePreviewAndRetryOnlyWhenDue() async throws {
        var connected = false
        online = { connected }
        await advance(0)
        _ = try await service.previewWeather(prefs, draftKey: "synthetic-preview")
        XCTAssertEqual(calls.count, 4)
        XCTAssertNil(weather)
        XCTAssertNil(defaults.data(forKey: MacQWeatherCache.storageKey))
        connected = true
        errors["air"] = 503
        await advance(0)
        XCTAssertEqual(calls.count, 8)
        connected = false
        await advance(0)
        connected = true
        await advance(0)
        XCTAssertEqual(calls.count, 8)
        connected = false
        await advance(2)
        XCTAssertEqual(calls.count, 8)
        errors = [:]; connected = true
        await advance(0)
        XCTAssertEqual(calls.count, 9)
        XCTAssertEqual(calls.last, "air")
        XCTAssertEqual(usage.values.first?["air"]?["retry"]?["succeeded"], 1)
    }

    func testDisconnectAfterFixStopsLookupAndReconnectIsImmediate() async {
        var connected = true
        online = { connected }
        afterFix = { connected = false }
        await advance(0)
        XCTAssertEqual(locationCalls, 1)
        XCTAssertEqual(nameCalls, 0)
        XCTAssertTrue(calls.isEmpty)
        afterFix = nil
        connected = true
        await advance(0)
        XCTAssertEqual(calls.count, 4)
    }

    func testReconnectDoesNotWaitForCancelledLocationOrUseLateFix() async {
        var connected = true
        online = { connected }
        let started = expectation(description: "first automatic location pending")
        var release: CheckedContinuation<Void, Never>?
        waitForFix = {
            await withCheckedContinuation { continuation in
                release = continuation
                started.fulfill()
            }
        }
        let old = Task { await service.refreshDue() }
        await fulfillment(of: [started], timeout: 3)
        waitForFix = nil
        connected = false
        await service.refreshDue()
        connected = true
        let finished = expectation(description: "fresh request while previous fix blocked")
        let current = Task { await service.refreshDue(); finished.fulfill() }
        await fulfillment(of: [finished], timeout: 3)
        release?.resume()
        await old.value
        await current.value
        XCTAssertEqual(calls.count, 4)
        XCTAssertEqual(locationCalls, 2)
        XCTAssertEqual(nameCalls, 1)
        XCTAssertEqual(weather?.temperature, 21)
    }

    func testOfflineOpenMeteoAndManualPreview() async throws {
        var connected = false
        online = { connected }
        prefs.weatherProvider = "open-meteo"
        prefs.save(defaults)
        await service.refreshDue(force: true, weatherReason: .settings)
        await service.weatherAuthorizationGranted()
        XCTAssertEqual(locationCalls, 0)
        prefs = MacDataPreferences(city: "Test", latitude: 20, longitude: 110, symbols: [])
        prefs.save(defaults)
        await advance(60)
        XCTAssertTrue(calls.isEmpty)
        _ = try await service.previewWeather(prefs)
        XCTAssertEqual(calls.count, 2)
        connected = true
        await advance(0)
        XCTAssertEqual(calls.count, 4)
        connected = false
        await advance(1)
        connected = true
        await advance(1)
        XCTAssertEqual(calls.count, 4)
        await advance(13)
        XCTAssertEqual(calls.count, 6)
    }
}
