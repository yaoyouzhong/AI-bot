import Foundation

struct MacWeatherPressureHistory {
    private var identity = ""
    private var samples: [(Date, Double)] = []

    mutating func observe(identity: String, at observed: Date?, pressure: Double?, now: Date) -> Double? {
        if self.identity != identity { self.identity = identity; samples.removeAll() }
        guard !identity.isEmpty, let observed, let pressure, (1...1200).contains(pressure),
              (-60...1800).contains(now.timeIntervalSince(observed)),
              samples.last.map({ observed >= $0.0 }) ?? true else { return nil }
        let target = observed.addingTimeInterval(-10800)
        samples.removeAll { $0.0 < target.addingTimeInterval(-900) || $0.0 == observed }
        samples.append((observed, pressure))
        if samples.count > 64 { samples.removeFirst(samples.count - 64) }
        let best = samples.min { abs($0.0.timeIntervalSince(target)) < abs($1.0.timeIntervalSince(target)) }
        guard let best, abs(best.0.timeIntervalSince(target)) <= 900 else { return nil }
        return pressure - best.1
    }
}

// Project the providers' public fields into the existing TAB5 forecast schema.
enum MacWeatherForecast {
    static func number(_ value: Any?, range: ClosedRange<Double> = -1e6...1e6) -> Double? {
        guard let n = MacDomesticQuotaParser.number(value), range.contains(n) else { return nil }
        return n
    }
    static func formatter(_ format: String, offset: Int = 0) -> DateFormatter {
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX")
        f.calendar = Calendar(identifier: .gregorian); f.timeZone = TimeZone(secondsFromGMT: offset)
        f.dateFormat = format; f.isLenient = false; return f
    }
    static func date(_ text: String, format: String, offset: Int = 0) -> Date? {
        let f = formatter(format, offset: offset)
        guard let value = f.date(from: text), f.string(from: value) == text else { return nil }
        return value
    }
    static func solar(_ value: Any?, day: String) -> String? {
        guard let text = value as? String else { return nil }
        if date(text, format: "HH:mm") != nil { return text }
        if text.hasPrefix(day + "T"), date(text, format: "yyyy-MM-dd'T'HH:mm") != nil {
            return String(text.suffix(5))
        }
        return nil
    }
    static func root(_ data: Data) throws -> [String: Any] {
        guard data.count <= 2_000_000, let root = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw MacQWeatherService.Failure.response
        }
        return root
    }
    static func addMeteo(_ data: Data, to value: inout WeatherSnapshot, now: Date) throws {
        let root = try root(data)
        let current = root["current"] as? [String: Any] ?? [:]
        value.pressureHpa = number(current["pressure_msl"], range: 1...1200)
        value.pressureKind = value.pressureHpa == nil ? nil : "sea_level"
        let offset = number(root["utc_offset_seconds"], range: -43200...50400).map(Int.init)
        value.utcOffsetSeconds = offset
        // Without an explicit city timezone, do not guess which hours are future.
        guard let offset else { return }
        if let stamp = current["time"] as? String {
            value.pressureObservedAt = date(stamp, format: "yyyy-MM-dd'T'HH:mm", offset: offset)
        }
        if let latitude = number(root["latitude"], range: -90...90),
           let longitude = number(root["longitude"], range: -180...180) {
            value.pressureLocation = String(format: "%.5f,%.5f", locale: Locale(identifier: "en_US_POSIX"), latitude, longitude)
        }
        let day = formatter("yyyy-MM-dd", offset: offset).string(from: now)
        let hours = root["hourly"] as? [String: Any] ?? [:]
        let days = root["daily"] as? [String: Any] ?? [:]
        func at(_ object: [String: Any], _ key: String, _ i: Int) -> Any? {
            guard let list = object[key] as? [Any], list.indices.contains(i) else { return nil }
            return list[i]
        }
        let startHour = floor((now.timeIntervalSince1970 + Double(offset)) / 3600) * 3600 - Double(offset)
        var seen = Set<String>()
        value.hourly = (hours["time"] as? [String] ?? []).enumerated().compactMap { i, text -> MacWeatherHour? in
            guard let stamp = date(text, format: "yyyy-MM-dd'T'HH:mm", offset: offset),
                  stamp.timeIntervalSince1970 >= startHour, seen.insert(text).inserted else { return nil }
            let code = number(at(hours, "weather_code", i), range: 0...999).map(Int.init)
            return MacWeatherHour(time: text, condition: code.map(MacDataService.condition) ?? "--",
                temperature: number(at(hours, "temperature_2m", i), range: -100...100),
                rainProbability: number(at(hours, "precipitation_probability", i), range: 0...100))
        }.sorted { $0.time < $1.time }.prefix(24).map { $0 }
        seen.removeAll()
        value.daily = (days["time"] as? [String] ?? []).enumerated().compactMap { i, text -> MacWeatherDay? in
            guard date(text, format: "yyyy-MM-dd") != nil, text >= day, seen.insert(text).inserted else { return nil }
            let code = number(at(days, "weather_code", i), range: 0...999).map(Int.init)
            return MacWeatherDay(date: text, condition: code.map(MacDataService.condition) ?? "--",
                low: number(at(days, "temperature_2m_min", i), range: -100...100),
                high: number(at(days, "temperature_2m_max", i), range: -100...100),
                rainProbability: number(at(days, "precipitation_probability_max", i), range: 0...100),
                precipitationMm: number(at(days, "precipitation_sum", i), range: 0...10000),
                sunrise: solar(at(days, "sunrise", i), day: text), sunset: solar(at(days, "sunset", i), day: text),
                daylightSeconds: number(at(days, "daylight_duration", i), range: 0...86400))
        }.sorted { $0.date < $1.date }.prefix(7).map { $0 }
        value.hourlyStale = false; value.dailyStale = false
    }
    static func qRoot(_ data: Data) throws -> [String: Any] {
        let r = try root(data)
        guard r["code"] as? String == "200" else { throw MacQWeatherService.Failure.response }
        return r
    }
    // Open-Meteo supplies the US EPA scale, not the Chinese AQI scale.
    static func usAirLabel(_ index: Int) -> String {
        switch index {
        case ...50: return "优"
        case ...100: return "良"
        case ...150: return "敏感人群不健康"
        case ...200: return "不健康"
        case ...300: return "非常不健康"
        default: return "危险"
        }
    }
    static func addMeteoAir(_ data: Data?, to value: inout WeatherSnapshot) {
        guard let data, let r = try? root(data), let c = r["current"] as? [String: Any] else { return }
        if let aqi = number(c["us_aqi"], range: 0...10000) {
            value.airQualityIndex = Int(aqi.rounded())
            value.airQualityLabel = usAirLabel(value.airQualityIndex!)
            value.airQualityStandard = "us-epa"
        }
        value.pm25 = number(c["pm2_5"], range: 0...100000)
        if value.pm25 != nil, let index = number(c["us_aqi_pm2_5"], range: 0...10000) {
            value.pm25Index = Int(index.rounded(.up)); value.pm25Standard = "us-epa"
        }
    }
    struct Air: Codable {
        var airQualityIndex: Int?, airQualityLabel: String?, airQualityStandard: String?
        var pm25: Double?, pm25Index: Int?, pm25Standard: String?
    }

    struct Reading<T: Codable>: Codable {
        let data: T
        let credits: [String]
        init(_ data: T, _ root: [String: Any]) {
            self.data = data
            credits = (path(root, "metadata", "attributions") as? [String] ?? []).filter { !$0.isEmpty }
        }
        func attribute(_ value: inout WeatherSnapshot) {
            for entry in credits where !value.weatherAttributions.contains(entry) {
                value.weatherAttributions.append(entry)
            }
        }
    }

    static func addQAir(_ data: Data?, to value: inout WeatherSnapshot) {
        if let data, let air = try? qAir(data) { apply(air, to: &value) }
    }
    static func apply(_ air: Reading<Air>, to value: inout WeatherSnapshot) {
        air.attribute(&value)
        value.airQualityIndex = air.data.airQualityIndex
        value.airQualityStandard = air.data.airQualityStandard
        value.airQualityLabel = air.data.airQualityLabel
        value.pm25 = air.data.pm25
        value.pm25Index = air.data.pm25Index
        value.pm25Standard = air.data.pm25Standard
    }
    static func qAir(_ data: Data) throws -> Reading<Air> {
        let r = try qPayload(data)
        var value = Air()
        // The existing device field uses integer AQI. Never round fractional QAQI into that scale.
        let indexes = r["indexes"] as? [[String: Any]] ?? []
        let supported = ["cn-mee", "cn-mee-1h", "us-epa", "us-epa-nc"]
        if let item = supported.lazy.compactMap({ code in indexes.first { $0["code"] as? String == code } }).first,
           let standard = item["code"] as? String,
           let aqi = number(item["aqi"], range: 0...10000) {
            value.airQualityIndex = Int(aqi.rounded())
            value.airQualityStandard = standard
            if standard.hasPrefix("cn-mee") {
                switch value.airQualityIndex! {
                case ...50: value.airQualityLabel = "优"
                case ...100: value.airQualityLabel = "良"
                case ...150: value.airQualityLabel = "轻度污染"
                case ...200: value.airQualityLabel = "中度污染"
                case ...300: value.airQualityLabel = "重度污染"
                default: value.airQualityLabel = "严重污染"
                }
            } else { value.airQualityLabel = usAirLabel(value.airQualityIndex!) }
        }
        let pollutants = r["pollutants"] as? [[String: Any]] ?? []
        if let pm = pollutants.first(where: { $0["code"] as? String == "pm2p5" }),
           let concentration = pm["concentration"] as? [String: Any],
           ["μg/m3", "µg/m3", "μg/m³", "µg/m³"].contains(concentration["unit"] as? String ?? "") {
            value.pm25 = number(concentration["value"], range: 0...100000)
            if value.pm25 != nil, let subIndexes = pm["subIndexes"] as? [[String: Any]], let standard = value.airQualityStandard {
                let codes = standard.hasPrefix("cn-mee") ? ["cn-mee-1h", "cn-mee"] : [standard]
                for code in codes {
                    guard let index = subIndexes.first(where: { $0["code"] as? String == code }),
                          let score = number(index["aqi"], range: 0...10000) else { continue }
                    value.pm25Index = Int(score.rounded(.up)); value.pm25Standard = code
                    break
                }
            }
        }
        guard value.airQualityIndex != nil || value.pm25 != nil else { throw MacQWeatherService.Failure.response }
        return Reading(value, r)
    }

    private static func qPayload(_ data: Data) throws -> [String: Any] {
        let r = try root(data)
        guard r["error"] == nil, r["code"] == nil || r["code"] as? String == "200" else {
            throw MacQWeatherService.Failure.response
        }
        return r
    }

    private static func path(_ root: Any?, _ keys: String...) -> Any? {
        keys.reduce(root) { value, key in (value as? [String: Any])?[key] }
    }

    private static func quantity(_ value: Any?, unit: String, range: ClosedRange<Double>) -> Double? {
        guard let value = value as? [String: Any], value["unit"] as? String == unit else { return nil }
        return number(value["value"], range: range)
    }

    private static func percentage(_ value: Any?) -> Double? {
        number(value, range: 0...1).map { $0 * 100 }
    }

    private static func qInstant(_ value: Any?) -> (Date, Int)? {
        guard let text = value as? String,
              text.range(of: #"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,9})?)?(Z|[+-]\d{2}:\d{2})$"#,
                         options: .regularExpression) != nil,
              let offset = text.hasSuffix("Z") ? 0 : timeOffset(String(text.suffix(6))) else { return nil }
        for f in ["yyyy-MM-dd'T'HH:mmXXXXX", "yyyy-MM-dd'T'HH:mm:ssXXXXX", "yyyy-MM-dd'T'HH:mm:ss.SSSXXXXX"] {
            if let stamp = formatter(f).date(from: text) { return (stamp, offset) }
        }
        return nil
    }

    private static func qSolar(_ value: Any?, day: String) -> String? {
        guard let (stamp, offset) = qInstant(value),
              formatter("yyyy-MM-dd", offset: offset).string(from: stamp) == day else { return nil }
        return formatter("HH:mm", offset: offset).string(from: stamp)
    }

    struct Current: Codable {
        let temperature: Double, humidity: Int, condition: String, code: Int
        let observed: Date, offset: Int, pressure: Double?
    }
    static func qCurrent(_ data: Data) throws -> Reading<Current> {
        let currentRoot = try qPayload(data)
        guard let temp = quantity(currentRoot["temperature"], unit: "°C", range: -100...100),
              let humidity = percentage(currentRoot["humidity"]),
              let condition = path(currentRoot, "condition", "text") as? String, !condition.isEmpty,
              let (observed, offset) = qInstant(currentRoot["validTime"]) else { throw MacQWeatherService.Failure.response }
        return Reading(Current(temperature: temp, humidity: Int(humidity.rounded()), condition: String(condition.prefix(80)),
                               code: qCode(path(currentRoot, "condition", "code") as? String), observed: observed, offset: offset,
                               pressure: quantity(currentRoot["pressure"], unit: "hPa", range: 1...1200)), currentRoot)
    }

    static func qDays(_ data: Data, now: Date) throws -> Reading<[MacWeatherDay]> {
        let dailyRoot = try qPayload(data)
        guard let rows = dailyRoot["days"] as? [[String: Any]],
              let offset = rows.lazy.compactMap({ qInstant($0["forecastStartTime"])?.1 }).first else {
            throw MacQWeatherService.Failure.response
        }
        let today = formatter("yyyy-MM-dd", offset: offset).string(from: now)
        var seen = Set<String>()
        let days = rows.compactMap { row -> MacWeatherDay? in
            guard let (start, dayOffset) = qInstant(row["forecastStartTime"]) else { return nil }
            let day = formatter("yyyy-MM-dd", offset: dayOffset).string(from: start)
            guard day >= today, seen.insert(day).inserted else { return nil }
            let dayRain = quantity(path(row, "daytime", "precipitation", "amount"), unit: "mm", range: 0...10000)
            let nightRain = quantity(path(row, "nighttime", "precipitation", "amount"), unit: "mm", range: 0...10000)
            let precip = dayRain.flatMap { a in nightRain.flatMap { b in a + b <= 10000 ? a + b : nil } }
            let rainProbability = [percentage(path(row, "daytime", "precipitation", "probability")),
                                   percentage(path(row, "nighttime", "precipitation", "probability"))].compactMap { $0 }.max()
            return MacWeatherDay(date: day, condition: String((path(row, "daytime", "condition", "text") as? String ?? "--").prefix(80)),
                low: quantity(row["temperatureMin"], unit: "°C", range: -100...100),
                high: quantity(row["temperatureMax"], unit: "°C", range: -100...100),
                rainProbability: rainProbability, precipitationMm: precip,
                sunrise: qSolar(path(row, "astro", "sunrise"), day: day),
                sunset: qSolar(path(row, "astro", "sunset"), day: day), daylightSeconds: nil)
        }.sorted { $0.date < $1.date }.prefix(7).map { $0 }
        guard let first = days.first, first.date == today, let low = first.low, let high = first.high,
              low <= high else { throw MacQWeatherService.Failure.response }
        return Reading(days, dailyRoot)
    }

    static func qHours(_ data: Data, now: Date) throws -> Reading<[MacWeatherHour]> {
        let h = try qPayload(data)
        guard let rows = h["hours"] as? [[String: Any]] else { throw MacQWeatherService.Failure.response }
        var seenHours = Set<Date>()
        let prepared = rows.compactMap { row -> (Date, MacWeatherHour)? in
            guard let time = row["forecastTime"] as? String, let (stamp, _) = qInstant(time),
                  stamp > now.addingTimeInterval(-3600), seenHours.insert(stamp).inserted else { return nil }
            guard let temp = quantity(row["temperature"], unit: "°C", range: -100...100) else { return nil }
            return (stamp, MacWeatherHour(time: time, condition: String((path(row, "condition", "text") as? String ?? "--").prefix(80)),
                temperature: temp,
                rainProbability: percentage(path(row, "precipitation", "probability"))))
        }.sorted { $0.0 < $1.0 }.prefix(24).map { $0.1 }
        guard !prepared.isEmpty else { throw MacQWeatherService.Failure.response }
        return Reading(prepared, h)
    }

    static func qweather(current: Data, daily: Data, hourly: Data?, city: String, now: Date = Date()) throws -> WeatherSnapshot {
        try snapshot(current: qCurrent(current), daily: qDays(daily, now: now),
                     hourly: hourly.flatMap { try? qHours($0, now: now) }, city: city, now: now, updated: now)
    }

    static func snapshot(current: Reading<Current>, daily: Reading<[MacWeatherDay]>,
                         hourly: Reading<[MacWeatherHour]>?, city: String, now: Date, updated: Date) throws -> WeatherSnapshot {
        let c = current.data
        let today = formatter("yyyy-MM-dd", offset: c.offset).string(from: now)
        let days = daily.data.filter { $0.date >= today }
        guard let first = days.first, first.date == today, let high = first.high, let low = first.low, low <= high else {
            throw MacQWeatherService.Failure.response
        }
        var value = WeatherSnapshot(city: city, condition: c.condition, temperature: c.temperature,
            high: high, low: low, humidity: c.humidity, weatherCode: c.code,
            pm25: nil, airQualityIndex: nil, source: "qweather", updatedAt: updated, stale: false,
            utcOffsetSeconds: c.offset, daily: days, dailyStale: false)
        value.pressureHpa = c.pressure
        value.pressureKind = c.pressure == nil ? nil : "sea_level"
        value.pressureObservedAt = c.observed
        current.attribute(&value)
        daily.attribute(&value)
        if let hourly {
            let hours = hourly.data.filter { isLiveHour($0, now: now) }
            if !hours.isEmpty {
                value.hourly = hours; value.hourlyStale = false
                hourly.attribute(&value)
            }
        }
        return value
    }

    static func isLiveHour(_ hour: MacWeatherHour, now: Date) -> Bool {
        guard let stamp = qInstant(hour.time)?.0 else { return false }
        return stamp > now.addingTimeInterval(-3600)
    }
    static func timeOffset(_ text: String) -> Int? {
        let chars = Array(text)
        guard chars.count == 6, chars[0] == "+" || chars[0] == "-", chars[3] == ":",
              let h = Int(String(chars[1...2])), let m = Int(String(chars[4...5])), h <= 14, m < 60 else { return nil }
        let result = (h * 3600 + m * 60) * (chars[0] == "-" ? -1 : 1)
        return (-43200...50400).contains(result) ? result : nil
    }
    private static func qCode(_ text: String?) -> Int {
        guard let code = text.flatMap(Int.init) else { return -1 }
        switch code {
        case 100, 150: return 0
        case 101...103, 151...153: return 2
        case 104: return 3
        case 302...304: return 95
        case 300...399: return 61
        case 400...499: return 71
        case 500...515: return 45
        default: return -1
        }
    }
}
