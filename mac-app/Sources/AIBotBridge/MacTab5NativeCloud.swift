import Foundation

enum MacNativeCloudFailure: Error { case authentication, transport, packet }

// Read-only native Work/Cloud summaries and recent assistant progress; tags follow OpenAI codex
// rust-v0.175.0-alpha.27 cloud-client (MIT/Apache-2.0). Never activate,
// attach, control a thread, expose reasoning/tool output, or read credential files.
enum MacTab5NativeCloud {
    static let maximumBytes = 256 * 1024, maximumProgressBytes = 4096
    private static let origin = "https://codex-cloud-backend.chatgpt.com/oaiproto.codex_app_server_backend.ThreadService/"
    struct Row: Equatable {
        let id: String, title: String, state: String
        let updatedAt: Int64
    }
    private struct Credentials: CustomStringConvertible {
        let bearer: String, account: String, owner: String
        var description: String { "Cloud credentials [redacted]" }
    }

    static func read(executable: @escaping () -> String?, observeOwner: (String?) -> Void) throws -> Data {
        let deadline = Date().addingTimeInterval(12)
        let credentials: Credentials
        do { credentials = try authenticate(executable: executable, deadline: deadline) }
        catch { observeOwner(nil); throw error }
        observeOwner(credentials.owner)
        do {
            let payload = try unary("ListThreads", Data([16, 20, 24, 2, 32, 2, 40, 0, 50, 0]), credentials, deadline)
            let rows = try parseThreads(payload, now: Date()).sorted {
                if ($0.state == "pending") != ($1.state == "pending") { return $0.state == "pending" }
                return $0.updatedAt > $1.updatedAt
            }
            guard let row = rows.first else { return try JSONSerialization.data(withJSONObject: ["tasks": [Any]()]) }
            var state = row.state
            if state == "unknown" {
                do {
                    var request = try Proto.string(1, row.id); request.append(contentsOf: [24, 1, 32, 2])
                    state = try parseTurn(unary("ListTurns", request, credentials, deadline))
                } catch MacNativeCloudFailure.authentication { throw MacNativeCloudFailure.authentication }
                catch { state = "unknown" } // idle/interrupted never implies completion
            }
            let progress = try readProgress(row.id) { try unary("ListItems", $0, credentials, deadline) }
            let timestamp = ISO8601DateFormatter().string(from: Date(timeIntervalSince1970: TimeInterval(row.updatedAt)))
            var task: [String: Any] = [
                "id": row.id, "title": row.title, "status": state == "completed" ? "ready" : state,
                "updated_at": timestamp, "environment_label": "Codex Cloud"
            ]
            if let progress { task["progress"] = progress }
            return try JSONSerialization.data(withJSONObject: ["tasks": [task]])
        } catch MacNativeCloudFailure.authentication {
            observeOwner(nil); throw MacNativeCloudFailure.authentication
        }
    }

    static func parseThreads(_ payload: Data, now: Date) throws -> [Row] {
        var result: [Row] = [], ids = Set<String>()
        for raw in try Proto.rows(payload, limit: 20) {
            let fields = try Proto.read(raw), id = try Proto.text(fields, 14)
            guard UUID(uuidString: id) != nil, ids.insert(id).inserted else { throw MacNativeCloudFailure.packet }
            let ephemeral = try Proto.number(fields, 9, optional: true)
            guard ephemeral <= 1 else { throw MacNativeCloudFailure.packet }
            if ephemeral == 1 { continue }
            let stamp = try Proto.number(fields, 32)
            guard stamp > 0, stamp <= UInt64(Int64.max) else { throw MacNativeCloudFailure.packet }
            let updated = Int64(stamp)
            guard updated <= Int64(now.timeIntervalSince1970) + 300 else { continue }
            let statuses = try Proto.read(Proto.bytes(fields, 29))
            guard statuses.count == 1, let status = statuses.first, status.kind == 2,
                  (1...4).contains(status.tag) else { throw MacNativeCloudFailure.packet }
            let state = status.tag == 4 ? "pending" : status.tag == 3 ? "error" : "unknown"
            guard state == "pending" || Int64(now.timeIntervalSince1970) - updated <= 900 else { continue }
            result.append(Row(id: id, title: try Proto.text(fields, 17, optional: true), state: state, updatedAt: updated))
        }
        return result
    }

