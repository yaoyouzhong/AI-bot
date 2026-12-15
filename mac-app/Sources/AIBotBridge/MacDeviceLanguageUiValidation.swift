import AppKit

private final class MacBadgeBlackReferenceView: NSView {
    override var isFlipped: Bool { true }
    override func draw(_ dirtyRect: NSRect) {
        NSColor.black.setFill(); bounds.fill()
    }
}

@MainActor enum MacDeviceLanguageUiValidation {
    static func run(_ output: URL) throws {
        _=NSApplication.shared;NSApp.setActivationPolicy(.prohibited)
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        UiText.initialize("zh-CN");defer { UiText.apply("zh-CN") }
        var writes=0,controls=0
        var info=DeviceInfo(device:"AI-bot",version:1,ip:"",usbActive:true,bridgeOnline:true,mode:"auto",brightness:70,uptimeMs:1,usbStatusCount:1,lanStatusCount:0,deviceId:"esp8266-aabbccddeeff",displayLanguage:"zh-CN",displayLanguageSupported:true)
        let controller=MacESPDisplayWindow(policy:.init(selectedMode:"auto",cycleEnabled:true,intervalSeconds:15,pages:["codex","claude","weather","stocks","music","system"]),apply:{ _ in controls+=1 },brightness:{ _ in controls+=1;return false },read:{ $0(.success(info)) },languageWrite:{ value,done in writes+=1;info.displayLanguage=value;done(.success(info)) })
        defer { controller.close() }
        func pump(){for _ in 0..<5 { RunLoop.current.run(until:Date().addingTimeInterval(0.01)) }}
        pump();let selector=controller.validationLanguageSelector
        guard selector.isEnabled,selector.indexOfSelectedItem==0 else { throw DeviceAdminError.invalidResponse }
        UiText.apply("en");pump()
        guard writes==0,selector.indexOfSelectedItem==0 else { throw DeviceAdminError.invalidResponse }
        selector.selectItem(at:1);selector.sendAction(selector.action,to:selector.target);pump()
        guard writes==1,controls==0,selector.indexOfSelectedItem==1,info.displayLanguage=="en" else { throw DeviceAdminError.invalidResponse }
        for language in ["en","zh-CN"] {
            UiText.apply(language);pump()
            guard writes==1,controls==0,selector.indexOfSelectedItem==1,let body=controller.window?.contentView else { throw DeviceAdminError.invalidResponse }
            try MacTab5UIValidation.render(body,to:output.appendingPathComponent(language+"-esp-display.png"))
        }
        let now=Date(timeIntervalSince1970:1796774400)
        let weather=WeatherSnapshot(city:"原城市 Raw {0}",condition:"冻毛毛雨",temperature:20,high:25,low:15,humidity:60,weatherCode:57,pm25:nil,airQualityIndex:142,source:"fixture",updatedAt:now,stale:true)
        for mode in ["weather","screensaver"] {
            let view=MacMirrorView(frame:NSRect(x:0,y:0,width:240,height:240))
            var snapshot=MacStatusSnapshot(version:1,time:"00:00:00",epochUtc:1796774400,utcOffsetSeconds:0,capturedAt:now,codex:.init(state:"idle",ageSeconds:nil),claude:.init(state:"idle",ageSeconds:nil),musicPlaying:nil,weather:weather,stocks:nil,systemMetrics:nil,quotas:nil,music:nil)
            snapshot.displayPolicy = .init(selectedMode:mode,cycleEnabled:false,intervalSeconds:15,pages:[mode]);view.capture={ snapshot };view.deviceLanguage={ "en" }
            try MacTab5UIValidation.render(view,to:output.appendingPathComponent("en-mirror-"+mode+".png"))
        }
        // Render the real device mirror for both languages and normal, stale, zero, unknown and
        // count/disabled/error observations. Synthetic values; no CLI or account access.
        let groups:[AntigravityQuotaGroup] = [
            .init(id:"gemini",name:"Gemini Models",windows:[.init(durationSeconds:18000,remainingPercent:94.679,remainingCount:nil,resetAt:now.addingTimeInterval(3600),disabled:false),.init(durationSeconds:604800,remainingPercent:98.67,remainingCount:nil,resetAt:now.addingTimeInterval(86400),disabled:false)]),
            .init(id:"claude_gpt",name:"Claude and GPT Models",windows:[.init(durationSeconds:18000,remainingPercent:nil,remainingCount:17,resetAt:nil,disabled:false),.init(durationSeconds:604800,remainingPercent:nil,remainingCount:nil,resetAt:nil,disabled:true)]),
            .init(id:"gemini_argon",name:"Gemini Argon",windows:[.init(durationSeconds:604800,remainingPercent:nil,remainingCount:nil,resetAt:nil,disabled:nil)])
        ]
        guard MacDisplayPolicy.modes.contains("antigravity"), SerialBridge.displayModes.contains("antigravity"),
              let markURL=MacAppResources.bundle.url(forResource:"GeminiMirrorLogo",withExtension:"png"),
              let data=try? Data(contentsOf:markURL),let mark=NSBitmapImageRep(data:data),mark.pixelsWide==36,mark.pixelsHigh==36,
              let petURL=MacAppResources.bundle.url(forResource:"StarlightPet",withExtension:"png"),
              let petData=try? Data(contentsOf:petURL),let pet=NSBitmapImageRep(data:petData),pet.pixelsWide==112,pet.pixelsHigh==112 else { throw DeviceAdminError.invalidResponse }
        let observations:[(String,AntigravityQuotaSnapshot?)]=[
            ("fresh",.init(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:groups)),
            // Match Windows AntigravityMirrorUiSelfTest's first 240px tile.
            ("paired",.init(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:[
                .init(id:"gemini",name:"Gemini Models",windows:[
                    .init(durationSeconds:18000,remainingPercent:94.679,remainingCount:nil,resetAt:now.addingTimeInterval(7200),disabled:false),
                    .init(durationSeconds:604800,remainingPercent:98.67,remainingCount:nil,resetAt:now.addingTimeInterval(259200),disabled:false)])])),
            ("cached",.init(source:"agy_usage",status:"unavailable",updatedAt:now,stale:true,groups:groups)),
            ("zero",.init(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:[
                .init(id:"gemini",name:"Gemini Models",windows:[.init(durationSeconds:18000,remainingPercent:0,remainingCount:nil,resetAt:now.addingTimeInterval(3600),disabled:false)])])),
            ("count-disabled",.init(source:"agy_usage",status:"ok",updatedAt:now,stale:false,groups:[
                .init(id:"gemini",name:"Gemini Models",windows:[.init(durationSeconds:18000,remainingPercent:nil,remainingCount:17,resetAt:now.addingTimeInterval(3600),disabled:false),.init(durationSeconds:604800,remainingPercent:nil,remainingCount:nil,resetAt:nil,disabled:true)])])),
            ("no-cli",.init(source:"agy_usage",status:"not_installed",updatedAt:nil,stale:true,groups:[])),
            ("unavailable",.init(source:"agy_usage",status:"unavailable",updatedAt:nil,stale:true,groups:[])),
            ("unknown",nil)
        ]
        // Same native rendering and color-management path: compare against a
        // pure black reference at the exact pixel coordinates, not approximate
        // numeric black after PNG's display-profile dithering.
        let blackURL=output.appendingPathComponent("badge-black-reference.png")
        let blackView=MacBadgeBlackReferenceView(frame:NSRect(x:0,y:0,width:240,height:240))
        try MacTab5UIValidation.render(blackView,to:blackURL)
        guard let black=NSBitmapImageRep(data:try Data(contentsOf:blackURL)) else { throw DeviceAdminError.invalidResponse }
        for language in ["en","zh-CN"] { for (name,quota) in observations {
            let view=MacMirrorView(frame:NSRect(x:0,y:0,width:240,height:240))
            let snapshot=MacStatusSnapshot(version:1,time:"00:00:00",epochUtc:1796774400,utcOffsetSeconds:0,capturedAt:now,codex:.init(state:"idle",ageSeconds:nil),claude:.init(state:"idle",ageSeconds:nil),musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:.init(claude:nil,codex:nil,antigravity:quota),music:nil,displayPolicy:.init(selectedMode:"antigravity",cycleEnabled:false,intervalSeconds:15,pages:["antigravity"]))
            view.capture={snapshot};view.deviceLanguage={language}
            let imageURL=output.appendingPathComponent("\(language)-mirror-antigravity-\(name).png")
            try MacTab5UIValidation.render(view,to:imageURL)
            // Check the entire former badge area of the actual AppKit rendering, at any scale.
            guard let decoded=NSBitmapImageRep(data:try Data(contentsOf:imageURL)),
                  decoded.pixelsWide>=240,decoded.pixelsHigh>=240,
                  decoded.pixelsWide==black.pixelsWide,decoded.pixelsHigh==black.pixelsHigh else { throw DeviceAdminError.invalidResponse }
            let sx=Double(decoded.pixelsWide)/240,sy=Double(decoded.pixelsHigh)/240
            // Verify the entire empty badge, the mascot clearance and all
            // eight blank rows separating the panels on the real mirror.
            for (left,right,top,bottom) in [(52,127,28,49),(20,220,166,172),(20,220,193,201)] {
                for y in Int(Double(top)*sy)..<Int(Double(bottom)*sy) {
                    for x in Int(Double(left)*sx)..<Int(Double(right)*sx) {
                        guard let pixel=decoded.colorAt(x:x,y:y)?.usingColorSpace(.sRGB),
                              let expected=black.colorAt(x:x,y:y)?.usingColorSpace(.sRGB),
                              pixel.redComponent==expected.redComponent,pixel.greenComponent==expected.greenComponent,
                              pixel.blueComponent==expected.blueComponent,pixel.alphaComponent==expected.alphaComponent else {
                            throw DeviceAdminError.invalidResponse
                        }
                    }
                }
            }
            // The former text origin must now hold the 36px mark, even offline.
            guard let logo=decoded.colorAt(x:Int(34*sx),y:Int(38*sy))?.usingColorSpace(.sRGB),
                  logo.blueComponent>0.5 else { throw DeviceAdminError.invalidResponse }
            for y in [110,189,218] {
                let x = Int(120*sx), row = Int(Double(y)*sy)
                guard let pixel = decoded.colorAt(x:x,y:row)?.usingColorSpace(.sRGB),
                      let background = black.colorAt(x:x,y:row)?.usingColorSpace(.sRGB),
                      pixel != background else { throw DeviceAdminError.invalidResponse }
            }
        } }
        print("DEVICE_LANGUAGE_NATIVE_UI_OK isolated; outer language preserves device selection; one write; zero controls; native mirror renders")
    }
}
