import XCTest
import AppKit
@testable import AIBotBridge

final class WeatherForecastTests: XCTestCase {
    let now = Date(timeIntervalSince1970: 1_792_454_400) // Fixtures derive their own city dates below.
    func meteo() throws -> Data {
        let offset = 20700
        let fmt = MacWeatherForecast.formatter("yyyy-MM-dd'T'HH:mm", offset: offset)
        let day = MacWeatherForecast.formatter("yyyy-MM-dd", offset: offset)
        let start = floor((now.timeIntervalSince1970 + Double(offset)) / 3600) * 3600 - Double(offset)
        let hours = (0..<168).map { fmt.string(from: Date(timeIntervalSince1970: start + Double($0 - 1) * 3600)) }
        let days = (0..<7).map { day.string(from: now.addingTimeInterval(Double($0) * 86400)) }
        return try JSONSerialization.data(withJSONObject: [
            "utc_offset_seconds": offset,
            "current": ["temperature_2m": 20, "relative_humidity_2m": 50, "weather_code": 2, "pressure_msl": 1013.2],
            "hourly": ["time": hours, "temperature_2m": Array(repeating: 18, count: 168),
                       "precipitation_probability": [0, NSNull(), 101, 20], "weather_code": [0, 2]],
            "daily": ["time": days, "temperature_2m_max": Array(repeating: 25, count: 7),
                      "temperature_2m_min": Array(repeating: 12, count: 7), "weather_code": Array(repeating: 3, count: 7),
                      "sunrise": days.map { $0 + "T06:00" }, "sunset": days.map { $0 + "T18:00" },
                      "daylight_duration": [43200, 86400, 0, -1], "precipitation_sum": [0, 2]]
        ])
    }
    func testMeteoForecastUsesCityTimeAndKeepsUnknownValues() throws {
        let w = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        XCTAssertEqual(w.hourly?.count, 24); XCTAssertEqual(w.daily?.count, 7)
        XCTAssertEqual(w.utcOffsetSeconds, 20700)
        XCTAssertEqual(w.pressureHpa, 1013.2); XCTAssertEqual(w.pressureKind, "sea_level")
        XCTAssertNil(w.hourly?[0].rainProbability); XCTAssertNil(w.hourly?[1].rainProbability)
        XCTAssertEqual(w.hourly?[2].rainProbability, 20)
        XCTAssertEqual(w.daily?[0].sunrise, "06:00"); XCTAssertEqual(w.daily?[0].sunset, "18:00")
        XCTAssertEqual(w.daily?[1].daylightSeconds, 86400); XCTAssertEqual(w.daily?[2].daylightSeconds, 0)
        XCTAssertNil(w.daily?[3].daylightSeconds)
        XCTAssertEqual(String(w.hourly![0].time.suffix(2)), "00")
        XCTAssertNil(MacWeatherForecast.solar("2099-01-01T06:00", day: "2026-01-01"))
        XCTAssertNil(MacWeatherForecast.solar("25:00", day: "2026-01-01"))
        XCTAssertNil(MacWeatherForecast.number(true))
    }
    func testQWeatherCurrentDailyHourlyAndPartialFailure() throws {
        let day = MacWeatherForecast.formatter("yyyy-MM-dd", offset: 28800).string(from: now)
        let time = MacWeatherForecast.formatter("yyyy-MM-dd'T'HH:mmXXXXX", offset: 28800).string(from: now)
        let c = try JSONSerialization.data(withJSONObject: ["validTime": time,
            "temperature": ["value": 21, "unit": "°C"], "humidity": 0.69,
            "condition": ["text": "晴", "code": "100"], "pressure": ["value": 980, "unit": "hPa"],
            "metadata": ["attributions": ["https://example.invalid/current"]]])
        let d = try JSONSerialization.data(withJSONObject: ["days": [[
            "forecastStartTime": day + "T00:00+08:00",
            "temperatureMin": ["value": 10, "unit": "°C"], "temperatureMax": ["value": 25, "unit": "°C"],
            "astro": ["sunrise": day + "T06:00+08:00", "sunset": day + "T18:00+08:00"],
            "daytime": ["condition": ["text": "晴"], "precipitation": ["amount": ["value": 0, "unit": "mm"], "probability": 0]],
            "nighttime": ["precipitation": ["amount": ["value": 0, "unit": "mm"], "probability": 0.45]],
        ]], "metadata": ["attributions": ["https://example.invalid/current", "示例预测数据"]]])
        let h = try JSONSerialization.data(withJSONObject: ["hours": [[
            "forecastTime": time, "temperature": ["value": 22, "unit": "°C"],
            "condition": ["text": "晴"], "precipitation": ["probability": 0.4],
        ]], "metadata": ["attributions": ["示例小时数据"]]])
        let w = try MacWeatherForecast.qweather(current: c, daily: d, hourly: h, city: "Synthetic", now: now)
        XCTAssertEqual(w.source, "qweather"); XCTAssertEqual(w.weatherCode, 0)
        XCTAssertEqual(w.humidity, 69)
        XCTAssertEqual(w.pressureHpa, 980); XCTAssertEqual(w.pressureKind, "sea_level")
        XCTAssertEqual(w.utcOffsetSeconds, 28800); XCTAssertEqual(w.hourly?.first?.rainProbability, 40)
        XCTAssertEqual(w.daily?.first?.precipitationMm, 0); XCTAssertEqual(w.daily?.first?.rainProbability, 45)
        XCTAssertEqual(w.daily?.first?.sunrise, "06:00"); XCTAssertEqual(w.daily?.first?.sunset, "18:00")
        XCTAssertEqual(w.weatherAttributions, ["https://example.invalid/current", "示例预测数据", "示例小时数据"])
        let partial = try MacWeatherForecast.qweather(current: c, daily: d, hourly: Data("error".utf8), city: "Synthetic", now: now)
        XCTAssertEqual(partial.temperature, 21); XCTAssertNil(partial.hourly)
        XCTAssertThrowsError(try MacWeatherForecast.qweather(current: Data(#"{"code":"401"}"#.utf8), daily: d, hourly: h, city: "Synthetic", now: now))
    }
    func testTab5CarriesCompleteWeatherAttributionsWithoutChangingLegacyWire() throws {
        let name = "attribution-fixture-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: name)!
        defer { defaults.removePersistentDomain(forName: name) }
        let store = MacDataStore(defaults: defaults)
        let reader = SessionActivityReader(metadata: MacActivitySampler(scan: { _ in MacActivityTotals() }))
        var weather = WeatherSnapshot(city: "Synthetic", condition: "Clear", temperature: 20,
                                      high: 25, low: 15, humidity: 50, weatherCode: 0,
                                      source: "qweather", updatedAt: now, stale: false)
        let credits = ["示例数据来源", "https://example.invalid/provider"]
        weather.weatherAttributions = credits
        func wire(_ value: WeatherSnapshot) throws -> [String: Any] {
            store.update(weather: value)
            let snapshot = reader.capture(extras: store.snapshot())
            let frame = try MacTab5Protocol.snapshot(snapshot, device: "001122334455", session: "fixture", sequence: 1, command: nil)
            let root = try XCTUnwrap(MacTab5Protocol.object(frame)["data"] as? [String: Any])
            return try XCTUnwrap(root["weather"] as? [String: Any])
        }
        let tab5 = try wire(weather)
        XCTAssertEqual(tab5["attributions"] as? [String], credits)
        let general = try MacTab5Protocol.object(JSONEncoder().encode(weather))
        XCTAssertNil(general["attributions"])
        XCTAssertNil(general["weatherAttributions"])
        weather.weatherAttributions.append(String(repeating: "x", count: 4096))
        let oversized = try wire(weather)
        XCTAssertNil(oversized["attributions"])
    }

    func testForecastCacheAndActualTab5PacketRetainSeries() throws {
        let name = "forecast-fixture-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: name)!
        defer { defaults.removePersistentDomain(forName: name) }
        let store = MacDataStore(defaults: defaults)
        let weather = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        store.update(weather: weather); store.markWeatherStale()
        XCTAssertEqual(store.snapshot().weather?.hourly?.count, 24)
        let cached = MacDataStore(defaults: defaults).snapshot().weather
        XCTAssertEqual(cached?.daily?.count, 7); XCTAssertEqual(cached?.stale, true)
        var partial = weather; partial.hourly = []; partial.daily = []
        store.update(weather: partial)
        XCTAssertEqual(store.snapshot().weather?.hourlyStale, true)
        XCTAssertEqual(store.snapshot().weather?.dailyStale, true)
        let reader = SessionActivityReader(metadata: MacActivitySampler(scan: { _ in MacActivityTotals() }))
        let packet = try MacTab5Protocol.snapshot(reader.capture(extras: store.snapshot()), device: "001122334455", session: "fixture", sequence: 1, command: nil)
        let root = try MacTab5Protocol.object(packet)["data"] as! [String: Any]
        let wire = root["weather"] as! [String: Any]
        XCTAssertEqual((wire["hourly"] as? [Any])?.count, 24)
        XCTAssertEqual((wire["daily"] as? [Any])?.count, 7)
        XCTAssertLessThan(packet.count, MacTab5Protocol.maximumFrame)
        XCTAssertEqual(wire["pressureHpa"] as? Double, 1013.2)
        XCTAssertEqual(wire["pressureKind"] as? String, "sea_level")
    }

    func testAirQualityScaleBoundariesAndMissingPressure() throws {
        for (aqi, label) in [(0, "优"), (50, "优"), (51, "良"), (100, "良"),
                             (101, "敏感人群不健康"), (150, "敏感人群不健康"),
                             (151, "不健康"), (200, "不健康"), (201, "非常不健康"),
                             (300, "非常不健康"), (301, "危险"), (600, "危险")] {
            let air = Data("{\"current\":{\"us_aqi\":\(aqi),\"pm2_5\":null}}".utf8)
            let w = try MacDataService.parseWeather(forecast: meteo(), air: air, city: "Synthetic", now: now)
            XCTAssertEqual(w.airQualityIndex, aqi); XCTAssertEqual(w.airQualityLabel, label)
            XCTAssertEqual(w.airQualityStandard, "us-epa"); XCTAssertNil(w.pm25)
        }
        var fixture = try JSONSerialization.jsonObject(with: meteo()) as! [String: Any]
        var current = fixture["current"] as! [String: Any]
        for invalid in [NSNull(), -1, 0, 1201, true, "bad"] as [Any] {
            current["pressure_msl"] = invalid; fixture["current"] = current
            let w = try MacDataService.parseWeather(forecast: JSONSerialization.data(withJSONObject: fixture),
                air: Data(#"{"current":{"us_aqi":-1,"pm2_5":12}}"#.utf8), city: "Synthetic", now: now)
            XCTAssertNil(w.pressureHpa); XCTAssertNil(w.pressureKind)
            XCTAssertNil(w.airQualityIndex); XCTAssertNil(w.airQualityLabel)
            XCTAssertEqual(w.pm25, 12)
        }
    }

    func testQAirUsesEPAScaleAndRestrictedCoordinateRequest() throws {
        var w = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        MacWeatherForecast.addQAir(Data(#"{"indexes":[{"code":"qaqi","aqi":0.9,"category":"Excellent"},{"code":"us-epa","aqi":46,"category":"Good"}],"pollutants":[{"code":"pm2p5","concentration":{"value":11,"unit":"μg/m3"}}]}"#.utf8), to: &w)
        XCTAssertEqual(w.airQualityIndex, 46); XCTAssertEqual(w.airQualityLabel, "优")
        XCTAssertEqual(w.airQualityStandard, "us-epa"); XCTAssertEqual(w.pm25, 11)
        var unknown = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        MacWeatherForecast.addQAir(Data(#"{"indexes":[{"code":"qaqi","aqi":0.9}],"pollutants":[{"code":"pm2p5","concentration":{"value":11,"unit":"mg/m3"}}]}"#.utf8), to: &unknown)
        XCTAssertNil(unknown.airQualityIndex); XCTAssertNil(unknown.pm25)
        let r = try MacQWeatherService.airRequest(host: "test.re.qweatherapi.com", key: "synthetic-key", latitude: 12.346, longitude: -67.891)
        XCTAssertEqual(r.url?.path, "/airquality/v1/current/12.35/-67.89")
        XCTAssertEqual(r.url?.query, "lang=zh")
        XCTAssertFalse(r.url!.absoluteString.contains("synthetic-key"))
        XCTAssertEqual(r.value(forHTTPHeaderField: "X-QW-Api-Key"), "synthetic-key")
        XCTAssertThrowsError(try MacQWeatherService.airRequest(host: "evil.example", key: "fixture", latitude: 0, longitude: 0))
        XCTAssertThrowsError(try MacQWeatherService.airRequest(host: "test.qweatherapi.com", key: "fixture", latitude: .nan, longitude: 0))
    }

    func testQAirUsesActualChineseLocalStandard() throws {
        // QWeather returns a regional index, not US EPA data in every country.
        for code in ["cn-mee", "cn-mee-1h"] {
            for (aqi, label) in [(50, "优"), (100, "良"), (150, "轻度污染"),
                                 (200, "中度污染"), (300, "重度污染"), (500, "严重污染")] {
                var w = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
                let data = Data("{\"indexes\":[{\"code\":\"\(code)\",\"aqi\":\(aqi)}]}".utf8)
                MacWeatherForecast.addQAir(data, to: &w)
                XCTAssertEqual(w.airQualityIndex, aqi); XCTAssertEqual(w.airQualityLabel, label)
                XCTAssertEqual(w.airQualityStandard, code)
            }
        }
    }

    func testPM25SubIndexAndPressureTrend() throws {
        var weather = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        MacWeatherForecast.addQAir(Data(#"{"indexes":[{"code":"cn-mee","aqi":42}],"pollutants":[{"code":"pm2p5","concentration":{"value":19,"unit":"μg/m3"},"subIndexes":[{"code":"us-epa","aqi":75},{"code":"cn-mee-1h","aqi":27.2}]}]}"#.utf8), to: &weather)
        XCTAssertEqual(weather.pm25Index, 28)
        XCTAssertEqual(weather.pm25Standard, "cn-mee-1h")
        var pressure = MacWeatherPressureHistory()
        let earlier = now.addingTimeInterval(-10800)
        XCTAssertNil(pressure.observe(identity: "station|a", at: earlier, pressure: 1013.2, now: earlier))
        XCTAssertNil(pressure.observe(identity: "station|a", at: now.addingTimeInterval(-3600), pressure: 1012.4, now: now.addingTimeInterval(-3600)))
        XCTAssertEqual(try XCTUnwrap(pressure.observe(identity: "station|a", at: now, pressure: 1012, now: now)), -1.2, accuracy: 0.001)
        XCTAssertNil(pressure.observe(identity: "sea_level|a", at: now, pressure: 1012, now: now))
        XCTAssertNil(pressure.observe(identity: "sea_level|b", at: now, pressure: 1014, now: now))
        weather.pressureObservedAt = now; weather.pressureLocation = "internal-station"
        weather.pressureChange3hHpa = -1.2
        let wire = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(weather)) as? [String: Any])
        XCTAssertNil(wire["pressureLocation"]); XCTAssertNil(wire["pressureObservedAt"])
        XCTAssertEqual(wire["pm25Index"] as? Int, 28)
        XCTAssertEqual(wire["pressureChange3hHpa"] as? Double, -1.2)
    }

    func testPM25MissingConcentrationDoesNotReuseOldGrade() throws {
        let suite = "pm25-alignment-"+UUID().uuidString
        let defaults = UserDefaults(suiteName:suite)!
        defer { defaults.removePersistentDomain(forName:suite) }
        let store = MacDataStore(defaults:defaults)
        let valid = try MacDataService.parseWeather(forecast:meteo(),air:Data(#"{"current":{"us_aqi":42,"pm2_5":19,"us_aqi_pm2_5":28}}"#.utf8),city:"Synthetic",now:now)
        XCTAssertEqual(valid.airQualityIndex,42); XCTAssertEqual(valid.pm25Index,28)
        store.update(weather:valid)
        let partial = try MacDataService.parseWeather(forecast:meteo(),air:Data(#"{"current":{"us_aqi":44,"us_aqi_pm2_5":32}}"#.utf8),city:"Synthetic",now:now)
        store.update(weather:partial)
        XCTAssertEqual(store.snapshot().weather?.pm25,19)
        XCTAssertEqual(store.snapshot().weather?.airQualityIndex,44)
        XCTAssertNil(store.snapshot().weather?.pm25Index)
        var qweather = try MacDataService.parseWeather(forecast:meteo(),air:nil,city:"Synthetic",now:now)
        MacWeatherForecast.addQAir(Data(#"{"indexes":[{"code":"cn-mee","aqi":42}],"pollutants":[{"code":"pm2p5","concentration":{"value":19,"unit":"μg/m3"},"subIndexes":[{"code":"us-epa","aqi":75}]}]}"#.utf8),to:&qweather)
        XCTAssertEqual(qweather.pm25,19); XCTAssertEqual(qweather.airQualityIndex,42); XCTAssertNil(qweather.pm25Index)
    }
    func testPressureTrendNotExposedOnDisconnectOrCacheRestore() throws {
        let suite = "pressure-alignment-"+UUID().uuidString
        let defaults = UserDefaults(suiteName:suite)!
        defer { defaults.removePersistentDomain(forName:suite) }
        let store = MacDataStore(defaults:defaults)
        var weather = try MacDataService.parseWeather(forecast:meteo(),air:nil,city:"Synthetic",now:now)
        weather.pressureChange3hHpa = -1.2
        store.update(weather:weather)
        XCTAssertEqual(store.snapshot().weather?.pressureChange3hHpa,-1.2)
        XCTAssertNil(MacDataStore(defaults:defaults).snapshot().weather?.pressureChange3hHpa)
        store.markWeatherStale()
        XCTAssertNil(store.snapshot().weather?.pressureChange3hHpa)
        XCTAssertEqual(store.snapshot().weather?.pressureHpa,1013.2)
        XCTAssertTrue(store.snapshot().weather?.stale == true)
    }

    func testFreshPressureTrendSurvivesPartialAirQualityFailure() throws {
        let name = "weather-pressure-partial-" + UUID().uuidString
        let defaults = UserDefaults(suiteName:name)!
        defer { defaults.removePersistentDomain(forName:name) }
        let store = MacDataStore(defaults:defaults)
        let old = try MacDataService.parseWeather(forecast:meteo(),air:Data(#"{"current":{"us_aqi":42,"pm2_5":19}}"#.utf8),city:"Synthetic",now:now)
        store.update(weather:old)
        var partial = try MacDataService.parseWeather(forecast:meteo(),air:nil,city:"Synthetic",now:now.addingTimeInterval(1))
        partial.pressureChange3hHpa = -1.2
        store.update(weather:partial)
        XCTAssertEqual(store.snapshot().weather?.pressureChange3hHpa,-1.2)
        XCTAssertTrue(store.snapshot().weather?.stale == true)
        partial.pressureHpa = nil
        store.update(weather:partial)
        XCTAssertNil(store.snapshot().weather?.pressureChange3hHpa)
    }

    func testWeatherFactsSurvivePartialFailureAndReachDevice() throws {
        let name = "weather-facts-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: name)!
        defer { defaults.removePersistentDomain(forName: name) }
        let store = MacDataStore(defaults: defaults)
        let weather = try MacDataService.parseWeather(forecast: meteo(),
            air: Data(#"{"current":{"us_aqi":68,"pm2_5":12.5}}"#.utf8), city: "Synthetic", now: now)
        store.update(weather: weather)
        var partial = try MacDataService.parseWeather(forecast: meteo(), air: nil, city: "Synthetic", now: now)
        partial.pressureHpa = nil; partial.pressureKind = nil
        store.update(weather: partial)
        let cached = try XCTUnwrap(MacDataStore(defaults: defaults).snapshot().weather)
        XCTAssertEqual(cached.airQualityIndex, 68); XCTAssertEqual(cached.airQualityLabel, "良")
        XCTAssertEqual(cached.pressureHpa, 1013.2); XCTAssertEqual(cached.pm25, 12.5)
        XCTAssertTrue(cached.stale)
        let reader = SessionActivityReader(metadata: MacActivitySampler(scan: { _ in MacActivityTotals() }))
        let packet = try MacTab5Protocol.snapshot(reader.capture(extras: store.snapshot()), device: "001122334455", session: "fixture", sequence: 1, command: nil)
        let root = try MacTab5Protocol.object(packet)["data"] as! [String: Any]
        let wire = root["weather"] as! [String: Any]
        XCTAssertEqual(wire["airQualityLabel"] as? String, "良")
        XCTAssertEqual(wire["airQualityStandard"] as? String, "us-epa")
        XCTAssertEqual(wire["airQualityIndex"] as? Int, 68)
        partial = WeatherSnapshot(city: "Elsewhere", condition: "晴", temperature: 20, high: 25, low: 10,
            humidity: 50, weatherCode: 0, pm25: nil, airQualityIndex: nil, source: "qweather", updatedAt: now, stale: false)
        store.update(weather: partial)
        XCTAssertNil(store.snapshot().weather?.airQualityIndex)
        XCTAssertNil(store.snapshot().weather?.pressureHpa)
    }
    func testQWeatherRequestsRestrictDestinationAndKeepKeyOutOfURL() throws {
        let key = "synthetic-test-key"
        let r = try MacQWeatherService.weatherRequest(.hourly, host: "test.qweatherapi.com", key: key,
                                                      latitude: 56.789, longitude: -12.3451)
        XCTAssertEqual(r.value(forHTTPHeaderField: "X-QW-Api-Key"), key)
        XCTAssertFalse(r.url!.absoluteString.contains(key))
        XCTAssertEqual(r.url?.path, "/weather/v1/hourly/56.79/-12.35")
        let query = URLComponents(url: r.url!, resolvingAgainstBaseURL: false)?.queryItems ?? []
        XCTAssertTrue(query.contains(URLQueryItem(name: "hours", value: "24")))
        XCTAssertTrue(query.contains(URLQueryItem(name: "localTime", value: "true")))
        XCTAssertFalse(query.contains { $0.name == "location" })
        for host in ["test.qweatherapi.com", "test.re.qweatherapi.com"] {
            XCTAssertTrue(MacQWeatherService.validHost(host))
            XCTAssertEqual(try MacQWeatherService.weatherRequest(.current, host: host, key: key, latitude: 0, longitude: 0).url?.host, host)
        }
        for host in ["https://test.qweatherapi.com", "test.qweatherapi.com.evil.example", "qweatherapi.com", "a..qweatherapi.com", "a.-re.qweatherapi.com", "a.re-.qweatherapi.com", "test.qweatherapi.com:443", "-test.qweatherapi.com", "test.qweatherapi.com/path", "user@test.qweatherapi.com"] {
            XCTAssertFalse(MacQWeatherService.validHost(host))
            XCTAssertThrowsError(try MacQWeatherService.weatherRequest(.current, host: host, key: key, latitude: 0, longitude: 0))
        }
        XCTAssertThrowsError(try MacQWeatherService.weatherRequest(.current, host: "test.qweatherapi.com", key: key, latitude: .nan, longitude: 0))
        XCTAssertThrowsError(try MacQWeatherService.weatherRequest(.current, host: "test.qweatherapi.com", key: "bad\r\nkey", latitude: 0, longitude: 0))
    }

    @MainActor
    func testWeatherSourceSelectionShowsOnlyRelevantCredentialsAndKeepsEdits() async {
        _ = NSApplication.shared
        let provider = NSPopUpButton()
        provider.addItems(withTitles: ["Open-Meteo", "和风天气"])
        let host = NSTextField(string: "fixture.re.qweatherapi.com")
        let key = NSSecureTextField(string: "synthetic-unsaved")
        let fields = MacWeatherSourceFields(provider: provider, fields: [host, key])
        XCTAssertTrue(host.isHidden); XCTAssertTrue(key.isHidden)
        provider.selectItem(at: 1); fields.update()
        XCTAssertFalse(host.isHidden); XCTAssertFalse(key.isHidden)
        provider.selectItem(at: 0); fields.update()
        provider.selectItem(at: 1); fields.update()
        XCTAssertEqual(host.stringValue, "fixture.re.qweatherapi.com")
        XCTAssertEqual(key.stringValue, "synthetic-unsaved")
    }
}
