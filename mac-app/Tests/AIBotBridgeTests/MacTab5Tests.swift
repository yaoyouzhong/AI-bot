import CryptoKit
import XCTest
@testable import AIBotBridge

final class MacTab5Tests: XCTestCase {
    private let device = "001122334455"
    private let key = Data(0..<32)
    private var settings: MacTab5DisplaySettings {
        MacTab5DisplaySettings(revision: "1234abcd", brightness: 75, volume: 40, muted: false,
                               selected: -1, cycle: true, interval: 15, saverMinutes: 5, alerts: true,
                               enabled: Array(repeating: 1, count: 8), order: Array(0..<8))
    }
    private func fixture() throws -> [String: Any] {
        let url = try XCTUnwrap(Bundle.module.url(forResource: "tab5-v1", withExtension: "json", subdirectory: "Fixtures"))
        return try MacTab5Protocol.object(Data(contentsOf: url))
    }
    private func bytes(_ hex: String) -> Data {
        let chars = Array(hex)
        return Data(stride(from: 0, to: chars.count, by: 2).map { UInt8(String(chars[$0..<$0+2]), radix: 16)! })
    }
    private func snapshot(at date: Date = Date(timeIntervalSince1970: 1800000000)) -> MacStatusSnapshot {
        return MacStatusSnapshot(version: 1, time: "12:00:00", epochUtc: Int64(date.timeIntervalSince1970), utcOffsetSeconds: 28800,
                                 capturedAt: date, codex: ToolState(state: "working", ageSeconds: 1),
                                 claude: ToolState(state: "idle", ageSeconds: 10), musicPlaying: false,
                                 weather: nil, stocks: nil, systemMetrics: nil, quotas: nil, music: nil,
                                 displayPolicy: MacDisplayPolicy(selectedMode: "weather", cycleEnabled: false, intervalSeconds: 30, pages: ["weather"]))
    }
    private func service(computer: MacTab5Computer = MacTab5Computer()) -> MacTab5Service {
        let pair = MacTab5Pairing(deviceId: device, usbPath: "/dev/cu.usbmodem-fixture", key: key, confirmed: true)
        let service = MacTab5Service(port: 8765, host: { "192.168.1.20" }, computer: computer, load: { pair }, save: { _ in })
        service.publish(snapshot()); service.usbState("fixture", confirmed: true); return service
    }
    func testBLEStandbyNeedsMatchingPeerAndLiveUSBOwnership() throws {
        let bridge = service()
        defer { bridge.stop() }
        func standby() throws -> Bool {
            let root = try MacTab5Protocol.object(bridge.frame())
            let data = try XCTUnwrap(root["data"] as? [String: Any])
            return (data["connectionHealth"] as? [String: Any])?["bleStandby"] as? Bool == true
        }
        let pair = try XCTUnwrap(bridge.currentPairing)
        bridge.observeUSBInfo(["deviceId":device,"active":"USB"])
        bridge.bleState("authenticated")
        XCTAssertFalse(try standby())
        bridge.bleState("standby", standbyFor: MacTab5Pairing(deviceId:"ffffffffffff", usbPath:pair.usbPath, key:key, confirmed:true))
        XCTAssertFalse(try standby())
        bridge.bleState("standby", standbyFor:pair)
        XCTAssertTrue(try standby())
        XCTAssertNil(bridge.bootTransport)
        bridge.observeUSBInfo(["deviceId":device,"active":"Wi-Fi"])
        XCTAssertFalse(try standby())
        bridge.usbState("lost")
        bridge.usbState("restored",confirmed:true)
        bridge.observeUSBInfo(["deviceId":device,"active":"USB"])
        XCTAssertFalse(try standby())
        bridge.bleState("standby", standbyFor:pair)
        bridge.bleState("disconnected")
        XCTAssertFalse(try standby())
    }
    func testHostInputTimestampAdvancesOnlyForNewInput() throws {
        let pair = MacTab5Pairing(deviceId: device, usbPath: "/dev/cu.fixture", key: key, confirmed: true)
        var input: (uptime: TimeInterval, idle: TimeInterval) = (100, 60)
        let service = MacTab5Service(port: 8765, load: { pair }, save: { _ in }, hostInput: { input })
        service.publish(snapshot())
        func report() throws -> [String: Any]? {
            let frame = try MacTab5Protocol.object(service.frame(includeResources: false))
            let data = try XCTUnwrap(frame["data"] as? [String: Any])
            let report = data["pcInput"] as? [String: Any]
            if let report {
                XCTAssertEqual(report["session"] as? String, service.session)
                XCTAssertEqual(report["sequence"] as? Int64, frame["sequence"] as? Int64)
            }
            return report
        }
        XCTAssertEqual(try report()?["lastInputTickMs"] as? Int64, 40000)
        input = (101.003, 61)
        XCTAssertEqual(try report()?["lastInputTickMs"] as? Int64, 40000)
        input = (102, .infinity)
        XCTAssertNil(try report()?["lastInputTickMs"])
        input = (103, 0.25)
        XCTAssertEqual(try report()?["lastInputTickMs"] as? Int64, 102750)
        input = (104, 1.249)
        XCTAssertEqual(try report()?["lastInputTickMs"] as? Int64, 102750)
    }

