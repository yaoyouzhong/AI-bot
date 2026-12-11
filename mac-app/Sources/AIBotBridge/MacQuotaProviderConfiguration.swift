import Foundation
import CoreFoundation

/// Local authorization/configuration evidence, not a quota result or a claim
/// that a subscription is active. No cookie/token access or provider request.
enum MacQuotaProviderConfiguration: String, Equatable {
    case configured, configuredUnavailable = "configured_unavailable"
    case notConfigured = "not_configured", unconfirmed

    var configuredFirst: Bool { self == .configured || self == .configuredUnavailable }
    var key: String { "accounts.provider_" + rawValue }
    var compactTitle: String {
        self == .configuredUnavailable ? UiText.get("accounts.provider_configured") + " ⚠︎" : UiText.get(key)
    }
    var explanation: String? { configuredFirst ? UiText.get("accounts.provider_configured_note") : nil }

    // The existing collector persists source-scoped SHA-256 metadata after a
    // successful save. Check only its shape, never expose marker contents or
    // invent configuration from a previous quota result.
    private static func savedMarker(_ defaults: UserDefaults, _ name: String) -> Bool? {
        guard let marker = defaults.object(forKey: name) else { return nil }
        guard let text = marker as? String, text.utf8.count == 64 else { return false }
        return text.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) || (65...70).contains($0) }
    }

    static func webAuthorizationKey(_ provider:String, _ mode:String) -> String {
        "quota_web_authorized_" + provider + "|" + mode
    }
    static func current(_ provider: String, defaults: UserDefaults,
                        localAuthorization: (String) -> Bool? = { _ in nil }) -> Self {
        if ["codex", "claude", "antigravity"].contains(provider) {
            // The caller may provide independent existing local authorization
            // evidence. Installation/old opt-in/last quota is not such evidence.
            switch localAuthorization(provider) {
            case true?: return .configured
            case false?: return .notConfigured
            case nil: return .unconfirmed
            }
        }
        let source = defaults.string(forKey: "domestic_source_" + provider)
        let validSource = source.flatMap { mode in
            MacDomesticSources.modes(provider).contains(where: { $0.0 == mode }) ? mode : nil
        }
        if let mode=validSource, (MacDomesticSources.isWeb(mode) || provider=="deepseek" && mode=="separate"),
           defaults.bool(forKey:webAuthorizationKey(provider,mode)) { return .configured }
        if provider == "deepseek" {
            let modern = savedMarker(defaults, "domestic_fingerprint_deepseek")
            let legacyEnabled = defaults.bool(forKey: "deepseek_quota_enabled")
            let legacy = savedMarker(defaults, "deepseek_quota_key_hash")
            if source == nil {
                // The legacy API has an independent saved-key marker and flag.
                return legacyEnabled && legacy == true ? .configured : .unconfirmed
            }
            guard let mode = validSource, !MacDomesticSources.isWeb(mode) else { return .unconfirmed }
            if modern == true || (mode == "separate" && modern == nil && legacyEnabled && legacy == true) { return .configured }
            return modern != nil || legacyEnabled || legacy != nil ? .unconfirmed : .notConfigured
        }
        // A selected browser page or an old observed quota cannot establish
        // present login. An ambiguous unscoped legacy marker remains unknown.
        guard let mode = validSource, !MacDomesticSources.isWeb(mode) else { return .unconfirmed }
        let scoped = savedMarker(defaults, "domestic_fingerprint_" + provider + "-" + mode)
        let legacy = savedMarker(defaults, "domestic_fingerprint_" + provider)
        if scoped == true { return .configured }
        return scoped != nil || legacy != nil ? .unconfirmed : .notConfigured
    }

    static func prioritized(_ ids: [String], states: [String: Self]) -> [String] {
        ids.filter { states[$0]?.configuredFirst == true } + ids.filter { states[$0]?.configuredFirst != true }
    }
}

