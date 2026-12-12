import CoreFoundation
import Foundation
import Security

enum MacDomesticQuotaParser {
    enum Failure: Error { case invalid }
    static let zhipuLegacyPath = "/api/biz/account/query-customer-account-report"
    static let zhipuOverviewPath = "/api/biz/account/finance-overview"
    static let zhipuPaths = [zhipuLegacyPath, zhipuOverviewPath]
    static func object(_ data: Data) throws -> [String: Any] {
        guard data.count <= 65_536,
              let root = try JSONSerialization.jsonObject(with: data) as? [String: Any] else { throw Failure.invalid }
        return root
    }
    static func number(_ value: Any?) -> Double? {
        if let number = value as? NSNumber {
            guard CFGetTypeID(number) != CFBooleanGetTypeID(), number.doubleValue.isFinite else { return nil }
            return number.doubleValue
        }
        if let text = value as? String, let value = Double(text), value.isFinite { return value }
        return nil
    }
    static func deepSeek(_ data: Data, now: Date = Date()) throws -> DomesticProviderQuotaSnapshot {
        let root = try object(data)
        guard let rows = root["balance_infos"] as? [[String: Any]] else { throw Failure.invalid }
        var values: [String: Double] = [:]
        for row in rows {
            guard let currency = row["currency"] as? String, ["CNY","USD"].contains(currency) else { continue }
            guard values[currency] == nil, let amount = number(row["total_balance"]) else { throw Failure.invalid }
            values[currency] = amount
        }
        let currency = values["CNY"] != nil ? "CNY" : "USD"
        guard let amount = values[currency] else { throw Failure.invalid }
        return value("deepseek", balance: amount, used: nil, currency: currency, now: now)
    }
    static func zhipu(_ data: Data, now: Date = Date(), financeOverview: Bool = false) throws -> DomesticProviderQuotaSnapshot {
        let root = try object(data)
        guard number(root["code"]) == 200, let body = root["data"] as? [String: Any],
              let balance = money(body[financeOverview ? "availableTotalBalance" : "availableBalance"], halfUp: financeOverview) else { throw Failure.invalid }
        // The overview does not report cumulative spending. A successful sample
        // must clear an older USED value instead of borrowing another schema.
        let parsedUsed = financeOverview || (number(body["totalSpendAmount"]) ?? -1) < 0 ? nil : money(body["totalSpendAmount"], halfUp: false)
        let used = parsedUsed.flatMap { $0 >= 0 ? $0 : nil }
        return value("zhipu", balance: balance, used: used, currency: "CNY", now: now)
    }
    static func zhipuPair(_ data: Data, now: Date = Date()) throws -> DomesticProviderQuotaSnapshot {
        let root = try object(data)
        var overview = try zhipu(data, now: now, financeOverview: true)
        if let legacy = root["legacy"] as? [String: Any],
           JSONSerialization.isValidJSONObject(legacy),
           let bytes = try? JSONSerialization.data(withJSONObject: legacy),
           let report = try? zhipu(bytes, now: now),
           let a = overview.balance, let b = report.balance,
           abs(a - b) <= 0.010000001 {
            overview.usedCost = report.usedCost
        }
        return overview
    }
    private static func money(_ raw: Any?, halfUp: Bool) -> Double? {
        guard let n = number(raw), abs(n) < 1e15,
              let text = raw as? String ?? (raw as? NSNumber)?.stringValue,
              var amount = Decimal(string: text, locale: Locale(identifier: "en_US_POSIX")), !amount.isNaN else { return nil }
        var rounded = Decimal()
        NSDecimalRound(&rounded, &amount, 2, halfUp ? .plain : amount < 0 ? .up : .down)
        // Convert through the decimal spelling: doubleValue can introduce a
        // one-ULP error (for example2.99) into the persisted display amount.
        return Double(NSDecimalNumber(decimal: rounded).stringValue)
    }
    private static func value(_ provider: String, balance: Double, used: Double?, currency: String, now: Date) -> DomesticProviderQuotaSnapshot {
        DomesticProviderQuotaSnapshot(provider: provider, plan: "API PAYG", primaryPercent: nil,
            primaryResetsAt: nil, weeklyPercent: nil, weeklyResetsAt: nil, balance: balance,
            usedCost: used, currency: currency, updatedAt: now, stale: false)
    }
}

