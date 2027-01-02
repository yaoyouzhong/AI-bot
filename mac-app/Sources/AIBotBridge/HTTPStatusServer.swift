import Foundation
import Network

final class HTTPStatusServer {
    private let port: NWEndpoint.Port
    private let token: () -> String?
    private let snapshot: () -> Data
    private let resources: () -> [MacResourcePayload]
    private let event: (String,String,String) -> Bool
    private let claudeEvent: ([String:Any]) -> Bool
    private let acknowledge: () -> Void
    private let tab5: MacTab5Service?
    private let espEnabled: () -> Bool
    private let queue = DispatchQueue(label: "AI-bot.status-server")
    private let requests: OperationQueue = { let queue = OperationQueue(); queue.name = "AI-bot.tab5-requests"; queue.maxConcurrentOperationCount = 2; return queue }()
    private var pendingRequests = 0 // owned by the listener queue
    private var listener: MacHTTPListener?
    private var listening = false
    private let loopbackOnly: Bool
    private var wanted = false, listenerGeneration: UInt64 = 0
    private var listenerRecovery = MacHTTPListenerRecovery()
    private let observationLock = NSLock()
    private var weatherESP: (id: String?, tick: TimeInterval)?
    func weatherOnline(_ id: String?, now: TimeInterval = ProcessInfo.processInfo.systemUptime) -> Bool {
        guard espEnabled() else { return false }
        observationLock.lock(); defer { observationLock.unlock() }
        guard let sample = weatherESP, id == nil || id == sample.id else { return false }
        return (0..<8).contains(now - sample.tick)
    }
    private var lastESP: Date?, reportedESPVersion: String?,reportedLanguage: String?
    private let statusDiagnosticLock = NSLock()
    private var statusRequests = 0, statusResponses = 0, statusSends = 0, statusSendErrors = 0
    private var statusCode = 0, statusBytes = 0, statusResponseMS = 0, statusMaximumMS = 0, statusSendMS = 0, statusSendError: Int32 = 0
    private var listenerDiagnostic = "尚未启动"
    var statusDiagnosticSummary: String {
        statusDiagnosticLock.lock(); defer { statusDiagnosticLock.unlock() }
        return "Mac LAN 监听：\(listenerDiagnostic)\nMac Wi-Fi 状态回包：请求 \(statusRequests)，响应 \(statusResponses)，发送完成 \(statusSends)，发送失败 \(statusSendErrors)\nHTTP \(statusCode)，响应字节 \(statusBytes)，生成 \(statusResponseMS) ms，最大生成 \(statusMaximumMS) ms，发送 \(statusSendMS) ms，错误码 \(statusSendError)\n发送完成只表示本机网络栈已接收，不等于设备已收到。"
    }
    var espUpdateStatus: (online: Bool, firmware: String?) {
        guard espEnabled() else { invalidateESPUpdateStatus(); return (false, nil) }
        observationLock.lock(); defer { observationLock.unlock() }
        guard let lastESP, Date().timeIntervalSince(lastESP) >= 0, Date().timeIntervalSince(lastESP) < 8 else { return (false, nil) }
        return (true, reportedESPVersion)
    }
    func invalidateESPUpdateStatus() {
        observationLock.lock(); defer { observationLock.unlock() }
        lastESP = nil; weatherESP = nil
    }
    var reportedESPLanguage: String? {
        observationLock.lock();defer{observationLock.unlock()}
        guard let lastESP,Date().timeIntervalSince(lastESP)<8 else { return nil };return reportedLanguage
    }
    var lastESPRequest: Date? { observationLock.lock(); defer { observationLock.unlock() }; return lastESP }

    init(port: UInt16, token: @escaping () -> String?, resources: @escaping () -> [MacResourcePayload] = { [] }, event: @escaping (String,String,String)->Bool = {_,_,_ in false}, claudeEvent: @escaping ([String:Any])->Bool = {_ in false}, acknowledge: @escaping ()->Void = {}, tab5: MacTab5Service? = nil, espEnabled: @escaping () -> Bool = { true }, loopbackOnly: Bool = false, snapshot: @escaping () -> Data) {
        self.port = port == 0 ? .any : NWEndpoint.Port(rawValue: port)!
        self.token = token
        self.snapshot = snapshot
        self.resources = resources
        self.event=event;self.acknowledge=acknowledge
        self.claudeEvent=claudeEvent
        self.tab5 = tab5
        self.espEnabled = espEnabled
        self.loopbackOnly = loopbackOnly
    }

