import Foundation

enum MacDeviceDisplayLanguage {
    static func supported(_ value: String?) -> Bool { value == "zh-CN" || value == "en" }
    static func observation(_ info: DeviceInfo) -> (id: String, language: String)? {
        guard info.displayLanguageSupported == true, supported(info.displayLanguage), let id=info.deviceId,
              id.range(of:"^esp8266-[0-9a-f]{12}$",options:.regularExpression) != nil,
              id != "esp8266-000000000000", id != "esp8266-ffffffffffff", let value=info.displayLanguage else { return nil }
        return (id,value)
    }
    static func includeResource(_ kind: Int, language: String?) -> Bool { language != "en" || ![4,7,8].contains(kind) }
}

// Separate from the serial mutex: resource capture can safely read presentation state.
final class MacDeviceLanguageState {
    private let lock=NSLock()
    private var value: String?
    private var stamp: Date?
    var observedAt: Date? { lock.lock();defer{lock.unlock()};return stamp }
    var language: String? { lock.lock();defer{lock.unlock()};return value }
    func handshake(id: String?,language: String?,supported: Bool?) {
        lock.lock();defer{lock.unlock()}
        stamp=Date()
        guard let id,id.range(of:"^esp8266-[0-9a-f]{12}$",options:.regularExpression) != nil,id != "esp8266-000000000000",id != "esp8266-ffffffffffff",supported == true,MacDeviceDisplayLanguage.supported(language) else { value=nil;return }
        value=language
    }
    func observe(_ info: DeviceInfo?) { lock.lock();defer{lock.unlock()};stamp=Date();value=info.flatMap { MacDeviceDisplayLanguage.observation($0)?.language } }
}
