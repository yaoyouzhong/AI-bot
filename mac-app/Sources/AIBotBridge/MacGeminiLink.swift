import Foundation
import Darwin
import Security

/// The bridge and the App-managed process run the identical signed executable.
/// No LAN listener, reusable grant, shell, or provider credentials in IPC.
final class MacGeminiLink {
    private static let tool = "/Applications/Antigravity.app/Contents/Resources/bin/language_server"
    private static let folder = URL(fileURLWithPath: "/private/tmp/ai-gemini-\(getuid())", isDirectory: true)
    private static var now: TimeInterval { ProcessInfo.processInfo.systemUptime }
    private let lock = NSLock()
    private var seen = -TimeInterval.infinity
    private let timer = DispatchSource.makeTimerSource(queue: DispatchQueue(label: "ai.gemini.availability", qos: .utility))

    init() {
        timer.schedule(deadline: .now(), repeating: 2)
        timer.setEventHandler { [weak self] in
            guard let self else { return }
            let ok = Self.probe()
            self.lock.withLock { self.seen = ok ? Self.now : -.infinity }
        }
        timer.resume()
    }
    deinit { timer.cancel() }
    var ready: Bool { lock.withLock { (0..<5).contains(Self.now - seen) } }

    // Require both the official manager process and its signed tool. The
    // inherited path alone is not proof of a managed launch.
    static func managed() -> Bool {
        guard let raw = getenv("ANTIGRAVITY_AGENTAPI_EXE"), String(cString: raw) == tool,
              getppid() > 1, getuid() != 0, getuid() == geteuid() else { return false }
        let parent = getppid()
        var path = [CChar](repeating: 0, count: 4096)
        guard proc_pidpath(parent, &path, UInt32(path.count)) > 0,
              [tool, "/Applications/Antigravity.app/Contents/MacOS/Antigravity"].contains(String(cString:path)) else { return false }
        var code: SecCode?, executable: SecStaticCode?, signer: SecRequirement?
        let rule = "anchor apple generic and certificate leaf[subject.OU] = \"EQHXZ8M8AV\""
        return SecRequirementCreateWithString(rule as CFString, [], &signer) == errSecSuccess &&
            SecCodeCopyGuestWithAttributes(nil,[kSecGuestAttributePid:parent] as CFDictionary,[],&code) == errSecSuccess &&
            code.map { SecCodeCheckValidity($0, [], signer) == errSecSuccess } == true &&
            SecStaticCodeCreateWithPath(URL(fileURLWithPath:tool) as CFURL, [], &executable) == errSecSuccess &&
            executable.map { SecStaticCodeCheckValidity($0, SecCSFlags(rawValue:kSecCSDoNotValidateResources), signer) == errSecSuccess } == true &&
            getppid() == parent
    }

    static func accepted(_ bytes: Data, conversation: String) -> UUID? {
        guard bytes.count <= 4096, let text = String(data:bytes,encoding:.utf8),
              let id = UUID(uuidString:conversation) else { return nil }
        let ids = text.split { !$0.isHexDigit && $0 != "-" }.compactMap { UUID(uuidString:String($0)) }
        return ids == [id] ? id : nil
    }

    private static func run(_ args: [String]) -> MacGeminiSidecar.Outcome {
        guard args.count == 6 else { return .notStarted }
        let process = Process(), pipe = Pipe(), done = DispatchSemaphore(value:0)
        process.executableURL = URL(fileURLWithPath:tool)
        process.arguments = args
        process.standardInput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        process.standardOutput = pipe
        process.terminationHandler = { _ in done.signal() }
        do { try process.run() } catch { return .notStarted }
        // Official acknowledgements are short. Never wait for EOF from a
        // descendant, persist stdout, or retry after dispatch.
        guard done.wait(timeout:.now()+12) == .success else {
            if process.isRunning { process.terminate() }
            return .uncertain
        }
        let fd = pipe.fileHandleForReading.fileDescriptor
        guard process.terminationStatus == 0, fcntl(fd,F_SETFL,O_NONBLOCK) == 0 else { return .uncertain }
        var bytes = [UInt8](repeating:0,count:4097)
        let limit = bytes.count
        let n = Darwin.read(fd,&bytes,limit)
        guard n > 0 else { return .uncertain }
        return .finished(exit:0,acceptedConversation:accepted(Data(bytes.prefix(n)),conversation:args[4]))
    }