    private func send(_ root: [String: Any], to service: MacTab5Service, nonce: String = MacTab5Protocol.identifier()) throws -> (Int, [String: Any]) {
        let packet = try MacTab5Protocol.encrypt(MacTab5Protocol.json(root), key: key, challenge: nonce)
        let proof = MacTab5Protocol.proof(key: key, message: "POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))")
        let (status, reply) = service.rpc(device: device, nonce: nonce, proof: proof, packet: packet)
        return (status, try MacTab5Protocol.object(MacTab5Protocol.decrypt(reply, key: key, challenge: nonce)))
    }
    private func command(_ service: MacTab5Service) throws -> [String: Any] {
        let root = try MacTab5Protocol.object(service.frame())
        let data = try XCTUnwrap(root["data"] as? [String: Any])
        let health = try XCTUnwrap(data["connectionHealth"] as? [String: Any])
        return try XCTUnwrap(health["displayCommand"] as? [String: Any])
    }
    private func report(_ command: [String: Any], service: MacTab5Service, ok: Bool = true, error: String = "") -> [String: Any] {
        ["kind": "display-settings", "requestId": command["requestId"]!, "session": service.session,
         "issuedAt": Int64(Date().timeIntervalSince1970 * 1000), "ok": ok, "error": error, "settings": settings.object]
    }

    func testCryptoMatchesIndependentGoldenVectorAndRejectsTampering() throws {
        let f = try fixture(), challenge = try XCTUnwrap(f["challenge"] as? String)
        let clear = bytes(try XCTUnwrap(f["clearHex"] as? String)), packet = bytes(try XCTUnwrap(f["packetHex"] as? String))
        XCTAssertEqual(try MacTab5Protocol.encrypt(clear, key: key, challenge: challenge, nonce: bytes(f["nonceHex"] as! String)), packet)
        XCTAssertEqual(try MacTab5Protocol.decrypt(packet, key: key, challenge: challenge), clear)
        XCTAssertEqual(MacTab5Protocol.proof(key: key, message: f["proofMessage"] as! String), f["proof"] as? String)
        for position in [0, 12, 28, packet.count - 1] {
            var changed = packet; changed[position] ^= 1
            XCTAssertThrowsError(try MacTab5Protocol.decrypt(changed, key: key, challenge: challenge))
        }
        XCTAssertThrowsError(try MacTab5Protocol.decrypt(packet, key: key, challenge: String(repeating: "f", count: 32)))
        XCTAssertThrowsError(try MacTab5Protocol.decrypt(packet, key: Data(repeating: 7, count: 32), challenge: challenge))
        XCTAssertFalse(MacTab5Protocol.verify(key: key, message: "other", proof: f["proof"] as! String))
        XCTAssertFalse(MacTab5Protocol.isHex(String(repeating: "A", count: 32), count: 32))
    }

    func testSettingsValidationMatchesFirmwareRanges() throws {
        let f = try fixture()
        try settings.validate()
        for invalid in f["invalidSettings"] as! [[String: Any]] {
            XCTAssertThrowsError(try JSONDecoder().decode(MacTab5DisplaySettings.self, from: MacTab5Protocol.json(invalid)).validate())
        }
    }

    func testSnapshotSeparatesESPSettingsAndOmitsUnsupportedFeatures() throws {
        let root = try MacTab5Protocol.object(MacTab5Protocol.snapshot(snapshot(), device: device, session: "1", sequence: 7, command: nil))
        XCTAssertEqual(root["type"] as? String, "tab5_status")
        let data = try XCTUnwrap(root["data"] as? [String: Any])
        XCTAssertNil(data["displayPolicy"]); XCTAssertNil(data["codexTasks"]); XCTAssertNil(data["rpcBinary"]); XCTAssertNil(data["ota"])
        let health = try XCTUnwrap(data["connectionHealth"] as? [String: Any])
        XCTAssertTrue(health["displayCommand"] is NSNull)
        XCTAssertNil(health["computerControlVersion"]); XCTAssertNil(health["voiceEnabled"])
        XCTAssertEqual((data["calendar"] as? [String: Any])?["lunar"] as? String, LunarDate.format(epoch: 1800000000, utcOffset: 28800))
    }

