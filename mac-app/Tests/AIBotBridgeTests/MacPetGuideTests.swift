import AppKit
import XCTest
@testable import AIBotBridge

final class MacPetGuideTests: XCTestCase {
    func testSourceFrameDelays() throws {
        let pixels = Data(repeating:0,count:112*112*2)
        let example = MacPetAnimation(width:112,height:112,delays:[80,210,35],frames:[pixels,pixels,pixels])
        let pet = try MacPetAnimation(data:example.encode())
        XCTAssertEqual([-1,0,79,80,289,290,324,325,405].map(pet.frameIndex), [0,0,0,1,1,2,2,0,1])
    }

    @MainActor func testPlaybackIconFollowsLanguageAndAction() {
        _ = NSApplication.shared
        let original = UiText.language
        defer { UiText.apply(original) }
        let guide = MacPetGuide(selection:{ _ in nil })
        if guide.paused { guide.pause.performClick(nil) }
        func check(_ action: String) {
            XCTAssertEqual(guide.pause.title, action)
            XCTAssertEqual(guide.pause.image?.accessibilityDescription, action)
        }
        UiText.apply("zh-CN")
        check("暂停")
        guide.pause.performClick(nil)
        check("继续")
        UiText.apply("en")
        check("Resume")
        guide.pause.performClick(nil)
        check("Pause")
        UiText.apply("zh-CN")
        check("暂停")
    }

    @MainActor func testAppearanceSelected() throws { try exercise(useAssets:true) }
    @MainActor func testAppearanceByteSprout() throws { try exercise(useAssets:false) }

