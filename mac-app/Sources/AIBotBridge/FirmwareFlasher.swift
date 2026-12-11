import Foundation
import CryptoKit
import Darwin

enum FlashError: LocalizedError {
    case failed(String)
    var errorDescription: String? { if case .failed(let message) = self { return message }; return nil }
}

/// ESP8266-only failure evidence. The persistent sink accepts typed, bounded
/// numeric data, never arguments, raw tool output, paths, or error text.
struct MacESPFlashDiagnostic {
    enum Phase: String {
        case image = "image_info", probe = "flash_id", backup = "read_flash"
        case recheck = "read_mac", write = "write_flash", verify = "verify_flash"
    }
    enum Category: String {
        case launch = "launch_failure", idle = "idle_timeout", deadline = "deadline"
        case output = "output_limit", exit = "tool_exit", directory = "backup_directory"
        case length = "backup_length", hash = "backup_hash"
    }
    struct Context {
        let phase: Phase
        let baud: Int?
        let length: Int?
        init(_ phase: Phase, baud: Int?, length: Int? = nil) {
            self.phase = phase
            self.baud = [460800, 115200].contains(baud ?? 0) ? baud : nil
            self.length = length.flatMap { (256 * 1024...16 * 1024 * 1024).contains($0) ? $0 : nil }
        }
        init?(_ arguments: [String]) {
            guard arguments.count >= 4, arguments[0] == "--chip", arguments[1] == "esp8266" else { return nil }
            if arguments.count == 4, arguments[2] == "image_info", arguments[3] != "--help" {
                self.init(.image, baud: nil); return
            }
            guard arguments.count >= 7, arguments[2] == "--port", arguments[4] == "--baud",
                  let baud = Int(arguments[5]), [460800, 115200].contains(baud),
                  let phase = Phase(rawValue: arguments[6]), phase != .image else { return nil }
            let length = phase == .backup && arguments.count == 10 && arguments[7] == "0" ? Int(arguments[8]) : nil
            self.init(phase, baud: baud, length: length)
        }
    }
    struct Progress {
        var bytes: Int?
        var percent: Int?
        static func parse(_ output: String, context: Context) -> Self {
            // Only complete numeric read_flash progress frames, consistent
            // with the requested length. Existing capped data spans reads.
            guard context.phase == .backup, let length = context.length else { return Self() }
            let pattern = #"(?m)(?:^|[\r\n\x08])[ \t]*([0-9]{1,8})[ \t]*\([ \t]*([0-9]{1,3})[ \t]*%\)[ \t]*(?=[\r\n\x08]|$)"#
            guard let regex = try? NSRegularExpression(pattern: pattern) else { return Self() }
            let text = output as NSString
            var last = Self()
            regex.enumerateMatches(in: output, range: NSRange(location: 0, length: text.length)) { match, _, _ in
                guard let match, let bytes = Int(text.substring(with: match.range(at: 1))),
                      let percent = Int(text.substring(with: match.range(at: 2))),
                      (0...length).contains(bytes), (0...100).contains(percent),
                      abs(Int64(bytes) * 100 - Int64(percent) * Int64(length)) <= Int64(length),
                      bytes >= (last.bytes ?? 0) else { return }
                last = Self(bytes: bytes, percent: percent)
            }
            return last
        }
    }
    let context: Context
    let category: Category
    var exit: Int32? = nil
    var progress = Progress()
    var line: String {
        let baud = context.baud.map { String($0) } ?? "unknown"
        let exit = self.exit.map { String($0) } ?? "unknown"
        let bytes = progress.bytes.flatMap { (0...16 * 1024 * 1024).contains($0) ? String($0) : nil } ?? "unknown"
        let percent = progress.percent.flatMap { (0...100).contains($0) ? String($0) : nil } ?? "unknown"
        return "ESP8266_FLASH_FAILURE phase=\(context.phase.rawValue) category=\(category.rawValue) exit=\(exit) baud=\(baud) bytes=\(bytes) percent=\(percent)"
    }