    func start() throws {
        try queue.sync {
            guard !wanted else { return }
            wanted=true; listenerGeneration &+= 1; listenerRecovery.begin(ProcessInfo.processInfo.systemUptime)
            do { try installListener() }
            catch NWError.posix(.EADDRINUSE) { retryListener(.posix(.EADDRINUSE)) }
            catch { wanted=false; throw error }
        }
    }
    private func listenerNote(_ value:String) {
        statusDiagnosticLock.lock(); listenerDiagnostic=value; statusDiagnosticLock.unlock()
    }
    private func installListener() throws {
        let listener = try MacHTTPListener(port:port.rawValue,loopbackOnly:loopbackOnly)
        listenerNote("正在启动")
        listener.stateUpdateHandler = { [weak self, weak listener] state in
            guard let self, let listener, self.listener === listener else { return }
            switch state {
            case .ready: self.listening = true; self.listenerNote("已就绪"); self.tab5?.setLANReady(true)
            case .failed(let error):
                if self.listening { self.listenerRecovery.begin(ProcessInfo.processInfo.systemUptime) }
                self.listening=false; self.invalidateESPUpdateStatus(); self.tab5?.setLANReady(false); self.listener=nil
                listener.cancel(); self.retryListener(error)
            case .cancelled: self.listening=false; self.invalidateESPUpdateStatus(); self.tab5?.setLANReady(false)
            default: break
            }
        }
        listener.newConnectionHandler = { [weak self] connection in self?.accept(connection) }
        self.listener = listener
        listener.start(queue: queue)
    }
    private func retryListener(_ error:NWError) {
        let busy:Bool
        if case .posix(.EADDRINUSE) = error { busy=true } else { busy=false }
        guard wanted, let delay=listenerRecovery.nextDelay(now:ProcessInfo.processInfo.systemUptime,addressInUse:busy) else {
            let code:String
            switch error { case .posix(let e): code="POSIX \(e.rawValue)"; case .dns(let e): code="DNS \(e)"; case .tls(let e): code="TLS \(e)"; @unknown default: code="未知错误" }
            listenerNote("未就绪（\(code)）"); return
        }
        listenerNote("端口暂被占用，正在重试")
        let generation=listenerGeneration
        queue.asyncAfter(deadline:.now()+delay) { [weak self] in
            guard let self, self.wanted, self.listenerGeneration==generation, self.listener==nil else { return }
            do { try self.installListener() }
            catch let error as NWError { self.retryListener(error) }
            catch { self.listenerNote("重新启动未完成") }
        }
    }
    func stop() {
        queue.sync {
            wanted=false; listenerGeneration &+= 1; listening=false
            invalidateESPUpdateStatus()
            tab5?.setLANReady(false); listener?.cancel(); listener=nil; listenerNote("已停止")
        }
    }
    var boundPort: UInt16? { queue.sync { guard listening, let value = listener?.port?.rawValue, value != 0 else { return nil }; return value } }

    private func accept(_ connection: MacHTTPConnection) {
        connection.start(queue: queue)
        readNext(connection, remaining: 640, expires: ProcessInfo.processInfo.systemUptime + 120)
    }

    private func readNext(_ connection: MacHTTPConnection, remaining: Int, expires: TimeInterval) {
        let interval = expires - ProcessInfo.processInfo.systemUptime
        guard remaining > 0, interval > 0 else { connection.cancel(); return }
        let timeout = DispatchWorkItem { connection.cancel() }
        queue.asyncAfter(deadline: .now() + min(10, interval), execute: timeout)
        read(connection, buffer: Data(), timeout: timeout, remaining: remaining, expires: expires)
    }

