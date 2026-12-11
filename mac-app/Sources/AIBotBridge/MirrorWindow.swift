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
    static let pageLabels = [("claude","Claude"),("codex","Codex"),("dual","Claude + Codex 额度"),("antigravity","Google 额度"),("domestic_alibaba","阿里云"),("domestic_kimi","Kimi"),("domestic_minimax","MiniMax"),("domestic_deepseek","DeepSeek"),("domestic_zhipu","智谱 GLM"),("domestic_stepfun","阶跃星辰余额"),("domestic_baidu","千帆模型资源包"),("domestic_xiaomi","小米 MiMo"),("system","系统监控"),("music","音乐播放"),("stocks","股票行情"),("weather","天气时钟"),("pet","桌宠")]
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
        if cycleEnabled && !pages.isEmpty {return pages[Int(max(0,s.epochUtc-(cycleStartedAt ?? 0))/Int64(max(1,intervalSeconds)) % Int64(pages.count))]}
        if s.music?.playing==true {return "music"}
        if s.domesticActivity?.state == "working" {return "activity"}
        if let app=s.followApp,["claude","codex"].contains(app) {return app}
        let codexWorking=s.codex.state=="working",claudeWorking=s.claude.state=="working"
        if codexWorking != claudeWorking {return codexWorking ? "codex":"claude"}
        return max(0,s.epochUtc-(cycleStartedAt ?? 0))/Int64(codexWorking ? 2:6)%2==0 ? "claude":"codex"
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
            let english = deviceLanguage?()=="en"
            func L(_ zh:String,_ en:String)->String { english ? en : zh }
            let quota = s.quotas?.antigravity
            text("Google / Antigravity",12,8,216,27,17,.cyan)
            text(L("订阅额度 · 剩余","Subscription · remaining"),12,36,216,20,12,.lightGray)
            let names = ["gemini":"Gemini", "claude_gpt":"Claude / GPT", "gemini_argon":"Gemini Argon"]
            func remaining(_ window:AntigravityQuotaWindow?)->String {
                if window?.disabled == true { return L("禁用","Disabled") }
                if let p=window?.remainingPercent, p.isFinite, (0...100).contains(p) { return p>0 && p<0.1 ? "<0.1%" : String(format:"%.1f%%",p) }
                if let c=window?.remainingCount, c.isFinite, c>=0 { return String(format:"%.5g",c)+L(" 次"," #") }
                return "--"
            }
            func resetAt(_ window:AntigravityQuotaWindow?)->String {
                guard window?.disabled != true, let at=window?.resetAt else { return "--" }
                if at<=s.capturedAt { return L("已到重置时间","Reset due") }
                let minutes=Int(ceil(at.timeIntervalSince(s.capturedAt)/60))
                return minutes>=1440 ? "\(minutes/1440)d \(minutes%1440/60)h" : minutes>=60 ? "\(minutes/60)h \(minutes%60)m" : "\(minutes)m"
            }
            var y:CGFloat=60
            for group in (quota?.groups ?? []).filter({names[$0.id] != nil}).prefix(3) {
                text(names[group.id]!,12,y,216,18,13,.cyan)
                let five=group.windows.first {$0.durationSeconds==18000}, week=group.windows.first {$0.durationSeconds==604800}
                text("5H  "+remaining(five),12,y+18,108,19,12,.white)
                text("WK  "+remaining(week),122,y+18,106,19,12,.white)
                text(resetAt(five),12,y+36,106,14,10,.gray)
                text(resetAt(week),122,y+36,106,14,10,.gray)
                y+=51
            }
            if y==60 {text(L("尚无订阅额度数据","No subscription quota data"),12,104,216,24,13,.gray)}
            var state:String
            switch quota?.status {
            case "ok":state=L("已获取","Available")
            case "not_installed":state=L("未检测到 CLI","CLI not found")
            case "unsupported_version":state=L("需要 CLI 1.5.22+","CLI 1.5.22+ required")
            case "unsupported_format":state=L("未知响应格式","Unknown response format")
            case "unavailable":state=L("未登录或暂不可用","Sign-in / unavailable")
            default:state=L("未获取","Not acquired")
            }
            if let q=quota, q.stale, !q.groups.isEmpty { state=L("缓存 · ","Cached · ")+state }
            text(state,12,218,216,19,11,quota?.stale == true ? .orange:.gray)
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