    func testUpgradeDraftRejectionCompatibilityAndExplicitRetry() throws {
        let service = self.service()
        let pair = try XCTUnwrap(service.currentPairing)
        service.observeUSBInfo(["deviceId": device, "firmware": "0.2.323-ui"])
        let image = try MacTab5FirmwareImage(bytes: MacTab5TestData.firmware(version: "0.2.324-ui"))
        try service.firmwareControl.select(image)
        func health() throws -> [String: Any] {
            // Commands have a short lifetime tied to the status frame clock.
            service.publish(snapshot(at: Date()))
            let frame = try MacTab5Protocol.object(service.frame(includeResources: false))
            let data = try XCTUnwrap(frame["data"] as? [String: Any])
            let health = try XCTUnwrap(data["connectionHealth"] as? [String: Any])
            XCTAssertEqual(health["otaReceiptPreserveDraft"] as? Int, 1)
            XCTAssertEqual(health["hostId"] as? String, MacTab5HostBinding.id(pair))
            return health
        }
        func report(_ command: [String: Any], stage: String, error: String? = nil) throws -> [String: Any] {
            var request = command
            request["kind"] = "ota-control"
            request["session"] = service.session
            request["issuedAt"] = Int64(Date().timeIntervalSince1970 * 1000)
            request["stage"] = stage
            if let error { request["error"] = error }
            let result = try send(request, to: service)
            XCTAssertEqual(result.0, 200)
            return result.1
        }
        XCTAssertNil(try health()["otaCommand"])
        var oldRequestIDs = Set<String>()
        for (reason, message) in [
            ("delivery_unconfirmed", "还有消息待核对送达，草稿已保留，升级未开始。"),
            ("draft_unsynced", "还有草稿未同步，草稿已保留，升级未开始。"),
            ("draft_pending", "还有待确认或待同步的草稿，请先处理送达与同步状态。")
        ] {
            service.usbState("fixture", confirmed: true)
            try service.requestUpgrade()
            let start = try XCTUnwrap(try health()["otaCommand"] as? [String: Any])
            XCTAssertTrue(oldRequestIDs.insert(try XCTUnwrap(start["requestId"] as? String)).inserted)
            XCTAssertTrue(service.firmwareControl.summary.contains("尚未确认"))
            XCTAssertEqual(try report(start, stage: "rejected", error: reason)["status"] as? Int, 200)
            XCTAssertEqual(service.firmwareControl.summary, message)
            XCTAssertFalse(service.firmwareControl.busy)
            XCTAssertNil(try health()["otaCommand"])
            XCTAssertNil((try health()["displayCommand"]) as? [String: Any])
            XCTAssertEqual(service.currentPairing, pair)
            XCTAssertEqual(try report(start, stage: "ready")["status"] as? Int, 409)
        }
        // A new explicit request, not replay of any rejected request.
        service.usbState("fixture", confirmed: true)
        try service.requestUpgrade()
        let start = try XCTUnwrap(try health()["otaCommand"] as? [String: Any])
        XCTAssertTrue(oldRequestIDs.insert(try XCTUnwrap(start["requestId"] as? String)).inserted)
        let ready = try report(start, stage: "ready")
        XCTAssertEqual(ready["status"] as? Int, 200)
        XCTAssertEqual((ready["body"] as? [String: Any])?["commit"] as? Bool, true)
        XCTAssertTrue(service.firmwareControl.summary.contains("确认保存草稿"))
        XCTAssertEqual(try report(start, stage: "started")["status"] as? Int, 200)
        XCTAssertTrue(service.firmwareControl.summary.contains("设备已确认开始升级"))
        XCTAssertFalse(service.firmwareControl.summary.contains("核验通过"))
        XCTAssertNil(try health()["otaCommand"])
        XCTAssertEqual(service.currentPairing, pair)
    }

    func testMusicOnlyPermissionAdvertisesTheSharedControlTransport() throws {
        let suite = "AI-bot-music-capability-test-" + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set(true, forKey: MacMusicService.enabledKey)
        let control = MacTab5Computer(defaults: defaults, backend: .init(read: { [:] }, perform: { _, _, _ in false }))
        let service = service(computer: control)
        func health() throws -> [String: Any] {
            let root = try MacTab5Protocol.object(service.frame())
            return try XCTUnwrap((root["data"] as? [String: Any])?["connectionHealth"] as? [String: Any])
        }
        XCTAssertFalse(control.isEnabled)
        XCTAssertEqual(try health()["computerControlVersion"] as? Int, 1)
        defaults.set(false, forKey: MacMusicService.enabledKey)
        XCTAssertNil(try health()["computerControlVersion"])
    }

    func testQuotaProjectionUsesActualTAB5KeysAndCodexPlanBoundary() throws {
        var source = snapshot()
        let q = ProviderQuotaSnapshot(provider: "codex", plan: "pro", primaryPercent: 30, primaryResetsAt: Date(),
                                      weeklyPercent: 80, weeklyResetsAt: Date(), resetCreditsAvailable: 2,
                                      resetCreditExpiresAt: [1800000000, 1800000000], updatedAt: Date(), stale: true,
                                      primaryWindowSeconds: 18000, weeklyWindowSeconds: 604800)
        source = MacStatusSnapshot(version: source.version, time: source.time, epochUtc: source.epochUtc, utcOffsetSeconds: source.utcOffsetSeconds,
                                   capturedAt: source.capturedAt, codex: source.codex, claude: source.claude, musicPlaying: nil,
                                   weather: nil, stocks: nil, systemMetrics: nil, quotas: QuotaSnapshot(claude: nil, codex: q), music: nil)
        source.quotaTrend = MacQuotaHistory.build([], now: source.capturedAt)
        let root = try MacTab5Protocol.object(MacTab5Protocol.snapshot(source, device: device, session: "1", sequence: 1, command: nil))
        let details = (root["data"] as! [String: Any])["quotaDetails"] as! [[String: Any]]
        XCTAssertNil(details[1]["primary"]); XCTAssertEqual(details[1]["weekly"] as? Int, 80)
        XCTAssertEqual(details[1]["credits"] as? Int, 2); XCTAssertEqual(details[1]["stale"] as? Bool, true)
        XCTAssertNil(details[1]["primaryPercent"])
        XCTAssertNil(details[1]["primaryWindowSeconds"])
        XCTAssertEqual(details[1]["weeklyWindowSeconds"] as? Int, 604800)
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(secondsFromGMT: source.utcOffsetSeconds)
        formatter.dateFormat = "yyyy-MM-dd HH:mm"
        let expiry = formatter.string(from: Date(timeIntervalSince1970: 1800000000))
        XCTAssertEqual(details[1]["creditExpiries"] as? [String], [expiry, expiry])
        let trend = (root["data"] as! [String: Any])["quotaTrend"] as! [String: Any]
        XCTAssertEqual(trend["unit"] as? String, "weekly_percentage_points")
        XCTAssertEqual((trend["days"] as? [Any])?.count, 7)
    }

