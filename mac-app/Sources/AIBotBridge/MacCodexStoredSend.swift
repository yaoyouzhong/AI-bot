import AppKit
import Darwin

// Used only for a local desktop whose legacy socket failed before connection.
// A stored turn alone never authorizes a press. Keep identity and message
// hashes in memory only, scoped to one explicit device request.
struct MacCodexStoredSend {
    struct Root {
        let turn: String, ordinal: Int64, start: Int64, status: String, end: Int64?, message: String
        let body: String
        func ended(now: Int64) -> Bool {
            guard start > 0, let end, end >= start, end <= now else { return false }
            return ["completed", "failed", "interrupted"].contains(status)
        }
    }
    struct Owner: Equatable {
        let launch: Int64, pid: pid_t, scope: String
    }
    struct Baseline: Equatable {
        let owner: Owner, task: String, turn: String, ordinal: Int64, start: Int64
        let previous: String, digest: String
        struct Marker: Equatable { let ordinal: Int64, digest: String }
        var appendAfter: Marker? = nil
        var reopenedEditor: String? = nil
    }
    var owner: (String) -> Owner? = { task in
        let apps = NSRunningApplication.runningApplications(withBundleIdentifier:"com.openai.codex").filter { !$0.isTerminated }
        guard apps.count == 1, let app = apps.first, let launch = app.launchDate,
              MacScreenLockObservation.shared.localInteraction == .available,
              let scope = MacCodexReadState.local()?.scope else { return nil }
        return Owner(launch:Int64(launch.timeIntervalSince1970), pid:app.processIdentifier, scope:scope)
    }
    var hasWriter: (String) -> Bool = { MacCodexLocalMetadata.hasWriter(task:$0, home:MacCodexLocalMetadata.home) }
    var read: (String, Int64?) -> Root? = { root($0, after:$1, home:MacCodexLocalMetadata.home) }
    var now: () -> Int64 = { Int64(Date().timeIntervalSince1970) }

    static func root(_ task: String, after: Int64?, home: URL) -> Root? {
        let db = home.appendingPathComponent("thread_history_1.sqlite")
        var info = stat()
        guard MacTab5Codex.id(task) == task, lstat(db.path, &info) == 0,
              info.st_mode & S_IFMT == S_IFREG, info.st_uid == getuid() else { return nil }
        // No pre-existing text is selected, including during the last recheck.
        let body = after.map { "CASE WHEN t.rollout_ordinal > \($0) THEN i.item_json END" } ?? "NULL"
        // A later matching retry must never stand in for the first successor.
        let order = after.map { "AND rollout_ordinal > \($0) ORDER BY rollout_ordinal ASC" }
            ?? "ORDER BY rollout_ordinal DESC"
        let rows = MacCodexLocalMetadata.rows(db, """
            SELECT t.turn_id,t.rollout_ordinal,t.started_at,t.status,t.completed_at,t.first_user_item_id,\(body)
            FROM (SELECT * FROM thread_turns WHERE thread_id=?1 AND root_turn_id=turn_id
                  \(order) LIMIT 1) t
            JOIN thread_items i ON i.thread_id=t.thread_id AND i.turn_id=t.turn_id
              AND i.item_id=t.first_user_item_id AND i.item_type='userMessage'
            """, binding:task)
        guard rows.count == 1, let row = rows.first, row.count == 7,
              let turn = MacTab5Codex.id(row[0]), let n = Int64(row[1]), n >= 0,
              let start = Int64(row[2]), start > 0, MacTab5Codex.id(row[5]) != nil else { return nil }
        return Root(turn:turn, ordinal:n, start:start, status:row[3], end:Int64(row[4]), message:row[5], body:row[6])
    }

    // An in-turn steer adds a user item, not necessarily a new root. Read
    // only its ordinal before dispatch and at most one new body afterwards.
    var userItem: (String, String, Int64?) -> (ordinal: Int64, id: String, body: String)? = {
        latestUser($0, turn:$1, after:$2, home:MacCodexLocalMetadata.home)
    }
    static func latestUser(_ task: String, turn: String, after: Int64?, home: URL)
        -> (ordinal: Int64, id: String, body: String)? {
        guard MacTab5Codex.id(task) == task, MacTab5Codex.id(turn) == turn else { return nil }
        let body = after.map { "CASE WHEN rollout_ordinal > \($0) THEN item_json END" } ?? "NULL"
        let rows = MacCodexLocalMetadata.rows(home.appendingPathComponent("thread_history_1.sqlite"), """
            SELECT rollout_ordinal,item_id,\(body) FROM thread_items
            WHERE thread_id=?1 AND turn_id='\(turn)' AND item_type='userMessage'
            ORDER BY rollout_ordinal DESC LIMIT 1
            """, binding:task)
        guard let row = rows.first, row.count == 3, let ordinal = Int64(row[0]), ordinal >= 0,
              MacTab5Codex.id(row[1]) != nil else { return nil }
        return (ordinal,row[1],row[2])
    }