    private func read(_ connection: MacHTTPConnection, buffer: Data, timeout: DispatchWorkItem, remaining: Int, expires: TimeInterval) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 8_192) { [weak self] data, _, complete, error in
            guard let self else { connection.cancel(); return }
            var next = buffer
            if let data { next.append(data) }
            do {
                guard let request = try MacHTTPRequest.parse(next) else {
                    if !complete && error == nil { self.read(connection, buffer: next, timeout: timeout, remaining: remaining, expires: expires) }
                    else { connection.cancel() }
                    return
                }
                timeout.cancel()
                var loopback = false
                if case let .hostPort(host, _) = connection.endpoint { loopback = ["127.0.0.1", "::1"].contains(String(describing: host)) }
                if request.method == "POST", request.target.hasPrefix("/tab5/") {
                    guard self.pendingRequests < 8 else { self.deliver(self.http(status: "503 Service Unavailable", body: Data()), connection: connection); return }
                    self.pendingRequests += 1
                    let raw = next, local = loopback, queuedAt = ProcessInfo.processInfo.systemUptime
                    self.requests.addOperation { [weak self] in
                        guard let self else { connection.cancel(); return }
                        // Device voice and RPC workers reuse their HTTP client.
                        // Keep sequential responses on that socket; each request
                        // still authenticates independently, with no replay/retry.
                        let close = (request.headers["connection"] ?? "").lowercased().split(separator: ",").contains { $0.trimmingCharacters(in: .whitespaces) == "close" }
                        let persist = ["/tab5/v1/voice", "/tab5/v1/rpc"].contains(request.target) && request.version == "HTTP/1.1" && !close && remaining > 1 && ProcessInfo.processInfo.systemUptime < expires
                        let queued = ProcessInfo.processInfo.systemUptime - queuedAt
                        var reviewedDelivery: (() -> Bool)?
                        let response = self.response(for: request, raw: raw, loopback: local, keepAlive: persist, queued: queued,
                            reviewedDelivery: { reviewedDelivery = $0 })
                        let reviewedGuard = reviewedDelivery
                        self.queue.async {
                            self.pendingRequests -= 1
                            // Reviewed excerpts have a final revocable delivery
                            // gate. A short direct response is sent in one chunk,
                            // never through the paced/suspended mailbox path.
                            if let reviewedGuard, !reviewedGuard() {
                                self.deliver(self.http(status:"401 Unauthorized",body:Data()),connection:connection)
                                return
                            }
                            let again: (() -> Void)? = persist && response.starts(with: Data("HTTP/1.1 200 ".utf8)) ? { self.readNext(connection, remaining: remaining - 1, expires: expires) } : nil
                            // The service produces T5S1 only for authenticated
                            // gallery reads. Let socket completion pace those blocks.
                            let galleryStream = request.target == "/tab5/v1/rpc"
                                && response.range(of: Data("\r\n\r\n".utf8)).map { response.suffix(from: $0.upperBound).starts(with: Data("T5S1".utf8)) } == true
                            self.deliver(response, connection: connection, completion: again, paced: reviewedGuard == nil && !galleryStream,
                                         reviewedDelivery: reviewedGuard)
                        }
                    }
                } else {
                    let observe = request.method == "GET" && request.target == "/tab5/v1/status"
                    let start = ProcessInfo.processInfo.systemUptime
                    if observe { self.statusDiagnosticLock.lock(); self.statusRequests += 1; self.statusDiagnosticLock.unlock() }
                    let transfer = UUID()
                    let response = self.response(for: request, raw: next, loopback: loopback, otaTransfer:transfer)
                    let finish: (Data) -> Void = { [weak self] response in
                        guard let self else { connection.cancel(); return }
                        let generated = ProcessInfo.processInfo.systemUptime
                        if observe {
                            let code = Int(String(data:response.prefix(12),encoding:.utf8)?.split(separator:" ").last ?? "") ?? 0
                            self.statusDiagnosticLock.lock()
                            self.statusResponses += 1; self.statusCode = code; self.statusBytes = response.count
                            self.statusResponseMS = Int(max(0,generated-start)*1000); self.statusMaximumMS = max(self.statusMaximumMS,self.statusResponseMS)
                            self.statusDiagnosticLock.unlock()
                        }
                        let ota = request.method == "GET" && request.target.hasPrefix("/tab5/v1/ota/") && response.starts(with:Data("HTTP/1.1 200 ".utf8))
                        let fast = request.headers["x-aibot-ota-flow"] == "tcp-v2"
                        let headerBytes = response.range(of:Data("\r\n\r\n".utf8))?.upperBound ?? response.count
                        let total = response.count-headerBytes
                        self.deliver(response, connection: connection, timeoutSeconds:ota ? 360:180,
                            chunkSize:ota && !fast ? 2048:16384, pause:ota && !fast ? 0.064:0,
                            paced: !(ota && fast && self.tab5?.pipelinedOTA == true),
                            progress:ota ? { [weak self] offset in
                                self?.tab5?.firmwareControl.httpProgress(transfer,bytes:max(0,offset-headerBytes),total:total,elapsed:ProcessInfo.processInfo.systemUptime-generated)
                            }:nil, observation: ota ? { [weak self] error in
                                if error != 0 { self?.tab5?.firmwareControl.httpProgress(transfer,bytes:0,total:total,elapsed:ProcessInfo.processInfo.systemUptime-generated,error:error) }
                            } : observe ? { [weak self] error in
                            guard let self else { return }; self.statusDiagnosticLock.lock(); defer { self.statusDiagnosticLock.unlock() }
                            if error == 0 { self.statusSends += 1 } else { self.statusSendErrors += 1 }
                            self.statusSendError = error; self.statusSendMS = Int(max(0,ProcessInfo.processInfo.systemUptime-generated)*1000)
                        } : nil)
                    }
                    // R22 polls ~2 s apart. Give only the authenticated status GET
                    // one short, nonblocking chance to use the newly prepared frame
                    // before responding. Never repeat a POST or a failed proof.
                    if observe, response.starts(with: Data("HTTP/1.1 503 ".utf8)),
                       self.tab5?.preparingWiFiCatalog == true {
                        let raw = next, local = loopback, generation = self.listenerGeneration
                        let deadline = start + 0.6
                        func resumeStatus() {
                            guard self.listenerGeneration == generation else { connection.cancel(); return }
                            if ProcessInfo.processInfo.systemUptime < deadline, self.tab5?.preparingWiFiCatalog == true {
                                self.queue.asyncAfter(deadline: .now() + .milliseconds(20)) { resumeStatus() }
                                return
                            }
                            finish(self.response(for: request, raw: raw, loopback: local))
                        }
                        resumeStatus()
                        return
                    }
                    finish(response)
                }
            } catch {
                connection.send(content: self.http(status: "400 Bad Request", body: Data()), completion: .contentProcessed { _ in connection.cancel() })
            }
        }
    }

    private func deliver(_ response: Data, connection: MacHTTPConnection, completion: (() -> Void)? = nil,
                         timeoutSeconds:TimeInterval = 180, chunkSize:Int = 16384, pause:TimeInterval = 0,
                         paced:Bool = true,
                         progress:((Int) -> Void)? = nil, observation: ((Int32) -> Void)? = nil,
                         reviewedDelivery: (() -> Bool)? = nil) {
        // All callbacks run on the connection's listener queue. Keep this
        // ephemeral observation numeric and complete it at most once.
        var observed = false
        let finish: (Int32) -> Void = { code in if !observed { observed = true; observation?(code) } }
        let timeout = DispatchWorkItem { finish(-1); connection.cancel() }
        queue.asyncAfter(deadline: .now() + timeoutSeconds, execute: timeout)
        // Retain existing status/legacy pacing. Authenticated .288 OTA uses
        // awaited BSD socket writes and the peer-negotiated TCP segment size.
        // The .288 receiver interleaves 64 KiB erases with writes. Match the
        // Windows 16 KiB awaited stream for that authenticated peer only.
        let pacedChunk = paced && pause == 0 ? min(chunkSize,1024):chunkSize
        let pacedPause = paced && pause == 0 ? 0.002:pause
        // All reviewed replies fit in the default 16 KiB single-write chunk.
        // Recheck immediately before queueing its bytes to the socket.
        if let reviewedDelivery, (!reviewedDelivery() || response.count > pacedChunk) {
            timeout.cancel(); finish(-1); connection.cancel(); return
        }
        send(response, offset: 0, connection: connection, timeout: timeout, completion: completion, observation:finish,chunkSize:pacedChunk,pause:pacedPause,progress:progress)
    }

    private func send(_ bytes: Data, offset: Int, connection: MacHTTPConnection, timeout: DispatchWorkItem, completion: (() -> Void)?, observation: @escaping (Int32) -> Void,chunkSize:Int,pause:TimeInterval,progress:((Int) -> Void)?) {
        guard offset < bytes.count else { timeout.cancel(); observation(0); if let completion { completion() } else { connection.cancel() }; return }
        let end = min(offset + chunkSize, bytes.count)
        connection.send(content: Data(bytes[offset..<end]), completion: .contentProcessed { [weak self] error in
            if let error { timeout.cancel(); observation(Int32(truncatingIfNeeded:(error as NSError).code)); connection.cancel() }
            else {
                progress?(end)
                let next = { [weak self] in self?.send(bytes,offset:end,connection:connection,timeout:timeout,completion:completion,observation:observation,chunkSize:chunkSize,pause:pause,progress:progress) }
                if pause > 0, end < bytes.count { self?.queue.asyncAfter(deadline:.now()+pause,execute:DispatchWorkItem(block:{ next() })) }
                else { next() }
            }
        })
    }

    func response(for data: Data, loopback: Bool = false) -> Data {
        guard let request = try? MacHTTPRequest.parse(data) else { return http(status: "400 Bad Request", body: Data()) }
        return response(for: request, raw: data, loopback: loopback)
    }

    private func response(for request: MacHTTPRequest, raw: Data, loopback: Bool, keepAlive: Bool = false, queued: TimeInterval? = nil,otaTransfer:UUID = UUID(),
                          reviewedDelivery: MacTab5ReviewedDelivery? = nil) -> Data {
        if request.target.hasPrefix("/tab5/") {
            guard request.headers["origin"] == nil else { return http(status: "403 Forbidden", body: Data()) }
            guard let tab5 else { return http(status: "404 Not Found", body: Data()) }
            let device = request.headers["x-aibot-device"] ?? ""
            let nonce = request.headers["x-aibot-nonce"] ?? ""
            let proof = request.headers["x-aibot-proof"] ?? ""
            let result: (Int, Data)
            var encoding:String?
            if request.method == "GET", request.target == "/tab5/v1/status", request.body.isEmpty {
                result = tab5.status(device: device, nonce: nonce, proof: proof, headers: request.headers)
            } else if request.method == "POST", request.target == "/tab5/v1/rpc" {
                result = tab5.rpc(device: device, nonce: nonce, proof: proof, packet: request.body, transport: "Wi-Fi", queued: queued,
                                  reviewedDelivery:reviewedDelivery)
            } else if request.method == "POST", request.target == "/tab5/v1/codex/read" || request.target == "/tab5/v1/codex/turn" {
                result = tab5.codexHTTP(device: device, nonce: nonce, proof: proof, packet: request.body, operation: request.target.hasSuffix("/read") ? "read" : "turn", queued: queued)
            } else if request.method == "POST", request.target == "/tab5/v1/codex/image" {
                result = tab5.imageHTTP(device: device, nonce: nonce, proof: proof, packet: request.body)
            } else if request.method == "POST", request.target == "/tab5/v1/voice" {
                result = tab5.voicePacket(device: device, nonce: nonce, proof: proof, packet: request.body, transport: "Wi-Fi", queued: queued)
            } else if request.method == "GET", request.target.hasPrefix("/tab5/v1/ota/"), request.body.isEmpty {
                let compressed = MacTab5OTAEncoding.negotiated(request.headers)
                result = tab5.ota(device:device,nonce:nonce,proof:proof,sha:String(request.target.dropFirst("/tab5/v1/ota/".count)),compressed:compressed,transfer:otaTransfer)
                if result.0 == 200, compressed { encoding = MacTab5OTAEncoding.name }
            } else { result = (404, Data()) }
            let names = [200: "OK", 400: "Bad Request", 401: "Unauthorized", 404: "Not Found", 500: "Internal Server Error", 503: "Service Unavailable"]
            return http(status: "\(result.0) \(names[result.0] ?? "Error")", body: result.1, type: "application/octet-stream", keepAlive: keepAlive && result.0 == 200,otaEncoding:encoding)
        }
        guard let text = String(data: raw, encoding: .utf8) else { return http(status: "400 Bad Request", body: Data()) }
        return response(for: text, loopback: loopback)
    }

    func response(for request: String, loopback: Bool = false) -> Data {
        let lines = request.components(separatedBy: "\r\n")
        let parts = (lines.first ?? "").split(separator: " ")
        guard parts.count == 3 else {
            return http(status: "404 Not Found", body: Data("{\"error\":\"not_found\"}".utf8))
        }
        if parts[0] == "POST", loopback, !lines.contains(where:{$0.lowercased().hasPrefix("origin:")}) {
            if parts[1] == "/completion/ack" {acknowledge();return http(status:"200 OK",body:Data("{\"ok\":true}".utf8))}
            if parts[1] == "/event", let separator=request.range(of:"\r\n\r\n"),
               let data=String(request[separator.upperBound...]).data(using:.utf8),
               let body=(try? JSONSerialization.jsonObject(with:data)) as? [String:Any],
               body["sessionId"] != nil || body["promptId"] != nil {
                return http(status:claudeEvent(body) ? "200 OK":"400 Bad Request",body:Data())
            }
            if parts[1] == "/event", let separator=request.range(of:"\r\n\r\n"),let data=String(request[separator.upperBound...]).data(using:.utf8),
               let body=(try? JSONSerialization.jsonObject(with:data)) as? [String:Any],let agent=body["agent"] as? String,let kind=body["event"] as? String,event(agent,kind,body["message"] as? String ?? "") {return http(status:"200 OK",body:Data("{\"ok\":true}".utf8))}
            return http(status:"400 Bad Request",body:Data())
        }
        guard parts[0] == "GET" else{return http(status:"404 Not Found",body:Data())}
        guard let expected = token(), expected.utf8.count >= 32 else {
            return http(status: "503 Service Unavailable", body: Data("{\"error\":\"pairing_required\"}".utf8))
        }
        let provided = lines.dropFirst().compactMap { line -> String? in
            guard let separator = line.firstIndex(of: ":"),
                  String(line[..<separator]).caseInsensitiveCompare("X-AIBot-Token") == .orderedSame else { return nil }
            return String(line[line.index(after: separator)...]).trimmingCharacters(in: .whitespaces)
        }.first
        guard let provided, Self.constantTimeEqual(provided, expected) else {
            return http(status: "401 Unauthorized", body: Data("{\"error\":\"unauthorized\"}".utf8))
        }
        let path = String(parts[1])
        guard espEnabled() else { return http(status: "503 Service Unavailable", body: Data("{\"error\":\"device_disabled\"}".utf8)) }
        if path == "/status" {
            if !loopback {
                let firmware = lines.dropFirst().first { $0.lowercased().hasPrefix("x-aibot-firmware:") }
                    .map { $0.dropFirst("x-aibot-firmware:".count).trimmingCharacters(in: .whitespaces) }
                func header(_ key: String) -> String? { lines.dropFirst().first { $0.lowercased().hasPrefix(key.lowercased()+":") }.map { $0.dropFirst(key.count+1).trimmingCharacters(in:.whitespaces) } }
                let id=header("X-AIBot-Device-Id"),language=header("X-AIBot-Display-Language")
                let valid=id.map { $0.range(of:"^esp8266-[0-9a-f]{12}$",options:.regularExpression) != nil && $0 != "esp8266-000000000000" && $0 != "esp8266-ffffffffffff" } ?? false
                observationLock.lock()
                lastESP = Date(); reportedESPVersion = firmware
                reportedLanguage = valid && MacDeviceDisplayLanguage.supported(language) ? language : nil
                // Only authenticated non-loopback GET /status. Legacy clients omit both optional headers.
                if id == nil || valid { weatherESP = (id, ProcessInfo.processInfo.systemUptime) }
                observationLock.unlock()
            }
            return http(status: "200 OK", body: snapshot())
        }
        let values = resources()
        if path == "/resources" {
            let entries: [[String: Any]] = values.map { ["kind": Int($0.kind.rawValue), "crc": MacBinaryResourceProtocol.crc32(Array($0.data)), "length": $0.data.count] }
            let data = (try? JSONSerialization.data(withJSONObject: ["version": 1, "resources": entries])) ?? Data("{}".utf8)
            return http(status: "200 OK", body: data)
        }
        let components = path.split(separator: "/")
        if components.count == 3, components[0] == "resources", let kind = UInt8(components[1]), let crc = UInt32(components[2]),
           let resource = values.first(where: { $0.kind.rawValue == kind }) {
            guard MacBinaryResourceProtocol.crc32(Array(resource.data)) == crc else { return http(status: "409 Conflict", body: Data()) }
            return http(status: "200 OK", body: resource.data, type:"application/octet-stream")
        }
        return http(status: "404 Not Found", body: Data())
    }

    private func http(status: String, body: Data, type:String = "application/json", keepAlive: Bool = false,otaEncoding:String? = nil) -> Data {
        let encoding = otaEncoding.map { "X-AIBot-OTA-Encoding: \($0)\r\n" } ?? ""
        var result = Data("HTTP/1.1 \(status)\r\nContent-Type: \(type)\r\nContent-Length: \(body.count)\r\n\(encoding)Connection: \(keepAlive ? "keep-alive" : "close")\r\n\r\n".utf8)
        result.append(body)
        return result
    }

    static func constantTimeEqual(_ left: String, _ right: String) -> Bool {
        let a = Array(left.utf8)
        let b = Array(right.utf8)
        var difference = UInt8(truncatingIfNeeded: a.count ^ b.count)
        for index in 0..<max(a.count, b.count) {
            difference |= (index < a.count ? a[index] : 0) ^ (index < b.count ? b[index] : 0)
        }
        return difference == 0
    }
}
