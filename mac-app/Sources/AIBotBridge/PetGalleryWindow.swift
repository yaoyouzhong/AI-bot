import AppKit
import Foundation
import ImageIO

struct MacGalleryPet: Decodable { let slug:String; let displayName:String; let spritesheetUrl:URL }
struct MacGalleryMotion {
    let label:String;let row:Int;let count:Int;let duration:Int
    static let all:[MacGalleryMotion] = [
        .init(label:"待机",row:0,count:6,duration:1100),.init(label:"右跑",row:1,count:8,duration:1060),.init(label:"左跑",row:2,count:8,duration:1060),
        .init(label:"挥手",row:3,count:4,duration:700),.init(label:"跳跃",row:4,count:5,duration:840),.init(label:"失败",row:5,count:8,duration:1220),
        .init(label:"等待",row:6,count:6,duration:1010),.init(label:"原地跑",row:7,count:6,duration:820),.init(label:"思考",row:8,count:6,duration:1030)]
}
final class MacGalleryService: NSObject, URLSessionTaskDelegate {
    static let shared=MacGalleryService()
    private lazy var session=URLSession(configuration:.ephemeral,delegate:self,delegateQueue:nil)
    func urlSession(_ session:URLSession,task:URLSessionTask,willPerformHTTPRedirection response:HTTPURLResponse,newRequest request:URLRequest,completionHandler:@escaping(URLRequest?)->Void) {completionHandler(nil)}
    static func allowed(_ url:URL)->Bool {url.scheme=="https" && url.host=="assets.petdex.dev" && (url.port==nil || url.port==443) && url.user==nil && url.password==nil}
    func fetch(_ url:URL,limit:Int) async throws -> Data {
        guard Self.allowed(url) else {throw MacPetAssetError.decodeFailed}
        let (bytes,response)=try await session.bytes(for:URLRequest(url:url,timeoutInterval:45))
        guard (response as? HTTPURLResponse)?.statusCode==200,response.expectedContentLength<=Int64(limit) else {throw MacPetAssetError.decodeFailed}
        var result=Data()
        for try await byte in bytes {try Task.checkCancellation();guard result.count<limit else {throw MacPetAssetError.invalidFile};result.append(byte)}
        return result
    }
    func list() async throws -> [MacGalleryPet] {
        struct Manifest:Decodable {let pets:[MacGalleryPet]}
        let cache=FileManager.default.urls(for:.cachesDirectory,in:.userDomainMask)[0].appendingPathComponent("AI-bot-petdex.json")
        do {
            let data=try await fetch(URL(string:"https://assets.petdex.dev/manifests/petdex-v1.json")!,limit:8*1024*1024)
            let pets=try JSONDecoder().decode(Manifest.self,from:data).pets.filter{Self.allowed($0.spritesheetUrl)}
            guard !pets.isEmpty else {throw MacPetAssetError.decodeFailed}
            try? data.write(to:cache,options:.atomic);return pets
        } catch {
            if Task.isCancelled {throw CancellationError()}
            let data=try Data(contentsOf:cache);guard data.count<=8*1024*1024 else {throw MacPetAssetError.invalidFile}
            return try JSONDecoder().decode(Manifest.self,from:data).pets.filter{Self.allowed($0.spritesheetUrl)}
        }
    }
    func sheet(_ pet:MacGalleryPet) async throws -> CGImage {
        let data=try await fetch(pet.spritesheetUrl,limit:20*1024*1024)
        guard let source=CGImageSourceCreateWithData(data as CFData,nil),let image=CGImageSourceCreateImageAtIndex(source,0,nil),
              image.width==1536,[1872,2288].contains(image.height) else {throw MacPetAssetError.decodeFailed}
        return image
    }
    static func animate(_ image:CGImage,motion:MacGalleryMotion,owner:String) throws -> MacPetAnimation {
        let width=owner=="claude" ? 111:120
        var frames:[Data]=[]
        for index in 0..<motion.count {
            guard let crop=image.cropping(to:CGRect(x:index*192,y:motion.row*208,width:192,height:208)),
                  let pixels=MacRgb565Renderer.renderImage(crop,width:width,height:120) else {throw MacPetAssetError.renderFailed}
            frames.append(pixels)
        }
        return MacPetAnimation(width:width,height:120,delays:Array(repeating:max(50,motion.duration/motion.count/10*10),count:motion.count),frames:frames)
    }
}

