import AppKit

final class MacDomesticQuotaWindow: NSWindowController, NSWindowDelegate {
    private let service: MacDomesticQuotaService, store: MacDataStore
    private let defaults: UserDefaults, loadPages: Bool, refreshLocal: () -> Void
    private let clock: () -> Date
    private let zoom = NSPopUpButton()
    private let zoomPercentages = [60,75,90,100,125]
    private var apiSettingsButton: NSButton?
    private let sourceLabel = MacBridgeSettingsStyle.label("统计内容")
    private var webButtons: [NSButton] = []
    private let source = NSPopUpButton(), key = NSSecureTextField(), secret = NSSecureTextField()
    private let package = NSTextField(), port = NSTextField(string:"5494")
    private let heading = MacBridgeSettingsStyle.label("",size:22,weight:.semibold)
    private let product = MacBridgeSettingsStyle.note(""), account = MacBridgeSettingsStyle.label("")
    private let webAccount = MacBridgeSettingsStyle.note("")
    private let local = MacBridgeSettingsStyle.note("")
    private let status = MacBridgeSettingsStyle.note("")
    private let webHost = NSView(), credentialPage = MacBridgeSettingsPage()
    private var credentialRows: [NSView] = []
    private var buttons: [String:NSButton] = [:], notes: [String:String] = [:]
    private var sessions: [String:MacDomesticBrowser] = [:]
    private var timer: Timer?, selected = "qwen", settingsVisible = false
    private var drafts: [String:MacDomesticCredential] = [:]
    private var previousMode = ""
    private var apiNote = ""
    private var selectionGeneration = 0

