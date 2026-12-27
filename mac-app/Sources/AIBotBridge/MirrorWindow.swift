import AppKit

struct MacDisplayPolicy: Codable {
    var selectedMode:String
    var cycleEnabled:Bool
    var intervalSeconds:Int
    var pages:[String]
    var cycleStartedAt:Int64? = nil
    static var cycleAnchor=Int64(Date().timeIntervalSince1970)
    static func displayCodexState(_ input: ToolState, epoch: Int64) -> ToolState {
        var result = input
        if result.completionActive, epoch >= result.completionAt, epoch - result.completionAt >= 12 { result.completionActive = false }
        return result
    }
    static let pageLabels = [("claude","Claude"),("codex","Codex"),("dual","Claude + Codex 额度"),("antigravity","Gemini"),("domestic_alibaba","阿里云"),("domestic_kimi","Kimi"),("domestic_minimax","MiniMax"),("domestic_deepseek","DeepSeek"),("domestic_zhipu","智谱 GLM"),("domestic_stepfun","阶跃星辰余额"),("domestic_baidu","千帆模型资源包"),("domestic_xiaomi","小米 MiMo"),("system","系统监控"),("music","音乐播放"),("stocks","股票行情"),("weather","天气时钟"),("pet","桌宠")]
    static let modes = pageLabels.map(\.0)
    static func restoreCycleDefault(defaults: UserDefaults = .standard) {
        defaults.set("auto", forKey:"display_mode")
        defaults.set(true, forKey:"display_cycle_enabled")
    }
    static func load(selected:String?=nil)->MacDisplayPolicy {
        let defaults=UserDefaults.standard
        let pages=(defaults.stringArray(forKey:"display_cycle_pages") ?? ["codex","claude","weather","stocks"]).filter{modes.contains($0)}
        let interval=defaults.integer(forKey:"display_cycle_interval_seconds")
        return .init(selectedMode:selected ?? defaults.string(forKey:"display_mode") ?? "auto",cycleEnabled:defaults.object(forKey:"display_cycle_enabled")==nil || defaults.bool(forKey:"display_cycle_enabled"),intervalSeconds:[10,15,30,60].contains(interval) ? interval:15,pages:pages.isEmpty ? ["codex"]:pages,cycleStartedAt:cycleAnchor)
    }
    func resolve(_ s:MacStatusSnapshot)->String {
        if selectedMode != "auto" {return selectedMode}
        if s.domesticActivity?.needsInput == true {return "activity"}
        if s.claude.needsInput && s.codex.needsInput, let app=s.followApp,["claude","codex"].contains(app) {return app}
        if s.codex.needsInput {return "codex"};if s.claude.needsInput {return "claude"};if s.codex.completionActive {return "codex"}
        if s.gemini?.completionActive == true && s.gemini?.state != "offline" { return "pet" }
        if cycleEnabled && !pages.isEmpty {return pages[Int(max(0,s.epochUtc-(cycleStartedAt ?? 0))/Int64(max(1,intervalSeconds)) % Int64(pages.count))]}
        if s.music?.playing==true {return "music"}
        if s.domesticActivity?.state == "working" {return "activity"}
        if s.gemini?.state == "working", s.codex.state != "working", s.claude.state != "working" { return "pet" }
        if let app=s.followApp,["claude","codex"].contains(app) {return app}
        let codexWorking=s.codex.state=="working",claudeWorking=s.claude.state=="working"
        if codexWorking != claudeWorking {return codexWorking ? "codex":"claude"}
        return max(0,s.epochUtc-(cycleStartedAt ?? 0))/Int64(codexWorking ? 2:6)%2==0 ? "claude":"codex"
    }
}

// Small-screen Gemini page only. Match the device's normalized quota kinds,
// including the absence of a reliable subscription-plan name.
struct MacGeminiMirrorPresentation {
    struct Window {
        enum Kind: Equatable { case unknown, disabled, percent(Double), count(Double) }
        let kind: Kind
        let resetAt: Date?
        init(_ window: AntigravityQuotaWindow? = nil) {
            resetAt = window?.resetAt
            guard let window else { kind = .unknown; return }
            if window.disabled == true { kind = .disabled }
            else if let p=window.remainingPercent, window.remainingCount == nil, p.isFinite, (0...100).contains(p) { kind = .percent(p) }
            else if let c=window.remainingCount, window.remainingPercent == nil, c.isFinite, c>=0 { kind = .count(c) }
            else { kind = .unknown }
        }
        var hasValue: Bool {
            switch kind { case .percent, .count: return true; default: return false }
        }
        var amount: String {
            switch kind {
            case .percent(let p): return "\(Int(p+0.5))%"
            case .count(let c): return String(format:"%.10g#",locale:Locale(identifier:"en_US_POSIX"),c)
            case .disabled: return "Off"
            case .unknown: return "--"
            }
        }
        var compactAmount: String {
            if case .count(let c)=kind { return String(format:"%.3g#",locale:Locale(identifier:"en_US_POSIX"),c) }
            return amount
        }
        func pixels(_ width: Int) -> Int {
            guard case .percent(let p)=kind else { return 0 }
            return Int(p*Double(width)/100)
        }
        func countdownMinutes(_ epoch: Int64) -> Int64? {
            guard hasValue, epoch>0, epoch<=Int64(UInt32.max), let at=resetAt,
                  let reset=Int64(exactly:at.timeIntervalSince1970.rounded(.towardZero)), reset>0 else { return nil }
            let remaining=max(0,reset-epoch)
            return remaining/60+(remaining%60 == 0 ? 0:1)
        }
        func countdown(_ epoch: Int64) -> String {
            guard let minutes=countdownMinutes(epoch) else { return "--" }
            if minutes>=1440 { return "\(minutes/1440)d \(minutes%1440/60)h" }
            if minutes>=60 { return "\(minutes/60)h \(minutes%60)m" }
            return "\(minutes)m"
        }
    }
    let five: Window
    let weekly: Window
    let status: String
    let cached: Bool
    // The two bars still show remaining quota, even when Weekly is absent.
    var ringPixels: Int {
        guard case .percent(let p)=weekly.kind else { return 0 }
        return Int((100-p)*928/100)
    }
    init(_ snapshot: AntigravityQuotaSnapshot?, english: Bool) {
        func L(_ zh: String,_ en: String)->String { english ? en : zh }
        let supported=["ok","not_installed","unsupported_version","unavailable","unsupported_format"]
        let sample=snapshot.flatMap { $0.source=="agy_usage" && supported.contains($0.status) ? $0:nil }
        let groups=sample?.groups ?? []
        // Mirror the device parser: duplicate groups/windows, excessive groups
        // or conflicting quota kinds cannot become a displayable percentage.
        let gemini=groups.filter{$0.id=="gemini"}
        let mayReadGroups=sample?.status=="ok" || sample?.stale==true
        let group=mayReadGroups && groups.count<=3 && gemini.count==1 ? gemini.first:nil
        func window(_ duration: Int)->Window {
            guard let group, group.windows.count<=2 else { return Window() }
            let matches=group.windows.filter{$0.durationSeconds==duration}
            return Window(matches.count==1 ? matches.first:nil)
        }
        five=window(18000);weekly=window(604800)
        let hasData=five.kind != .unknown || weekly.kind != .unknown
        cached=sample?.stale==true && hasData
        if cached { status=L("缓存","Cached") }
        else if mayReadGroups && groups.count>3 { status=L("格式不可用","Format?") }
        else {
            switch sample?.status {
            case "not_installed":status=L("未装","No CLI")
            case "unsupported_version":status=L("旧版","CLI old")
            case "unavailable":status=L("不可用","Unavailable")
            case "unsupported_format":status=L("格式不可用","Format?")
            default:status=""
            }
        }
    }
}