// Never send API credentials to a redirected origin.
private final class MacQuotaNoRedirect: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) { completionHandler(nil) }
}

actor MacDomesticQuotaService {
    private let store: MacDataStore
    private let session: URLSession
    private var key: String?
    private var loadedKey = false
    private var refreshing = false
    private var revision = 0
    private var note = "DeepSeek：尚未授权"
    private static let account = "deepseek-api-key-v1"
    private var credentials: [String: MacDomesticCredential] = [:], sourceNotes: [String:String] = [:], revisions: [String:Int] = [:]
    private var sourceNoteModes: [String:String] = [:]
    private var refreshingSources = false
    private var attemptedCredentials = Set<String>()
    private let defaults: UserDefaults
    private let collection: MacQuotaCollectionPolicy?
    private let readMiMoCredential: (String) throws -> Data?
    private let saveMiMoCredential: (String, Data) throws -> Void
    private let mimoTransport: ((URLRequest) async throws -> (Data, URLResponse))?
    private let clock: () -> Date
    private var mimoInFlight = Set<Int>()
    private var mimoBackoff: (generation: Int, until: Date)?
    private var mimoNote: (generation: Int, text: String)?
    static let mimoAccount = "domestic-provider-v1-xiaomi-api"

    init(store: MacDataStore, defaults: UserDefaults = .standard, collection: MacQuotaCollectionPolicy? = nil,
         readMiMoCredential: @escaping (String) throws -> Data? = MacKeychainAccess.read,
         saveMiMoCredential: @escaping (String, Data) throws -> Void = { try MacKeychainAccess.save($0,$1) },
         mimoTransport: ((URLRequest) async throws -> (Data, URLResponse))? = nil,
         clock: @escaping () -> Date = Date.init) {
        self.store = store; self.defaults = defaults; self.collection = collection
        self.readMiMoCredential = readMiMoCredential; self.saveMiMoCredential = saveMiMoCredential
        self.mimoTransport = mimoTransport; self.clock = clock
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 15; configuration.timeoutIntervalForResource = 20
        session = URLSession(configuration: configuration, delegate: MacQuotaNoRedirect(), delegateQueue: nil)
    }
    func diagnostic() -> String {
        let legacy = defaults.string(forKey:"domestic_source_deepseek") == nil ? [note]:[]
        let notes = MacDeviceRegistry.providers.compactMap { sourceNotes[$0.0] }
        return (legacy + notes + [diagnostic(provider:"xiaomi")]).filter { !$0.isEmpty }.joined(separator:"\n")
    }
    func diagnostic(provider: String) -> String {
        if provider == "xiaomi" {
            guard store.selectedDomesticMode(provider) == "api",
                  let mimoNote, mimoNote.generation == store.domesticGeneration(provider) else { return "" }
            return mimoNote.text
        }
        if provider != "deepseek", sourceNoteModes[provider] != store.selectedDomesticMode(provider) { return "" }
        return sourceNotes[provider] ?? (provider == "deepseek" ? note : "")
    }
    private var legacyDeepSeek: Bool { defaults.string(forKey:"domestic_fingerprint_deepseek") == nil && defaults.bool(forKey:"deepseek_quota_enabled") }
    func useSeparateDeepSeek() -> Bool {
        guard legacyDeepSeek || defaults.string(forKey:"domestic_fingerprint_deepseek") != nil else { return false }
        if defaults.string(forKey:"domestic_source_deepseek") != "separate" {
            revision += 1; revisions["deepseek",default:0] += 1
            store.clearDomestic("deepseek")
            defaults.set("separate",forKey:"domestic_source_deepseek")
        }
        return true
    }
    func saveCredential(_ credential: MacDomesticCredential, provider: String, expectedGeneration: Int? = nil) throws {
        try credential.validate(provider:provider)
        if provider == "xiaomi" {
            guard credential.mode == "api", store.selectedDomesticMode(provider) == "api",
                  expectedGeneration == nil || expectedGeneration == store.domesticGeneration(provider) else { throw MacDomesticQuotaParser.Failure.invalid }
            let encoder = JSONEncoder(); encoder.outputFormatting = [.sortedKeys]
            let bytes = try encoder.encode(MacDomesticCredential(mode:"api",key:credential.key))
            try saveMiMoCredential(Self.mimoAccount,bytes)
            let scope = MacTab5Protocol.sha256(bytes)
            if defaults.string(forKey:"domestic_fingerprint_xiaomi-api") != scope {
                store.clearDomesticContent(provider,mode:"api")
            }
            defaults.set(scope,forKey:"domestic_fingerprint_xiaomi-api")
            credentials["xiaomi-api"] = MacDomesticCredential(mode:"api",key:credential.key)
            mimoBackoff = nil; mimoNote = nil
            collection?.observeReadAvailability(provider,available:true)
            return
        }
        let encoder = JSONEncoder(); encoder.outputFormatting = [.sortedKeys]; let bytes = try encoder.encode(credential)
        let scoped = provider != "deepseek"
        if scoped, let expectedGeneration, store.domesticGeneration(provider) != expectedGeneration { throw MacDomesticQuotaParser.Failure.invalid }
        let credentialID = scoped ? provider+"-"+credential.mode:provider
        try MacKeychainAccess.save("domestic-provider-v1-" + credentialID, bytes)
        let fingerprint = MacTab5Protocol.sha256(bytes), key = "domestic_fingerprint_" + credentialID
        if (defaults.string(forKey:key) ?? (scoped ? defaults.string(forKey:"domestic_fingerprint_"+provider):nil)) != fingerprint {
            if scoped { store.clearDomesticContent(provider,mode:credential.mode) } else { store.clearDomestic(provider) }
        }
        defaults.set(fingerprint,forKey:key)
        if scoped {
            if expectedGeneration == nil { store.selectDomesticContent(provider,mode:credential.mode) }
        }
        else { defaults.set(credential.mode,forKey:"domestic_source_" + provider) }
        credentials[credentialID] = credential; revisions[provider,default:0] += 1
        collection?.observeReadAvailability(provider,available:true)
        if provider == "deepseek" { revision += 1 }
    }
    func useConsole(_ provider: String) {
        if provider != "deepseek" { store.selectDomesticContent(provider,mode:"console"); return }
        guard MacDomesticSources.modes(provider).contains(where:{$0.0 == "console"}) else { return }
        guard defaults.string(forKey:"domestic_source_"+provider) != "console" else { return }
        revisions[provider,default:0] += 1; defaults.set("console",forKey:"domestic_source_"+provider)
        if provider == "deepseek" { revision += 1; store.clearDomestic("deepseek") }
        store.markDomesticStale(provider)
    }
    // Independent of other providers: changing source or Key can start a new
    // generation even while the previous request is awaiting its response.
    func refreshMiMo() async {
        let provider = "xiaomi"
        guard collection?.selected(provider) != false else { store.markDomesticQuotaPaused(provider); return }
        guard store.selectedDomesticMode(provider) == "api" else { return }
        var generation = store.domesticGeneration(provider)
        let credential: MacDomesticCredential
        do {
            if let saved = credentials["xiaomi-api"] { credential = saved }
            else {
                guard let bytes = try readMiMoCredential(Self.mimoAccount) else {
                    if store.domesticContentSnapshot(provider,mode:"api",now:clock()) != nil {
                        store.clearDomesticContent(provider,mode:"api")
                        generation = store.domesticGeneration(provider)
                    }
                    collection?.observeReadAvailability(provider,available:false)
                    mimoNote = (generation,"请配置个人 Token Plan 的 tp- Key。"); return
                }
                credential = try JSONDecoder().decode(MacDomesticCredential.self,from:bytes)
                guard credential.mode == "api" else { throw MacDomesticQuotaParser.Failure.invalid }
                try credential.validate(provider:provider)
                let encoder = JSONEncoder(); encoder.outputFormatting = [.sortedKeys]
                let scope = MacTab5Protocol.sha256(try encoder.encode(MacDomesticCredential(mode:"api",key:credential.key)))
                if defaults.string(forKey:"domestic_fingerprint_xiaomi-api") != scope {
                    store.clearDomesticContent(provider,mode:"api")
                    defaults.set(scope,forKey:"domestic_fingerprint_xiaomi-api")
                    generation = store.domesticGeneration(provider)
                }
                credentials["xiaomi-api"] = credential
            }
            try credential.validate(provider:provider)
        } catch {
            collection?.observeReadAvailability(provider,available:false)
            mimoNote = (generation,"无法读取个人套餐 Key，请重新保存有效凭据。"); return
        }
        func current() -> Bool { collection?.selected(provider) != false && store.selectedDomesticMode(provider) == "api" && store.domesticGeneration(provider) == generation }
        guard current() else { return }
        if let backoff = mimoBackoff, backoff.generation == generation, clock() < backoff.until { return }
        guard mimoInFlight.insert(generation).inserted else { return }
        defer { mimoInFlight.remove(generation) }
        mimoNote = (generation,"正在查询 MiMo 官方额度…")
        do {
            let request = try MacDomesticSources.request(provider,credential)
            let data: Data, response: URLResponse
            if let mimoTransport { (data,response) = try await mimoTransport(request) }
            else {
                let (stream,reply) = try await session.bytes(for:request)
                response = reply
                var bytes = Data()
                for try await byte in stream {
                    guard bytes.count < 1048576 else { throw MacDomesticQuotaParser.Failure.invalid }
                    bytes.append(byte)
                }
                data = bytes
            }
            guard current() else { return }
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            guard code == 200 else {
                store.markDomesticContentStale(provider,mode:"api",generation:generation)
                collection?.observeReadAvailability(provider,available:false)
                if code == 429 {
                    mimoBackoff = (generation,clock().addingTimeInterval(300))
                    mimoNote = (generation,"官方接口限流，5 分钟后自动重试；保留上次数据。")
                } else {
                    mimoNote = (generation,"官方额度查询失败（HTTP \(code)），保留上次数据。")
                }
                return
            }
            let value = try MacDomesticSources.parse(provider,mode:"api",bytes:data,now:clock())
            guard store.updateDomesticContent(value,provider:provider,mode:"api",generation:generation) else { return }
            collection?.observeReadAvailability(provider,available:true)
            mimoBackoff = nil; mimoNote = (generation,"MiMo 官方额度已更新。")
        } catch {
            guard current() else { return }
            store.markDomesticContentStale(provider,mode:"api",generation:generation)
            collection?.observeReadAvailability(provider,available:false)
            mimoNote = (generation,"网络或数据异常，保留上次数据。")
        }
    }
    func refresh() async {
        await refreshMiMo()
        guard !refreshingSources else { return }; refreshingSources = true; defer { refreshingSources = false }
        let deepSeekMode = defaults.string(forKey:"domestic_source_deepseek")
        let useLegacy = deepSeekMode == nil || (deepSeekMode == "separate" && legacyDeepSeek)
        if useLegacy { await refreshDeepSeek() }
        for (provider,name) in MacDeviceRegistry.providers where provider != "xiaomi" {
            guard collection?.selected(provider) != false else { store.markDomesticQuotaPaused(provider); continue }
            guard let mode = defaults.string(forKey:"domestic_source_" + provider), !MacDomesticSources.isWeb(mode) else { continue }
            let scoped = provider != "deepseek"
            let credentialID = scoped ? provider+"-"+mode:provider
            sourceNoteModes[provider] = mode
            let contentGeneration = store.domesticGeneration(provider)
            if provider == "deepseek" && useLegacy { continue }
            let generation = revisions[provider,default:0]
            do {
                let credential: MacDomesticCredential
                if let cached = credentials[credentialID] { credential = cached }
                else {
                    guard attemptedCredentials.insert(credentialID).inserted,
                          let bytes = try MacKeychainAccess.read("domestic-provider-v1-" + credentialID) ?? MacKeychainAccess.read("domestic-provider-v1-" + provider) else { throw MacDomesticQuotaParser.Failure.invalid }
                    credential = try JSONDecoder().decode(MacDomesticCredential.self,from:bytes)
                    guard credential.mode == mode || !scoped else { throw MacDomesticQuotaParser.Failure.invalid }
                    credentials[credentialID] = credential
                }
                guard collection?.selected(provider) != false else { store.markDomesticQuotaPaused(provider); continue }
                let request = try MacDomesticSources.request(provider,credential)
                sourceNotes[provider] = "\(name)：正在读取…"
                let (stream,response) = try await session.bytes(for:request)
                guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw MacDomesticQuotaParser.Failure.invalid }
                var data = Data(); for try await byte in stream { guard data.count < 1048576 else { throw MacDomesticQuotaParser.Failure.invalid }; data.append(byte) }
                guard collection?.selected(provider) != false, revisions[provider,default:0] == generation else { continue }
                let value = try MacDomesticSources.parse(provider,mode:credential.mode,bytes:data,package:credential.package)
                if scoped {
                    guard store.updateDomesticContent(value,provider:provider,mode:mode,generation:contentGeneration) else { continue }
                } else { store.updateDomestic(value,deepSeekAPI:true) }
                collection?.observeReadAvailability(provider,available:true)
                sourceNotes[provider] = "\(name)：官方账户数据已更新"
            } catch {
                guard collection?.selected(provider) != false, revisions[provider,default:0] == generation else { continue }
                if scoped {
                    guard store.domesticGeneration(provider) == contentGeneration else { continue }
                    store.markDomesticContentStale(provider,mode:mode,generation:contentGeneration)
                } else { store.markDomesticStale(provider) }
                collection?.observeReadAvailability(provider,available:false)
                sourceNotes[provider] = "\(name)：读取未成功，保留最近成功结果；请检查授权或网络"
            }
        }
    }
    func saveKey(_ value: String) throws {
        let value = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (8...512).contains(value.utf8.count), value.utf8.allSatisfy({ (33...126).contains($0) }) else {
            throw MacDomesticQuotaParser.Failure.invalid
        }
        try MacKeychainAccess.save(Self.account, Data(value.utf8))
        let fingerprint = MacTab5Protocol.sha256(Data(value.utf8))
        if defaults.string(forKey: "deepseek_quota_key_hash") != fingerprint {
            store.clearDeepSeekForNewAccount()
            defaults.set(fingerprint, forKey: "deepseek_quota_key_hash")
        }
        key = value; loadedKey = true; revision += 1
        defaults.set(true, forKey: "deepseek_quota_enabled")
        collection?.observeReadAvailability("deepseek",available:true)
    }
    private func refreshDeepSeek() async {
        guard collection?.selected("deepseek") != false else { store.markDomesticQuotaPaused("deepseek"); return }
        guard defaults.bool(forKey: "deepseek_quota_enabled"), !refreshing else { return }
        refreshing = true
        let requestedRevision = revision
        defer {
            refreshing = false
            if revision != requestedRevision { Task { await self.refresh() } }
        }
        if !loadedKey {
            loadedKey = true
            if let data = try? MacKeychainAccess.read(Self.account) { key = String(data: data, encoding: .utf8) }
        }
        guard collection?.selected("deepseek") != false else { return }
        guard let key else { collection?.observeReadAvailability("deepseek",available:false); note = "DeepSeek：无法读取授权，请重新保存 API Key"; return }
        note = "DeepSeek：正在查询…"
        do {
            var request = URLRequest(url: URL(string: "https://api.deepseek.com/user/balance")!)
            request.setValue("Bearer " + key, forHTTPHeaderField: "Authorization")
            let (data, response) = try await session.data(for: request)
            guard collection?.selected("deepseek") != false, revision == requestedRevision else { return }
            guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
                store.markDomesticStale("deepseek")
                collection?.observeReadAvailability("deepseek",available:false)
                note = "DeepSeek：查询未成功（HTTP \((response as? HTTPURLResponse)?.statusCode ?? 0)），保留已有数据"
                return
            }
            store.updateDomestic(try MacDomesticQuotaParser.deepSeek(data),deepSeekAPI:true)
            collection?.observeReadAvailability("deepseek",available:true)
            note = "DeepSeek：余额已更新"
        } catch {
            guard collection?.selected("deepseek") != false, revision == requestedRevision else { return }
            store.markDomesticStale("deepseek")
            collection?.observeReadAvailability("deepseek",available:false)
            note = "DeepSeek：网络或数据异常，保留已有数据"
        }
    }
}
