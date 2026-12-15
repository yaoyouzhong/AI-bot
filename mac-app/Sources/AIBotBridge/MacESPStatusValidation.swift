import Foundation

enum MacESPStatusValidation {
    static func run() throws -> Int {
        var count = 0
        func check(_ name: String, _ ok: Bool) throws { guard ok else { throw MacTab5LocalError.invalid("ESP status: " + name) }; count += 1 }
        let now = Date(timeIntervalSince1970:1_800_000_000)
        let hours = (0..<48).map { MacWeatherHour(time:"2026-10-26T\($0):00",condition:"多云转小雨",temperature:20,rainProbability:40) }
        let days = (0..<14).map { MacWeatherDay(date:"2026-10-\($0)",condition:"多云",low:15,high:25,rainProbability:40,precipitationMm:3,sunrise:"06:00",sunset:"18:00",daylightSeconds:43200) }
        let weather = WeatherSnapshot(city:"中文城市",condition:"多云",temperature:20,high:25,low:15,humidity:60,weatherCode:3,source:"fixture",updatedAt:now,stale:false,hourly:hours,daily:days)
        let quotes = (0..<20).map { StockQuote(symbol:"sh\($0)",code:"600\($0)",name:"中文股票名称\($0)",price:"123.45",changePercent:"0.00",trend:0) }
        let policy = MacDisplayPolicy(selectedMode:"stocks",cycleEnabled:false,intervalSeconds:15,pages:["codex","claude","weather","stocks"])
        let snapshot = MacStatusSnapshot(version:1,time:"12:34:56",epochUtc:1_800_000_000,utcOffsetSeconds:28800,capturedAt:now,codex:.init(state:"working",ageSeconds:0),claude:.init(state:"idle",ageSeconds:0),musicPlaying:false,weather:weather,stocks:.init(quotes:quotes,updatedAt:now,stale:false),systemMetrics:.init(cpuPercent:0,memoryPercent:25,uploadBytesPerSecond:0,downloadBytesPerSecond:0,updatedAt:now,samples:Array(repeating:.init(upload:10,download:20),count:120)),quotas:nil,music:nil,displayPolicy:policy)
        let encoder = JSONEncoder(); encoder.dateEncodingStrategy = .iso8601; encoder.outputFormatting = [.sortedKeys]
        let original = try encoder.encode(snapshot)
        try check("oversize regression fixture",original.count > 6144)
        guard let frame = SerialBridge.statusFrame(snapshot), let root = try JSONSerialization.jsonObject(with:Data(frame.dropFirst(7).dropLast())) as? [String:Any], let data = root["data"] as? [String:Any] else { throw MacTab5LocalError.invalid("ESP status missing frame") }
        try check("complete bounded heartbeat",frame.last == 10 && frame.dropLast().count <= 6144 && root["version"] as? Int == 1 && root["type"] as? String == "status")
        let w = data["weather"] as? [String:Any], m = data["systemMetrics"] as? [String:Any]
        try check("forecast omitted only in projection",w?["hourly"] == nil && w?["daily"] == nil && w?["city"] as? String == "中文城市")
        try check("metrics timestamp and zero retained",m?["samples"] == nil && m?["updatedAt"] != nil && m?["cpuPercent"] as? Int == 0)
        let q = (data["stocks"] as? [String:Any])?["quotes"] as? [[String:Any]]
        try check("all stock values retained",q?.count == 20 && q?.first?["price"] as? String == "123.45" && q?.first?["trend"] as? Int == 0 && q?.first?["name"] == nil)
        try check("display choices retained",(data["displayPolicy"] as? [String:Any])?["pages"] as? [String] == policy.pages && (data["displayPolicy"] as? [String:Any])?["cycleEnabled"] as? Bool == false)
        try check("shared snapshot unmodified",try encoder.encode(snapshot) == original && snapshot.stocks?.quotes.first?.name == "中文股票名称0")
        // Full combined observation using synthetic data, not a local account
        // or CLI. The three model groups include zero, unknown, disabled and
        // count-based quota windows and must not replace legacy quota fields.
        let google = AntigravityQuotaSnapshot(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:[
            .init(id:"gemini",name:"Gemini Models",windows:[
                .init(durationSeconds:18000,remainingPercent:0,remainingCount:nil,resetAt:now.addingTimeInterval(7200),disabled:false),
                .init(durationSeconds:604800,remainingPercent:64.75,remainingCount:nil,resetAt:now.addingTimeInterval(259200),disabled:false)]),
            .init(id:"claude_gpt",name:"Claude and GPT Models",windows:[
                .init(durationSeconds:18000,remainingPercent:nil,remainingCount:nil,resetAt:nil,disabled:nil),
                .init(durationSeconds:604800,remainingPercent:nil,remainingCount:nil,resetAt:nil,disabled:true)]),
            .init(id:"gemini_argon",name:"Gemini Argon",windows:[
                .init(durationSeconds:604800,remainingPercent:nil,remainingCount:99_999_999,resetAt:now.addingTimeInterval(345600),disabled:false)])])
        let claudeQuota = ProviderQuotaSnapshot(provider:"claude",plan:"MAX",primaryPercent:34.5,primaryResetsAt:now.addingTimeInterval(7200),
            weeklyPercent:61.2,weeklyResetsAt:now.addingTimeInterval(259200),resetCreditsAvailable:nil,resetCreditExpiresAt:[],
            updatedAt:now,stale:false,primaryWindowSeconds:18000,weeklyWindowSeconds:604800)
        let codexQuota = ProviderQuotaSnapshot(provider:"codex",plan:"PLUS",primaryPercent:0,primaryResetsAt:now.addingTimeInterval(7200),
            weeklyPercent:42,weeklyResetsAt:now.addingTimeInterval(604800),resetCreditsAvailable:2,resetCreditExpiresAt:[1_800_259_200,1_800_864_000],
            updatedAt:now,stale:false,primaryWindowSeconds:18000,weeklyWindowSeconds:604800)
        func plan(_ provider:String) -> DomesticProviderQuotaSnapshot {
            .init(provider:provider,plan:"Token Plan",primaryPercent:nil,primaryResetsAt:nil,weeklyPercent:nil,weeklyResetsAt:nil,balance:nil,usedCost:nil,currency:nil,
                  updatedAt:now,stale:false,planPercent:25,planResetsAt:now.addingTimeInterval(1728000),planWindowSeconds:2592000,planExpiresAt:now.addingTimeInterval(3456000))
        }
        func window(_ provider:String) -> DomesticProviderQuotaSnapshot {
            .init(provider:provider,plan:"Ultra",primaryPercent:20,primaryResetsAt:now.addingTimeInterval(10800),weeklyPercent:42,weeklyResetsAt:now.addingTimeInterval(345600),
                  balance:nil,usedCost:nil,currency:nil,updatedAt:now,stale:false,primaryWindowSeconds:18000,weeklyWindowSeconds:604800)
        }
        func balance(_ provider:String, amount:Double) -> DomesticProviderQuotaSnapshot {
            .init(provider:provider,plan:"PAYG",primaryPercent:nil,primaryResetsAt:nil,weeklyPercent:nil,weeklyResetsAt:nil,balance:amount,usedCost:9.75,currency:"CNY",
                  updatedAt:now,stale:false)
        }
        let domestic = DomesticQuotaSnapshot(alibaba:plan("alibaba"),kimi:window("kimi"),miniMax:window("minimax"),deepSeek:balance("deepseek",amount:28.5),
             zhipu:balance("zhipu",amount:0),stepFun:balance("stepfun",amount:28.5),baidu:plan("baidu"),xiaomi:plan("xiaomi"))
        let stressedStocks = (0..<20).map { StockQuote(symbol:"sh000001",code:String(format:"%06d",$0),name:String(repeating:"股",count:100),
            price:"1234567890.12",changePercent:"+100.00%",trend:1) }
        let googlePolicy = MacDisplayPolicy(selectedMode:"antigravity",cycleEnabled:false,intervalSeconds:15,pages:MacDisplayPolicy.modes)
        func combined(_ googleQuota:AntigravityQuotaSnapshot?) -> MacStatusSnapshot {
            return MacStatusSnapshot(version:1,time:snapshot.time,epochUtc:snapshot.epochUtc,utcOffsetSeconds:snapshot.utcOffsetSeconds,
                capturedAt:now,codex:.init(state:"working",ageSeconds:0,needsInput:true,completionSequence:128,completionAt:snapshot.epochUtc,tokensToday:9_999_999),
                claude:.init(state:"idle",ageSeconds:120,tokensToday:123_456),musicPlaying:true,weather:weather,
                stocks:.init(quotes:stressedStocks,updatedAt:now,stale:false),systemMetrics:snapshot.systemMetrics,
                quotas:.init(claude:claudeQuota,codex:codexQuota,antigravity:googleQuota),
                music:.init(title:String(repeating:"音",count:200),artist:String(repeating:"人",count:200),album:"fixture",playing:true,elapsedSeconds:95,durationSeconds:260,updatedAt:now),
                displayPolicy:googlePolicy,domesticQuotas:domestic,followApp:"codex")
        }
        func wire(_ value:MacStatusSnapshot) throws -> (Int,[String:Any]) {
            guard let bytes = SerialBridge.statusFrame(value), bytes.last == 10, let frame = try JSONSerialization.jsonObject(with:Data(bytes.dropFirst(7).dropLast())) as? [String:Any],
                let data = frame["data"] as? [String:Any] else { throw MacTab5LocalError.invalid("Combined ESP status missing frame") }
            return (bytes.dropLast().count,data)
        }
        let full = combined(google), originalFull = try encoder.encode(full)
        let (googleBytes,googleData) = try wire(full)
        let (_,baselineData) = try wire(combined(nil))
        let googleQuotas = (googleData["quotas"] as? [String:Any]) ?? [:], baselineQuotas = (baselineData["quotas"] as? [String:Any]) ?? [:]
        let observation = googleQuotas["antigravity"] as? [String:Any] ?? [:]
        let groups = observation["groups"] as? [[String:Any]] ?? []
        func getWindows(_ index:Int) -> [[String:Any]] { guard groups.indices.contains(index) else { return [] }; return groups[index]["windows"] as? [[String:Any]] ?? [] }
        try check("combined ESP budget and all stocks",googleBytes <= 6144 && ((googleData["stocks"] as? [String:Any])?["quotes"] as? [[String:Any]])?.count == 20)
        try check("combined source and sample",observation["source"] as? String == "agy_usage" && observation["status"] as? String == "ok" &&
            observation["updatedAt"] != nil && observation["stale"] as? Bool == false && groups.count == 3)
        try check("zero real count and unknown disabled",getWindows(0).first?["remainingPercent"] as? Double == 0 &&
            getWindows(0).last?["durationSeconds"] as? Int == 604800 && getWindows(0).last?["resetAt"] != nil &&
            getWindows(1).first?["remainingPercent"] == nil && getWindows(1).first?["remainingCount"] == nil && getWindows(1).last?["disabled"] as? Bool == true &&
            getWindows(2).first?["remainingCount"] as? Double == 99_999_999)
        func same(_ x:Any?,_ y:Any?) -> Bool {
            if x == nil || y == nil { return x == nil && y == nil }
            return NSDictionary(dictionary:["field":x!]).isEqual(to:["field":y!])
        }
        for id in ["claude","codex"] {
            let quota = googleQuotas[id] as? [String:Any] ?? [:], old = baselineQuotas[id] as? [String:Any] ?? [:]
            for field in ["plan","primaryPercent","weeklyPercent","primaryResetsAt","weeklyResetsAt","resetCreditsAvailable","resetCreditExpiresAt","stale"] {
                try check("Google preserves \(id).\(field)",same(quota[field],old[field]))
            }
        }
        let domesticData = googleData["domesticQuotas"] as? [String:Any] ?? [:], oldDomestic = baselineData["domesticQuotas"] as? [String:Any] ?? [:]
        for id in ["alibaba","kimi","miniMax","deepSeek","zhipu","stepFun","baidu","xiaomi"] {
            let quota = domesticData[id] as? [String:Any] ?? [:], old = oldDomestic[id] as? [String:Any] ?? [:]
            for field in ["plan","planPercent","planResetsAt","primaryPercent","weeklyPercent","primaryResetsAt","weeklyResetsAt","balance","usedCost","currency","stale"] {
                try check("Google preserves \(id).\(field)",same(quota[field],old[field]))
            }
        }
        try check("Google absent for disabled sender",baselineQuotas["antigravity"] == nil)
        let tab5 = try MacTab5Protocol.object(MacTab5Protocol.snapshot(full,device:"001122334455",session:"fixture",sequence:1,command:nil))
        let tab5Data = tab5["data"] as? [String:Any] ?? [:], tab5Quotas = tab5Data["quotas"] as? [String:Any] ?? [:]
        let tab5Google = tab5Quotas["antigravity"] as? [String:Any] ?? [:], tab5Details = tab5Data["quotaDetails"] as? [[String:Any]] ?? []
        let tab5Groups = tab5Google["groups"] as? [[String:Any]] ?? []
        try check("TAB5 same Google observation",tab5Google["source"] as? String == "agy_usage" && tab5Groups.count == groups.count &&
            zip(tab5Groups,groups).allSatisfy { pair in
                same(pair.0["id"],pair.1["id"]) && same(pair.0["windows"],pair.1["windows"])
            })
        try check("TAB5 legacy indices unchanged",tab5Details.count == 11 && tab5Details.first?["id"] as? String == "claude" &&
            tab5Details[1]["id"] as? String == "codex" && tab5Details.last?["id"] as? String == "volcengine")
        let missing = AntigravityQuotaSnapshot(source:"agy_usage",status:"unsupported_version",updatedAt:nil,stale:true,groups:[])
        let (_,missingData) = try wire(combined(missing))
        let missingQuota = (missingData["quotas"] as? [String:Any])?["antigravity"] as? [String:Any]
        try check("missing version is unknown",missingQuota?["status"] as? String == "unsupported_version" &&
            missingQuota?["stale"] as? Bool == true && (missingQuota?["groups"] as? [[String:Any]])?.isEmpty == true)
        let maximal = AntigravityQuotaSnapshot(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:google.groups.map { group in
            .init(id:group.id,name:group.name,windows:group.windows.map { w in
                .init(durationSeconds:w.durationSeconds,remainingPercent:nil,remainingCount:999_999_999_999_999.9,
                      resetAt:now.addingTimeInterval(604800),disabled:false)
            })
        })
        let (maxGoogleBytes,_) = try wire(combined(maximal))
        try check("maximum Google count all five windows bounded",maxGoogleBytes<=6144)
        try check("combined projection does not mutate shared snapshot",try encoder.encode(full)==originalFull)
        let compactRaw = try JSONSerialization.jsonObject(with:originalFull) as! [String:Any]
        let forcedCompact = MacESPStatus.project(compactRaw,extraCompact:true)
        let compressedQuotas = forcedCompact["quotas"] as? [String:Any] ?? [:]
        let compressedGoogle = compressedQuotas["antigravity"] as? [String:Any] ?? [:]
        let compressedGroups = compressedGoogle["groups"] as? [[String:Any]] ?? []
        try check("extra compact retains group identity and values",compressedGroups.count == groups.count &&
            zip(compressedGroups,groups).allSatisfy { pair in
                pair.0["name"] == nil && same(pair.0["id"],pair.1["id"]) && same(pair.0["windows"],pair.1["windows"])
            })
        print("MAC_ANTIGRAVITY_WIRE_SELF_TEST_OK espBytes=\(googleBytes) maxGoogleBytes=\(maxGoogleBytes) stocks=20 existingProviders=11 googleGroups=3")
        let text = String(repeating:"中文🙂",count:40)
        let projected = MacESPStatus.project(["music":["title":text,"artist":"歌手","album":"专辑"],"codex":["tokensToday":0]])
        try check("scalar boundary",(projected["music"] as? [String:Any])?["title"] as? String == String(String.UnicodeScalarView(text.unicodeScalars.prefix(48))))
        try check("music metadata removed",(projected["music"] as? [String:Any])?["album"] == nil)
        let suite = "AI-bot.esp-restore-test." + UUID().uuidString
        let defaults = UserDefaults(suiteName:suite)!; defer { defaults.removePersistentDomain(forName:suite) }
        defaults.set("stocks",forKey:"display_mode"); defaults.set(false,forKey:"display_cycle_enabled")
        defaults.set(policy.pages,forKey:"display_cycle_pages"); defaults.set(30,forKey:"display_cycle_interval_seconds"); defaults.set(79,forKey:"fixture_tab5_brightness")
        MacDisplayPolicy.restoreCycleDefault(defaults:defaults)
        try check("restore auto cycle",defaults.string(forKey:"display_mode") == "auto" && defaults.bool(forKey:"display_cycle_enabled"))
        try check("restore preserves order interval and other settings",defaults.stringArray(forKey:"display_cycle_pages") == policy.pages && defaults.integer(forKey:"display_cycle_interval_seconds") == 30 && defaults.integer(forKey:"fixture_tab5_brightness") == 79)
        let completion = ToolState(state:"idle",ageSeconds:0,completionActive:true,completionSequence:7,completionAt:100)
        for age: Int64 in [0,11,12,60] {
            let display = MacDisplayPolicy.displayCodexState(completion,epoch:100+age)
            try check("completion interruption age \(age)",display.completionActive == (age < 12) && display.completionSequence == 7 && completion.completionActive)
        }
        var waiting = completion; waiting.needsInput = true
        try check("display expiry does not dismiss permission request",MacDisplayPolicy.displayCodexState(waiting,epoch:160).needsInput)
        return count
    }
}
