import AppKit

final class MacESPDisplayWindow: NSWindowController {
    private let mode = NSPopUpButton(), interval = MacSettingsControls.popup(values:[10,15,30,60].map { UiText.text("display.seconds",$0) })
    private let brightness = NSSlider(value: 50, minValue: 0, maxValue: 100, target: nil, action: nil)
    private let lightLabel = MacBridgeSettingsStyle.note(UiText.text("display.brightness_not_read")), status = MacBridgeSettingsStyle.note("")
    private let rows = NSStackView()
    private let language=NSPopUpButton(),languageReceipt=MacBridgeSettingsStyle.note("")
    private var languageBusy=false
    private let languageWrite: ((String,@escaping (Result<DeviceInfo,Error>)->Void)->Void)?
    private var readInfo: ((@escaping (Result<DeviceInfo,Error>)->Void)->Void)?
    private var order: [String], checks: [String:NSButton] = [:]
    private let apply: (MacDisplayPolicy) -> Void, sendBrightness: (Int) -> Bool
    private var policy: MacDisplayPolicy
    private static let selections: [(String,String,Bool)] = [(UiText.get("display.auto_cycle"),"auto",true),(UiText.get("display.follow"),"auto",false)] + MacDisplayPolicy.pageLabels.map { ($0.1,$0.0,false) } + [(UiText.get("display.activity"),"activity",false),(UiText.get("display.quotas"),"quotas",false),(UiText.get("display.domestic"),"domestic",false),(UiText.get("display.screensaver"),"screensaver",false)]
    init(policy: MacDisplayPolicy, apply: @escaping (MacDisplayPolicy) -> Void, brightness: @escaping (Int) -> Bool, read: @escaping (@escaping (Result<DeviceInfo,Error>) -> Void) -> Void, languageWrite: ((String,@escaping (Result<DeviceInfo,Error>)->Void)->Void)? = nil) {
        self.languageWrite=languageWrite; self.readInfo=read; self.policy = policy; self.apply = apply; sendBrightness = brightness; order = policy.pages + MacDisplayPolicy.modes.filter { !policy.pages.contains($0) }
        super.init(window: MacBridgeSettingsStyle.window(UiText.text("display.esp_window"),width:580,height:640))
        window?.contentMinSize = NSSize(width:520,height:480)
        let page = MacBridgeSettingsPage(); page.stack.spacing = 10; page.heading(UiText.text("display.title"),subtitle:UiText.text("display.esp_note"))
        language.addItems(withTitles:["简体中文","English"]);language.select(nil);language.isEnabled=false
        language.target=self;language.action=#selector(changeLanguage)
        page.field(UiText.text("device_language.title"),language);page.add(languageReceipt)
        UiText.set(languageReceipt,UiText.text("device_language.unknown"))
        page.add(MacSettingsButton(UiText.text("device_language.read")) { [weak self] in self?.readBrightness(read) })
        self.brightness.isEnabled = false; self.brightness.isContinuous = false; self.brightness.target = self; self.brightness.action = #selector(changeBrightness)
        page.field(UiText.text("display.screen_brightness"),self.brightness); page.add(lightLabel)
        page.add(MacSettingsButton(UiText.text("display.read_brightness")) { [weak self] in self?.readBrightness(read) })
        mode.addItems(withTitles:Self.selections.map(Self.title)); mode.selectItem(at:Self.selections.firstIndex { $0.1 == policy.selectedMode && ($0.1 != "auto" || $0.2 == policy.cycleEnabled) } ?? 0)
        interval.selectItem(at:[10,15,30,60].firstIndex(of:policy.intervalSeconds) ?? 1)
        UiText.bind(mode,slot:"options") { popup in for (index,choice) in Self.selections.enumerated() { popup.item(at:index)?.title=Self.title(choice) } };mode.target = self; mode.action = #selector(change); interval.target = self; interval.action = #selector(change)
        page.field(UiText.text("display.mode"),mode); page.field(UiText.text("display.interval"),interval)
        for id in order { let b = NSButton(checkboxWithTitle:UiText.get("display.mode."+id),target:self,action:#selector(change)); b.state = policy.pages.contains(id) ? .on:.off; checks[id] = b;UiText.bind(b) { $0.title=UiText.get("display.mode."+id) } }
        rows.orientation = .vertical; rows.alignment = .leading; rows.spacing = 4; page.add(rows)
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[MacSettingsButton(key: "common.close", role: .utility) { [weak self] in self?.close() }]); rebuild()
        readBrightness(read)
    }
    var validationLanguageSelector: NSPopUpButton { language }
    private static func title(_ value:(String,String,Bool))->String {
        if value.1=="auto" { return UiText.get(value.2 ? "display.auto_cycle":"display.follow") }
        let key="display.mode."+value.1
        if MacDisplayPolicy.modes.contains(value.1) { return UiText.get(key) }
        return UiText.get("display."+value.1)
    }
    required init?(coder:NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self, fitInitialHeight: true) }
    private func readBrightness(_ read: (@escaping (Result<DeviceInfo,Error>) -> Void) -> Void) {
        UiText.set(lightLabel,UiText.text("display.reading_brightness"))
        read { [weak self] result in DispatchQueue.main.async {
            guard let self else { return }; switch result {
            case .success(let info): self.brightness.doubleValue = Double(info.brightness); self.brightness.isEnabled = true; UiText.raw(self.lightLabel,"\(info.brightness)%");self.observeLanguage(info)
            case .failure(let error): self.observeLanguage(nil);self.brightness.isEnabled = false; UiText.raw(self.lightLabel,error.localizedDescription)
            }
        } }
    }
    private func observeLanguage(_ info: DeviceInfo?) {
        let state=info.flatMap { MacDeviceDisplayLanguage.observation($0) }
        if let state { language.selectItem(at:state.language=="en" ? 1:0) } else { language.select(nil) }
        language.isEnabled = !languageBusy && languageWrite != nil && state != nil
        UiText.set(languageReceipt,UiText.text(state == nil ? "device_language.unsupported":"device_language.independent"))
    }
    @objc private func changeLanguage() {
        guard !languageBusy,let languageWrite,language.indexOfSelectedItem>=0 else { return }
        let selected=language.indexOfSelectedItem==1 ? "en":"zh-CN"
        languageBusy=true;language.isEnabled=false
        languageWrite(selected) { [weak self] result in DispatchQueue.main.async {
            guard let self else { return }
            switch result {
            case .success(let info):self.languageBusy=false;self.observeLanguage(info);UiText.set(self.languageReceipt,UiText.text("device_language.saved"))
            case .failure:
                guard let read=self.readInfo else { self.languageBusy=false;self.observeLanguage(nil);return }
                read { [weak self] state in DispatchQueue.main.async {
                    guard let self else { return };self.languageBusy=false
                    if case .success(let info)=state { self.observeLanguage(info) } else { self.observeLanguage(nil) }
                    UiText.set(self.languageReceipt,UiText.text("device_language.unconfirmed"))
                } }
            }
        } }
    }
    @objc private func changeBrightness() { let value = Int(brightness.doubleValue.rounded()); let sent=sendBrightness(value);UiText.set(lightLabel,UiText.text(sent ? "display.sent_brightness":"display.usb_not_sent",value)) }
    @objc private func change(_ sender:NSControl) {
        let chosen = Self.selections[mode.indexOfSelectedItem], pages = order.filter { checks[$0]?.state == .on }
        guard !pages.isEmpty else { (sender as? NSButton)?.state = .on; UiText.set(status,UiText.text("display.one_page")); return }
        policy = .init(selectedMode:chosen.1,cycleEnabled:chosen.2,intervalSeconds:[10,15,30,60][interval.indexOfSelectedItem],pages:pages)
        apply(policy); rebuild()
    }
    private func rebuild() {
        rows.arrangedSubviews.forEach { rows.removeArrangedSubview($0); $0.removeFromSuperview() }
        let cycling = mode.indexOfSelectedItem == 0; interval.isEnabled = cycling
        for (i,id) in order.enumerated() {
            guard let check = checks[id] else { continue }; check.removeFromSuperview(); check.isEnabled = cycling
            check.setContentHuggingPriority(.defaultLow,for:.horizontal)
            let up = MacSettingsButton("↑") { [weak self] in self?.move(id,-1) }, down = MacSettingsButton("↓") { [weak self] in self?.move(id,1) }
            up.setAccessibilityLabel(UiText.get("display.up")+check.title); down.setAccessibilityLabel(UiText.get("display.down")+check.title); up.isEnabled = cycling && i > 0; down.isEnabled = cycling && i + 1 < order.count
            let row = MacBridgeSettingsStyle.row([check,up,down]); rows.addArrangedSubview(row); row.widthAnchor.constraint(equalTo:rows.widthAnchor).isActive = true
        }
        UiText.set(status,UiText.text(cycling ? "display.saved_pages":"display.cycle_kept",policy.pages.count))
    }
    private func move(_ id:String,_ delta:Int) { guard let i = order.firstIndex(of:id),order.indices.contains(i+delta) else { return }; order.swapAt(i,i+delta); change(mode) }
}