    private static func validFolder() -> Bool {
        var info = stat()
        return lstat(folder.path,&info) == 0 && info.st_uid == getuid() &&
            info.st_mode & S_IFMT == S_IFDIR && info.st_mode & 0o077 == 0
    }
    private static func connect() throws -> MacClaudeLocalSocket {
        guard validFolder() else { throw MacTab5Error.unavailable }
        let deadline = now + 1.2
        for name in try FileManager.default.contentsOfDirectory(atPath:folder.path) {
            guard let pid = pid_t(name), pid > 1, String(pid) == name, kill(pid,0) == 0,
                  let socket = try? MacClaudeLocalSocket(path:folder.appendingPathComponent(name),peerPID:pid,until:deadline),
                  (try? MacTab5ResidentIPC.verify(socket)) != nil else { continue }
            if let hello = try? socket.reply(until:deadline), hello["hello"] as? String == "gemini-1" { return socket }
        }
        throw MacTab5Error.unavailable
    }
    static func probe() -> Bool { (try? connect()) != nil }

    func submit(_ id: String, _ message: String, _ current: () -> Bool) -> MacGeminiReply.Receipt {
        guard ready, current(), let peer = try? Self.connect() else { return .offline }
        return Self.exchange(peer,id,message,current)
    }
    static func exchange(_ peer: MacClaudeLocalSocket, _ id: String, _ message: String,
                         _ current: () -> Bool) -> MacGeminiReply.Receipt {
        guard MacGeminiSidecar.validID(id), MacGeminiReply.valid(message), current() else { return .failed }
        var dispatched = false
        do {
            let deadline = now + 1.2
            try peer.send(MacTab5Protocol.json(["prepare":id]) + Data([10]),until:deadline)
            let prepared = try peer.reply(until:deadline)
            guard let ticket = prepared["ticket"] as? String, MacGeminiSidecar.validID(ticket) else { return .offline }
            let request = try MacTab5Protocol.json(["ticket":ticket,"conversation":id,"message":message])
            guard current(), now < deadline else { return .failed }
            dispatched = true
            try peer.send(request + Data([10]),until:deadline)
            let answer = try peer.reply(until:now+16)
            guard answer["ticket"] as? String == ticket, answer["conversation"] as? String == id else { return .unknown }
            switch MacTab5Protocol.integer(answer["result"]) {
            case 1: return .sent
            case 0: return .failed
            default: return .unknown
            }
        } catch { return dispatched ? .unknown : .offline }
    }

    static func handle(_ peer: MacClaudeLocalSocket, _ helper: MacGeminiSidecar) throws {
        let deadline = now + 2.5
        try peer.send(Data("{\"hello\":\"gemini-1\"}\n".utf8),until:deadline)
        let hello = try peer.reply(until:deadline)
        guard hello.count == 1, let id = hello["prepare"] as? String else { return }
        var ticket = ""
        helper.prepare(id) { ticket = $0 }
        guard !ticket.isEmpty else { return }
        try peer.send(MacTab5Protocol.json(["ticket":ticket]) + Data([10]),until:deadline)
        let body = try peer.reply(until:deadline,limit:16384)
        guard body.count == 3, body["ticket"] as? String == ticket, body["conversation"] as? String == id,
              let message = body["message"] as? String, peer.residentConnected else { return }
        var result = 2
        helper.deliver(ticket,conversation:id,message:message) { _,_,status in result = status }
        try peer.send(MacTab5Protocol.json(["ticket":ticket,"conversation":id,"result":result]) + Data([10]),until:now+1)
    }

    static func serve() -> Int32 {
        guard managed(), mkdir(folder.path,0o700) == 0 || errno == EEXIST, validFolder() else { return 2 }
        let file = folder.appendingPathComponent(String(getpid()))
        guard let fd = try? MacClaudeLocalSocket.listen(at:file) else { return 3 }
        defer { Darwin.close(fd); unlink(file.path) }
        while getppid() > 1 {
            var pollItem = pollfd(fd:fd,events:Int16(POLLIN),revents:0)
            if poll(&pollItem,1,2000) <= 0 { continue }
            autoreleasepool {
                guard let peer = try? MacClaudeLocalSocket(accepting:fd),
                      (try? MacTab5ResidentIPC.verify(peer)) != nil, managed() else { return }
                let helper = MacGeminiSidecar(managed:{ managed() && peer.residentConnected },run:run)
                try? handle(peer,helper)
            }
        }
        return 0
    }
}