    private static let writerLock = NSLock()
    static let filename = "esp8266-flash-diagnostics.log"
    static let maximumBytes = 64 * 1024
    static func append(_ event: Self, root: URL = MacFirmwareFlasher.root) {
        // Best effort, independent of flash success/failure. Do not follow
        // links or write to a shared file; keep at most 64 KiB, private to user.
        writerLock.lock(); defer { writerLock.unlock() }
        let manager = FileManager.default
        do { try manager.createDirectory(at: root, withIntermediateDirectories: true) } catch { return }
        guard let values = try? root.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey]),
              values.isDirectory == true, values.isSymbolicLink != true else { return }
        let fd = open(root.appendingPathComponent(filename).path, O_WRONLY | O_CREAT | O_APPEND | O_NOFOLLOW | O_NONBLOCK, mode_t(0o600))
        guard fd >= 0 else { return }
        defer { _ = close(fd) }
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else { return }
        var info = stat()
        guard fstat(fd, &info) == 0, (info.st_mode & mode_t(S_IFMT)) == mode_t(S_IFREG),
              info.st_uid == getuid(), info.st_nlink == 1, fchmod(fd, mode_t(0o600)) == 0 else { return }
        let bytes = Data((event.line + "\n").utf8)
        guard bytes.count <= maximumBytes else { return }
        if info.st_size > off_t(maximumBytes - bytes.count), ftruncate(fd, 0) != 0 { return }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: false)
        try? handle.write(contentsOf: bytes)
    }
}

/// All blocking work runs off the main thread. Only official, hash-pinned tools are executed.
final class MacFirmwareFlasher {
    static let toolURL = URL(string: "https://github.com/espressif/esptool/releases/download/v4.9.1/esptool-v4.9.1-macos-arm64.tar.gz")!
    static let toolHash = "606dd95c708cc6753fe09c7b2649192d71ae0cb39f0bfac503897e25a3cd43ec"
    static var root: URL { FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("AI-bot") }
    static var backupDirectory: URL { root.appendingPathComponent("device-backups") }
    typealias Runner = ([String]) throws -> String
    private let run: Runner
    private let stage: (String) -> Void
    private let present: ((MacFirmwareStage) -> Void)?
    private let diagnostic: (MacESPFlashDiagnostic) -> Void
    private func report(_ code: String,_ diagnostic: String) { stage(diagnostic); present?(MacFirmwareStage(code:code)) }
    init(run: @escaping Runner, stage: @escaping (String) -> Void, present: ((MacFirmwareStage) -> Void)? = nil, diagnostic: @escaping (MacESPFlashDiagnostic) -> Void = { _ in }) { self.run = run; self.stage = stage; self.present = present; self.diagnostic = diagnostic }

    static func hash(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }

