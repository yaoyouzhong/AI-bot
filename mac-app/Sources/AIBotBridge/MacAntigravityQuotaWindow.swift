import AppKit

// The account window owns this native detail view; there is no separate
// Google quota window or second collection setting.
final class MacAntigravityQuotaPanel: NSView {
    private let store: MacDataStore, refresh: () async -> Void
    private let collection: MacQuotaCollectionPolicy
    private let rows = MacSettingsTable(keys:["antigravity_quota.group_window","antigravity_quota.remaining","antigravity_quota.reset"],minimumHeight:144)
    private let status = MacBridgeSettingsStyle.note("")
    private lazy var refreshButton = MacSettingsButton(key:"antigravity_quota.refresh",role:.primary) { [weak self] in self?.requestRefresh() }
    private var busy=false
    init(store:MacDataStore,defaults:UserDefaults = .standard,collection:MacQuotaCollectionPolicy? = nil,refresh:@escaping () async -> Void) {
        self.store=store;self.collection=collection ?? MacQuotaCollectionPolicy(defaults:defaults,devices:{[]});self.refresh=refresh
        super.init(frame:.zero)
        identifier = .init("antigravity-quota-detail")
        // The model-account detail host supplies its native margins. Keep
        // the table as the only flexible/scrollable region.
        let stack=NSStackView()
        stack.orientation = .vertical;stack.alignment = .leading;stack.distribution = .fill;stack.spacing = 10
        stack.translatesAutoresizingMaskIntoConstraints=false;addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo:leadingAnchor),
            stack.trailingAnchor.constraint(equalTo:trailingAnchor),
            stack.topAnchor.constraint(equalTo:topAnchor),
            stack.bottomAnchor.constraint(equalTo:bottomAnchor)
        ])
        func add(_ view:NSView,id:String) {
            view.identifier = .init("antigravity-quota-"+id);stack.addArrangedSubview(view)
            if view is NSButton {view.widthAnchor.constraint(lessThanOrEqualTo:stack.widthAnchor).isActive=true}
            else {view.widthAnchor.constraint(equalTo:stack.widthAnchor).isActive=true}
            if view !== rows {
                view.setContentHuggingPriority(.required,for:.vertical)
                view.setContentCompressionResistancePriority(.required,for:.vertical)
            }
        }
        let heading=MacBridgeSettingsStyle.label(UiText.text("antigravity_quota.title"),size:23,weight:.semibold)
        add(heading,id:"heading")
        add(MacBridgeSettingsStyle.noteKey("antigravity_quota.scope"),id:"scope")
        rows.setContentHuggingPriority(.defaultLow,for:.vertical)
        rows.setContentCompressionResistancePriority(.defaultLow,for:.vertical)
        rows.table.rowHeight=22;rows.table.intercellSpacing=NSSize(width:3,height:2)
        // Reserve the short remaining/reset columns and let the longer model
        // group + cycle label use the rest of the available width in either
        // language. Uniform thirds previously truncated the English cycle.
        rows.table.columnAutoresizingStyle = .firstColumnOnlyAutoresizingStyle
        rows.table.allowsColumnResizing=false
        let columns=rows.table.tableColumns
        columns[0].minWidth=236;columns[0].width=260;columns[0].resizingMask = .autoresizingMask
        columns[1].minWidth=152;columns[1].width=152;columns[1].resizingMask=[]
        columns[2].minWidth=132;columns[2].width=132;columns[2].resizingMask=[]
        add(rows,id:"table")
        add(MacBridgeSettingsStyle.noteKey("antigravity_quota.api_note"),id:"api-note")
        let studio=MacSettingsButton(key:"antigravity_quota.studio") { NSWorkspace.shared.open(URL(string:"https://aistudio.google.com/rate-limit")!) }
        studio.identifier = .init("antigravity-quota-studio")
        refreshButton.identifier = .init("antigravity-quota-refresh")
        add(status,id:"status")
        let spacer=NSView()
        spacer.setContentHuggingPriority(.defaultLow,for:.horizontal)
        add(MacBridgeSettingsStyle.row([studio,spacer,refreshButton]),id:"actions")
        UiText.bind(self,slot:"quota-rows") { $0.present() };present()
    }
    required init?(coder:NSCoder) { fatalError() }
    func requestRefresh() {
        guard !busy,collection.mayCheckAuthorization("antigravity") else { return };busy=true;present()
        Task { [weak self] in guard let self else{return};await self.refresh();self.busy=false;self.present() }
    }
    func present() {
        let sample=store.snapshot().quotas?.antigravity, selected=collection.selected("antigravity")
        refreshButton.isEnabled=collection.mayCheckAuthorization("antigravity") && !busy
        rows.updateLiveRows(Self.formatRows(sample))
        let key=busy ? "refreshing":!selected ? "off":sample?.status ?? "waiting"
        var text=UiText.get(collection.configuration("antigravity").key)+" · "+UiText.get("antigravity_quota."+key)
        if let stamp=sample?.updatedAt { let date=DateFormatter();date.dateFormat="yyyy-MM-dd HH:mm";text += " · "+UiText.format((sample?.stale == true || !selected) ? "antigravity_quota.cached_at":"antigravity_quota.updated_at",date.string(from:stamp)) }
        UiText.raw(status,text)
    }
    static func formatRemaining(_ window:AntigravityQuotaWindow?) -> String {
        guard let window else{return "—"}
        if window.disabled == true { return UiText.get("antigravity_quota.unreported") }
        let number=NumberFormatter();number.locale=Locale(identifier:"en_US_POSIX");number.maximumFractionDigits=2;number.minimumFractionDigits=0;number.usesGroupingSeparator=false
        if let percent=window.remainingPercent{return (percent > 0 && percent < 0.01 ? "<0.01":(number.string(from:NSNumber(value:percent)) ?? "—"))+"%"}
        if let count=window.remainingCount{return count > 0 && count < 0.01 ? "<0.01":(number.string(from:NSNumber(value:count)) ?? "—")}
        return "—"
    }
    static func geminiSummary(_ sample:AntigravityQuotaSnapshot?,selected:Bool) -> String {
        // The compact summary uses the actual Gemini group, not a synthesized
        // aggregate of Google, third-party or API project quotas.
        let windows=sample?.groups.first{$0.id=="gemini"}?.windows ?? []
        let five=formatRemaining(windows.first{ $0.durationSeconds==18000 })
        let weekly=formatRemaining(windows.first{ $0.durationSeconds==604800 })
        var text=UiText.get("antigravity_quota.remaining")+" · "+UiText.get("antigravity_quota.five_hour")+" "+five+" · "+UiText.get("antigravity_quota.weekly")+" "+weekly
        if sample?.updatedAt != nil && (sample?.stale == true || !selected){text += UiText.get("accounts.stale")}
        return text
    }
    static func formatRows(_ sample:AntigravityQuotaSnapshot?) -> [[String]] {
        let date=DateFormatter();date.dateFormat="MM-dd HH:mm"
        return sample?.groups.flatMap { group in group.windows.map { window in
            let label=UiText.get("antigravity_quota.group."+group.id)+" · "+UiText.get(window.durationSeconds == 18000 ? "antigravity_quota.five_hour":"antigravity_quota.weekly")
            return [label,formatRemaining(window),window.resetAt.map {date.string(from:$0)} ?? "—"]
        }} ?? []
    }
}
