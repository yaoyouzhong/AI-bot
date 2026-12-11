import AppKit

final class MacDomesticQuotaWindow: NSWindowController, NSWindowDelegate {
    private let service: MacDomesticQuotaService, store: MacDataStore
    private let collection: MacQuotaCollectionPolicy?
    private let defaults: UserDefaults, loadPages: Bool, refreshLocal: () -> Void
    private let refreshAntigravity: () async -> Void
    private let detailHost = NSView(), domesticDetail = NSStackView()
    private var showingAntigravity = false
    private lazy var antigravityPanel = MacAntigravityQuotaPanel(store:store,defaults:defaults,collection:collection,refresh:refreshAntigravity)
    private lazy var antigravityDetailButton = MacSettingsButton("Gemini") { [weak self] in self?.showAntigravityQuota() }
    private let clock: () -> Date
    private let zoom = NSPopUpButton()
    private let zoomPercentages = [60,75,90,100,125]
    private var apiSettingsButton: NSButton?
    private let sourceLabel = MacBridgeSettingsStyle.label(UiText.text("accounts.content"))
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
    private enum Notice { case own(UiText.Value), raw(String); var text:String { switch self { case .own(let value):return value.text;case .raw(let text):return text } } }
    private var buttons: [String:NSButton] = [:], notes: [String:Notice] = [:]
    private let providerNavigation = MacBridgeSettingsPage(), providerList = NSStackView()
    private var sessions: [String:MacDomesticBrowser] = [:]
    private var timer: Timer?, selected = "qwen", settingsVisible = false
    private var drafts: [String:MacDomesticCredential] = [:]
    private var previousMode = ""
    private var apiNote = ""
    private var apiNotice: UiText.Value?
    private var selectionGeneration = 0