    func testDailyPayloadPreservesSourcesAndStaleFlags() throws {
        let source = snapshot(), date = source.capturedAt
        let weather = WeatherSnapshot(city: "北京", condition: "晴", temperature: 20, high: 25, low: 10, humidity: 30,
                                      weatherCode: 0, pm25: 15, airQualityIndex: 20, source: "fixture", updatedAt: date, stale: true)
        let quotes = (0..<25).map { StockQuote(symbol: "s\($0)", code: "\($0)", name: "行情\($0)", price: "1.25", changePercent: "+1%", trend: 1) }
        let metrics = SystemMetricsSnapshot(cpuPercent: 25, memoryPercent: 50, uploadBytesPerSecond: 1234,
                                            downloadBytesPerSecond: 5678, updatedAt: date)
        let music = MusicSnapshot(hasArtwork: true, title: "歌曲", artist: "歌手", album: "专辑", playing: true,
                                  elapsedSeconds: 25, durationSeconds: 100, updatedAt: date)
        let daily = MacStatusSnapshot(version: 1, time: source.time, epochUtc: source.epochUtc, utcOffsetSeconds: source.utcOffsetSeconds,
                                      capturedAt: date, codex: source.codex, claude: source.claude, musicPlaying: true,
                                      weather: weather, stocks: StockSnapshot(quotes: quotes, updatedAt: date, stale: true),
                                      systemMetrics: metrics, quotas: nil, music: music)
        let root = try MacTab5Protocol.object(MacTab5Protocol.snapshot(daily, device: device, session: "1", sequence: 1, command: nil))
        let data = root["data"] as! [String: Any]
        XCTAssertEqual((data["weather"] as? [String: Any])?["source"] as? String, "fixture")
        XCTAssertEqual((data["weather"] as? [String: Any])?["stale"] as? Bool, true)
        let stocks = data["stocks"] as! [String: Any]
        XCTAssertEqual((stocks["quotes"] as? [Any])?.count, 20); XCTAssertEqual(stocks["stale"] as? Bool, true)
        XCTAssertEqual((data["systemMetrics"] as? [String: Any])?["uploadBytesPerSecond"] as? Int, 1234)
        XCTAssertEqual((data["music"] as? [String: Any])?["title"] as? String, "歌曲")
        XCTAssertEqual((data["music"] as? [String: Any])?["hasArtwork"] as? Bool, false)
    }

    func testStatusRequiresDeviceSpecificProofAndIncrementsSequence() throws {
        let service = self.service(), nonce = MacTab5Protocol.identifier()
        service.setLANReady(true)
        XCTAssertEqual(service.status(device: device, nonce: nonce, proof: "token").0, 401)
        let proof = MacTab5Protocol.proof(key: key, message: "GET|\(device)|\(nonce)")
        XCTAssertEqual(service.status(device: "ffffffffffff", nonce: nonce, proof: proof).0, 401)
        func waitForFrame(after prior: Int64) throws -> Int64? {
            let deadline = ProcessInfo.processInfo.systemUptime + 2
            while ProcessInfo.processInfo.systemUptime < deadline {
                let (http, bytes) = service.status(device: device, nonce: nonce, proof: proof)
                if http == 200 {
                    let frame = try MacTab5Protocol.object(MacTab5Protocol.decrypt(bytes, key: key, challenge: nonce))
                    if let sequence = MacTab5Protocol.integer(frame["sequence"]), sequence > prior { return sequence }
                }
                Thread.sleep(forTimeInterval: 0.01)
            }
            return nil
        }
        let first = try XCTUnwrap(waitForFrame(after: 0))
        XCTAssertNotNil(try waitForFrame(after: first))
        let pairing = try service.preparePairing(device: device, path: "/dev/cu.usbmodem-fixture")
        XCTAssertEqual(service.status(device: device, nonce: nonce, proof: proof).0, 401)
        try service.confirmPairing(pairing)
        XCTAssertNotNil(try waitForFrame(after: first))
    }