    struct ToolInstall {
        let executable: URL
        let folder: URL
        func cleanup() { try? FileManager.default.removeItem(at: folder) }
    }
    static func prepareTool(stage: (String) -> Void, present: ((MacFirmwareStage) -> Void)? = nil) throws -> ToolInstall {
        let cache = root.appendingPathComponent("flash-tools")
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        guard let resources = Bundle.main.resourceURL else { throw FlashError.failed("安装文件不完整，请重新安装完整版刷机工具。") }
        let archive = resources.appendingPathComponent("flash-tools/esptool-4.9.1.tar.gz")
        stage("正在准备…"); present?(MacFirmwareStage(code:"prepare"))
        guard (try? hash(Data(contentsOf: archive))) == toolHash else {
            throw FlashError.failed("安装文件缺失或校验失败，请重新安装完整版刷机工具。")
        }
        let folder = cache.appendingPathComponent("run-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        do {
            _ = try process("/usr/bin/tar", ["-xzf", archive.path, "-C", folder.path])
            let files = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: nil)?.allObjects as? [URL] ?? []
            guard let tool = files.first(where: { $0.lastPathComponent == "esptool" && FileManager.default.isExecutableFile(atPath: $0.path) }) else {
                throw FlashError.failed("刷机工具不完整，请重试。")
            }
            return ToolInstall(executable: tool, folder: folder)
        } catch { try? FileManager.default.removeItem(at: folder); throw error }
    }

    static func checkBundledTool() throws {
        let tool = try prepareTool(stage: { _ in })
        defer { tool.cleanup() }
        guard try process(tool.executable.path, ["version"]).contains("4.9.1") else {
            throw FlashError.failed("刷机工具版本不符。")
        }
        for chip in ["esp8266", "esp32p4"] {
            for command in ["read_flash", "write_flash", "verify_flash", "get_security_info", "read_mac"] where chip == "esp32p4" || command != "get_security_info" {
                _ = try process(tool.executable.path, ["--chip", chip, command, "--help"])
            }
        }
        print("MAC_FLASH_BUNDLE_OK pinned subset; offline executable; read/write/verify commands; no device accessed")
    }

    static func prepareFirmware(_ selected: URL, at folder: URL) throws -> URL {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let firmware = folder.appendingPathComponent("firmware.bin")
        let bytes: Data
        if selected.pathExtension.lowercased() == "zip" {
            bytes = try processData("/usr/bin/unzip", ["-p", selected.path, "firmware.bin"], maxBytes: 4 * 1024 * 1024)
        } else {
            let size = try selected.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard (1024...4 * 1024 * 1024).contains(size) else { throw FlashError.failed("固件大小异常。") }
            bytes = try Data(contentsOf: selected)
        }
        guard (1024...4 * 1024 * 1024).contains(bytes.count), bytes.first == 0xE9 else {
            throw FlashError.failed("请选择本项目的固件材料 ZIP 或 firmware.bin。")
        }
        try bytes.write(to: firmware, options: .atomic)
        return firmware
    }

    static func flashSize(_ text: String) throws -> Int {
        let regex = try NSRegularExpression(pattern: "Detected flash size:\\s*(\\d+)\\s*(KB|MB)", options: .caseInsensitive)
        let value = text as NSString
        guard let match = regex.firstMatch(in: text, range: NSRange(location: 0, length: value.length)),
              let number = Int(value.substring(with: match.range(at: 1))) else { throw FlashError.failed("未能确认 Flash 容量，已停止。") }
        let size = number * (value.substring(with: match.range(at: 2)).uppercased() == "MB" ? 1024 * 1024 : 1024)
        guard (256 * 1024...16 * 1024 * 1024).contains(size) else { throw FlashError.failed("不支持的 Flash 容量。") }
        return size
    }

    func execute(port: String, firmware: URL?, backupDirectory: URL = MacFirmwareFlasher.backupDirectory, expectedDevice: String? = nil, backupBefore: Bool = false) throws -> URL? {
        guard port.hasPrefix("/dev/cu."), !port.contains(".."), !port.contains("\n") else { throw FlashError.failed("请选择设备串口。") }
        var baud = "460800"
        func command(_ arguments: [String]) -> [String] { ["--chip", "esp8266", "--port", port, "--baud", baud] + arguments }
        func readWithFallback(_ arguments: [String], message: String, presentation: MacFirmwareStage) throws -> String {
            stage(message); present?(presentation)
            do { return try run(command(arguments)) }
            catch {
                guard baud == "460800" else { throw error }
                baud = "115200"; stage("正在以兼容速度重试，" + message); present?(MacFirmwareStage(code:"retry",arguments:[presentation]))
                return try run(command(arguments))
            }
        }
        if let firmware {
            report("firmware","正在检查固件…")
            _ = try run(["--chip", "esp8266", "image_info", firmware.path])
        }
        func verifyDevice(_ probe: String) throws {
            guard let expectedDevice else { return }
            let compact = expectedDevice.dropFirst("esp8266-".count)
            let mac = stride(from: 0, to: compact.count, by: 2).map { offset in
                String(compact.dropFirst(offset).prefix(2))
            }.joined(separator: ":")
            let pattern = "(?im)^MAC:[ \t]*" + NSRegularExpression.escapedPattern(for: mac) + "[ \t]*\\r?$"
            guard expectedDevice.hasPrefix("esp8266-"), compact.count == 12,
                  probe.range(of: pattern, options: .regularExpression) != nil else {
                throw FlashError.failed("已连接小屏的硬件身份不匹配，升级已停止。")
            }
        }
        let probe = try readWithFallback(["flash_id"], message: "正在检查设备…", presentation:MacFirmwareStage(code:"device"))
        try verifyDevice(probe)
        let size = try Self.flashSize(probe)
        if let firmware, (try firmware.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max) > size { throw FlashError.failed("固件超过设备存储容量，已停止。") }
        // A standalone backup always reads the whole device. For a normal
        // write, only the explicit per-operation choice enables this step.
        // All preflight/identity checks above and write/verify gates below
        // remain identical in both branches.
        let backup: URL?
        if firmware == nil || backupBefore {
            func backupFailure(_ category: MacESPFlashDiagnostic.Category, output: String = "") {
                let context = MacESPFlashDiagnostic.Context(.backup, baud: Int(baud), length: size)
                diagnostic(MacESPFlashDiagnostic(context: context, category: category,
                    progress: .parse(output, context: context)))
            }
            do { try FileManager.default.createDirectory(at: backupDirectory, withIntermediateDirectories: true) }
            catch { backupFailure(.directory); throw error }
            let target = backupDirectory.appendingPathComponent("backup-\(Int(Date().timeIntervalSince1970))-\(UUID().uuidString).bin")
            let output = try readWithFallback(["read_flash", "0", String(size), target.path], message: "正在备份，请保持连接…", presentation:MacFirmwareStage(code:"backup"))
            guard (try? target.resourceValues(forKeys: [.fileSizeKey]).fileSize) == size else {
                backupFailure(.length, output: output)
                throw FlashError.failed("备份不完整，已停止，未写入新固件。")
            }
            do {
                let digest = try Self.hash(Data(contentsOf: target))
                try (digest + "  " + target.lastPathComponent + "\n").write(to: target.appendingPathExtension("sha256"), atomically: true, encoding: .utf8)
            } catch { backupFailure(.hash, output: output); throw error }
            backup = target
        } else {
            backup = nil
        }
        if let firmware {
            if expectedDevice != nil {
                try verifyDevice(readWithFallback(["read_mac"], message: "正在重新确认小屏…", presentation:MacFirmwareStage(code:"recheck")))
            }
            report("write","正在刷机，请勿拔线…")
            _ = try run(command(["write_flash", "0x0", firmware.path]))
            report("verify","即将完成，请保持连接…")
            _ = try run(command(["verify_flash", "0x0", firmware.path]))
        }
        return backup
    }

    @discardableResult
    static func process(_ executable: String, _ arguments: [String],
                        diagnostic: (MacESPFlashDiagnostic) -> Void = { MacESPFlashDiagnostic.append($0) },
                        log: @escaping (String) -> Void = { _ in }) throws -> String {
        String(decoding: try processData(executable, arguments, diagnostic: diagnostic, log: log), as: UTF8.self)
    }

    private static func processData(_ executable: String, _ arguments: [String], maxBytes: Int = 8 * 1024 * 1024,
                                    diagnostic: (MacESPFlashDiagnostic) -> Void = { MacESPFlashDiagnostic.append($0) },
                                    log: @escaping (String) -> Void = { _ in }) throws -> Data {
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: executable); process.arguments = arguments
        process.standardOutput = pipe; process.standardError = pipe
        let context = MacESPFlashDiagnostic.Context(arguments)
        func failure(_ category: MacESPFlashDiagnostic.Category, output: Data = Data(), exit: Int32? = nil) {
            guard let context else { return }
            let event = MacESPFlashDiagnostic(context: context, category: category, exit: exit,
                progress: .parse(String(decoding: output, as: UTF8.self), context: context))
            diagnostic(event)
            log(event.line)
        }
        do { try process.run() } catch { failure(.launch); throw error }
        let readState = NSLock()
        var lastReadOutput = ProcessInfo.processInfo.systemUptime
        var stopCategory: MacESPFlashDiagnostic.Category?
        func noteStop(_ category: MacESPFlashDiagnostic.Category) {
            guard context != nil else { return }
            readState.lock(); if stopCategory == nil { stopCategory = category }; readState.unlock()
        }
        func terminationCode() -> Int32? { process.terminationReason == .exit ? process.terminationStatus : nil }
        let readWatchdog = DispatchSource.makeTimerSource(queue: .global())
        if arguments.contains("read_flash") {
            readWatchdog.schedule(deadline: .now() + 30, repeating: 1)
            readWatchdog.setEventHandler {
                readState.lock(); let idle = ProcessInfo.processInfo.systemUptime - lastReadOutput; readState.unlock()
                if idle >= 30 && process.isRunning { noteStop(.idle); process.terminate() }
            }
        }
        readWatchdog.resume()
        defer { readWatchdog.cancel() }
        let timeout = DispatchWorkItem { if process.isRunning { noteStop(.deadline); process.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + 900, execute: timeout)
        defer { timeout.cancel() }
        var data = Data()
        while true {
            let chunk = pipe.fileHandleForReading.availableData
            if chunk.isEmpty { break }
            readState.lock(); lastReadOutput = ProcessInfo.processInfo.systemUptime; readState.unlock()
            if data.count + chunk.count > maxBytes {
                process.terminate(); process.waitUntilExit()
                failure(.output, output: data, exit: terminationCode())
                throw FlashError.failed("工具输出或固件大小异常，已停止。")
            }
            data.append(chunk)
            if !arguments.contains("-p") { log(String(decoding: chunk, as: UTF8.self)) }
        }
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            readState.lock(); let category = stopCategory ?? .exit; readState.unlock()
            failure(category, output: data, exit: terminationCode())
            throw FlashError.failed("工具执行失败。请查看详细记录，检查网络、数据线、端口占用和设备型号后重试。")
        }
        return data
    }
}