    init(service: MacDomesticQuotaService, store: MacDataStore, collection: MacQuotaCollectionPolicy? = nil, refreshLocal: @escaping () -> Void = {}, refreshAntigravity: @escaping () async -> Void = {},
         defaults: UserDefaults = .standard, loadPages: Bool = true, clock: @escaping () -> Date = Date.init) {
        self.service = service; self.store = store; self.refreshLocal = refreshLocal; self.collection=collection; self.refreshAntigravity=refreshAntigravity
        self.defaults = defaults; self.loadPages = loadPages; self.clock = clock
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("accounts.title"),width:1160,height:800,minimumHeight:620))
        window?.contentMinSize = NSSize(width:940,height:620); window?.delegate = self
        let navigation = providerNavigation; navigation.heading(UiText.text("accounts.providers"))
        local.identifier = .init("model-local-summary")
        navigation.add(local)
        antigravityDetailButton.identifier = .init("model-antigravity-detail")
        antigravityDetailButton.setButtonType(.pushOnPushOff)
        antigravityDetailButton.lineBreakMode = .byTruncatingTail
        UiText.bind(antigravityDetailButton,slot:"description") {
            $0.toolTip=UiText.get("antigravity_quota.card_note")
            $0.setAccessibilityLabel("Gemini · "+UiText.get("antigravity_quota.title"))
        }
        navigation.add(antigravityDetailButton)
        providerList.orientation = .vertical; providerList.alignment = .leading
        providerList.spacing = navigation.stack.spacing
        navigation.add(providerList)
        for item in MacModelAccountCatalog.all {
            let button = MacSettingsButton(item.name) { [weak self] in self?.selectProvider(item.id,userAction:true) }
            button.identifier = .init("model-provider-"+item.id); button.toolTip = item.product
            button.setButtonType(.pushOnPushOff); button.bezelStyle = .rounded
            button.lineBreakMode = .byTruncatingTail
            providerList.addArrangedSubview(button)
            button.widthAnchor.constraint(equalTo:providerList.widthAnchor).isActive = true
            buttons[item.id] = button
        }
        navigation.add(MacBridgeSettingsStyle.note(UiText.text("accounts.local_note")))
        let right = domesticDetail; right.orientation = .vertical; right.alignment = .leading; right.spacing = 10
        showDetail(right)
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
        zoom.addItems(withTitles:zoomPercentages.map { UiText.format("accounts.zoom",$0) }); zoom.identifier = .init("model-web-zoom")
        zoom.target = self; zoom.action = #selector(zoomChanged); UiText.bind(zoom,slot:"help") { $0.toolTip=UiText.get("accounts.zoom_note") }
        let apiSettings = MacSettingsButton(UiText.text("accounts.api_settings")) { [weak self] in guard let self else { return }; self.settingsVisible.toggle(); self.updateCredentialVisibility() }
        apiSettingsButton = apiSettings
        let refreshWeb = MacSettingsButton(UiText.text("accounts.refresh_web")) { [weak self] in self?.session()?.reload() }
        webButtons = [refreshWeb,zoom]
        row(MacBridgeSettingsStyle.row([
            MacSettingsButton(UiText.text("accounts.refresh")) { [weak self] in self?.refreshQuota() },
            refreshWeb,
            apiSettings,
            MacSettingsButton(UiText.text("accounts.open_browser")) { [weak self] in guard let self, let item = MacModelAccountCatalog.provider(self.selected) else { return }; self.notes[self.selected] = .own(UiText.text(NSWorkspace.shared.open(MacModelAccountCatalog.entry(self.selected,mode:self.mode) ?? item.url) ? "accounts.opened":"accounts.open_failed")); self.refreshStatus() }, zoom
        ]))
        key.identifier = .init("account-api-key"); secret.identifier = .init("account-secret"); package.identifier = .init("account-package"); port.identifier = .init("account-port")
        key.placeholderString = UiText.get("accounts.credential_placeholder")
        secret.placeholderString = "Secret Key"; UiText.placeholder(package,"accounts.package_placeholder")
        credentialPage.field(UiText.text("accounts.credentials_mac"),key); credentialPage.field("Secret Key",secret)
        credentialPage.field(UiText.text("accounts.package_short"),package); credentialPage.field(UiText.text("accounts.kimi_port_mac"),port)
        credentialRows = Array(credentialPage.stack.arrangedSubviews)
        credentialPage.add(MacSettingsButton(UiText.text("accounts.save_test"), role: .primary) { [weak self] in Task { await self?.saveCredential() } })
        credentialPage.heightAnchor.constraint(equalToConstant:210).isActive = true; row(credentialPage)
        row(webHost); webHost.heightAnchor.constraint(greaterThanOrEqualToConstant:160).isActive = true
        status.identifier = .init("settings-footer"); row(status)
        row(MacBridgeSettingsStyle.note(UiText.text("accounts.session_note")))
        window?.contentView = MacSettingsControls.columns(navigation,detailHost,leftWidth:232)
        if let saved = defaults.string(forKey:"model_account_selected"), MacModelAccountCatalog.provider(saved) != nil { selected = saved }
        selectProvider(selected,userAction:false)
        UiText.bind(self,slot:"presentation") { $0.relabel() }
        if loadPages { timer = Timer.scheduledTimer(withTimeInterval:2,repeats:true) { [weak self] _ in self?.tick() } }
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { stop() }
    func stop() { timer?.invalidate(); timer = nil; sessions.values.forEach { $0.stop() }; sessions.removeAll() }
    func open() { showWindow(nil); window?.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true); if !showingAntigravity { activateSelected() }; refreshStatus() }
    func windowWillClose(_ notification: Notification) { rememberDraft(); synchronizeCollection(interactive:false) } // Retain only selected, authorized background sessions.
    var selectedProviderID: String { selected }
    var antigravityDetailVisible: Bool { showingAntigravity }
    private func showDetail(_ view:NSView) {
        guard view.superview !== detailHost else { return }
        detailHost.subviews.forEach { $0.removeFromSuperview() }
        view.translatesAutoresizingMaskIntoConstraints=false
        detailHost.addSubview(view)
        NSLayoutConstraint.activate([
            view.leadingAnchor.constraint(equalTo:detailHost.leadingAnchor,constant:16),
            view.trailingAnchor.constraint(equalTo:detailHost.trailingAnchor,constant:-16),
            view.topAnchor.constraint(equalTo:detailHost.topAnchor,constant:20),
            view.bottomAnchor.constraint(equalTo:detailHost.bottomAnchor,constant:-16)
        ])
        window?.recalculateKeyViewLoop()
    }
    func showAntigravityQuota() {
        if !showingAntigravity { rememberDraft();selectionGeneration+=1 }
        showingAntigravity=true
        antigravityDetailButton.state = .on
        buttons.values.forEach { $0.state = .off }
        // No DOM session, source change, forced refresh or persistence on entry.
        showDetail(antigravityPanel);window?.contentMinSize.height=620
        synchronizeCollection(interactive:false)
        refreshStatus()
    }
    var providerCount: Int { buttons.count }
    var providerDisplayOrder: [String] {
        providerList.arrangedSubviews.compactMap { view in
            buttons.first(where: { $0.value === view })?.key
        }
    }

    // Keep the existing 232-point sidebar, native buttons and accessibility.
    // Fit the status badge first; the full label remains in the tooltip and AX.
    private func providerTitle(_ name: String, state: MacQuotaProviderConfiguration, button: NSButton) -> NSAttributedString {
        let available = min(CGFloat(156), button.bounds.width > 0 ? max(1, button.bounds.width - 24) : 156)
        func title(_ name: String, _ nameSize: CGFloat, _ badgeSize: CGFloat) -> NSAttributedString {
            let value = NSMutableAttributedString(string: name + " · ", attributes: [.font: NSFont.systemFont(ofSize: nameSize)])
            value.append(NSAttributedString(string: state.compactTitle, attributes: [.font: NSFont.systemFont(ofSize: badgeSize, weight: .semibold)]))
            return value
        }
        for (nameSize,badgeSize) in [(13,11),(12,11),(11,11),(11,10)] as [(CGFloat,CGFloat)] {
            let value = title(name,nameSize,badgeSize)
            if value.size().width <= available { return value }
        }
        var prefix = name
        while !prefix.isEmpty {
            prefix.removeLast()
            let value = title(prefix + "…",11,10)
            if value.size().width <= available { return value }
        }
        return title("…",11,10)
    }

    func refreshProviderPresentation() {
        let catalog = MacModelAccountCatalog.all
        let ids = catalog.map(\.id)
        let states = Dictionary(uniqueKeysWithValues: ids.map { ($0, collection?.configuration($0) ?? MacQuotaProviderConfiguration.current($0, defaults: defaults)) })
        for item in catalog {
            guard let button = buttons[item.id], let state = states[item.id] else { continue }
            // Keep the complete brand in tooltip/AX; the English Kimi row fits its single-line status.
            let displayName = item.id == "kimi" && UiText.language == "en" ? "Kimi" : item.name
            let title = providerTitle(displayName, state: state, button: button)
            if !button.attributedTitle.isEqual(to: title) { button.attributedTitle = title }
            let status = UiText.get(state.key)
            let tooltip = ([item.name, item.product, status] + (state.explanation.map { [$0] } ?? [])).joined(separator: "\n")
            if button.toolTip != tooltip {
                button.toolTip = tooltip
                button.setAccessibilityLabel(item.name + ", " + status)
                button.setAccessibilityHelp(tooltip)
            }
        }
        let order = MacQuotaProviderConfiguration.prioritized(ids, states: states)
        guard providerDisplayOrder != order else { return }
        let focused = buttons.values.first(where: { window?.firstResponder === $0 })
        let scroll = providerNavigation.contentView.bounds.origin
        // Move the existing controls only. Reordering must never select an
        // account, navigate a web view, query a provider or alter settings.
        for (index,id) in order.enumerated() {
            guard let button = buttons[id], providerList.arrangedSubviews[index] !== button else { continue }
            providerList.removeArrangedSubview(button)
            providerList.insertArrangedSubview(button, at: index)
        }
        if providerNavigation.contentSize.width > 48 {
            providerNavigation.fitDocument()
            providerNavigation.contentView.scroll(to: scroll)
            providerNavigation.reflectScrolledClipView(providerNavigation.contentView)
        }
        window?.recalculateKeyViewLoop()
        if let focused, window?.firstResponder !== focused { window?.makeFirstResponder(focused) }
    }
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
        showingAntigravity=false;antigravityDetailButton.state = .off
        showDetail(domesticDetail)
        rememberDraft(); selected = id; selectionGeneration += 1; apiNote = ""; apiNotice = nil
        heading.stringValue = item.name; product.stringValue = item.product
        sourceLabel.stringValue = id == "xiaomi" ? UiText.get("accounts.source"):UiText.get("accounts.content")
        for (key,button) in buttons { button.state = key == id ? .on:.off }
        let modes = MacDomesticSources.modes(id); source.removeAllItems(); source.addItems(withTitles:modes.isEmpty ? [UiText.get("accounts.web_only")]:modes.map { modeTitle(id,$0.0,$0.1) }); source.isEnabled = !modes.isEmpty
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
    private func modeTitle(_ provider:String,_ mode:String,_ fallback:String) -> String {
        let key="account_mode."+provider+"."+mode
        let text=UiText.get(key);return text==key ? fallback:text
    }
    private func relabel() {
        let modes=MacDomesticSources.modes(selected)
        for (index,item) in modes.enumerated() { source.item(at:index)?.title=modeTitle(selected,item.0,item.1) }
        if modes.isEmpty { source.item(at:0)?.title=UiText.get("accounts.web_only") }
        for (index,percent) in zoomPercentages.enumerated() { zoom.item(at:index)?.title=UiText.format("accounts.zoom",percent) }
        sourceLabel.stringValue=UiText.get(selected=="xiaomi" ? "accounts.source":"accounts.content")
        key.placeholderString=UiText.get(selected=="xiaomi" && mode=="api" ? "accounts.mimo_key":"accounts.credential_placeholder")
        refreshStatus()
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
        guard !MacQuotaCollectionPolicy.ids.contains(id) || collection?.mayCheckAuthorization(id) != false else { return nil }
        if id == "xiaomi", store.selectedDomesticMode(id) == "api" { return nil }
        if let value = sessions[id] { return value }
        guard MacModelAccountCatalog.provider(id) != nil else { return nil }
        let selectedMode = id == "deepseek" ? nil : store.selectedDomesticMode(id)
        let generation = store.domesticGeneration(id)
        let session = MacDomesticBrowser(provider:id,store:store,contentMode:selectedMode,captureEnabled:{ [weak self] in
            guard let self else { return false }
            let mode = self.defaults.string(forKey:"domestic_source_"+id)
            let web = mode.map(MacDomesticSources.isWeb) == true || (id == "deepseek" && mode == "separate")
            guard web else { return false }
            guard MacQuotaCollectionPolicy.ids.contains(id), let policy=self.collection else { return true }
            // Explicitly opened provider page can establish a new authorization
            // only when it isn't explicitly unchecked everywhere.
            let interactive=self.window?.isVisible == true && !self.showingAntigravity && self.selected==id
            return policy.selected(id) || (interactive && policy.mayCheckAuthorization(id))
        },separateDeepSeek:{ [weak self] in self?.defaults.string(forKey:"domestic_source_deepseek") == "separate" },authorizationObserved:{ [weak self] allowed in
            guard let self, MacQuotaCollectionPolicy.ids.contains(id), let mode=self.defaults.string(forKey:"domestic_source_"+id) else { return }
            self.collection?.observeDomesticAuthorization(id,mode:mode,configured:allowed)
        },note:{ [weak self] value in
            guard let self, id != "xiaomi" || (self.store.selectedDomesticMode(id) == "console" && self.store.domesticGeneration(id) == generation) else { return }
            self.notes[id] = .raw(value); self.refreshStatus()
        })
        let percent = defaults.integer(forKey:"model_account_zoom_"+id)
        session.webView.pageZoom = Double(zoomPercentages.contains(percent) ? percent:100)/100
        sessions[id] = session; return session
    }
    private func showMiMoAPIPage() {
        let message = MacBridgeSettingsStyle.note(UiText.text("accounts.mimo_api_note"))
        embed(message)
    }
    private func activateSelected() {
        guard !showingAntigravity else{return}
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
        guard let session = session() else {
            if collection?.mayCheckAuthorization(id) == false { embed(MacBridgeSettingsStyle.noteKey("data.quota_selection_note")) }
            return
        }; embed(session.webView)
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
            selectionGeneration += 1; apiNote = ""; apiNotice = nil; notes[selected] = nil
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
                        self.notes["deepseek"] = .own(UiText.text("accounts.deepseek_no_key"))
                    }
                    self.settingsVisible = false; self.updateCredentialVisibility()
                    if let browser = self.session("deepseek") { if self.selected == "deepseek" { self.embed(browser.webView) }; browser.reload() }
                    self.refreshStatus()
                }
                if enabled { await service.refresh() }
            }
        }
        else if mode == "console" { activateSelected() }
        else { settingsVisible = true; updateCredentialVisibility(); notes[selected] = .own(UiText.text("accounts.configure_note")); refreshStatus() }
    }
    private func updateCredentialVisibility() {
        let mimoAPI = selected == "xiaomi" && mode == "api"
        webButtons.forEach { $0.isEnabled = !mimoAPI }
        key.placeholderString = mimoAPI ? UiText.get("accounts.mimo_key"):UiText.get("accounts.credential_placeholder")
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
        do { try value.validate(provider:id) } catch { notes[id] = .raw(error.localizedDescription); refreshStatus(); return }
        do {
            try await service.saveCredential(value,provider:id,expectedGeneration:generation)
            drafts[id == "deepseek" ? id:id+"|"+value.mode] = nil
            if selected == id, mode == value.mode {
                key.stringValue = ""; secret.stringValue = ""
                notes[id] = .own(UiText.text("accounts.saved_key")); refreshStatus()
            }
            if id == "xiaomi" {
                if selected == id, mode == value.mode { await refreshSelectedMiMo() }
                else { await service.refreshMiMo() }
            } else { await service.refresh() }
        } catch {
            if id != "xiaomi" || (selected == id && mode == value.mode) {
                notes[id] = .own(UiText.text("accounts.keychain_failed")); refreshStatus()
            }
        }
    }
    @MainActor func refreshSelectedMiMo() async {
        guard selected == "xiaomi", mode == "api" else { return }
        let selection = selectionGeneration
        let generation = store.domesticGeneration("xiaomi")
        apiNotice = UiText.text("accounts.mimo_querying"); apiNote = ""; refreshStatus()
        await service.refreshMiMo()
        let diagnostic = await service.diagnostic(provider:"xiaomi")
        guard selection == selectionGeneration, generation == store.domesticGeneration("xiaomi") else { return }
        notes["xiaomi"] = nil; apiNotice = nil; apiNote = diagnostic; refreshStatus()
    }
    func refreshQuota() {
        if showingAntigravity { antigravityPanel.requestRefresh();return }
        guard !MacQuotaCollectionPolicy.ids.contains(selected) || collection?.mayCheckAuthorization(selected) != false else { refreshStatus(); return }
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
    func startBackgroundRefresh(onlyDeviceProviders:Bool = false) {
        guard loadPages else { return }
        for item in MacModelAccountCatalog.all where item.supportsWebQuota {
            if onlyDeviceProviders && !MacQuotaCollectionPolicy.ids.contains(item.id) { continue }
            // Account-only portal/DOM readers without a device quota adapter
            // keep their preexisting desktop behaviour. They are not advertised
            // as per-device acquisition choices.
            guard !MacQuotaCollectionPolicy.ids.contains(item.id) || collection?.permitsBackgroundWeb(item.id) != false else { continue }
            let mode = defaults.string(forKey:"domestic_source_"+item.id)
            if item.id == "xiaomi", store.selectedDomesticMode(item.id) == "api" { continue }
            if mode.map(MacDomesticSources.isWeb) == true || (item.id == "deepseek" && mode == "separate") { session(item.id)?.loadIfNeeded() }
        }
    }
    // Discard only our owned web view, never the persistent WebKit login
    // store. This also removes document-injected quota hooks (a boolean gate
    // on delivered messages alone would not stop their background requests).
    func synchronizeCollection(interactive:Bool = true) {
        guard let policy=collection else { return }
        for id in Array(sessions.keys) where MacQuotaCollectionPolicy.ids.contains(id) {
            let visible = interactive && window?.isVisible == true && !showingAntigravity && selected == id
            if !policy.permitsBackgroundWeb(id) && !(visible && policy.mayCheckAuthorization(id)) {
                if let removed=sessions.removeValue(forKey:id) { removed.stop(); removed.webView.removeFromSuperview() }
                if visible { embed(MacBridgeSettingsStyle.noteKey("data.quota_selection_note")) }
            }
        }
    }
    private func tick() {
        synchronizeCollection()
        startBackgroundRefresh(onlyDeviceProviders:true)
        for (id,session) in sessions { session.tick(interactive:window?.isVisible == true && !showingAntigravity && selected == id) }
        if showingAntigravity { refreshStatus();return }
        let id = selected, generation = selectionGeneration, contentGeneration = store.domesticGeneration(selected)
        Task { [weak self] in
            guard let self else { return }; let diagnostic = await service.diagnostic(provider:id)
            await MainActor.run { guard self.selectionGeneration == generation, id != "xiaomi" || self.store.domesticGeneration(id) == contentGeneration else { return }; self.apiNotice = nil; self.apiNote = diagnostic; self.refreshStatus() }
        }
        refreshStatus()
    }
    private func refreshStatus() {
        refreshProviderPresentation()
        let snapshot = store.snapshot()
        let separate = selected == "deepseek" && defaults.string(forKey:"domestic_source_deepseek") == "separate"
        webAccount.isHidden = !separate
        if separate {
            var text = UiText.get("accounts.web_wait")
            if let web = store.deepSeekWebSnapshot() {
                let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm:ss"
                let currency = web.currency ?? ""
                let balance = web.balance.map { String(format:"%@ %.2f",currency,$0) } ?? "--"
                let used = web.usedCost.map { String(format:"%@ %.2f",currency,$0) } ?? "--"
                text = UiText.format("accounts.web_snapshot",balance,used,date.string(from:web.updatedAt),web.stale ? UiText.get("accounts.stale"):"")
            }
            webAccount.stringValue = text + "\n"+UiText.get("accounts.separate_note")
        }
        if let policy=collection {
            let localIDs=["codex","claude","antigravity"]
            let states=Dictionary(uniqueKeysWithValues:localIDs.map { ($0,policy.configuration($0)) })
            local.stringValue = MacQuotaProviderConfiguration.prioritized(localIDs,states:states).map { id in
                let name = id=="antigravity" ? "Gemini":id.capitalized
                let plan = id=="codex" ? snapshot.quotas?.codex?.plan : id=="claude" ? snapshot.quotas?.claude?.plan:nil
                let summary=name + " · " + UiText.get((states[id] ?? .unconfirmed).key) + (plan.map { " · " + $0 } ?? "")
                if id=="antigravity" { return summary+"\n"+MacAntigravityQuotaPanel.geminiSummary(snapshot.quotas?.antigravity,selected:policy.selected(id)) }
                return summary
            }.joined(separator:"\n")
        } else { local.stringValue = "Codex：\(snapshot.quotas?.codex?.plan ?? UiText.get("accounts.auth_wait"))\nClaude：\(snapshot.quotas?.claude?.plan ?? UiText.get("accounts.auth_wait"))\nGemini · "+UiText.get(MacQuotaProviderConfiguration.current("antigravity",defaults:defaults).key) }
        if showingAntigravity { antigravityPanel.present();return }
        let observation = selected == "deepseek" ? snapshot.domesticQuotas?["deepseek"] : store.domesticContentSnapshot(selected,mode:mode,now:clock())
        if let value = observation {
            var values = [separate ? UiText.get("accounts.api_source"):MacDomesticSources.displayName(value.plan) ?? UiText.get("accounts.official_data")]
            if let balance = value.balance { values.append(UiText.format(separate ? "accounts.total_balance":"accounts.balance",value.currency ?? "",String(format:"%.2f",balance))) }
            if let used = value.usedCost {
                var text = UiText.format("accounts.used",value.currency ?? "",String(format:"%.2f",used))
                if selected == "deepseek", let updated = store.deepSeekUsageDate() {
                    let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm"
                    text += UiText.format("accounts.website_time",date.string(from:updated))
                }
                values.append(text)
            } else if selected == "deepseek" && !separate { values.append(UiText.get("accounts.usage_wait")) }
            func window(_ label: String, _ used: Double?, _ reset: Date?) {
                guard let used else { return }
                var text = UiText.format("accounts.window_used",label,String(format:"%.1f",used))
                if let reset { let f = DateFormatter(); f.dateFormat = "MM-dd HH:mm"; text += UiText.format("accounts.reset",f.string(from:reset)) }
                values.append(text)
            }
            window(value.primaryWindowSeconds == 18000 ? UiText.get("accounts.five_hours"):UiText.get("accounts.short_window"),value.primaryPercent,value.primaryResetsAt)
            window(UiText.get("accounts.week"),value.weeklyPercent,value.weeklyResetsAt)
            var planLabel = selected == "qwen" && mode == "coding" ? UiText.get("accounts.subscription_month"):UiText.get("accounts.subscription_pack")
            if selected == "xiaomi", mode == "api", let seconds = value.planWindowSeconds {
                if seconds % 86400 == 0 { planLabel = UiText.format("accounts.subscription_days",seconds / 86400) }
                else if seconds % 3600 == 0 { planLabel = UiText.format("accounts.subscription_hours",seconds / 3600) }
                else { planLabel = UiText.get("accounts.subscription") }
            }
            window(planLabel,value.planPercent,value.planResetsAt)
            if selected == "xiaomi", mode == "api", value.planPercent == nil {
                values.append(UiText.get("accounts.api_ended"))
            }
            let date = DateFormatter(); date.dateFormat = "MM-dd HH:mm:ss"
            values.append(UiText.format("accounts.last_success",date.string(from:value.updatedAt),value.stale ? UiText.get("accounts.stale"):""))
            account.stringValue = values.joined(separator:" · ")
        } else { account.stringValue = MacModelAccountCatalog.provider(selected)?.supportsQuota == true ? UiText.get("accounts.no_data"):UiText.get("accounts.unsupported") }
        if selected == "xiaomi", mode == "api", observation == nil {
            UiText.set(account,UiText.text("accounts.no_api_mac"))
        }
        status.stringValue = [MacDomesticPlanPage.supports(selected,mode:mode) ? UiText.get("accounts.plan_pending"):nil,notes[selected]?.text,MacDomesticSources.isWeb(mode) ? nil:(apiNotice?.text ?? apiNote)].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator:"\n")
        if status.stringValue.isEmpty { status.stringValue = selected == "xiaomi" && mode == "api" ? UiText.get("accounts.mimo_configure") : MacDomesticSources.isWeb(mode) ? UiText.get("accounts.web_signin"):UiText.get("accounts.select_mac") }
    }
    nonisolated static func financeEndpoint(_ value: String) -> Bool { URL(string:value).map { MacDomesticBrowser.endpoint(provider:"zhipu",url:$0) } ?? false }
    nonisolated static func navigationAllowed(_ url: URL, isMainFrame: Bool) -> Bool { MacModelAccountCatalog.navigationAllowed(url,provider:"zhipu",mainFrame:isMainFrame) }
}
