import AppKit
import ApplicationServices
import CommonCrypto
import Darwin

/// Bounded RFC 6143 connection check and shared IPv4-loopback transport.
/// The check entry point only authenticates/initializes; explicit unlock input
/// is implemented separately. Connection-only checks never request pixels;
/// input sessions send KeyEvent only after authentication and initialization.
enum MacVNCConnectionCheck {
    static func response(challenge:Data,password:Data) throws -> Data {
        guard challenge.count == 16, (1...8).contains(password.count), password.allSatisfy({ (0x20...0x7e).contains($0) }) else { throw MacTab5LocalError.invalid("请输入 1–8 位英文字符的 VNC 专用密码；不是 Mac 登录密码。") }
        var key = [UInt8](repeating:0,count:8), output = [UInt8](repeating:0,count:16)
        defer { _ = key.withUnsafeMutableBytes { $0.initializeMemory(as:UInt8.self,repeating:0) }; _ = output.withUnsafeMutableBytes { $0.initializeMemory(as:UInt8.self,repeating:0) } }
        for (i,byte) in password.enumerated() { var value = byte, reversed:UInt8 = 0; for _ in 0..<8 { reversed = (reversed << 1) | (value & 1); value >>= 1 }; key[i] = reversed }
        var written = 0
        let status = key.withUnsafeBytes { key in challenge.withUnsafeBytes { input in output.withUnsafeMutableBytes { output in
            CCCrypt(CCOperation(kCCEncrypt),CCAlgorithm(kCCAlgorithmDES),CCOptions(kCCOptionECBMode),key.baseAddress,8,nil,input.baseAddress,16,output.baseAddress,16,&written)
        } } }
        guard status == kCCSuccess, written == 16 else { throw MacTab5Error.unavailable }
        return Data(output)
    }
    static func check(password:Data,isCancelled:@escaping () -> Bool = { false }) throws -> String {
        guard (1...8).contains(password.count),password.allSatisfy({ (0x20...0x7e).contains($0) }) else { throw MacTab5LocalError.invalid("请输入 1–8 位英文字符的 VNC 专用密码。") }
        return try withConnection(isCancelled:isCancelled) { read,send,_ in try negotiate(password:password,read:read,send:send) }
    }
    static func withConnection<T>(timeout:TimeInterval = 8,isCancelled:@escaping () -> Bool,operation:((Int) throws -> Data,(Data) throws -> Void,() -> String?) throws -> T) throws -> T {
        guard !isCancelled() else { throw MacTab5LocalError.invalid("连接验证已取消。") }
        let socket = Darwin.socket(AF_INET,SOCK_STREAM,0)
        guard socket >= 0 else { throw MacTab5Error.unavailable }
        defer { Darwin.close(socket) }
        var noSignal:Int32 = 1, noDelay:Int32 = 1
        guard setsockopt(socket,SOL_SOCKET,SO_NOSIGPIPE,&noSignal,socklen_t(MemoryLayout<Int32>.size)) == 0,
              setsockopt(socket,IPPROTO_TCP,TCP_NODELAY,&noDelay,socklen_t(MemoryLayout<Int32>.size)) == 0,
              fcntl(socket,F_SETFL,O_NONBLOCK) == 0 else { throw MacTab5Error.unavailable }
        let deadline = ProcessInfo.processInfo.systemUptime+min(90,max(1,timeout))
        func wait(_ events:Int16) throws {
            while true {
                guard !isCancelled() else { throw MacTab5LocalError.invalid("连接验证已取消。") }
                let remaining = deadline-ProcessInfo.processInfo.systemUptime
                guard remaining > 0 else { throw MacTab5LocalError.invalid("本机 VNC 连接验证超时；未自动重试。") }
                var fd = pollfd(fd:socket,events:events,revents:0)
                let result = poll(&fd,1,Int32(min(100,remaining*1000)))
                if result < 0, errno == EINTR { continue }
                guard result >= 0 else { throw MacTab5LocalError.invalid("本机 VNC 连接未完成；未自动重试。") }
                if result == 0 { continue }
                guard !isCancelled() else { throw MacTab5LocalError.invalid("连接验证已取消。") }
                if fd.revents & events != 0 { return }
                throw MacTab5LocalError.invalid("本机 VNC 连接已结束；未自动重试。")
            }
        }
        var address = sockaddr_in(); address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size); address.sin_family = sa_family_t(AF_INET); address.sin_port = UInt16(5900).bigEndian
        inet_pton(AF_INET,"127.0.0.1",&address.sin_addr)
        let connected = withUnsafePointer(to:&address) { $0.withMemoryRebound(to:sockaddr.self,capacity:1) { Darwin.connect(socket,$0,socklen_t(MemoryLayout<sockaddr_in>.size)) } }
        if connected != 0 {
            guard errno == EINPROGRESS else { throw MacTab5LocalError.invalid("127.0.0.1:5900 未连接；请检查系统屏幕共享。") }
            try wait(Int16(POLLOUT)); var error:Int32 = 0, size = socklen_t(MemoryLayout<Int32>.size)
            guard getsockopt(socket,SOL_SOCKET,SO_ERROR,&error,&size) == 0, error == 0 else { throw MacTab5LocalError.invalid("本机 VNC 服务不可用。") }
        }
        func read(_ count:Int) throws -> Data {
            guard (1...4096).contains(count) else { throw MacTab5Error.invalidPacket }
            var bytes = [UInt8](repeating:0,count:count), offset = 0
            while offset < count {
                try wait(Int16(POLLIN))
                let n = bytes.withUnsafeMutableBytes { recv(socket,$0.baseAddress!.advanced(by:offset),count-offset,0) }
                if n < 0, [EAGAIN,EWOULDBLOCK,EINTR].contains(errno) { continue }
                guard n > 0 else { throw MacTab5LocalError.invalid("VNC 连接已结束。") }; offset += n
            }
            return Data(bytes)
        }
        func send(_ bytes:Data) throws {
            var offset = 0
            while offset < bytes.count {
                try wait(Int16(POLLOUT))
                let n = bytes.withUnsafeBytes { Darwin.send(socket,$0.baseAddress!.advanced(by:offset),bytes.count-offset,0) }
                if n < 0, [EAGAIN,EWOULDBLOCK,EINTR].contains(errno) { continue }
                guard n > 0 else { throw MacTab5LocalError.invalid("VNC 连接已结束。") }; offset += n
            }
        }
        func headerNote() -> String? {
            guard !isCancelled(),ProcessInfo.processInfo.systemUptime < deadline else { return nil }
            func peek(_ count:Int) -> Data? {
                var bytes = [UInt8](repeating:0,count:count)
                let received = bytes.withUnsafeMutableBytes { recv(socket,$0.baseAddress!,count,MSG_PEEK) }
                return received == count ? Data(bytes):nil
            }
            // Nonblocking and optional. Inspect only a known update header;
            // never peek at pixel, clipboard, name or other message payloads.
            guard let type = peek(1),type[0] == 0,let prefix = peek(4),prefix[2] != 0 || prefix[3] != 0,
                  let header = peek(16) else { return nil }
            return updateHeaderNote(header)
        }
        return try operation(read,send,headerNote)
    }
    static func updateHeaderNote(_ header:Data) -> String? {
        guard header.count == 16 else { return nil }
        let bytes = [UInt8](header)
        func u16(_ offset:Int) -> Int { Int(bytes[offset])*256+Int(bytes[offset+1]) }
        guard bytes[0] == 0,u16(2) > 0 else { return nil }
        let encoding = Int32(bitPattern:bytes[12..<16].reduce(UInt32(0)) { ($0 << 8) | UInt32($1) })
        return "图像响应头（仅诊断）：rectangles=\(u16(2)), x=\(u16(4)), y=\(u16(6)), width=\(u16(8)), height=\(u16(10)), encoding=\(encoding)。"
    }
    static func negotiate(password:Data,read:(Int) throws -> Data,send:(Data) throws -> Void) throws -> String {
        let banner = try read(12)
        guard banner.starts(with:Data("RFB 003.".utf8)),banner.last == 10 else { throw MacTab5Error.invalidPacket }
        try send(Data("RFB 003.008\n".utf8))
        let count = Int(try read(1)[0]); guard count > 0 else { throw MacTab5LocalError.invalid("VNC 服务拒绝协议协商。") }
        let methods = try read(count)
        guard methods.contains(2) else { throw MacTab5LocalError.invalid("服务未提供 VNC 密码认证；不会使用无认证模式。") }
        try send(Data([2]))
        var reply = try response(challenge:read(16),password:password)
        defer { reply.resetBytes(in:0..<reply.count) }
        try send(reply)
        guard try read(4) == Data(repeating:0,count:4) else { throw MacTab5LocalError.invalid("VNC 密码未获接受；未重试，也未发送按键。") }
        let (width,height) = try sharedSize(read:read,send:send)
        return "VNC 认证与 RFB 初始化通过（\(width)×\(height)）。这不证明连接到当前桌面或能够解锁；未发送按键。"
    }
    static func sharedSize(read:(Int) throws -> Data,send:(Data) throws -> Void) throws -> (Int,Int) {
        try send(Data([1])) // Shared session: never disconnect an existing viewer.
        let info = [UInt8](try read(24)), width = Int(info[0])*256+Int(info[1]), height = Int(info[2])*256+Int(info[3])
        let nameLength = info[20...23].reduce(0) { $0*256+Int($1) }
        guard (1...32768).contains(width),(1...32768).contains(height),nameLength <= 4096 else { throw MacTab5Error.invalidPacket }
        if nameLength > 0 { _ = try read(nameLength) }
        return (width,height)
    }
}

