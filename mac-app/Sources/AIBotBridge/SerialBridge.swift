import Darwin
import Foundation

final class SerialBridge {
    private static let prefix = "@AIBOT "
    private static let maximumLineBytes = 6_144
    private let queue = DispatchQueue(label: "AI-bot.serial-bridge")
    private let lock = NSLock()
    let languageState = MacDeviceLanguageState()
    private let connectionState = MacSerialConnectionState()
    private let status: () -> MacStatusSnapshot
    private let lanConfiguration: () -> (host: String, port: UInt16, token: String)?
    private let resources: () -> [MacResourcePayload]
    // Protected by lock; valid only for the current serial connection.
    private var acknowledgedResources = MacAcknowledgedResources()
    private let enabled: () -> Bool
    private var activeDescriptor: Int32 = -1
    private var stopped = false
    var connectionDetail: String { connectionState.snapshot().detail }
    private func noteProbe(_ value: String) { connectionState.setDetail(value) }
    private var pauseUntil: UInt64 = 0
    private var paused: Bool { DispatchTime.now().uptimeNanoseconds < pauseUntil }

    var transmissionPaused: Bool {
        lock.lock()
        defer { lock.unlock() }
        return paused
    }

    func pauseTransmission() throws {
        lock.lock()
        defer { lock.unlock() }
        guard activeDescriptor >= 0 else { throw DeviceAdminError.unavailable }
        pauseUntil = DispatchTime.now().uptimeNanoseconds + 30_000_000_000
    }

    func resumeTransmission() {
        lock.lock()
        pauseUntil = 0
        lock.unlock()
    }

