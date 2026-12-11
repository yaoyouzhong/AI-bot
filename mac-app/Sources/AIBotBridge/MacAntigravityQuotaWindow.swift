import AppKit

final class MacAntigravityQuotaWindow: NSWindowController {
    private let store: MacDataStore, defaults: UserDefaults, refresh: () async -> Void
    private let enabled = UiText.checkbox("antigravity_quota.enable")
    private let rows = MacSettingsTable(keys:["antigravity_quota.group_window","antigravity_quota.remaining","antigravity_quota.reset"],minimumHeight:144)
    private let status = MacBridgeSettingsStyle.note("")
    private lazy var refreshButton = MacSettingsButton(key:"antigravity_quota.refresh",role:.primary) { [weak self] in self?.requestRefresh() }
    private var timer: Timer?, busy=false
    init(store:MacDataStore,defaults:UserDefaults = .standard,refresh:@escaping () async -> Void) {
        self.store=store;self.defaults=defaults;self.refresh=refresh
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("antigravity_quota.title"),width:680,height:510,minimumHeight:420))
        // Subscription source, opt-in and API-project note must remain visible
        // at the actual 600×420 content minimum. Keep the table as the only
        // flexible/scrollable region; all five documented windows fit with
        // compact native rows. No fixed 220-point body inside a second scroll.
        let body=NSView(), stack=NSStackView()
        stack.orientation = .vertical;stack.alignment = .leading;stack.distribution = .fill;stack.spacing = 8
        stack.translatesAutoresizingMaskIntoConstraints=false;body.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo:body.leadingAnchor,constant:24),
            stack.trailingAnchor.constraint(equalTo:body.trailingAnchor,constant:-24),
            stack.topAnchor.constraint(equalTo:body.topAnchor,constant:16),
            stack.bottomAnchor.constraint(equalTo:body.bottomAnchor,constant:-12)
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
        enabled.state=defaults.bool(forKey:MacAntigravityQuota.setting) ? .on:.off; enabled.target=self;enabled.action=#selector(toggle)
        enabled.lineBreakMode = .byTruncatingTail;add(enabled,id:"enabled")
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
        status.identifier = .init("antigravity-quota-status")
        status.setContentCompressionResistancePriority(.required,for:.vertical)
        window?.contentView=MacBridgeSettingsShell(body:body,status:status,actions:[studio,refreshButton])
        UiText.bind(self,slot:"quota-rows") { $0.present() };present()
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { timer?.invalidate() }
    func open() { present();MacSettingsControls.open(self);timer?.invalidate();timer=Timer.scheduledTimer(withTimeInterval:1.5,repeats:true) { [weak self] t in guard let self,self.window?.isVisible == true else {t.invalidate();return};self.present() } }
    @objc private func toggle() { defaults.set(enabled.state == .on,forKey:MacAntigravityQuota.setting);requestRefresh() }
    private func requestRefresh() {
        guard !busy else { return };busy=true;present()
        Task { [weak self] in guard let self else{return};await self.refresh();self.busy=false;self.present() }
    }
    private func present() {
        let sample=enabled.state == .on ? store.snapshot().quotas?.antigravity:nil
        refreshButton.isEnabled=enabled.state == .on && !busy;enabled.isEnabled = !busy
        rows.updateLiveRows(Self.formatRows(sample))
        let key=busy ? "refreshing":enabled.state == .off ? "off":sample?.status ?? "waiting"
        var text=UiText.get("antigravity_quota."+key)
        if let stamp=sample?.updatedAt { let date=DateFormatter();date.dateFormat="yyyy-MM-dd HH:mm";text += " · "+UiText.format(sample?.stale == true ? "antigravity_quota.cached_at":"antigravity_quota.updated_at",date.string(from:stamp)) }
        UiText.raw(status,text)
    }
    static func formatRows(_ sample:AntigravityQuotaSnapshot?) -> [[String]] {
        let date=DateFormatter();date.dateFormat="MM-dd HH:mm"
        let number=NumberFormatter();number.locale=Locale(identifier:"en_US_POSIX");number.maximumFractionDigits=2;number.minimumFractionDigits=0;number.usesGroupingSeparator=false
        return sample?.groups.flatMap { group in group.windows.map { window in
            let label=UiText.get("antigravity_quota.group."+group.id)+" · "+UiText.get(window.durationSeconds == 18000 ? "antigravity_quota.five_hour":"antigravity_quota.weekly")
            let value:String
            if window.disabled == true { value=UiText.get("antigravity_quota.unreported") }
            else if let percent=window.remainingPercent { value=(percent > 0 && percent < 0.01 ? "<0.01":(number.string(from:NSNumber(value:percent)) ?? "—"))+"%" }
            else if let count=window.remainingCount { value=count > 0 && count < 0.01 ? "<0.01":(number.string(from:NSNumber(value:count)) ?? "—") }
            else { value="—" }
            return [label,value,window.resetAt.map {date.string(from:$0)} ?? "—"]
        }} ?? []
    }
}