/// One-use delayed authentication probe, never an unlock/input authorization.
/// Cancellation and expiry discard the pending secret before a connection starts.
final class MacVNCCheckAttempt {
    private let lock = NSLock()
    private var id:UUID?, password:Data?, due:TimeInterval = 0, expiry:TimeInterval = 0
    func begin(password:Data,delay:TimeInterval,now:TimeInterval) -> UUID {
        lock.lock(); defer { lock.unlock() }
        clear(); let next = UUID(); id = next; self.password = password
        due = now+delay; expiry = due+10; return next
    }
    func take(_ expected:UUID,now:TimeInterval) -> Data? {
        lock.lock(); defer { lock.unlock() }
        guard id == expected else { return nil }
        guard now <= expiry else { clear(); return nil }
        guard now >= due, let value = password else { return nil }
        password = nil; return value
    }
    func isCurrent(_ expected:UUID) -> Bool { lock.lock(); defer { lock.unlock() }; return id == expected }
    func finish(_ expected:UUID) -> Bool {
        lock.lock(); defer { lock.unlock() }; guard id == expected else { return false }; clear(); return true
    }
    func cancel() { lock.lock(); defer { lock.unlock() }; clear() }
    private func clear() { if var bytes = password { password = nil; bytes.resetBytes(in:0..<bytes.count) }; id = nil }
    deinit { clear() }
}

