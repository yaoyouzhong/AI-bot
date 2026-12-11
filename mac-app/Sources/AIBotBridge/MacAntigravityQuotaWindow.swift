import AppKit

final class MacAntigravityQuotaWindow: NSWindowController {
    private let store: MacDataStore, defaults: UserDefaults, refresh: () async -> Void
    private let enabled = UiText.checkbox("antigravity_quota.enable")
    private let rows = MacSettingsTable(keys:["antigravity_quota.group_window","antigravity_quota.remaining","antigravity_quota.reset"])
    private let status = MacBridgeSettingsStyle.note("")
    private lazy var refreshButton = MacSettingsButton(key:"antigravity_quota.refresh",role:.primary) { [weak self] in self?.requestRefresh() }
    private var timer: Timer?, busy=false
    init(store:MacDataStore,defaults:UserDefaults = .standard,refresh:@escaping () async -> Void) {
        self.store=store;self.defaults=defaults;self.refresh=refresh
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("antigravity_quota.title"),width:680,height:510,minimumHeight:420))
        let page=MacBridgeSettingsPage();page.headingKey("antigravity_quota.title",subtitleKey:"antigravity_quota.scope")
        enabled.state=defaults.bool(forKey:MacAntigravityQuota.setting) ? .on:.off; enabled.target=self;enabled.action=#selector(toggle)
        page.add(enabled);page.add(rows);rows.heightAnchor.constraint(equalToConstant:220).isActive=true
        page.add(MacBridgeSettingsStyle.noteKey("antigravity_quota.api_note"))
        let studio=MacSettingsButton(key:"antigravity_quota.studio") { NSWorkspace.shared.open(URL(string:"https://aistudio.google.com/rate-limit")!) }
        window?.contentView=MacBridgeSettingsShell(body:page,status:status,actions:[studio,refreshButton])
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