    func testWiFiHTTPReturnsFreshPublicationWhileBuilderIsBlocked() async throws {
        final class Clock: @unchecked Sendable {
            private let lock = NSLock()
            private var tick: TimeInterval = 100
            func read() -> TimeInterval { lock.lock(); defer { lock.unlock() }; return tick }
            func set(_ value: TimeInterval) { lock.lock(); tick = value; lock.unlock() }
        }
        let entered = DispatchSemaphore(value: 0), release = DispatchSemaphore(value: 0)
        let clock = Clock()
        let pair = MacTab5Pairing(deviceId: device, usbPath: "/dev/cu.fixture", key: key, confirmed: true)
        let bridge = MacTab5Service(port: 0, sourceEnabled: { _ in false }, load: { pair }, save: { _ in },
            hostInput: {
                if clock.read() == 101 {
                    entered.signal()
                    _ = release.wait(timeout: .now() + 5)
                }
                return (clock.read(), 100)
            }, wifiClock: { clock.read() })
        let http = HTTPStatusServer(port: 0, token: { nil }, tab5: bridge, loopbackOnly: true, snapshot: { Data() })
        try http.start()
        defer { clock.set(107); release.signal(); http.stop() }
        bridge.publish(snapshot())
        for _ in 0..<100 where http.boundPort == nil { try await Task.sleep(nanoseconds: 10_000_000) }
        let port = try XCTUnwrap(http.boundPort)
        let client = URLSession(configuration: .ephemeral)
        defer { client.invalidateAndCancel() }
        func poll(_ valid: Bool = true, packed: Bool = false, report: String? = nil, signed: Bool = true) async throws -> (Int, [String: Any]?) {
            let n = MacTab5Protocol.identifier()
            var req = URLRequest(url: URL(string: "http://127.0.0.1:\(port)/tab5/v1/status")!, timeoutInterval: 1)
            req.setValue(device, forHTTPHeaderField: "X-AIBot-Device")
            req.setValue(n, forHTTPHeaderField: "X-AIBot-Nonce")
            req.setValue(valid ? MacTab5Protocol.proof(key: key, message: "GET|\(device)|\(n)") : "invalid", forHTTPHeaderField: "X-AIBot-Proof")
            if let report {
                req.setValue(report, forHTTPHeaderField: "X-Tab5-UI-Automation")
                req.setValue(signed ? MacTab5Protocol.proof(key: key, message: "UI-AUTOMATION|\(n)|\(report)") : "invalid",
                             forHTTPHeaderField: "X-Tab5-UI-Automation-Proof")
            }
            if packed {
                let version = "0.2.319-ui"
                req.setValue(version, forHTTPHeaderField: "X-Tab5-Firmware")
                req.setValue(MacTab5Protocol.proof(key: key, message: "FIRMWARE|\(n)|\(version)"), forHTTPHeaderField: "X-Tab5-Firmware-Proof")
            }
            let (bytes, response) = try await client.data(for: req)
            let code = try XCTUnwrap(response as? HTTPURLResponse).statusCode
            return (code, code == 200 ? try MacTab5Protocol.object(MacTab5Protocol.decrypt(bytes, key: key, challenge: n)) : nil)
        }
        var first: [String: Any]?
        for _ in 0..<100 {
            first = try await poll().1
            if first != nil { break }
            try await Task.sleep(nanoseconds: 10_000_000)
        }
        let sequence = try XCTUnwrap(first.flatMap { MacTab5Protocol.integer($0["sequence"]) })
        clock.set(101)
        _ = try await poll() // request the next publication without taking its lock
        XCTAssertEqual(entered.wait(timeout: .now() + 2), .success)
        let cached = try await poll()
        XCTAssertEqual(cached.0, 200)
        let cachedSequence = try XCTUnwrap(cached.1.flatMap { MacTab5Protocol.integer($0["sequence"]) })
        XCTAssertGreaterThanOrEqual(cachedSequence, sequence)
        let repeated = try await poll()
        XCTAssertEqual(repeated.1.flatMap { MacTab5Protocol.integer($0["sequence"]) }, cachedSequence,
                       "Do not make an old sample look like a new device frame.")
        let rejected = try await poll(false)
        XCTAssertEqual(rejected.0, 401)
        let capability = "1,,0,0,0,0,0"
        XCTAssertFalse(bridge.uiAutomation.wifiAvailable(for: pair), "Legacy polls must not advertise automation")
        _ = try await poll(false, report: capability)
        _ = try await poll(report: capability, signed: false)
        XCTAssertFalse(bridge.uiAutomation.wifiAvailable(for: pair), "Both proofs are required")
        _ = try await poll(report: capability)
        XCTAssertTrue(bridge.uiAutomation.wifiAvailable(for: pair), "Signed reports do not wait for the status builder")
        let request = try bridge.uiAutomation.begin(["op":"probe"], transport:"Wi-Fi", owner:pair)
        let receipt = "1,\(request),2,1280,720,1"
        bridge.uiAutomation.observe(receipt, owner:pair)
        XCTAssertNil(bridge.uiAutomation.snapshot(), "A USB report cannot finish a Wi-Fi gesture")
        _ = try await poll(report: receipt + ",1", signed: false)
        XCTAssertNil(bridge.uiAutomation.snapshot())
        _ = try await poll(report: receipt + ",1")
        XCTAssertEqual(bridge.uiAutomation.snapshot()?.request, request)
        XCTAssertTrue(bridge.uiAutomation.snapshot()?.wifiTestActive == true)
        let next = try bridge.uiAutomation.begin(["op":"probe"], transport:"Wi-Fi", owner:pair)
        _ = try await poll(report: receipt + ",1")
        XCTAssertNil(bridge.uiAutomation.snapshot(), "Repeating the old receipt cannot finish the next gesture")
        XCTAssertNotEqual(next, request)
        bridge.uiAutomation.cancel()
        let negotiated = try await poll(packed: true)
        XCTAssertEqual(negotiated.0, 200)
        XCTAssertEqual(negotiated.1?["type"] as? String, "tab5_packed")
        clock.set(107)
        let expired = try await poll()
        XCTAssertEqual(expired.0, 503)
        release.signal()
        bridge.publish(snapshot())
        var recovered: Int64?
        for _ in 0..<100 {
            recovered = try await poll().1.flatMap { MacTab5Protocol.integer($0["sequence"]) }
            if let recovered, recovered > cachedSequence { break }
            try await Task.sleep(nanoseconds: 10_000_000)
        }
        XCTAssertGreaterThan(recovered ?? 0, cachedSequence)
    }

