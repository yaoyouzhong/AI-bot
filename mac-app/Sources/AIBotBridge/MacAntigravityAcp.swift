import Foundation
import Darwin

enum MacAntigravitySessionState: String {
    case idle, connecting, connected, missingExecutable = "missingexecutable", missingWorkspace = "missingworkspace"
    case loginRequired = "loginrequired", incompatible, unavailable, disconnected
}

/// Metadata-only ACP v1. The only outgoing methods are initialize and session/new.
/// No history or model prompt; no client capabilities, MCP, or approvals.
enum MacAntigravityAcp {
    static let maxFrame = 65_536
    private static let readChunkSize = 4096
    private static let maxNotifications = 64
    enum WireError: Error { case malformed, eof, readFailed }

    // A live ACP peer normally writes short newline-terminated replies and then
    // waits for the next request. FileHandle.read(upToCount:) can wait for the
    // requested byte count or EOF on a pipe. POSIX read returns currently
    // available bytes (at most readChunkSize) as soon as the pipe has data.
    // The owned worker alone reads/closes this handle; EINTR is retryable, and
    // true EOF is represented by empty Data rather than a partial frame.
    static func readChunk(from handle: FileHandle) throws -> Data {
        var bytes = Data(count: readChunkSize)
        while true {
            var error: Int32 = 0
            let count = bytes.withUnsafeMutableBytes { (storage: UnsafeMutableRawBufferPointer) -> Int in
                let count = Darwin.read(handle.fileDescriptor, storage.baseAddress, storage.count)
                if count < 0 { error = errno }
                return count
            }
            if count >= 0 { return Data(bytes.prefix(count)) }
            if error != EINTR { throw WireError.readFailed }
        }
    }

    static func request(id: Int, method: String, params: [String: Any]) throws -> Data {
        var data = try JSONSerialization.data(withJSONObject: [
            "jsonrpc": "2.0", "id": id, "method": method, "params": params
        ], options: [.sortedKeys])
        data.append(10)
        return data
    }

    final class Frames {
        private var buffer = Data()
        private let read: () throws -> Data
        init(read: @escaping () throws -> Data) { self.read = read }
        func next() throws -> [String: Any] {
            while true {
                if let delimiter = buffer.firstIndex(of: 10) {
                    let frame = Data(buffer[..<delimiter])
                    buffer.removeSubrange(...delimiter)
                    guard frame.count <= MacAntigravityAcp.maxFrame,
                          String(data: frame, encoding: .utf8) != nil,
                          let object = try? JSONSerialization.jsonObject(with: frame) as? [String: Any],
                          object["jsonrpc"] as? String == "2.0" else { throw WireError.malformed }
                    return object
                }
                guard buffer.count <= MacAntigravityAcp.maxFrame else { throw WireError.malformed }
                let data = try read()
                guard !data.isEmpty else { throw WireError.eof }
                buffer.append(data)
                guard buffer.count <= MacAntigravityAcp.maxFrame + MacAntigravityAcp.readChunkSize else { throw WireError.malformed }
            }
        }
    }

    private static func integer(_ value: Any?, _ expected: Int) -> Bool {
        guard let n = value as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() else { return false }
        return n.doubleValue == Double(expected)
    }

    private static func reply(frames: Frames, id: Int) throws -> (MacAntigravitySessionState, [String: Any]?) {
        for _ in 0..<maxNotifications {
            let frame = try frames.next()
            if let method = frame["method"] {
                guard method is String, frame["id"] == nil else { return (.incompatible, nil) }
                continue
            }
            guard integer(frame["id"], id) else { return (.incompatible, nil) }
            if let error = frame["error"] as? [String: Any] {
                return (integer(error["code"], -32000) ? .loginRequired :
                    integer(error["code"], -32601) ? .incompatible : .unavailable, nil)
            }
            guard let result = frame["result"] as? [String: Any] else { return (.incompatible, nil) }
            return (.connected, result)
        }
        return (.incompatible, nil)
    }

