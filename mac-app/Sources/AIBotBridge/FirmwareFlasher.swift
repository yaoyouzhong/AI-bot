import Foundation
import CryptoKit
import Darwin

enum FlashError: LocalizedError {
    case failed(String)
    var errorDescription: String? { if case .failed(let message) = self { return message }; return nil }
}

/// ESP8266-only failure evidence. Persist only bounded numbers and fixed,
/// allowlisted descriptions, never arguments, raw tool output, paths or data.
struct MacESPFlashDiagnostic {
    enum Phase: String {
        case image = "image_info", probe = "flash_id", backup = "read_flash"
        case recheck = "read_mac", write = "write_flash", verify = "verify_flash"
    }
    enum Category: String {
        case launch = "launch_failure", idle = "idle_timeout", deadline = "deadline"
        case output = "output_limit", exit = "tool_exit", directory = "backup_directory"
        case length = "backup_length", hash = "backup_hash", identity = "device_identity"
    }
    enum Reason: String {
        case streamStopped = "stream_stopped", noData = "no_serial_data", packetStopped = "packet_stopped"
        case packetHeader = "invalid_packet_header", slipEscape = "invalid_slip_escape"
        case corruptData = "corrupt_transfer", badDigest = "invalid_digest_frame", digestMismatch = "digest_mismatch"
        case chipStopped = "chip_stopped_responding", responseMismatch = "response_mismatch"
        case readIdle = "read_idle_after_progress", noProgressIdle = "read_idle_no_progress"
        case permission = "access_denied", filesystem = "filesystem", serialException = "serial_exception"
        case launchFailure = "process_start", deadline = "deadline", outputLimit = "output_limit"
        case directory = "backup_directory", incomplete = "backup_length", hash = "backup_hash", unknown = "unknown"
        case identity = "identity_mismatch", identityUnavailable = "identity_unconfirmed", capacityChanged = "capacity_mismatch"
        var canRetryRead: Bool {
            switch self {
            case .streamStopped, .noData, .packetStopped, .packetHeader, .slipEscape, .corruptData,
                 .badDigest, .digestMismatch, .chipStopped, .responseMismatch, .readIdle: return true
            default: return false
            }
        }
        var message: String {
            switch self {
            case .streamStopped: return "Serial data stream stopped"
            case .noData: return "No serial data received"
            case .packetStopped: return "Packet content transfer stopped"
            case .packetHeader: return "Invalid head of packet"
            case .slipEscape: return "Invalid SLIP escape"
            case .corruptData: return "Corrupt transfer data"
            case .badDigest: return "Invalid transfer digest frame"
            case .digestMismatch: return "Transfer digest mismatch"
            case .chipStopped: return "Chip stopped responding"
            case .responseMismatch: return "Response does not match request"
            case .readIdle: return "Read idle after validated progress"
            case .noProgressIdle: return "Read idle without validated progress"
            case .permission: return "Access denied"
            case .filesystem: return "Filesystem error"
            case .serialException: return "Serial exception; retry unconfirmed"
            case .launchFailure: return "Tool launch failure"
            case .deadline: return "Operation deadline"
            case .outputLimit: return "Tool output limit"
            case .directory: return "Backup directory unavailable"
            case .incomplete: return "Backup length mismatch"
            case .hash: return "Backup hash or publication failure"
            case .identity: return "Device identity mismatch"
            case .identityUnavailable: return "Original device identity unconfirmed"
            case .capacityChanged: return "Device capacity mismatch"
            case .unknown: return "Unclassified tool failure"
            }
        }
        static func classify(category: Category, output: String, exit: Int32?, progress: Progress) -> Self {
            switch category {
            case .launch: return .launchFailure
            case .deadline: return .deadline
            case .output: return .outputLimit
            case .directory: return .directory
            case .length: return .incomplete
            case .hash: return .hash
            case .identity: return .identity
            default: break
            }
            let lines = output.components(separatedBy: CharacterSet(charactersIn: "\r\n\u{08}"))
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
            let terminal = lines.last ?? ""
            // The pinned esptool 4.9.1 writes these terminal strings itself.
            // A bare exit code, arbitrary output mentioning them, and a
            // pySerial exception with uncertain cause never permit a retry.
            let fatal = "A fatal error occurred: "
            let serial = "A serial exception error occurred: "
            let failureLines = lines.filter { $0.hasPrefix(fatal) || $0.hasPrefix(serial) || $0.hasPrefix("OSError:") ||
                $0.hasPrefix("PermissionError:") || $0.hasPrefix("FileNotFoundError:") }
            if failureLines.contains(where: {
                let lower = $0.lowercased()
                return lower.contains("permission denied") || lower.contains("access is denied") ||
                    lower.contains("operation not permitted") || $0.hasPrefix("PermissionError:")
            }) { return .permission }
            if failureLines.contains(where: {
                $0.hasPrefix("OSError:") || $0.hasPrefix("FileNotFoundError:") ||
                    $0.contains("No space left on device") || $0.contains("Read-only file system")
            }) { return .filesystem }
            if failureLines.contains(where: { $0.hasPrefix(serial) }) { return .serialException }
            // A confirmed read idle after progress is recoverable, but not if
            // a contrary terminal failure was observed.
            if category == .idle, failureLines.isEmpty {
                return (progress.bytes ?? 0) > 0 ? .readIdle : .noProgressIdle
            }
            guard category == .exit, exit == 2, terminal.hasPrefix(fatal),
                  failureLines.count == 1 else { return .unknown }
            let message = String(terminal.dropFirst(fatal.count))
            switch message {
            case "Serial data stream stopped: Possible serial noise or corruption.": return .streamStopped
            case "No serial data received.": return .noData
            case "The chip stopped responding.": return .chipStopped
            case "Response doesn't match request": return .responseMismatch
            default: break
            }
            let patterns: [(String, Self)] = [
                (#"^Packet content transfer stopped \(received [0-9]+ bytes\)$"#, .packetStopped),
                (#"^Invalid head of packet \(0x[0-9a-fA-F]{2}\): Possible serial noise or corruption\.$"#, .packetHeader),
                (#"^Invalid SLIP escape \(0xdb, 0x[0-9a-fA-F]{2}\)$"#, .slipEscape),
                (#"^Corrupt data, expected 0x[0-9a-fA-F]+ bytes but received 0x[0-9a-fA-F]+ bytes$"#, .corruptData),
                (#"^Expected digest, got: [0-9a-fA-F]*$"#, .badDigest),
                (#"^Digest mismatch: expected [0-9a-fA-F]{32}, got [0-9a-fA-F]{32}$"#, .digestMismatch)
            ]
            return patterns.first { message.range(of: $0.0, options: .regularExpression) != nil }?.1 ?? .unknown
        }
    }
    struct Context {
        let phase: Phase
        let baud: Int?
        let length: Int?
        init(_ phase: Phase, baud: Int?, length: Int? = nil) {
            self.phase = phase
            self.baud = [460800, 230400, 115200].contains(baud ?? 0) ? baud : nil
            self.length = length.flatMap { (256 * 1024...16 * 1024 * 1024).contains($0) ? $0 : nil }
        }
        init?(_ arguments: [String]) {
            guard arguments.count >= 4, arguments[0] == "--chip", arguments[1] == "esp8266" else { return nil }
            if arguments.count == 4, arguments[2] == "image_info", arguments[3] != "--help" {
                self.init(.image, baud: nil); return
            }
            guard arguments.count >= 7, arguments[2] == "--port", arguments[4] == "--baud",
                  let baud = Int(arguments[5]), [460800, 230400, 115200].contains(baud),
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
    var reason: Reason = .unknown
    var line: String {
        let baud = context.baud.map { String($0) } ?? "unknown"
        let exit = self.exit.map { String($0) } ?? "unknown"
        let bytes = progress.bytes.flatMap { (0...16 * 1024 * 1024).contains($0) ? String($0) : nil } ?? "unknown"
        let percent = progress.percent.flatMap { (0...100).contains($0) ? String($0) : nil } ?? "unknown"
        return "ESP8266_FLASH_FAILURE phase=\(context.phase.rawValue) category=\(category.rawValue) exit=\(exit) baud=\(baud) bytes=\(bytes) percent=\(percent) reason=\(reason.rawValue) message=\(reason.message)"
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

/// The recovery controller receives a typed reason, never raw tool output.
struct MacESPFlashToolFailure: LocalizedError {
    let reason: MacESPFlashDiagnostic.Reason
    var errorDescription: String? { "工具执行失败。请查看详细记录，检查网络、数据线、端口占用和设备型号后重试。" }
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

    // Shared with the folder picker. Reject non-file and network destinations;
    // resolving a user-selected alias does not change the volume-local check.
    static func prepareBackupDirectory(_ directory: URL) throws -> URL {
        guard directory.isFileURL, directory.path.hasPrefix("/") else {
            throw FlashError.failed("请选择本地备份目录。")
        }
        let manager = FileManager.default
        let target = directory.standardizedFileURL.resolvingSymlinksInPath()
        // The original default can be absent. Validate an existing ancestor
        // before creating directories (in particular, no network volume writes).
        var ancestor = target
        while !manager.fileExists(atPath: ancestor.path) {
            let parent = ancestor.deletingLastPathComponent()
            guard parent != ancestor else { throw FlashError.failed("无法使用备份目录。") }
            ancestor = parent
        }
        guard try ancestor.resourceValues(forKeys: [.volumeIsLocalKey]).volumeIsLocal == true else {
            throw FlashError.failed("请选择本地备份目录。")
        }
        try manager.createDirectory(at: target, withIntermediateDirectories: true)
        let values = try target.resourceValues(forKeys: [.isDirectoryKey, .volumeIsLocalKey, .isWritableKey])
        guard values.isDirectory == true, values.volumeIsLocal == true, values.isWritable == true else {
            throw FlashError.failed("备份目录不可写或不是本地目录。")
        }
        return target
    }

    private static func privateBackupDirectory(in parent: URL, name: String) throws -> URL {
        let url = parent.appendingPathComponent(name, isDirectory: true)
        // Exclusive creation; a pre-existing user file or directory is never
        // reused or removed by this operation. Keep all partial data private.
        guard mkdir(url.path, mode_t(0o700)) == 0 else {
            throw FlashError.failed("无法创建备份临时目录。")
        }
        return url
    }

    func execute(port: String, firmware: URL?, backupDirectory: URL = MacFirmwareFlasher.backupDirectory, expectedDevice: String? = nil, backupBefore: Bool = false) throws -> URL? {
        guard port.hasPrefix("/dev/cu."), !port.contains(".."), !port.contains("\n") else { throw FlashError.failed("请选择设备串口。") }
        let manager = FileManager.default
        // Check the selected destination before a device command. Unchecked
        // normal flashing never creates/inspects that backup destination.
        let directory: URL?, operationDirectory: URL?
        if firmware == nil || backupBefore {
            do {
                let target = try Self.prepareBackupDirectory(backupDirectory)
                directory = target
                operationDirectory = try Self.privateBackupDirectory(in: target, name: ".aibot-backup-" + UUID().uuidString)
            } catch {
                diagnostic(MacESPFlashDiagnostic(context:.init(.backup,baud:nil),category:.directory,reason:.directory))
                throw error
            }
        } else { directory = nil; operationDirectory = nil }
        defer { if let operationDirectory { try? manager.removeItem(at: operationDirectory) } }

        let rates = ["460800", "230400", "115200"]
        var rateIndex = 0
        var baud: String { rates[rateIndex] }
        func command(_ arguments: [String]) -> [String] { ["--chip", "esp8266", "--port", port, "--baud", baud] + arguments }
        func readWithFallback<T>(message: String, presentation: MacFirmwareStage, operation: (Bool) throws -> T) throws -> T {
            stage(message); present?(presentation)
            var retry = false
            while true {
                do { return try operation(retry) }
                catch let failure as MacESPFlashToolFailure {
                    // The call sites below are read-only, and only a positive
                    // fixed transport classification can descend one rate.
                    guard failure.reason.canRetryRead, rateIndex + 1 < rates.count else { throw failure }
                    rateIndex += 1; retry = true
                    stage("正在以 \(baud) bps 重试：" + message)
                    present?(MacFirmwareStage(code:"retry_rate",arguments:[baud,presentation]))
                }
            }
        }
        if let firmware {
            report("firmware","正在检查固件…")
            _ = try run(["--chip", "esp8266", "image_info", firmware.path])
        }
        func identityFailure(_ context: MacESPFlashDiagnostic.Context, _ reason: MacESPFlashDiagnostic.Reason) {
            diagnostic(MacESPFlashDiagnostic(context:context,category:.identity,reason:reason))
        }
        func verifyDevice(_ probe: String, phase: MacESPFlashDiagnostic.Phase) throws {
            guard let expectedDevice else { return }
            let compact = expectedDevice.dropFirst("esp8266-".count)
            let mac = stride(from: 0, to: compact.count, by: 2).map { offset in
                String(compact.dropFirst(offset).prefix(2))
            }.joined(separator: ":")
            let pattern = "(?im)^MAC:[ \t]*" + NSRegularExpression.escapedPattern(for: mac) + "[ \t]*\\r?$"
            guard expectedDevice.hasPrefix("esp8266-"), compact.count == 12,
                  probe.range(of: pattern, options: .regularExpression) != nil else {
                identityFailure(.init(phase,baud:Int(baud)),.identity)
                throw FlashError.failed("已连接小屏的硬件身份不匹配，升级已停止。")
            }
        }
        func probedMAC(_ probe: String) -> String? {
            guard let regex = try? NSRegularExpression(pattern: #"(?im)^MAC:[ \t]*([0-9a-f]{2}(?::[0-9a-f]{2}){5})[ \t]*\r?$"#),
                  let match = regex.firstMatch(in:probe,range:NSRange(location:0,length:(probe as NSString).length)),
                  let range = Range(match.range(at:1),in:probe) else { return nil }
            return String(probe[range]).lowercased()
        }
        let probe = try readWithFallback(message:"正在检查设备…",presentation:MacFirmwareStage(code:"device")) { _ in
            try run(command(["flash_id"]))
        }
        try verifyDevice(probe,phase:.probe)
        let size = try Self.flashSize(probe)
        let originalMAC = probedMAC(probe)
        if let firmware, (try firmware.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max) > size { throw FlashError.failed("固件超过设备存储容量，已停止。") }
        // A standalone backup always reads the whole device; normal writes
        // back up only on explicit user selection. No backup result is exposed
        // until esptool success (v4.9.1 stub checks the transfer MD5), complete
        // capacity and the local SHA-256 sidecar are all confirmed.
        let backup: URL?
        if let directory, let operationDirectory {
            let name = "backup-\(Int(Date().timeIntervalSince1970))-\(UUID().uuidString).bin"
            let final = directory.appendingPathComponent(name)
            let finalSidecar = final.appendingPathExtension("sha256")
            func backupFailure(_ category: MacESPFlashDiagnostic.Category, reason: MacESPFlashDiagnostic.Reason, output: String = "") {
                let context = MacESPFlashDiagnostic.Context(.backup, baud: Int(baud), length: size)
                diagnostic(MacESPFlashDiagnostic(context: context, category: category,
                    progress: .parse(output, context: context), reason: reason))
            }
            backup = try readWithFallback(message:"正在备份，请保持连接…",presentation:MacFirmwareStage(code:"backup")) { retry in
                if retry {
                    // Reconfirm the same device and full capacity before
                    // the lower-rate read. Unknown identity is not permission
                    // to retry against whichever device occupies the port.
                    guard let originalMAC else {
                        identityFailure(.init(.probe,baud:Int(baud)),.identityUnavailable)
                        throw FlashError.failed("无法重新确认原小屏身份，备份已停止。")
                    }
                    let current = try run(command(["flash_id"]))
                    try verifyDevice(current,phase:.probe)
                    guard probedMAC(current) == originalMAC else {
                        identityFailure(.init(.probe,baud:Int(baud)),.identity)
                        throw FlashError.failed("重新连接的小屏身份不一致，备份已停止。")
                    }
                    guard (try? Self.flashSize(current)) == size else {
                        identityFailure(.init(.probe,baud:Int(baud)),.capacityChanged)
                        throw FlashError.failed("重新连接的小屏容量不一致，备份已停止。")
                    }
                }
                let attempt: URL
                do { attempt = try Self.privateBackupDirectory(in:operationDirectory,name:"attempt-" + UUID().uuidString) }
                catch { backupFailure(.directory,reason:.directory); throw error }
                defer { try? manager.removeItem(at:attempt) }
                let target = attempt.appendingPathComponent(name)
                let sidecar = target.appendingPathExtension("sha256")
                let output = try run(command(["read_flash", "0", String(size), target.path]))
                let values = try? target.resourceValues(forKeys:[.isRegularFileKey,.isSymbolicLinkKey,.fileSizeKey])
                guard values?.isRegularFile == true, values?.isSymbolicLink == false, values?.fileSize == size else {
                    backupFailure(.length,reason:.incomplete,output:output)
                    throw FlashError.failed("备份不完整，已停止，未写入新固件。")
                }
                do {
                    let data = try Data(contentsOf:target)
                    guard data.count == size else { throw FlashError.failed("备份大小变化，已停止。") }
                    let digest = Self.hash(data)
                    let evidence = Data((digest + "  " + name + "\n").utf8)
                    try evidence.write(to:sidecar,options:.withoutOverwriting)
                    guard try Data(contentsOf:sidecar) == evidence else { throw FlashError.failed("备份校验记录写入失败。") }
                    try manager.setAttributes([.posixPermissions:0o600],ofItemAtPath:target.path)
                    try manager.setAttributes([.posixPermissions:0o600],ofItemAtPath:sidecar.path)
                    // Same local volume, no destination replacement. Publish
                    // digest first and BIN last so a failed write never leaves
                    // a BIN mistaken for a completed backup. Roll back only
                    // the sidecar we moved successfully during this attempt.
                    try manager.moveItem(at:sidecar,to:finalSidecar)
                    do { try manager.moveItem(at:target,to:final) }
                    catch { try? manager.removeItem(at:finalSidecar); throw error }
                } catch { backupFailure(.hash,reason:.hash,output:output); throw error }
                return final
            }
        } else { backup = nil }
        if let firmware {
            if expectedDevice != nil {
                let checked = try readWithFallback(message:"正在重新确认小屏…",presentation:MacFirmwareStage(code:"recheck")) { _ in try run(command(["read_mac"])) }
                try verifyDevice(checked,phase:.recheck)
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
        @discardableResult func failure(_ category: MacESPFlashDiagnostic.Category, output: Data = Data(), exit: Int32? = nil) -> MacESPFlashToolFailure? {
            guard let context else { return nil }
            let decoded = String(decoding: output, as: UTF8.self)
            let progress = MacESPFlashDiagnostic.Progress.parse(decoded, context: context)
            let reason = MacESPFlashDiagnostic.Reason.classify(category:category,output:decoded,exit:exit,progress:progress)
            let event = MacESPFlashDiagnostic(context: context, category: category, exit: exit,
                progress: progress, reason: reason)
            diagnostic(event)
            log(event.line)
            guard [.probe,.backup,.recheck].contains(context.phase) else { return nil }
            return MacESPFlashToolFailure(reason:reason)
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
        readState.lock(); let stopped = stopCategory; readState.unlock()
        let espRead = context.map { [.probe,.backup,.recheck].contains($0.phase) } ?? false
        guard process.terminationStatus == 0, !espRead || stopped == nil else {
            let category = stopped ?? .exit
            if let typed = failure(category, output: data, exit: terminationCode()) { throw typed }
            throw FlashError.failed("工具执行失败。请查看详细记录，检查网络、数据线、端口占用和设备型号后重试。")
        }
        return data
    }
}