    init(service: MacDomesticQuotaService, store: MacDataStore, refreshLocal: @escaping () -> Void = {},
         defaults: UserDefaults = .standard, loadPages: Bool = true, clock: @escaping () -> Date = Date.init) {
        self.service = service; self.store = store; self.refreshLocal = refreshLocal
        self.defaults = defaults; self.loadPages = loadPages; self.clock = clock
        super.init(window:MacBridgeSettingsStyle.window("模型账号",width:1160,height:800,minimumHeight:620))
        window?.contentMinSize = NSSize(width:940,height:620); window?.delegate = self
        let navigation = MacBridgeSettingsPage(); navigation.heading("模型厂商")
        navigation.add(local)
        for item in MacModelAccountCatalog.all {
            let button = MacSettingsButton(item.name) { [weak self] in self?.selectProvider(item.id,userAction:true) }
            button.identifier = .init("model-provider-"+item.id); button.toolTip = item.product
            button.setButtonType(.pushOnPushOff); button.bezelStyle = .rounded
            navigation.add(button); button.widthAnchor.constraint(equalTo:navigation.stack.widthAnchor).isActive = true
            buttons[item.id] = button
        }
        navigation.add(MacBridgeSettingsStyle.note("Claude／Codex 沿用本机授权；国产模型使用官方来源。"))
        let right = NSStackView(); right.orientation = .vertical; right.alignment = .leading; right.spacing = 10
        let container = NSView(); right.translatesAutoresizingMaskIntoConstraints = false; container.addSubview(right)
        NSLayoutConstraint.activate([right.leadingAnchor.constraint(equalTo:container.leadingAnchor,constant:16),right.trailingAnchor.constraint(equalTo:container.trailingAnchor,constant:-16),right.topAnchor.constraint(equalTo:container.topAnchor,constant:20),right.bottomAnchor.constraint(equalTo:container.bottomAnchor,constant:-16)])
        func row(_ view: NSView) { right.addArrangedSubview(view); view.widthAnchor.constraint(equalTo:right.widthAnchor).isActive = true }
        row(heading); row(product); row(account); row(webAccount)
        // Design: retain the 232-point navigation, 13-point system labels,
        // 12-point row spacing and native colors. MiMo keeps Token Plan as
        // the product, with a source popup and full-width wrapping summary.
        // Web mode uses the existing 940×620 minimum; API mode uses the
        // masked credential card and Save and Test at the 940×800 minimum.
        // Native rounded buttons keep their existing click targets.
        source.target = self; source.action = #selector(sourceChanged)
        row(MacBridgeSettingsStyle.row([sourceLabel,source]))
        zoom.addItems(withTitles:zoomPercentages.map { "网页 \($0)%" }); zoom.identifier = .init("model-web-zoom")
        zoom.target = self; zoom.action = #selector(zoomChanged); zoom.toolTip = "缩小网页可显示被遮挡的弹窗关闭按钮。"
        let apiSettings = MacSettingsButton("接口设置") { [weak self] in guard let self else { return }; self.settingsVisible.toggle(); self.updateCredentialVisibility() }
        apiSettingsButton = apiSettings
        let refreshWeb = MacSettingsButton("刷新网页") { [weak self] in self?.session()?.reload() }
        webButtons = [refreshWeb,zoom]
        row(MacBridgeSettingsStyle.row([
            MacSettingsButton("刷新额度") { [weak self] in self?.refreshQuota() },
            refreshWeb,
            apiSettings,
            MacSettingsButton("在浏览器打开") { [weak self] in guard let self, let item = MacModelAccountCatalog.provider(self.selected) else { return }; self.notes[self.selected] = NSWorkspace.shared.open(MacModelAccountCatalog.entry(self.selected,mode:self.mode) ?? item.url) ? "已在默认浏览器打开官方控制台。":"未能打开默认浏览器。"; self.refreshStatus() }, zoom
        ]))
        key.placeholderString = "API Key、Access Key 或本地服务令牌"
        secret.placeholderString = "Secret Key"; package.placeholderString = "千帆模型资源包 ID"
        credentialPage.field("凭据（保存在钥匙串）",key); credentialPage.field("Secret Key",secret)
        credentialPage.field("资源包 ID",package); credentialPage.field("Kimi 本地端口",port)
        credentialRows = Array(credentialPage.stack.arrangedSubviews)
        credentialPage.add(MacSettingsButton("保存并测试", role: .primary) { [weak self] in Task { await self?.saveCredential() } })
        credentialPage.heightAnchor.constraint(equalToConstant:210).isActive = true; row(credentialPage)
        row(webHost); webHost.heightAnchor.constraint(greaterThanOrEqualToConstant:160).isActive = true
        status.identifier = .init("settings-footer"); row(status)
        row(MacBridgeSettingsStyle.note("网页登录保留在本机，到期重登；API 凭据存钥匙串，关窗后继续刷新。"))
        window?.contentView = MacSettingsControls.columns(navigation,container,leftWidth:232)
        if let saved = defaults.string(forKey:"model_account_selected"), MacModelAccountCatalog.provider(saved) != nil { selected = saved }
        selectProvider(selected,userAction:false)
        if loadPages { timer = Timer.scheduledTimer(withTimeInterval:2,repeats:true) { [weak self] _ in self?.tick() } }
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { stop() }
    func stop() { timer?.invalidate(); timer = nil; sessions.values.forEach { $0.stop() }; sessions.removeAll() }
    func open() { showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true); activateSelected(); refreshStatus() }
    func windowWillClose(_ notification: Notification) { rememberDraft() } // Keep authorized sessions refreshing in memory.
    var selectedProviderID: String { selected }
    var providerCount: Int { buttons.count }
    var accountSummary: String { refreshStatus(); return account.stringValue }
    var selectedContentLabels: [String] { source.itemTitles }
    var accountStatus: String { refreshStatus(); return status.stringValue }
    var selectedContentMode: String { mode }
    var credentialVisible: Bool { !credentialPage.isHidden }
    var credentialPlaceholder: String? { key.placeholderString }
    func selectContentMode(_ value: String) {
        guard let index = MacDomesticSources.modes(selected).firstIndex(where:{$0.0 == value}) else { return }
        source.selectItem(at:index); sourceChanged()
    }
    private var mode: String {
        let modes = MacDomesticSources.modes(selected)
        return modes.indices.contains(source.indexOfSelectedItem) ? modes[source.indexOfSelectedItem].0:""
    }
    private func rememberDraft() {
        guard !key.stringValue.isEmpty || !secret.stringValue.isEmpty || !package.stringValue.isEmpty else { return }
        let draftMode = selected == "deepseek" || previousMode.isEmpty ? mode:previousMode
        let draftKey = selected == "deepseek" ? selected:selected+"|"+draftMode
        drafts[draftKey] = .init(mode:draftMode,key:key.stringValue,secret:secret.stringValue,package:package.stringValue,port:Int(port.stringValue) ?? 5494)
    }
    func selectProvider(_ id: String, userAction: Bool) {
        guard let item = MacModelAccountCatalog.provider(id) else { return }
        rememberDraft(); selected = id; selectionGeneration += 1; apiNote = ""
        heading.stringValue = item.name; product.stringValue = item.product
        sourceLabel.stringValue = id == "xiaomi" ? "额度来源":"统计内容"
        for (key,button) in buttons { button.state = key == id ? .on:.off }
        let modes = MacDomesticSources.modes(id); source.removeAllItems(); source.addItems(withTitles:modes.isEmpty ? ["仅官方网页（额度尚未接入）"]:modes.map(\.1)); source.isEnabled = !modes.isEmpty
        let saved = id == "deepseek" ? (drafts[id]?.mode ?? defaults.string(forKey:"domestic_source_"+id)) : store.selectedDomesticMode(id)
        if let index = modes.firstIndex(where: { $0.0 == saved }) { source.selectItem(at:index) }
        else if id == "deepseek", !(id == "deepseek" && defaults.bool(forKey:"deepseek_quota_enabled")), item.supportsWebQuota, let index = modes.firstIndex(where: { $0.0 == "console" }) { source.selectItem(at:index) }
        previousMode = mode
        if id == "xiaomi" { settingsVisible = mode == "api" }
        restoreCredentialDraft()
        let percent = defaults.integer(forKey:"model_account_zoom_"+id)
        zoom.selectItem(at:zoomPercentages.firstIndex(of:percent) ?? 3)
        updateCredentialVisibility(); refreshStatus()
        webHost.subviews.forEach { $0.removeFromSuperview() }
        if id == "xiaomi", mode == "api" { showMiMoAPIPage() }
        else if let view = sessions[id]?.webView { embed(view) }
        if userAction, loadPages { defaults.set(id,forKey:"model_account_selected"); activateSelected() }
    }
    private func restoreCredentialDraft() {
        let draft = drafts[selected == "deepseek" ? selected:selected+"|"+mode]
        key.stringValue = draft?.key ?? ""; secret.stringValue = draft?.secret ?? ""
        package.stringValue = draft?.package ?? ""; port.stringValue = String(draft?.port ?? 5494)
    }
    private func embed(_ view: NSView) {
        webHost.subviews.forEach { $0.removeFromSuperview() }; view.translatesAutoresizingMaskIntoConstraints = false; webHost.addSubview(view)
        NSLayoutConstraint.activate([view.leadingAnchor.constraint(equalTo:webHost.leadingAnchor),view.trailingAnchor.constraint(equalTo:webHost.trailingAnchor),view.topAnchor.constraint(equalTo:webHost.topAnchor),view.bottomAnchor.constraint(equalTo:webHost.bottomAnchor)])
    }
    private func session(_ id: String? = nil) -> MacDomesticBrowser? {
        guard loadPages else { return nil }; let id = id ?? selected
        if id == "xiaomi", store.selectedDomesticMode(id) == "api" { return nil }
        if let value = sessions[id] { return value }
        guard MacModelAccountCatalog.provider(id) != nil else { return nil }
        let selectedMode = id == "deepseek" ? nil : store.selectedDomesticMode(id)
        let generation = store.domesticGeneration(id)
        let session = MacDomesticBrowser(provider:id,store:store,contentMode:selectedMode,captureEnabled:{ [weak self] in
            let mode = self?.defaults.string(forKey:"domestic_source_"+id)
            return mode.map(MacDomesticSources.isWeb) == true || (id == "deepseek" && mode == "separate")
        },separateDeepSeek:{ [weak self] in self?.defaults.string(forKey:"domestic_source_deepseek") == "separate" },note:{ [weak self] value in
            guard let self, id != "xiaomi" || (self.store.selectedDomesticMode(id) == "console" && self.store.domesticGeneration(id) == generation) else { return }
            self.notes[id] = value; self.refreshStatus()
        })
        let percent = defaults.integer(forKey:"model_account_zoom_"+id)
        session.webView.pageZoom = Double(zoomPercentages.contains(percent) ? percent:100)/100
        sessions[id] = session; return session
    }
    private func showMiMoAPIPage() {
        let message = MacBridgeSettingsStyle.note("官方 API 直接读取个人 Token Plan 额度，无需网页登录。")
        embed(message)
    }
    private func activateSelected() {
        let id = selected
        if id != "deepseek", !mode.isEmpty {
            store.selectDomesticContent(id,mode:mode)
        }
        if id == "xiaomi", mode == "api" {
            sessions.removeValue(forKey:id)?.stop()
            webHost.subviews.forEach { $0.removeFromSuperview() }
            showMiMoAPIPage()
            Task { await refreshSelectedMiMo() }
            return
        }
        guard let session = session() else { return }; embed(session.webView)
        if id == "deepseek", mode == "console" {
            Task { [weak self] in
                guard let self else { return }; await service.useConsole(id)
                await MainActor.run { session.loadIfNeeded() }
            }
        } else {
            session.loadIfNeeded()
            if !MacDomesticSources.isWeb(mode), !mode.isEmpty { Task { await service.refresh() } }
        }
    }
    @objc private func zoomChanged() {
        guard zoomPercentages.indices.contains(zoom.indexOfSelectedItem) else { return }
        let percent = zoomPercentages[zoom.indexOfSelectedItem]
        defaults.set(percent,forKey:"model_account_zoom_"+selected)
        sessions[selected]?.webView.pageZoom = Double(percent)/100
    }
    @objc private func sourceChanged() {
        if selected != "deepseek" {
            rememberDraft(); previousMode = mode
            selectionGeneration += 1; apiNote = ""; notes[selected] = nil
            store.selectDomesticContent(selected,mode:mode)
            sessions.removeValue(forKey:selected)?.stop()
            webHost.subviews.forEach { $0.removeFromSuperview() }
            settingsVisible = !MacDomesticSources.isWeb(mode)
            restoreCredentialDraft()
            updateCredentialVisibility(); refreshStatus()
            if selected == "xiaomi", mode == "api" { showMiMoAPIPage() }
            if loadPages { activateSelected() }
            return
        }
        previousMode = mode
        updateCredentialVisibility()
        if selected == "deepseek", mode == "separate" {
            Task { [weak self] in
                guard let self else { return }
                let enabled = await service.useSeparateDeepSeek()
                if !enabled { await service.useConsole("deepseek") }
                await MainActor.run {
                    if !enabled, self.selected == "deepseek" {
                        self.source.selectItem(at:MacDomesticSources.modes("deepseek").firstIndex(where:{$0.0 == "console"})!)
                        self.notes["deepseek"] = "尚未配置 API Key，使用网页合计余额和消费金额。"
                    }
                    self.settingsVisible = false; self.updateCredentialVisibility()
                    if let browser = self.session("deepseek") { if self.selected == "deepseek" { self.embed(browser.webView) }; browser.reload() }
                    self.refreshStatus()
                }
                if enabled { await service.refresh() }
            }
        }
        else if mode == "console" { activateSelected() }
        else { settingsVisible = true; updateCredentialVisibility(); notes[selected] = "填写并保存接口配置后生效；现有成功数据会保留。"; refreshStatus() }
    }
    private func updateCredentialVisibility() {
        let mimoAPI = selected == "xiaomi" && mode == "api"
        webButtons.forEach { $0.isEnabled = !mimoAPI }
        key.placeholderString = mimoAPI ? "个人 Token Plan 的 tp- Key":"API Key、Access Key 或本地服务令牌"
        apiSettingsButton?.isEnabled = !mode.isEmpty && !MacDomesticSources.isWeb(mode)
        credentialPage.isHidden = !settingsVisible || mode.isEmpty || MacDomesticSources.isWeb(mode)
        let minimum: CGFloat = credentialPage.isHidden ? 620 : 800
        window?.contentMinSize.height = minimum
        if let window, let content = window.contentView, content.frame.height < minimum {
            window.setContentSize(NSSize(width:content.frame.width,height:minimum))
        }
        let visible = [true,["qwen","baidu"].contains(selected),mode == "package",mode == "local"]
        for (row,show) in zip(credentialRows,visible) { row.isHidden = !show }
    }
    @MainActor func saveCredential() async {
        let id = selected, generation = store.domesticGeneration(selected)
        let value = MacDomesticCredential(mode:mode,key:id == "xiaomi" ? key.stringValue:key.stringValue.trimmingCharacters(in:.whitespacesAndNewlines),secret:secret.stringValue.trimmingCharacters(in:.whitespacesAndNewlines),package:package.stringValue.trimmingCharacters(in:.whitespacesAndNewlines),port:Int(port.stringValue) ?? 0)
        do { try value.validate(provider:id) } catch { notes[id] = error.localizedDescription; refreshStatus(); return }
        do {
            try await service.saveCredential(value,provider:id,expectedGeneration:generation)
            drafts[id == "deepseek" ? id:id+"|"+value.mode] = nil
            if selected == id, mode == value.mode {
                key.stringValue = ""; secret.stringValue = ""
                notes[id] = "凭据已保存在钥匙串，正在查询…"; refreshStatus()
            }
            if id == "xiaomi" {
                if selected == id, mode == value.mode { await refreshSelectedMiMo() }
                else { await service.refreshMiMo() }
            } else { await service.refresh() }
        } catch {
            if id != "xiaomi" || (selected == id && mode == value.mode) {
                notes[id] = "凭据未保存，请检查钥匙串授权；原配置未替换。"; refreshStatus()
            }
        }
    }
    @MainActor func refreshSelectedMiMo() async {
        guard selected == "xiaomi", mode == "api" else { return }
        let selection = selectionGeneration
        let generation = store.domesticGeneration("xiaomi")
        apiNote = "正在查询 MiMo 官方额度…"; refreshStatus()
        await service.refreshMiMo()
        let diagnostic = await service.diagnostic(provider:"xiaomi")
        guard selection == selectionGeneration, generation == store.domesticGeneration("xiaomi") else { return }
        notes["xiaomi"] = nil; apiNote = diagnostic; refreshStatus()
    }
    func refreshQuota() {
        refreshLocal()
        if selected == "deepseek", mode == "separate" {
            session()?.reload(); Task { await service.refresh() }; refreshStatus(); return
        }
        if selected == "xiaomi" {
            if mode == "api" { Task { await refreshSelectedMiMo() } }
            else { session()?.reload() }
            refreshStatus(); return
        }
        if MacDomesticSources.isWeb(mode), let browser = session() {
            if selected == "deepseek" { Task { await service.useConsole("deepseek"); await MainActor.run { browser.reload() } } }
            else { browser.reload() }
        }
        else { Task { await service.refresh() } }
        refreshStatus()
    }
    func startBackgroundRefresh() {
        guard loadPages else { return }
        for item in MacModelAccountCatalog.all where item.supportsWebQuota {
            let mode = defaults.string(forKey:"domestic_source_"+item.id)
            if item.id == "xiaomi", store.selectedDomesticMode(item.id) == "api" { continue }
            if mode.map(MacDomesticSources.isWeb) == true || (item.id == "deepseek" && mode == "separate") { session(item.id)?.loadIfNeeded() }
        }
    }
    private func tick() {
        for (id,session) in sessions { session.tick(interactive:window?.isVisible == true && selected == id) }
        let id = selected, generation = selectionGeneration, contentGeneration = store.domesticGeneration(selected)
        Task { [weak self] in
            guard let self else { return }; let diagnostic = await service.diagnostic(provider:id)
            await MainActor.run { guard self.selectionGeneration == generation, id != "xiaomi" || self.store.domesticGeneration(id) == contentGeneration else { return }; self.apiNote = diagnostic; self.refreshStatus() }
        }
        refreshStatus()
    }
    private func refreshStatus() {
        let snapshot = store.snapshot()
        let separate = selected == "deepseek" && defaults.string(forKey:"domestic_source_deepseek") == "separate"
        webAccount.isHidden = !separate
        if separate {
            var text = "网页登录账户：等待官方数据"
            if let web = store.deepSeekWebSnapshot() {
                let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm:ss"
                let currency = web.currency ?? ""
                let balance = web.balance.map { String(format:"%@ %.2f",currency,$0) } ?? "--"
                let used = web.usedCost.map { String(format:"%@ %.2f",currency,$0) } ?? "--"
                text = "网页登录余额：\(balance) · 已用：\(used) · 最近成功：" + date.string(from:web.updatedAt) + (web.stale ? " · 旧缓存":"")
            }
            webAccount.stringValue = text + "\n两项来源独立；设备显示网页登录账户余额和消费。"
        }
        local.stringValue = "Codex：\(snapshot.quotas?.codex?.plan ?? "等待本机授权")\nClaude：\(snapshot.quotas?.claude?.plan ?? "等待本机授权")"
        let observation = selected == "deepseek" ? snapshot.domesticQuotas?["deepseek"] : store.domesticContentSnapshot(selected,mode:mode,now:clock())
        if let value = observation {
            var values = [separate ? "API 来源":MacDomesticSources.displayName(value.plan) ?? "官方账户数据"]
            if let balance = value.balance { values.append(String(format:separate ? "总余额（含赠送） %@ %.2f":"余额 %@ %.2f",value.currency ?? "",balance)) }
            if let used = value.usedCost {
                var text = String(format:"已用 %@ %.2f",value.currency ?? "",used)
                if selected == "deepseek", let updated = store.deepSeekUsageDate() {
                    let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm"
                    text += "（网页 " + date.string(from:updated) + "）"
                }
                values.append(text)
            } else if selected == "deepseek" && !separate { values.append("已用金额：等待官方控制台数据") }
            func window(_ label: String, _ used: Double?, _ reset: Date?) {
                guard let used else { return }
                var text = String(format:"%@已用 %.1f%%",label,used)
                if let reset { let f = DateFormatter(); f.dateFormat = "MM-dd HH:mm"; text += "，重置 " + f.string(from:reset) }
                values.append(text)
            }
            window(value.primaryWindowSeconds == 18000 ? "5小时":"短窗口",value.primaryPercent,value.primaryResetsAt)
            window("周",value.weeklyPercent,value.weeklyResetsAt)
            var planLabel = selected == "qwen" && mode == "coding" ? "订阅月":"订阅／资源包"
            if selected == "xiaomi", mode == "api", let seconds = value.planWindowSeconds {
                if seconds % 86400 == 0 { planLabel = "订阅（\(seconds / 86400) 天）" }
                else if seconds % 3600 == 0 { planLabel = "订阅（\(seconds / 3600) 小时）" }
                else { planLabel = "订阅" }
            }
            window(planLabel,value.planPercent,value.planResetsAt)
            if selected == "xiaomi", mode == "api", value.planPercent == nil {
                values.append("上个 API 周期已结束，请刷新额度。")
            }
            let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm:ss"
            values.append("最近成功："+date.string(from:value.updatedAt)+(value.stale ? " · 旧缓存":""))
            account.stringValue = values.joined(separator:" · ")
        } else { account.stringValue = MacModelAccountCatalog.provider(selected)?.supportsQuota == true ? "尚无成功账户数据":"此厂商目前提供官方网页入口，尚未接入额度读取。" }
        if selected == "xiaomi", mode == "api", observation == nil {
            account.stringValue = "此 Key 尚无 API 额度记录"
        }
        status.stringValue = [MacDomesticPlanPage.supports(selected,mode:mode) ? "网页套餐进度待实际账号验证，请登录并打开套餐用量页。":nil,notes[selected],MacDomesticSources.isWeb(mode) ? nil:apiNote].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator:"\n")
        if status.stringValue.isEmpty { status.stringValue = selected == "xiaomi" && mode == "api" ? "请配置个人 Token Plan 的 tp- Key，或刷新已保存的 Key。" : MacDomesticSources.isWeb(mode) ? "请在右侧完成官方登录；成功后将自动读取并后台刷新。":"选择厂商，配置接口或登录官方控制台。" }
    }
    nonisolated static func financeEndpoint(_ value: String) -> Bool { URL(string:value).map { MacDomesticBrowser.endpoint(provider:"zhipu",url:$0) } ?? false }
    nonisolated static func navigationAllowed(_ url: URL, isMainFrame: Bool) -> Bool { MacModelAccountCatalog.navigationAllowed(url,provider:"zhipu",mainFrame:isMainFrame) }
}