final class MacMirrorView:NSView {
    var capture:(()->MacStatusSnapshot)?
    var deviceLanguage:(()->String?)?
    var resources:(()->[MacResourcePayload])?
    override var isFlipped:Bool {true}
    private var history:[(Double,Double)]=[]
    private var lastMetricDate:Date?
    override func draw(_ dirtyRect:NSRect) {
        NSColor.black.setFill();bounds.fill()
        guard let s=capture?() else {return}
        let side=min(bounds.width,bounds.height)
        NSGraphicsContext.saveGraphicsState();defer {NSGraphicsContext.restoreGraphicsState()}
        let transform=NSAffineTransform();transform.translateX(by:(bounds.width-side)/2,yBy:(bounds.height-side)/2);transform.concat()
        let scale=NSAffineTransform();scale.scale(by:side/240);scale.concat();NSGraphicsContext.current?.imageInterpolation = .none
        let mode=(s.displayPolicy ?? MacDisplayPolicy.load()).resolve(s)
        switch mode {
        case "claude","codex","dual","quotas":
            if mode=="dual" || mode=="quotas" {quota(s.quotas?.claude,label:"CLAUDE",top:30);quota(s.quotas?.codex,label:"CODEX",top:132)}
            else {
                let claude=mode=="claude",q=claude ? s.quotas?.claude:s.quotas?.codex
                quotaRing(claude ? q?.primaryPercent ?? 0 : q?.primaryPercent ?? q?.weeklyPercent ?? 0)
                if let logo=resources?().first(where:{$0.kind == (claude ? .claudeLogo:.codexLogo)}),let image=MacPetAnimation.image(logo.data,width:40,height:40) {image.draw(in:NSRect(x:14,y:18,width:40,height:40))}
                else {text(claude ? "CLAUDE":"CODEX",14,31,40,14,8,claude ? .orange:.cyan)}
                pet(mode,centerY:120,animate:(claude ? s.claude.state:s.codex.state)=="working" || !claude && s.codex.completionActive)
                let weeklyOnly = !claude && q?.primaryPercent == nil && q?.weeklyPercent != nil
                centered(weeklyOnly ? "Weekly \(percent(q?.weeklyPercent))":"5h \(percent(q?.primaryPercent))",NSRect(x:0,y:188,width:240,height:18),.monospacedSystemFont(ofSize:13,weight:.semibold),.white)
                if !weeklyOnly {centered("Weekly \(percent(q?.weeklyPercent))",NSRect(x:0,y:206,width:240,height:18),.monospacedSystemFont(ofSize:13,weight:.semibold),.white)}
            }
        case "antigravity":
            geminiQuota(s.quotas?.antigravity,epoch:s.epochUtc,english:deviceLanguage?()=="en")
        case "weather":
            guard let w=s.weather else {let english=deviceLanguage?()=="en";if english { let value="Set weather city in tray";MacDeviceAscii.text(value,(240-MacDeviceAscii.width(value,2))/2,102,2) } else { text("等待天气数据",20,100,210,35,18,.gray) };return}
            text(w.city,14,1,122,26,18,.white);text(w.condition,184,9,54,32,14,.orange)
            text(String(format:"L %.0fC",w.low),14,34,64,22,14,.cyan);text(String(format:"H %.0fC",w.high),78,34,58,22,14,.orange)
            text(w.airQualityIndex.map{"AQI \($0)"} ?? "",136,12,46,30,10,.lightGray)
            let localFormatter=DateFormatter();localFormatter.locale=Locale(identifier:"en_US_POSIX");localFormatter.timeZone=TimeZone(secondsFromGMT:w.utcOffsetSeconds ?? s.utcOffsetSeconds);localFormatter.dateFormat="HHmmss"
            let numbers=Array(localFormatter.string(from:Date(timeIntervalSince1970:Double(s.epochUtc)))).compactMap{$0.wholeNumberValue}
            if numbers.count==6 {for i in 0..<4 {digit(numbers[i],CGFloat([16,50,94,128][i]),57,30,48,i<2 ? .white:.orange)};digit(numbers[4],174,75,16,28,.lightGray);digit(numbers[5],194,75,16,28,.lightGray)}
            let date=Date(timeIntervalSince1970:Double(s.epochUtc));let f=DateFormatter();f.dateFormat="M月d日 EEEE";f.locale=Locale(identifier:"zh_CN");text(f.string(from:date),14,118,214,28,18,.white)
            if deviceLanguage?()=="en" {
                NSColor.black.setFill();NSRect(x:136,y:0,width:104,height:52).fill();NSRect(x:0,y:115,width:240,height:32).fill()
                let aqi=w.airQualityIndex.map { "AQI \($0)" } ?? "AQI --"
                MacDeviceAscii.text(aqi,136,2,MacDeviceAscii.width(aqi,2)<=100 ? 2:1)
                MacDeviceAscii.text(w.stale ? "Cached":"",136,22,1);MacDeviceAscii.text(MacDeviceAscii.condition(w.weatherCode),136,36,1)
                let f=DateFormatter();f.locale=Locale(identifier:"en_US_POSIX");f.timeZone=localFormatter.timeZone;f.dateFormat="EEE yyyy-MM-dd"
                MacDeviceAscii.text(s.epochUtc>0 ? f.string(from:Date(timeIntervalSince1970:Double(s.epochUtc))):"Date unavailable",14,120,2)
            }
            for row in 0..<2 {
                let y=CGFloat(row==0 ? 162:199),color:NSColor=row==0 ? .red:.green
                color.setFill();NSBezierPath(ovalIn:NSRect(x:14,y:y+9,width:9,height:9)).fill();text(row==0 ? "TEMP":"HUMID",30,y,61,13,9,.lightGray)
                NSColor.darkGray.setFill();NSRect(x:30,y:y+15,width:60,height:5).fill();color.setFill();NSRect(x:30,y:y+15,width:60*min(1,max(0,row==0 ? (w.temperature+10)/40:Double(w.humidity)/100)),height:5).fill()
                text(row==0 ? String(format:"%.0fC",w.temperature):"\(w.humidity)%",94,y,54,29,22,.white)
            }
        case "stocks":
            let quotes=s.stocks?.quotes ?? [];let pages=max(1,(quotes.count+3)/4),page=Int(s.epochUtc/5)%pages
            if quotes.isEmpty {centered("Waiting for data",NSRect(x:0,y:110,width:240,height:20),.systemFont(ofSize:11),.gray)}
            let labels=resources?().first(where:{$0.kind == .stockLabels})?.data
            for (index,q) in quotes.dropFirst(page*4).prefix(4).enumerated() {
                let y=CGFloat(6+index*54)
                if let image=MacPetAnimation.image(MacStockCodeRaster.raster(q.code),width:56,height:16) {image.draw(in:NSRect(x:14,y:y,width:56,height:16))}
                let offset=(page*4+index)*156*20*2
                if let labels, labels.count >= offset+156*20*2, let image=MacPetAnimation.image(labels.subdata(in:offset..<(offset+156*20*2)),width:156,height:20) {image.draw(in:NSRect(x:70,y:y,width:156,height:20))}
                else {let style=NSMutableParagraphStyle();style.alignment = .right; (q.code as NSString).draw(in:NSRect(x:70,y:y,width:156,height:20),withAttributes:[.font:NSFont.systemFont(ofSize:12),.foregroundColor:NSColor.lightGray,.paragraphStyle:style])}
                (q.price as NSString).draw(at:NSPoint(x:14,y:y+20),withAttributes:[.font:NSFont.monospacedSystemFont(ofSize:24,weight:.regular),.foregroundColor:NSColor.white])
                let alignment=NSMutableParagraphStyle();alignment.alignment = .right
                (q.changePercent as NSString).draw(in:NSRect(x:130,y:y+20,width:96,height:31),withAttributes:[.font:NSFont.monospacedSystemFont(ofSize:24,weight:.regular),.foregroundColor:q.trend>0 ? NSColor.red:q.trend<0 ? NSColor(calibratedRed:0,green:0.85,blue:0.2,alpha:1):NSColor.lightGray,.paragraphStyle:alignment])
            };if !quotes.isEmpty {centered(pages>1 ? "STOCKS \(page+1)/\(pages)":"STOCKS",NSRect(x:0,y:228,width:240,height:12),.monospacedSystemFont(ofSize:8,weight:.medium),.gray)}
        case "system":
            guard let m=s.systemMetrics else {return}
            if lastMetricDate != m.updatedAt {history.append((Double(m.downloadBytesPerSecond),Double(m.uploadBytesPerSecond)));history=Array(history.suffix(224));lastMetricDate=m.updatedAt}
            text("DOWN",14,8,80,15,8,.gray);text("UP",134,8,80,15,8,.gray)
            text(rate(m.downloadBytesPerSecond),12,19,118,28,19,.green);text(rate(m.uploadBytesPerSecond),132,19,104,28,19,.yellow)
            let maximum=max(10240,(history.map{max($0.0,$0.1)}.max() ?? 0)*1.15)
            NSColor(white:0.16,alpha:1).setFill();for quarter in 1...3{NSRect(x:8,y:60+CGFloat(quarter*32),width:224,height:1).fill()}
            let samples=Array(repeating:(0.0,0.0),count:max(0,224-history.count))+history
            for channel in 0...1 {
                let line=NSBezierPath()
                for i in 0..<224 {
                    func value(_ j:Int)->Double{channel==0 ? samples[j].0:samples[j].1}
                    let average=(value(max(0,i-1))+value(i)+value(min(223,i+1)))/3
                    let point=NSPoint(x:8+CGFloat(i),y:187-CGFloat(min(1,average/maximum))*126)
                    if i==0{line.move(to:point)}else{line.line(to:point)}
                }
                if channel==0 {let fill=line.copy() as! NSBezierPath;fill.line(to:NSPoint(x:231,y:187));fill.line(to:NSPoint(x:8,y:187));fill.close();NSColor(calibratedRed:0,green:0.33,blue:0,alpha:1).setFill();fill.fill()}
                (channel==0 ? NSColor(calibratedRed:0,green:0.85,blue:0.2,alpha:1):NSColor(calibratedRed:1,green:0.8,blue:0,alpha:1)).setStroke();line.lineWidth=2;line.stroke()
            }
            text("CPU",28,196,34,18,9,.gray);text("MEM",130,196,34,18,9,.gray)
            for (value,x) in [(m.cpuPercent,CGFloat(62)),(m.memoryPercent,CGFloat(164))]{(String(format:"%.0f%%",value) as NSString).draw(at:NSPoint(x:x,y:190),withAttributes:[.font:NSFont.monospacedSystemFont(ofSize:15,weight:.bold),.foregroundColor:NSColor.white])}
            let axis=NSMutableParagraphStyle();axis.alignment = .right
            (rate(Int64(maximum)).replacingOccurrences(of:"/s",with:"") as NSString).draw(in:NSRect(x:120,y:46,width:112,height:12),withAttributes:[.font:NSFont.monospacedSystemFont(ofSize:8,weight:.medium),.foregroundColor:NSColor.gray,.paragraphStyle:axis])
            centered("MAC NET  -  56s",NSRect(x:0,y:212,width:240,height:12),.monospacedSystemFont(ofSize:8,weight:.medium),.gray)
        case "music":
            if s.music?.hasArtwork != false, let cover=resources?().first(where:{$0.kind == .musicCover}),let image=MacPetAnimation.image(cover.data,width:112,height:112){image.draw(in:NSRect(x:56,y:16,width:128,height:128))}
            else {NSColor.darkGray.setFill();NSRect(x:56,y:16,width:128,height:128).fill();centered("No Art",NSRect(x:56,y:72,width:128,height:20),.monospacedSystemFont(ofSize:13,weight:.semibold),.lightGray)}
            let title=s.music?.title ?? ""
            centered(title.isEmpty ? "No Music":title,NSRect(x:12,y:154,width:216,height:24),.systemFont(ofSize:15,weight:.bold),.white)
            centered(s.music?.artist ?? "",NSRect(x:12,y:178,width:216,height:20),.systemFont(ofSize:12),.lightGray)
            NSColor.darkGray.setFill();NSRect(x:20,y:210,width:200,height:8).fill()
            if let m=s.music,m.durationSeconds>0{(m.playing ? NSColor.green:NSColor.gray).setFill();NSRect(x:20,y:210,width:200*min(1,max(0,m.elapsedSeconds/m.durationSeconds)),height:8).fill()}
        case "screensaver":
            let tick=s.epochUtc/5
            func bounce(_ value:Int64,_ range:Int64)->CGFloat {let phase=value%(range*2);return CGFloat(phase>range ? range*2-phase:phase)}
            let x=6+bounce(tick*2,24),y=12+bounce(tick,66)
            let numbers=Array(s.time.filter{$0.isNumber}.prefix(4)).compactMap{$0.wholeNumberValue}
            if numbers.count==4 {for i in 0..<4 {digit(numbers[i],x+CGFloat([0,47,115,162][i]),y,42,76,.cyan)}}
            NSColor.yellow.setFill();NSBezierPath(ovalIn:NSRect(x:x+97,y:y+21,width:10,height:10)).fill();NSBezierPath(ovalIn:NSRect(x:x+97,y:y+45,width:10,height:10)).fill()
            let date=Date(timeIntervalSince1970:Double(s.epochUtc))
            let zone=TimeZone(secondsFromGMT:s.utcOffsetSeconds) ?? TimeZone(secondsFromGMT:0)!
            var calendar=Calendar(identifier:.gregorian);calendar.timeZone=zone
            let f=DateFormatter();f.timeZone=zone;f.dateFormat="MM-dd";text(f.string(from:date),x+25,y+86,100,28,22,.lightGray)
            text("周"+String("日一二三四五六"[String.Index(utf16Offset:calendar.component(.weekday,from:date)-1,in:"日一二三四五六")]),x+133,y+86,75,28,22,.yellow)
            let center=x+(204+(numbers.first == 1 ? 33:0))/2
            centered(LunarDate.format(epoch:s.epochUtc,utcOffset:s.utcOffsetSeconds),NSRect(x:center-90,y:y+115,width:180,height:23),.systemFont(ofSize:16),.lightGray)
            if deviceLanguage?()=="en" {
                NSColor.black.setFill();NSRect(x:0,y:y+86,width:240,height:53).fill()
                let text=s.epochUtc>0 ? f.string(from:date):"-- --",dateWidth=MacDeviceAscii.width(text,4),left=Int(center)-((dateWidth+10+50)/2)
                MacDeviceAscii.text(text,left,Int(y)+86,4)
                MacDeviceAscii.text(s.epochUtc>0 ? MacDeviceAscii.weekday(calendar.component(.weekday,from:date)-1):"---",left+dateWidth+10,Int(y)+86,4,0xFFE0)
                let lunar=s.epochUtc>0 ? LunarDate.format(epoch:s.epochUtc,utcOffset:s.utcOffsetSeconds,language:"en"):""
                MacDeviceAscii.text(lunar,Int(center)-MacDeviceAscii.width(lunar,2)/2,Int(y)+115,2)
                if s.epochUtc==0 { NSColor.black.setFill();NSRect(x:x,y:y,width:204,height:78).fill();MacDeviceAscii.text("--:--",(240-MacDeviceAscii.width("--:--",4))/2,Int(y)+20,4,0x07FF) }
            }
        case "activity","domestic":
            text(s.domesticActivity?.activeProvider.uppercased() ?? "LOCAL ACTIVITY",18,30,210,30,20,.cyan)
            text(s.domesticActivity?.state ?? "offline",18,90,210,30,20,.white)
            text(deviceLanguage?()=="en" ? "Local tokens today":"本机 Tokens",18,150,210,22,14,.gray);text(String(s.domesticActivity?.tokensToday ?? 0),18,177,210,32,25,.white)
        case let page where page.hasPrefix("domestic_"):
            let provider = String(page.dropFirst("domestic_".count))
            let q = s.domesticQuotas?[provider]
            text(Self.providerTitle(provider),18,22,210,30,20,.cyan)
            guard let q else { text(deviceLanguage?()=="en" ? "Waiting for data":"等待账户数据",18,100,210,30,18,.gray); return }
            if let balance = q.balance { text(String(format:"%.2f %@",balance,q.currency ?? ""),18,78,210,36,24,.white) }
            else { text(deviceLanguage?()=="en" ? "5H \(percent(q.primaryPercent))":"短周期 \(percent(q.primaryPercent))",18,78,210,26,18,.white); text(deviceLanguage?()=="en" ? "WK \(percent(q.weeklyPercent))":"周额度 \(percent(q.weeklyPercent))",18,112,210,26,18,.white) }
            text(MacDomesticSources.displayName(q.plan) ?? "",18,152,210,25,13,.gray); text(q.stale ? "上次成功数据":"账户额度",18,190,210,24,13,q.stale ? .orange:.gray)
        case "pet" where Self.orbitVisible(s):
            if let gemini = s.gemini { drawOrbit(gemini, at: s.capturedAt) }
        default:
            let role=s.claude.state=="working" && s.codex.state != "working" ? "claude":"codex"
            text(role.uppercased(),20,20,210,22,15,.cyan);pet(role,centerY:120,animate:s.claude.state=="working" || s.codex.state=="working")
        }
        if ((mode=="codex" && s.codex.needsInput)||(mode=="claude" && s.claude.needsInput)) && Int64(s.capturedAt.timeIntervalSince1970*1000)%800<400 {NSColor.systemRed.setFill();for edge in [NSRect(x:4,y:4,width:232,height:10),NSRect(x:226,y:4,width:10,height:232),NSRect(x:4,y:226,width:232,height:10),NSRect(x:4,y:4,width:10,height:232)]{edge.fill()}}
        if mode=="codex",s.codex.completionActive {
            let phase=Int((Date().timeIntervalSince1970-Double(s.codex.completionAt))*1000/70)
            if (0..<50).contains(phase) {NSColor(calibratedRed:0,green:CGFloat([40,88,144,208,255,255,208,144,88,0][phase%10])/255,blue:0,alpha:1).setStroke();let ring=NSBezierPath(rect:NSRect(x:6,y:6,width:228,height:228));ring.lineWidth=8;ring.stroke()}
        }
    }
    private var animationTime:[String:(Date,Int)]=[:]
    private func centered(_ value:String,_ rect:NSRect,_ font:NSFont,_ color:NSColor){let style=NSMutableParagraphStyle();style.alignment = .center;style.lineBreakMode = .byTruncatingTail;(value as NSString).draw(in:rect,withAttributes:[.font:font,.foregroundColor:color,.paragraphStyle:style])}
    private static func providerTitle(_ id:String) -> String { MacDisplayPolicy.pageLabels.first { $0.0 == "domestic_" + id }?.1 ?? id }
    // Keep the independently rendered bridge mirror in the ESP 240x240 page's
    // coordinate system, palette, and native raster text geometry.
    static func orbitVisible(_ snapshot: MacStatusSnapshot) -> Bool {
        guard let gemini = snapshot.gemini, ["working", "idle"].contains(gemini.state),
              !snapshot.codex.needsInput, !snapshot.claude.needsInput else { return false }
        if snapshot.codex.state == "working" || snapshot.claude.state == "working" { return false }
        return gemini.state == "working" || gemini.completionActive ||
            (!snapshot.codex.completionActive && !snapshot.claude.completionActive)
    }
    static func orbitFrame(_ state: ToolState, ms: Int) -> Int {
        if state.state == "working" { return 2 + (ms / 240) % 2 }
        if state.completionActive { return 4 + (ms / 360) % 2 }
        return ms % 3400 < 150 ? 1 : 0
    }
    // The source is tagged 96 DPI. NSImage source rectangles use points,
    // so explicitly map the six 112-pixel frames to a 1:1 coordinate space.
    private static let orbit: NSImage? = {
        guard let url = MacAppResources.bundle.url(forResource: "gemini-orbit", withExtension: "png"),
              let image = NSImage(contentsOf: url) else { return nil }
        image.size = NSSize(width: 672, height: 112)
        return image
    }()
    private func drawOrbit(_ state: ToolState, at date: Date) {
        let ms = max(0, Int(date.timeIntervalSince1970 * 1000))
        let frame = Self.orbitFrame(state, ms: ms)
        let bob = frame < 2 ? 5 - abs(5 - ms / 120 % 10) : 0
        text("GEMINI",20,20,210,22,15,.cyan)
        Self.orbit?.draw(in: NSRect(x:64, y:64 + bob, width:112, height:112),
                         from: NSRect(x:112 * frame, y:0, width:112, height:112),
                         operation:.sourceOver, fraction:1, respectFlipped:true, hints:nil)
        let key = frame >= 4 ? "desktop.task_completed" : frame >= 2 ? "activity.working" : "device_status.standby"
        let caption = UiText.get(key, language: deviceLanguage?() == "en" ? "en" : "zh-CN")
        centered(caption, NSRect(x:12,y:196,width:216,height:24), .systemFont(ofSize:14, weight:.medium),
                 frame >= 4 ? .systemGreen : frame >= 2 ? .systemBlue : .lightGray)
    }
    private static let geminiLogo: NSImage? = {
        guard let url=MacAppResources.bundle.url(forResource:"GeminiMirrorLogo",withExtension:"png") else { return nil }
        return NSImage(contentsOf:url)
    }()
    private static let starlightPet: NSImage? = {
        guard let url=MacAppResources.bundle.url(forResource:"StarlightPet",withExtension:"png") else { return nil }
        return NSImage(contentsOf:url)
    }()
    private func geminiQuota(_ quota: AntigravityQuotaSnapshot?,epoch: Int64,english: Bool) {
        let page=MacGeminiMirrorPresentation(quota,english:english)
        let white:UInt16=0xFFFF,cyan:UInt16=0x07FF,gray:UInt16=0x9492,track:UInt16=0x2104
        let green:UInt16=0x07E0,orange:UInt16=0xFDA0,panel:UInt16=0x1082,outline:UInt16=0x29A5
        let fillColor=page.cached ? orange:green
        func color(_ v: UInt16)->NSColor {
            NSColor(srgbRed:CGFloat((v>>11)&31)/31,green:CGFloat((v>>5)&63)/63,blue:CGFloat(v&31)/31,alpha:1)
        }
        func fill(_ x:Int,_ y:Int,_ w:Int,_ h:Int,_ v:UInt16) {
            guard w>0,h>0 else { return }
            color(v).setFill();NSRect(x:CGFloat(x),y:CGFloat(y),width:CGFloat(w),height:CGFloat(h)).fill()
        }
        func rounded(_ x:Int,_ y:Int,_ w:Int,_ h:Int,_ r:CGFloat,fill:UInt16?,stroke:UInt16) {
            let rect=NSRect(x:CGFloat(x)+0.5,y:CGFloat(y)+0.5,width:CGFloat(w)-1,height:CGFloat(h)-1)
            let path=NSBezierPath(roundedRect:rect,xRadius:r,yRadius:r);path.lineWidth=1
            if let fill { color(fill).setFill();path.fill() }
            color(stroke).setStroke();path.stroke()
        }
        func ascii(_ value:String,_ x:Int,_ y:Int,_ font:Int,_ v:UInt16) { MacDeviceAscii.text(value,x,y,font,v) }
        // Firmware Font1/Font2 and transparent x+1 double-pass weight.
        // Center Y is the TFT MC datum; keep the Gemini text origin above
        // its approved progress strip rather than shifting the cards.
        func boldCentered(_ value:String,_ x:Int,_ y:Int,_ font:Int,_ v:UInt16) {
            let left=x-MacDeviceAscii.width(value,font)/2,top=y-(font==2 ? 8:4)
            ascii(value,left,top,font,v);ascii(value,left+1,top,font,v)
        }
        NSGraphicsContext.saveGraphicsState();defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current?.shouldAntialias=false
        fill(4,4,232,10,track);fill(226,4,10,232,track)
        fill(4,226,232,10,track);fill(4,4,10,232,track)
        var remaining=page.ringPixels
        func take()->Int { let n=min(232,max(0,remaining));remaining-=232;return n }
        var n=take();fill(4,4,n,10,fillColor)
        n=take();fill(226,4,10,n,fillColor)
        n=take();fill(236-n,226,n,10,fillColor)
        n=take();fill(4,236-n,10,n,fillColor)

        Self.geminiLogo?.draw(in:NSRect(x:16,y:20,width:36,height:36),from:.zero,operation:.sourceOver,fraction:1,respectFlipped:true,hints:nil)
        if !page.status.isEmpty {
            let statusColor=orange
            if english {
                let font=MacDeviceAscii.width(page.status,2)<=221-127 ? 2:1
                ascii(page.status,221-MacDeviceAscii.width(page.status,font),font==2 ? 30:34,font,statusColor)
            } else { geminiChinese(page.status,x:221-page.status.count*18,y:29,color:color(statusColor)) }
        }
        // The approved original mascot is a static 112x112 raster in the
        // mirror; device decoration never reads private session/activity data.
        // esp8266/src/DualQuotaLayout.h, in logical 240x240 pixels.
        let petY:CGFloat=54, weeklyTop=201, panelHeight=21, panelGap=8
        Self.starlightPet?.draw(in:NSRect(x:64,y:petY,width:112,height:112),from:.zero,operation:.sourceOver,fraction:1,respectFlipped:true,hints:nil)

        for (row,window) in [page.five,page.weekly].enumerated() {
            let y = row == 0 ? weeklyTop-panelHeight-panelGap : weeklyTop
            rounded(20,y,200,panelHeight,6,fill:panel,stroke:outline)
            let centerY=y+8
            boldCentered(row==0 ? "5H":"Weekly",53,centerY,2,gray)
            let amount=MacDeviceAscii.width(window.amount,1)+1>68 ? window.compactAmount:window.amount
            let reset=window.countdown(epoch)
            let valueFont=MacDeviceAscii.width(amount,2)+1<=68 ? 2:1
            let resetFont=MacDeviceAscii.width(reset,2)+1<=64 ? 2:1
            boldCentered(amount,120,centerY,valueFont,window.hasValue ? (page.cached ? orange:white):gray)
            boldCentered(reset,187,centerY,resetFont,window.countdownMinutes(epoch)==nil ? gray:(page.cached ? orange:cyan))
            fill(27,y+16,186,3,track);fill(27,y+16,window.pixels(186),3,fillColor)
        }
    }
    // Same original fixed label strokes as AntigravityQuota::zhGlyph.
    // Device-specific labels only; not an arbitrary Chinese font.
    private static func geminiStrokes(_ character: Character)->[(Int,Int,Int,Int)] {
        switch character {
        case "未": return [(4,4,12,4),(1,8,15,8),(8,1,8,16),(8,8,1,15),(8,8,15,15)]
        case "装": return [(2,2,4,4),(1,7,4,5),(5,1,5,8),(7,3,15,3),(11,1,11,6),(8,6,14,6),(8,7,10,9),(1,10,15,10),(8,10,2,13),(5,12,5,17),(5,17,9,15),(8,10,10,14),(13,11,10,14),(10,14,15,17)]
        case "旧": return [(2,2,2,16),(6,3,14,3),(6,3,6,16),(14,3,14,16),(6,9,14,9),(6,16,14,16)]
        case "版": return [(1,2,1,8),(5,1,5,7),(1,6,5,6),(1,8,1,15),(1,15,0,17),(1,10,5,10),(5,10,5,16),(8,3,15,1),(8,3,8,11),(8,11,6,16),(8,7,15,7),(15,7,13,13),(13,13,9,17),(9,7,12,13),(12,13,15,17)]
        case "不": return [(1,3,15,3),(9,3,2,12),(8,6,8,17),(10,8,15,13)]
        case "可": return [(1,2,15,2),(13,2,13,16),(13,16,10,16),(3,6,9,6),(3,6,3,12),(9,6,9,12),(3,12,9,12)]
        case "用": return [(3,2,14,2),(3,2,3,11),(3,11,1,17),(14,2,14,16),(14,16,12,16),(3,7,14,7),(3,12,14,12),(8,2,8,16)]
        case "格": return [(1,5,7,5),(4,1,4,17),(4,5,0,12),(4,6,7,9),(11,1,8,5),(10,3,15,3),(15,3,12,7),(9,4,15,9),(12,7,7,9),(8,11,15,11),(8,11,8,16),(15,11,15,16),(8,16,15,16)]
        case "式": return [(1,5,15,5),(10,1,10,8),(10,8,12,14),(12,14,15,16),(15,16,15,13),(13,1,15,3),(1,9,8,9),(5,9,5,15),(1,16,9,13)]
        case "知": return [(3,1,1,6),(3,3,8,3),(5,3,5,9),(1,8,8,8),(5,9,4,13),(4,13,1,16),(5,10,8,14),(10,4,15,4),(10,4,10,15),(15,4,15,15),(10,15,15,15)]
        case "缓": return [(4,1,1,6),(1,6,5,6),(6,3,1,11),(1,11,6,9),(1,15,6,13),(8,3,15,1),(8,4,9,6),(11,3,11,5),(15,3,13,6),(7,7,15,7),(7,10,15,10),(11,7,10,12),(10,12,7,17),(10,12,15,12),(15,12,12,15),(12,15,9,17),(10,12,12,15),(12,15,15,17)]
        case "存": return [(1,4,15,4),(7,1,5,6),(5,6,1,11),(4,8,4,17),(7,8,14,8),(14,8,11,11),(11,11,11,16),(11,16,9,16),(6,12,15,12)]
        default: return []
        }
    }
    private func geminiChinese(_ value:String,x:Int,y:Int,color:NSColor) {
        color.setFill()
        for (index,character) in value.enumerated() {
            for (x0,y0,x1,y1) in Self.geminiStrokes(character) {
                var a=x0,b=y0
                let dx=abs(x1-a),dy = -abs(y1-b),sx=a<x1 ? 1:-1,sy=b<y1 ? 1:-1
                var error=dx+dy
                while true {
                    NSRect(x:CGFloat(x+index*18+a),y:CGFloat(y+b),width:1,height:1).fill()
                    if a==x1 && b==y1 { break }
                    let twice=2*error
                    if twice>=dy { error+=dy;a+=sx }
                    if twice<=dx { error+=dx;b+=sy }
                }
            }
        }
    }
    private func quotaRing(_ percent:Double){var remaining=CGFloat(min(100,max(0,percent)))*9.28;NSColor(calibratedRed:0,green:0.85,blue:0.2,alpha:1).setFill();for index in 0..<4 {let length=min(232,max(0,remaining));let rect:NSRect;switch index {case 0:rect=NSRect(x:4,y:4,width:length,height:10);case 1:rect=NSRect(x:226,y:4,width:10,height:length);case 2:rect=NSRect(x:236-length,y:226,width:length,height:10);default:rect=NSRect(x:4,y:236-length,width:10,height:length)};rect.fill();remaining-=232}}
    private func digit(_ value:Int,_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ h:CGFloat,_ color:NSColor) {
        let t=max(2,w/7),half=h/2
        let segments:[(NSRect,String)]=[(NSRect(x:t,y:0,width:w-2*t,height:t),"02356789"),(NSRect(x:t,y:half-t/2,width:w-2*t,height:t),"2345689"),(NSRect(x:t,y:h-t,width:w-2*t,height:t),"0235689"),(NSRect(x:0,y:t,width:t,height:half-t),"045689"),(NSRect(x:w-t,y:t,width:t,height:half-t),"01234789"),(NSRect(x:0,y:half,width:t,height:half-t),"0268"),(NSRect(x:w-t,y:half,width:t,height:half-t),"013456789")]
        color.setFill();for (rect,numbers) in segments where numbers.contains(String(value)) {rect.offsetBy(dx:x,dy:y).fill()}
    }
    private func pet(_ role:String,centerY:CGFloat,animate:Bool) {
        let now=Date(),previous=animationTime[role] ?? (now,0);let tick=previous.1+(animate ? min(250,max(0,Int(now.timeIntervalSince(previous.0)*1000))):0);animationTime[role]=(now,tick)
        guard let animation=MacPetCache.shared.selection(role),let image=animation.image(milliseconds:tick) else {defaultPet(centerY:centerY,working:animate,tick:tick);return}
        image.draw(in:NSRect(x:120-CGFloat(animation.width)/2,y:centerY-CGFloat(animation.height)/2,width:CGFloat(animation.width),height:CGFloat(animation.height)))
    }
    // Original BYTE SPROUT; importing artwork is optional.
    private func defaultPet(centerY:CGFloat,working:Bool,tick:Int) {
        MacByteSprout.draw(x: 91, y: centerY - 49, working: working, tick: tick)
    }
    private func quota(_ q:ProviderQuotaSnapshot?,label:String,top:CGFloat){text(label+"  "+(q?.plan ?? ""),20,top,200,23,15,.cyan);text("5H \(percent(q?.primaryPercent))  \(reset(q?.primaryResetsAt))",20,top+28,200,24,14,.white);text("WK \(percent(q?.weeklyPercent))  \(reset(q?.weeklyResetsAt))",20,top+55,200,24,14,.white)}
    private func percent(_ value:Double?)->String {value.map{String(format:"%.0f%%",$0)} ?? "--"}
    private func reset(_ date:Date?)->String {guard let date else{return "--"};let minutes=max(0,Int(ceil(date.timeIntervalSinceNow/60)));return minutes>=1440 ? "\(minutes/1440)d":minutes>=60 ? "\(minutes/60)h":"\(minutes)m"}
    private func rate(_ bytes:Int64)->String {bytes>=1000000 ? String(format:"%.1fM/s",Double(bytes)/1000000):bytes>=1000 ? String(format:"%.0fK/s",Double(bytes)/1000):"\(bytes)B/s"}
    private func text(_ text:String,_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ h:CGFloat,_ size:CGFloat,_ color:NSColor){let paragraph=NSMutableParagraphStyle();paragraph.lineBreakMode = .byTruncatingTail;(text as NSString).draw(in:NSRect(x:x,y:y,width:w,height:h),withAttributes:[.font:NSFont.monospacedSystemFont(ofSize:size,weight:.medium),.foregroundColor:color,.paragraphStyle:paragraph])}
}