/// One host-side decision for automatic collection and per-device publication.
/// `nil` overrides means an old device record, not an automatically unchecked
/// model. The historical domestic selection and explicit Google flag migrate
/// logically without writing merely because a status is rendered.
final class MacQuotaCollectionPolicy: @unchecked Sendable {
    static let ids = ["codex", "claude", "antigravity"] + MacDeviceRegistry.providers.map(\.0)
    private let defaults: UserDefaults
    private let readDevices: () -> [MacRegisteredDevice]?
    private let lock = NSLock()
    private var localAuthorization: [String: Bool] = [:]
    private var unavailableScope:[String:String] = [:]
    init(defaults: UserDefaults = .standard, devices: @escaping () -> [MacRegisteredDevice]?) {
        self.defaults = defaults; self.readDevices = devices
    }
    var legacyGoogle: Bool? {
        guard let value = defaults.object(forKey:MacAntigravityQuota.setting) as? NSNumber, CFGetTypeID(value)==CFBooleanGetTypeID() else { return nil }
        return value.boolValue
    }
    func observeLocalAuthorization(_ provider:String, _ configured:Bool?) {
        lock.lock(); defer { lock.unlock() }
        if configured != localAuthorization[provider] { unavailableScope[provider]=nil }
        localAuthorization[provider] = configured
    }
    private func readScope(_ provider:String) -> String {
        ["codex","claude","antigravity"].contains(provider) ? "local" : (defaults.string(forKey:"domestic_source_"+provider) ?? "legacy")
    }
    /// Health is only an in-process result of the collector's existing read,
    /// never inferred from a stale quota or used to establish configuration.
    func observeReadAvailability(_ provider:String, available:Bool) {
        let scope=readScope(provider)
        lock.lock(); defer { lock.unlock() }; unavailableScope[provider]=available ? nil:scope
    }
    func observeDomesticAuthorization(_ provider:String, mode:String, configured:Bool) {
        guard defaults.string(forKey:"domestic_source_"+provider) == mode,
              MacDomesticSources.isWeb(mode) || (provider=="deepseek" && mode=="separate") else { return }
        // Independent authorization receipt from the existing verified live
        // browser response, not persisted quota data or a cookie read. No
        // account identity is retained. A 401/403 invalidates this source only.
        let key=MacQuotaProviderConfiguration.webAuthorizationKey(provider,mode)
        if configured { defaults.set(true,forKey:key) } else { defaults.removeObject(forKey:key) }
    }
    func configuration(_ provider:String) -> MacQuotaProviderConfiguration {
        let base=MacQuotaProviderConfiguration.current(provider,defaults:defaults,localAuthorization:{ id in
            lock.lock(); defer { lock.unlock() }; return localAuthorization[id]
        })
        guard base.configuredFirst else { return base }
        let scope=readScope(provider)
        lock.lock(); defer { lock.unlock() }
        return unavailableScope[provider]==scope ? .configuredUnavailable:base
    }
    func overrides(for device:MacRegisteredDevice) -> [String:Bool] {
        if let chosen = device.quotaProviderOverrides { return chosen }
        var result = Dictionary(uniqueKeysWithValues:MacDeviceRegistry.providers.map { ($0.0,device.providers.contains($0.0)) })
        if let legacyGoogle { result["antigravity"] = legacyGoogle }
        return result
    }
    func selected(_ provider:String, device:MacRegisteredDevice) -> Bool {
        overrides(for:device)[provider] ?? configuration(provider).configuredFirst
    }
    func selected(_ provider:String) -> Bool {
        guard let devices = readDevices() else { return false }
        if devices.isEmpty {
            return provider == "antigravity" ? (legacyGoogle ?? configuration(provider).configuredFirst) : configuration(provider).configuredFirst
        }
        return devices.contains { $0.enabled && $0.sources.contains("quotas") && selected(provider,device:$0) }
    }
    /// An automatic (not explicitly off) local provider can establish its
    /// independent local authorization state; a fully unchecked item cannot.
    func mayCheckAuthorization(_ provider:String) -> Bool {
        guard let devices = readDevices() else { return false }
        if devices.isEmpty { return provider != "antigravity" || legacyGoogle != false }
        return devices.contains { $0.enabled && $0.sources.contains("quotas") && overrides(for:$0)[provider] != false }
    }
    func permitsLegacyGoogleUsage() -> Bool { legacyGoogle == true && selected("antigravity") }
    /// Preserve the old explicitly selected authorized web source only;
    /// no cache or installed account site makes a new provider configured.
    func permitsLegacyWeb(_ provider:String) -> Bool {
        guard let mode = defaults.string(forKey:"domestic_source_"+provider),
              MacDomesticSources.isWeb(mode) || (provider == "deepseek" && mode == "separate"),
              let devices = readDevices() else { return false }
        if devices.isEmpty { return false }
        return devices.contains { $0.enabled && $0.sources.contains("quotas") && $0.providers.contains(provider) && selected(provider,device:$0) }
    }
    func permitsBackgroundWeb(_ provider:String) -> Bool {
        guard selected(provider), let mode=defaults.string(forKey:"domestic_source_"+provider) else { return false }
        return defaults.bool(forKey:MacQuotaProviderConfiguration.webAuthorizationKey(provider,mode)) || permitsLegacyWeb(provider)
    }

}
