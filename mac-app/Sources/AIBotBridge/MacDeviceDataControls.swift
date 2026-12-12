import AppKit

/// One draft shared by the collection switches and provider table.
final class MacDeviceDataControls: NSObject {
    let sources: [(String, NSButton)]
    let providers: [(String, NSButton)]
    let providerDisplayOrder: [String]
    private let initialSelection:[String:Bool]
    private let initialOverrides:[String:Bool]
    private let relation = MacBridgeSettingsStyle.note("")
    private var providerLabels: [NSButton] = []

    init(page: MacBridgeSettingsPage, device: MacRegisteredDevice, defaults: UserDefaults = .standard, policy: MacQuotaCollectionPolicy? = nil) {
        let policy = policy ?? MacQuotaCollectionPolicy(defaults:defaults,devices:{ [device] })
        initialOverrides = policy.overrides(for:device)
        let selected = Dictionary(uniqueKeysWithValues:MacQuotaCollectionPolicy.ids.map { ($0,policy.selected($0,device:device)) })
        initialSelection = selected
        let sourceKeys = ["data.sessions", "data.quotas", "data.weather", "data.stocks", "data.music", "data.system"]
        sources = zip(MacDeviceRegistry.sources.map(\.0), sourceKeys).map { id, key in
            let box = UiText.checkbox(key)
            box.state = device.sources.contains(id) ? .on : .off
            return (id, box)
        }
        let entries = [("codex","Codex","Codex","data.package_quota"),("claude","Claude","Claude","data.package_quota"),("antigravity","Google Gemini","Gemini","data.package_quota"),("qwen","通义千问","Qwen","data.package_quota"),("kimi","月之暗面","Kimi","data.package_quota"),("minimax","稀宇科技","MiniMax","data.package_quota"),("deepseek","深度求索","DeepSeek","data.balance"),("zhipu","智谱","GLM","data.quota_balance"),("stepfun","阶跃星辰","StepFun","data.balance"),("baidu","百度千帆","Qianfan","data.package_remaining"),("xiaomi","小米","MiMo","data.package_quota")]
        let states = Dictionary(uniqueKeysWithValues: entries.map { ($0.0, policy.configuration($0.0)) })
        providerDisplayOrder = MacQuotaProviderConfiguration.prioritized(entries.map(\.0), states: states)
        // Keep the persistence order and identity independent from visual
        // configured-first ordering, so opening the form isn't a choice edit.
        providers = entries.map { id, title, english, _ in
            let box = NSButton(checkboxWithTitle: UiText.language == "en" ? english : title, target: nil, action: nil)
            let state = states[id] ?? .unconfirmed
            box.identifier = .init("model-collection-" + id)
            box.state = selected[id] == true ? .on : .off
            UiText.bind(box) { control in
                control.title = UiText.language == "en" ? english : title
                let full = control.title + " · " + UiText.get(state.key)
                let tooltip = ([full] + (state.explanation.map { [$0] } ?? [])).joined(separator: "\n")
                control.toolTip = tooltip
                control.setAccessibilityLabel(full)
                control.setAccessibilityHelp(tooltip)
            }
            return (id, box)
        }
        super.init()
        section(page, "data.collection")
        let sourceGrid = NSGridView(views: [Array(sources.prefix(3).map(\.1)), Array(sources.suffix(3).map(\.1))]); sourceGrid.rowSpacing = 12; sourceGrid.columnSpacing = 24; addGrid(sourceGrid, widths: [140,140,140], to:page)
        section(page, "data.providers"); page.add(relation)
        var rows: [[NSView]] = [[MacBridgeSettingsStyle.noteKey("data.model_platform"), MacBridgeSettingsStyle.noteKey("data.english_name"),MacBridgeSettingsStyle.noteKey("data.configuration_status"),MacBridgeSettingsStyle.noteKey("data.collection")]]
        for id in providerDisplayOrder {
            guard let entry = entries.first(where: { $0.0 == id }), let box = providers.first(where: { $0.0 == id })?.1 else { continue }
            let english = MacSettingsButton(entry.2) { box.state = box.state == .on ? .off : .on }
            let collected = MacSettingsButton(key: entry.3) { box.state = box.state == .on ? .off : .on }
            // Only shorten Qianfan’s visible English label in this fixed-width column; keep full tooltip/AX.
            if id == "baidu" { UiText.bind(collected) { $0.title = UiText.language == "en" ? "Resource pack left" : UiText.get(entry.3) } }
            for button in [english, collected] { button.isBordered = false; button.alignment = .left; button.lineBreakMode = .byTruncatingTail; providerLabels.append(button) }
            english.toolTip = entry.2; english.setAccessibilityLabel(entry.2)
            UiText.bind(collected,slot:"accessibility") { button in
                let title = UiText.get(entry.3); button.toolTip = title; button.setAccessibilityLabel(title)
            }
            let state = states[id] ?? .unconfirmed
            let status = MacBridgeSettingsStyle.noteKey(state.key)
            status.identifier = .init("model-configuration-" + id)
            UiText.bind(status,slot:"accessibility") { label in
                let description = state.explanation ?? UiText.get(state.key)
                label.toolTip = description; label.setAccessibilityHelp(description)
            }
            rows.append([box, english, status, collected])
        }
        // Four columns use 500pt incl. spacing; the minimum 600pt window
        // retains its existing side margins and vertical-only scrolling.
        let grid = NSGridView(views:rows); grid.identifier = .init("model-provider-configuration-grid"); grid.rowSpacing = 10; grid.columnSpacing = 10; addGrid(grid, widths: [126,90,112,142], to:page)
        if device.kind == "esp8266" { page.add(MacBridgeSettingsStyle.noteKey("data.cycle_note")) }
        sources.first { $0.0 == "quotas" }?.1.target = self
        sources.first { $0.0 == "quotas" }?.1.action = #selector(updateQuota)
        UiText.bind(self,slot:"relation") { $0.updateQuota() }
        updateQuota()
    }
    // A Save without any changed checkbox does not freeze automatic defaults,
    // and a source/connection edit does not rewrite historical selections.
    func changedOverrides() -> [String:Bool]? {
        var result = initialOverrides, changed = false
        for (id,box) in providers {
            let checked = box.state == .on
            if checked != (initialSelection[id] == true) { result[id] = checked; changed = true }
        }
        return changed ? result : nil
    }
    private func section(_ page: MacBridgeSettingsPage, _ key: String) {
        page.section(UiText.get(key))
        if let label = page.stack.arrangedSubviews.last as? NSTextField { UiText.bind(label) { $0.stringValue = UiText.get(key) } }
    }
    private func addGrid(_ grid:NSGridView, widths:[CGFloat], to page:MacBridgeSettingsPage) {
        let holder = NSView(); grid.translatesAutoresizingMaskIntoConstraints = false; holder.addSubview(grid)
        for (index,width) in widths.enumerated() { grid.column(at:index).width = width }
        NSLayoutConstraint.activate([grid.leadingAnchor.constraint(equalTo:holder.leadingAnchor),grid.topAnchor.constraint(equalTo:holder.topAnchor),grid.bottomAnchor.constraint(equalTo:holder.bottomAnchor),grid.trailingAnchor.constraint(lessThanOrEqualTo:holder.trailingAnchor)])
        page.add(holder)
    }
    @objc private func updateQuota() {
        let enabled = sources.first { $0.0 == "quotas" }?.1.state == .on
        for button in providers.map(\.1) + providerLabels { button.isEnabled = enabled }
        relation.stringValue = UiText.get(enabled ? "data.quota_selection_note" : "data.enable_quota")
    }
}