final class MacMirrorWindow:NSObject,NSPopoverDelegate {
    private var timer:Timer?
    private let panel=NSPopover()
    private let scene=MacMirrorView()
    private weak var anchor:NSStatusBarButton?
    private let changeMode:(String)->Void
    private let changeBrightness:(Int)->Bool
    private let capture:()->MacStatusSnapshot
    private var controls:NSSegmentedControl!
    private var slider:NSSlider!
    private let valueLabel=NSTextField(labelWithString:"100%")
    private let statusLabel=MacBridgeSettingsStyle.note(UiText.text("mirror.usb_hint"))
    private let modes=["auto","claude","codex","system","music","stocks","antigravity"]
    private var lastSent=Date.distantPast
    init(anchor:NSStatusBarButton,capture:@escaping()->MacStatusSnapshot,resources:@escaping()->[MacResourcePayload],select:@escaping(String)->Void,brightness:@escaping(Int)->Bool,deviceLanguage:(()->String?)?=nil) {
        self.anchor=anchor;self.capture=capture;changeMode=select;changeBrightness=brightness
        super.init()
        let modeKeys=["mirror.auto_short",nil,nil,"mirror.network_short","mirror.music_short","mirror.stocks_short",nil] as [String?]
        let fixedLabels=["","Claude","Codex","","","","Google"]
        let font=NSFont.systemFont(ofSize:NSFont.smallSystemFontSize)
        let segmentWidths=modeKeys.enumerated().map { index,key in
            let labels=key.map { key in ["zh-CN","en"].map { UiText.get(key,language:$0) } } ?? [fixedLabels[index]]
            return ceil(labels.map { ($0 as NSString).size(withAttributes:[.font:font]).width }.max() ?? 0)+24
        }
        let width=max(316,segmentWidths.reduce(0,+)+24)
        let content=NSViewController();content.view=NSView(frame:NSRect(x:0,y:0,width:width,height:424))
        scene.frame=NSRect(x:(width-288)/2,y:122,width:288,height:288);scene.capture=capture;scene.resources=resources;scene.deviceLanguage=deviceLanguage
        content.view.addSubview(scene)
        controls=NSSegmentedControl(labels:[UiText.get("mirror.auto_short"),"Claude","Codex",UiText.get("mirror.network_short"),UiText.get("mirror.music_short"),UiText.get("mirror.stocks_short"),"Google"],trackingMode:.selectOne,target:self,action:#selector(modeChanged))
        controls.font=font
        for (index,width) in segmentWidths.enumerated() { controls.setWidth(width,forSegment:index) }
        UiText.bind(controls,slot:"options") { target in for (index,key) in [(0,"mirror.auto_short"),(3,"mirror.network_short"),(4,"mirror.music_short"),(5,"mirror.stocks_short")] { target.setLabel(UiText.get(key),forSegment:index) } }
        controls.frame=NSRect(x:8,y:86,width:width-16,height:24);content.view.addSubview(controls)
        let sun=NSTextField(labelWithString:"☀");sun.frame=NSRect(x:16,y:56,width:22,height:22);content.view.addSubview(sun)
        slider=NSSlider(value:100,minValue:0,maxValue:100,target:self,action:#selector(levelChanged));slider.isContinuous=true
        slider.frame=NSRect(x:44,y:56,width:width-108,height:22);content.view.addSubview(slider)
        valueLabel.frame=NSRect(x:width-56,y:56,width:40,height:22);valueLabel.alignment = .right;valueLabel.font = .monospacedDigitSystemFont(ofSize:11,weight:.regular);content.view.addSubview(valueLabel)
        statusLabel.frame=NSRect(x:10,y:26,width:width-20,height:22);statusLabel.alignment = .center;statusLabel.font = .systemFont(ofSize:11);statusLabel.textColor = .secondaryLabelColor;content.view.addSubview(statusLabel)
        panel.contentViewController=content;panel.contentSize=NSSize(width:width,height:424);panel.behavior = .transient;panel.delegate=self
    }
    var validationContent:NSView { panel.contentViewController!.view }
    @objc private func modeChanged(){let index=controls.selectedSegment;if modes.indices.contains(index){changeMode(modes[index])}}
    @objc private func levelChanged(){let level=Int(slider.doubleValue.rounded());valueLabel.stringValue="\(level)%";if NSApp.currentEvent?.type == .leftMouseDragged && Date().timeIntervalSince(lastSent)<0.25{return};lastSent=Date();UiText.set(statusLabel,UiText.text(changeBrightness(level) ? "mirror.sent":"mirror.not_sent"))}
    func open(){if panel.isShown{panel.performClose(nil);return};guard let anchor else{return};panel.show(relativeTo:anchor.bounds,of:anchor,preferredEdge:.minY);tick();timer?.invalidate();timer=Timer.scheduledTimer(withTimeInterval:0.07,repeats:true){[weak self] _ in self?.tick()}}
    private func tick(){controls.selectedSegment=modes.firstIndex(of:capture().displayPolicy?.selectedMode ?? "auto") ?? -1;scene.needsDisplay=true}
    func popoverDidClose(_ notification:Notification){timer?.invalidate();timer=nil}
}