    static func parseTurn(_ payload: Data) throws -> String {
        let rows = try Proto.rows(payload, limit: 1)
        guard let row = rows.first else { return "unknown" }
        let fields = try Proto.read(row)
        guard UUID(uuidString: try Proto.text(fields, 4)) != nil else { throw MacNativeCloudFailure.packet }
        switch try Proto.number(fields, 8) {
        case 1: return "completed"
        case 3: return "error"
        default: return "unknown"
        }
    }

    struct ProgressMessage: CustomStringConvertible {
        let key: String, text: String
        var description: String { "Cloud progress [redacted]" }
    }
    struct ProgressPage {
        let messages: [ProgressMessage]
        let nextCursor: String?
    }

    // Stored snapshots only. Limit both rows and pages, and retain valid
    // metadata when optional progress cannot be read.
    static func readProgress(_ threadID: String, fetch: (Data) throws -> Data) throws -> String? {
        do {
            guard UUID(uuidString: threadID) != nil else { throw MacNativeCloudFailure.packet }
            var messages: [ProgressMessage] = [], seen = Set<String>(), cursor: String?
            for _ in 0..<2 {
                var request = try Proto.string(1, threadID)
                if let cursor { request.append(try Proto.string(3, cursor)) }
                request.append(contentsOf: [32, 8, 40, 2]) // limit=8, descending; default access
                let page = try parseProgressPage(fetch(request))
                for message in page.messages where seen.insert(message.key).inserted {
                    messages.append(message)
                    if messages.count == 2 { break }
                }
                if messages.count == 2 || page.nextCursor == nil { break }
                cursor = page.nextCursor
            }
            guard !messages.isEmpty else { return nil }
            // Reverse server order and reserve room for the newest message.
            let budget = (maximumProgressBytes - (messages.count - 1) * 2) / messages.count
            return cleanProgress(messages.reversed().compactMap { cleanProgress($0.text, maximumBytes: budget) }
                .joined(separator: "\n\n"))
        } catch MacNativeCloudFailure.authentication { throw MacNativeCloudFailure.authentication }
        catch { return nil }
    }

    static func parseProgressPage(_ payload: Data) throws -> ProgressPage {
        let page = try Proto.read(payload), cursor = try Proto.text(page, 2, optional: true)
        guard cursor.utf8.count <= 1024 else { throw MacNativeCloudFailure.packet }
        var messages: [ProgressMessage] = []
        for raw in try Proto.rows(payload, limit: 8) {
            let entry = try Proto.read(raw), itemFields = try Proto.read(Proto.bytes(entry, 2))
            let variants = itemFields.filter { (1...19).contains($0.tag) }
            guard variants.count <= 1, variants.allSatisfy({ $0.kind == 2 }),
                  variants.isEmpty || itemFields.count == 1 else { throw MacNativeCloudFailure.packet }
            guard let item = variants.first, item.tag == 3 else { continue }
            // Other item variants need neither identity nor content decoding.
            let turn = try Proto.text(entry, 1, optional: true)
            guard turn.isEmpty || UUID(uuidString: turn) != nil else { throw MacNativeCloudFailure.packet }
            let agent = try Proto.read(item.data), id = try Proto.text(agent, 2)
            guard !id.isEmpty, id.utf8.count <= 512 else { throw MacNativeCloudFailure.packet }
            if let text = cleanProgress(try Proto.text(agent, 6)) {
                messages.append(ProgressMessage(key: id, text: text))
            }
        }
        return ProgressPage(messages: messages, nextCursor: cursor.isEmpty ? nil : cursor)
    }

