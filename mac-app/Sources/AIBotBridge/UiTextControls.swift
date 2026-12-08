import AppKit

extension UiText {
    struct Value {
        let key: String
        var arguments: [Any] = []
        var text: String { UiText.formatted(key, language: UiText.language, arguments: arguments) }
    }
    static func text(_ key: String, _ arguments: Any...) -> Value { Value(key: key, arguments: arguments) }
    static func set(_ control: NSTextField, _ value: Value) {
        bind(control) { $0.stringValue = value.text }
    }
    static func set(_ control: NSButton, _ value: Value) {
        bind(control) { $0.title = value.text }
    }
    static func set(_ window: NSWindow, _ value: Value) {
        bind(window) { $0.title = value.text }
    }
    static func raw(_ control: NSTextField, _ text: String) {
        unbind(control); control.stringValue = text
    }
    static func placeholder(_ control: NSTextField, _ key: String) {
        bind(control, slot: "placeholder") { $0.placeholderString = get(key) }
    }
    static func checkbox(_ key: String, target: AnyObject? = nil, action: Selector? = nil) -> NSButton {
        let button = NSButton(checkboxWithTitle: get(key), target: target, action: action)
        bind(button) { $0.title = get(key) }; return button
    }
}

extension MacSettingsButton {
    convenience init(_ value: UiText.Value, role: Role = .utility, _ handler: @escaping () -> Void) {
        self.init(value.text, role: role, handler); UiText.set(self, value)
    }
}

extension MacSettingsControls {
    static func popup(keys: [String]) -> NSPopUpButton {
        popup(values: keys.map { UiText.text($0) })
    }
    static func popup(values: [UiText.Value]) -> NSPopUpButton {
        let popup = self.popup(values.map(\.text))
        UiText.bind(popup, slot: "options") { target in
            for (index, value) in values.enumerated() { target.item(at: index)?.title = value.text }
        }
        return popup
    }
}

extension MacSettingsTable {
    convenience init(keys: [String], headerHints: [String]? = nil, minimumHeight: CGFloat = 180) {
        self.init(keys.map { UiText.get($0) }, minimumHeight: minimumHeight)
        for (index, pair) in zip(table.tableColumns, keys).enumerated() {
            let (column, key) = pair
            let hint = headerHints.flatMap { $0.indices.contains(index) ? $0[index] : nil } ?? key
            UiText.bind(column) { $0.title = UiText.get(key); $0.headerToolTip = UiText.get(hint) }
        }
    }
    // Language refresh must never re-enter an editor's row-selection handler.
    func translatedRows(_ values: [[String]]) {
        let row = selectedRow, callback = selected
        selected = nil; rows = values
        if row >= 0 && row < values.count { select(row) }
        selected = callback
    }
}

extension MacBridgeSettingsStyle {
    static func window(_ title: UiText.Value, width: CGFloat = 680, height: CGFloat = 620, minimumHeight: CGFloat = 440) -> NSWindow {
        let window = self.window(title.text, width: width, height: height, minimumHeight: minimumHeight)
        UiText.bind(window) { $0.title = "AI-bot · " + title.text }; return window
    }
    static func label(_ value: UiText.Value, size: CGFloat = 13, weight: NSFont.Weight = .regular) -> NSTextField {
        let label = self.label(value.text, size: size, weight: weight); UiText.set(label, value); return label
    }
    static func note(_ value: UiText.Value) -> NSTextField {
        let label = self.note(value.text); UiText.set(label, value); return label
    }
}

extension MacBridgeSettingsPage {
    func heading(_ title: UiText.Value, subtitle: UiText.Value? = nil) {
        add(MacBridgeSettingsStyle.label(title, size: 23, weight: .semibold))
        if let subtitle { add(MacBridgeSettingsStyle.note(subtitle)) }
    }
    func section(_ title: UiText.Value) {
        if !stack.arrangedSubviews.isEmpty { let line = NSBox(); line.boxType = .separator; add(line) }
        add(MacBridgeSettingsStyle.label(title, size: 15, weight: .semibold))
    }
    func field(_ title: UiText.Value, _ control: NSView) {
        let column = NSStackView(); column.orientation = .vertical; column.alignment = .leading; column.spacing = 8
        column.addArrangedSubview(MacBridgeSettingsStyle.label(title)); column.addArrangedSubview(control)
        control.widthAnchor.constraint(equalTo: column.widthAnchor).isActive = true; add(column)
    }
}

extension UiText {
    static func button(_ key:String,target:AnyObject? = nil,action:Selector? = nil) -> NSButton {
        let button=NSButton(title:get(key),target:target,action:action);set(button,text(key));return button
    }
}
