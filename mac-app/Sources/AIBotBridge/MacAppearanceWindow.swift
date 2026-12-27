import AppKit
import UniformTypeIdentifiers

/// Presentation keeps stable animation IDs; language refresh never selects or saves.
final class MacAppearanceWindow: NSWindowController {
    let guide: MacPetGuide
    private let animation = NSPopUpButton(), status = MacBridgeSettingsStyle.note("")
    private let ids = ["robot","house","plant","pet","off"]
    private let selectAnimation: (String) -> Void
    init(animation selected:String, pets:MacPetCache = .shared,
         previewClock:@escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime },
         selectAnimation:@escaping (String) -> Void,
         importAnimation:@escaping (String,URL) throws -> Void,
         restore:@escaping (String) throws -> Void, action:@escaping (String) -> Void) {
        self.selectAnimation=selectAnimation
        guide = MacPetGuide(selection:pets.selection, clock:previewClock)
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("appearance.title"),height:650))
        let page=MacBridgeSettingsPage()
        page.heading(UiText.text("appearance.title"))
        guide.add(to:page)
        animation.identifier = .init("appearance-animation")
        animation.addItems(withTitles:ids.map { UiText.get("appearance."+$0) })
        animation.selectItem(at:ids.firstIndex(of:selected) ?? 0)
        animation.target=self;animation.action=#selector(changed)
        UiText.bind(animation,slot:"options") { popup in
            for (index,id) in ["robot","house","plant","pet","off"].enumerated() { popup.item(at:index)?.title=UiText.get("appearance."+id) }
        }
        page.section(UiText.text("appearance.pets"))
        UiText.set(status,UiText.text("appearance.weather_saved"))
        for owner in ["claude","codex"] {
            page.add(MacBridgeSettingsStyle.row([
                MacBridgeSettingsStyle.label(UiText.text("appearance.owner",owner == "claude" ? "Claude":"Codex")),
                NSView(),
                MacSettingsButton(UiText.text("appearance.import")) { [weak self] in
                    let panel=NSOpenPanel();panel.allowedContentTypes=[.png,.jpeg,.bmp,.gif]
                    guard panel.runModal() == .OK,let url=panel.url else { return }
                    do { try importAnimation(owner,url);if let self { self.guide.reload(); UiText.set(self.status,UiText.text("appearance.saved")) } }
                    catch { if let self { UiText.raw(self.status,error.localizedDescription) } }
                },
                MacSettingsButton(UiText.text("appearance.reset")) { [weak self] in
                    do { try restore(owner);if let self { self.guide.reload(); UiText.set(self.status,UiText.text("appearance.restored")) } }
                    catch { if let self { UiText.raw(self.status,error.localizedDescription) } }
                }
            ]))
        }
        animation.widthAnchor.constraint(equalToConstant:220).isActive = true
        page.add(MacBridgeSettingsStyle.row([
            MacBridgeSettingsStyle.label(UiText.text("appearance.weather")), NSView(), animation
        ]))
        page.section(UiText.text("appearance.previews"))
        page.add(MacBridgeSettingsStyle.row([
            MacSettingsButton(UiText.text("appearance.pet_gallery")) { action("gallery") },
            MacSettingsButton(UiText.text("appearance.preview")) { action("preview") },
            MacSettingsButton(UiText.text("appearance.screensaver")) { action("screensaver") }
        ]))
        page.section(UiText.text("appearance.resources"))
        // Long English import actions use independent rows at the existing width.
        for (key,id) in [("appearance.external","external"),("appearance.legacy_pets","legacy-pets"),("appearance.legacy_icons","legacy-icons")] {
            page.add(MacSettingsButton(UiText.text(key)) { action(id) })
        }
        window?.contentView=MacBridgeSettingsShell(body:page,status:status)
    }
    required init?(coder:NSCoder) { fatalError() }
    @objc private func changed() { guard ids.indices.contains(animation.indexOfSelectedItem) else { return };selectAnimation(ids[animation.indexOfSelectedItem]) }
    func open() { MacSettingsControls.open(self); guide.openPreview() }
}

enum MacAboutWindow {
    static func make(version:String?, system:String, open:@escaping (URL) -> Void = { NSWorkspace.shared.open($0) }) -> MacInformationWindow {
        MacInformationWindow(UiText.get("about.title"),titleKey:"about.title",width:540,height:460,actions:[
            MacSettingsButton(UiText.text("about.project")) { open(URL(string:"https://github.com/yaoyouzhong/AI-bot")!) },
            MacSettingsButton(UiText.text("about.help")) { if let url=Bundle.main.url(forResource:"MAC-TAB5-CANDIDATE",withExtension:"md") { open(url) } },
            MacSettingsButton(UiText.text("about.license")) { if let url=Bundle.main.url(forResource:"LICENSE",withExtension:nil) { open(url) } }
        ],content:UiText.text("about.mac_body",version.map { $0 as Any } ?? UiText.text("updates.development"),system),capture:{ "" })
    }
}
