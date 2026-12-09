import Foundation

/// Only explicit app-owned UI text is localized. Arguments are opaque content.
enum UiText {
    static var resourceBundleURL: URL { MacAppResources.bundle.bundleURL }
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
    static func unbind(_ owner: AnyObject, slot: String = "text") {
        precondition(Thread.isMainThread)
        bindings.removeAll { $0.owner == nil || ($0.owner === owner && $0.slot == slot) }
    }
    static func apply(_ value: String) {
        precondition(Thread.isMainThread && isSupported(value))
        initialize(value)
        for binding in bindings { if let owner = binding.owner { binding.update(owner) } }
        bindings.removeAll { $0.owner == nil }
    }
    private static let tables: [String: [String: String]] = {
        var result: [String: [String: String]] = [:]
        // SwiftPM normalizes localization directory casing. Read the chosen native
        // table directly so the host's preferred languages cannot change our fallback.
        guard let root = MacAppResources.bundle.resourceURL,
              let directories = try? FileManager.default.contentsOfDirectory(at: root, includingPropertiesForKeys: nil) else { return result }
        for (id, directory) in [("zh-CN", "zh-Hans"), ("en", "en")] {
            if let folder = directories.first(where: { $0.lastPathComponent.caseInsensitiveCompare(directory + ".lproj") == .orderedSame }),
               let data = try? Data(contentsOf: folder.appendingPathComponent("DesktopUi.strings")),
               let table = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: String] { result[id] = table }
        }
        return result
    }()
    static func get(_ key: String, language requested: String? = nil) -> String {
        let fallback = tables["zh-CN"]?[key] ?? key
        return tables[normalize(requested ?? language)]?[key] ?? fallback
    }
    static func format(_ key: String, _ arguments: Any...) -> String { formatted(key, language: language, arguments: arguments) }
    static func formatted(_ key: String, language: String, arguments: [Any]) -> String {
        let source = get(key, language: language)
        let result = NSMutableString(string: source)
        let pattern = try! NSRegularExpression(pattern: "\\{(\\d+)\\}")
        for match in pattern.matches(in: source, range: NSRange(source.startIndex..., in: source)).reversed() {
            let indexText = (source as NSString).substring(with: match.range(at: 1))
            if let index = Int(indexText), index < arguments.count {
                let value=arguments[index]
                let text=(value as? Value).map { formatted($0.key,language:language,arguments:$0.arguments) } ?? String(describing:value)
                result.replaceCharacters(in: match.range, with: text)
            }
        }
        return result as String
    }
}