    static func connect(frames: Frames, write: (Data) throws -> Void, directory: String) -> MacAntigravitySessionState {
        do {
            try write(request(id: 0, method: "initialize", params: [
                "protocolVersion": 1, "clientCapabilities": [String: Any](),
                "clientInfo": ["name": "ai-bot", "title": "AI-bot", "version": "1"]
            ]))
            let (initState, result) = try reply(frames: frames, id: 0)
            guard initState == .connected else { return initState }
            guard let result, integer(result["protocolVersion"], 1),
                  let info = result["agentInfo"] as? [String: Any],
                  info["title"] as? String == "Antigravity ACP Server" ||
                    info["name"] as? String == "Antigravity ACP Server" ||
                    info["name"] as? String == "antigravity-acp-server" else { return .incompatible }
            try write(request(id: 1, method: "session/new", params: ["cwd": directory, "mcpServers": [Any]()]))
            let (newState, session) = try reply(frames: frames, id: 1)
            guard newState == .connected else { return newState }
            // Verify the newly allocated session exists and discard the ID.
            guard let id = session?["sessionId"] as? String, id.utf8.count <= 1024,
                  !id.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return .incompatible }
            return .connected
        } catch WireError.malformed { return .incompatible }
        catch { return .unavailable }
    }

    static func observe(frames: Frames) {
        // Ignore notifications; disconnect on unrequested responses or reverse requests.
        while let frame = try? frames.next(), frame["method"] is String, frame["id"] == nil {}
    }
}
import CoreFoundation

/// Owned child only. All public state and callbacks are used from the main thread.
/// Its pipe reader runs separately and emits fixed states, never vendor output.
final class MacAntigravityAcpConnection {
    private var child: Process?
    private var writer: FileHandle?
    private(set) var state: MacAntigravitySessionState = .idle
    // Called on the owning main thread. Never advertise a successful handshake
    // after the exact owned child has already exited.
    var publicationState: MacAntigravitySessionState {
        if state == .connected || state == .connecting, child?.isRunning != true { return .disconnected }
        return state
    }
    private let changed: () -> Void
    init(changed: @escaping () -> Void) { self.changed = changed }

    static func validExecutable(_ path: String) -> Bool {
        path.hasPrefix("/") && URL(fileURLWithPath: path).lastPathComponent == "agy" &&
            FileManager.default.isExecutableFile(atPath: path)
    }
    static func validWorkspace(_ path: String) -> Bool {
        var directory: ObjCBool = false
        return path.hasPrefix("/") && FileManager.default.fileExists(atPath: path, isDirectory: &directory) && directory.boolValue
    }

    private func set(_ value: MacAntigravitySessionState) { state = value; changed() }
    func open(executable: String, directory: String) {
        guard state == .idle else { return }
        guard Self.validExecutable(executable) else { set(.missingExecutable); return }
        guard Self.validWorkspace(directory) else { set(.missingWorkspace); return }
        let process = Process(), input = Pipe(), output = Pipe()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = ["acp"]
        process.environment = ProcessInfo.processInfo.environment.merging(["AGY_CLI_DISABLE_AUTO_UPDATE":"true"]) { _, new in new }
        process.currentDirectoryURL = URL(fileURLWithPath: directory, isDirectory: true)
        process.standardInput = input; process.standardOutput = output; process.standardError = FileHandle.nullDevice
        do { try process.run() } catch { set(.unavailable); return }
        child = process; writer = input.fileHandleForWriting
        set(.connecting)
        DispatchQueue.main.asyncAfter(deadline: .now() + 12) { [weak self, weak process] in
            guard let self, let process, self.child === process, self.state == .connecting else { return }
            self.stop(.unavailable)
        }
        let reader = output.fileHandleForReading
        let handle = input.fileHandleForWriting
        DispatchQueue.global(qos: .utility).async { [weak self, weak process] in
            let frames = MacAntigravityAcp.Frames(read: { try MacAntigravityAcp.readChunk(from: reader) })
            let result = MacAntigravityAcp.connect(frames: frames, write: { try handle.write(contentsOf: $0) }, directory: directory)
            DispatchQueue.main.async { [weak self, weak process] in
                guard let self, let process, self.child === process else { return }
                if result == .connected && process.isRunning { self.set(.connected) }
                else { self.stop(result == .connected ? .disconnected : result) }
            }
            if result == .connected { MacAntigravityAcp.observe(frames: frames) }
            try? reader.close()
            DispatchQueue.main.async { [weak self, weak process] in
                guard let self, let process, self.child === process else { return }
                self.stop(.disconnected)
            }
        }
    }
    private func stop(_ result: MacAntigravitySessionState) {
        let process = child; child = nil
        try? writer?.close(); writer = nil
        if let process, process.isRunning { process.terminate() }
        set(result)
    }
    func disconnect() { stop(.disconnected) }
    deinit {
        try? writer?.close()
        if let child, child.isRunning { child.terminate() }
    }
}
