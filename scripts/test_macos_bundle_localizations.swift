import AppKit
import Foundation
import Darwin

// Resource-only .app fixture: never launches the app or asks a permission.
let args=CommandLine.arguments
let app=URL(fileURLWithPath:args[1]), expectedURL=URL(fileURLWithPath:args[2]), language=args[3], output=URL(fileURLWithPath:args[4]), context=args[5]
let tables=try JSONSerialization.jsonObject(with:Data(contentsOf:expectedURL)) as! [String:[String:String]]
let expected=tables[language]!
let bundle=Bundle(url:app), localized=bundle?.localizedInfoDictionary
func encoded(_ value:Any?)->Any { value ?? NSNull() }
var rows:[[String:Any]]=[]
var matched=0
for key in expected.keys.sorted() {
    let infoValue=localized?[key], objectValue=bundle?.object(forInfoDictionaryKey:key)
    let exact=infoValue as? String == expected[key] && objectValue as? String == expected[key]
    if exact { matched += 1 }
    rows.append(["key":key,"expected":expected[key]!,"localizedInfoValue":encoded(infoValue),
                 "objectValue":encoded(objectValue),"bothMatch":exact])
}
let apple=language=="zh-CN" ? "zh-Hans":"en"
let metadataMatches=bundle?.developmentLocalization=="zh-Hans" && Set(bundle?.localizations ?? [])==Set(["zh-Hans","en"]) && localized != nil
let rootMatches=bundle?.bundleURL.resolvingSymlinksInPath().standardizedFileURL==app.resolvingSymlinksInPath().standardizedFileURL
let hostInfo=Bundle.main.infoDictionary ?? [:]
let hostMatches=context=="original-host" || (hostInfo["CFBundleAllowMixedLocalizations"] as? Bool==true &&
    hostInfo["CFBundleDevelopmentRegion"] as? String=="zh-Hans" &&
    Set(hostInfo["CFBundleLocalizations"] as? [String] ?? [])==Set(["zh-Hans","en"]))
let passed=metadataMatches && rootMatches && hostMatches && bundle?.preferredLocalizations.first==apple && matched==expected.count
var result:[String:Any] = ["result":passed ? "MAC_PERMISSION_PURPOSE_LOOKUP_OK":"MAC_PERMISSION_PURPOSE_LOOKUP_FAILED",
    "context":context,"language":language,"keys":expected.count,"matchedBothAPIs":matched,"values":rows,
    "bundlePath":encoded(bundle?.bundlePath),"development":encoded(bundle?.developmentLocalization),
    "localizations":bundle?.localizations ?? [],"preferred":bundle?.preferredLocalizations ?? [],
    "selectedResourcePath":encoded(bundle?.url(forResource:"InfoPlist",withExtension:"strings")?.path),
    "mainLocalizations":Bundle.main.localizations,"mainPreferred":Bundle.main.preferredLocalizations,
    "mainDevelopment":encoded(Bundle.main.developmentLocalization),
    "mainAllowsMixed":encoded(hostInfo["CFBundleAllowMixedLocalizations"]),
    "processLanguageArguments":Array(args.suffix(2)),"rootMatches":rootMatches,"metadataMatches":metadataMatches,
    "hostMetadataMatches":hostMatches,"resourceOnlyApp":true,"signed":false,"installed":false,
    "permissionRequests":0,"rendered":false]
func saveResult() throws {
    let data=try JSONSerialization.data(withJSONObject:result,options:[.sortedKeys,.prettyPrinted])
    try data.write(to:output.appendingPathComponent(language+"-"+context+"-lookup.json"))
}
func printResult() throws {
    let data=try JSONSerialization.data(withJSONObject:result,options:[.sortedKeys])
    FileHandle.standardOutput.write(data);FileHandle.standardOutput.write(Data([10]))
}
// Record every actual value before returning failure, even when no image exists.
try saveResult()
if !passed || context=="original-host" {
    if context=="original-host" { result["result"]="MAC_PERMISSION_PURPOSE_BASELINE_DIAGNOSTICS";try saveResult() }
    try printResult();exit(passed ? 0:1)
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
    let actual=localized![key] as! String
    let text=NSTextField(wrappingLabelWithString:actual);text.font=font;text.lineBreakMode = .byWordWrapping
    let measured=(actual as NSString).boundingRect(with:NSSize(width:width-margin*2-4,height:10000),options:[.usesLineFragmentOrigin,.usesFontLeading],attributes:[.font:font]).height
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
result["rendered"]=true;try saveResult();try printResult()