    static func cleanProgress(_ value: String, maximumBytes: Int = maximumProgressBytes) -> String? {
        let normalized = value.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        let clean = normalized.unicodeScalars.map {
            CharacterSet.controlCharacters.contains($0) && $0.value != 9 && $0.value != 10 ? " " : String($0)
        }.joined().trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty else { return nil }
        if clean.utf8.count <= maximumBytes { return clean }
        var result = "", count = 0
        for scalar in clean.unicodeScalars {
            let text = String(scalar), length = text.utf8.count
            if count + length > maximumBytes - 3 { break }
            result += text; count += length
        }
        return result.trimmingCharacters(in: .whitespacesAndNewlines) + "\u{2026}"
    }

    private static func authenticate(executable: @escaping () -> String?, deadline: Date) throws -> Credentials {
        // This separate reader has only authentication methods. The local
        // history reader's allowlist and device control paths stay separate.
        let rpc = MacTab5CodexRPC(executable: executable, cloudAuthentication: true)
        defer { rpc.stop() }
        func account() throws -> (account: String, owner: String) {
            let result = try rpc.call("account/read", ["refreshToken": false], deadline: deadline)
            guard (result["account"] as? [String: Any])?["type"] as? String == "chatgpt",
                  let user = result["userId"] as? String, !user.isEmpty, user.utf8.count <= 256,
                  let routing = result["workspaceRouting"] as? [String: Any],
                  let id = routing["chatgptAccountId"] as? String, safe(id, maximum: 128) else {
                throw MacNativeCloudFailure.authentication
            }
            return (id, user + "/" + id)
        }
        let before = try account()
        let auth = try rpc.call("getAuthStatus", ["includeToken": true, "refreshToken": false], deadline: deadline)
        let after = try account()
        guard before.owner == after.owner, auth["authMethod"] as? String == "chatgpt",
              let bearer = auth["authToken"] as? String, safe(bearer, maximum: 20_000, dot: true) else {
            throw MacNativeCloudFailure.authentication
        }
        return Credentials(bearer: bearer, account: after.account, owner: after.owner)
    }
    private static func safe(_ value: String, maximum: Int, dot: Bool = false) -> Bool {
        !value.isEmpty && value.utf8.count <= maximum && value.utf8.allSatisfy {
            (65...90).contains($0) || (97...122).contains($0) || (48...57).contains($0) ||
            $0 == 45 || $0 == 95 || dot && $0 == 46
        }
    }

    // Foundation does not expose HTTP/2 gRPC trailers consistently on supported
    // macOS versions. System curl verifies TLS/HTTP2 and exposes trailers. Only
    // the public protobuf request is temporary; credentials go through stdin,
    // never arguments, files, diagnostics or the TAB5 wire.
    static func validateStatus(_ codes: [String]) throws {
        if codes.contains("16") || codes.contains("7") { throw MacNativeCloudFailure.authentication }
        guard codes == ["0"] else { throw MacNativeCloudFailure.transport }
    }

