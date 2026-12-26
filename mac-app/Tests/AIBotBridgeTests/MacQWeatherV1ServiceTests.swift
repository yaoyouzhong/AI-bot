import AppKit
import Foundation
import XCTest
@testable import AIBotBridge

private final class QWeatherV1URLFixture: URLProtocol {
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        guard let url = request.url,
              let query = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems,
              request.value(forHTTPHeaderField: "X-QW-Api-Key") == "synthetic-weather-key",
              !url.absoluteString.contains("synthetic-weather-key"),
              url.scheme == "https",
              url.host == "test.qweatherapi.com" || url.host == "partial.qweatherapi.com" else {
            client?.urlProtocol(self, didFailWithError: URLError(.badURL)); return
        }
        let now = Date()
        // The fixture at India time keeps a fractional-hour offset in the native wire shape.
        let seconds = 19_800
        let day = MacWeatherForecast.formatter("yyyy-MM-dd", offset: seconds)
        let hour = MacWeatherForecast.formatter("yyyy-MM-dd'T'HH:mmXXXXX", offset: seconds)
        let metadata = ["attributions": ["示例天气数据", "https://example.invalid/attribution"]]
        let expectedQuery = [URLQueryItem(name: "localTime", value: "true"), URLQueryItem(name: "lang", value: "zh")]
        let position = "12.35/-67.89"
        var response: [String: Any]
        var status = 200
        switch url.path {
        case "/geo/v2/city/lookup":
            XCTAssertTrue(query.contains(URLQueryItem(name: "location", value: "Fixture City")))
            response = ["code": "200", "location": [["lat": "12.346", "lon": "-67.891", "name": "Fixture City", "id": "synthetic-ID"]]]
        case "/weather/v1/current/" + position:
            XCTAssertEqual(query.count, 2)
            XCTAssertTrue(expectedQuery.allSatisfy(query.contains))
            response = ["validTime": hour.string(from: now), "condition": ["text": "Cloudy", "code": "101"],
                        "temperature": ["value": 20.75, "unit": "°C"], "humidity": 0.69,
                        "pressure": ["value": 1013.2, "unit": "hPa"], "metadata": metadata]
        case "/weather/v1/daily/" + position:
            XCTAssertTrue(expectedQuery.allSatisfy(query.contains))
            XCTAssertTrue(query.contains(URLQueryItem(name: "days", value: "7")))
            response = ["metadata": metadata, "days": (-1...6).map { index -> [String: Any] in
                let text = day.string(from: now.addingTimeInterval(Double(index) * 86400))
                return ["forecastStartTime": text + "T00:00+05:30",
                    "temperatureMax": ["value": 27, "unit": "°C"], "temperatureMin": ["value": 11, "unit": "°C"],
                    "astro": ["sunrise": text + "T06:10:00+05:30", "sunset": text + "T18:00:00+05:30"],
                    "daytime": ["condition": ["text": "Cloudy"], "precipitation": ["amount": ["value": 0, "unit": "mm"]]],
                    "nighttime": ["precipitation": ["amount": ["value": 0, "unit": "mm"]]]]
            }]
        case "/weather/v1/hourly/" + position:
            XCTAssertTrue(expectedQuery.allSatisfy(query.contains))
            XCTAssertTrue(query.contains(URLQueryItem(name: "hours", value: "24")))
            if url.host == "partial.qweatherapi.com" { status = 503 }
            response = ["metadata": metadata, "hours": (0..<24).map { index -> [String: Any] in
                ["forecastTime": hour.string(from: now.addingTimeInterval(Double(index) * 3600)),
                 "condition": ["text": "Cloudy"], "temperature": ["value": 20, "unit": "°C"],
                 "precipitation": ["probability": 0.37]]
            }]
        case "/airquality/v1/current/" + position:
            XCTAssertFalse(query.contains(URLQueryItem(name: "localTime", value: "true")))
            response = ["metadata": metadata, "indexes": [["code": "cn-mee", "aqi": 42]]]
        default:
            XCTFail("Unexpected route \(url.path)")
            response = [:]; status = 404
        }
        let http = HTTPURLResponse(url: url, statusCode: status, httpVersion: "HTTP/1.1",
                                   headerFields: ["Content-Type": "application/json"])!
        client?.urlProtocol(self, didReceive: http, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: try! JSONSerialization.data(withJSONObject: response))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

final class MacQWeatherV1ServiceTests: XCTestCase {
    private func service() -> MacQWeatherService {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [QWeatherV1URLFixture.self]
        return MacQWeatherService(session: URLSession(configuration: configuration))
    }

