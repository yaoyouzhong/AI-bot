import AppKit

final class MacUiLanguageControl: NSStackView {
    let selector = NSPopUpButton()
    let receipt = MacBridgeSettingsStyle.note("")
    private let defaults: UserDefaults
    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        super.init(frame: .zero)
        identifier = .init("ui-language"); orientation = .vertical; alignment = .leading; spacing = 8
        let title = MacBridgeSettingsStyle.note(UiText.get("language.title"))
        let detail = MacBridgeSettingsStyle.note(UiText.get("language.description"))
        addArrangedSubview(title); addArrangedSubview(detail)
        UiText.bind(title) { $0.stringValue = UiText.get("language.title") }
        UiText.bind(detail) { $0.stringValue = UiText.get("language.description") }
        selector.identifier = .init("ui-language-choice")
        selector.addItems(withTitles: ["简体中文", "English"])
        selector.selectItem(at: UiText.normalize(defaults.string(forKey: UiText.settingKey)) == "en" ? 1 : 0)
        addArrangedSubview(selector)
        let save = NSButton(title: UiText.get("language.save"), target: self, action: #selector(saveLanguage))
        save.identifier = .init("ui-language-save"); save.bezelStyle = .rounded
        UiText.bind(save) { $0.title = UiText.get("language.save") }
        addArrangedSubview(save); addArrangedSubview(receipt)
        for view in arrangedSubviews { view.widthAnchor.constraint(lessThanOrEqualTo: widthAnchor).isActive = true }
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc func saveLanguage() {
        let selected = selector.indexOfSelectedItem == 1 ? "en" : "zh-CN"
        let saved = Self.persist(selected, defaults: defaults)
        if saved { UiText.apply(selected) }
        UiText.bind(receipt) { $0.stringValue = UiText.get(saved ? "language.saved" : "language.save_failed") }
        receipt.textColor = saved ? .systemGreen : .systemRed
    }
    static func persist(_ language: String, defaults: UserDefaults) -> Bool {
        guard UiText.isSupported(language) else { return false }
        let previous = defaults.object(forKey: UiText.settingKey)
        defaults.set(language, forKey: UiText.settingKey)
        if defaults.synchronize() { return true }
        if let previous { defaults.set(previous, forKey: UiText.settingKey) }
        else { defaults.removeObject(forKey: UiText.settingKey) }
        return false
    }
}
