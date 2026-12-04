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
    static func read(executable: () -> String?, observeOwner: (String?) -> Void) throws -> Data {
        guard let path = executable() else { observeOwner(nil); throw CocoaError(.fileNoSuchFile) }
        let deadline = Date().addingTimeInterval(12)
        return try readScoped(readOwner: {
            let rpc = MacTab5CodexRPC(executable: { path }, cloudAccountRead: true)
            defer { rpc.stop() }
            return parseOwner(try rpc.call("account/read", ["refreshToken": false], deadline: deadline))
        }, readList: { try list(path: path, deadline: deadline) }, observeOwner: observeOwner)
    }

    private static func list(path: String, deadline: Date) throws -> Data {
        let remaining = deadline.timeIntervalSinceNow
        guard remaining > 0 else { throw CocoaError(.fileReadUnknown) }
        let child = Process(), stdout = Pipe()
        child.executableURL = URL(fileURLWithPath: path)
        child.arguments = ["cloud", "list", "--json", "--limit", "20"]
        child.standardInput = FileHandle.nullDevice
        child.standardOutput = stdout
        child.standardError = FileHandle.nullDevice
        try child.run()
        let timeout = DispatchWorkItem { if child.isRunning { kill(child.processIdentifier, SIGKILL) } }
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + remaining, execute: timeout)
        defer { timeout.cancel(); if child.isRunning { kill(child.processIdentifier, SIGKILL) } }
        var data = Data()
        while let bytes = try stdout.fileHandleForReading.read(upToCount: 8192), !bytes.isEmpty {
            guard data.count + bytes.count <= 256 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            data.append(bytes)
        }
        child.waitUntilExit()
        guard child.terminationStatus == 0, Date() <= deadline else { throw CocoaError(.fileReadUnknown) }
        return data
    }
}
