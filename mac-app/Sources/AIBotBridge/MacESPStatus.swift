import Foundation

// ESP8266 has a bounded JSON line; TAB5-only series and bitmap label text
// must not consume its heartbeat budget. Keep the shared snapshot unchanged.
enum MacESPStatus {
    static func project(_ input: [String: Any], extraCompact: Bool = false) -> [String: Any] {
        var data = input
        for key in ["capturedAt", "time", "musicPlaying", "quotaTrend"] { data.removeValue(forKey:key) }
        for key in ["quotaForecast", "geminiTransportVersion", "geminiProjectVersion", "geminiCatalogRevision", "geminiFocus", "geminiReplyVersion", "antigravitySession"] { data[key] = nil }
        if let gemini = data["gemini"] as? [String: Any], let state = gemini["state"] as? String {
            data["gemini"] = ["state": state, "completionActive": gemini["completionActive"] as? Bool ?? false]
        } else { data["gemini"] = nil }
        if var weather = data["weather"] as? [String:Any] {
            for key in ["hourly", "daily", "hourlyStale", "dailyStale"] { weather.removeValue(forKey:key) }
            data["weather"] = weather
        }
        if var metrics = data["systemMetrics"] as? [String:Any] { metrics.removeValue(forKey:"samples"); data["systemMetrics"] = metrics }
        if var activity = data["domesticActivity"] as? [String:Any] { activity.removeValue(forKey:"providers"); data["domesticActivity"] = activity }
        if var stocks = data["stocks"] as? [String:Any], let quotes = stocks["quotes"] as? [[String:Any]] {
            stocks["quotes"] = quotes.prefix(20).map { quote in
                var value = quote; value.removeValue(forKey:"name"); value.removeValue(forKey:"symbol"); return value
            }
            data["stocks"] = stocks
        }
        if var music = data["music"] as? [String:Any] {
            for key in ["album", "artworkWidth", "artworkHeight"] { music.removeValue(forKey:key) }
            data["music"] = music
        }
        // The bounded Google observation carries the source/status and
        // original sample time needed to identify the subscription data.
        // Preserve these through the legacy provider metadata pruning.
        let antigravity = (data["quotas"] as? [String:Any])?["antigravity"] as? [String:Any]
        if antigravity != nil, var quotas = data["quotas"] as? [String:Any] {
            quotas.removeValue(forKey:"antigravity"); data["quotas"] = quotas
        }
        var result = prune(data) as! [String:Any]
        if let antigravity, var quotas = result["quotas"] as? [String:Any] {
            quotas["antigravity"] = removeNullFields(antigravity)
            result["quotas"] = quotas
            result = removeNullFields(result) as! [String:Any]
            // Unlike TAB5, ESP8266 legacy quotas use reset dates and
            // percentage/balance values without displaying window lengths.
            for key in ["quotas","domesticQuotas"] {
                guard var entries = result[key] as? [String:Any] else { continue }
                for (id,value) in entries where id != "antigravity" {
                    guard var quota = value as? [String:Any] else { continue }
                    for field in ["primaryWindowSeconds","weeklyWindowSeconds","planWindowSeconds","planExpiresAt"] {
                        quota.removeValue(forKey:field)
                    }
                    entries[id] = quota
                }
                result[key] = entries
            }
            // On line pressure only, reclaim fields absent from the small
            // screen renderer. The model group IDs supply fixed display names.
            if extraCompact {
                for id in ["claude","codex"] {
                    guard var tool = result[id] as? [String:Any] else { continue }
                    tool.removeValue(forKey:"ageSeconds"); tool.removeValue(forKey:"completionAt")
                    result[id] = tool
                }
                if var weather = result["weather"] as? [String:Any] {
                    for key in ["dateCenterX","pressureHpa","pressureKind","pressureChange3hHpa","pm25Index","pm25Standard","locationStatus","airQualityStandard","airQualityLabel"] {
                        weather.removeValue(forKey:key)
                    }
                    result["weather"] = weather
                }
                if var quotas = result["quotas"] as? [String:Any], var google = quotas["antigravity"] as? [String:Any],
                   let groups = google["groups"] as? [[String:Any]] {
                    google["groups"] = groups.map { group in
                        var copy = group; copy.removeValue(forKey:"name"); return copy
                    }
                    quotas["antigravity"] = google; result["quotas"] = quotas
                }
            }
        }
        return result
    }
    private static func removeNullFields(_ value: Any) -> Any {
        if let array = value as? [Any] { return array.map(removeNullFields) }
        guard let object = value as? [String:Any] else { return value }
        return object.filter { !($0.value is NSNull) }.mapValues(removeNullFields)
    }
    private static func prune(_ value: Any) -> Any {
        if let array = value as? [Any] { return array.map(prune) }
        guard var object = value as? [String:Any] else { return value }
        object.removeValue(forKey:"source"); object.removeValue(forKey:"provider")
        if object["cpuPercent"] == nil { object.removeValue(forKey:"updatedAt") }
        let limits = ["plan":24, "city":32, "condition":16, "title":48, "artist":48, "code":20, "price":20, "changePercent":20]
        for (key, item) in object {
            if let limit = limits[key], let text = item as? String { object[key] = String(String.UnicodeScalarView(text.unicodeScalars.prefix(limit))) }
            else { object[key] = prune(item) }
        }
        return object
    }
}
