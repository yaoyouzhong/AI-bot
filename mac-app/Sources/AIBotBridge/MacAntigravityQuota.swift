import Foundation
import CoreFoundation
import Darwin

struct AntigravityQuotaWindow: Codable, Equatable {
    let durationSeconds: Int
    let remainingPercent: Double?
    let remainingCount: Double?
    let resetAt: Date?
    let disabled: Bool?
}
struct AntigravityQuotaGroup: Codable, Equatable {
    let id: String
    let name: String
    let windows: [AntigravityQuotaWindow]
}
struct AntigravityQuotaSnapshot: Codable, Equatable {
    let source: String
    let status: String
    let updatedAt: Date?
    let stale: Bool
    let groups: [AntigravityQuotaGroup]
    var usageIdentity: String? = nil
    private enum CodingKeys: String, CodingKey { case source, status, updatedAt, stale, groups }
}

// Only the documented local CLI read-only command, with bounded execution and a
// version gate. Never read Google credential files, Keychain or private APIs.
actor MacAntigravityQuota {
    static let displayKey = "antigravity_display_v1"
    static func display(_ sample: AntigravityQuotaSnapshot, now: Date) -> AntigravityQuotaSnapshot? {
        guard sample.source == "agy_usage", sample.status == "ok", let date = sample.updatedAt,
              (0...604800).contains(now.timeIntervalSince(date)), (1...3).contains(sample.groups.count) else { return nil }
        let names = ["gemini":"Gemini Models", "claude_gpt":"Claude and GPT Models", "gemini_argon":"Gemini Argon"]
        var seen = Set<String>(), groups = [AntigravityQuotaGroup]()
        var usable = false
        for group in sample.groups {
            guard let name = names[group.id], seen.insert(group.id).inserted, (1...2).contains(group.windows.count) else { return nil }
            var durations = Set<Int>()
            for w in group.windows {
                guard [18000,604800].contains(w.durationSeconds), durations.insert(w.durationSeconds).inserted,
                      group.id != "gemini_argon" || w.durationSeconds == 604800 else { return nil }
                if let n = w.remainingPercent {
                    guard (0...100).contains(n), w.remainingCount == nil else { return nil }
                }
                if let n = w.remainingCount, !(0...1e15).contains(n) { return nil }
                if w.disabled != true && (w.remainingPercent != nil || w.remainingCount != nil) { usable = true }
            }
            groups.append(.init(id:group.id, name:name, windows:group.windows))
        }
        return usable ? .init(source:"agy_usage", status:"ok", updatedAt:date, stale:true, groups:groups) : nil
    }

    static let setting = "antigravity_quota_enabled"
    private var nextPoll = Date.distantPast
    private var inFlight = false
    private var enabledGeneration = 0
    private let store: MacDataStore
    private let collection: MacQuotaCollectionPolicy
    init(store: MacDataStore, defaults: UserDefaults = .standard, collection: MacQuotaCollectionPolicy? = nil) {
        self.store = store
        self.collection = collection ?? MacQuotaCollectionPolicy(defaults:defaults,devices:{[]})
    }

    func refresh(force: Bool = false) async {
        func enabled() -> Bool { collection.mayCheckAuthorization("antigravity") }
        guard enabled() else { enabledGeneration += 1; nextPoll = .distantPast; store.markAntigravityQuotaPaused(); return }
        guard !inFlight, force || Date() >= nextPoll else { return }
        let generation = enabledGeneration, policy = collection
        inFlight = true; defer { inFlight = false }
        let fresh = await Task.detached(priority:.utility) { () -> AntigravityQuotaSnapshot? in
            let exe = Self.executable()
            return Self.readAuthorized(policy:policy) { arguments in exe.flatMap { Self.run($0,arguments:arguments) } }
        }.value
        guard generation == enabledGeneration, enabled(), collection.selected("antigravity") else { store.markAntigravityQuotaPaused(); nextPoll=Date().addingTimeInterval(300); return }
        nextPoll = Date().addingTimeInterval(300)
        if let fresh { store.mergeAntigravityQuota(fresh) } else { store.markAntigravityQuotaPaused() }
    }
    static func missing(_ status: String) -> AntigravityQuotaSnapshot { .init(source: "agy_usage", status: status, updatedAt: nil, stale: true, groups: []) }
    static func merge(_ fresh: AntigravityQuotaSnapshot, previous: AntigravityQuotaSnapshot?) -> AntigravityQuotaSnapshot {
        guard fresh.status != "ok", let old = previous, old.updatedAt != nil else { return fresh }
        return .init(source: "agy_usage", status: fresh.status, updatedAt: old.updatedAt, stale: true, groups: old.groups)
    }
    private static func numeric(_ value: Any?, max: Double) -> Double? {
        guard let n = value as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() else { return nil }
        let d = n.doubleValue
        return d.isFinite && d >= 0 && d <= max ? d : nil
    }
    static func parse(_ data: Data, now: Date = Date(), allowZeroCount: Bool = false) -> AntigravityQuotaSnapshot {
        guard data.count <= 262_144, let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return missing("unsupported_format") }
        if let status = root["status"] as? String, status != "SUCCESS" { return missing("unavailable") }
        guard root["status"] as? String == "SUCCESS", let command = root["command"] as? [String: Any], command["name"] as? String == "usage", let payload = command["data"] as? [String: Any], let groups = payload["groups"] as? [[String: Any]], groups.count <= 32 else { return missing("unsupported_format") }
        let known: [String: (String, Int)] = ["gemini-5h": ("gemini",18000),"gemini-weekly": ("gemini",604800),"3p-5h": ("claude_gpt",18000),"3p-weekly": ("claude_gpt",604800),"gemini-argon-wtu-weekly": ("gemini_argon",604800)]
        var rows: [String:[Int:AntigravityQuotaWindow]] = [:]
        let iso = ISO8601DateFormatter(), fractional = ISO8601DateFormatter(); fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        for group in groups {
            guard let buckets = group["buckets"] as? [[String:Any]], buckets.count <= 32 else { return missing("unsupported_format") }
            for bucket in buckets {
                guard let id = bucket["id"] as? String, let (groupID, duration) = known[id] else { continue }
                guard bucket["window"] as? String == (duration == 18000 ? "5h" : "weekly"), rows[groupID]?[duration] == nil else { return missing("unsupported_format") }
                let fraction = numeric(bucket["remaining_fraction"], max:1)
                let reported = numeric(bucket["remaining_amount"], max:1e15), count = reported == 0 && !allowZeroCount ? nil : reported
                let disabled: Bool? = (bucket["disabled"] as? NSNumber).flatMap { CFGetTypeID($0) == CFBooleanGetTypeID() ? $0.boolValue : nil }
                let reset: Date? = (bucket["reset_time"] as? String).flatMap { iso.date(from:$0) ?? fractional.date(from:$0) }.flatMap { $0.timeIntervalSince1970 > 0 ? $0 : nil }
                rows[groupID, default: [:]][duration] = .init(durationSeconds: duration, remainingPercent: disabled == true ? nil : fraction.map {$0*100}, remainingCount: disabled == true || fraction != nil ? nil : count, resetAt: disabled == true ? nil : reset, disabled: disabled)
            }
        }
        guard !rows.isEmpty else { return missing("unsupported_format") }
        let normalized = [("gemini","Gemini Models"),("claude_gpt","Claude and GPT Models"),("gemini_argon","Gemini Argon")].compactMap { id,name -> AntigravityQuotaGroup? in
            guard let windows = rows[id] else { return nil }
            return .init(id:id,name:name,windows:windows.values.sorted {$0.durationSeconds < $1.durationSeconds})
        }
        return .init(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:normalized,
                     usageIdentity:MacQuotaReading.fingerprint(payload["account_id"] as? String))
    }
    static func supportedVersion(_ output: String) -> Bool {
        guard let version = readVersion(output) else { return false }; return !version.lexicographicallyPrecedes([1,5,22])
    }
    private static func readVersion(_ output: String) -> [Int]? {
        let value=output.trimmingCharacters(in:.whitespacesAndNewlines)
        guard let regex=try? NSRegularExpression(pattern:#"^(?:(?:agy|Antigravity CLI)\s+(?:version\s+)?)?v?(\d+)\.(\d+)\.(\d+)(?:\s*\([^\r\n]*\))?$"#,options:.caseInsensitive), let match=regex.firstMatch(in:value,range:NSRange(value.startIndex...,in:value)) else { return nil }
        let numbers = (1...3).compactMap { index in Range(match.range(at:index),in:value).flatMap { Int(value[$0]) } }
        return numbers.count == 3 ? numbers : nil
    }
    struct CliResult { let exitCode: Int32; let output: Data }
    static func read(invoke: ([String]) -> CliResult?) -> AntigravityQuotaSnapshot {
        guard let version=invoke(["--version"]) else { return missing("not_installed") }
        guard version.exitCode == 0 else { return missing("unavailable") }
        guard let text=String(data:version.output,encoding:.utf8),let installed=readVersion(text), !installed.lexicographicallyPrecedes([1,5,22]) else { return missing("unsupported_version") }
        guard let usage=invoke(["usage","--json"]),usage.exitCode == 0 else { return missing("unavailable") }
        return parse(usage.output,allowZeroCount:!installed.lexicographicallyPrecedes([1,5,28]))
    }
    /// Separate readiness from `usage`: the public CLI status command was
    /// introduced in 1.5.28. Only its exit code is considered (no identity).
    /// Older supported usage is retained only for an explicitly migrated opt-in.
    static func readAuthorized(policy:MacQuotaCollectionPolicy,invoke:([String])->CliResult?) -> AntigravityQuotaSnapshot? {
        let provider = "antigravity"
        guard policy.mayCheckAuthorization(provider) else { return nil }
        guard let version = invoke(["--version"]) else {
            policy.observeLocalAuthorization(provider,false)
            return policy.selected(provider) ? missing("not_installed"):nil
        }
        guard version.exitCode == 0 else {
            policy.observeLocalAuthorization(provider,nil)
            return policy.selected(provider) ? missing("unavailable"):nil
        }
        guard let text=String(data:version.output,encoding:.utf8),let installed=readVersion(text), !installed.lexicographicallyPrecedes([1,5,22]) else {
            policy.observeLocalAuthorization(provider,nil)
            return policy.selected(provider) ? missing("unsupported_version"):nil
        }
        let supportsStatus = !installed.lexicographicallyPrecedes([1,5,28])
        if supportsStatus {
            guard policy.mayCheckAuthorization(provider) else { return nil }
            let code=invoke(["login","--status"])?.exitCode
            policy.observeLocalAuthorization(provider,code==0 ? true:code==1 ? false:nil)
            guard code==0 else { return policy.selected(provider) ? missing("unavailable"):nil }
        } else {
            policy.observeLocalAuthorization(provider,nil)
            guard policy.permitsLegacyGoogleUsage() else { return policy.selected(provider) ? missing("unsupported_version"):nil }
        }
        guard policy.selected(provider) else { return nil }
        let usage=invoke(["usage","--json"])
        guard policy.selected(provider) else { return nil }
        guard let usage,usage.exitCode==0 else { policy.observeReadAvailability(provider,available:false);return missing("unavailable") }
        let value=parse(usage.output,allowZeroCount:supportsStatus)
        policy.observeReadAvailability(provider,available:value.status=="ok")
        return value
    }
    private static func executable() -> URL? {
        let home=FileManager.default.homeDirectoryForCurrentUser
        var paths=[home.appendingPathComponent(".local/bin/agy").path,"/opt/homebrew/bin/agy","/usr/local/bin/agy"]
        paths += (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator:":").filter {$0.hasPrefix("/")}.map {String($0)+"/agy"}
        return paths.first { FileManager.default.isExecutableFile(atPath:$0) }.map { URL(fileURLWithPath:$0) }
    }
    private static func run(_ executable: URL, arguments: [String]) -> CliResult? {
        let process=Process(), pipe=Pipe(), done=DispatchSemaphore(value:0)
        process.executableURL=executable; process.arguments=arguments; process.currentDirectoryURL=executable.deletingLastPathComponent()
        var env=ProcessInfo.processInfo.environment; env["AGY_CLI_DISABLE_AUTO_UPDATE"]="true"; process.environment=env
        process.standardInput=FileHandle.nullDevice; process.standardError=FileHandle.nullDevice
        let discardOutput = arguments == ["login","--status"]
        if discardOutput { process.standardOutput=FileHandle.nullDevice } else { process.standardOutput=pipe }
        process.terminationHandler={ _ in done.signal() }
        do { try process.run() } catch { return .init(exitCode:-1,output:Data()) }
        // The reader drains stdout even if the child exceeds the storage cap.
        // Never retain more than 256 KiB, log stdout, or leave a blocking worker.
        let output = discardOutput ? nil:BoundedOutput(pipe.fileHandleForReading)
        if let output { DispatchQueue.global(qos:.utility).async { output.drain() } }
        let deadline=DispatchTime.now() + .seconds(10)
        if done.wait(timeout:deadline) == .timedOut {
            if process.isRunning { process.terminate() }
            if done.wait(timeout:.now() + .seconds(1)) == .timedOut, process.isRunning { _ = Darwin.kill(process.processIdentifier,SIGKILL) }
            try? pipe.fileHandleForReading.close()
            return .init(exitCode:-1,output:Data())
        }
        if discardOutput { return .init(exitCode:process.terminationStatus,output:Data()) }
        guard let bytes=output?.finish(deadline:deadline) else { try? pipe.fileHandleForReading.close(); return .init(exitCode:-1,output:Data()) }
        return .init(exitCode:process.terminationStatus,output:bytes)
    }
    private final class BoundedOutput: @unchecked Sendable {
        private let handle: FileHandle, done = DispatchSemaphore(value:0)
        private var collected: Data? = Data()
        init(_ handle: FileHandle) { self.handle=handle }
        func drain() {
            defer { done.signal() }
            do {
                while let chunk=try handle.read(upToCount:4096),!chunk.isEmpty {
                    guard let count=collected?.count else { continue }
                    if count+chunk.count>262_144 { collected=nil } else { collected?.append(chunk) }
                }
            } catch { collected=nil }
        }
        func finish(deadline: DispatchTime) -> Data? { done.wait(timeout:deadline) == .success ? collected : nil }
    }
}