    func testNativeTestButtonEntryPreservesForecastAndAirQualityShape() async throws {
        let suite = "weather-v1-preview-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let store = MacDataStore(defaults: defaults)
        let preview = MacDataService(store: store, qweather: service())
        let prefs = MacDataPreferences(city: "Fixture City", latitude: nil, longitude: nil, symbols: [],
                                       automaticLocation: false, weatherProvider: "qweather", qweatherHost: "test.qweatherapi.com")
        let weather = try await preview.previewWeather(prefs, draftKey: "synthetic-weather-key")
        XCTAssertEqual(weather.city, "Fixture City")
        XCTAssertEqual(weather.temperature, 20.75)
        XCTAssertEqual(weather.humidity, 69)
        XCTAssertEqual(weather.pressureKind, "sea_level")
        XCTAssertEqual(weather.utcOffsetSeconds, 19_800)
        XCTAssertEqual(weather.daily?.count, 7)
        XCTAssertEqual(weather.hourly?.count, 24)
        XCTAssertEqual(weather.hourly?.first?.rainProbability, 37)
        XCTAssertEqual(weather.daily?.first?.sunrise, "06:10")
        XCTAssertEqual(weather.airQualityIndex, 42)
        XCTAssertEqual(weather.weatherAttributions, ["示例天气数据", "https://example.invalid/attribution"])
        XCTAssertNil(store.snapshot().weather, "Preview must not write saved weather into the store")
        let wire = try JSONSerialization.jsonObject(with: JSONEncoder().encode(weather)) as! [String: Any]
        XCTAssertNil(wire["weatherAttributions"], "Native metadata must not drift the firmware status schema")
    }

    @MainActor
    func testWeatherTestResultRendersProviderAndAttributionsInExistingFooter() async throws {
        _ = NSApplication.shared
        let prefs = MacDataPreferences(city: "Fixture City", latitude: nil, longitude: nil, symbols: [],
                                       automaticLocation: false, weatherProvider: "qweather", qweatherHost: "test.qweatherapi.com")
        let suite = "weather-v1-footer-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let data = MacDataService(store: MacDataStore(defaults: defaults), qweather: service())
        let form = MacDataSettingsForm(prefs, standalone: true, preview: { draft, key in
            try await data.previewWeather(draft, draftKey: key)
        })
        form.weatherKey.stringValue = "synthetic-weather-key"
        let content = try XCTUnwrap(form.form.window?.contentView)
        func button(_ view: NSView) -> NSButton? {
            if let button = view as? NSButton, button.title == UiText.get("weather.test") { return button }
            return view.subviews.lazy.compactMap { button($0) }.first
        }
        try XCTUnwrap(button(content)).performClick(nil)
        for _ in 0..<80 where !form.form.status.stringValue.contains("https://example.invalid/attribution") {
            try await Task.sleep(nanoseconds: 25_000_000)
        }
        content.layoutSubtreeIfNeeded()
        XCTAssertTrue(form.form.status.stringValue.contains(UiText.get("weather.qweather")))
        XCTAssertTrue(form.form.status.stringValue.contains("示例天气数据"))
        XCTAssertTrue(form.form.status.stringValue.contains("https://example.invalid/attribution"))
        XCTAssertFalse(form.form.status.stringValue.contains("synthetic-weather-key"))
        let frame = form.form.status.frame
        XCTAssertGreaterThan(frame.width, 0)
        XCTAssertGreaterThan(frame.height, 20)
        if let path = ProcessInfo.processInfo.environment["AIBOT_WEATHER_FIXTURE_PREVIEW"],
           let image = content.bitmapImageRepForCachingDisplay(in: content.bounds) {
            content.cacheDisplay(in: content.bounds, to: image)
            try image.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
        }
        form.form.window?.close()
    }

    func testOptionalHourlyHTTPFailureStillReturnsCurrentDailyAndAirQuality() async throws {
        let preview = service()
        let weather = try await preview.fetch(host: "partial.qweatherapi.com", key: "synthetic-weather-key",
                                               latitude: 12.346, longitude: -67.891, label: "Fixture")
        XCTAssertEqual(weather.temperature, 20.75)
        XCTAssertEqual(weather.daily?.count, 7)
        XCTAssertNil(weather.hourly)
        XCTAssertNil(weather.hourlyStale)
        XCTAssertEqual(weather.airQualityIndex, 42)
    }
}