    func requestDevice(type: String, replyType: String, confirm: Bool = false) async throws -> USBDeviceReply {
        try await withCheckedThrowingContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).async { [self] in
                do { continuation.resume(returning: try requestDeviceSync(type: type, replyType: replyType, confirm: confirm)) }
                catch { continuation.resume(throwing: error) }
            }
        }
    }

    func setDisplayLanguage(_ language: String) async throws -> DeviceInfo {
        try await withCheckedThrowingContinuation { continuation in
            DispatchQueue.global(qos:.userInitiated).async { [self] in
                lock.lock();defer { lock.unlock() }
                do {
                    guard MacDeviceDisplayLanguage.supported(language) else { throw DeviceAdminError.invalidTarget }
                    let beforeReply=try requestDeviceLocked(type:"device_info_request",replyType:"device_info")
                    guard beforeReply.ok,let before=beforeReply.data,let identity=MacDeviceDisplayLanguage.observation(before) else { languageState.observe(nil);throw DeviceAdminError.invalidResponse }
                    if identity.language==language { languageState.observe(before);continuation.resume(returning:before);return }
                    var failure: Error?
                    do {
                        let ack=try requestDeviceLocked(type:"display_language",replyType:"display_language_ack",language:language)
                        if !ack.ok || ack.displayLanguage != language { throw DeviceAdminError.unconfirmed }
                    } catch { failure=error }
                    let afterReply=try requestDeviceLocked(type:"device_info_request",replyType:"device_info")
                    guard afterReply.ok,let after=afterReply.data,let result=MacDeviceDisplayLanguage.observation(after),result.id==identity.id else { languageState.observe(nil);throw DeviceAdminError.invalidResponse }
                    languageState.observe(after)
                    if let failure { throw failure }
                    guard result.language==language else { throw DeviceAdminError.unconfirmed }
                    continuation.resume(returning:after)
                } catch { continuation.resume(throwing:error) }
            }
        }
    }

    private func requestDeviceSync(type: String, replyType: String, confirm: Bool) throws -> USBDeviceReply {
        lock.lock();defer { lock.unlock() }
        return try requestDeviceLocked(type:type,replyType:replyType,confirm:confirm)
    }
    private func requestDeviceLocked(type: String,replyType: String,confirm: Bool=false,language: String?=nil) throws -> USBDeviceReply {
        guard activeDescriptor >= 0, !paused || type == "device_info_request" else {
            throw DeviceAdminError.unavailable
        }
        let id = UInt32.random(in: 1...UInt32.max)
        var fields: [String:Any] = ["version":1,"type":type,"request_id":id,"confirm":confirm]
        if let language { fields["language"]=language }
        let frame = Self.jsonLine(fields)
        guard Self.write(frame, to: activeDescriptor) else { throw DeviceAdminError.connectionFailed }
        let deadline = DispatchTime.now().uptimeNanoseconds + 3_000_000_000
        var buffer = Data()
        while DispatchTime.now().uptimeNanoseconds < deadline {
            var bytes = [UInt8](repeating: 0, count: 512)
            let count = bytes.withUnsafeMutableBytes { Darwin.read(activeDescriptor, $0.baseAddress, $0.count) }
            if count > 0 {
                buffer.append(contentsOf: bytes.prefix(count))
                while let newline = buffer.firstIndex(of: 10) {
                    let line = String(decoding: buffer[..<newline], as: UTF8.self)
                    buffer.removeSubrange(...newline)
                    if let reply = Self.parseDeviceReply(line, type: replyType, requestId: id) { return reply }
                }
                if buffer.count > Self.maximumLineBytes { throw DeviceAdminError.invalidResponse }
            } else if count < 0 && errno != EAGAIN && errno != EWOULDBLOCK {
                throw DeviceAdminError.connectionFailed
            }
            usleep(10_000)
        }
        throw DeviceAdminError.unconfirmed
    }

    static func parseDeviceReply(_ line: String, type: String, requestId: UInt32) -> USBDeviceReply? {
        guard line.hasPrefix(prefix), requestId != 0,
              let reply = try? JSONDecoder().decode(USBDeviceReply.self, from: Data(line.dropFirst(prefix.count).utf8)),
              reply.version == 1, reply.type == type, reply.request_id == requestId else { return nil }
        return reply
    }

    init(status: @escaping () -> MacStatusSnapshot,
         lanConfiguration: @escaping () -> (host: String, port: UInt16, token: String)?,
         resources: @escaping () -> [MacResourcePayload] = { [] }, enabled: @escaping () -> Bool = { true }) {
        self.status = status
        self.lanConfiguration = lanConfiguration
        self.resources = resources
        self.enabled = enabled
    }

    var portName: String? { connectionState.snapshot().port }
    var espUpdate: (port: String?, id: String?, firmware: String?) {
        let snapshot = connectionState.snapshot()
        return (snapshot.port, snapshot.handshake?.deviceId, snapshot.handshake?.firmware)
    }
    var deviceHost: String? { connectionState.snapshot().host }
    func weatherOnline(_ id: String?) -> Bool {
        !isStopped && enabled() && connectionState.weatherOnline(id)
    }

    var espVerifiedHandshake: MacESPVerifiedHandshake? { connectionState.verifiedHandshake() }

    func start(deferringFirstProbeOf port: String? = nil) {
        lock.lock()
        stopped = false
        lock.unlock()
        queue.async { [weak self] in self?.run(deferringFirstProbeOf: port) }
    }

    func stop() {
        notifyHostGoingAway()
        lock.lock()
        stopped = true
        lock.unlock()
    }

    // Called from a worker, never the UI/serial queue. The barrier proves that
    // run(path:) has closed its descriptor before esptool opens the device.
    func stopAndWait() {
        stop()
        queue.sync {}
    }

    @discardableResult
    func sendDisplayMode(_ mode: String) -> Bool {
        guard Self.displayModes.contains(mode) else { return false }
        return send(Self.controlFrame(type: "display", field: "mode", value: mode))
    }

    @discardableResult
    func sendBrightness(_ level: Int) -> Bool {
        send(Self.controlFrame(type: "brightness", field: "level", value: min(100, max(0, level))))
    }

    func sendMetrics(_ metrics:SystemMetricsSnapshot) {
        // A media upload owns the port; never block the UI sampler behind it.
        guard lock.try() else{return}
        defer{lock.unlock()}
        guard enabled(),activeDescriptor>=0,!paused,let frame=Self.metricsFrame(metrics) else{return}
        _ = Self.write(frame,to:activeDescriptor)
    }
    static func metricsFrame(_ metrics:SystemMetricsSnapshot)->Data? {
        let stamp=ISO8601DateFormatter();stamp.formatOptions=[.withInternetDateTime,.withFractionalSeconds]
        let payload:[String:Any]=["version":1,"type":"metrics","data":["cpuPercent":metrics.cpuPercent,"memoryPercent":metrics.memoryPercent,"uploadBytesPerSecond":metrics.uploadBytesPerSecond,"downloadBytesPerSecond":metrics.downloadBytesPerSecond,"updatedAt":stamp.string(from:metrics.updatedAt)]]
        guard let json=try? JSONSerialization.data(withJSONObject:payload) else{return nil}
        var frame=Data("@AIBOT ".utf8);frame.append(json);frame.append(10);return frame
    }

    func notifyHostGoingAway() {
        let frame = Self.controlFrame(type: "host_going_away")
        for attempt in 0..<3 {
            _ = send(frame)
            if attempt < 2 { usleep(25_000) }
        }
    }

    @discardableResult
    func sendResource(kind: MacBinaryResourceKind, data: Data) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        guard activeDescriptor >= 0, !paused else { return false }
        if acknowledgedResources.contains(kind, data) { return true }
        guard let chunks = try? MacBinaryResourceProtocol.createChunks(
            kind: kind, data: data, transferId: arc4random()) else { return false }
        acknowledgedResources.invalidate(kind)
        var nextHeartbeat = ProcessInfo.processInfo.systemUptime
        for chunk in chunks {
            if ProcessInfo.processInfo.systemUptime >= nextHeartbeat {
                guard let frame = Self.statusFrame(status()), Self.write(frame, to: activeDescriptor) else { return false }
                nextHeartbeat = ProcessInfo.processInfo.systemUptime + 2
            }
            var acknowledged = false
            for _ in 0..<3 where !acknowledged {
                guard Self.write(chunk.wireBytes, to: activeDescriptor) else { return false }
                acknowledged = Self.waitForResourceAck(from: activeDescriptor,
                    transferId: chunk.transferId, sequence: chunk.sequence)
            }
            if !acknowledged { return false }
        }
        acknowledgedResources.record(kind, data)
        return true
    }

    @discardableResult
    func provisionLan(port override: UInt16? = nil, pauseAfter: Bool = false) -> Bool {
        guard let configuration = lanConfiguration(), configuration.token.utf8.count >= 32,
              PrivateIPv4Address.isValid(configuration.host) else { return false }
        let frame = Self.lanFrame(host: configuration.host, port: override ?? configuration.port, token: configuration.token)
        guard pauseAfter else { return send(frame) }
        lock.lock(); defer { lock.unlock() }
        guard activeDescriptor >= 0, !paused, Self.write(frame,to:activeDescriptor) else { return false }
        pauseUntil = DispatchTime.now().uptimeNanoseconds + 30_000_000_000
        return true
    }

    // Small-screen probing holds an exclusive lease for several seconds.
    // Let a paired TAB5 claim its port first. A stale path must not hide an
    // ESP that later reuses the port, so defer it for just one scan.
    static func probePorts(_ ports: [String], deferred: inout String?) -> [String] {
        guard let path = deferred else { return ports }
        deferred = nil
        return ports.filter { $0 != path }
    }

    private func run(deferringFirstProbeOf port: String?) {
        var deferred = port
        while !isStopped {
            let discovered = Self.candidatePorts()
            let ports = Self.probePorts(discovered, deferred: &deferred)
            if discovered.isEmpty { noteProbe("未发现 USB 串口") }
            for path in ports where !isStopped && enabled() {
                run(path: path)
            }
            wait(milliseconds: 3_000)
        }
    }

    private func run(path: String) {
        guard MacSerialPortLease.acquire(path) else { return }
        noteProbe("正在识别 " + URL(fileURLWithPath:path).lastPathComponent)
        defer { MacSerialPortLease.release(path) }
        let descriptor = Darwin.open(path, O_RDWR | O_NOCTTY | O_NONBLOCK)
        guard descriptor >= 0 else { noteProbe("串口打开失败（\(errno)）"); return }
        defer {
            clearActive(descriptor)
            Darwin.close(descriptor)
        }
        guard Self.configure(descriptor) else { noteProbe("串口速率设置失败（\(errno)）"); return }
        wait(milliseconds: 1_200)
        guard !isStopped else { return }
        tcflush(descriptor, TCIOFLUSH)
        guard Self.write(Self.controlFrame(type: "ping"), to: descriptor),
              let handshake = Self.waitForPong(
                from: descriptor, stopped: { [weak self] in self?.isStopped ?? true }) else { noteProbe("未收到小屏握手回执"); return }

        noteProbe("USB 握手已确认")
        setActive(descriptor, path: path, handshake: handshake)
        _ = provisionLan()
        var nextDeviceProbeAt = Date().addingTimeInterval(handshake.deviceHost == nil ? 5 : 30)
        while !isStopped && enabled() {
            if transmissionPaused { wait(milliseconds: 100); continue }
            // This worker remains inside run(path:) for the connection lifetime.
            // Drain temporary Foundation objects after each complete USB cycle.
            let keepRunning = autoreleasepool { () -> Bool in
                if Date() >= nextDeviceProbeAt {
                    refreshDeviceHost(descriptor)
                    nextDeviceProbeAt = Date().addingTimeInterval(deviceHost == nil ? 5 : 30)
                }
                for resource in resources() {
                    _ = sendResource(kind: resource.kind, data: resource.data)
                }
                let snapshot = status()
                guard let frame = Self.statusFrame(snapshot) else { noteProbe("状态消息超过 USB 长度限制，未发送"); return false }
                let encoder = JSONEncoder(); encoder.dateEncodingStrategy = .iso8601
                let originalBytes = (try? encoder.encode(StatusEnvelope(version:1,type:"status",data:snapshot)).count).map { $0 + Self.prefix.utf8.count + 1 } ?? 0
                noteProbe("USB 握手已确认 · 状态 \(originalBytes) → \(frame.count) 字节")
                guard send(frame, skipWhenPaused: true) else { noteProbe("USB 写入失败，等待重新识别"); return false }
                return true
            }
            guard keepRunning else { return }
            wait(milliseconds: 2_000)
        }
    }

    private var isStopped: Bool {
        lock.lock()
        defer { lock.unlock() }
        return stopped
    }

    private func setActive(_ descriptor: Int32, path: String, handshake: SerialHandshake) {
        lock.lock()
        acknowledgedResources.reset()
        languageState.handshake(id:handshake.deviceId,language:handshake.displayLanguage,supported:handshake.displayLanguageSupported)
        activeDescriptor = descriptor
        connectionState.setConnection(port: path, host: handshake.deviceHost, handshake: handshake)
        lock.unlock()
    }

    private func clearActive(_ descriptor: Int32) {
        lock.lock()
        if activeDescriptor == descriptor {
            acknowledgedResources.reset()
            activeDescriptor = -1
            languageState.observe(nil)
            connectionState.setConnection(port: nil, host: nil)
        }
        lock.unlock()
    }

    private func send(_ data: Data, skipWhenPaused: Bool = false) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        guard activeDescriptor >= 0 else { return false }
        if paused { return skipWhenPaused }
        return Self.write(data, to: activeDescriptor)
    }

    private func refreshDeviceHost(_ descriptor: Int32) {
        lock.lock()
        defer { lock.unlock() }
        guard activeDescriptor == descriptor, !paused,
              Self.write(Self.controlFrame(type: "ping"), to: descriptor),
              let handshake = Self.waitForPong(from: descriptor, stopped: { false }) else { return }
        connectionState.setConnection(port:portName,host:handshake.deviceHost,handshake:handshake)
        languageState.handshake(id:handshake.deviceId,language:handshake.displayLanguage,supported:handshake.displayLanguageSupported)
    }

    private func wait(milliseconds: UInt32) {
        var remaining = milliseconds
        while remaining > 0 && !isStopped {
            let step = min(remaining, 100)
            usleep(step * 1_000)
            remaining -= step
        }
    }

    static let displayModes: Set<String> = [
        "auto", "dual", "weather", "stocks", "quotas", "domestic", "system", "music", "pet", "screensaver",
        "claude", "codex", "activity", "antigravity", "domestic_alibaba", "domestic_kimi", "domestic_minimax", "domestic_deepseek", "domestic_zhipu", "domestic_stepfun", "domestic_baidu", "domestic_xiaomi"
    ]

    static func isCandidateDeviceName(_ name: String) -> Bool {
        ["cu.wchusbserial", "cu.usbserial", "cu.SLAB_USBtoUART", "cu.usbmodem"].contains {
            name.hasPrefix($0)
        }
    }

    static func statusFrame(_ snapshot: MacStatusSnapshot) -> Data? {
        let encoder = JSONEncoder(); encoder.dateEncodingStrategy = .iso8601
        guard let encoded = try? encoder.encode(snapshot),
              let raw = try? JSONSerialization.jsonObject(with:encoded) as? [String:Any] else { return nil }
        func projectedLine(extraCompact:Bool) -> Data? {
            guard let payload = try? JSONSerialization.data(withJSONObject:["version":1,"type":"status","data":MacESPStatus.project(raw,extraCompact:extraCompact)],options:[.sortedKeys]) else { return nil }
            return line(payload)
        }
        if let normal = projectedLine(extraCompact:false) { return normal }
        // Keep the existing 6144-byte cap, even after adding subscription
        // groups. Retry only with omitted non-rendered metadata.
        return snapshot.quotas?.antigravity == nil ? nil : projectedLine(extraCompact:true)
    }

    private static func candidatePorts() -> [String] {
        let discovered = (try? FileManager.default.contentsOfDirectory(atPath: "/dev")) ?? []
        var result = discovered.filter(isCandidateDeviceName).sorted().map { "/dev/\($0)" }
        if let preferred = ProcessInfo.processInfo.environment["AIBOT_SERIAL_PORT"],
           preferred.hasPrefix("/dev/"), isCandidateDeviceName(String(preferred.dropFirst(5))) {
            result.removeAll { $0 == preferred }
            result.insert(preferred, at: 0)
        }
        return result
    }

    private static func configure(_ descriptor: Int32) -> Bool {
        var settings = termios()
        guard tcgetattr(descriptor, &settings) == 0 else { return false }
        cfmakeraw(&settings)
        settings.c_cflag |= tcflag_t(CLOCAL) | tcflag_t(CREAD)
        settings.c_cflag &= ~tcflag_t(CRTSCTS)
        guard cfsetspeed(&settings, speed_t(460_800)) == 0,
              tcsetattr(descriptor, TCSANOW, &settings) == 0 else { return false }
        return true
    }

    private static func waitForPong(from descriptor: Int32,
                                    stopped: () -> Bool) -> SerialHandshake? {
        let deadline = Date().addingTimeInterval(3)
        var buffer = Data()
        while Date() < deadline && !stopped() {
            var bytes = [UInt8](repeating: 0, count: 512)
            let count = bytes.withUnsafeMutableBytes {
                Darwin.read(descriptor, $0.baseAddress, $0.count)
            }
            if count > 0 {
                buffer.append(contentsOf: bytes.prefix(count))
                while let newline = buffer.firstIndex(of: 10) {
                    let raw = buffer[..<newline]
                    buffer.removeSubrange(...newline)
                    let line = String(decoding: raw, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
                    if let handshake = parsePong(line) { return handshake }
                }
                if buffer.count > maximumLineBytes { buffer.removeAll(keepingCapacity: true) }
            } else if count < 0 && errno != EAGAIN && errno != EWOULDBLOCK {
                return nil
            }
            usleep(10_000)
        }
        return nil
    }

    static func parsePong(_ line: String) -> SerialHandshake? {
        guard line.hasPrefix(prefix),
              let payload = line.data(using: .utf8)?.dropFirst(prefix.utf8.count),
              let response = try? JSONDecoder().decode(PongEnvelope.self, from: Data(payload)),
              response.version == 1, response.type == "pong",
              response.device == "esp8266" else { return nil }
        let host = response.ip.flatMap { PrivateIPv4Address.isValid($0) ? $0 : nil }
        let id = response.device_id.flatMap { $0.range(of: "^esp8266-[0-9a-f]{12}$", options: .regularExpression) != nil && $0 != "esp8266-000000000000" && $0 != "esp8266-ffffffffffff" ? $0 : nil }
        return SerialHandshake(deviceHost:host,deviceId:id,firmware:response.firmware,displayLanguage:response.display_language,displayLanguageSupported:response.display_language_supported)
    }

    private static func write(_ data: Data, to descriptor: Int32) -> Bool {
        data.withUnsafeBytes { raw in
            guard let base = raw.bindMemory(to: UInt8.self).baseAddress else { return false }
            var offset = 0
            let deadline = Date().addingTimeInterval(2)
            while offset < raw.count && Date() < deadline {
                let written = Darwin.write(descriptor, base.advanced(by: offset), raw.count - offset)
                if written > 0 {
                    offset += written
                } else if written < 0 && errno != EAGAIN && errno != EWOULDBLOCK {
                    return false
                } else {
                    usleep(10_000)
                }
            }
            return offset == raw.count
        }
    }

    private static func waitForResourceAck(from descriptor: Int32, transferId: UInt32,
                                           sequence: UInt16) -> Bool {
        let deadline = Date().addingTimeInterval(3)
        var buffer = Data()
        while Date() < deadline {
            var bytes = [UInt8](repeating: 0, count: 512)
            let count = bytes.withUnsafeMutableBytes {
                Darwin.read(descriptor, $0.baseAddress, $0.count)
            }
            if count > 0 {
                buffer.append(contentsOf: bytes.prefix(count))
                while let newline = buffer.firstIndex(of: 10) {
                    let raw = buffer[..<newline]
                    buffer.removeSubrange(...newline)
                    let line = String(decoding: raw, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
                    guard line.hasPrefix(prefix),
                          let payload = line.data(using: .utf8)?.dropFirst(prefix.utf8.count),
                          let object = try? JSONSerialization.jsonObject(with: Data(payload)) as? [String: Any],
                          object["type"] as? String == "resource_ack",
                          (object["transferId"] as? NSNumber)?.uint32Value == transferId,
                          (object["sequence"] as? NSNumber)?.uint16Value == sequence else { continue }
                    return (object["ok"] as? NSNumber)?.boolValue == true
                }
                if buffer.count > maximumLineBytes { buffer.removeAll(keepingCapacity: true) }
            } else if count < 0 && errno != EAGAIN && errno != EWOULDBLOCK {
                return false
            }
            usleep(10_000)
        }
        return false
    }

    private static func controlFrame(type: String) -> Data {
        jsonLine(["version": 1, "type": type])
    }

    private static func controlFrame(type: String, field: String, value: Any) -> Data {
        jsonLine(["version": 1, "type": type, field: value])
    }

    private static func lanFrame(host: String, port: UInt16, token: String) -> Data {
        jsonLine(["version": 1, "type": "lan_config", "data": [
            "host": host, "port": Int(port), "token": token
        ]])
    }

    private static func jsonLine(_ object: [String: Any]) -> Data {
        line((try? JSONSerialization.data(withJSONObject: object, options: [.sortedKeys])) ?? Data())!
    }

    private static func line(_ payload: Data) -> Data? {
        var result = Data(prefix.utf8)
        result.append(payload)
        // The ESP counts the prefix and UTF-8 payload, then consumes LF separately.
        guard result.count <= maximumLineBytes else { return nil }
        result.append(10)
        return result
    }

    private struct StatusEnvelope: Encodable {
        let version: Int
        let type: String
        let data: MacStatusSnapshot
    }

    private struct PongEnvelope: Decodable {
        let version: Int
        let type: String
        let device: String
        let ip: String?
        let device_id: String?
        let firmware: String?
        let display_language: String?
        let display_language_supported: Bool?
    }
}

struct SerialHandshake {
    let deviceHost: String?
    let deviceId: String?
    let firmware: String?
    var displayLanguage: String? = nil
    var displayLanguageSupported: Bool? = nil
}

struct USBDeviceReply: Decodable {
    let version: Int
    let type: String
    let request_id: UInt32
    let ok: Bool
    let data: DeviceInfo?
    var displayLanguage: String? = nil
    enum CodingKeys: String,CodingKey {
        case version,type,request_id,ok,data
        case displayLanguage = "display_language"
    }
}

// Caller serializes access with the bridge lock. A failed transfer is invalidated
// before writing because the device may have received only part of it.
struct MacAcknowledgedResources {
    private var values: [MacBinaryResourceKind: Data] = [:]
    func contains(_ kind: MacBinaryResourceKind, _ data: Data) -> Bool { values[kind] == data }
    mutating func invalidate(_ kind: MacBinaryResourceKind) { values[kind] = nil }
    mutating func record(_ kind: MacBinaryResourceKind, _ data: Data) { values[kind] = data }
    mutating func reset() { values.removeAll() }
}

// UI reads must never wait for the serial I/O lock while a transfer awaits ACKs.
final class MacSerialConnectionState {
    private let lock = NSLock()
    private var port: String?, host: String?
    private var handshake: SerialHandshake?
    private var verifiedAt: TimeInterval?
    private var detail = "等待扫描"
    func snapshot() -> (port: String?, host: String?, detail: String, handshake: SerialHandshake?) {
        lock.lock(); defer { lock.unlock() }
        return (port, host, detail, handshake)
    }
    /// Called only by the existing validated-pong path or disconnect path.
    func setConnection(port: String?, host: String?, handshake: SerialHandshake? = nil) {
        lock.lock(); defer { lock.unlock() }
        self.port = port; self.host = host; self.handshake = handshake
        verifiedAt = port != nil && handshake != nil ? ProcessInfo.processInfo.systemUptime : nil
    }
    // The existing worker polls pong every 30 s (5 s without a LAN address).
    // Allow one scheduling/response window. Disconnect clears the evidence immediately.
    func weatherOnline(_ id: String?, now: TimeInterval = ProcessInfo.processInfo.systemUptime) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard port != nil, let handshake, let verifiedAt, id == nil || id == handshake.deviceId else { return false }
        return (0..<(handshake.deviceHost == nil ? 13.0 : 38.0)).contains(now - verifiedAt)
    }
    func verifiedHandshake() -> MacESPVerifiedHandshake? {
        lock.lock(); defer { lock.unlock() }
        guard let port, let id = handshake?.deviceId, let verifiedAt else { return nil }
        return .init(port: port, deviceId: id, verifiedAt: verifiedAt)
    }
    func setHost(_ host: String?) { lock.lock(); defer { lock.unlock() }; self.host = host }
    func setDetail(_ detail: String) { lock.lock(); defer { lock.unlock() }; self.detail = detail }
}