    func testWeatherAuthenticatedUSBAndBLEReports() {
        let bridge = service()
        defer { bridge.stop() }
        XCTAssertFalse(bridge.weatherOnline(nil))
        bridge.observeUSBInfo(["deviceId":device, "usbHostAuthenticated":false], requestStarted: 0, sequence: 1)
        XCTAssertFalse(bridge.weatherOnline(device))
        bridge.observeUSBInfo(["deviceId":device, "usbHostAuthenticated":true], requestStarted: 0, sequence: 2)
        XCTAssertTrue(bridge.weatherOnline(device))
        XCTAssertFalse(bridge.weatherOnline("ffffffffffff"))
        XCTAssertFalse(bridge.weatherOnline(nil, now: ProcessInfo.processInfo.systemUptime + 9))
        bridge.rejectUSBHost()
        XCTAssertFalse(bridge.weatherOnline(nil))
        bridge.bleState("fixture", confirmed:true)
        XCTAssertFalse(bridge.weatherOnline(nil))
        bridge.observeBLEInfo([:], nonce:"fixture", statusConfirmed:true)
        XCTAssertTrue(bridge.weatherOnline(nil))
        bridge.bleState("fixture")
        XCTAssertFalse(bridge.weatherOnline(nil))
    }

    func testWeatherWiFiNeedsAuthenticatedStatusWithoutWeatherPayload() async throws {
        let bridge = service()
        defer { bridge.stop() }
        bridge.usbState("offline")
        bridge.setLANReady(true)
        _ = bridge.status(device:device, nonce:MacTab5Protocol.identifier(), proof:"invalid", headers:[:])
        XCTAssertFalse(bridge.weatherOnline(nil))
        for _ in 0..<100 {
            let n = MacTab5Protocol.identifier()
            let proof = MacTab5Protocol.proof(key:key, message:"GET|\(device)|\(n)")
            if bridge.status(device:device, nonce:n, proof:proof, headers:[:]).0 == 200 { break }
            try await Task.sleep(nanoseconds: 20_000_000)
        }
        XCTAssertTrue(bridge.weatherOnline(device))
        XCTAssertFalse(bridge.weatherOnline(nil,now:ProcessInfo.processInfo.systemUptime+9))
        bridge.setLANReady(false)
        XCTAssertFalse(bridge.weatherOnline(nil))
    }

