import Foundation
import CryptoKit
import SQLite3

/// Local App metadata. Only an explicit selection can load a history.
struct MacGeminiDesktop {
    let home: URL
    private var root: URL { home.appendingPathComponent(".gemini/antigravity") }
    private var brain: URL { root.appendingPathComponent("brain") }

    struct Entry {
        var choice: MacAntigravitySessionChoice
        let url: URL, length: Int, inode: UInt64
        let state: String, busy: Bool, killed: Bool
        var active: Bool { !killed && (busy || state == "CASCADE_RUN_STATUS_RUNNING") }
        var idle: Bool { !killed && !busy && state == "CASCADE_RUN_STATUS_IDLE" }
        func matches(_ other: Self) -> Bool {
            choice.id == other.choice.id && choice.directory == other.choice.directory &&
            choice.updatedAt == other.choice.updatedAt && length == other.length && inode == other.inode
        }
    }

    private func file(_ url: URL) -> [FileAttributeKey: Any]? {
        guard let attrs = try? FileManager.default.attributesOfItem(atPath: url.path),
              attrs[.type] as? FileAttributeType == .typeRegular else { return nil }
        return attrs
    }

    // A clean WAL shutdown can leave only the main file. Never ignore a live
    // journal or accept a snapshot that changed during the read.
    private struct ClosedIndex: Equatable {
        let device: dev_t, inode: ino_t, size: off_t
        let modified: Int, modifiedNS: Int, changed: Int, changedNS: Int

        init?(_ path: String) {
            var info = stat()
            guard lstat(path, &info) == 0, info.st_mode & S_IFMT == S_IFREG,
                  info.st_uid == geteuid(), info.st_nlink == 1 else { return nil }
            device = info.st_dev
            inode = info.st_ino
            size = info.st_size
            modified = info.st_mtimespec.tv_sec
            modifiedNS = info.st_mtimespec.tv_nsec
            changed = info.st_ctimespec.tv_sec
            changedNS = info.st_ctimespec.tv_nsec
            for suffix in ["-wal", "-shm", "-journal"] {
                guard lstat(path + suffix, &info) == -1, errno == ENOENT else { return nil }
            }
        }
    }