final class MacPetGalleryWindow: NSWindowController, NSTableViewDataSource, NSTableViewDelegate, NSSearchFieldDelegate, NSWindowDelegate {
    private let search=NSSearchField(), table=NSTableView(), preview=NSImageView(), roleSelector=NSPopUpButton(), motion=NSPopUpButton()
    private let status=MacBridgeSettingsStyle.note(UiText.text("petgallery.loading"))
    private let apply=MacSettingsButton(UiText.text("petgallery.apply")) {}
    private var all:[MacGalleryPet]=[], filtered:[MacGalleryPet]=[], animation:MacPetAnimation?
    private var work:Task<Void,Never>?, loadWork:Task<Void,Never>?, timer:Timer?
    private var generation=0, started=Date()
    private var cachedSlug:String?,cachedImage:CGImage?
    private let selectPage:(String)->Void
    init(selectPage:@escaping(String)->Void) {
        self.selectPage=selectPage
        let window = MacBridgeSettingsStyle.window(UiText.text("petgallery.title"), width: 800, height: 660, minimumHeight: 500)
        super.init(window: window); window.delegate = self
        let page = MacBridgeSettingsPage()
        window.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [apply])
        page.heading(UiText.text("petgallery.title"), subtitle: UiText.text("petgallery.subtitle"))
        UiText.placeholder(search,"petgallery.search"); search.delegate = self; page.add(search)
        table.addTableColumn(NSTableColumn(identifier: NSUserInterfaceItemIdentifier("pet")))
        table.headerView = nil; table.dataSource = self; table.delegate = self; table.rowHeight = 28
        table.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        let scroll = NSScrollView(); scroll.documentView = table; scroll.hasVerticalScroller = true; scroll.borderType = .bezelBorder
        let editor = NSStackView(); editor.orientation = .vertical; editor.alignment = .leading; editor.spacing = 16
        editor.addArrangedSubview(MacBridgeSettingsStyle.label(UiText.text("petgallery.preview"), size: 15, weight: .semibold))
        preview.imageScaling = .scaleNone; preview.wantsLayer = true; preview.layer?.backgroundColor = NSColor.black.cgColor
        editor.addArrangedSubview(preview); preview.heightAnchor.constraint(equalToConstant: 180).isActive = true
        preview.widthAnchor.constraint(equalTo: editor.widthAnchor).isActive = true
        roleSelector.addItems(withTitles: ["Claude", "Codex"]); motion.addItems(withTitles: MacGalleryMotion.all.map { UiText.get("petgallery.motion."+String($0.row)) });UiText.bind(motion,slot:"options") { popup in for (index,value) in MacGalleryMotion.all.enumerated() { popup.item(at:index)?.title=UiText.get("petgallery.motion."+String(value.row)) } }; motion.selectItem(at: 7)
        roleSelector.target = self; roleSelector.action = #selector(selectionChanged)
        motion.target = self; motion.action = #selector(selectionChanged)
        for (key, control) in [("petgallery.owner", roleSelector), ("petgallery.motion", motion)] {
            editor.addArrangedSubview(MacBridgeSettingsStyle.label(UiText.text(key))); editor.addArrangedSubview(control)
            control.widthAnchor.constraint(equalTo: editor.widthAnchor).isActive = true
        }
        let columns = NSStackView(views: [scroll, editor]); columns.spacing = 24; columns.distribution = .fillEqually; columns.alignment = .top
        scroll.heightAnchor.constraint(equalTo: editor.heightAnchor).isActive = true; page.add(columns)
        apply.target = self; apply.action = #selector(save); apply.isEnabled = false
        page.add(MacBridgeSettingsStyle.note(UiText.text("petgallery.local")))

    }
    required init?(coder:NSCoder) {fatalError("init(coder:) unsupported")}
    func open() {
        showWindow(nil);window?.center();NSApp.activate(ignoringOtherApps:true)
        timer?.invalidate();timer=Timer.scheduledTimer(withTimeInterval:0.04,repeats:true){[weak self] _ in self?.paint()}
        guard all.isEmpty else {return}
        loadWork?.cancel();loadWork=Task {@MainActor [weak self] in
            guard let self else {return}
            do {let pets=try await MacGalleryService.shared.list();try Task.checkCancellation();self.all=pets.sorted{$0.displayName.localizedCaseInsensitiveCompare($1.displayName) == .orderedAscending};self.filter();UiText.set(self.status,UiText.text("petgallery.count",pets.count))}
            catch {if !Task.isCancelled {UiText.set(self.status,UiText.text("petgallery.list_failed",error.localizedDescription))}}
        }
    }
    func windowWillClose(_ notification:Notification) {work?.cancel();loadWork?.cancel();timer?.invalidate();generation+=1}
    func numberOfRows(in tableView:NSTableView)->Int {filtered.count}
    func tableView(_ tableView:NSTableView,viewFor tableColumn:NSTableColumn?,row:Int)->NSView? {NSTextField(labelWithString:"\(filtered[row].displayName)（\(filtered[row].slug)）")}
    func tableViewSelectionDidChange(_ notification:Notification) {selectionChanged()}
    func controlTextDidChange(_ obj:Notification) {filter()}
    private func filter() {let q=search.stringValue;filtered=all.filter{q.isEmpty || $0.slug.localizedCaseInsensitiveContains(q) || $0.displayName.localizedCaseInsensitiveContains(q)};table.reloadData();selectionChanged()}
    @objc private func selectionChanged() {
        generation+=1;let current=generation;work?.cancel();animation=nil;apply.isEnabled=false;preview.image=nil
        guard filtered.indices.contains(table.selectedRow) else {return}
        let pet=filtered[table.selectedRow],selectedOwner=roleSelector.indexOfSelectedItem==0 ? "claude":"codex",selectedMotion=MacGalleryMotion.all[motion.indexOfSelectedItem]
        work=Task {@MainActor [weak self] in
            guard let self else {return}
            do {
                let image:CGImage
                if self.cachedSlug==pet.slug,let cached=self.cachedImage {image=cached} else {image=try await MacGalleryService.shared.sheet(pet)}
                try Task.checkCancellation();guard self.generation==current else {return}
                self.cachedSlug=pet.slug;self.cachedImage=image;self.animation=try MacGalleryService.animate(image,motion:selectedMotion,owner:selectedOwner);self.started=Date();self.apply.isEnabled=true;self.paint();UiText.set(self.status,UiText.text("petgallery.selection",pet.displayName,UiText.text("petgallery.motion."+String(selectedMotion.row)),selectedOwner))
            } catch {if !Task.isCancelled && self.generation==current {UiText.set(self.status,UiText.text("petgallery.preview_failed",error.localizedDescription))}}
        }
    }
    private func paint() {preview.image=animation?.image(milliseconds:Int(Date().timeIntervalSince(started)*1000))}
    @objc private func save() {
        guard let animation else {return};let role=roleSelector.indexOfSelectedItem==0 ? "claude":"codex"
        do {try MacPetCache.shared.select(role,data:animation.encode());selectPage(role);UiText.set(status,UiText.text("petgallery.saved_mac",role))}
        catch {UiText.set(status,UiText.text("petgallery.save_failed",error.localizedDescription))}
    }
}