    private static func unary(_ method: String, _ payload: Data, _ credentials: Credentials, _ deadline: Date) throws -> Data {
        guard ["ListThreads", "ListTurns", "ListItems"].contains(method), deadline > Date() else { throw MacNativeCloudFailure.transport }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("aibot-cloud-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false,
                                                attributes: [.posixPermissions: 0o700])
        defer { try? FileManager.default.removeItem(at: folder) }
        let request = folder.appendingPathComponent("request.pb")
        var frame = Data([0]); var length = UInt32(payload.count).bigEndian
        withUnsafeBytes(of: &length) { frame.append(contentsOf: $0) }; frame.append(payload)
        guard FileManager.default.createFile(atPath: request.path, contents: frame,
                                             attributes: [.posixPermissions: 0o600]) else { throw MacNativeCloudFailure.transport }
        let child = Process(), input = Pipe(), output = Pipe()
        child.executableURL = URL(fileURLWithPath: "/usr/bin/curl")
        child.arguments = ["--disable", "--http2", "--silent", "--show-error", "--include", "--suppress-connect-headers",
                           "--max-time", String(max(0.1, deadline.timeIntervalSinceNow)),
                           "--max-filesize", String(maximumBytes + 5), "--proto", "=https", "--max-redirs", "0",
                           "--request", "POST", "--header", "Content-Type: application/grpc",
                           "--header", "TE: trailers", "--header", "grpc-accept-encoding: identity",
                           "--header", "Expect:", "--config", "-", "--data-binary", "@" + request.path, origin + method]
        child.standardInput = input; child.standardOutput = output; child.standardError = FileHandle.nullDevice
        try child.run()
        let timeout = DispatchWorkItem { if child.isRunning { child.terminate() } }
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + max(0.1, deadline.timeIntervalSinceNow), execute: timeout)
        defer { timeout.cancel(); if child.isRunning { child.terminate() } }
        let headers = "header = \"Authorization: Bearer \(credentials.bearer)\"\nheader = \"ChatGPT-Account-Id: \(credentials.account)\"\n"
        try input.fileHandleForWriting.write(contentsOf: Data(headers.utf8)); try input.fileHandleForWriting.close()
        var bytes = Data()
        while let chunk = try output.fileHandleForReading.read(upToCount: 8192), !chunk.isEmpty {
            guard bytes.count + chunk.count <= maximumBytes + 32 * 1024 else { throw MacNativeCloudFailure.packet }
            bytes.append(chunk)
        }
        child.waitUntilExit()
        guard child.terminationStatus == 0, deadline > Date() else { throw MacNativeCloudFailure.transport }
        return try unframeHTTP(bytes)
    }

    static func unframeHTTP(_ bytes: Data) throws -> Data {
        guard bytes.count <= maximumBytes + 32 * 1024,
              let split = bytes.range(of: Data("\r\n\r\n".utf8)), split.lowerBound <= 16 * 1024,
              let header = String(data: bytes[..<split.lowerBound], encoding: .utf8) else { throw MacNativeCloudFailure.packet }
        let lines = header.components(separatedBy: "\r\n")
        let status = lines.first?.trimmingCharacters(in: .whitespaces)
        if status == "HTTP/2 401" || status == "HTTP/2 403" { throw MacNativeCloudFailure.authentication }
        guard status == "HTTP/2 200" else { throw MacNativeCloudFailure.transport }
        func values(_ lines: [String], _ key: String) -> [String] {
            lines.compactMap { line in
                guard let colon = line.firstIndex(of: ":"), line[..<colon].lowercased() == key else { return nil }
                return line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
            }
        }
        let headerCodes = values(lines, "grpc-status")
        if headerCodes.contains("16") || headerCodes.contains("7") { throw MacNativeCloudFailure.authentication }
        let types = values(lines, "content-type")
        guard types.count == 1,
              let media = types.first?.split(separator: ";", maxSplits: 1, omittingEmptySubsequences: false).first,
              ["application/grpc", "application/grpc+proto"].contains(media.trimmingCharacters(in: .whitespaces).lowercased()) else {
            throw MacNativeCloudFailure.transport
        }
        let body = Data(bytes[split.upperBound...])
        if body.first != 0 {
            if let trailer = String(data: body, encoding: .utf8),
               trailer.utf8.allSatisfy({ $0 == 9 || $0 == 10 || $0 == 13 || (32...126).contains($0) }) {
                try validateStatus(headerCodes + values(trailer.components(separatedBy: "\r\n"), "grpc-status"))
            }
            throw MacNativeCloudFailure.packet
        }
        guard body.count >= 5 else { throw MacNativeCloudFailure.packet }
        let length = body[1..<5].reduce(0) { ($0 << 8) | Int($1) }
        guard length <= maximumBytes, length <= body.count - 5,
              let trailer = String(data: body[(5 + length)...], encoding: .utf8) else { throw MacNativeCloudFailure.packet }
        guard trailer.utf8.allSatisfy({ $0 == 9 || $0 == 10 || $0 == 13 || (32...126).contains($0) }),
              trailer.components(separatedBy: "\r\n").allSatisfy({ $0.isEmpty || $0.contains(":") }) else {
            throw MacNativeCloudFailure.packet
        }
        let codes = values(lines + trailer.components(separatedBy: "\r\n"), "grpc-status")
        try validateStatus(codes)
        return Data(body[5..<(5 + length)])
    }

    enum Proto {
        struct Field {
            let tag: Int, kind: Int
            let value: UInt64
            let data: Data
        }
        static func read(_ data: Data) throws -> [Field] {
            guard data.count <= maximumBytes else { throw MacNativeCloudFailure.packet }
            let bytes = [UInt8](data); var offset = 0
            func varint() throws -> UInt64 {
                var value: UInt64 = 0
                for shift in stride(from: 0, through: 63, by: 7) {
                    guard offset < bytes.count else { throw MacNativeCloudFailure.packet }
                    let b = bytes[offset]; offset += 1
                    guard shift != 63 || b <= 1 else { throw MacNativeCloudFailure.packet }
                    value |= UInt64(b & 127) << shift
                    if b < 128 { return value }
                }
                throw MacNativeCloudFailure.packet
            }
            var result: [Field] = []
            while offset < bytes.count {
                guard result.count < 2048 else { throw MacNativeCloudFailure.packet }
                let key = try varint(), rawTag = key >> 3, kind = Int(key & 7)
                guard rawTag > 0, rawTag <= 0x1fffffff else { throw MacNativeCloudFailure.packet }
                let tag = Int(rawTag)
                if kind == 0 { result.append(Field(tag: tag, kind: kind, value: try varint(), data: Data())); continue }
                let length: UInt64
                switch kind {
                case 1: length = 8
                case 2: length = try varint()
                case 5: length = 4
                default: throw MacNativeCloudFailure.packet
                }
                guard length <= UInt64(bytes.count - offset) else { throw MacNativeCloudFailure.packet }
                let end = offset + Int(length)
                result.append(Field(tag: tag, kind: kind, value: 0, data: Data(bytes[offset..<end]))); offset = end
            }
            return result
        }
        private static func one(_ fields: [Field], _ tag: Int, _ kind: Int, _ optional: Bool) throws -> Field? {
            let found = fields.filter { $0.tag == tag }
            if optional && found.isEmpty { return nil }
            guard found.count == 1, found[0].kind == kind else { throw MacNativeCloudFailure.packet }
            return found[0]
        }
        static func bytes(_ fields: [Field], _ tag: Int) throws -> Data { try one(fields, tag, 2, false)!.data }
        static func number(_ fields: [Field], _ tag: Int, optional: Bool = false) throws -> UInt64 { try one(fields, tag, 0, optional)?.value ?? 0 }
        static func text(_ fields: [Field], _ tag: Int, optional: Bool = false) throws -> String {
            guard let value = try one(fields, tag, 2, optional) else { return "" }
            guard let text = String(data: value.data, encoding: .utf8) else { throw MacNativeCloudFailure.packet }
            return text
        }
        static func rows(_ payload: Data, limit: Int) throws -> [Data] {
            let fields = try read(bytes(read(payload), 1))
            guard fields.allSatisfy({ $0.tag != 1 || $0.kind == 2 }) else { throw MacNativeCloudFailure.packet }
            let rows = fields.filter { $0.tag == 1 }.map(\.data)
            guard rows.count <= limit else { throw MacNativeCloudFailure.packet }
            return rows
        }
        static func string(_ tag: Int, _ value: String) throws -> Data {
            let text = Data(value.utf8)
            guard [1, 3].contains(tag), text.count <= (tag == 1 ? 127 : 1024) else { throw MacNativeCloudFailure.packet }
            var result = Data([UInt8((tag << 3) | 2)]), length = UInt32(text.count)
            repeat { result.append(UInt8(length & 127) | (length > 127 ? 128 : 0)); length >>= 7 } while length != 0
            result.append(text); return result
        }
    }
}
