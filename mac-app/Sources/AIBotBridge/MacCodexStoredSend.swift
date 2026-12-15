import AppKit
import Darwin

// Used only for a local desktop whose legacy socket failed before connection.
// A stored turn alone never authorizes a press. Keep identity and message
// hashes in memory only, scoped to one explicit device request.
struct MacCodexStoredSend {
    struct Root {
        let turn: String, ordinal: Int64, start: Int64, status: String, end: Int64?, message: String
        let body: String
        func idle(launch: Int64, now: Int64) -> Bool {
            guard launch > 0, start >= launch, let end, end >= start, end <= now else { return false }
            return ["completed", "failed", "interrupted"].contains(status)
        }
    }
    struct Owner: Equatable {
        let launch: Int64, pid: pid_t, scope: String
    }
    struct Baseline: Equatable {
        let owner: Owner, task: String, turn: String, ordinal: Int64, start: Int64
        let previous: String, digest: String
    }
    var owner: (String) -> Owner? = { task in
        let apps = NSRunningApplication.runningApplications(withBundleIdentifier:"com.openai.codex").filter { !$0.isTerminated }
        guard apps.count == 1, let app = apps.first, let launch = app.launchDate,
              MacScreenLockObservation.shared.displayedValue == false,
              MacCodexLocalMetadata.hasWriter(task:task, home:MacCodexLocalMetadata.home),
              let scope = MacCodexReadState.local()?.scope else { return nil }
        return Owner(launch:Int64(launch.timeIntervalSince1970), pid:app.processIdentifier, scope:scope)
    }
    var read: (String, Int64?) -> Root? = { root($0, after:$1, home:MacCodexLocalMetadata.home) }
    var now: () -> Int64 = { Int64(Date().timeIntervalSince1970) }

    static func root(_ task: String, after: Int64?, home: URL) -> Root? {
        let db = home.appendingPathComponent("thread_history_1.sqlite")
        var info = stat()
        guard MacTab5Codex.id(task) == task, lstat(db.path, &info) == 0,
              info.st_mode & S_IFMT == S_IFREG, info.st_uid == getuid() else { return nil }
        // No pre-existing text is selected, including during the last recheck.
        let body = after.map { "CASE WHEN t.rollout_ordinal > \($0) THEN i.item_json END" } ?? "NULL"
        let rows = MacCodexLocalMetadata.rows(db, """
            SELECT t.turn_id,t.rollout_ordinal,t.started_at,t.status,t.completed_at,t.first_user_item_id,\(body)
            FROM (SELECT * FROM thread_turns WHERE thread_id=?1 AND root_turn_id=turn_id
                  ORDER BY rollout_ordinal DESC LIMIT 1) t
            JOIN thread_items i ON i.thread_id=t.thread_id AND i.turn_id=t.turn_id
              AND i.item_id=t.first_user_item_id AND i.item_type='userMessage'
            """, binding:task)
        guard rows.count == 1, let row = rows.first, row.count == 7,
              let turn = MacTab5Codex.id(row[0]), let n = Int64(row[1]), n >= 0,
              let start = Int64(row[2]), start > 0, MacTab5Codex.id(row[5]) != nil else { return nil }
        return Root(turn:turn, ordinal:n, start:start, status:row[3], end:Int64(row[4]), message:row[5], body:row[6])
    }

    enum Preflight {
        case ready(Baseline), busy, unavailable
    }

    func preflight(_ task: String, text: String) -> Preflight {
        guard let identity = owner(task), let root = read(task,nil) else { return .unavailable }
        let timestamp = now()
        if root.status == "inProgress", root.end == nil, identity.launch > 0,
           root.start >= identity.launch, root.start <= timestamp { return .busy }
        guard root.idle(launch:identity.launch, now:timestamp) else { return .unavailable }
        return .ready(Baseline(owner:identity, task:task, turn:root.turn, ordinal:root.ordinal, start:root.start,
                               previous:Self.digest(root.message), digest:Self.digest(MacCodexSubmissionReceipt.paragraphText(text))))
    }

    func baseline(_ task: String, text: String) -> Baseline? {
        guard case .ready(let value) = preflight(task, text:text) else { return nil }
        return value
    }
    func current(_ before: Baseline, text: String) -> Bool {
        guard let value = baseline(before.task,text:text) else { return false }
        return value == before
    }
    static func digest(_ text: String) -> String { MacTab5Protocol.sha256(Data(text.utf8)) }

    func accepted(_ before: Baseline) -> String? {
        guard owner(before.task) == before.owner, let next = read(before.task,before.ordinal),
              next.ordinal > before.ordinal, next.turn != before.turn, next.start >= before.start, next.start <= now(),
              let item = try? MacTab5Protocol.object(Data(next.body.utf8)),
              item["type"] as? String == "userMessage", item["id"] as? String == next.message,
              let content = item["content"] as? [[String:Any]], (1...16).contains(content.count) else { return nil }
        for field in ["id","clientId","clientUserMessageId","serverUserMessageId","serverClientUserMessageId"] {
            guard let raw = item[field], !(raw is NSNull) else { continue }
            guard let id = raw as? String, !id.isEmpty, id.utf8.count <= 256,
                  Self.digest(id) != before.previous else { return nil }
        }
        var body = ""
        for input in content {
            guard input["type"] as? String == "text", input["truncated"] as? Bool != true,
                  let part = input["text"] as? String, body.utf8.count + part.utf8.count <= 2000 else { return nil }
            body += part
        }
        return Self.digest(MacCodexSubmissionReceipt.paragraphText(body)) == before.digest ? next.turn : nil
    }
}
