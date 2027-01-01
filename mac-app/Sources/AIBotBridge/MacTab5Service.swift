import Foundation
import CryptoKit
import OSLog

// The inner delivery check survives the current request callback until the final socket write.
typealias MacTab5ReviewedDelivery = (@escaping () -> Bool) -> Void

final class MacTab5Service {
    typealias DisplayCompletion = (Result<MacTab5DisplaySettings, Error>) -> Void
    private let lock = NSLock()
    // Status polls never take the service lock, which protects frame building.
    // Writers acquire the service lock before this one; the Wi-Fi reader never
    // calls back into service, resource or firmware state while holding it.
    private let wifiLock = NSLock()
    private let wifiPublisher = DispatchQueue(label: "AI-bot.tab5-wifi-status", qos: .userInitiated)
    private let wifiClock: () -> TimeInterval
    private let startedAt: TimeInterval
    private let reviewedWallClock: () -> Int64
    private var wifiPair: MacTab5Pairing?
    private var wifiBlocked = true, wifiBenchmark = false
    private var wifiGeneration: UInt64 = 0
    // Separate authorization epoch: an authenticated status packet after a
    // freshness gap must not make an old request/grant valid again.
    // Both fields are protected by wifiLock.
    private var reviewedLinkGeneration:UInt64=0
    private var reviewedLinkSeen:TimeInterval = -.infinity
    struct StatusFrame {
        let data: Data
        let sampledAt: TimeInterval
        let sessionGeneration: UInt64
        let carriesAntigravitySession: Bool
    }
    private struct WiFiAccess: Equatable {
        let sources: Int
        let owner: MacAntigravityTab5Status.Owner?
    }
    private struct TitleLease {
        let sampled: TimeInterval
        let epoch: UUID
    }
    private struct WiFiFrame {
        let plain: Data, resource: Data?, sampledAt: TimeInterval, activityAccess: WiFiAccess
        let sessionGeneration: UInt64, carriesAntigravitySession: Bool
        var standby: TitleLease?
        var detachedTitles = false
        let resourceSlot: Int?, resourceID: String?
        func resourceAcknowledged(_ ids: [String]) -> Bool {
            guard let slot = resourceSlot, let id = resourceID, ids.indices.contains(slot) else { return false }
            return ids[slot] == id
        }
    }
    private var wifiFrame: WiFiFrame?
    // Protected by wifiLock. A fresh duplicate Wi-Fi snapshot can make R22
    // spend its only titles retry on the old session when USB disappears.
    private var usbChatAck: TimeInterval = -.infinity
    private var lastStandby: TimeInterval = -.infinity
    private var endingStandby = false
    // wifiLock. Only a recently populated USB chat needs an R22 handoff.
    // A verified GET can warm titles, never grant an RPC or renew a lease.
    private var usbCatalogAt: TimeInterval = -.infinity
    private var wifiCatalogStart: TimeInterval?
    private func recordUSBChat(_ active: Bool) {
        wifiLock.lock(); defer { wifiLock.unlock() }
        usbChatAck = active ? wifiClock() : -.infinity
        if active {
            wifiCatalogStart = nil
            usbCatalogAt = indexScope?.transport == "USB" && index.revision(at: usbChatAck) > 0 ? usbChatAck : -.infinity
        }
    }
    // R25 can spend its only automatic retry against the old Wi-Fi snapshot
    // while the listener is down. On orderly exit keep serving USB, but let
    // the last standby frame age out (6 s plus a small delivery allowance).
    func beginStandbyShutdown() -> TimeInterval {
        lock.lock(); defer { lock.unlock() }
        wifiLock.lock(); defer { wifiLock.unlock() }
        let now = wifiClock()
        guard let request = pendingAntigravityRead, request.binding.transport == "USB",
              request.titleLease != nil, (0..<8).contains(now-usbChatAck),
              (0..<6.35).contains(now-lastStandby) else { return 0 }
        endingStandby = true
        return 6.35 - (now-lastStandby)
    }
    func cancelStandbyShutdown() {
        wifiLock.withLock { endingStandby = false }
    }
    // The verified ACK must affect the cached response immediately, even when
    // the asynchronous publisher is still building a pre-ACK resource frame.
    private var wifiAcknowledgedAssets: [String] = []
    private var wifiPendingAssets: String?, wifiPendingFirmware: String?
    private var wifiPublishing = false, wifiRefreshRequested = false, wifiResourceRequested = false
    private var wifiSeen: TimeInterval = -.infinity
    private var snapshotTick: TimeInterval = -.infinity // service lock
    private let localDiagnostics: MacTab5LocalDiagnostics?
    private let loadPairing: () throws -> MacTab5Pairing?
    private let savePairing: (MacTab5Pairing) throws -> Void
    private let host: () -> String?
    private let latestMusic: () -> (snapshot: MusicSnapshot?, cover: Data?)?
    private let deviceEnabled: () -> Bool
    private let sourceEnabled: (String) -> Bool
    private let antigravityOwner: (String) -> MacAntigravityTab5Status.Owner?
    private let antigravityStatus: MacAntigravityTab5Status
    private struct ReviewedAntigravityBinding: Equatable {
        let pair: MacTab5Pairing
        let owner: MacAntigravityTab5Status.Owner
        let statusGeneration: UInt64
        let lanGeneration: UInt64
        let reviewedLinkGeneration:UInt64
        let transport: String
    }
    private final class ReviewedRecipient {
        let connection: AnyObject
        let binding: ReviewedAntigravityBinding
        init(connection:AnyObject,binding:ReviewedAntigravityBinding){self.connection=connection;self.binding=binding}
    }
    private let reviewedAntigravity = MacAntigravityReviewedShare<ReviewedAntigravityBinding>()
    // Title metadata belongs to the registered pair. A grant additionally
    // belongs to exactly one transport and epoch, even for identical titles.
    private let antigravityCLI:(()->String?)?
    private(set) var antigravityBrowser:MacAntigravityBrowser? // main queue only
    private struct CatalogRecipient: Equatable {
        let pair: MacTab5Pairing
        let owner: MacAntigravityTab5Status.Owner
    }
    private struct AntigravityRequestBinding: Equatable {
        let pair: MacTab5Pairing
        let owner: MacAntigravityTab5Status.Owner
        let lanGeneration: UInt64
        let reviewedLinkGeneration:UInt64
        let transport: String
        var recipient: CatalogRecipient { .init(pair:pair, owner:owner) }
    }
    private final class AntigravityReadRequest {
        let binding: AntigravityRequestBinding
        let createdAt:TimeInterval
        let page:Int
        var grouped = false
        var catalogNotBefore: Int64?
        var lastRead:TimeInterval
        var focusMenu = [MacAntigravitySessionChoice]()
        var focusShare: String?
        var titleRevision = 0
        var titlePrefix = 0
        var titleCount = 0
        var titleLease: TitleLease?
        var waitForWiFiClock = false
        var reply: MacGeminiReply?
        var authorized=false // only changed while service lock held
        init(_ binding:AntigravityRequestBinding,now:TimeInterval,page:Int) {self.binding=binding;self.createdAt=now;self.page=page;self.lastRead=now}
    }
    private let geminiDesktop: MacGeminiDesktop?
    private let geminiAvailable: () -> Bool
    private let geminiSubmit: MacGeminiReply.Submit?
    private var pendingAntigravityRead: AntigravityReadRequest?
    private var geminiLinkEpochs: [String: UInt64] = [:]
    private var linkTimes: [String: TimeInterval] = [:]
    private var indexScope: AntigravityRequestBinding?
    private var indexRecipient: CatalogRecipient?
    private var lastDirectoryTransport: String?
    private var indexScan: UUID?
    private var usbIndexClaim: (recipient: CatalogRecipient, at: TimeInterval)?
    private var index = MacGeminiCatalogIndex()
    private static let catalogLog = Logger(subsystem: "io.github.yaoyouzhong.aibot.bridge", category: "GeminiCatalog")
    // Advisory wake only. The normal frame builder still checks the current
    // registration, transport, sample time and authorization on every delivery.
    @MainActor var refreshGeminiStatus: (() -> Void)?
    private var lastAntigravityRequest: TimeInterval = -.infinity
    private let onAntigravityReadRequest: ((AnyObject)->Void)?
    private let claudeSessions: MacClaudeSessionSampler?
    private let claudeIdentity: MacClaudeIdentity?
    let claudeReplies: MacClaudeReplyReader
    let port: UInt16
    let session = MacTab5Protocol.identifier()
    private var pairing: MacTab5Pairing?
    private var pairingReadable = true
    private var snapshot: MacStatusSnapshot?
    private var sequence: Int64 = 0
    private var inputActivity = MacTab5InputActivity()
    private let hostInput: () -> (uptime: TimeInterval, idle: TimeInterval)
    private var musicFrames = 0, unavailableMusicFrames = 0
    private var usbConfirmedSessions = 0, usbInterruptions = 0
    private var usbRecentFailures: [(TimeInterval,String)] = []
    private var usbOperationStarted: TimeInterval?, usbOperationLast = 0.0, usbOperationMax = 0.0
    private var usbOperationHeartbeats = 0
    private var maximumMusicAge: TimeInterval = 0
    private var lanReady = false
    private var stopped = false
    private var maintenance = false
    private var benchmarkMode = 0
    private var lastUSB: TimeInterval = -.infinity
    private var usbReportedActive: String?
    private var lastWiFi: TimeInterval {
        wifiLock.lock(); defer { wifiLock.unlock() }; return wifiSeen
    }
    private var lastBLE: TimeInterval = -.infinity
    private var bleStandbyAt: TimeInterval = -.infinity
    private var bleNote = "尚未启用"
    private var firmware: String?
    // Keep the diagnostic cache, but compare only a fresh confirmed report.
    private struct UpdateFirmwareReport {
        let pair: MacTab5Pairing
        let version: String?
        let tick: TimeInterval
    }
    private var usbUpdateReport: UpdateFirmwareReport?, bleUpdateReport: UpdateFirmwareReport?
    private var wifiUpdateReport: UpdateFirmwareReport? // protected by wifiLock
    // Only completed status exchanges count. Discovery and standby are insufficient.
    func weatherOnline(_ hardwareID: String?, now: TimeInterval = ProcessInfo.processInfo.systemUptime) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard !stopped, !maintenance, deviceEnabled(), let pair = pairing, pair.confirmed,
              hardwareID == nil || hardwareID == pair.deviceId else { return false }
        func fresh(_ report: UpdateFirmwareReport?) -> Bool {
            guard let report else { return false }
            return report.pair == pair && (0..<8).contains(now - report.tick)
        }
        if !usbAuthenticationRejected && usbWeatherAllowed && fresh(usbUpdateReport) { return true }
        if fresh(bleUpdateReport) && (0..<8).contains(now - lastBLE) { return true }
        wifiLock.lock(); defer { wifiLock.unlock() }
        return lanReady && !wifiBlocked && wifiPair == pair && fresh(wifiUpdateReport)
    }
    private var usbWeatherAllowed = false

    var updateFirmwareStatus: (online: Bool, current: String?, last: String?) {
        lock.lock(); defer { lock.unlock() }
        let now = ProcessInfo.processInfo.systemUptime
        func recent(_ tick: TimeInterval) -> Bool { now >= tick && now - tick < 8 }
        wifiLock.lock()
        let wifi = lanReady && recent(wifiSeen)
        let wifiReport = wifiUpdateReport
        wifiLock.unlock()
        let usb = !usbAuthenticationRejected && recent(lastUSB), ble = recent(lastBLE)
        let online = deviceEnabled() && !stopped && !maintenance && pairing?.confirmed == true && (usb || wifi || ble)
        let reports = [usb ? usbUpdateReport : nil, wifi ? wifiReport : nil, ble ? bleUpdateReport : nil]
            .compactMap { $0 }.filter { $0.pair == pairing && recent($0.tick) }
        return (online, online ? reports.max(by: { $0.tick < $1.tick })?.version : nil,
                firmwareDevice == pairing?.deviceId ? firmware : nil)
    }
    private var firmwareDevice: String?
    private var usbNote = "尚未连接"
    private var usbAuthenticationRejected = false
    private var discoveryNote = "等待启动"
    private var nonces: [String: TimeInterval] = [:]
    private let display = MacTab5DisplayTransaction()
    let assets = MacTab5Assets()
    let gallery: MacTab5Gallery
    let computer: MacTab5Computer
    let unlock: MacHostUnlock
    let codex: MacTab5Codex
    let claude: MacClaudeWorkspace
    let voice: MacTab5Voice
    let desktop: MacTab5Desktop
    let birthdays: MacBirthdays
    let agenda: MacAgenda
    let interactionDiagnostics = MacTab5InteractionDiagnostics()
    let bleDiagnostics = MacTab5BLEDiagnostics()
    let deviceDiagnostics = MacTab5RuntimeDiagnostics()
    let screenPreview = MacTab5ScreenPreview()
    let uiAutomation = MacTab5UIAutomation()
    let firmwareControl: MacTab5Firmware
    private let runtimeHealth = MacRuntimeHealth()
    private let networkDiagnostics: () -> MacNetworkDiagnosticSample?
    private var activeOperations = 0
    private var displayCompletion: DisplayCompletion?

    init(port: UInt16, host: @escaping () -> String? = LocalNetworkIdentity.privateIPv4, gallery: MacTab5Gallery = MacTab5Gallery(), computer: MacTab5Computer = MacTab5Computer(), codex: MacTab5Codex = MacTab5Codex(), voice: MacTab5Voice = MacTab5Voice(), birthdays: MacBirthdays = .shared, agenda: MacAgenda = .shared,
         networkDiagnostics: @escaping () -> MacNetworkDiagnosticSample? = { nil }, unlock: MacHostUnlock = MacHostUnlock(),
         music: @escaping () -> (snapshot: MusicSnapshot?, cover: Data?)? = { nil },
         enabled: @escaping () -> Bool = { true }, sourceEnabled: @escaping (String) -> Bool = { _ in true }, claudeSessions: MacClaudeSessionSampler? = nil, claudeIdentity: MacClaudeIdentity? = nil, claudeReplies: MacClaudeReplyReader? = nil,
         load: @escaping () throws -> MacTab5Pairing? = { try MacTab5PairingStore().load() },
         save: @escaping (MacTab5Pairing) throws -> Void = { try MacTab5PairingStore().save($0) }, diagnostics: MacTab5LocalDiagnostics? = nil, claudeWorkspace: MacClaudeWorkspace? = nil,
         hostInput: @escaping () -> (uptime: TimeInterval, idle: TimeInterval) = {
             (ProcessInfo.processInfo.systemUptime, MacIdleTime.seconds())
         }, wifiClock: @escaping () -> TimeInterval = { ProcessInfo.processInfo.systemUptime },
         firmwareControl: MacTab5Firmware = MacTab5Firmware(),
         antigravityOwner: @escaping (String) -> MacAntigravityTab5Status.Owner? = { _ in nil },
         reviewedWallClock: @escaping () -> Int64 = { Int64(Date().timeIntervalSince1970 * 1000) },
         antigravityCLI:(()->String?)? = nil,
         geminiDesktop: MacGeminiDesktop? = nil, geminiSubmit: MacGeminiReply.Submit? = nil,
         geminiAvailable: @escaping () -> Bool = { true },
         antigravityReadRequest: ((AnyObject)->Void)? = nil) {
        self.localDiagnostics = diagnostics; self.hostInput = hostInput
        self.wifiClock = wifiClock; self.startedAt = wifiClock()
        self.reviewedWallClock = reviewedWallClock; self.firmwareControl = firmwareControl
        self.geminiDesktop = geminiDesktop
        self.geminiAvailable = geminiAvailable
        self.geminiSubmit = geminiSubmit
        self.antigravityCLI=antigravityCLI
        self.antigravityOwner = antigravityOwner; self.onAntigravityReadRequest = antigravityReadRequest
        antigravityStatus = MacAntigravityTab5Status(clock:wifiClock)
        self.port = port; self.host = host; self.latestMusic = music; self.gallery = gallery; self.computer = computer; self.codex = codex; self.voice = voice; loadPairing = load; savePairing = save
        self.networkDiagnostics = networkDiagnostics; self.unlock = unlock
        self.deviceEnabled = enabled; self.sourceEnabled = sourceEnabled; self.claudeSessions = claudeSessions
        self.claudeIdentity = claudeIdentity
        self.claudeReplies = claudeReplies ?? MacClaudeReplyReader(enabled:{ enabled() && sourceEnabled("activity") })
        claude = claudeWorkspace ?? MacClaudeWorkspace(enabled:{ enabled() && sourceEnabled("activity") })
        self.birthdays = birthdays; self.agenda = agenda
        desktop = MacTab5Desktop(codex: codex, diagnostics: diagnostics)
        interactionDiagnostics.localDiagnostics = diagnostics
        assets.diagnostics = diagnostics.map { log in { log.cover($0) } }
        codex.currentEditor = desktop
        codex.taskAppend = { [weak desktop] task, text, authorized, captureBaseline in
            guard let desktop else { throw MacCodexDesktopError.rejected("desktop_owner_unavailable") }
            try desktop.appendTask(task: task, text: text, authorized: authorized, captureBaseline: captureBaseline)
        }
        voice.beforeStart = { [weak desktop] task, device in desktop?.prepareVoice(task: task, device: device) }
        computer.unlockConfigured = { [unlock] in unlock.hasCredential }
        do { let record = try load(); try record?.validate(); pairing = record; wifiPair = record }
        catch { pairingReadable = false; usbNote = "无法读取配对记录，请检查钥匙串权限" }
    }

    var currentPairing: MacTab5Pairing? { lock.lock(); defer { lock.unlock() }; return pairing }

    // Never put this metadata into the shared desktop/ESP status snapshot.
    // This gate is safe from the Wi-Fi reader: it does not take service.lock.
    private func antigravityRecipient(_ pair: MacTab5Pairing?) -> MacAntigravityTab5Status.Owner? {
        guard let pair, pair.confirmed, deviceEnabled(), sourceEnabled("activity") else { return nil }
        return antigravityOwner(pair.deviceId)
    }
    var canShareAntigravityStatus: Bool {
        lock.lock(); defer { lock.unlock() }
        return !stopped && !maintenance && benchmarkMode == 0 && antigravityRecipient(pairing) != nil
    }
    @discardableResult func enableAntigravityStatus(_ state: MacAntigravitySessionState, connection: AnyObject? = nil, request:AnyObject? = nil) -> Bool {
        lock.lock()
        if let request, !antigravityRequestCurrentLocked(request) {lock.unlock();return false}
        let allowed = antigravityStatus.enable(owner:!stopped && !maintenance && benchmarkMode == 0 ? antigravityRecipient(pairing):nil,state:state,connection:connection)
        lock.unlock();requestWiFiPublication()
        return allowed
    }
    @discardableResult func updateAntigravityStatus(_ state: MacAntigravitySessionState, connection: AnyObject? = nil, request:AnyObject? = nil) -> Bool {
        lock.lock()
        if let request, !antigravityRequestCurrentLocked(request) {lock.unlock();return false}
        let owner = !stopped && !maintenance && benchmarkMode == 0 ? antigravityRecipient(pairing):nil
        let before = antigravityStatus.access(owner:owner).generation
        let allowed = antigravityStatus.update(owner:owner,state:state,connection:connection)
        let after = antigravityStatus.access(owner:owner).generation
        lock.unlock()
        if before != after || !allowed { requestWiFiPublication() }
        return allowed
    }
    func revokeAntigravityStatus() {
        antigravityStatus.revoke()
        invalidateReviewedDelivery()
    }
    private func invalidateReviewedDelivery() {
        reviewedAntigravity.revokeAll()
        wifiLock.lock(); defer { wifiLock.unlock() }
        if wifiFrame?.carriesAntigravitySession == true { wifiFrame = nil }
        scheduleWiFiPublicationLocked()
    }
    // Caller holds service lock; follows the same service->Wi-Fi lock order
    // and fresh link checks as reviewedBindingLocked, without status consent.
    private func observeGeminiLinkLocked(_ transport: String, confirmed: Bool) {
        let now = wifiClock()
        if transport == "USB" { usbIndexClaim = nil }
        if transport == "USB", confirmed || usbAuthenticationRejected { antigravityStatus.dropTitles() }
        if !confirmed || !(0..<8).contains(now - (linkTimes[transport] ?? -.infinity)) {
            geminiLinkEpochs[transport, default: 0] &+= 1
            if let request = pendingAntigravityRead, request.binding.transport == transport {
                pendingAntigravityRead = nil
                // R25 keeps its inactive list on Wi-Fi only while the local
                // directory is still connected. Revoke the USB share either way.
                if transport == "USB", !confirmed, !usbAuthenticationRejected, lanReady,
                   wifiLock.withLock({ (0..<8).contains(now - usbChatAck) }),
                   request.authorized, request.grouped, let lease = request.titleLease,
                   lastDirectoryTransport == transport, request.binding.recipient == indexRecipient,
                   request.binding.pair == pairing, antigravityRecipient(pairing) == request.binding.owner,
                   request.titleRevision > 0, request.titleRevision == index.revision(at:now),
                   lease.epoch == reviewedAntigravity.deliveryEpoch(),
                   antigravityStatus.detachTitles(owner:request.binding.owner,connection:request,lastLease:lease.sampled) {
                    invalidateReviewedDelivery()
                } else { revokeAntigravityStatus() }
            }
            if indexScope?.transport == transport { detachGeminiIndexLocked() }
        }
        linkTimes[transport] = confirmed ? now : nil
    }

    private func antigravityRequestBindingLocked(_ expected:MacTab5Pairing? = nil, transport: String = "Wi-Fi", indexOnly: Bool = false) -> AntigravityRequestBinding? {
        guard !stopped,!maintenance,benchmarkMode==0, let pair=pairing, expected == nil || expected == pair,
              let owner=antigravityRecipient(pair) else {return nil}
        if transport == "USB" || transport == "BLE" {
            // A verified HOST_ACK may prepare metadata for the very first
            // frame. It never satisfies an RPC, status grant or link heartbeat.
            if indexOnly, transport == "USB", !usbAuthenticationRejected, let claim = usbIndexClaim,
               claim.recipient == CatalogRecipient(pair:pair,owner:owner), (0..<1).contains(wifiClock()-claim.at) {
                return .init(pair:pair,owner:owner,lanGeneration:0,
                             reviewedLinkGeneration:(geminiLinkEpochs[transport] ?? 0) &+ 1,transport:transport)
            }
            let report = transport == "USB" ? usbUpdateReport : bleUpdateReport
            guard transport != "USB" || !usbAuthenticationRejected,
                  report?.pair == pair, let tick = report?.tick,
                  (0..<8).contains(ProcessInfo.processInfo.systemUptime - tick),
                  let seen = linkTimes[transport], (0..<8).contains(wifiClock() - seen) else { return nil }
            return .init(pair: pair, owner: owner, lanGeneration: 0,
                         reviewedLinkGeneration: geminiLinkEpochs[transport] ?? 0, transport: transport)
        }
        guard transport == "Wi-Fi", lanReady else { return nil }
        wifiLock.lock(); defer { wifiLock.unlock() }
        guard wifiPair == pair else { return nil }
        let now = wifiClock()
        let recent = (0..<8).contains(now - reviewedLinkSeen)
        let live = recent && wifiUpdateReport?.pair == pair &&
            (0..<8).contains(ProcessInfo.processInfo.systemUptime - wifiSeen)
        // Bind a speculative scan to the epoch the first successful status
        // will establish. All readers still require a delivered status.
        // R22 may poll again only after ~2 s. Keep the scan valid for the
        // heartbeat window even though status publication waits at most 1 s.
        let preview = indexOnly && wifiCatalogStart.map { (0..<8).contains(now - $0) } == true
        guard live || preview else { return nil }
        return .init(pair: pair, owner: owner, lanGeneration: wifiGeneration,
                     reviewedLinkGeneration: recent ? reviewedLinkGeneration : reviewedLinkGeneration &+ 1, transport: transport)
    }

    var preparingWiFiCatalog: Bool {
        wifiLock.lock(); defer { wifiLock.unlock() }
        return wifiFrame == nil && warmingWiFiCatalogLocked(wifiClock())
    }

    private func warmingWiFiCatalogLocked(_ now: TimeInterval) -> Bool {
        guard let started = wifiCatalogStart else { return false }
        return (0..<1).contains(now - started)
    }

    private func clearGeminiIndexLocked() {
        antigravityStatus.dropTitles()
        indexScope = nil
        indexScan = nil
        indexRecipient = nil
        lastDirectoryTransport = nil
        index.clear()
    }

    // The gap between losing USB and the first verified Wi-Fi poll can span
    // several publications. Cancel the old scan, never extend the sample TTL.
    private func detachGeminiIndexLocked() {
        indexScan = nil
        indexScope = nil
        guard let recipient = indexRecipient, recipient.pair == pairing,
              recipient.owner == antigravityRecipient(pairing),
              !usbAuthenticationRejected, index.revision(at:wifiClock()) > 0 else {
            clearGeminiIndexLocked()
            return
        }
    }

    // Called once on a new, proof-verified serial connection. Bound the
    // initial metadata wait on the USB worker, outside both service locks.
    func prepareCatalogAfterUSBClaim(_ pair: MacTab5Pairing) {
        let ready = DispatchSemaphore(value:0)
        lock.lock()
        guard let desktop = geminiDesktop, antigravityCLI != nil, pairing == pair, let owner = antigravityRecipient(pair),
              !stopped, !maintenance, benchmarkMode == 0, !usbAuthenticationRejected,
              pendingAntigravityRead == nil, linkTimes["USB"] == nil, indexScope == nil else { lock.unlock(); return }
        usbIndexClaim = (.init(pair:pair, owner:owner),wifiClock())
        _ = geminiRevisionLocked(desktop, ready:ready)
        let scanning = indexScan != nil
        lock.unlock()
        if scanning { _ = ready.wait(timeout:.now() + .milliseconds(150)) }
    }

    // Only a confirmed, enabled pair can start an asynchronous metadata scan.
    // Its result must still belong to the same registration and heartbeat epoch.
    private func geminiRevisionLocked(_ desktop: MacGeminiDesktop, ready: DispatchSemaphore? = nil) -> Int {
        let preferred = pendingAntigravityRead?.binding.transport
        guard let scope = ([preferred].compactMap { $0 } + ["USB","Wi-Fi","BLE"]).lazy
            .compactMap({ self.antigravityRequestBindingLocked(transport: $0, indexOnly: true) }).first else {
            detachGeminiIndexLocked()
            return 0
        }
        let now = wifiClock()
        if scope.recipient != indexRecipient || (scope != indexScope && index.revision(at:now) == 0) {
            clearGeminiIndexLocked()
            indexRecipient = scope.recipient
        }
        if scope != indexScope { indexScan = nil; indexScope = scope }
        if indexScan == nil && index.due(now) {
            let ticket = UUID()
            indexScan = ticket
            DispatchQueue.global(qos: .utility).async { [weak self] in
                defer { ready?.signal() }
                guard let self else { return }
                func valid() -> Bool {
                    self.lock.lock(); defer { self.lock.unlock() }
                    return self.indexScan == ticket && self.antigravityRequestBindingLocked(transport: scope.transport, indexOnly: true) == scope
                }
                let titles = desktop.entries(names: true, current: valid)?.map { $0.choice }
                self.lock.lock(); defer { self.lock.unlock() }
                guard self.indexScan == ticket else { return }
                self.indexScan = nil
                guard self.antigravityRequestBindingLocked(transport: scope.transport, indexOnly: true) == scope else {
                    self.detachGeminiIndexLocked(); return
                }
                let tick = self.wifiClock()
                let old = self.index.revision(at: tick)
                self.index.record(titles, at: tick)
                if scope.transport == "Wi-Fi" { self.requestWiFiPublication() }
                if self.index.revision(at: tick) != old {
                    self.antigravityStatus.dropTitles()
                    DispatchQueue.main.async { [weak self] in self?.refreshGeminiStatus?() }
                }
            }
        }
        return index.revision(at: now)
    }

    private func antigravityRequestCurrentLocked(_ token:AnyObject) -> Bool {
        guard let request=token as? AntigravityReadRequest,pendingAntigravityRead === request else{return false}
        let age=wifiClock()-request.createdAt
        if antigravityRequestBindingLocked(request.binding.pair, transport: request.binding.transport) != request.binding || !age.isFinite || age<0 || (!request.authorized && age>=120) || (antigravityCLI != nil && request.authorized && wifiClock()-request.lastRead>=30) {
            pendingAntigravityRead=nil
            revokeAntigravityStatus()
            return false
        }
        return true
    }
    func antigravityReadRequestCurrent(_ token:AnyObject)->Bool {
        lock.lock();defer {lock.unlock()}
        return antigravityRequestCurrentLocked(token)
    }
    func finishAntigravityReadRequest(_ token:AnyObject) {
        lock.lock();defer {lock.unlock()}
        if let request=token as? AntigravityReadRequest,pendingAntigravityRead === request {pendingAntigravityRead=nil;revokeAntigravityStatus()}
    }
    private func reserveAntigravityReadRequest(_ pair:MacTab5Pairing, transport: String, grouped: Bool)->(AntigravityReadRequest,Bool)? {
        lock.lock();defer {lock.unlock()}
        guard antigravityCLI != nil || onAntigravityReadRequest != nil,let binding=antigravityRequestBindingLocked(pair, transport: transport) else{return nil}
        let switched = pendingAntigravityRead.map { $0.binding != binding } ?? false
        if switched { pendingAntigravityRead = nil; revokeAntigravityStatus() }
        if let existing=pendingAntigravityRead,antigravityRequestCurrentLocked(existing),existing.binding==binding,!existing.authorized {return existing.grouped == grouped ? (existing,false) : nil}
        let now=wifiClock()
        let previous = antigravityCLI == nil ? nil : pendingAntigravityRead
        // A lost mailbox already revoked its grant and removed the request.
        // Admit a fresh grouped request on the other authenticated link once,
        // only after the previous link successfully served an unselected list.
        let handoff = grouped && now >= lastAntigravityRequest
            && indexRecipient == binding.recipient && index.revision(at:now) > 0
            && lastDirectoryTransport.map { $0 != transport } == true
        guard now.isFinite,now>=0,switched || previous != nil || handoff || now-lastAntigravityRequest>=5 else{return nil}
        let request=AntigravityReadRequest(binding,now:now,page:grouped ? 0 : (previous?.page ?? -1)+1)
        request.grouped = grouped
        revokeAntigravityStatus() // no old share may survive a newly accepted request
        if handoff && lastDirectoryTransport == "USB" && transport == "Wi-Fi" {
            // A standby snapshot can lead directly to projects, before the
            // next GET. Reuse the bounded first-poll wait for a post-grant
            // clock instead of publishing an intermediate disconnected frame.
            request.waitForWiFiClock = true
            wifiLock.lock()
            usbCatalogAt = -.infinity
            wifiCatalogStart = now
            wifiFrame = nil
            wifiLock.unlock()
        }
        lastDirectoryTransport=nil
        lastAntigravityRequest=now;pendingAntigravityRead=request
        return (request,true)
    }
    // Caller holds service lock. The current underlying LAN and registry
    // binding must still match the single confirmed pairing.
    private func reviewedBindingLocked(_ expected: MacTab5Pairing? = nil, connection:AnyObject? = nil) -> ReviewedAntigravityBinding? {
        let transport = pendingAntigravityRead?.binding.transport ?? "Wi-Fi"
        guard let link = antigravityRequestBindingLocked(expected, transport: transport) else { return nil }
        if let request = pendingAntigravityRead, request.binding != link { return nil }
        let status = antigravityStatus.access(owner:link.owner)
        guard !status.titlesOnly, status.state == .connected else { return nil }
        if let connection, antigravityStatus.connectedGeneration(owner:link.owner,connection:connection) != status.generation { return nil }
        return .init(pair:link.pair,owner:link.owner,statusGeneration:status.generation,lanGeneration:link.lanGeneration,
                     reviewedLinkGeneration:link.reviewedLinkGeneration,transport:transport)
    }

    func captureAntigravityPreviewRecipient(owner: AnyObject, request:AnyObject? = nil) -> AnyObject? {
        lock.lock(); defer { lock.unlock() }
        if let request, !antigravityRequestCurrentLocked(request) {return nil}
        return reviewedBindingLocked(connection:owner).map { ReviewedRecipient(connection:owner,binding:$0) }
    }

    @discardableResult func enableAntigravityPreview(owner: AnyObject, preview: MacAntigravityApprovedPreview, recipient: AnyObject) -> Bool {
        enableAntigravityHistory(owner:owner,snapshots:[preview],recipient:recipient)
    }

    @discardableResult func enableAntigravityHistory(owner: AnyObject, snapshots: [MacAntigravityApprovedPreview], recipient: AnyObject, projectTitle:String? = nil, request:AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard (projectTitle == nil) == (request == nil) else {return false}
        if let request, !antigravityRequestCurrentLocked(request) {return false}
        guard let recipient = recipient as? ReviewedRecipient, recipient.connection === owner,
              let current = reviewedBindingLocked(connection:owner), current == recipient.binding else { return false }
        let wall = reviewedWallClock()
        guard wall >= 0, wall <= Int64.max-1000 else { return false }
        // Reject a request from the same or an earlier second than local approval.
        let notBefore = (wall / 1000 + 1) * 1000
        guard reviewedAntigravity.begin(owner:owner,binding:current,connected:true,reviewed:snapshots,now:wifiClock(),
                                        notBeforeIssuedAt:notBefore,projectTitle:projectTitle) else { return false }
        guard reviewedBindingLocked(connection:owner) == current, request.map({antigravityRequestCurrentLocked($0)}) != false else { reviewedAntigravity.revoke(owner:owner);return false }
        (request as? AntigravityReadRequest)?.authorized=true
        return true
    }

    @discardableResult func updateAntigravityPreview(owner: AnyObject, connected: Bool, request:AnyObject? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        if let request, !antigravityRequestCurrentLocked(request) {reviewedAntigravity.revoke(owner:owner);return false}
        return reviewedAntigravity.observe(owner:owner,binding:reviewedBindingLocked(connection:owner),connected:connected,now:wifiClock())
    }

    func revokeAntigravityPreview(owner: AnyObject) { reviewedAntigravity.revoke(owner:owner) }

    // Browser and ACP callbacks live on the main queue; the encrypted RPC
    // can run concurrently. Publish only immutable rows under the same pair,
    // connection, registration and link generation as the originating tap.
    private func browserHoldsTitles(_ request: AntigravityReadRequest) -> Bool {
        antigravityStatus.holdsTitles(owner:antigravityRecipient(request.binding.pair), connection:request)
    }
    private func observeCatalog(_ request:AntigravityReadRequest,_ browser:MacAntigravityBrowser) {
        // The browser's own monitor still checks expiry. Do not refresh its
        // status or re-enter any selection code during the handoff.
        if browserHoldsTitles(request) { return }
        guard antigravityBrowser === browser,antigravityReadRequestCurrent(request),!browser.stopped else {
            browser.cancel();finishAntigravityReadRequest(request);return
        }
        if let rows=browser.catalog() {
            lock.lock();let ready=request.authorized;lock.unlock()
            if ready {
                guard updateAntigravityStatus(.connected,connection:request,request:request),
                      updateAntigravityPreview(owner:request,connected:true,request:request) else {
                    browser.cancel();finishAntigravityReadRequest(request);return
                }
            } else {
                let page = request.grouped ? rows : MacAntigravityBrowser.page(rows,index:request.page)
                guard enableAntigravityStatus(.connected,connection:request,request:request) else {
                    browser.cancel();finishAntigravityReadRequest(request);return
                }
                lock.lock()
                let now=wifiClock(),wall=reviewedWallClock()
                if antigravityRequestCurrentLocked(request),let binding=reviewedBindingLocked(connection:request),
                   reviewedAntigravity.beginCatalog(owner:request,binding:binding,rows:page,grouped:request.grouped,now:now,notBefore:wall) {
                    request.focusMenu = browser.appMenu(page)
                    request.catalogNotBefore = wall
                    request.authorized=true;request.lastRead=now
                }
                let success=request.authorized
                lock.unlock()
                guard success else{browser.cancel();finishAntigravityReadRequest(request);return}
                // A cached menu still needs a fresh post-grant clock. Do not
                // wait for the periodic sample and then another USB interval.
                if request.grouped {
                    DispatchQueue.main.async { [weak self] in
                        guard let self, self.antigravityReadRequestCurrent(request) else { return }
                        self.refreshGeminiStatus?()
                    }
                }
            }
        }
        DispatchQueue.main.asyncAfter(deadline:.now()+0.25){[weak self,weak browser] in
            if let self,let browser { self.observeCatalog(request,browser) }
        }
    }

    private func selectCatalogRow(pair:MacTab5Pairing,share:String,id:String,snapshot:String,issued:Int64)->UUID? {
        lock.lock();defer{lock.unlock()}
        guard antigravityCLI != nil,let request=pendingAntigravityRead,antigravityRequestCurrentLocked(request),
              let binding=reviewedBindingLocked(pair,connection:request),
              let (project,epoch)=reviewedAntigravity.select(owner:request,binding:binding,share:share,id:id,
                                                            snapshot:snapshot,now:wifiClock(),issued:issued) else{return nil}
        lastDirectoryTransport = nil
        request.titleLease = nil
        request.reply = nil
        request.lastRead=wifiClock()
        let allowed:()->Bool={ [weak self] in
            guard let self else{return false}
            return self.reviewedDeliveryCurrent(pair:pair,share:share,epoch:epoch)
        }
        DispatchQueue.main.async { [weak self] in
            guard let self,allowed(),let browser=self.antigravityBrowser else{return}
            let started=browser.select(project:project,id:id,permitted:allowed) { [weak self] preview in
                guard let self,allowed() else{return}
                self.lock.lock()
                defer { self.lock.unlock() }
                guard self.antigravityRequestCurrentLocked(request),
                      self.reviewedAntigravity.deliveryEpoch() == epoch else { return }
                guard let preview,self.reviewedAntigravity.complete(owner:request,binding:binding,selection:epoch,
                                                                     preview:preview,now:self.wifiClock()) else {
                    self.pendingAntigravityRead = nil
                    self.revokeAntigravityStatus()
                    return
                }
                request.reply = MacGeminiReply(desktop: self.geminiDesktop, target: browser.appSelection, submit: self.geminiSubmit)
            }
            if !started && allowed(){self.finishAntigravityReadRequest(request)}
        }
        return epoch
    }

    private func reviewedDeliveryCurrent(pair: MacTab5Pairing, share: String,epoch:UUID) -> Bool {
        lock.lock(); defer { lock.unlock() }
        if antigravityCLI != nil {
            guard let request=pendingAntigravityRead,antigravityRequestCurrentLocked(request) else{return false}
        }
        return reviewedAntigravity.isCurrent(binding:reviewedBindingLocked(pair),share:share,now:wifiClock(),delivery:epoch)
    }

    // These private reviewed RPCs have only scalar fields with literal ASCII
    // keys. Foundation's dictionary parser can collapse duplicate names; keep
    // the original authenticated bytes for a strict flat-object validation.
    private static func strictReviewedWire(_ clear:Data,expected:Set<String>)->Bool {
        let bytes=[UInt8](clear);var i=0,seen=Set<String>()
        func whitespace(){while i<bytes.count && [9,10,13,32].contains(bytes[i]) {i+=1}}
        func consume(_ byte:UInt8)->Bool {
            whitespace();guard i<bytes.count,bytes[i]==byte else{return false};i+=1;return true
        }
        guard consume(123) else{return false} // {
        while true {
            guard consume(34) else{return false}
            let start=i
            while i<bytes.count,bytes[i] != 34 {
                guard bytes[i]>=32,bytes[i]<127,bytes[i] != 92 else{return false}
                i+=1
            }
            guard i<bytes.count,let key=String(bytes:bytes[start..<i],encoding:.utf8),seen.insert(key).inserted else{return false}
            i+=1;guard consume(58) else{return false}
            whitespace();guard i<bytes.count else{return false}
            if bytes[i]==34 {
                i+=1;var closed=false
                while i<bytes.count {
                    if bytes[i]==34 {i+=1;closed=true;break}
                    if bytes[i]==92 {i+=1;guard i<bytes.count else{return false}}
                    i+=1
                }
                guard closed else{return false}
            } else {
                let start=i
                while i<bytes.count && ![9,10,13,32,44,125].contains(bytes[i]) {
                    guard ![34,58,91,92,93,123].contains(bytes[i]) else{return false}
                    i+=1
                }
                guard i>start else{return false}
            }
            whitespace();guard i<bytes.count else{return false}
            if bytes[i]==125 {i+=1;whitespace();return i==bytes.count && seen==expected}
            guard bytes[i]==44 else{return false};i+=1
        }
    }

    private static func reviewedTimeValid(_ issued:Int64, now:Int64) -> Bool {
        issued >= now-6000 && issued <= now+2000
    }

    // Called only after the existing RPC authenticated and replay-checked the
    // request. Only an explicit tap can start ACP metadata discovery.
    // No device-supplied provider arguments or editing commands are accepted.
    private func readReviewedAntigravity(_ root: [String:Any], pair: MacTab5Pairing, nonce: String,
                                         transport: String, reviewedDelivery: MacTab5ReviewedDelivery?) -> (Int,Data) {
        typealias Store = MacAntigravityReviewedShare<ReviewedAntigravityBinding>
        let epoch=reviewedAntigravity.deliveryEpoch()
        func reply(_ status: Int, _ body: [String:Any], grant: String? = nil) -> (Int,Data) {
            if let grant, !reviewedDeliveryCurrent(pair:pair,share:grant,epoch:epoch) { return (401,Data()) }
            guard let clear = try? MacTab5Protocol.json(["status":status,"body":body]),
                  clear.count <= Store.maximumResponseBytes,
                  let packet = try? MacTab5Protocol.encrypt(clear,key:pair.key,challenge:nonce) else { return (401,Data()) }
            if let grant {
                guard reviewedDeliveryCurrent(pair:pair,share:grant,epoch:epoch) else { return (401,Data()) }
                lock.lock()
                if let request=pendingAntigravityRead,reviewedAntigravity.deliveryEpoch()==epoch { request.lastRead=wifiClock() }
                lock.unlock()
                reviewedDelivery? { [weak self] in self?.reviewedDeliveryCurrent(pair:pair,share:grant,epoch:epoch) == true }
            }
            return (200,packet)
        }
        guard reviewedDelivery != nil, transport == "Wi-Fi" ||
              (antigravityCLI != nil && geminiDesktop != nil && ["USB","BLE"].contains(transport)) else {
            return reply(403,["error":"review_wifi_required"])
        }
        let op = root["op"] as? String
        let replying = root["kind"] as? String == "gemini-reply"
        let detailLease = op == "lease" && (root.keys.contains("id") || root.keys.contains("snapshot"))
        let startOp=antigravityCLI == nil ? "request":"catalog"
        let grouped = op == "projects" && antigravityCLI != nil && geminiDesktop != nil
        let replyFields: Set<String> = ["kind","v","op","session","issuedAt","share","id","snapshot"]
        let allowed: Set<String> = replying ? (op == "send" ? replyFields.union(["message"]) : op == "lease" ? replyFields : [])
            : op == "directory" || op == "row" ? ["kind","v","op","session","issuedAt","share","offset"]
            : grouped || ["list","project-list",startOp].contains(op ?? "") ? ["kind","v","op","session","issuedAt"]
            : op == "history" ? ["kind","v","op","session","issuedAt","share","id","snapshot","turn","page"]
            : (detailLease || op == "select") ? ["kind","v","op","session","issuedAt","share","id","snapshot"]
            : op == "lease" ? ["kind","v","op","session","issuedAt","share"] : []
        guard !allowed.isEmpty, Set(root.keys) == allowed,
              MacTab5Protocol.integer(root["v"]) == Int64(Store.protocolVersion) else {
            return reply(400,["error":"invalid_review_read"])
        }
        let now = reviewedWallClock()
        guard let issued = MacTab5Protocol.integer(root["issuedAt"]), Self.reviewedTimeValid(issued,now:now) else {
            return reply(409,["error":"review_request_expired"])
        }
        if op == startOp || grouped {
            // Do not grant a new directory on the retiring standby listener.
            if grouped, transport == "Wi-Fi", antigravityRecipient(pair) != nil,
               wifiLock.withLock({ endingStandby }) { return reply(503,["error":"review_unavailable"]) }
            guard let (request,isNew) = reserveAntigravityReadRequest(pair, transport: transport, grouped: grouped) else {return reply(403,["error":"review_unavailable"])}
            guard antigravityReadRequestCurrent(request) else{return reply(403,["error":"review_unavailable"])}
            let response=reply(202,["v":2,"pending":true])
            guard response.0==200 else { if isNew{finishAntigravityReadRequest(request)};return response }
            reviewedDelivery? { [weak self] in self?.antigravityReadRequestCurrent(request)==true }
            if isNew { DispatchQueue.main.async { [weak self] in
                guard let self,self.antigravityReadRequestCurrent(request) else{return}
                if let resolve=self.antigravityCLI {
                    self.antigravityBrowser?.cancel()
                    self.lock.lock()
                    let cached = self.indexRecipient == request.binding.recipient ? self.index.choices(at: self.wifiClock()) : nil
                    if cached != nil { request.titleRevision = self.index.revision(at: self.wifiClock()) }
                    self.lock.unlock()
                    let browser=MacAntigravityBrowser(executable:request.grouped ? nil : resolve(), desktop:self.geminiDesktop,
                        pageIndex:request.page, grouped:request.grouped, cached:cached){[weak self] in
                        self?.antigravityReadRequestCurrent(request)==true || self?.browserHoldsTitles(request)==true
                    }
                    self.antigravityBrowser=browser
                    browser.start()
                    self.observeCatalog(request,browser)
                } else {
                    self.onAntigravityReadRequest?(request)
                }
            }}
            return response
        }
        lock.lock()
        let binding = reviewedBindingLocked(pair)
        if binding == nil && (pendingAntigravityRead?.authorized ?? true) {
            reviewedAntigravity.revokeAll()
            if antigravityRecipient(pair) == nil { clearGeminiIndexLocked() }
        }
        let tick = wifiClock()
        lock.unlock()
        guard binding?.transport == transport else { return reply(403,["error":"review_unavailable"]) }
        if ["list","project-list","directory","row"].contains(op ?? "") {
            guard let catalog = reviewedAntigravity.readCatalog(binding:binding,now:tick,issuedAt:issued) else {
                return reply(403,["error":"review_unavailable"])
            }
            var sessions = catalog.sessions
            if op == "directory" || op == "row" {
                guard let menu = catalog.menu, root["share"] as? String == catalog.share,
                      let offset = MacTab5Protocol.integer(root["offset"]), offset >= 0, offset < menu.count else {
                    return reply(403,["error":"review_unavailable"])
                }
                let start = Int(offset)
                if op == "directory" {
                    var group = -1, previous = ""
                    var entries = [[String: Any]]()
                    for (i, row) in menu.prefix(start + 8).enumerated() {
                        if row.projectID != previous { group += 1; previous = row.projectID }
                        if i >= start { entries.append(["group":group, "project":row.projectTitle, "title":row.title]) }
                    }
                    while entries.count > 1 && ((try? JSONSerialization.data(withJSONObject:entries).count) ?? Int.max) > 3800 {
                        entries.removeLast()
                    }
                    let response = reply(200,["v":2,"share":catalog.share,"offset":start,"total":menu.count,"entries":entries],grant:catalog.share)
                    if response.0 == 200 {
                        lock.lock()
                        let owner = reviewedAntigravity.deliveryEpoch() == epoch ? pendingAntigravityRead : nil
                        if let owner, !catalog.sessions.contains(where: { $0.countsKnown }), start <= owner.titlePrefix {
                            owner.focusShare = catalog.share
                            lastDirectoryTransport = transport
                            owner.titlePrefix = max(owner.titlePrefix, start + entries.count)
                            owner.titleCount = menu.count
                        }
                        lock.unlock()
                        if start == 0, localDiagnostics != nil, let started = owner?.createdAt, (0..<120).contains(tick - started) {
                            // Bridge preparation time only. No IDs, labels or message data.
                            let ms = Int((tick - started) * 1000)
                            Self.catalogLog.notice("First title batch prepared in \(ms, privacy: .public) ms")
                        }
                    }
                    return response
                }
                sessions = [sessions[start]]
            } else if catalog.menu != nil {
                guard op == "project-list" else { return reply(400,["error":"invalid_review_read"]) }
                sessions = Array((sessions.first { $0.countsKnown }).map { [$0] } ?? Array(sessions.prefix(1)))
            }
            var body:[String:Any]=["v":2,"share":catalog.share,
                "sessions":sessions.map { entry -> [String:Any] in
                    if !entry.countsKnown {return ["id":entry.id,"snapshot":entry.snapshot,"title":entry.title]}
                    return ["id":entry.id,"snapshot":entry.snapshot,"title":entry.title,"messageCount":entry.messageCount,
                     "turnCount":entry.turnCount,"pageCount":entry.pageCount,"filtered":entry.filtered,"truncated":entry.truncated]
                }]
            if op != "list" {
                guard let project=catalog.project else{return reply(403,["error":"review_unavailable"])}
                body["project"]=["id":project.id,"title":project.title]
            }
            return reply(200,body,grant:catalog.share)
        }
        func alias(_ value: Any?) -> String? {
            guard let value = value as? String, value.utf8.count == 32,
                  value.utf8.allSatisfy({ (48...57).contains($0) || (97...102).contains($0) }) else { return nil }
            return value
        }
        guard let share = alias(root["share"]) else { return reply(400,["error":"invalid_review_read"]) }
        let id = alias(root["id"]), snapshot = alias(root["snapshot"])
        if replying {
            guard let id, let snapshot, op == "lease" || MacGeminiReply.valid(root["message"]) else {
                return reply(400, ["error":"invalid_reply"])
            }
            func authorized(_ owner: AntigravityReadRequest) -> Bool {
                antigravityRequestCurrentLocked(owner) && reviewedAntigravity.deliveryEpoch() == epoch &&
                reviewedAntigravity.canLease(binding: reviewedBindingLocked(pair, connection: owner),
                    share: share, id: id, snapshot: snapshot, now: wifiClock(), issuedAt: issued)
            }
            lock.lock()
            guard let owner = pendingAntigravityRead, authorized(owner), let channel = owner.reply else {
                lock.unlock()
                return reply(403, ["error":"review_unavailable"])
            }
            let available = geminiAvailable()
            let state = channel.reserve(available ? root["message"] as? String : nil) { [weak self, weak owner] in
                guard let self, let owner else { return false }
                self.lock.lock()
                defer { self.lock.unlock() }
                return authorized(owner)
            }
            lock.unlock()
            return reply(200, ["v":2,"share":share,"id":id,"snapshot":snapshot,"reply":state == "ready" && !available ? "offline" : state], grant:share)
        }
        if op == "select" {
            guard let id,let snapshot else{return reply(400,["error":"invalid_review_read"])}
            guard let selection=selectCatalogRow(pair:pair,share:share,id:id,snapshot:snapshot,issued:issued) else{return reply(403,["error":"review_unavailable"])}
            reviewedDelivery? { [weak self] in self?.reviewedDeliveryCurrent(pair:pair,share:share,epoch:selection)==true }
            return reply(202,["v":2,"pending":true])
        }
        if op == "lease" {
            if detailLease && (id == nil || snapshot == nil) { return reply(400,["error":"invalid_review_read"]) }
            // Only opaque tokens; this check cannot refresh local consent,
            // fetch content, or call the underlying session provider.
            guard reviewedAntigravity.canLease(binding:binding,share:share,id:id,snapshot:snapshot,
                                                now:tick,issuedAt:issued) else {
                return reply(403,["error":"review_unavailable"])
            }
            if let id,let snapshot {return reply(200,["v":2,"share":share,"id":id,"snapshot":snapshot],grant:share)}
            let response = reply(200,["v":2,"share":share],grant:share)
            if transport == "USB", response.0 == 200 {
                lock.lock(); defer { lock.unlock() }
                if let request = pendingAntigravityRead, reviewedAntigravity.deliveryEpoch() == epoch,
                   request.grouped, request.titleCount > 0, request.titlePrefix == request.titleCount,
                   lastDirectoryTransport == transport {
                    let first = request.titleLease == nil
                    request.titleLease = TitleLease(sampled:tick,epoch:epoch)
                    if first { requestWiFiPublication() }
                }
            }
            return response
        }
        guard let id,let snapshot,let turn=MacTab5Protocol.integer(root["turn"]),turn>=0,turn<Int64(Store.maximumMessages),
              let page = MacTab5Protocol.integer(root["page"]),page>=0,page<Int64(Store.maximumPages) else {
            return reply(400,["error":"invalid_review_read"])
        }
        guard let history = reviewedAntigravity.readHistory(binding:binding,share:share,id:id,snapshot:snapshot,turn:Int(turn),page:Int(page),
                                                           now:tick,issuedAt:issued) else {
            return reply(403,["error":"review_unavailable"])
        }
        return reply(200,["v":2,"share":history.share,"id":history.id,"snapshot":history.snapshot,
            "turn":history.turn,"turnCount":history.turnCount,"page":history.page,"pageCount":history.pageCount,"entries":history.entries.map { entry -> [String:Any] in
                ["role":entry.role,"text":entry.text,"message":entry.message,"part":entry.part,"parts":entry.parts]
            }],grant:history.share)
    }

    private func antigravityAccessCurrent(generation:UInt64, carries:Bool, sampledAt:TimeInterval, pair:MacTab5Pairing) -> Bool {
        let current = antigravityStatus.access(owner:antigravityRecipient(pair))
        return current.generation == generation && (!carries || (current.state != nil && Self.freshWiFiSample(sampledAt,now:wifiClock())))
    }
    // Recheck after composition/packing before each transport submission.
    func isCurrentStatusFrame(_ frame:StatusFrame, pair:MacTab5Pairing) -> Bool {
        lock.lock(); let allowed = pairing == pair && !stopped && !maintenance && benchmarkMode == 0; lock.unlock()
        guard allowed, deviceEnabled() else { return false }
        return antigravityAccessCurrent(generation:frame.sessionGeneration,carries:frame.carriesAntigravitySession,sampledAt:frame.sampledAt,pair:pair)
    }
    private func workspace(_ root: [String:Any]) -> MacTab5Codex? {
        switch root["client"] as? String ?? "codex" {
        case "codex": return codex.isEnabled ? codex:nil
        case "claude": return claude.tasks.isEnabled ? claude.tasks:nil
        default: return nil
        }
    }
    var isEnabled: Bool { deviceEnabled() }
    private var unlockSuspended:Bool { lock.lock(); defer { lock.unlock() }; return stopped || maintenance || benchmarkMode != 0 }
    var currentMusic: MusicSnapshot? { latestMusic()?.snapshot }
    var musicDiagnostics: String {
        lock.lock(); defer { lock.unlock() }
        guard let sample = latestMusic()?.snapshot, !sample.title.isEmpty else { return "音乐：无活动曲目" }
        let age = Date().timeIntervalSince(sample.updatedAt)
        return String(format: "音乐采样：%.2f 秒前 · 生成 %d 帧 · 进度不可用 %d 帧 · 最大样本年龄 %.2f 秒",
                      max(0, age), musicFrames, unavailableMusicFrames, maximumMusicAge)
    }
    func setMaintenance(_ value: Bool) -> Bool {
        lock.lock()
        if value && (benchmarkMode != 0 || activeOperations > 0 || displayCompletion != nil || firmwareControl.busy) { lock.unlock(); return false }
        if maintenance != value { maintenance = value; if value { antigravityStatus.revoke(); reviewedAntigravity.revokeAll() }; usbUpdateReport = nil; bleUpdateReport = nil; resetWiFiLocked() }
        lock.unlock()
        if value { voice.stop(); deviceDiagnostics.cancel(); screenPreview.stop(); unlock.cancel() }
        else { requestWiFiPublication() }
        return true
    }
    var usbActive: Bool { lock.lock(); defer { lock.unlock() }; return ProcessInfo.processInfo.systemUptime - lastUSB < 8 }
    var usbOwnsActiveState: Bool {
        lock.lock(); defer { lock.unlock() }
        return !usbAuthenticationRejected && MacTab5USBDisplayOwnership.owns(
            now: ProcessInfo.processInfo.systemUptime, acknowledgedAt: lastUSB, active: usbReportedActive)
    }
    var configurationBusy: Bool { lock.lock(); defer { lock.unlock() }; return benchmarkMode != 0 || displayCompletion != nil || activeOperations > 0 || firmwareControl.busy }
    var bootTransport: String? {
        lock.lock(); defer { lock.unlock() }
        let now = ProcessInfo.processInfo.systemUptime
        return now - lastWiFi < 8 ? "Wi-Fi" : now - lastBLE < 8 ? "BLE" : nil
    }
    func beginBenchmark(gallery:Bool) throws {
        lock.lock(); defer { lock.unlock() }
        guard !stopped, !maintenance, benchmarkMode == 0, displayCompletion == nil, activeOperations == 0, !firmwareControl.busy, !voice.busy else { throw MacTab5Error.busy }
        benchmarkMode = gallery ? 2:1
        pendingAntigravityRead=nil
        antigravityStatus.revoke(); reviewedAntigravity.revokeAll()
        wifiLock.lock(); wifiBenchmark = true; wifiLock.unlock()
    }
    func endBenchmark() {
        lock.lock(); benchmarkMode = 0
        wifiLock.lock(); wifiBenchmark = false; wifiLock.unlock()
        lock.unlock()
    }
    private var currentBenchmark: Int { lock.lock(); defer { lock.unlock() }; return benchmarkMode }
    func requestUpgrade() throws {
        lock.lock(); defer { lock.unlock() }
        guard benchmarkMode == 0 else { throw MacTab5Error.busy }
        guard !usbAuthenticationRejected else { throw MacTab5LocalError.invalid("USB 已连接，但此 Mac 未通过设备认证；请先通过 USB 验证配对，固件尚未传输。") }
        let now = ProcessInfo.processInfo.systemUptime
        guard deviceEnabled(), !stopped, !maintenance, activeOperations == 0, now - lastUSB < 8 || now - lastWiFi < 8 || now - lastBLE < 8, let pair = pairing, pair.confirmed, let version = firmware, let image = firmwareControl.selected,
              displayCompletion == nil else { throw MacTab5LocalError.invalid("请先连接 TAB5、选择固件并完成当前操作。") }
        let parts = version.replacingOccurrences(of: "-ui", with: "").split(separator: ".").compactMap { Int($0) }
        guard parts.count == 3, parts.lexicographicallyPrecedes([0, 2, 190]) == false else { throw MacTab5LocalError.invalid("此设备需先在 TAB5 上确认一次升级，之后才支持电脑端开始升级。") }
        guard version != image.version || Self.supportsReinstall(version) else { throw MacTab5LocalError.invalid("设备固件尚不支持同版本重装，请先升级到 0.2.286-ui 或更新版本。") }
        try firmwareControl.start(device: pair.deviceId, reinstall: version == image.version)
    }
    static func supportsReinstall(_ version:String) -> Bool {
        let parts = version.split(separator:".")
        guard parts.count == 3, parts[0] == "0", parts[1] == "2", parts[2].hasSuffix("-ui"),
              let patch = Int(parts[2].dropLast(3)) else { return false }
        return patch >= 286
    }
    struct ConnectionStatus {
        let device: String
        let firmware: String
        let reportedFirmware: String?
        let usb: String
        let wifi: String
        let bluetooth: String
        let discovery: String
        let confirmation: String
    }
    var connectionStatus: ConnectionStatus {
        lock.lock(); defer { lock.unlock() }
        let now = ProcessInfo.processInfo.systemUptime
        let device = pairing.map { "TAB5 · \($0.deviceId)" } ?? "尚未配对 TAB5"
        let usb = now - lastUSB < 8 ? "数据已确认" : usbNote
        let wifi = !lanReady ? "LAN 服务未就绪" : now - lastWiFi < 8 ? "收到已认证请求" : "等待设备连接"
        let confirmation = pairing?.confirmed == false ? "\nUSB 配对结果未确认，请重新配对。" : ""
        return ConnectionStatus(device: device, firmware: firmware ?? "未知", reportedFirmware: firmware, usb: usb, wifi: wifi,
                                bluetooth: bleNote, discovery: discoveryNote, confirmation: confirmation)
    }
    // Local UI projection only; no protocol or original diagnostic changes.
    var connectionPresentation:UiText.Value {
        lock.lock();defer{lock.unlock()}
        let now=ProcessInfo.processInfo.systemUptime
        let device:Any=pairing.map { "TAB5 · \($0.deviceId)" as Any } ?? UiText.text("tab5.connection.unpaired")
        let version:Any=firmware.map { $0 as Any } ?? UiText.text("tab5.connection.unknown")
        return UiText.text("tab5.connection.summary",device,version,
            UiText.text(now-lastUSB < 8 ? "tab5.connection.online":"tab5.connection.offline"),
            UiText.text(lanReady && now-lastWiFi < 8 ? "tab5.connection.online":"tab5.connection.offline"),
            UiText.text(now-lastBLE < 8 ? "tab5.connection.online":"tab5.connection.offline"))
    }
    var connectionSummary: String {
        let status = connectionStatus
        return "\(status.device)\nUSB：\(status.usb)\nWi-Fi：\(status.wifi)\n蓝牙：\(status.bluetooth)\n自动发现：\(status.discovery)\(status.confirmation)\n\(hostBindingSummary)"
    }
    var hostBindingSummary: String {
        lock.lock(); defer { lock.unlock() }
        if usbAuthenticationRejected { return "此 Mac 未通过设备配对认证，请通过 USB 验证配对。" }
        return ProcessInfo.processInfo.systemUptime - lastUSB < 8 ? "当前电脑：\(MacTab5HostBinding.name(ProcessInfo.processInfo.hostName))（USB 已确认）":"电脑归属：由设备选择；其他电脑无线待命。"
    }
    func rejectUSBHost() { lock.lock(); usbAuthenticationRejected = true; recordUSBChat(false); observeGeminiLinkLocked("USB",confirmed:false); usbUpdateReport = nil; lock.unlock() }
    var screenPreviewContext: MacTab5ScreenPreview.Context? {
        lock.lock(); defer { lock.unlock() }
        guard let pair = pairing, pair.confirmed else { return nil }
        let now = ProcessInfo.processInfo.systemUptime
        var transports = Set<String>()
        if lastUSB > 0, now >= lastUSB, now-lastUSB < 8, !usbAuthenticationRejected { transports.insert("USB") }
        if lastWiFi > 0, now >= lastWiFi, now-lastWiFi < 8 { transports.insert("Wi-Fi") }
        if lastBLE > 0, now >= lastBLE, now-lastBLE < 8 { transports.insert("BLE") }
        return .init(device:pair.deviceId,host:MacTab5HostBinding.id(pair),transports:transports,
                     available:deviceEnabled() && !stopped && !maintenance,
                     allowsCapture:MacTab5ScreenPreview.allowsCapture(firmware:firmware),
                     highDefinition:MacTab5ScreenPreview.supportsHD(firmware:firmware),
                     responsiveCapture:MacTab5ScreenPreview.supportsResponsiveCapture(firmware:firmware))
    }
    var deviceDiagnosticContext: MacTab5RuntimeDiagnostics.Context? {
        lock.lock(); defer { lock.unlock() }
        return diagnosticContextLocked()
    }
    private func diagnosticContextLocked() -> MacTab5RuntimeDiagnostics.Context? {
        guard let pair = pairing, pair.confirmed else { return nil }
        let now = ProcessInfo.processInfo.systemUptime
        var transports = Set<String>()
        if now - lastWiFi < 8 { transports.insert("Wi-Fi") }
        if now - lastBLE < 8 { transports.insert("BLE") }
        return .init(device:pair.deviceId,host:MacTab5HostBinding.id(pair),firmware:firmware ?? "",transports:transports,
                     available:deviceEnabled() && !stopped && !maintenance)
    }
    var deviceDiagnosticSummary: String { deviceDiagnostics.summary(context:deviceDiagnosticContext) }
    func refreshDeviceDiagnostics(completion: @escaping () -> Void = {}) {
        deviceDiagnostics.refresh(context:{ [weak self] in self?.deviceDiagnosticContext },completion:completion)
    }
    var lanConfiguration: (String, UInt16)? {
        lock.lock(); let ready = lanReady && !stopped; lock.unlock()
        guard ready, let address = host(), PrivateIPv4Address.isValid(address) else { return nil }
        // Enumeration must never hold the shared transport/state lock. Recheck
        // availability afterward so a stopped listener cannot publish an endpoint.
        lock.lock(); defer { lock.unlock() }
        guard lanReady, !stopped else { return nil }
        return (address, port)
    }
    func setLANReady(_ ready: Bool) {
        lock.lock()
        let available = ready && !stopped
        if lanReady != available {
            lanReady = available
            resetWiFiLocked(listenerOnly: true)
        }
        lock.unlock()
        if ready { requestWiFiPublication() }
    }
    func setDiscoveryState(_ note: String) { lock.lock(); discoveryNote = note; lock.unlock() }
    func bleState(_ note: String, confirmed: Bool = false, standbyFor peer: MacTab5Pairing? = nil) {
        lock.lock()
        // An authenticated peripheral is not an acknowledgement of BLE data.
        bleStandbyAt = !confirmed && peer != nil && peer == pairing ? ProcessInfo.processInfo.systemUptime : -.infinity
        bleNote = note; lastBLE = confirmed ? ProcessInfo.processInfo.systemUptime : -.infinity; if !confirmed { bleUpdateReport = nil; observeGeminiLinkLocked("BLE", confirmed:false) }; lock.unlock()
        if !confirmed { unlock.cancel(transport:"BLE") }
    }
    func observeBLEInfo(_ root: [String: Any], nonce: String, statusConfirmed: Bool = false) {
        lock.lock(); defer { lock.unlock() }
        guard let pair = pairing else { return }
        if let ids = root["assetIds"] as? String, let proof = root["assetProof"] as? String,
           MacTab5Protocol.verify(key: pair.key, message: "ASSETS|\(nonce)|\(ids)", proof: proof) { assets.acknowledge(ids) }
        if statusConfirmed { observeGeminiLinkLocked("BLE",confirmed:true); bleUpdateReport = .init(pair: pair, version: nil, tick: ProcessInfo.processInfo.systemUptime) }
        guard let version = root["firmware"] as? String, version.utf8.count <= 40,
              let proof = root["firmwareProof"] as? String,
              MacTab5Protocol.verify(key: pair.key, message: "FIRMWARE|\(nonce)|\(version)", proof: proof) else { return }
        firmware = version; firmwareDevice = pair.deviceId
        if statusConfirmed { bleUpdateReport = .init(pair: pair, version: version, tick: ProcessInfo.processInfo.systemUptime) }
        firmwareControl.observeVersion(version)
    }
    private var checkedPage: Result<Int, MacTab5ResidentCheck.Denial> = .failure(.stale_ack)
    private func residentLink() throws -> MacTab5ResidentCheck.Link {
        typealias Denial = MacTab5ResidentCheck.Denial
        lock.lock(); defer { lock.unlock() }
        guard deviceEnabled(), !stopped, let pair=pairing, pair.confirmed else { throw Denial.device_mismatch }
        guard !usbAuthenticationRejected else { throw Denial.host_unverified }
        guard let report=usbUpdateReport, (0.0..<6.0).contains(ProcessInfo.processInfo.systemUptime-report.tick)
        else { throw Denial.stale_ack }
        guard report.pair==pair else { throw Denial.device_mismatch }
        guard usbReportedActive=="USB" else { throw Denial.usb_inactive }
        let page = try checkedPage.get()
        guard !maintenance, benchmarkMode==0, displayCompletion==nil,
              activeOperations==0, !firmwareControl.busy, !voice.busy else { throw Denial.busy }
        return .init(pair:pair,generation:usbInterruptions,page:page)
    }
    func residentCheck(_ operation:String, device:String, authorized:() -> Bool) async throws -> MacTab5UIAutomation.Result {
        try await MacTab5ResidentCheck.run(operation,device:device,control:uiAutomation) {
            guard authorized() else { throw MacTab5ResidentCheck.Denial.local_identity }
            switch MacScreenLockObservation.shared.localInteraction {
            case .available: break
            case .locked: throw MacTab5ResidentCheck.Denial.local_lock
            case .unknown: throw MacTab5ResidentCheck.Denial.local_state_unknown
            }
            return try self.residentLink()
        }
    }
    func observeUSBInfo(_ root: [String: Any], requestStarted: TimeInterval? = nil, sequence: Int64? = nil) {
        lock.lock(); defer { lock.unlock() }
        guard root["deviceId"] as? String == pairing?.deviceId else { return }
        localDiagnostics?.device(root)
        checkedPage = .failure(.stale_ack)
        if let pair=pairing, pair.confirmed, requestStarted != nil, sequence != nil {
            checkedPage = MacTab5ResidentCheck.page(root, owner: MacTab5HostBinding.id(pair))
        }
        uiAutomation.observe(root["uiAutomation"], owner: pairing)
        usbReportedActive = (root["active"] as? String).flatMap { ["USB", "Wi-Fi", "BLE", "Offline"].contains($0) ? $0 : nil }
        if let ids = root["assetIds"] as? String { assets.acknowledge(ids) }
        if let version = root["firmware"] as? String, version.utf8.count <= 40 { firmware = version; firmwareDevice = pairing?.deviceId; firmwareControl.observeVersion(version) }
        if let pair = pairing, pair.confirmed, let requestStarted, let sequence {
            let version = (root["firmware"] as? String).flatMap { $0.utf8.count <= 40 ? $0 : nil }
            recordUSBChat(usbReportedActive == "USB" && !usbAuthenticationRejected &&
                MacTab5Protocol.integer(root["uiPage"]) == 8 && MacTab5Protocol.integer(root["saverActive"]) == 0 &&
                geminiDesktop != nil && antigravityCLI != nil && benchmarkMode == 0 && antigravityRecipient(pair) != nil)
            observeGeminiLinkLocked("USB",confirmed:true)
            // Older authenticated USB sessions may omit host-ownership fields.
            usbWeatherAllowed = (root["usbHostAuthenticated"] == nil || root["usbHostAuthenticated"] as? Bool == true)
                && (root["currentHostId"] == nil || root["currentHostId"] as? String == MacTab5HostBinding.id(pair))
            usbUpdateReport = .init(pair: pair, version: version, tick: ProcessInfo.processInfo.systemUptime)
            if indexScope == nil, let desktop = geminiDesktop, antigravityCLI != nil,
               usbReportedActive == "USB", !usbAuthenticationRejected {
                _ = geminiRevisionLocked(desktop)
            }
            firmwareControl.observeUSBRestart(root, device:pair.deviceId, host:MacTab5HostBinding.id(pair), sequence:sequence,
                                              started:requestStarted, finished:ProcessInfo.processInfo.systemUptime, activeOperations:activeOperations)
        }
        firmwareControl.observeDeviceOTA(root["otaDiag"])
        if let context = diagnosticContextLocked() { deviceDiagnostics.recordUSB(root,context:context) }
    }
    func publish(_ value: MacStatusSnapshot) {
        let tick = wifiClock()
        lock.lock(); snapshot = value; snapshotTick = tick; lock.unlock()
        requestWiFiPublication()
    }
    func usbState(_ note: String, confirmed: Bool = false) {
        lock.lock()
        if confirmed, !lastUSB.isFinite { usbConfirmedSessions += 1 }
        if confirmed, ProcessInfo.processInfo.systemUptime - lastUSB >= 8 { usbUpdateReport = nil }
        if !confirmed, lastUSB.isFinite { usbInterruptions += 1 }
        if !confirmed, note.hasPrefix("USB 未确认"), note != usbNote {
            localDiagnostics?.transport(note)
            usbRecentFailures.append((ProcessInfo.processInfo.systemUptime,note))
            usbRecentFailures = Array(usbRecentFailures.suffix(8))
        }
        usbNote = note
        lastUSB = confirmed ? ProcessInfo.processInfo.systemUptime : -.infinity
        if !confirmed { bleStandbyAt = -.infinity; observeGeminiLinkLocked("USB", confirmed:false); recordUSBChat(false); usbReportedActive = nil; usbUpdateReport = nil }
        if confirmed { usbAuthenticationRejected = false }
        lock.unlock()
        if !confirmed { unlock.cancel(transport:"USB") }
    }
    var usbDiagnosticSummary: String {
        lock.lock(); defer { lock.unlock() }
        let now = ProcessInfo.processInfo.systemUptime
        let history = usbRecentFailures.reversed().map { "\(Int(max(0,now-$0.0))) 秒前 · \($0.1)" }
        let waiting = usbOperationStarted.map { "处理中 \(Int(max(0,now-$0)*1000)) ms" } ?? "空闲"
        return (["Mac USB 会话：确认 \(usbConfirmedSessions)，中断 \(usbInterruptions)",
            "USB 请求等待：\(waiting)；保活 \(usbOperationHeartbeats) 次；上次 \(Int(usbOperationLast*1000)) ms；最大 \(Int(usbOperationMax*1000)) ms"] + history).joined(separator:"\n")
    }
    func usbOperationBegan() { lock.lock(); usbOperationStarted = ProcessInfo.processInfo.systemUptime; lock.unlock() }
    func usbOperationHeartbeat() { lock.lock(); usbOperationHeartbeats += 1; lock.unlock() }
    func usbOperationEnded() {
        lock.lock(); defer { lock.unlock() }
        if let started = usbOperationStarted {
            usbOperationLast = max(0,ProcessInfo.processInfo.systemUptime-started)
            usbOperationMax = max(usbOperationMax,usbOperationLast)
        }
        usbOperationStarted = nil
    }

    // Save a new key BEFORE sending it. An uncertain USB ACK can then be retried
    // explicitly with the same key, without silently invalidating the device.
    func preparePairing(device: String, path: String) throws -> MacTab5Pairing {
        lock.lock(); defer { lock.unlock() }
        guard deviceEnabled(), !stopped, !maintenance, benchmarkMode == 0 else { throw MacTab5Error.unavailable }
        if !pairingReadable {
            let recovered = try loadPairing(); try recovered?.validate()
            pairing = recovered; pairingReadable = true; antigravityStatus.revoke(); reviewedAntigravity.revokeAll(); resetWiFiLocked()
        }
        guard displayCompletion == nil, activeOperations == 0, !firmwareControl.busy else { throw MacTab5Error.busy }
        if let existing = pairing, existing.deviceId != device { throw MacTab5Error.identity }
        var key = pairing?.key ?? Data()
        if key.isEmpty {
            key = try MacTab5Random.key()
        }
        let record = MacTab5Pairing(deviceId: device, usbPath: path, key: key, confirmed: false)
        try record.validate(); antigravityStatus.revoke(); reviewedAntigravity.revokeAll(); try savePairing(record)
        pairing = record; bleStandbyAt = -.infinity; lastUSB = -.infinity; usbUpdateReport = nil; bleUpdateReport = nil; resetWiFiLocked()
        return record
    }
    func confirmPairing(_ record: MacTab5Pairing) throws {
        lock.lock(); defer { lock.unlock() }
        guard pairing == record else { throw MacTab5Error.identity }
        var confirmed = record; confirmed.confirmed = true
        try savePairing(confirmed); pairing = confirmed; antigravityStatus.revoke(); reviewedAntigravity.revokeAll(); resetWiFiLocked()
        usbNote = "配对完成，等待状态确认"
        requestWiFiPublication()
    }

    func frame(includeResources: Bool = true) throws -> Data {
        try statusFrame(includeResources:includeResources).data
    }
    func statusFrame(includeResources: Bool = true) throws -> StatusFrame {
        lock.lock(); defer { lock.unlock() }
        return try frameLocked(includeResources: includeResources)
    }
    func nextSequence(for pair: MacTab5Pairing) throws -> Int64 {
        lock.lock(); defer { lock.unlock() }
        guard deviceEnabled(), !stopped, !maintenance, pair.confirmed, pairing == pair else { throw MacTab5Error.identity }
        return try nextSequenceLocked()
    }
    private func nextSequenceLocked() throws -> Int64 {
        guard sequence < 9_007_199_254_740_991 else { throw MacTab5Error.invalidPacket }
        sequence += 1; return sequence
    }
    func resourceFrame(maximum: Int = 4) throws -> Data {
        lock.lock(); defer { lock.unlock() }
        guard benchmarkMode == 0 else { throw MacTab5Error.busy }
        guard deviceEnabled(), !stopped, !maintenance, let pair = pairing, pair.confirmed else { throw MacTab5Error.pairingRequired }
        let chunks = assets.batch(maximum)
        guard !chunks.isEmpty else { throw MacTab5Error.unavailable }
        _ = try nextSequenceLocked()
        return try MacTab5Protocol.json(["version": 1, "type": "tab5_resources", "deviceId": pair.deviceId,
                                         "session": session, "sequence": sequence, "resources": chunks])
    }
    private func frameLocked(includeResources: Bool = true, wifi: Bool = false) throws -> StatusFrame {
        guard deviceEnabled(), !stopped, !maintenance else { throw MacTab5Error.unavailable }
        guard let pair = pairing, pair.confirmed, let snapshot else { throw MacTab5Error.pairingRequired }
        _ = try nextSequenceLocked()
        let media = sourceEnabled("music") ? latestMusic() : nil
        let now = Date()
        if let media { assets.updateCover(media.cover, jpegSupported: MacTab5Asset.supportsJPEG(firmware)) }
        var additions = assets.projection(includeResource: includeResources && benchmarkMode == 0)
        let sampledAt = snapshotTick
        // TAB5 derives issuedAt from the sample clock. Do not advertise a new
        // project grant on an older sample that would fail its own time check.
        let clockReady: Bool
        if let request = pendingAntigravityRead, request.grouped {
            let frameTime = Int64(snapshot.capturedAt.timeIntervalSince1970 * 1000)
            clockReady = request.catalogNotBefore.map { frameTime >= $0 } ?? false
        } else { clockReady = true }
        if let desktop = geminiDesktop, antigravityCLI != nil, benchmarkMode == 0, antigravityRecipient(pair) != nil {
            additions["geminiProjectVersion"] = 1
            let revision = geminiRevisionLocked(desktop)
            additions["geminiCatalogRevision"] = revision
            if indexScope != nil, revision > 0, let tool = snapshot.gemini, tool.state == "working",
               tool.running == 1, let focus = tool.geminiFocus {
                let request = pendingAntigravityRead.flatMap {
                    $0.grouped && $0.authorized && $0.binding == indexScope && antigravityRequestCurrentLocked($0) ? $0 : nil
                }
                additions["geminiFocus"] = focus.projection(now: now, menu: request?.focusMenu ?? [], share: request?.focusShare)
            }
            // R22 treats a ready USB/BLE route with revision zero as a terminal
            // refusal. Wait for this authenticated scope's first metadata result.
            if indexScope != nil && index.hasCompletedScan { additions["geminiTransportVersion"] = 1 }
            if geminiSubmit != nil && geminiAvailable() { additions["geminiReplyVersion"] = 1 }
        } else { clearGeminiIndexLocked() }
        let antigravity = antigravityStatus.access(owner:antigravityRecipient(pair))
        let eligible = !antigravity.titlesOnly || (wifi && indexScope?.transport == "Wi-Fi" &&
            (additions["geminiCatalogRevision"] as? Int ?? 0) > 0)
        let sessionWire = eligible && clockReady && Self.freshWiFiSample(sampledAt,now:wifiClock()) ? antigravity.wire:nil
        additions["antigravitySession"] = sessionWire
        let input = hostInput()
        if let tick = inputActivity.sample(uptime: input.uptime, idle: input.idle) {
            additions["pcInput"] = ["session": session, "sequence": sequence, "lastInputTickMs": tick]
        }
        var calendar = MacTab5Calendar.snapshot(epoch: snapshot.epochUtc, offset: snapshot.utcOffsetSeconds)
        var calendarDetail = calendar["detail"] as? [String: Any] ?? [:]
        // An unreadable local profile is omitted, never replaced with an empty list.
        if let values = try? birthdays.projection() { calendarDetail["birthdays"] = values }
        calendar["detail"] = calendarDetail; additions["calendar"] = calendar
        additions["agenda"] = try? agenda.summary()
        additions["runtimeHealth"] = sourceEnabled("system") ? runtimeHealth.snapshot(metrics: snapshot.systemMetrics, now: now,
            logicalProcessors: ProcessInfo.processInfo.activeProcessorCount, codexEnabled: codex.isEnabled,
            desktopObserved: codex.canMutate, network: networkDiagnostics()) : nil
        additions["aiDialogueVersion"] = 1
        additions["rpcBinary"] = 1; additions["rpcBulk"] = 1
        additions["rpcOtaZlib"] = 1; additions["rpcOtaResume"] = 1
        additions["rpcOtaBleRadioLease"] = 1
        let offer = firmwareControl.projection(frameEpochMilliseconds:Int64(snapshot.capturedAt.timeIntervalSince1970*1000))
        additions["ota"] = offer.offer.map { $0 as Any } ?? NSNull()
        var health = offer.health
        let uptime = ProcessInfo.processInfo.systemUptime
        if !wifi && !usbAuthenticationRejected && (0..<6).contains(uptime - bleStandbyAt) &&
            MacTab5USBDisplayOwnership.owns(now: uptime, acknowledgedAt: lastUSB, active: usbReportedActive) {
            health["bleStandby"] = true
        }
        health["otaReceiptPreserveDraft"] = 1
        health["hostBindingVersion"] = 1; health["hostId"] = MacTab5HostBinding.id(pair)
        health["hostName"] = MacTab5HostBinding.name(ProcessInfo.processInfo.hostName)
        health["displayCommand"] = display.command.map { $0 as Any } ?? NSNull()
        health["galleryPacks"] = gallery.revisions(); health["gallerySyncVersion"] = 1; health["galleryStream"] = 1
        if computer.hasCapabilities { health["computerControlVersion"] = 1 }
        health["wifiUnlockVersion"] = unlock.configured(pair) ? 1:0
        if unlock.configured(pair,transport:"USB") { health["hostUnlockVersion"] = 1 }
        health["voiceEnabled"] = voice.isEnabled
        health["runtimeDiagnosticCommand"] = deviceDiagnostics.command
        health["uiAutomationCommand"] = uiAutomation.command(frameEpoch:Int64(snapshot.capturedAt.timeIntervalSince1970*1000), owner: pair)
        health["screenPreviewCommand"] = screenPreview.command(frameEpochMilliseconds:Int64(snapshot.capturedAt.timeIntervalSince1970*1000))
        additions["connectionHealth"] = health
        additions["codexTasks"] = sourceEnabled("activity") ? codex.snapshot() : nil
        additions["cloudActivity"] = codex.cloudSnapshot(enabled: sourceEnabled("activity"))
        let bound = sourceEnabled("activity") ? claude.backend.selection(over:claudeIdentity?.selection(now:now),now:now) : nil
        let observed = claudeSessions?.capture(enabled:sourceEnabled("activity"),now:now,sessionID:bound?.sessionID)
        var claudeReadSession = bound?.sessionID
        if let bound {
            var tool = bound.tool; tool.tokensToday = snapshot.claude.tokensToday
            if let turn = bound.ownedTurn {
                let task = claude.backend.alias(session:bound.sessionID) ?? ""
                let unread = claude.tasks.snapshot(device:pair.deviceId)?["repliesUnread"] as? [String:String] ?? [:]
                tool.completionActive = bound.outcome == "completed" && unread[task] == turn
            }
            tool.ageSeconds = max(0,Int64(now.timeIntervalSince(bound.activity)))
            additions["claude"] = try MacTab5Protocol.object(JSONEncoder().encode(tool))
            // A provider log may describe another Claude session. Its aggregate
            // activity must not override the exactly bound session's mood.
            additions["domesticActivity"] = NSNull()
            var value: [String:Any] = ["lastActivity":Int64(bound.activity.timeIntervalSince1970)]
            if let title = observed?.title { value["title"] = title }
            additions["claudeSession"] = value
        } else if let session = observed {
            var value: [String: Any] = ["lastActivity": Int64(session.lastActivity.timeIntervalSince1970)]
            // A log's latest timestamp does not identify the currently running
            // turn. Until an identity-bearing live event is available, avoid
            // attributing an active Claude task to a possibly different title.
            let domesticSafe = snapshot.domesticActivity.map { ["idle", "offline"].contains($0.state) && !$0.needsInput } ?? true
            if ["idle", "offline"].contains(snapshot.claude.state), !snapshot.claude.needsInput, domesticSafe { claudeReadSession = session.sessionID }
            if ["idle", "offline"].contains(snapshot.claude.state), !snapshot.claude.needsInput, domesticSafe,
               let title = session.title { value["title"] = title }
            additions["claudeSession"] = value
        }
        if var value = additions["claudeSession"] as? [String:Any] {
            if let claudeReadSession { value["taskId"] = claude.backend.alias(session:claudeReadSession) }
            value["repliesEnabled"] = claudeReplies.isEnabled
            value["readBinding"] = claudeReplies.advertise(sessionID:claudeReadSession,title:value["title"] as? String,now:now)
            additions["claudeSession"] = value
        } else { _ = claudeReplies.advertise(sessionID:nil,title:nil,now:now) }
        let requiredClaudeTask = (additions["claudeSession"] as? [String:Any])?["taskId"] as? String
        additions["claudeTasks"] = sourceEnabled("activity") ? claude.tasks.snapshot(requiredTask:requiredClaudeTask,device:pair.deviceId) : nil
        if codex.isEnabled { additions["imageBinary"] = 1 }
        for count in [64, 48, 32, 16, 8, 4, 1] {
            additions["codexTasks"] = sourceEnabled("activity") ? codex.snapshot(taskLimit: count) : nil
            additions["claudeTasks"] = sourceEnabled("activity") ? claude.tasks.snapshot(taskLimit: count,requiredTask:requiredClaudeTask,device:pair.deviceId) : nil
            do {
                let frame = try MacTab5Protocol.snapshot(snapshot, device: pair.deviceId, session: session, sequence: sequence, command: display.command, additions: additions, hasArtwork: assets.hasCover, music: media?.snapshot, now: now)
                if let track = media?.snapshot ?? snapshot.music, !track.title.isEmpty {
                    musicFrames += 1
                    if !track.timeline(at: now).available { unavailableMusicFrames += 1 }
                    maximumMusicAge = max(maximumMusicAge, now.timeIntervalSince(track.updatedAt))
                }
                return StatusFrame(data:frame,sampledAt:sampledAt,sessionGeneration:antigravity.generation,carriesAntigravitySession:sessionWire != nil)
            }
            catch MacTab5Error.invalidPacket { if count == 1 { throw MacTab5Error.invalidPacket } }
        }
        throw MacTab5Error.invalidPacket
    }

    func displaySettings(_ desired: MacTab5DisplaySettings?, completion: @escaping DisplayCompletion) {
        lock.lock()
        do {
            guard deviceEnabled(), !stopped, !maintenance, benchmarkMode == 0 else { throw MacTab5Error.unavailable }
            guard pairing?.confirmed == true else { throw MacTab5Error.pairingRequired }
            let now = ProcessInfo.processInfo.systemUptime
            guard now - lastUSB < 8 || now - lastWiFi < 8 || now - lastBLE < 8 else { throw MacTab5Error.unavailable }
            let id = try display.begin(desired, now: Int64(Date().timeIntervalSince1970 * 1000))
            displayCompletion = completion
            lock.unlock()
            DispatchQueue.global().asyncAfter(deadline: .now() + 25) { [weak self] in self?.expireDisplay(id) }
        } catch { lock.unlock(); completion(.failure(error)) }
    }
    private func expireDisplay(_ id: String) {
        lock.lock()
        let callback = display.cancel(id) ? displayCompletion : nil
        if callback != nil { displayCompletion = nil }
        lock.unlock(); callback?(.failure(MacTab5Error.unconfirmed))
    }
    func stop() {
        _ = claudeSessions?.capture(enabled: false, now: Date())
        lock.lock()
        let callback = displayCompletion; displayCompletion = nil; display.cancel()
        stopped = true
        antigravityStatus.revoke(); reviewedAntigravity.revokeAll()
        lastUSB = -.infinity; lastBLE = -.infinity; usbUpdateReport = nil; bleUpdateReport = nil; lanReady = false; resetWiFiLocked()
        lock.unlock(); callback?(.failure(MacTab5Error.unconfirmed)); deviceDiagnostics.cancel(); screenPreview.stop(); uiAutomation.cancel(); codex.stop(); claude.stop(); claudeReplies.invalidate(); voice.stop(); unlock.stop()
    }

    private func resetWiFiLocked(listenerOnly: Bool = false) {
        // A listener transition does not change an authenticated USB/BLE
        // epoch. Pairing, maintenance and stop still invalidate every link.
        func unaffected(_ binding: AntigravityRequestBinding?) -> Bool {
            guard listenerOnly, let binding, binding.transport == "USB" || binding.transport == "BLE" else { return false }
            return binding == antigravityRequestBindingLocked(binding.pair, transport: binding.transport)
        }
        if !listenerOnly { usbIndexClaim = nil }
        if !unaffected(indexScope) && !(listenerOnly && usbIndexClaim != nil && indexScope?.transport == "USB") {
            clearGeminiIndexLocked()
        }
        if !unaffected(pendingAntigravityRead?.binding) {
            if pendingAntigravityRead != nil {
                pendingAntigravityRead = nil
                antigravityStatus.revoke()
            }
            reviewedAntigravity.revokeAll()
        }
        wifiLock.lock(); defer { wifiLock.unlock() }
        if !listenerOnly { usbChatAck = -.infinity }
        wifiPair = pairing; wifiBlocked = !lanReady || stopped || maintenance
        invalidateWiFiPublicationLocked()
    }
    private func invalidateWiFiPublicationLocked() {
        lastStandby = -.infinity
        usbCatalogAt = -.infinity
        wifiCatalogStart = nil
        wifiGeneration &+= 1; wifiFrame = nil; wifiSeen = -.infinity; wifiUpdateReport = nil
        reviewedLinkGeneration &+= 1; reviewedLinkSeen = -.infinity
        wifiPendingAssets = nil; wifiPendingFirmware = nil; wifiAcknowledgedAssets = []; uiAutomation.resetWiFi()
        wifiRefreshRequested = false; wifiResourceRequested = false
    }
    private func requestWiFiPublication() {
        wifiLock.lock(); defer { wifiLock.unlock() }
        scheduleWiFiPublicationLocked()
    }
    private func scheduleWiFiPublicationLocked() {
        guard !wifiBlocked, wifiPair?.confirmed == true else { return }
        wifiRefreshRequested = true
        guard !wifiPublishing else { return }
        wifiPublishing = true
        wifiPublisher.async { [weak self] in self?.publishWiFiFrame() }
    }
    private func publishWiFiFrame() {
        lock.lock()
        wifiLock.lock()
        let generation = wifiGeneration, requested = wifiRefreshRequested, start = wifiCatalogStart
        let resource = wifiResourceRequested && !wifiBenchmark
        let ids = wifiPendingAssets, version = wifiPendingFirmware
        wifiRefreshRequested = false; wifiResourceRequested = false
        wifiPendingAssets = nil; wifiPendingFirmware = nil
        wifiLock.unlock()
        let sampledAt = snapshotTick
        let activityAccess = wifiActivityAccess(pairing)
        var frame: StatusFrame?
        if requested, deviceEnabled(), !stopped, !maintenance, let pair = pairing, pair.confirmed {
            if let ids { assets.acknowledge(ids) }
            if let version { firmware = version; firmwareDevice = pair.deviceId; firmwareControl.observeVersion(version) }
            if Self.freshWiFiSample(sampledAt, now: wifiClock()) {
                frame = try? frameLocked(includeResources: resource && voice.wifiAllowsResources, wifi:true)
            }
        }
        let awaitingClock = pendingAntigravityRead?.waitForWiFiClock == true && frame?.carriesAntigravitySession != true
        let catalogReady = indexScope != nil && index.hasCompletedScan && !awaitingClock
        let detached = frame?.carriesAntigravitySession == true && antigravityStatus.access(owner:activityAccess.owner).titlesOnly
        // R25 checks the active snapshot on the very tick USB goes away.
        // A fresh Wi-Fi poll alone is not permission to reuse a USB share.
        var standby: TitleLease?
        if let request = pendingAntigravityRead, request.binding.transport == "USB",
           request.titleRevision > 0, request.titleRevision == index.revision(at:wifiClock()),
           let frame, frame.carriesAntigravitySession,
           antigravityStatus.connectedGeneration(owner:activityAccess.owner,connection:request) == frame.sessionGeneration {
            standby = request.titleLease
        }
        lock.unlock()

        // Keep a resource-free variant so recording/benchmark traffic can
        // preempt a cached chunk without waiting for the publisher.
        var variants = frame.flatMap { try? Self.wifiVariants($0, activityAccess: activityAccess) }
        variants?.standby = standby
        variants?.detachedTitles = detached
        wifiLock.lock(); defer { wifiLock.unlock() }
        if generation == wifiGeneration, start == wifiCatalogStart,
           catalogReady || !warmingWiFiCatalogLocked(wifiClock()), let variants, let pair = wifiPair,
           antigravityAccessCurrent(generation:variants.sessionGeneration,carries:variants.carriesAntigravitySession,sampledAt:variants.sampledAt,pair:pair) {
            wifiFrame = variants
        }
        wifiPublishing = false
        if wifiRefreshRequested { scheduleWiFiPublicationLocked() }
    }
    private static func freshWiFiSample(_ tick: TimeInterval, now: TimeInterval) -> Bool {
        let age = now - tick
        return age >= 0 && age < 6
    }
    // Do not return activity or draft data composed before an opt-out.
    private func wifiActivityAccess(_ pair: MacTab5Pairing?) -> WiFiAccess {
        guard sourceEnabled("activity") else { return .init(sources: 0, owner: nil) }
        let sources = 1 | (codex.isEnabled ? 2 : 0) | (claude.tasks.isEnabled ? 4 : 0) | (claudeReplies.isEnabled ? 8 : 0)
        return .init(sources: sources, owner: antigravityRecipient(pair))
    }
    private static func wifiVariants(_ frame: StatusFrame, activityAccess: WiFiAccess) throws -> WiFiFrame {
        var root = try MacTab5Protocol.object(frame.data)
        guard var data = root["data"] as? [String: Any], let resource = data.removeValue(forKey: "resource") else {
            return WiFiFrame(plain: frame.data, resource: nil, sampledAt: frame.sampledAt, activityAccess: activityAccess,
                             sessionGeneration:frame.sessionGeneration,carriesAntigravitySession:frame.carriesAntigravitySession,resourceSlot: nil, resourceID: nil)
        }
        guard let chunk = resource as? [String: Any], let slot = chunk["slot"] as? Int, (0...2).contains(slot),
              let id = chunk["id"] as? String, MacTab5Protocol.isHex(id, count: 8) else { throw MacTab5Error.invalidPacket }
        root["data"] = data
        return WiFiFrame(plain: try MacTab5Protocol.json(root), resource: frame.data, sampledAt: frame.sampledAt,
                         activityAccess: activityAccess,sessionGeneration:frame.sessionGeneration,carriesAntigravitySession:frame.carriesAntigravitySession, resourceSlot: slot, resourceID: id)
    }
    func status(device: String, nonce: String, proof: String, headers: [String: String] = [:]) -> (Int, Data) {
        wifiLock.lock()
        let pair = wifiPair, generation = wifiGeneration
        let available = deviceEnabled() && !wifiBlocked
        if !available && !wifiBlocked { invalidateWiFiPublicationLocked() }
        wifiLock.unlock()
        guard available else { return (503, Data()) }
        guard let pair, pair.confirmed, pair.deviceId == device, MacTab5Protocol.isHex(nonce, count: 32),
              MacTab5Protocol.verify(key: pair.key, message: "GET|\(device)|\(nonce)", proof: proof) else { return (401, Data()) }
        let ids: String? = headers["x-aibot-assets"].flatMap { ids in
            MacTab5Assets.validIDs(ids) && headers["x-aibot-assets-proof"].map {
                MacTab5Protocol.verify(key: pair.key, message: "ASSETS|\(nonce)|\(ids)", proof: $0)
            } == true ? ids : nil
        }
        let version: String? = headers["x-tab5-firmware"].flatMap { version in
            version.utf8.count <= 40 && headers["x-tab5-firmware-proof"].map {
                MacTab5Protocol.verify(key: pair.key, message: "FIRMWARE|\(nonce)|\(version)", proof: $0)
            } == true ? version : nil
        }
        let automation = headers["x-tab5-ui-automation"].flatMap { report -> String? in
            guard report.utf8.count <= 96, let signature = headers["x-tab5-ui-automation-proof"],
                  MacTab5Protocol.verify(key: pair.key, message: "UI-AUTOMATION|\(nonce)|\(report)", proof: signature)
            else { return nil }
            return report
        }
        let resourcesAllowed = voice.wifiAllowsResources
        wifiLock.lock()
        guard generation == wifiGeneration, deviceEnabled() else { wifiLock.unlock(); return (503, Data()) }
        // Keep the duplicate-poll guard during loading/selection. Only a
        // complete, leased, unselected USB menu may prime the Wi-Fi snapshot.
        let now = wifiClock()
        let standby = (0..<8).contains(now - usbChatAck)
        // R22 treats a zero revision on the first Wi-Fi frame as denial.
        // Discard pre-switch frames and let the publisher scan under the new
        // link. Never hold up unrelated traffic indefinitely on a slow disk.
        let firstPoll = wifiCatalogStart == nil && !(0..<8).contains(now - reviewedLinkSeen)
        // If the previous USB lease expired between polls, let this GET wait
        // for an ordinary, ungranted publication instead of returning stale state.
        let expired = wifiFrame?.detachedTitles == true && !antigravityStatus.access(owner:antigravityRecipient(pair)).titlesOnly
        if !standby, (firstPoll || expired || (0..<30).contains(now - usbCatalogAt)),
           antigravityCLI != nil, geminiDesktop != nil, antigravityRecipient(pair) != nil {
            usbCatalogAt = -.infinity
            wifiCatalogStart = now
            wifiFrame = nil
        }
        if let ids { wifiPendingAssets = ids; wifiAcknowledgedAssets = ids.components(separatedBy: ",") }
        if let version { wifiPendingFirmware = version }
        let resources = !standby && resourcesAllowed && !wifiBenchmark
        wifiResourceRequested = wifiResourceRequested || resources
        let publication = wifiFrame, start = wifiCatalogStart
        let includeResource = resources && publication?.resourceAcknowledged(wifiAcknowledgedAssets) != true
        scheduleWiFiPublicationLocked()
        wifiLock.unlock()
        func validStandby() -> Bool {
            guard let lease = publication?.standby else { return false }
            return Self.freshWiFiSample(lease.sampled, now:wifiClock()) &&
                reviewedAntigravity.deliveryEpoch() == lease.epoch
        }
        // Confirm only this authenticated poll. No status, catalog grant, or
        // transport timestamp crosses the USB chat duplicate-poll barrier.
        if standby && !validStandby() {
            guard headers["x-tab5-wifi-standby"] == "1", wifiLock.withLock({
                generation == wifiGeneration && !wifiBlocked && !endingStandby &&
                deviceEnabled() && (0..<8).contains(wifiClock() - usbChatAck)
            }) else { return (503, Data()) }
            let receipt = MacTab5Protocol.proof(key: pair.key, message: "WIFI-STANDBY|\(device)|\(nonce)")
            return (503, Data(receipt.utf8))
        }
        guard let publication, publication.activityAccess == wifiActivityAccess(pair),
              antigravityAccessCurrent(generation:publication.sessionGeneration,carries:publication.carriesAntigravitySession,sampledAt:publication.sampledAt,pair:pair),
              Self.freshWiFiSample(publication.sampledAt, now: wifiClock()) else { return (503, Data()) }
        do {
            var full = includeResource ? publication.resource ?? publication.plain : publication.plain
            // A standby frame can become active without another GET. R25
            // adds its receive age to this clock when dating project-list.
            // Do not redate the sample, lease, or the grant's lower bound.
            if standby || publication.detachedTitles {
                var root = try MacTab5Protocol.object(full)
                guard var data = root["data"] as? [String:Any] else { return (503, Data()) }
                data["epochMilliseconds"] = reviewedWallClock()
                root["data"] = data
                full = try MacTab5Protocol.json(root)
            }
            let wire = try MacTab5WiFiStatus.wire(full,headers:headers,pair:pair,nonce:nonce)
            let packet = try MacTab5Protocol.encrypt(wire, key: pair.key, challenge: nonce)
            wifiLock.lock(); defer { wifiLock.unlock() }
            guard generation == wifiGeneration, start == wifiCatalogStart,
                  standby == (0..<8).contains(wifiClock() - usbChatAck), !standby || (!endingStandby && validStandby()),
                  deviceEnabled(), publication.activityAccess == wifiActivityAccess(pair),
                  antigravityAccessCurrent(generation:publication.sessionGeneration,carries:publication.carriesAntigravitySession,sampledAt:publication.sampledAt,pair:pair),
                  Self.freshWiFiSample(publication.sampledAt, now: wifiClock()),
                  !includeResource || publication.resource == nil || (!wifiBenchmark && !publication.resourceAcknowledged(wifiAcknowledgedAssets))
            else { return (503, Data()) }
            wifiCatalogStart = nil
            if standby { lastStandby = wifiClock() }
            wifiSeen = ProcessInfo.processInfo.systemUptime
            let reviewedNow=wifiClock(),reviewedAge=reviewedNow-reviewedLinkSeen
            if !reviewedAge.isFinite || reviewedAge<0 || reviewedAge>=8 {reviewedLinkGeneration &+= 1}
            reviewedLinkSeen=reviewedNow
            wifiUpdateReport = .init(pair: pair, version: version, tick: wifiSeen)
            if let automation { uiAutomation.observeWiFi(automation, owner: pair, tick: wifiSeen) }
            return (200, packet)
        } catch { return (503, Data()) }
    }

    func rpc(device: String, nonce: String, proof: String, packet: Data, transport: String = "USB", queued: TimeInterval? = nil,
             reviewedDelivery: MacTab5ReviewedDelivery? = nil) -> (Int, Data) {
        lock.lock()
        guard deviceEnabled(), !stopped, !maintenance else { lock.unlock(); return (503, Data()) }
        guard let pair = pairing, pair.confirmed, pair.deviceId == device,
              MacTab5Protocol.isHex(nonce, count: 32), (28...MacTab5Protocol.maximumRPC).contains(packet.count),
              MacTab5Protocol.verify(key: pair.key, message: "POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))", proof: proof) else {
            if transport == "USB" { usbAuthenticationRejected = true; recordUSBChat(false); observeGeminiLinkLocked("USB",confirmed:false) }
            lock.unlock(); return (401, Data())
        }
        let root: [String: Any]
        let raw: Data
        let authenticatedClear:Data
        do {
            authenticatedClear=try MacTab5Protocol.decrypt(packet,key:pair.key,challenge:nonce)
            (root,raw)=try MacTab5Binary.open(authenticatedClear)
        }
        catch { if transport == "USB" { usbAuthenticationRejected = true; recordUSBChat(false); observeGeminiLinkLocked("USB",confirmed:false) }; lock.unlock(); return (401, Data()) }
        if transport == "USB" { usbAuthenticationRejected = false }
        let now = Int64(Date().timeIntervalSince1970 * 1000), monotonic = ProcessInfo.processInfo.systemUptime
        var status = 400, body: [String: Any] = ["error": "invalid_session_or_time"]
        var delivery: Result<MacTab5DisplaySettings, Error>?
        var callback: DisplayCompletion?
        var dispatchOperation = false
        if root["session"] as? String == session, let issued = MacTab5Protocol.integer(root["issuedAt"]),
           issued >= now - 90_000, issued <= now + 10_000 {
            nonces = nonces.filter { monotonic - $0.value < 100 }
            if nonces[nonce] != nil || nonces.count >= 8192 { status = 409; body = ["error": "already_submitted"] }
            else {
                nonces[nonce] = monotonic
                if root["kind"] as? String == "display-settings", raw.isEmpty {
                    do {
                        (status, delivery) = try display.receive(root, monotonic: monotonic)
                        body = status == 200 ? ["accepted": true] : ["error": "request_expired"]
                        if delivery != nil { callback = displayCompletion; displayCompletion = nil }
                    } catch { status = 400; body = ["error": "invalid_settings"] }
                } else { dispatchOperation = true; activeOperations += 1 }
            }
        } else if transport == "Wi-Fi", reviewedDelivery != nil, raw.isEmpty, lanReady,
                  (0..<6).contains(wifiClock() - startedAt), benchmarkMode == 0,
                  !lastAntigravityRequest.isFinite, pendingAntigravityRead == nil,
                  antigravityCLI != nil, geminiDesktop != nil, antigravityRecipient(pair) != nil,
                  root["kind"] as? String == "antigravity-read", root["op"] as? String == "projects",
                  MacTab5Protocol.integer(root["v"]) == 2,
                  let prior = root["session"] as? String, prior != session, MacTab5Protocol.isHex(prior,count:32),
                  let issued = MacTab5Protocol.integer(root["issuedAt"]),
                  Self.reviewedTimeValid(issued,now:reviewedWallClock()),
                  Self.strictReviewedWire(authenticatedClear,expected:["kind","v","op","session","issuedAt"]) {
            // A live R25 standby may race the first status of a new process.
            // Reject the old session without dispatching it. Only an initial
            // titles request may signal a transient route to the device.
            if nonces[nonce] != nil || nonces.count >= 8192 {
                status = 409; body = ["error":"already_submitted"]
            } else {
                nonces[nonce] = monotonic
                status = 503; body = ["error":"review_unavailable"]
            }
        }
        lock.unlock()
        if dispatchOperation && ["antigravity-read", "gemini-reply"].contains(root["kind"] as? String ?? "") {
            defer { lock.lock(); activeOperations -= 1; lock.unlock() }
            guard raw.isEmpty,Self.strictReviewedWire(authenticatedClear,expected:Set(root.keys)) else { return (400,Data()) }
            return readReviewedAntigravity(root,pair:pair,nonce:nonce,transport:transport,reviewedDelivery:reviewedDelivery)
        }
        var result = MacTab5RPCResult(status, body)
        let diagnostic = dispatchOperation ? interactionDiagnostics.begin(kind: root["kind"] as? String,
            operation: root["op"] as? String, transport: transport, queued: queued) : nil
        let binary = root["binaryReply"] as? Bool == true, bulk = binary && root["bulkReply"] as? Bool == true
        let galleryRequest = root["kind"] as? String == "gallery", operation = root["op"] as? String
        let stream = galleryRequest && transport == "Wi-Fi" && bulk && (operation == "read" || operation == "guideBatchRead") && root["streamReply"] as? Bool == true
        if dispatchOperation {
            if currentBenchmark != 0, ["image-chunk","screen-preview","ota","ota_probe","ota-control","voice"].contains(root["kind"] as? String ?? "") { result = .error(409,"benchmark_busy") }
            else if root["kind"] as? String == "benchmark" { result = MacTab5Benchmark.handle(root,raw:raw,binary:root["binaryReply"] as? Bool == true,bulk:root["bulkReply"] as? Bool == true) }
            else if root["kind"] as? String == "image-chunk", let workspace = workspace(root), let task = MacTab5Codex.id(root["taskId"]), workspace.contains(task) {
                let bytes = raw.isEmpty ? Data(base64Encoded: root["data"] as? String ?? "") ?? Data() : raw
                result = workspace.photos.upload(root, bytes: bytes, device: device)
            }
            else if root["kind"] as? String == "screen-preview" {
                let bytes = raw.isEmpty ? Data(base64Encoded:root["data"] as? String ?? "") ?? Data():raw
                result = screenPreview.receive(root,bytes:bytes,context:screenPreviewContext,device:device,transport:transport)
            }
            else if !raw.isEmpty && !(galleryRequest && (operation == "guideSummary" || operation == "workSummary")) { result = .error(400, "unexpected_binary_data") }
            else if root["kind"] as? String == "runtime-diagnostics" {
                result = deviceDiagnostics.receive(root,context:deviceDiagnosticContext,device:device,transport:transport)
            }
            else if root["kind"] as? String == "gallery", currentBenchmark == 1 { result = .error(409,"benchmark_busy") }
            else if galleryRequest { result = gallery.handle(root, binary: binary, bulk: bulk, stream: stream, upload: raw) }
            else if root["kind"] as? String == "computer-control" { result = computer.handle(root) }
            else if ["wifi-unlock","host-unlock"].contains(root["kind"] as? String ?? "") {
                result = unlock.handle(root,pair:pair,transport:transport,session:session,allowed:{ [weak self] in
                    guard let self,self.isEnabled,self.currentPairing == pair else { return false }
                    return !self.unlockSuspended
                })
            }
            else if root["kind"] as? String == "agenda" { result = agenda.handle(root) }
            else if root["kind"] as? String == "codex", voice.needsTransportPriority,
                    ["read","read-ack"].contains(root["op"] as? String ?? "") {
                // A background read must release the serial mailbox promptly;
                // the device retries its idempotent read receipt after voice.
                result = .error(503,"voice_busy")
            }
            else if root["kind"] as? String == "claude" { result = claudeReplies.handle(root) }
            else if root["kind"] as? String == "codex", let workspace = workspace(root) { result = workspace.handleDevice(root, device: device) }
            else if root["kind"] as? String == "voice" {
                result = voice.handle(root, device: device, waitForFinal: transport == "BLE" || transport == "USB")
                if transport == "BLE", result.status == 200, let operation = MacTab5BLEDiagnostics.VoiceOperation(rawValue: root["op"] as? String ?? "") {
                    bleDiagnostics.voice(operation, terminal: result.status == 200 && ["review", "cancelled", "error"].contains(result.body["state"] as? String ?? ""))
                }
                voice.observeReply(op: root["op"] as? String, transport: transport, status: result.status, response: result.body, nonce: nonce)
                localDiagnostics?.voice(voice.timingSnapshot)
            }
            else if root["kind"] as? String == "desktop" { result = desktop.handle(root, device: device) }
            else { result = firmwareControl.handle(root, device: device, transport: transport, binary: root["binaryReply"] as? Bool == true, bulk: root["bulkReply"] as? Bool == true) }
            lock.lock(); activeOperations -= 1; lock.unlock()
        }
        computer.observe(root, result: result, transport: transport, started: monotonic, queued: queued)
        if stream, result.status == 200, !result.bytes.isEmpty {
            let reply = try? MacTab5GalleryStream.encode(result, key: pair.key, nonce: nonce)
            interactionDiagnostics.finish(diagnostic, status: result.status, body: result.body)
            return reply.map { (200, $0) } ?? (500, Data())
        }
        var clear = try? MacTab5Binary.encode(result, binary: binary, bulk: bulk)
        if (clear?.count ?? Int.max) > MacTab5Binary.maximumMailbox - 28 { clear = try? MacTab5Binary.encode(.error(413, "response_too_large"), binary: false, bulk: false) }
        let reply = clear.flatMap { try? MacTab5Protocol.encrypt($0, key: pair.key, challenge: nonce, maximum: MacTab5Binary.maximumMailbox) }
        interactionDiagnostics.finish(diagnostic, status: result.status, body:result.body)
        if let delivery { callback?(delivery) }
        return reply.map { (200, $0) } ?? (500, Data())
    }

    var pipelinedOTA: Bool {
        lock.lock(); defer { lock.unlock() }
        return firmwareDevice == pairing?.deviceId && MacTab5OTAEncoding.supportsRanges(firmware,minimumPatch:288)
    }
    func ota(device: String, nonce: String, proof: String, sha: String, compressed:Bool = false, transfer:UUID = UUID()) -> (Int, Data) {
        lock.lock(); defer { lock.unlock() }
        guard deviceEnabled(), !stopped, !maintenance else { return (503, Data()) }
        guard let pair = pairing, pair.confirmed, pair.deviceId == device, MacTab5Protocol.isHex(sha, count: 64), MacTab5Protocol.isHex(nonce, count: 32),
              MacTab5Protocol.verify(key: pair.key, message: "GET|/tab5/v1/ota/\(sha)|\(device)|\(nonce)", proof: proof) else { return (401, Data()) }
        // .257+ already switches an initial 503 to authenticated range RPCs.
        // Avoid the Mac long-stream retransmission stall from the first block;
        // unknown/older peers retain the original streaming response.
        if compressed, firmwareDevice == device, MacTab5OTAEncoding.supportsRanges(firmware),
           !MacTab5OTAEncoding.supportsRanges(firmware,minimumPatch:288) {
            return (firmwareControl.beginRanges(sha:sha) ? 503:404, Data())
        }
        guard let bytes = firmwareControl.bytes(sha:sha,compressed:compressed,transfer:transfer) else { return (404, Data()) }
        return (200, bytes)
    }

    func codexHTTP(device: String, nonce: String, proof: String, packet: Data, operation: String, queued: TimeInterval? = nil) -> (Int, Data) {
        guard ["read", "turn"].contains(operation), let pair = currentPairing, pair.confirmed, pair.deviceId == device,
              packet.count <= 8028, MacTab5Protocol.isHex(nonce, count: 32),
              MacTab5Protocol.verify(key: pair.key, message: "POST|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))", proof: proof),
              var root = try? MacTab5Protocol.object(MacTab5Protocol.decrypt(packet, key: pair.key, challenge: nonce)) else { return (401, Data()) }
        let op = root["op"] as? String ?? ""
        guard operation == "read" ? ["read", "draft-load", "receipt"].contains(op) : ["send", "steer", "interrupt", "draft-save", "receipt-confirm"].contains(op) else { return (400, Data()) }
        root["kind"] = "codex"
        do {
            let sealed = try MacTab5Protocol.encrypt(MacTab5Protocol.json(root), key: pair.key, challenge: nonce)
            let rpcProof = MacTab5Protocol.proof(key: pair.key, message: "POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(sealed))")
            let result = rpc(device: device, nonce: nonce, proof: rpcProof, packet: sealed, transport: "Wi-Fi", queued: queued)
            guard result.0 == 200 else { return result }
            let decoded = try MacTab5Protocol.object(MacTab5Protocol.decrypt(result.1, key: pair.key, challenge: nonce))
            guard let status = decoded["status"] as? Int, let body = decoded["body"] as? [String: Any] else { return (500, Data()) }
            if op == "read", status == 200 {
                let reply = try MacTab5Protocol.encrypt(MacTab5Protocol.json(body), key: pair.key, challenge: nonce)
                return (200, try MacTab5Protocol.json(["encrypted": reply.base64EncodedString()]))
            }
            return (status, try MacTab5Protocol.json(body))
        } catch { return (500, Data()) }
    }

    func imageHTTP(device: String, nonce: String, proof: String, packet: Data) -> (Int, Data) {
        guard let pair = currentPairing, pair.confirmed, pair.deviceId == device, packet.count <= 3 * 1024 * 1024,
              MacTab5Protocol.isHex(nonce, count: 32), MacTab5Protocol.verify(key: pair.key, message: "POST|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))", proof: proof),
              let clear = try? MacTab5Protocol.decrypt(packet, key: pair.key, challenge: nonce, maximum: 3 * 1024 * 1024) else { return (401, Data()) }
        do {
            let root: [String: Any], bytes: Data
            if clear.starts(with: Data("T5I1".utf8)) {
                guard clear.count >= 10 else { return (400, Data()) }; let count = Int(MacTab5Mailbox.u32(clear, 4))
                guard (2...4096).contains(count), clear.count > 8 + count else { return (400, Data()) }
                root = try MacTab5Protocol.object(Data(clear[8..<8 + count])); bytes = Data(clear.dropFirst(8 + count))
            } else { root = try MacTab5Protocol.object(clear); bytes = Data(base64Encoded: root["image"] as? String ?? "") ?? Data() }
            guard root["op"] as? String == "image-upload", let workspace = workspace(root), let task = MacTab5Codex.id(root["taskId"]), workspace.contains(task) else { return (400, Data()) }
            let now = Int64(Date().timeIntervalSince1970 * 1000), tick = ProcessInfo.processInfo.systemUptime
            lock.lock()
            guard deviceEnabled(), !stopped, !maintenance, currentIdentityMatches(pair), root["session"] as? String == session, let issued = MacTab5Protocol.integer(root["issuedAt"]), issued >= now - 90000, issued <= now + 10000 else { lock.unlock(); return (400, Data()) }
            nonces = nonces.filter { tick - $0.value < 100 }
            guard nonces[nonce] == nil, nonces.count < 8192 else { lock.unlock(); return (409, Data()) }
            nonces[nonce] = tick; activeOperations += 1; lock.unlock()
            let result = workspace.photos.upload(root, bytes: bytes, device: device)
            lock.lock(); activeOperations -= 1; lock.unlock()
            return (result.status, try MacTab5Protocol.json(result.body))
        } catch { return (400, Data()) }
    }
    private func currentIdentityMatches(_ pair: MacTab5Pairing) -> Bool { pairing == pair }

    func voicePacket(device: String, nonce: String, proof: String, packet: Data, transport: String, queued: TimeInterval? = nil) -> (Int, Data) {
        let result = voiceResponse(device: device, nonce: nonce, proof: proof, packet: packet, transport: transport, queued: queued)
        if result.0 != 200 { voice.observeReply(op: nil, transport: transport, status: result.0) }
        return result
    }
    private func voiceResponse(device: String, nonce: String, proof: String, packet: Data, transport: String, queued: TimeInterval?) -> (Int, Data) {
        guard let pair = currentPairing, pair.confirmed, pair.deviceId == device, packet.count <= 16028,
              MacTab5Protocol.isHex(nonce, count: 32), MacTab5Protocol.verify(key: pair.key, message: "POST|/tab5/v1/voice|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))", proof: proof),
              var root = try? MacTab5Protocol.object(MacTab5Protocol.decrypt(packet, key: pair.key, challenge: nonce)) else { return (401, Data()) }
        root["kind"] = "voice"
        do {
            let sealed = try MacTab5Protocol.encrypt(MacTab5Protocol.json(root), key: pair.key, challenge: nonce)
            let rpcProof = MacTab5Protocol.proof(key: pair.key, message: "POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(sealed))")
            let result = rpc(device: device, nonce: nonce, proof: rpcProof, packet: sealed, transport: transport, queued: queued)
            guard result.0 == 200 else { return result }
            let decoded = try MacTab5Protocol.object(MacTab5Protocol.decrypt(result.1, key: pair.key, challenge: nonce))
            guard let status = decoded["status"] as? Int, let body = decoded["body"] as? [String: Any] else { return (500, Data()) }
            return (status, try MacTab5Protocol.encrypt(MacTab5Protocol.json(body), key: pair.key, challenge: nonce))
        } catch { return (500, Data()) }
    }

    func discovery(_ packet: Data, address: String) -> Data? {
        guard packet.count <= 160, PrivateIPv4Address.isValid(address), let text = String(data: packet, encoding: .ascii) else { return nil }
        let parts = text.components(separatedBy: "|")
        lock.lock(); defer { lock.unlock() }
        guard deviceEnabled(), !stopped, lanReady, !maintenance, let pair = pairing, pair.confirmed, parts.count == 4, parts[0] == "TAB5_DISCOVER_V1",
              parts[1] == pair.deviceId, MacTab5Protocol.isHex(parts[2], count: 32),
              MacTab5Protocol.verify(key: pair.key, message: parts.prefix(3).joined(separator: "|"), proof: parts[3]) else { return nil }
        let body = "TAB5_BRIDGE_V1|\(pair.deviceId)|\(parts[2])|\(address)|\(port)"
        return Data((body + "|" + MacTab5Protocol.proof(key: pair.key, message: body)).utf8)
    }
}

private enum MacTab5Random {
    static func key() throws -> Data {
        // CryptoKit's symmetric key initializer uses the system CSPRNG.
        SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }
    }
}
