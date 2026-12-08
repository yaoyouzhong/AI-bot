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
        UiText.bind(title) { $0.stringValue = UiText.get("language.title") }
        selector.identifier = .init("ui-language-choice")
        selector.addItems(withTitles: ["简体中文", "English"])
        selector.selectItem(at: UiText.normalize(defaults.string(forKey: UiText.settingKey)) == "en" ? 1 : 0)
        selector.target = self; selector.action = #selector(changeLanguage)
        selector.widthAnchor.constraint(equalToConstant: 220).isActive = true
        let row = MacBridgeSettingsStyle.row([title, selector])
        addArrangedSubview(row); addArrangedSubview(receipt); receipt.isHidden = true
        UiText.bind(selector) { $0.setAccessibilityLabel(UiText.get("language.title")); $0.selectItem(at: UiText.language == "en" ? 1 : 0) }
        for view in arrangedSubviews { view.widthAnchor.constraint(lessThanOrEqualTo: widthAnchor).isActive = true }
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc func changeLanguage() {
        let selected = selector.indexOfSelectedItem == 1 ? "en" : "zh-CN"
        guard selected != UiText.language else { receipt.isHidden = true; return }
        if Self.persist(selected, defaults: defaults) {
            receipt.isHidden = true; UiText.apply(selected)
        } else {
            selector.selectItem(at: UiText.language == "en" ? 1 : 0)
            UiText.bind(receipt) { $0.stringValue = UiText.get("language.save_failed") }
            receipt.textColor = .systemRed; receipt.isHidden = false
        }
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
