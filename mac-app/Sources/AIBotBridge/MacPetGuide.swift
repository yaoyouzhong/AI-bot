import AppKit

private final class PetPoseControl: NSSegmentedControl {
    override var acceptsFirstResponder: Bool { true }
    override func keyDown(with event: NSEvent) {
        guard event.modifierFlags.intersection([.command, .option, .control]).isEmpty,
              event.keyCode == 123 || event.keyCode == 124 else { super.keyDown(with:event); return }
        selectedSegment = (selectedSegment + (event.keyCode == 123 ? 2 : 1)) % 3
        sendAction(action, to:target)
    }
}

/// This view has no device, settings or live activity dependency. Time runs
/// only while the preview is on screen, independent of the mirror's clock.
final class MacPetGuide: NSView {
    enum Pose: Int, CaseIterable { case idle, working, done }
    private(set) var pose = Pose.idle
    private(set) var paused: Bool
    let choices: NSSegmentedControl = PetPoseControl()
    let pause = NSButton()
    private let selection: (String) -> MacPetAnimation?
    private let clock: () -> TimeInterval
    private var timer: Timer?
    private var elapsed: TimeInterval = 0
    private var start: TimeInterval?
    private var closed = false
    private var sprites: [Int: (MacPetAnimation, [NSImage])] = [:]
    private var loaded = false
    var playing: Bool { timer?.isValid == true }
    var loadedCount: Int { sprites.count }
    var milliseconds: Int { Int(1000 * (elapsed + (start.map { max(0,clock() - $0) } ?? 0))) }
    override var isFlipped: Bool { true }

