import AppKit

final class MacSettingsButton: NSButton {
    enum Role: Equatable { case primary, cancel, utility }
    private let handler: () -> Void
    init(_ title: String, role: Role = .utility, _ handler: @escaping () -> Void) {
        self.handler = handler; super.init(frame: .zero); self.title = title
        bezelStyle = .rounded; target = self; action = #selector(invoke)
        if role == .primary { keyEquivalent = "\r" }
        if role == .cancel { keyEquivalent = "\u{1b}" }
    }
    convenience init(key: String, role: Role = .utility, _ handler: @escaping () -> Void) {
        self.init(UiText.get(key), role: role, handler)
        UiText.bind(self) { $0.title = UiText.get(key) }
    }
    required init?(coder: NSCoder) { fatalError() }
    @objc private func invoke() { handler() }
}

final class MacSettingsTable: NSScrollView, NSTableViewDataSource, NSTableViewDelegate {
    let table = NSTableView()
    private var rowStorage: [[String]] = []
    var rows: [[String]] {
        get { rowStorage }
        set { rowStorage = newValue; table.reloadData() }
    }
    // Live status tables update only changed rows. Other editors retain their
    // existing full-reload semantics when assigning rows.
    func updateLiveRows(_ values: [[String]]) {
        guard values != rowStorage else { return }
        let position = contentView.bounds.origin
        let previous = rowStorage
        rowStorage = values
        if previous.count == values.count {
            let changed = IndexSet(values.indices.filter { values[$0] != previous[$0] })
            table.reloadData(forRowIndexes: changed, columnIndexes: IndexSet(integersIn: 0..<table.numberOfColumns))
        } else {
            table.reloadData()
        }
        // The clip view can have a negative top origin for its table header.
        // Clamping manually to zero hides the first row underneath that header.
        if !previous.isEmpty {
            var proposed = contentView.bounds; proposed.origin = position
            let target = contentView.constrainBoundsRect(proposed).origin
            if contentView.bounds.origin != target {
                contentView.scroll(to: target); reflectScrolledClipView(contentView)
            }
        } else if !values.isEmpty {
            table.scrollRowToVisible(0)
        }
    }
    var selected: ((Int) -> Void)?
    init(_ titles: [String], minimumHeight: CGFloat = 180) {
        super.init(frame: .zero)
        hasVerticalScroller = true; autohidesScrollers = true; borderType = .bezelBorder
        table.usesAlternatingRowBackgroundColors = true; table.rowHeight = 36
        table.columnAutoresizingStyle = .uniformColumnAutoresizingStyle
        for (i, title) in titles.enumerated() {
            let c = NSTableColumn(identifier: .init(String(i))); c.title = title; c.width = 160; c.minWidth = 60
            table.addTableColumn(c)
        }
        table.delegate = self; table.dataSource = self; documentView = table
        heightAnchor.constraint(greaterThanOrEqualToConstant: minimumHeight).isActive = true
    }
    var selectedRow: Int { table.selectedRow }
    func select(_ index: Int) { table.selectRowIndexes(index >= 0 ? IndexSet(integer: index) : [], byExtendingSelection: false) }
    func numberOfRows(in tableView: NSTableView) -> Int { rows.count }
    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        guard rows.indices.contains(row), let column = Int(tableColumn?.identifier.rawValue ?? ""), rows[row].indices.contains(column) else { return nil }
        let text = NSTextField(labelWithString: rows[row][column]); text.lineBreakMode = .byTruncatingTail; text.toolTip = text.stringValue
        return text
    }
    func tableViewSelectionDidChange(_ notification: Notification) { selected?(table.selectedRow) }
    required init?(coder: NSCoder) { fatalError() }
}

enum MacSettingsControls {
    static func columns(_ left: NSView, _ right: NSView, leftWidth: CGFloat = 300) -> NSView {
        let view = NSView(); left.translatesAutoresizingMaskIntoConstraints = false; right.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(left); view.addSubview(right)
        NSLayoutConstraint.activate([
            left.leadingAnchor.constraint(equalTo: view.leadingAnchor), left.topAnchor.constraint(equalTo: view.topAnchor), left.bottomAnchor.constraint(equalTo: view.bottomAnchor), left.widthAnchor.constraint(equalToConstant: leftWidth),
            right.leadingAnchor.constraint(equalTo: left.trailingAnchor), right.trailingAnchor.constraint(equalTo: view.trailingAnchor), right.topAnchor.constraint(equalTo: view.topAnchor), right.bottomAnchor.constraint(equalTo: view.bottomAnchor)
        ]); return view
    }
    static func popup(_ titles: [String]) -> NSPopUpButton { let p = NSPopUpButton(); p.addItems(withTitles: titles); return p }
    static func datePicker() -> NSDatePicker {
        let p = NSDatePicker(); p.datePickerStyle = .textFieldAndStepper; p.datePickerElements = [.yearMonthDay, .hourMinute]; p.dateValue = Date().addingTimeInterval(3600)
        return p
    }
    static func open(_ controller: NSWindowController, fitInitialHeight: Bool = false) {
        if fitInitialHeight, let window = controller.window, let content = window.contentView {
            func page(_ view: NSView) -> MacBridgeSettingsPage? {
                if let page = view as? MacBridgeSettingsPage { return page }
                return view.subviews.lazy.compactMap { page($0) }.first
            }
            page(content)?.fitInitialHeight(in: window)
        }
        controller.showWindow(nil); controller.window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true)
    }
}
