import AppKit
import Foundation

// Resource-only .app fixture: never launches the app or asks a permission.
let args=CommandLine.arguments
let app=URL(fileURLWithPath:args[1]), expectedURL=URL(fileURLWithPath:args[2]), language=args[3], output=URL(fileURLWithPath:args[4])
let tables=try JSONSerialization.jsonObject(with:Data(contentsOf:expectedURL)) as! [String:[String:String]]
let expected=tables[language]!
guard let bundle=Bundle(url:app),bundle.developmentLocalization=="zh-Hans",
      Set(bundle.localizations)==Set(["zh-Hans","en"]),
      let localized=bundle.localizedInfoDictionary else { fatalError("Missing root-bundle localization") }
for (key,value) in expected {
    guard localized[key] as? String == value,bundle.object(forInfoDictionaryKey:key) as? String == value else {
        fatalError("Root bundle lookup did not use explicit process language: \(language) \(key)")
    }
}
final class ResourceView:NSView {
    override var isFlipped:Bool { true }
    override func draw(_ dirtyRect:NSRect){NSColor.windowBackgroundColor.setFill();bounds.fill()}
}
_ = NSApplication.shared;NSApp.setActivationPolicy(.prohibited)
let width:CGFloat=720, margin:CGFloat=24, font=NSFont.systemFont(ofSize:13)
let canvas=ResourceView(frame:NSRect(x:0,y:0,width:width,height:900))
let title=NSTextField(labelWithString:language=="en" ? "Permission-purpose resource preview":"权限用途说明资源预览")
title.font = .systemFont(ofSize:19,weight:.semibold);title.frame=NSRect(x:margin,y:24,width:width-margin*2,height:28);canvas.addSubview(title)
let note=NSTextField(wrappingLabelWithString:language=="en" ? "Read from the unsigned resource-only app bundle. This is not a system authorization dialog.":"从未签名的纯资源应用包读取；此图不是系统授权弹窗。")
note.font=font;note.textColor = .secondaryLabelColor;note.frame=NSRect(x:margin,y:58,width:width-margin*2,height:40);canvas.addSubview(note)
var y:CGFloat=108
for key in expected.keys.sorted() {
    let label=NSTextField(labelWithString:key);label.font = .monospacedSystemFont(ofSize:11,weight:.medium);label.frame=NSRect(x:margin,y:y,width:width-margin*2,height:18);canvas.addSubview(label);y += 21
    let text=NSTextField(wrappingLabelWithString:expected[key]!);text.font=font;text.lineBreakMode = .byWordWrapping
    let measured=(expected[key]! as NSString).boundingRect(with:NSSize(width:width-margin*2-4,height:10000),options:[.usesLineFragmentOrigin,.usesFontLeading],attributes:[.font:font]).height
    text.frame=NSRect(x:margin,y:y,width:width-margin*2,height:ceil(measured)+8);canvas.addSubview(text);y += text.frame.height+16
}
canvas.setFrameSize(NSSize(width:width,height:y+12))
let window=NSWindow(contentRect:NSRect(x:-20000,y:-20000,width:width,height:canvas.frame.height),styleMask:[.titled],backing:.buffered,defer:false)
window.isReleasedWhenClosed=false
window.appearance=NSAppearance(named:.aqua);window.contentView=canvas;window.orderFront(nil);canvas.layoutSubtreeIfNeeded()
guard let bitmap=canvas.bitmapImageRepForCachingDisplay(in:canvas.bounds) else { fatalError("Missing native resource bitmap") }
canvas.cacheDisplay(in:canvas.bounds,to:bitmap)
try bitmap.representation(using:.png,properties:[:])!.write(to:output.appendingPathComponent(language+"-permission-purposes.png"))
window.close()
let result:[String:Any] = ["result":"MAC_PERMISSION_PURPOSE_LOOKUP_OK","language":language,"keys":expected.count,"preferred":bundle.preferredLocalizations,"resourceOnlyApp":true,"signed":false,"installed":false,"permissionRequests":0,"rendered":true]
print(String(data:try JSONSerialization.data(withJSONObject:result,options:[.sortedKeys]),encoding:.utf8)!)
