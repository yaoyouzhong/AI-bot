import Foundation

/// Only explicit app-owned UI text is localized. Arguments are opaque content.
enum UiText {
    static let settingKey = "ui_language"
    private static let lock = NSLock()
    private static var selected = "zh-CN"
    static var language: String { lock.lock(); defer { lock.unlock() }; return selected }
    private final class Binding {
        weak var owner: AnyObject?
        let slot: String, update: (AnyObject) -> Void
        init(_ owner: AnyObject, slot: String, update: @escaping (AnyObject) -> Void) { self.owner = owner; self.slot = slot; self.update = update }
    }
    private static var bindings: [Binding] = []
    static func isSupported(_ value: String?) -> Bool { value == "zh-CN" || value == "en" }
    static func normalize(_ value: String?) -> String { isSupported(value) ? value! : "zh-CN" }
    // Initialize before creating AppDelegate or controls; save/apply refreshes explicit UI bindings.
    static func initialize(_ value: String?) { lock.lock(); selected = normalize(value); lock.unlock() }
    static func bind<T: AnyObject>(_ owner: T, slot: String = "text", update: @escaping (T) -> Void) {
        precondition(Thread.isMainThread)
        bindings.removeAll { $0.owner == nil || ($0.owner === owner && $0.slot == slot) }
        bindings.append(Binding(owner, slot: slot) { update($0 as! T) }); update(owner)
    }
    static func apply(_ value: String) {
        precondition(Thread.isMainThread && isSupported(value))
        initialize(value)
        for binding in bindings { if let owner = binding.owner { binding.update(owner) } }
        bindings.removeAll { $0.owner == nil }
    }
    private static let bundles: [String: Bundle] = {
        var result: [String: Bundle] = [:]
        for (id, directory) in [("zh-CN", "zh-Hans"), ("en", "en")] {
            if let path = Bundle.module.path(forResource: directory, ofType: "lproj"),
               let bundle = Bundle(path: path) { result[id] = bundle }
        }
        return result
    }()
    static func get(_ key: String, language requested: String? = nil) -> String {
        let fallback = bundles["zh-CN"]?.localizedString(forKey: key, value: key, table: "DesktopUi") ?? key
        return bundles[normalize(requested ?? language)]?.localizedString(forKey: key, value: fallback, table: "DesktopUi") ?? fallback
    }
    static func format(_ key: String, _ arguments: Any...) -> String { formatted(key, language: language, arguments: arguments) }
    static func formatted(_ key: String, language: String, arguments: [Any]) -> String {
        let source = get(key, language: language)
        let result = NSMutableString(string: source)
        let pattern = try! NSRegularExpression(pattern: "\\{(\\d+)\\}")
        for match in pattern.matches(in: source, range: NSRange(source.startIndex..., in: source)).reversed() {
            let indexText = (source as NSString).substring(with: match.range(at: 1))
            if let index = Int(indexText), index < arguments.count {
                result.replaceCharacters(in: match.range, with: String(describing: arguments[index]))
            }
        }
        return result as String
    }
}