    func testWeatherSmallScreenPongAndAuthenticatedStatus() throws {
        let usb = MacSerialConnectionState()
        usb.setConnection(port:"fixture", host:nil)
        XCTAssertFalse(usb.weatherOnline(nil))
        let pong = try XCTUnwrap(SerialBridge.parsePong(#"@AIBOT {"version":1,"type":"pong","device":"esp8266"}"#))
        usb.setConnection(port:"fixture", host:nil, handshake:pong)
        XCTAssertTrue(usb.weatherOnline(nil))
        XCTAssertFalse(usb.weatherOnline("other"))
        XCTAssertFalse(usb.weatherOnline(nil,now:ProcessInfo.processInfo.systemUptime+14))
        usb.setConnection(port:nil, host:nil)
        XCTAssertFalse(usb.weatherOnline(nil))
        let token = String(repeating:"x",count:32)
        let server = HTTPStatusServer(port:0,token:{token},snapshot:{Data()})
        func poll(_ provided:String, _ extra:String = "", local:Bool = false) {
            _ = server.response(for:"GET /status HTTP/1.1\r\nHost: fixture\r\nX-AIBot-Token: \(provided)\r\n\(extra)\r\n",loopback:local)
        }
        poll("bad")
        poll(token, local:true)
        poll(token,"X-AIBot-Device-Id: invalid\r\n")
        XCTAssertFalse(server.weatherOnline(nil))
        poll(token)
        XCTAssertTrue(server.weatherOnline(nil))
        XCTAssertFalse(server.weatherOnline(nil,now:ProcessInfo.processInfo.systemUptime+9))
        poll(token,"X-AIBot-Device-Id: esp8266-112233445566\r\n")
        XCTAssertTrue(server.weatherOnline("esp8266-112233445566"))
        XCTAssertFalse(server.weatherOnline("esp8266-112233445567"))
        server.invalidateESPUpdateStatus()
        XCTAssertFalse(server.weatherOnline(nil))
    }

    func testWiFiStatusSuppressesCachedResourcesDuringBenchmarkAndHonorsSignedAck() throws {
        final class BuilderGate: @unchecked Sendable {
            private let lock = NSLock()
            private var blocked = false
            let entered = DispatchSemaphore(value: 0), release = DispatchSemaphore(value: 0)
            func set(_ value: Bool) { lock.lock(); blocked = value; lock.unlock() }
            func waitIfBlocked() {
                lock.lock(); let wait = blocked; lock.unlock()
                if wait { entered.signal(); _ = release.wait(timeout: .now() + 5) }
            }
        }
        let gate = BuilderGate()
        let pair = MacTab5Pairing(deviceId: device, usbPath: "/dev/cu.fixture", key: key, confirmed: true)
        let bridge = MacTab5Service(port: 0, sourceEnabled: { _ in false }, load: { pair }, save: { _ in },
            hostInput: { gate.waitIfBlocked(); return (ProcessInfo.processInfo.systemUptime, 0) })
        bridge.assets.update(pets: [], cover: nil)
        bridge.publish(snapshot())
        bridge.setLANReady(true)
        defer { gate.set(false); gate.release.signal(); bridge.stop() }
        func poll(ack: String? = nil, verified: Bool = true) throws -> (sequence: Int64, data: [String: Any])? {
            let n = MacTab5Protocol.identifier()
            var headers: [String: String] = [:]
            if let ack {
                headers["x-aibot-assets"] = ack
                headers["x-aibot-assets-proof"] = verified ? MacTab5Protocol.proof(key: key, message: "ASSETS|\(n)|\(ack)") : "invalid"
            }
            let proof = MacTab5Protocol.proof(key: key, message: "GET|\(device)|\(n)")
            let (code, packet) = bridge.status(device: device, nonce: n, proof: proof, headers: headers)
            guard code == 200 else { return nil }
            let root = try MacTab5Protocol.object(MacTab5Protocol.decrypt(packet, key: key, challenge: n))
            guard let sequence = MacTab5Protocol.integer(root["sequence"]), let data = root["data"] as? [String: Any] else { return nil }
            return (sequence, data)
        }
        func waitForResource(_ present: Bool, after sequence: Int64? = nil, ack: String? = nil, verified: Bool = true) throws -> (sequence: Int64, data: [String: Any])? {
            let deadline = ProcessInfo.processInfo.systemUptime + 2
            while ProcessInfo.processInfo.systemUptime < deadline {
                if let sample = try poll(ack: ack, verified: verified),
                   sequence.map({ sample.sequence > $0 }) ?? true,
                   (sample.data["resource"] != nil) == present { return sample }
                Thread.sleep(forTimeInterval: 0.01)
            }
            return nil
        }
        let active = try XCTUnwrap(waitForResource(true))
        let ids = try XCTUnwrap(active.data["assetIds"] as? [Any]).map { ($0 as? String) ?? "-" }.joined(separator: ",")
        try bridge.beginBenchmark(gallery: true)
        XCTAssertNil(try XCTUnwrap(poll()).data["resource"])
        // A poll during the benchmark can return the plain variant of an old
        // resource-bearing cache, while a resource-free publication is still
        // queued. Pin a publisher *during* the benchmark and then observe its
        // newer sequence before ending it, so the next resource-bearing frame
        // cannot be that pre-benchmark cache.
        gate.set(true)
        _ = try poll()
        guard gate.entered.wait(timeout: .now() + 2) == .success else {
            return XCTFail("Expected benchmark publication to reach the builder gate")
        }
        let heldSequence = try XCTUnwrap(poll()).sequence
        gate.set(false); gate.release.signal()
        let benchmark = try XCTUnwrap(waitForResource(false, after: heldSequence))
        bridge.endBenchmark()
        _ = try XCTUnwrap(waitForResource(true, after: benchmark.sequence, ack: ids, verified: false))
        // Hold the asynchronous publisher at a pre-ACK build. A verified ACK
        // must suppress the old cached chunk in the current and following poll;
        // an unsigned ACK must not suppress it.
        gate.set(true)
        _ = try poll()
        guard gate.entered.wait(timeout: .now() + 2) == .success else {
            return XCTFail("Expected pre-ACK publication to reach the builder gate")
        }
        let unsigned = try XCTUnwrap(poll(ack: ids, verified: false))
        XCTAssertNotNil(unsigned.data["resource"])
        let signed = try XCTUnwrap(poll(ack: ids))
        XCTAssertEqual(signed.sequence, unsigned.sequence, "ACK must affect the held cached publication")
        XCTAssertNil(signed.data["resource"])
        let repeated = try XCTUnwrap(poll())
        XCTAssertEqual(repeated.sequence, unsigned.sequence)
        XCTAssertNil(repeated.data["resource"])
        gate.set(false); gate.release.signal()
        XCTAssertNotNil(try waitForResource(false, after: unsigned.sequence, ack: ids))
        XCTAssertNil(try XCTUnwrap(poll()).data["resource"])
    }

    func testReadThenSaveRequiresMatchingReceiptAndFreshRevision() throws {
        let service = self.service()
        var delivered = 0
        service.displaySettings(nil) { result in XCTAssertEqual(try? result.get(), self.settings); delivered += 1 }
        let read = try command(service)
        XCTAssertTrue(read["settings"] is NSNull); XCTAssertEqual(delivered, 0)
        XCTAssertEqual(try send(report(read, service: service), to: service).1["status"] as? Int, 200)
        XCTAssertEqual(delivered, 1)
        var desired = settings; desired.brightness = 90
        service.displaySettings(desired) { _ in delivered += 1 }
        let write = try command(service)
        XCTAssertEqual((write["settings"] as? [String: Any])?["brightness"] as? Int, 90)
        var receipt = report(write, service: service)
        var actual = desired; actual.revision = "deadbeef"; receipt["settings"] = actual.object
        XCTAssertEqual(try send(receipt, to: service).1["status"] as? Int, 200); XCTAssertEqual(delivered, 2)
        service.displaySettings(desired) { result in
            guard case .failure(let error) = result else { return XCTFail("stale revision accepted") }
            XCTAssertEqual(error as? MacTab5Error, .staleRevision)
        }
    }

    func testReplayAndDuplicateReceiptsNeverCompleteTwice() throws {
        let service = self.service(); var delivered = 0
        service.displaySettings(nil) { _ in delivered += 1 }
        let read = try command(service), receipt = report(read, service: service), nonce = MacTab5Protocol.identifier()
        XCTAssertEqual(try send(receipt, to: service, nonce: nonce).1["status"] as? Int, 200)
        XCTAssertEqual(try send(receipt, to: service, nonce: nonce).1["status"] as? Int, 409)
        XCTAssertEqual(try send(receipt, to: service).1["status"] as? Int, 200)
        var changed = receipt; var other = settings; other.volume = 99; changed["settings"] = other.object
        XCTAssertEqual(try send(changed, to: service).1["status"] as? Int, 409)
        XCTAssertEqual(delivered, 1)
    }

    func testInvalidSessionTimeRequestAndConflictDoNotReportSaved() throws {
        let service = self.service(); var outcome: Result<MacTab5DisplaySettings, Error>?
        service.displaySettings(nil) { outcome = $0 }
        let read = try command(service)
        for field in ["session", "issuedAt", "requestId"] {
            var bad = report(read, service: service)
            if field == "issuedAt" { bad[field] = 0 } else { bad[field] = "bad" }
            XCTAssertNotEqual(try send(bad, to: service).1["status"] as? Int, 200); XCTAssertNil(outcome)
        }
        XCTAssertEqual(try send(report(read, service: service, ok: false, error: "conflict"), to: service).1["status"] as? Int, 200)
        guard let outcome, case .failure(let error) = outcome else { return XCTFail("conflict reported as saved") }
        XCTAssertEqual(error as? MacTab5Error, .staleRevision)
        service.displaySettings(settings) { result in
            guard case .failure = result else { return XCTFail("write allowed without reread") }
        }
    }

    func testPendingBusyStopAndExpiredTransaction() throws {
        let service = self.service(); var failed = 0
        service.displaySettings(nil) { if case .failure = $0 { failed += 1 } }
        service.displaySettings(nil) { if case .failure(let error) = $0, error as? MacTab5Error == .busy { failed += 1 } }
        XCTAssertEqual(failed, 1); service.stop(); XCTAssertEqual(failed, 2)
        let transaction = MacTab5DisplayTransaction(), id = try transaction.begin(nil, now: 100)
        XCTAssertEqual(transaction.command?["expiresAt"] as? Int64, 20100)
        XCTAssertFalse(transaction.cancel("other")); XCTAssertTrue(transaction.cancel(id)); XCTAssertFalse(transaction.cancel(id))
        XCTAssertThrowsError(try transaction.begin(settings, now: 200))
    }

    func testPairingStagesKeyBeforeDeviceAndNeverOverwritesForeignRecord() throws {
        var disk: MacTab5Pairing?
        let service = MacTab5Service(port: 8765, load: { disk }, save: { disk = $0 })
        let staged = try service.preparePairing(device: device, path: "/dev/cu.usbmodem-fixture")
        XCTAssertEqual(staged, disk); XCTAssertFalse(staged.confirmed); XCTAssertEqual(staged.key.count, 32)
        let again = try service.preparePairing(device: device, path: "/dev/cu.usbmodem-new")
        XCTAssertEqual(again.key, staged.key)
        try service.confirmPairing(again); XCTAssertEqual(disk?.confirmed, true)
        XCTAssertThrowsError(try service.preparePairing(device: "ffffffffffff", path: "/dev/cu.usbmodem-other"))
        XCTAssertEqual(disk?.deviceId, device)
    }

    func testKeychainFailureDoesNotCreateOrReplacePairing() {
        let service = MacTab5Service(port: 8765, load: { throw MacTab5Error.keychain }, save: { _ in XCTFail("must not overwrite unreadable pairing") })
        XCTAssertThrowsError(try service.preparePairing(device: device, path: "/dev/cu.usbmodem-fixture"))
        XCTAssertNil(service.currentPairing)
    }

    func testDiscoveryIsAuthenticatedAndBindsNonceHostPort() throws {
        let service = self.service(), f = try fixture(), request = Data((f["discovery"] as! String).utf8)
        XCTAssertNil(service.discovery(request, address: "192.168.1.20"))
        service.setLANReady(true)
        XCTAssertEqual(service.discovery(request, address: "192.168.1.20"), Data((f["discoveryReply"] as! String).utf8))
        let route = MacTab5Discovery.route(request, peer:"192.168.1.42", local:"10.0.0.8", esp:nil,
                                          tab5:service.discovery, matchingAddress:{ $0 == "192.168.1.42" ? "192.168.1.20" : nil })
        XCTAssertEqual(route?.sourceAddress, "192.168.1.20")
        XCTAssertEqual(route?.bytes, Data((f["discoveryReply"] as! String).utf8))
        var bad = request; bad[bad.count - 1] ^= 1
        XCTAssertNil(service.discovery(bad, address: "192.168.1.20")); XCTAssertNil(service.discovery(request, address: "8.8.8.8"))
    }
}