/// A fresh user action after authentication starts the keyboard stage. The
/// system Screen Sharing connection popover may activate another application
/// after ServerInit; successful authentication alone must never start typing.
final class MacVNCKeyboardStart {
    static let settleSeconds:TimeInterval = 3, waitSeconds:TimeInterval = 30
    private let lock = NSLock()
    private var id:UUID?, due:TimeInterval = 0, expiry:TimeInterval = 0, approved = false
    func begin(_ id:UUID,now:TimeInterval) {
        lock.lock(); defer { lock.unlock() }
        self.id = id; due = now+Self.settleSeconds; expiry = now+Self.waitSeconds; approved = false
    }
    func canApprove(_ id:UUID,now:TimeInterval) -> Bool {
        lock.lock(); defer { lock.unlock() }
        return self.id == id && !approved && now >= due && now < expiry
    }
    func approve(_ id:UUID,now:TimeInterval) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard self.id == id,!approved,now >= due,now < expiry else { return false }
        approved = true; return true
    }
    func consume(_ id:UUID,now:TimeInterval) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard self.id == id,approved,now < expiry else { return false }
        self.id = nil; approved = false; return true
    }
    func cancel() { lock.lock(); defer { lock.unlock() }; id = nil; approved = false }
}

final class MacUnlockConnectionWindow: NSWindowController, NSWindowDelegate {
    private static var lastResult = "尚未开始实际解锁测试；TAB5 一键解锁能力保持关闭。"
    private static var lastPresentation=UiText.text("unlock.test.not_started")
    private let password = NSSecureTextField(), status = MacBridgeSettingsStyle.note("")
    private let loginPassword = NSSecureTextField()
    private let keyboardProbe = MacVNCKeyboardProbe()
    private let attempt = MacVNCCheckAttempt()
    private let keyboardStart = MacVNCKeyboardStart()
    private var waitingKeyboardID:UUID?
    private lazy var continueKeyboard = MacSettingsButton(UiText.text("unlock.test.continue")) { [weak self] in self?.continueKeyboardCheck() }
    private var pending:DispatchWorkItem?, countdown:Timer?
    private var sleepObserver:NSObjectProtocol?
    private var busy = false
    private var restoreActivation:NSApplication.ActivationPolicy?
    private var foregroundReady = false
    private let enrollment:Bool
    private var verified:((Data) throws -> Void)?
    init(enrollment:Bool = false) {
        self.enrollment = enrollment
        super.init(window:MacBridgeSettingsStyle.window(UiText.text("unlock.test.title"),width:620,height:680,minimumHeight:500))
        window?.delegate = self
        sleepObserver = NSWorkspace.shared.notificationCenter.addObserver(forName:NSWorkspace.willSleepNotification,object:nil,queue:.main) { [weak self] _ in
            guard let self, self.busy else { return }; self.cancel(); UiText.set(self.status,UiText.text("unlock.test.sleep"))
        }
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("unlock.test.heading"),subtitle:UiText.text("unlock.test.subtitle"))
        page.add(MacBridgeSettingsStyle.note(UiText.text(enrollment ? "unlock.test.enroll_hint":"unlock.test.local_hint")))
        page.section(UiText.text("unlock.test.actual"))
        page.field(UiText.text("unlock.test.login_password"),loginPassword)
        page.add(MacBridgeSettingsStyle.note(UiText.text(enrollment ? "unlock.test.enroll_help":"unlock.test.login_help")))
        page.add(MacSettingsButton(UiText.text("unlock.test.start")) { [weak self] in self?.test(delay:0,unlock:true) })
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.test.countdown_help")))
        page.add(MacSettingsButton(UiText.text("unlock.test.keyboard")) { [weak self] in self?.test(delay:0,keyboard:true) })
        page.add(MacSettingsButton(UiText.text("unlock.test.local_keyboard")) { [weak self] in self?.localKeyboardCheck() })
        page.section(UiText.text("unlock.test.sample_section"))
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.test.steps")))
        page.field(UiText.text("unlock.test.sample"),keyboardProbe.field)
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.test.once")))
        page.section(UiText.text("unlock.test.vnc_section"))
        page.field(UiText.text("unlock.test.vnc_password"),password)
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.test.vnc_help")))
        page.add(MacBridgeSettingsStyle.note(UiText.text("unlock.test.vnc_auth")))
        page.add(MacSettingsButton(UiText.text("unlock.test.check_connection")) { [weak self] in self?.test(delay:0) })
        page.add(MacSettingsButton(UiText.text("unlock.test.check_delayed")) { [weak self] in self?.test(delay:15) })
        UiText.set(status,Self.lastPresentation)
        UiText.bind(loginPassword,slot:"accessibility") { $0.setAccessibilityLabel(UiText.get("unlock.test.login_password")) };UiText.bind(password,slot:"accessibility") { $0.setAccessibilityLabel(UiText.get("unlock.test.vnc_password")) }
        continueKeyboard.isEnabled = false
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[continueKeyboard,MacSettingsButton(UiText.text("unlock.test.cancel")) { [weak self] in self?.cancel() },MacSettingsButton(key: "common.close", role: .utility) { [weak self] in self?.window?.performClose(nil) }])
    }
    required init?(coder:NSCoder) { fatalError() }
    func open() {
        // A menu-bar agent can lose active/key status when the system VNC
        // server delivers HID input. Use the public ordinary-app presentation
        // for this window's lifetime, before any authentication or key event.
        if !foregroundReady {
            let previous = NSApp.activationPolicy()
            foregroundReady = previous == .regular || NSApp.setActivationPolicy(.regular)
            if foregroundReady,previous != .regular { restoreActivation = previous }
        }
        MacSettingsControls.open(self)
        if !foregroundReady { UiText.set(status,UiText.text("unlock.test.foreground_failed")) }
    }
    func beginEnrollment(_ password:Data,save:@escaping (Data) throws -> Void) {
        open(); verified = save
        test(delay:0,keyboard:true,supplied:password)
    }
    private func localKeyboardCheck() {
        guard !busy else { return }
        password.stringValue = ""; loginPassword.stringValue = ""
        busy = true; password.isEnabled = false; loginPassword.isEnabled = false
        let id = attempt.begin(password:Data(),delay:0,now:ProcessInfo.processInfo.systemUptime)
        UiText.set(status,UiText.text("unlock.test.self_prepare"))
        let probe = keyboardProbe, attempt = self.attempt
        DispatchQueue.global(qos:.userInitiated).async { [weak self] in
            let result:String
            do {
                guard let self else { throw MacTab5Error.unavailable }
                try probe.requireStart(); try self.awaitKeyboardStart(id,authenticated:false)
                try probe.begin(); try probe.waitForInputSource(isCancelled:{ !attempt.isCurrent(id) })
                DispatchQueue.main.async { [weak self] in
                    guard attempt.isCurrent(id) else { return }
                    if let self { UiText.set(self.status,UiText.text("unlock.test.self_sample")) }
                }
                let deadline = ProcessInfo.processInfo.systemUptime+20
                while true {
                    guard attempt.isCurrent(id),ProcessInfo.processInfo.systemUptime < deadline else { throw MacTab5LocalError.invalid("本机自检已取消或超时；不连接 VNC，不向登录密码框输入。") }
                    let value = try probe.read()
                    guard MacVNCUnlockTest.keyboardSample.hasPrefix(value) else { throw MacTab5LocalError.invalid("本机自检字符不匹配；不连接 VNC，不向登录密码框输入。") }
                    if value == MacVNCUnlockTest.keyboardSample { break }
                    Thread.sleep(forTimeInterval:0.025)
                }
                result = "本机键盘自检通过；未连接 VNC，未使用账户凭据。\n焦点状态："+probe.diagnostic+"\n"+probe.preparationNote
            } catch { result = (error as? MacTab5LocalError)?.localizedDescription ?? "本机自检未完成；不连接 VNC，不向登录密码框输入。" }
            let counts = probe.keyCounts
            probe.end()
            DispatchQueue.main.async { [weak self] in
                guard attempt.finish(id),let self else { return }
                self.busy = false; self.password.isEnabled = true; self.loginPassword.isEnabled = true
                let receipt = result+"（本测试框收到按下 \(counts.down) 次、抬起 \(counts.up) 次。）"
                Self.lastResult = receipt;Self.lastPresentation=UiText.text("unlock.test.diagnostic",receipt);UiText.set(self.status,Self.lastPresentation)
            }
        }
    }
    /// No keys, probe focus changes or app activation occur while waiting.
    /// The timer only updates our own status/button. A late/stale click cannot
    /// authorize a different connection, nor can a local self-check approve it.
    private func awaitKeyboardStart(_ id:UUID,authenticated:Bool = true,unlock:Bool = false) throws {
        let start = ProcessInfo.processInfo.systemUptime
        keyboardStart.begin(id,now:start)
        DispatchQueue.main.async { [weak self] in
            guard let self,self.attempt.isCurrent(id) else { return }
            self.waitingKeyboardID = id
            func update() {
                guard self.attempt.isCurrent(id),self.waitingKeyboardID == id else { return }
                let now = ProcessInfo.processInfo.systemUptime
                self.continueKeyboard.isEnabled = self.keyboardStart.canApprove(id,now:now)
                let purpose=UiText.text(unlock ? "unlock.test.purpose_unlock":"unlock.test.purpose_keyboard")
                let intro=authenticated ? UiText.text("unlock.test.auth_ready",purpose) : UiText.text("unlock.test.local_ready")
                UiText.set(self.status,UiText.text("unlock.test.join",intro,now < start+MacVNCKeyboardStart.settleSeconds
                    ? UiText.text("unlock.test.continue_soon")
                    : UiText.text("unlock.test.continue_remaining",max(0,Int(ceil(start+MacVNCKeyboardStart.waitSeconds-now))))))
            }
            update()
            self.countdown = Timer.scheduledTimer(withTimeInterval:0.25,repeats:true) { _ in update() }
        }
        defer {
            DispatchQueue.main.async { [weak self] in
                guard let self,self.waitingKeyboardID == id else { return }
                self.waitingKeyboardID = nil; self.continueKeyboard.isEnabled = false
                self.countdown?.invalidate(); self.countdown = nil
            }
        }
        while true {
            guard attempt.isCurrent(id) else { throw MacTab5LocalError.invalid("键盘验证已取消；未发送测试按键或登录输入。") }
            let now = ProcessInfo.processInfo.systemUptime
            guard now < start+MacVNCKeyboardStart.waitSeconds else {
                keyboardStart.cancel()
                throw MacTab5LocalError.invalid(authenticated
                    ? "等待“继续键盘验证”超时，连接已结束；未发送测试按键或登录输入，无需锁屏。"
                    : "本机自检等待“继续键盘验证”超时；未使用密码、未连接 VNC，无需锁屏。")
            }
            if keyboardStart.consume(id,now:now) { try keyboardProbe.requireStart(); return }
            Thread.sleep(forTimeInterval:0.05)
        }
    }
    private func continueKeyboardCheck() {
        guard busy,let id = waitingKeyboardID,attempt.isCurrent(id),NSApp.isActive,
              window?.isVisible == true,window?.isKeyWindow == true,
              keyboardStart.approve(id,now:ProcessInfo.processInfo.systemUptime) else { return }
        waitingKeyboardID = nil; continueKeyboard.isEnabled = false
        countdown?.invalidate(); countdown = nil
        UiText.set(status,UiText.text("unlock.test.settle"))
    }
    private func test(delay:TimeInterval,unlock:Bool = false,keyboard:Bool = false,supplied:Data? = nil) {
        guard !busy else { return }
        guard !(unlock || keyboard) || foregroundReady else {
            password.stringValue = ""; loginPassword.stringValue = ""
            UiText.set(status,UiText.text("unlock.test.foreground")); return
        }
        var bytes = Data(password.stringValue.utf8); password.stringValue = ""
        var login = supplied ?? Data(loginPassword.stringValue.utf8); loginPassword.stringValue = ""
        defer { bytes.resetBytes(in:0..<bytes.count) }
        defer { login.resetBytes(in:0..<login.count) }
        if unlock || keyboard {
            do { try MacARDConnection.validate(username:Data(NSUserName().utf8),password:login); if unlock { try MacVNCUnlockTest.validate(login) } }
            catch { UiText.raw(status,error.localizedDescription); return }
            if unlock,!AXIsProcessTrusted() { UiText.set(status,UiText.text("unlock.test.unlock_access")); return }
        }
        else { guard (1...8).contains(bytes.count),bytes.allSatisfy({ (0x20...0x7e).contains($0) }) else { UiText.set(status,UiText.text("unlock.test.vnc_invalid")); return } }
        busy = true; password.isEnabled = false; loginPassword.isEnabled = false
        let now = ProcessInfo.processInfo.systemUptime, due = now+delay
        let id = attempt.begin(password:unlock || keyboard ? login:bytes,delay:delay,now:now)
        if delay > 0 {
            UiText.set(status,UiText.text(unlock ? "unlock.test.unlock_delay":"unlock.test.connection_delay"))
            countdown = Timer.scheduledTimer(withTimeInterval:1,repeats:true) { [weak self] _ in
                guard let self, self.attempt.isCurrent(id) else { return }
                let remaining = max(0,Int(ceil(due-ProcessInfo.processInfo.systemUptime)))
                UiText.set(self.status,remaining > 0 ? UiText.text("unlock.test.countdown",remaining,UiText.text(unlock ? "unlock.test.countdown_unlock":"unlock.test.countdown_connection")) : UiText.text("unlock.test.working"))
            }
        }
        let work = DispatchWorkItem { [weak self] in self?.run(id,delayed:delay > 0,unlock:unlock,keyboard:keyboard) }
        pending = work; DispatchQueue.main.asyncAfter(deadline:.now()+delay,execute:work)
    }
    private func run(_ id:UUID,delayed:Bool,unlock:Bool,keyboard:Bool) {
        guard attempt.isCurrent(id) else { return }
        pending = nil; countdown?.invalidate(); countdown = nil
        guard var bytes = attempt.take(id,now:ProcessInfo.processInfo.systemUptime) else {
            _ = attempt.finish(id)
            busy = false; password.isEnabled = true; loginPassword.isEnabled = true; UiText.set(status,UiText.text("unlock.test.expired")); return
        }
        let lockObserved = MacScreenLockObservation.shared.displayedValue == true
        UiText.set(status,UiText.text(unlock ? "unlock.test.unlock_auth":keyboard ? "unlock.test.keyboard_auth":"unlock.test.vnc_connecting"))
        let attempt = self.attempt, probe = keyboardProbe
        DispatchQueue.global(qos:.userInitiated).async { [weak self] in
            var result:String
            var verifiedPassword:Data?
            do {
                if unlock {
                    result = try MacVNCUnlockTest.run(loginPassword:bytes,probe:probe,isCancelled:{ !attempt.isCurrent(id) },startKeyboard:{ [weak self] in
                        guard let self else { throw MacTab5Error.unavailable }; try self.awaitKeyboardStart(id,unlock:true)
                    },progress:{ message in
                        DispatchQueue.main.async { [weak self] in guard attempt.isCurrent(id) else { return }; if let self { UiText.set(self.status,UiText.text("unlock.test.diagnostic",message)) } }
                    })
                }
                else if keyboard {
                    result = try MacVNCUnlockTest.checkKeyboard(accountPassword:bytes,probe:probe,isCancelled:{ !attempt.isCurrent(id) },startKeyboard:{ [weak self] in
                        guard let self else { throw MacTab5Error.unavailable }; try self.awaitKeyboardStart(id)
                    })
                    if self?.enrollment == true { verifiedPassword = bytes }
                }
                else {
                    let connection = try MacVNCConnectionCheck.check(password:bytes,isCancelled:{ !attempt.isCurrent(id) })
                    result = delayed ? "仅检查连接：\(connection)\n\(lockObserved ? "开始连接时收到过锁屏通知。":"开始连接时未能确认锁屏状态。") 本次不会执行解锁。" : connection
                }
            }
            catch { result = (error as? MacTab5LocalError)?.localizedDescription ?? (unlock ? "解锁测试未完成，已停止且不重试。请自行检查密码框；可能有部分输入。":keyboard ? "Mac 账户键盘验证未完成；无需锁屏，不会自动重试。":"连接验证未完成；未重试，也未发送按键。") }
            bytes.resetBytes(in:0..<bytes.count)
            let savedResult = result, saveCandidate = verifiedPassword
            DispatchQueue.main.async { [weak self] in
                var verifiedPassword = saveCandidate, result = savedResult
                defer { if let size = verifiedPassword?.count { verifiedPassword?.resetBytes(in:0..<size) } }
                guard attempt.finish(id), let self else { return }
                if let verifiedPassword,let save = self.verified {
                    do { try save(verifiedPassword); result = "Mac 账户及公开键盘样本验证通过，密码已保存到本机钥匙串。请返回一键解锁设置，选择允许 Wi-Fi 解锁并保存。" }
                    catch { result = "验证通过，但密码未保存："+error.localizedDescription }
                    self.verified = nil
                }
                let labeled = (unlock ? "实际解锁测试结果：\n":keyboard ? "仅键盘检查结果（不会解锁）：\n":"")+result
                self.busy = false; self.password.isEnabled = true; self.loginPassword.isEnabled = true; Self.lastResult = labeled;Self.lastPresentation=UiText.text("unlock.test.diagnostic",labeled);UiText.set(self.status,Self.lastPresentation)
            }
        }
    }
    private func cancel() {
        verified = nil
        pending?.cancel(); pending = nil; countdown?.invalidate(); countdown = nil
        attempt.cancel(); keyboardStart.cancel(); waitingKeyboardID = nil; continueKeyboard.isEnabled = false
        busy = false; password.isEnabled = true; password.stringValue = ""; loginPassword.isEnabled = true; loginPassword.stringValue = ""
        UiText.set(status,UiText.text("unlock.test.cancelled"))
    }
    func windowShouldClose(_ sender:NSWindow) -> Bool {
        if busy { cancel() }
        else { password.stringValue = ""; loginPassword.stringValue = "" }
        return true
    }
    func windowWillClose(_ notification:Notification) {
        if let previous = restoreActivation { _ = NSApp.setActivationPolicy(previous); restoreActivation = nil }
        foregroundReady = false
    }
    deinit { pending?.cancel(); countdown?.invalidate(); attempt.cancel(); keyboardStart.cancel(); if let sleepObserver { NSWorkspace.shared.notificationCenter.removeObserver(sleepObserver) } }
}