    // Do not infer membership by enumerating brain when the primary index
    // cannot prove an entry is a non-archived root conversation.
    func entries(names: Bool, activeID: String? = nil, current: () -> Bool = { true }) -> [Entry]? {
        let path = root.appendingPathComponent("conversation_summaries.db")
        guard current(), MacAntigravityAcp.validLocalDirectory(brain.path), file(path) != nil else { return nil }
        var db: OpaquePointer?, stmt: OpaquePointer?
        defer { sqlite3_finalize(stmt); sqlite3_close(db) }
        // On macOS /var and /tmp are system aliases. Keep SQLite's no-follow
        // protection on every component, including the final database file.
        let canonical = path.path.hasPrefix("/var/") || path.path.hasPrefix("/tmp/") ? "/private" + path.path : path.path
        guard sqlite3_open_v2(canonical, &db, SQLITE_OPEN_READONLY | SQLITE_OPEN_NOFOLLOW, nil) == SQLITE_OK else { return nil }
        sqlite3_busy_timeout(db, 60)
        let labels = names ? "substr(title,1,512),substr(workspace_uris,1,8192)" : "'',''"
        // Older indexes may not have project_id. Quoted identifiers can turn
        // into string literals on SQLite, so check the schema explicitly.
        let projects = names && sqlite3_table_column_metadata(db,nil,"conversation_summaries","project_id",nil,nil,nil,nil,nil) == SQLITE_OK
        let projectColumn = projects ? "substr(project_id,1,37)" : "NULL"
        let sql = """
          SELECT conversation_id,status,not_fully_idle,killed,\(labels),\(projectColumn) FROM conversation_summaries
          WHERE nesting_depth=0 AND coalesce(parent_conversation_id,'')=''
          AND conversation_id NOT IN (SELECT conversation_id FROM conversations_fts WHERE archived=1)
          ORDER BY last_modified_time DESC LIMIT 96
          """
        var snapshot: ClosedIndex?
        let prepared = sqlite3_prepare_v2(db, sql, -1, &stmt, nil)
        if prepared != SQLITE_OK {
            // Apple's read-only SQLite cannot create missing WAL sidecars.
            // Retain normal locking for every active database and fail closed
            // on malformed schemas, busy writers or ambiguous file state.
            guard prepared == SQLITE_CANTOPEN, let stamp = ClosedIndex(canonical) else { return nil }
            sqlite3_finalize(stmt)
            stmt = nil
            sqlite3_close(db)
            db = nil
            let uri = URL(fileURLWithPath: canonical).absoluteString + "?mode=ro&immutable=1"
            let flags = SQLITE_OPEN_READONLY | SQLITE_OPEN_NOFOLLOW | SQLITE_OPEN_URI
            guard sqlite3_open_v2(uri, &db, flags, nil) == SQLITE_OK,
                  sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return nil }
            snapshot = stamp
        }
        func column(_ index: Int32) -> String {
            guard let ptr = sqlite3_column_text(stmt, index), sqlite3_column_bytes(stmt, index) <= 65536 else { return "" }
            return String(decoding: UnsafeBufferPointer(start: ptr, count: Int(sqlite3_column_bytes(stmt, index))), as: UTF8.self)
        }
        var result = [Entry](), seen = Set<UUID>()
        var live = [UUID:Set<String>]()
        var missing = [Int:UUID]()
        while current() {
            let step = sqlite3_step(stmt)
            if step == SQLITE_DONE {
                if let snapshot, ClosedIndex(canonical) != snapshot { return nil }
                for (i, project) in missing {
                    if let paths = live[project], paths.count == 1 {
                        result[i].choice.displayWorkspace = paths.first
                    }
                }
                return result
            }
            guard step == SQLITE_ROW else { return nil }
            let id = column(0)
            guard let uuid = UUID(uuidString: id), uuid.uuidString.lowercased() == id.lowercased() else { continue }
            guard seen.insert(uuid).inserted else { return nil }
            if let activeID {
                guard id == activeID else { continue }
                guard sqlite3_column_type(stmt, 2) == SQLITE_INTEGER,
                      [0, 1].contains(sqlite3_column_int(stmt, 2)) else { return nil }
            }
            let logs = brain.appendingPathComponent(id + "/.system_generated/logs")
            let url = logs.appendingPathComponent("transcript.jsonl")
            guard MacAntigravityAcp.validLocalDirectory(logs.path), let attrs = file(url),
                  let size = attrs[.size] as? Int, size > 0, let inode = attrs[.systemFileNumber] as? UInt64,
                  let modified = attrs[.modificationDate] as? Date else { continue }
            var workspace = brain.path
            var unresolved: String?
            let project = UUID(uuidString: column(6)).flatMap {
                $0.uuidString == "00000000-0000-0000-0000-000000000000" ? nil : $0
            }
            if names, let uris = try? JSONDecoder().decode([String].self, from: Data(column(5).utf8)),
               let uri = uris.first, let local = URL(string: uri), local.isFileURL, (local.host ?? "").isEmpty,
               local.query == nil, local.fragment == nil {
                if MacAntigravityAcp.validLocalDirectory(local.path) {
                    workspace = local.path
                    if let project, uris.count == 1 { live[project,default:[]].insert(workspace) }
                } else {
                    unresolved = "missing:" + (project?.uuidString ?? id)
                    if let project, uris.count == 1 { missing[result.count] = project }
                }
            }
            let title = MacAntigravityPreviewText.safe(column(4), limit: 96) ?? "Gemini"
            var choice = MacAntigravitySessionChoice(id: id, directory: workspace, title: title, updatedAt: modified)
            choice.missingWorkspace = unresolved
            result.append(Entry(choice: choice, url: url, length: size, inode: inode, state: column(1),
                                busy: sqlite3_column_type(stmt, 2) != SQLITE_INTEGER || sqlite3_column_int(stmt, 2) != 0,
                                killed: sqlite3_column_type(stmt, 3) != SQLITE_INTEGER || sqlite3_column_int(stmt, 3) != 0))
        }
        return nil
    }

    func resolve(_ choice: MacAntigravitySessionChoice, current: () -> Bool) -> Entry? {
        entries(names: true, current: current)?.first {
            $0.choice.id == choice.id && $0.choice.directory == choice.directory && $0.choice.groupKey == choice.groupKey
        }
    }

    // Read a bounded tail from a verified regular file. Ignore an uncommitted
    // final line. No path or conversation identifier comes from the wire.
    func lines(_ entry: Entry, limit: Int, current: () -> Bool, after: Selection? = nil,
               capture: ((SHA256.Digest) -> Void)? = nil, incomplete: () -> Void = {},
               visit: ([String: Any]) -> Void) -> Bool {
        guard current(), MacAntigravityAcp.validLocalDirectory(entry.url.deletingLastPathComponent().path) else { return false }
        let fd = open(entry.url.path, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        guard fd >= 0 else { return false }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        defer { try? handle.close() }
        var st = stat()
        guard fstat(fd, &st) == 0, st.st_ino == entry.inode, st.st_size == entry.length else { return false }
        let start = after?.entry.length ?? max(0, entry.length - limit)
        do {
            if let after {
                // A truncation followed by an in-place rewrite can keep the inode.
                // Require the original bounded replay bytes at the original offset.
                let count = min(start, limit)
                guard entry.inode == after.entry.inode, (1...limit).contains(entry.length - start) else { return false }
                try handle.seek(toOffset: UInt64(start - count))
                guard let old = try handle.read(upToCount:count), old.count == count,
                      SHA256.hash(data: old) == after.digest, current() else { return false }
            }
            try handle.seek(toOffset: UInt64(start))
            guard let data = try handle.read(upToCount: entry.length - start), data.count == entry.length - start else { return false }
            capture?(SHA256.hash(data:data))
            if data.last != 10 && after == nil { incomplete() }
            var offset = 0
            while let lf = data[offset...].firstIndex(of: 10) {
                guard current() else { return false }
                defer { offset = lf + 1 }
                if offset == 0 && start != 0 && after == nil { continue }
                guard (1...1_048_576).contains(lf - offset),
                      let row = (try? JSONSerialization.jsonObject(with: data[offset..<lf])) as? [String: Any] else {
                    incomplete()
                    continue
                }
                visit(row)
            }
            return current()
        } catch { return false }
    }

    static func user(_ row: [String: Any]) -> Bool {
        row["source"] as? String == "USER_EXPLICIT" && row["type"] as? String == "USER_INPUT"
    }
    static func answer(_ row: [String: Any]) -> Bool {
        row["source"] as? String == "MODEL" && row["type"] as? String == "PLANNER_RESPONSE" &&
        row["status"] as? String == "DONE" && (row["content"] as? String)?.isEmpty == false &&
        (row["tool_calls"] == nil || (row["tool_calls"] as? [Any])?.isEmpty == true)
    }
    static func content(_ row: [String: Any]) -> String? {
        guard row["truncated_fields"] == nil || (row["truncated_fields"] as? [String])?.contains("content") == false,
              let text = row["content"] as? String else { return nil }
        guard user(row) else { return answer(row) ? text : nil }
        let open = "<USER_REQUEST>", close = "</USER_REQUEST>"
        guard row["status"] as? String == "DONE", let a = text.range(of: open), let b = text.range(of: close),
              a.upperBound <= b.lowerBound, text.range(of: open, options: .backwards) == a,
              text.range(of: close, options: .backwards) == b else { return nil }
        return String(text[a.upperBound..<b.lowerBound]).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    struct Selection {
        let entry: Entry
        let preview: MacAntigravityApprovedPreview
        let lastStep: Int64?
        let digest: SHA256.Digest
    }

    func load(_ choice: MacAntigravitySessionChoice, current: () -> Bool) -> Selection? {
        guard let entry = resolve(choice, current: current) else { return nil }
        var turn = -1, visibleTurn = -1, lastTurn = -1, size = 0, filtered = false
        var truncated = entry.length > MacAntigravityAcp.maxReplayBytes
        var messages = [MacAntigravityApprovedMessage](), lastStep: Int64?
        var baselineComplete = true, digest: SHA256.Digest?
        let ok = lines(entry, limit: MacAntigravityAcp.maxReplayBytes, current: current,
                       capture: { digest = $0 }, incomplete: { baselineComplete = false }) { row in
            if let step = MacTab5Protocol.integer(row["step_index"]), step >= 0 { lastStep = max(lastStep ?? 0, step) }
            else { baselineComplete = false }
            let question = Self.user(row)
            if question { turn += 1 }
            guard turn >= 0, question || Self.answer(row) else { return }
            let clipped = row["truncated_fields"] != nil && (row["truncated_fields"] as? [String])?.contains("content") != false
            let visible = question ? MacAntigravityPreviewText.safeHistory(Self.content(row)?.replacingOccurrences(of: "\r\n", with: "\n"))
                : MacAntigravityPreviewText.desktopAnswer(row["content"] as? String ?? "", clipped: clipped,
                                                        filtered: &filtered, truncated: &truncated)
            guard let text = visible else {
                filtered = true
                if row["truncated_fields"] != nil { truncated = true }
                return
            }
            if turn != lastTurn { lastTurn = turn; visibleTurn += 1 }
            messages.append(.init(role: question ? "user" : "assistant", text: text, turn: visibleTurn))
            size += text.utf8.count
            while messages.count > MacAntigravityPreviewText.historyMessages || size > MacAntigravityPreviewText.historySessionBytes {
                truncated = true
                size -= messages.removeFirst().text.utf8.count
            }
        }
        guard ok, let digest, let fresh = resolve(choice, current: current), entry.matches(fresh), current() else { return nil }
        let first = messages.first?.turn ?? 0
        let visible = messages.map { MacAntigravityApprovedMessage(role: $0.role, text: $0.text, turn: $0.turn - first) }
        return Selection(entry: fresh, preview: .init(title: fresh.choice.title ?? "Gemini", messages: visible,
                        filtered: filtered || messages.isEmpty, truncated: truncated), lastStep: baselineComplete ? lastStep : nil, digest: digest)
    }

    func confirmed(_ target: Selection, text: String, current: () -> Bool) -> Bool {
        guard let previous = target.lastStep, let entry = resolve(target.entry.choice, current: current),
              entry.length > target.entry.length else { return false }
        var found: Bool?
        let ok = lines(entry, limit: MacAntigravityAcp.maxReplayBytes, current: current, after: target,
                       incomplete: { if found == nil { found = false } }) { row in
            guard found == nil, Self.user(row) else { return }
            guard let step = MacTab5Protocol.integer(row["step_index"]) else { found = false; return }
            guard step > previous else { found = false; return }
            found = Self.content(row)?.replacingOccurrences(of: "\r\n", with: "\n") ==
                    text.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "\r\n", with: "\n")
        }
        return ok && found == true && current()
    }
}
