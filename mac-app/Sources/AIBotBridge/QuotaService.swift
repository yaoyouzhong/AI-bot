import Foundation
import CryptoKit
import CoreFoundation

actor MacQuotaService {
    private let store: MacDataStore
    private let session: URLSession
    private let antigravity: MacAntigravityQuota
    private let collection: MacQuotaCollectionPolicy?

    init(store: MacDataStore, collection: MacQuotaCollectionPolicy? = nil) {
        self.store = store; self.collection = collection
        self.antigravity = MacAntigravityQuota(store:store,defaults:store.quotaDefaults,collection:collection)
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 15
        configuration.timeoutIntervalForResource = 20
        session = URLSession(configuration: configuration)
    }

    func refresh() async {
        store.beginQuotaRefresh()
        defer { store.endQuotaRefresh() }
        async let google: Void = antigravity.refresh()
        async let claude = fetchClaude()
        async let codex = fetchCodex()
        let values = await (claude, codex)
        store.mergeQuotas(claude: collection?.selected("claude") == false ? nil:values.0?.quota,
                          codex: collection?.selected("codex") == false ? nil:values.1, claudeSession:values.0?.session,
                          claudeAccount:values.0?.account)
        await google
    }

    func refreshAntigravity() async { await antigravity.refresh(force:true) }

    static func parseClaude(_ data: Data, credentialPlan: String? = nil,
                            now: Date = Date()) throws -> ProviderQuotaSnapshot {
        let root = try object(data)
        let primary = dictionary(root["five_hour"])
        let weekly = dictionary(root["seven_day"])
        return ProviderQuotaSnapshot(
            provider: "claude",
            plan: text(root["plan_type"]) ?? text(root["subscription_type"]) ?? credentialPlan,
            primaryPercent: number(primary?["utilization"]),
            primaryResetsAt: date(primary?["resets_at"]),
            weeklyPercent: number(weekly?["utilization"]),
            weeklyResetsAt: date(weekly?["resets_at"]),
            resetCreditsAvailable: nil,
            resetCreditExpiresAt: [],
            updatedAt: now,
            stale: false, primaryWindowSeconds: primary == nil ? nil : 18_000,
            weeklyWindowSeconds: weekly == nil ? nil : 604_800)
    }

    static func parseCodex(_ usage: Data, credits: Data? = nil, credentialPlan: String? = nil,
                           now: Date = Date()) throws -> ProviderQuotaSnapshot {
        let root = try object(usage)
        guard let rateLimit = dictionary(root["rate_limit"]) else { throw QuotaError.invalidResponse }
        var primaryPercent: Double?
        var primaryReset: Date?
        var weeklyPercent: Double?
        var weeklyReset: Date?
        var primaryWindow: Int64?, weeklyWindow: Int64?
        for key in ["primary_window", "secondary_window"] {
            guard let window = dictionary(rateLimit[key]) else { continue }
            if (number(window["limit_window_seconds"]) ?? 0) >= 172_800 {
                weeklyPercent = number(window["used_percent"])
                weeklyReset = unixDate(window["reset_at"])
                weeklyWindow = windowSeconds(window["limit_window_seconds"])
            } else {
                primaryPercent = number(window["used_percent"])
                primaryReset = unixDate(window["reset_at"])
                primaryWindow = windowSeconds(window["limit_window_seconds"])
            }
        }

        var available = integer(dictionary(root["rate_limit_reset_credits"])?["available_count"])
        var expirations: [Int64] = []
        if let credits, let creditRoot = try? object(credits) {
            available = integer(creditRoot["available_count"]) ?? available
            for row in creditRoot["credits"] as? [[String: Any]] ?? []
                where text(row["status"])?.lowercased() == "available" {
                if let expiration = date(row["expires_at"]) {
                    expirations.append(Int64(expiration.timeIntervalSince1970))
                }
            }
            expirations.sort()
        }
        return ProviderQuotaSnapshot(
            provider: "codex",
            plan: text(root["plan_type"]) ?? credentialPlan,
            primaryPercent: primaryPercent,
            primaryResetsAt: primaryReset,
            weeklyPercent: weeklyPercent,
            weeklyResetsAt: weeklyReset,
            resetCreditsAvailable: available,
            resetCreditExpiresAt: expirations,
            updatedAt: now,
            stale: false, primaryWindowSeconds: primaryWindow, weeklyWindowSeconds: weeklyWindow)
    }

    private func fetchClaude() async -> (quota:ProviderQuotaSnapshot,session:Int,account:String?)? {
        guard collection?.mayCheckAuthorization("claude") != false else { return nil }
        let local = Self.readClaudeCredential()
        collection?.observeLocalAuthorization("claude",local != nil)
        guard let credential = local, collection?.selected("claude") != false else { return nil }
        var request = URLRequest(url: URL(string: "https://api.anthropic.com/api/oauth/usage")!)
        request.setValue("Bearer \(credential.token)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
        request.setValue("claude-code/2.1.0", forHTTPHeaderField: "User-Agent")
        do {
            let (data, response) = try await session.data(for: request)
            guard collection?.selected("claude") != false else { return nil }
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { collection?.observeReadAvailability("claude",available:false);return nil }
            let value=try Self.parseClaude(data,credentialPlan:credential.plan)
            // Session changes break a trend. Only a stable account ID (or the
            // plan fallback) can distinguish warning cycles across launches.
            collection?.observeReadAvailability("claude",available:true)
            return (value,credential.token.hashValue,credential.account)
        } catch {
            if collection?.selected("claude") != false { collection?.observeReadAvailability("claude",available:false) }
            return nil
        }
    }

    private func fetchCodex() async -> ProviderQuotaSnapshot? {
        guard collection?.mayCheckAuthorization("codex") != false else { return nil }
        let local = Self.readCodexCredential()
        collection?.observeLocalAuthorization("codex",local != nil)
        guard let credential = local, collection?.selected("codex") != false else { return nil }
        let value = await collectCodex(credentialPlan: credential.plan, accountID: credential.accountID) { address in
            guard self.collection?.selected("codex") != false else { throw CancellationError() }
            let result = try await self.sendCodex(address,credential:credential)
            guard self.collection?.selected("codex") != false else { throw CancellationError() }
            return result
        }
        guard collection?.selected("codex") != false else { return nil }
        collection?.observeReadAvailability("codex",available:value != nil)
        return value
    }

    // Keep valid usage even when the independent optional reset-credit request fails.
    func collectCodex(credentialPlan: String?, accountID: String?,
                      pollStartedAt: Date = Date(), sampledAt: () -> Date = { Date() },
                      retryWait: () async throws -> Void = { try await Task.sleep(nanoseconds: 2_000_000_000) },
                      send: (String) async throws -> Data?) async -> ProviderQuotaSnapshot? {
        do {
            let address = "https://chatgpt.com/backend-api/wham/usage"
            var calendar = Calendar(identifier: .gregorian)
            calendar.timeZone = TimeZone(identifier: "Asia/Shanghai")!
            let clock = calendar.dateComponents([.hour, .minute], from: pollStartedAt)
            let nearMidnight = (clock.hour == 23 && (clock.minute ?? 0) >= 58) ||
                (clock.hour == 0 && (clock.minute ?? 60) < 2)
            let response: Data?
            do { response = try await send(address) }
            catch let error as URLError where nearMidnight && !Task.isCancelled &&
                [.timedOut, .cannotFindHost, .cannotConnectToHost, .networkConnectionLost,
                 .dnsLookupFailed, .notConnectedToInternet].contains(error.code) {
                try await retryWait()
                try Task.checkCancellation()
                response = try await send(address)
            }
            guard let usage = response else { return nil }
            try Task.checkCancellation()
            let parsed = try Self.parseCodex(usage, credentialPlan: credentialPlan, now: sampledAt())
            let fingerprint = accountID.flatMap { $0.isEmpty ? nil : SHA256.hash(data: Data($0.utf8)).map { String(format: "%02x", $0) }.joined() }
            store.recordCodexQuota(parsed, account: fingerprint)
            let credits = try? await send("https://chatgpt.com/backend-api/wham/rate-limit-reset-credits")
            return try Self.parseCodex(usage, credits: credits, credentialPlan: credentialPlan, now: parsed.updatedAt)
        } catch {
            return nil
        }
    }

    private func sendCodex(_ address: String, credential: CodexCredential) async throws -> Data? {
        var request = URLRequest(url: URL(string: address)!)
        request.setValue("Bearer \(credential.token)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("AI-bot/0.1", forHTTPHeaderField: "User-Agent")
        if let accountID = credential.accountID {
            request.setValue(accountID, forHTTPHeaderField: "ChatGPT-Account-Id")
        }
        let (data, response) = try await session.data(for: request)
        return (response as? HTTPURLResponse)?.statusCode == 200 ? data : nil
    }

    private static func readClaudeCredential() -> (token: String, plan: String?, account:String?)? {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".claude/.credentials.json")
        guard let data = try? Data(contentsOf: path),
              let root = try? object(data),
              let oauth = dictionary(root["claudeAiOauth"]),
              let token = text(oauth["accessToken"]),
              !token.isEmpty else { return nil }
        let account = text(oauth["accountUuid"]) ?? text(oauth["account_id"]) ?? text(oauth["accountId"])
        return (token, text(oauth["subscriptionType"]) ?? text(oauth["subscription_type"]),
                MacQuotaReading.fingerprint(account))
    }

    private static func readCodexCredential() -> CodexCredential? {
        let path = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex/auth.json")
        guard let data = try? Data(contentsOf: path),
              let root = try? object(data),
              let tokens = dictionary(root["tokens"]),
              let token = text(tokens["access_token"]),
              !token.isEmpty,
              !jwtExpired(token) else { return nil }
        var accountID = text(tokens["account_id"])
        var plan: String?
        if let idToken = text(tokens["id_token"]),
           let claims = jwtClaims(idToken),
           let auth = dictionary(claims["https://api.openai.com/auth"]) {
            accountID = accountID ?? text(auth["chatgpt_account_id"])
            plan = text(auth["chatgpt_plan_type"])
        }
        return CodexCredential(token: token, accountID: accountID, plan: plan)
    }

    private static func jwtExpired(_ token: String) -> Bool {
        guard let claims = jwtClaims(token), let expiration = number(claims["exp"]) else { return false }
        return expiration <= Date().timeIntervalSince1970 + 60
    }

    private static func jwtClaims(_ token: String) -> [String: Any]? {
        let parts = token.split(separator: ".")
        guard parts.count >= 2 else { return nil }
        var payload = String(parts[1]).replacingOccurrences(of: "-", with: "+")
            .replacingOccurrences(of: "_", with: "/")
        payload += String(repeating: "=", count: (4 - payload.count % 4) % 4)
        guard let data = Data(base64Encoded: payload) else { return nil }
        return try? object(data)
    }

    private static func object(_ data: Data) throws -> [String: Any] {
        guard let value = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw QuotaError.invalidResponse
        }
        return value
    }

    private static func dictionary(_ value: Any?) -> [String: Any]? { value as? [String: Any] }
    private static func text(_ value: Any?) -> String? { value as? String }

    private static func number(_ value: Any?) -> Double? {
        let result: Double?
        if let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() { result = number.doubleValue }
        else if let text = value as? String { result = Double(text) }
        else { result = nil }
        return result.flatMap { $0.isFinite ? $0 : nil }
    }

    private static func integer(_ value: Any?) -> Int? {
        guard let number = number(value) else { return nil }
        return Int(exactly: number)
    }

    private static func windowSeconds(_ value: Any?) -> Int64? {
        guard let number = number(value), number > 0, number <= 2_147_483_647 else { return nil }
        return Int64(exactly: number)
    }

    private static func date(_ value: Any?) -> Date? {
        guard let text = text(value) else { return nil }
        let formatter = ISO8601DateFormatter()
        if let parsed = formatter.date(from: text) { return parsed }
        formatter.formatOptions.insert(.withFractionalSeconds)
        return formatter.date(from: text)
    }

    private static func unixDate(_ value: Any?) -> Date? {
        guard let seconds = number(value) else { return nil }
        return Date(timeIntervalSince1970: seconds)
    }

    private struct CodexCredential {
        let token: String
        let accountID: String?
        let plan: String?
    }

    private enum QuotaError: Error { case invalidResponse }
}