    enum Preflight {
        case ready(Baseline), busy(Baseline), unavailable
    }

    func preflight(_ task: String, text: String, reopenedEditor: () -> String? = { nil }) -> Preflight {
        guard let identity = owner(task), let root = read(task,nil) else { return .unavailable }
        let timestamp = now()
        var value = Baseline(owner:identity, task:task, turn:root.turn, ordinal:root.ordinal, start:root.start,
                             previous:Self.digest(root.message), digest:Self.digest(MacCodexSubmissionReceipt.paragraphText(text)))
        guard identity.launch > 0, identity.launch <= timestamp else { return .unavailable }
        // A prior process cannot still own this turn. Only an explicitly
        // finished root and a live, bound Send action can reopen it.
        if root.start < identity.launch {
            guard root.ended(now:identity.launch), let editor = reopenedEditor() else { return .unavailable }
            value.reopenedEditor = editor
            return .ready(value)
        }
        guard hasWriter(task), root.start <= timestamp else { return .unavailable }
        if root.status == "inProgress", root.end == nil { return .busy(value) }
        return root.ended(now:timestamp) ? .ready(value) : .unavailable
    }

    func appendBaseline(_ value: Baseline) -> Baseline? {
        guard let item = userItem(value.task,value.turn,nil) else { return nil }
        var result = value
        result.appendAfter = .init(ordinal:item.ordinal, digest:Self.digest(item.id))
        return result
    }

    func baseline(_ task: String, text: String) -> Baseline? {
        guard case .ready(let value) = preflight(task, text:text) else { return nil }
        return value
    }
    func current(_ before: Baseline, text: String, reopenedEditor: () -> String? = { nil }) -> Bool {
        if before.appendAfter != nil {
            guard case .busy(let value) = preflight(before.task,text:text) else { return false }
            return appendBaseline(value) == before
        }
        guard case .ready(let value) = preflight(before.task,text:text,reopenedEditor:reopenedEditor) else { return false }
        return value == before
    }
    static func digest(_ text: String) -> String { MacTab5Protocol.sha256(Data(text.utf8)) }

    func accepted(_ before: Baseline, queued: () -> Bool = { false }) -> String? {
        if let after = before.appendAfter {
            guard hasWriter(before.task), owner(before.task) == before.owner, let root = read(before.task,nil),
                  root.turn == before.turn, root.ordinal == before.ordinal, root.start == before.start,
                  Self.digest(root.message) == before.previous else { return nil }
            guard let next = userItem(before.task,before.turn,after.ordinal) else { return nil }
            if next.ordinal > after.ordinal {
                guard match(before, id:next.id, body:next.body) else { return nil }
            } else {
                guard next.ordinal == after.ordinal, Self.digest(next.id) == after.digest, queued() else { return nil }
            }
            guard hasWriter(before.task), owner(before.task) == before.owner, let check = read(before.task,nil),
                  check.turn == before.turn, check.ordinal == before.ordinal, check.start == before.start else { return nil }
            return before.turn
        }
        guard owner(before.task) == before.owner, before.reopenedEditor != nil || hasWriter(before.task),
              let next = read(before.task,before.ordinal), next.start >= before.owner.launch,
              next.ordinal > before.ordinal, next.turn != before.turn, next.start >= before.start, next.start <= now() else { return nil }
        guard match(before, id:next.message, body:next.body), owner(before.task) == before.owner else { return nil }
        return next.turn
    }

    private func match(_ before: Baseline, id: String, body raw: String) -> Bool {
        guard Self.digest(id) != before.previous,
              let item = try? MacTab5Protocol.object(Data(raw.utf8)),
              item["type"] as? String == "userMessage", item["id"] as? String == id,
              let content = item["content"] as? [[String:Any]], (1...16).contains(content.count) else { return false }
        for field in ["id","clientId","clientUserMessageId","serverUserMessageId","serverClientUserMessageId"] {
            guard let raw = item[field], !(raw is NSNull) else { continue }
            guard let id = raw as? String, !id.isEmpty, id.utf8.count <= 256,
                  Self.digest(id) != before.previous, Self.digest(id) != before.appendAfter?.digest else { return false }
        }
        var body = ""
        for input in content {
            guard input["type"] as? String == "text", input["truncated"] as? Bool != true,
                  let part = input["text"] as? String, body.utf8.count + part.utf8.count <= 2000 else { return false }
            body += part
        }
        return Self.digest(MacCodexSubmissionReceipt.paragraphText(body)) == before.digest
    }
}