    @MainActor private func exercise(useAssets:Bool) throws {
        _ = NSApplication.shared
        let env = ProcessInfo.processInfo.environment
        let locale = UiText.language
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:dir,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:dir); UiText.apply(locale) }
        let pets = MacPetCache(directory:dir)
        if useAssets {
            if let folder = env["AIBOT_PET_GUIDE_FIXTURE"] {
                for name in ["codex-selected.apet","claude-default.apet"] {
                    try FileManager.default.copyItem(at:URL(fileURLWithPath:folder).appendingPathComponent(name),
                                                     to:dir.appendingPathComponent(name))
                }
            } else {
                let selected = try XCTUnwrap(MacByteSprout.animation).encode()
                try pets.select("codex",data:selected)
                try selected.write(to:dir.appendingPathComponent("claude-default.apet"))
            }
        }
        func files() throws -> [String:Data] {
            let urls = try FileManager.default.contentsOfDirectory(at:dir,includingPropertiesForKeys:nil)
            return try Dictionary(uniqueKeysWithValues:urls.map { ($0.lastPathComponent,try Data(contentsOf:$0)) })
        }
        let before = try files()
        let keys = ["weather_animation","display_mode","display_cycle_enabled","display_cycle_pages",
                    "display_cycle_interval_seconds","brightness","esp_brightness"]
        func settings() -> NSDictionary {
            UserDefaults.standard.dictionaryRepresentation().filter { keys.contains($0.key) } as NSDictionary
        }
        let initial = settings(), anchor = MacDisplayPolicy.cycleAnchor
        var now = 0.0, actions = 0
        let controller = MacAppearanceWindow(animation:"plant",pets:pets,previewClock:{ now },
            selectAnimation:{ _ in actions += 1 },importAnimation:{ _,_ in actions += 1 },
            restore:{ _ in actions += 1 },action:{ _ in actions += 1 })
        let win = try XCTUnwrap(controller.window), view = try XCTUnwrap(win.contentView)
        let guide = controller.guide
        win.appearance = NSAppearance(named:.aqua)
        win.setFrameOrigin(NSPoint(x:-20000,y:-20000))
        win.orderFront(nil)
        defer { win.close() }
        let page = try XCTUnwrap(view.subviews.compactMap { $0 as? MacBridgeSettingsPage }.first)
        let document = try XCTUnwrap(page.documentView)
        func descendants(_ node:NSView) -> [NSView] { [node]+node.subviews.flatMap(descendants) }
        let popup = try XCTUnwrap(descendants(page).compactMap { $0 as? NSPopUpButton }.first)
        func layout() {
            view.layoutSubtreeIfNeeded()
            page.fitDocument()
            view.layoutSubtreeIfNeeded()
            page.fitDocument()
        }
        func snapshot(_ node:NSView, _ name:String? = nil) throws -> NSBitmapImageRep {
            layout()
            let bitmap = try XCTUnwrap(node.bitmapImageRepForCachingDisplay(in:node.bounds))
            node.cacheDisplay(in:node.bounds,to:bitmap)
            if let out = env["AIBOT_PET_GUIDE_PREVIEWS"], let name {
                let url = URL(fileURLWithPath:out).appendingPathComponent((useAssets ? "selected-" : "fallback-")+name+".png")
                try MacTab5UIValidation.render(node,to:url)
            }
            return bitmap
        }
        func slot(_ image:NSBitmapImageRep,_ index:Int) throws -> Data {
            let cg = try XCTUnwrap(image.cgImage)
            let width = cg.width/3
            let rect = CGRect(x:index*width,y:0,width:width,height:cg.height*77/100)
            return try XCTUnwrap(NSBitmapImageRep(cgImage:try XCTUnwrap(cg.cropping(to:rect)))
                .representation(using:.png,properties:[:]))
        }
        func choose(_ index:Int) {
            guide.choices.selectedSegment = index
            XCTAssertTrue(guide.choices.sendAction(guide.choices.action,to:guide.choices.target))
            XCTAssertEqual(guide.pose.rawValue,index)
            XCTAssertNotNil(guide.choices.image(forSegment:index))
        }
        layout()
        guide.openPreview()
        if guide.paused { guide.pause.performClick(nil) }
        XCTAssertTrue(guide.playing)
        let normal = view.bounds.size
        XCTAssertEqual(normal,NSSize(width:680,height:650))
        for lang in ["zh-CN","en"] {
            UiText.apply(lang)
            win.setContentSize(normal)
            layout()
            for i in 0..<3 {
                choose(i)
                let a = try snapshot(guide)
                now += i == 1 ? 0.45 : 0.5
                let b = try snapshot(guide)
                for j in 0..<3 {
                    XCTAssertNotEqual(try slot(a,j),try slot(b,j),"No motion, pose \(i), column \(j)")
                }
                _ = try snapshot(view,"\(lang)-\(guide.pose)")
                XCTAssertEqual(guide.loadedCount,useAssets ? 2:0)
            }
            guide.pause.performClick(nil)
            XCTAssertTrue(guide.paused && !guide.playing)
            let frozen = guide.milliseconds
            now += 10
            XCTAssertEqual(guide.milliseconds,frozen)
            win.setContentSize(win.contentMinSize)
            layout()
            _ = try snapshot(view,"\(lang)-narrow")
            XCTAssertFalse(page.hasHorizontalScroller)
            XCTAssertLessThanOrEqual(document.frame.width,page.contentSize.width+0.5)
            XCTAssertGreaterThan(document.frame.height,page.contentSize.height)
            for item in descendants(document) where item is NSButton || item === guide || item === guide.choices {
                let rect = item.convert(item.bounds,to:document)
                XCTAssertGreaterThanOrEqual(rect.minX,-0.5)
                XCTAssertLessThanOrEqual(rect.maxX,document.bounds.width+0.5)
                if let button = item as? NSButton, !(button is NSPopUpButton) {
                    XCTAssertGreaterThanOrEqual(button.bounds.width+1,button.intrinsicContentSize.width,button.title)
                }
            }
            XCTAssertGreaterThan(guide.choices.bounds.width,400)
            // Auto Layout aligns the bezel, excluding any native focus-ring margins.
            let row = try XCTUnwrap(guide.pause.superview)
            let pause = guide.pause.alignmentRect(forFrame: guide.pause.frame)
            let choices = guide.choices.convert(guide.choices.alignmentRect(forFrame: guide.choices.bounds), to: row)
            XCTAssertEqual(pause.maxX, row.bounds.maxX, accuracy: 2)
            XCTAssertEqual(pause.minX - choices.maxX, 12, accuracy: 2)
            for i in 0..<3 {
                let label = try XCTUnwrap(guide.choices.label(forSegment:i))
                XCTAssertFalse(label.contains("appearance."))
                let width = (label as NSString).size(withAttributes:[.font:NSFont.systemFont(ofSize:13)]).width
                XCTAssertGreaterThanOrEqual(guide.choices.frame.width/3,width+16)
            }
            XCTAssertEqual(guide.pause.title,lang == "en" ? "Resume":"继续")
            let key = try XCTUnwrap(NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:[],timestamp:0,
                windowNumber:win.windowNumber,context:nil,characters:"",charactersIgnoringModifiers:"",isARepeat:false,keyCode:123))
            guide.choices.keyDown(with:key)
            XCTAssertEqual(guide.pose,.working)
            XCTAssertTrue(guide.paused)
            guide.pause.performClick(nil)
            XCTAssertTrue(guide.playing)
        }
        win.appearance = NSAppearance(named:.darkAqua)
        _ = try snapshot(view,"en-dark")
        win.appearance = NSAppearance(named:.aqua)
        guide.isHidden = true
        XCTAssertFalse(guide.playing)
        now += 30
        guide.isHidden = false
        XCTAssertTrue(guide.playing)
        XCTAssertEqual(guide.milliseconds,0)
        page.contentView.scroll(to:NSPoint(x:0,y:document.bounds.height-page.contentSize.height))
        page.reflectScrolledClipView(page.contentView)
        _ = try snapshot(view,"en-bottom")
        if guide.visibleRect.isEmpty { XCTAssertFalse(guide.playing) }
        page.contentView.scroll(to:.zero)
        page.reflectScrolledClipView(page.contentView)
        win.orderOut(nil)
        RunLoop.current.run(until:Date().addingTimeInterval(0.08))
        XCTAssertFalse(guide.playing)
        win.orderFront(nil)
        guide.openPreview()
        XCTAssertTrue(guide.playing)
        _ = try snapshot(guide)
        win.close()
        XCTAssertFalse(guide.playing)
        XCTAssertEqual(guide.loadedCount,0)
        XCTAssertEqual(actions,0)
        XCTAssertEqual(popup.indexOfSelectedItem,2)
        XCTAssertEqual(try files(),before)
        XCTAssertEqual(MacDisplayPolicy.cycleAnchor,anchor)
        XCTAssertEqual(settings(),initial)
    }
}
