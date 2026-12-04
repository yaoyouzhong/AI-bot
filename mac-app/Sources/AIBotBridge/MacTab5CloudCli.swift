import Foundation
import Darwin

// Public experimental CLI only. Older or incomplete account metadata fails closed.
enum MacTab5CloudCli {
    struct Owner: Equatable {
        let user: String, workspace: String
        var comparisonKey: String { "\(user.utf8.count):\(user)\(workspace)" }
    }
    static func parseOwner(_ response: [String: Any]) -> Owner? {
        func valid(_ field: Any?) -> String? {
            guard let value = field as? String, !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                  value.utf16.count <= 512 else { return nil }
            return value
        }
        guard let account = response["account"] as? [String: Any], account["type"] as? String == "chatgpt",
              let user = valid(response["userId"]),
              let routing = response["workspaceRouting"] as? [String: Any],
              let workspace = valid(routing["chatgptAccountId"]) else { return nil }
        return Owner(user: user, workspace: workspace)
    }
    static func readScoped(readOwner: () throws -> Owner?, readList: () throws -> Data,
                           observeOwner: (String?) -> Void) throws -> Data {
        do {
            guard let before = try readOwner() else { throw CocoaError(.fileReadNoPermission) }
            observeOwner(before.comparisonKey)
            let data = try readList()
            guard try readOwner() == before else { throw CocoaError(.fileReadNoPermission) }
            return data
        } catch { observeOwner(nil); throw error }
    }
    // mkdtemp creates a unique owner-only 0700 directory atomically.
    // Only this directory is ever removed; no real diagnostic contents are read.
    final class CaptureDirectory {
        let url: URL
        private var active = false
        init() throws {
            var template = FileManager.default.temporaryDirectory.appendingPathComponent("aibot-cloud-XXXXXX").path.utf8CString
            url = try template.withUnsafeMutableBufferPointer { buffer in
                guard let created = mkdtemp(buffer.baseAddress!) else { throw CocoaError(.fileWriteNoPermission) }
                return URL(fileURLWithPath: String(cString: created), isDirectory: true)
            }
            do {
                // Known official append_error_log silently ignores an open failure.
                // Prevent the relative file write without following a symlink.
                try FileManager.default.createDirectory(at: url.appendingPathComponent("error.log"), withIntermediateDirectories: false)
            } catch {
                try FileManager.default.removeItem(at: url)
                throw error
            }
        }
        func start(_ child: Process, arguments: [String]) throws {
            guard !active, !url.path.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) })
            else { throw CocoaError(.fileWriteNoPermission) }
            let quoted = "\"" + url.path.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
            child.currentDirectoryURL = url
            child.arguments = ["-c", "sqlite_home=" + quoted, "-c", "log_dir=" + quoted] + arguments
            try child.run()
            active = true
        }
        func stop(_ child: Process) {
            // The stdio owner reader closes stdin first. Give it a short
            // opportunity to exit, then terminate unresponsive captures.
            let grace = ProcessInfo.processInfo.systemUptime + 0.15
            while child.isRunning && ProcessInfo.processInfo.systemUptime < grace {
                Thread.sleep(forTimeInterval: 0.02)
            }
            if child.isRunning { kill(child.processIdentifier, SIGKILL) }
            // Separate bounded cleanup deadline, including when the sample expired.
            let deadline = ProcessInfo.processInfo.systemUptime + 3
            while child.isRunning && ProcessInfo.processInfo.systemUptime < deadline {
                Thread.sleep(forTimeInterval: 0.02)
            }
            guard !child.isRunning else { return }
            child.waitUntilExit()
            active = false
        }
        func cleanup() throws {
            // No deletion while a known child may still be writing. Abrupt bridge
            // termination or a failed cleanup can leave the private directory.
            guard !active else { throw CocoaError(.fileWriteUnknown) }
            try FileManager.default.removeItem(at: url)
        }
    }

    static func read(executable: () -> String?, observeOwner: (String?) -> Void,
                     timeout: TimeInterval = 12) throws -> Data {
        do {
            guard let path = executable(), path.hasPrefix("/") else { throw CocoaError(.fileNoSuchFile) }
            guard ["HOME", "CODEX_HOME"].allSatisfy({ key in
                guard let pointer = key.withCString({ getenv($0) }) else { return true }
                let value = String(cString: pointer)
                return value.isEmpty || value.hasPrefix("/")
            }) else { throw CocoaError(.fileReadNoPermission) }
            let deadline = Date().addingTimeInterval(timeout)
            let capture = try CaptureDirectory()
            let result: Data
            do {
                result = try readScoped(readOwner: {
                    let rpc = MacTab5CodexRPC(executable: { path }, cloudAccountRead: true, cloudCapture: capture)
                    defer { rpc.stop() }
                    return parseOwner(try rpc.call("account/read", ["refreshToken": false], deadline: deadline))
                }, readList: { try list(path: path, capture: capture, deadline: deadline) }, observeOwner: observeOwner)
            } catch {
                try capture.cleanup()
                throw error
            }
            try capture.cleanup()
            return result
        } catch { observeOwner(nil); throw error }
    }

    private static func list(path: String, capture: CaptureDirectory, deadline: Date) throws -> Data {
        guard deadline.timeIntervalSinceNow > 0 else { throw CocoaError(.fileReadUnknown) }
        let child = Process(), stdout = Pipe()
        child.executableURL = URL(fileURLWithPath: path)
        child.standardInput = FileHandle.nullDevice
        child.standardOutput = stdout
        child.standardError = FileHandle.nullDevice
        try capture.start(child, arguments: ["cloud", "list", "--json", "--limit", "20"])
        defer { capture.stop(child) }
        let fd = stdout.fileHandleForReading.fileDescriptor
        let flags = fcntl(fd, F_GETFL)
        guard flags >= 0, fcntl(fd, F_SETFL, flags | O_NONBLOCK) == 0 else { throw CocoaError(.fileReadUnknown) }
        var data = Data(), buffer = [UInt8](repeating: 0, count: 8192)
        // FileHandle.read(upToCount:) may wait to fill the requested amount even
        // after poll reports a partial fragment. Only nonblocking POSIX read may
        // follow readiness, so partial stdout cannot extend the sample deadline.
        let monotonicDeadline = ProcessInfo.processInfo.systemUptime + max(0, deadline.timeIntervalSinceNow)
        while true {
            let remaining = min(deadline.timeIntervalSinceNow, monotonicDeadline - ProcessInfo.processInfo.systemUptime)
            guard remaining > 0 else { throw CocoaError(.fileReadUnknown) }
            var descriptor = pollfd(fd: fd, events: Int16(POLLIN), revents: 0)
            let ready = poll(&descriptor, 1, Int32(min(remaining * 1000 + 1, 250))), pollError = errno
            if ready == 0 || (ready < 0 && pollError == EINTR) { continue }
            guard ready > 0, descriptor.revents & Int16(POLLERR | POLLNVAL) == 0 else { throw CocoaError(.fileReadUnknown) }
            let (count, readError) = buffer.withUnsafeMutableBytes { bytes -> (Int, Int32) in
                let count = Darwin.read(fd, bytes.baseAddress, bytes.count)
                return (count, errno)
            }
            if count == 0 { break }
            if count < 0 && [EINTR, EAGAIN, EWOULDBLOCK].contains(readError) { continue }
            guard count > 0 else { throw CocoaError(.fileReadUnknown) }
            guard data.count + count <= 256 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            data.append(contentsOf: buffer.prefix(count))
        }
        while child.isRunning && deadline.timeIntervalSinceNow > 0 && ProcessInfo.processInfo.systemUptime < monotonicDeadline { Thread.sleep(forTimeInterval: 0.02) }
        guard !child.isRunning, child.terminationStatus == 0, Date() <= deadline, ProcessInfo.processInfo.systemUptime <= monotonicDeadline else { throw CocoaError(.fileReadUnknown) }
        return data
    }
}
