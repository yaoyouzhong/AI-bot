import Foundation
import CryptoKit

enum FlashError: LocalizedError {
    case failed(String)
    var errorDescription: String? { if case .failed(let message) = self { return message }; return nil }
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
    private func report(_ code: String,_ diagnostic: String) { stage(diagnostic); present?(MacFirmwareStage(code:code)) }
    init(run: @escaping Runner, stage: @escaping (String) -> Void, present: ((MacFirmwareStage) -> Void)? = nil) { self.run = run; self.stage = stage; self.present = present }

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

    func execute(port: String, firmware: URL?, backupDirectory: URL = MacFirmwareFlasher.backupDirectory, expectedDevice: String? = nil) throws -> URL {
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
        try FileManager.default.createDirectory(at: backupDirectory, withIntermediateDirectories: true)
        let backup = backupDirectory.appendingPathComponent("backup-\(Int(Date().timeIntervalSince1970))-\(UUID().uuidString).bin")
        _ = try readWithFallback(["read_flash", "0", String(size), backup.path], message: "正在备份，请保持连接…", presentation:MacFirmwareStage(code:"backup"))
        guard (try? backup.resourceValues(forKeys: [.fileSizeKey]).fileSize) == size else { throw FlashError.failed("备份不完整，已停止，未写入新固件。") }
        let digest = try Self.hash(Data(contentsOf: backup))
        try (digest + "  " + backup.lastPathComponent + "\n").write(to: backup.appendingPathExtension("sha256"), atomically: true, encoding: .utf8)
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
    static func process(_ executable: String, _ arguments: [String], log: @escaping (String) -> Void = { _ in }) throws -> String {
        String(decoding: try processData(executable, arguments, log: log), as: UTF8.self)
    }

    private static func processData(_ executable: String, _ arguments: [String], maxBytes: Int = 8 * 1024 * 1024,
                                    log: @escaping (String) -> Void = { _ in }) throws -> Data {
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: executable); process.arguments = arguments
        process.standardOutput = pipe; process.standardError = pipe
        try process.run()
        let readState = NSLock()
        var lastReadOutput = ProcessInfo.processInfo.systemUptime
        let readWatchdog = DispatchSource.makeTimerSource(queue: .global())
        if arguments.contains("read_flash") {
            readWatchdog.schedule(deadline: .now() + 30, repeating: 1)
            readWatchdog.setEventHandler {
                readState.lock(); let idle = ProcessInfo.processInfo.systemUptime - lastReadOutput; readState.unlock()
                if idle >= 30 && process.isRunning { process.terminate() }
            }
        }
        readWatchdog.resume()
        defer { readWatchdog.cancel() }
        let timeout = DispatchWorkItem { if process.isRunning { process.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + 900, execute: timeout)
        defer { timeout.cancel() }
        var data = Data()
        while true {
            let chunk = pipe.fileHandleForReading.availableData
            if chunk.isEmpty { break }
            readState.lock(); lastReadOutput = ProcessInfo.processInfo.systemUptime; readState.unlock()
            if data.count + chunk.count > maxBytes {
                process.terminate(); process.waitUntilExit()
                throw FlashError.failed("工具输出或固件大小异常，已停止。")
            }
            data.append(chunk)
            if !arguments.contains("-p") { log(String(decoding: chunk, as: UTF8.self)) }
        }
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw FlashError.failed("工具执行失败。请查看详细记录，检查网络、数据线、端口占用和设备型号后重试。") }
        return data
    }
}
