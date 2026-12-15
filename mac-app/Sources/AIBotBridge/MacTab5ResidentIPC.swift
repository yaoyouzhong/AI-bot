import AppKit
import Darwin
import Security

/// Same-build, same-login-session local CLI only. One request per connection.
final class MacTab5ResidentIPC {
    typealias DispatchCheck = (String, String, @escaping () -> Bool) async throws -> MacTab5UIAutomation.Result
    private let source: DispatchSourceRead
    private static func path(_ pid: pid_t) -> URL {
        URL(fileURLWithPath: "/private/tmp/ai-tab5-\(getuid())-\(pid)/check.sock")
    }
    private static func sameBuild(_ code: SecCode) throws -> Data {
        var binary: SecStaticCode?, info: CFDictionary?
        guard SecCodeCheckValidity(code, [], nil) == errSecSuccess,
              SecCodeCopyStaticCode(code, [], &binary) == errSecSuccess, let binary,
              SecCodeCopySigningInformation(binary, SecCSFlags(rawValue: kSecCSSigningInformation), &info) == errSecSuccess,
              let hash = (info as NSDictionary?)?[kSecCodeInfoUnique] as? Data, !hash.isEmpty
        else { throw MacTab5Error.identity }
        return hash
    }
    private static func verify(_ socket: MacClaudeLocalSocket) throws {
        var peer = try socket.residentPeer()
        var local = audit_token_t()
        var count = mach_msg_type_number_t(MemoryLayout<audit_token_t>.size / MemoryLayout<integer_t>.size)
        let capacity = Int(count)
        let result = withUnsafeMutablePointer(to: &local) {
            $0.withMemoryRebound(to: integer_t.self, capacity: capacity) {
                task_info(mach_task_self_, task_flavor_t(TASK_AUDIT_TOKEN), $0, &count)
            }
        }
        // Same effective UID (also checked by getpeereid) and audit session.
        guard result == KERN_SUCCESS, Int(count) == capacity, getuid() != 0, geteuid() == getuid(),
              peer.val.1 == getuid(), peer.val.6 == local.val.6,
              local.val.6 != 0, local.val.6 != UInt32.max else { throw MacTab5Error.identity }
        let token = withUnsafeBytes(of: &peer) { Data($0) }
        var me: SecCode?, other: SecCode?
        guard SecCodeCopySelf([], &me) == errSecSuccess, let me,
              SecCodeCopyGuestWithAttributes(nil, [kSecGuestAttributeAudit: token] as CFDictionary, [], &other) == errSecSuccess,
              let other, try sameBuild(me) == sameBuild(other) else { throw MacTab5Error.identity }
    }
    static func validate(_ op: String, _ device: String) throws {
        guard MacTab5Protocol.isHex(device, count: 12) else { throw MacTab5Error.invalidPacket }
        if op != "inspect" { _ = try MacTab5ResidentCheck.Step(op) }
    }
    convenience init(service: MacTab5Service) throws {
        try self.init { [weak service] op, device, live in
            guard let service else { throw MacTab5Error.unavailable }
            return try await service.residentCheck(op, device: device, authorized: live)
        }
    }
    init(dispatch: @escaping DispatchCheck) throws {
        let path = Self.path(getpid()), folder = path.deletingLastPathComponent()
        guard getuid() != 0, geteuid() == getuid(), mkdir(folder.path, 0o700) == 0 else { throw MacTab5Error.identity }
        var listener: Int32 = -1
        do {
            listener = try MacClaudeLocalSocket.listen(at: path)
            guard fcntl(listener, F_SETFL, O_NONBLOCK) == 0 else { throw MacTab5Error.unavailable }
        } catch {
            if listener >= 0 { Darwin.close(listener) }
            unlink(path.path); rmdir(folder.path)
            throw error
        }
        let fd = listener
        let events = DispatchSource.makeReadSource(fileDescriptor: fd, queue: DispatchQueue(label: "ai.tab5.local"))
        source = events
        events.setCancelHandler {
            Darwin.close(fd); unlink(path.path); rmdir(folder.path)
        }
        events.setEventHandler { [weak self] in
            guard let self, !self.source.isCancelled,
                  let peer = try? MacClaudeLocalSocket(accepting: fd) else { return }
            let gate = self.source
            gate.suspend()
            Task.detached {
                defer { gate.resume() }
                do {
                    try Self.verify(peer)
                    let request = try peer.reply(until: ProcessInfo.processInfo.systemUptime + 2)
                    guard request.count == 3, let op = request["op"] as? String,
                          let device = request["device"] as? String, let nonce = request["nonce"] as? String,
                          MacTab5Protocol.isHex(nonce, count: 32) else { throw MacTab5Error.invalidPacket }
                    try Self.validate(op, device)
                    let live = { !gate.isCancelled && peer.residentConnected }
                    guard live() else { throw MacTab5Error.unavailable }
                    let receipt: MacTab5UIAutomation.Result
                    do { receipt = try await dispatch(op, device, live) }
                    catch let reason as MacTab5ResidentCheck.Denial {
                        try peer.send(MacTab5Protocol.json(["ok":false,"nonce":nonce,"error":reason.rawValue]) + Data([10]),
                                      until: ProcessInfo.processInfo.systemUptime + 1)
                        return
                    }
                    guard live(), receipt.status == 2 else { throw MacTab5Error.unconfirmed }
                    let body: [String: Any] = ["operation": op, "request": receipt.request, "page": receipt.page,
                        "width": receipt.width, "height": receipt.height, "open": receipt.open, "provider": receipt.provider]
                    try peer.send(MacTab5Protocol.json(["ok": true, "nonce": nonce, "body": body]) + Data([10]),
                                  until: ProcessInfo.processInfo.systemUptime + 1)
                } catch {
                    try? peer.send(Data("{\"ok\":false}\n".utf8), until: ProcessInfo.processInfo.systemUptime + 1)
                }
            }
        }
        events.resume()
    }
    func stop() { source.cancel() }
    deinit { stop() }