    init(selection: @escaping (String) -> MacPetAnimation?,
         clock: @escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime }) {
        self.selection = selection
        self.clock = clock
        paused = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        super.init(frame:.zero)
        identifier = .init("appearance-pet-guide")
        heightAnchor.constraint(equalToConstant:178).isActive = true
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        choices.segmentCount = 3
        choices.trackingMode = .selectOne
        choices.selectedSegmentBezelColor = .controlAccentColor
        choices.segmentDistribution = .fillEqually
        choices.selectedSegment = 0
        choices.target = self
        choices.action = #selector(selectPose)
        choices.identifier = .init("pet-guide-state")
        pause.identifier = .init("pet-guide-playback")
        pause.bezelStyle = .rounded
        pause.imagePosition = .imageLeading
        pause.target = self
        pause.action = #selector(togglePlayback)
        pause.widthAnchor.constraint(equalToConstant:96).isActive = true
        UiText.bind(self) { $0.localize() }
    }
    required init?(coder:NSCoder) { fatalError() }
    deinit { timer?.invalidate() }

    func add(to page: MacBridgeSettingsPage) {
        let title = MacBridgeSettingsStyle.label(UiText.text("appearance.guide.title"), size:15, weight:.semibold)
        let note = MacBridgeSettingsStyle.note(UiText.text("appearance.guide.note"))
        page.add(MacBridgeSettingsStyle.row([title, NSView(), note]))
        page.add(self)
        let row = MacBridgeSettingsStyle.row([choices,pause])
        choices.widthAnchor.constraint(equalTo:row.widthAnchor,constant:-108).isActive = true
        page.add(row)
        page.stack.setCustomSpacing(9, after:self)
        page.stack.setCustomSpacing(22, after:row)
    }

    private func localize() {
        for (i,key) in ["idle","working","done"].enumerated() {
            choices.setLabel(UiText.get("appearance.guide." + key), forSegment:i)
            choices.setImage(i == pose.rawValue ? NSImage(systemSymbolName:"checkmark", accessibilityDescription:nil) : nil,
                             forSegment:i)
        }
        choices.setAccessibilityLabel(UiText.get("appearance.guide.title"))
        setAccessibilityLabel("Codex, Claude, Gemini · " + (choices.label(forSegment:pose.rawValue) ?? ""))
        let action = UiText.get(paused ? "appearance.guide.resume" : "appearance.guide.pause")
        pause.title = action
        pause.image = NSImage(systemSymbolName:paused ? "play.fill" : "pause.fill", accessibilityDescription:action)
    }

    @objc private func selectPose() {
        guard let next = Pose(rawValue:choices.selectedSegment), next != pose else { return }
        pose = next
        elapsed = 0
        if playing { start = clock() }
        localize()
        needsDisplay = true
    }
    @objc private func togglePlayback() {
        paused.toggle()
        localize()
        updatePlayback()
    }

    func reload() {
        sprites.removeAll()
        loaded = false
        needsDisplay = true
    }
    private func loadFrames() {
        guard !loaded, !closed else { return }
        loaded = true
        for (index,role) in ["codex","claude"].enumerated() {
            guard let pet = selection(role) else { continue }
            let images = pet.frames.compactMap { MacPetAnimation.image($0,width:pet.width,height:pet.height) }
            if !images.isEmpty, images.count == pet.frames.count { sprites[index] = (pet,images) }
        }
    }

    override func viewWillMove(toWindow next: NSWindow?) {
        if let old = window {
            let center = NotificationCenter.default
            center.removeObserver(self,name:nil,object:old)
            center.removeObserver(self,name:NSApplication.didHideNotification,object:NSApp)
            center.removeObserver(self,name:NSApplication.didUnhideNotification,object:NSApp)
            center.removeObserver(self,name:NSView.boundsDidChangeNotification,object:enclosingScrollView?.contentView)
        }
        super.viewWillMove(toWindow:next)
    }
    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        let center = NotificationCenter.default
        if let window {
            for name in [NSWindow.didChangeOcclusionStateNotification, NSWindow.didMiniaturizeNotification,
                         NSWindow.didDeminiaturizeNotification] {
                center.addObserver(self,selector:#selector(updatePlayback),name:name,object:window)
            }
            for name in [NSApplication.didHideNotification, NSApplication.didUnhideNotification] {
                center.addObserver(self,selector:#selector(updatePlayback),name:name,object:NSApp)
            }
            if let clip = enclosingScrollView?.contentView {
                clip.postsBoundsChangedNotifications = true
                center.addObserver(self,selector:#selector(updatePlayback),name:NSView.boundsDidChangeNotification,object:clip)
            }
            center.addObserver(self,selector:#selector(openPreview),name:NSWindow.didBecomeKeyNotification,object:window)
            center.addObserver(self,selector:#selector(closePreview),name:NSWindow.willCloseNotification,object:window)
        }
        updatePlayback()
    }
    override func viewDidHide() { super.viewDidHide(); updatePlayback() }
    override func viewDidUnhide() { super.viewDidUnhide(); updatePlayback() }
    @objc func openPreview() { closed = false; reload(); updatePlayback() }
    @objc private func closePreview() { closed = true; updatePlayback(); reload() }

    @objc func updatePlayback() {
        let visible = !closed && !paused && window?.isVisible == true && window?.isMiniaturized == false &&
            !NSApp.isHidden && !isHiddenOrHasHiddenAncestor && !visibleRect.isEmpty
        if visible && !playing {
            start = clock()
            let timer = Timer(timeInterval:1.0/50, repeats:true) { [weak self] timer in
                guard let self else { timer.invalidate(); return }
                self.updatePlayback()
                self.needsDisplay = true
            }
            timer.tolerance = 0.003
            RunLoop.main.add(timer, forMode:.common)
            self.timer = timer
        } else if !visible, let start {
            elapsed += max(0,clock() - start)
            self.start = nil
            timer?.invalidate()
            timer = nil
        }
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        loadFrames()
        let ms = milliseconds, working = pose == .working, done = pose == .done
        NSColor.black.setFill()
        NSBezierPath(roundedRect:bounds,xRadius:10,yRadius:10).fill()
        let width = bounds.width / 3
        let tints = [NSColor(srgbRed:0.40,green:0.81,blue:1,alpha:1),
                     NSColor(srgbRed:1,green:0.62,blue:0.44,alpha:1),
                     NSColor(srgbRed:0.70,green:0.63,blue:1,alpha:1)]
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current?.imageInterpolation = .none
        for (index,name) in ["Codex","Claude","Gemini"].enumerated() {
            let mid = (width * (CGFloat(index) + 0.5)).rounded(), tint = tints[index]
            let attrs:[NSAttributedString.Key:Any] = [.font:NSFont.systemFont(ofSize:13,weight:.semibold),.foregroundColor:tint]
            let label = name as NSString
            label.draw(at:NSPoint(x:(mid-label.size(withAttributes:attrs).width/2).rounded(),y:150),withAttributes:attrs)
            let rise = CGFloat(9 * pow(max(0,sin(Double(ms)*Double.pi/800)),2)).rounded()
            let idle = CGFloat(abs(3 - ms/240 % 6) - 1)
            let center: CGFloat = 76 + (done ? -rise : working ? 0 : idle)
            if index == 2 {
                let state = ToolState(state: working ? "working":"idle",ageSeconds:0,completionActive:done)
                let frame = MacMirrorView.orbitFrame(state,ms:ms)
                MacMirrorView.orbit?.draw(in:NSRect(x:mid-56,y:(working || done ? 76 : center)-56,width:112,height:112),
                    from:NSRect(x:112*frame,y:0,width:112,height:112),operation:.sourceOver,fraction:1,respectFlipped:true,hints:nil)
            } else {
                if let (pet,frames) = sprites[index] {
                    let bounce = working && frames.count == 1 ? CGFloat(ms/150 % 2 * 3) : 0
                    let rect = NSRect(x:mid-CGFloat(pet.width/2),y:center-CGFloat(pet.height/2)+bounce,
                                      width:CGFloat(pet.width),height:CGFloat(pet.height))
                    frames[pet.frameIndex(milliseconds:working ? ms:0)].draw(in:rect,from:.zero,operation:.sourceOver,
                                                                          fraction:1,respectFlipped:true,hints:nil)
                } else {
                    MacByteSprout.draw(x:mid-29,y:center-49,working:working,tick:ms)
                }
                if done {
                    tint.setFill()
                    for sign: CGFloat in [-1,1] {
                        let radius: CGFloat = (ms/300 % 2 == 0) == (sign > 0) ? 6 : 3
                        let x = mid + sign*65, y: CGFloat = sign > 0 ? 30 : 54
                        NSRect(x:x-radius,y:y-1,width:2*radius,height:2).fill()
                        NSRect(x:x-1,y:y-radius,width:2,height:2*radius).fill()
                    }
                }
            }
            if working {
                for dot in 0..<3 {
                    (ms/200 % 3 == dot ? tint : NSColor(white:0.27,alpha:1)).setFill()
                    NSBezierPath(ovalIn:NSRect(x:mid+CGFloat(dot*9-11),y:139,width:5,height:5)).fill()
                }
            }
        }
    }
}