    static func call(_ op: String, _ device: String, pid: pid_t) throws -> [String: Any] {
        try validate(op, device)
        let deadline = ProcessInfo.processInfo.systemUptime + 14
        let peer = try MacClaudeLocalSocket(path: path(pid), peerPID: pid, until: deadline)
        try verify(peer)
        let nonce = MacTab5Protocol.identifier()
        try peer.send(MacTab5Protocol.json(["op": op, "device": device, "nonce": nonce]) + Data([10]), until: deadline)
        let reply = try peer.reply(until: deadline)
        guard reply["nonce"] as? String == nonce, MacTab5Protocol.isBoolean(reply["ok"]) else { throw MacTab5Error.unconfirmed }
        if reply["ok"] as? Bool == false, let name = reply["error"] as? String,
           let reason = MacTab5ResidentCheck.Denial(rawValue:name) { throw reason }
        guard reply["ok"] as? Bool == true, let body = reply["body"] as? [String: Any],
              body["operation"] as? String == op, let request = body["request"] as? String,
              MacTab5Protocol.isHex(request, count: 32) else { throw MacTab5Error.unconfirmed }
        return body
    }
    static func run(_ args: [String]) -> Int32 {
        guard args.count == 2, (try? validate(args[0], args[1])) != nil else { return 2 }
        do {
            guard let id = Bundle.main.bundleIdentifier else { throw MacTab5Error.identity }
            let apps = NSRunningApplication.runningApplications(withBundleIdentifier: id).filter {
                !$0.isTerminated && $0.processIdentifier != getpid()
            }
            guard apps.count == 1 else { throw MacTab5Error.unavailable }
            let body = try call(args[0], args[1], pid: apps[0].processIdentifier)
            FileHandle.standardOutput.write(try MacTab5Protocol.json(["ok": true, "body": body]) + Data([10]))
            return 0
        } catch let reason as MacTab5ResidentCheck.Denial {
            fputs(reason.rawValue + "\n", stderr); return 1
        } catch MacTab5Error.identity {
            fputs("local_identity\n", stderr); return 1
        } catch { fputs("resident_unavailable\n", stderr); return 1 }
    }
}
