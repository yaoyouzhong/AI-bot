import Foundation
import Darwin

enum MacAntigravitySessionState: String {
    case idle, connecting, connected, missingExecutable = "missingexecutable", missingWorkspace = "missingworkspace"
    case loginRequired = "loginrequired", incompatible, unavailable, disconnected
}

struct MacAntigravitySessionChoice {
    let id: String
    let directory: String
    let title: String?
    let updatedAt: Date?
    // Display evidence only. Never use the inferred group to open a workspace.
    var missingWorkspace: String?
    var displayWorkspace: String?
    var groupKey: String { displayWorkspace ?? missingWorkspace ?? directory }
    var groupLabel: String {
        if missingWorkspace != nil && displayWorkspace == nil {
            return UiText.language == "en" ? "Unverified project" : "项目待确认"
        }
        return URL(fileURLWithPath: displayWorkspace ?? directory).lastPathComponent
    }
    init(id:String,directory:String,title:String?,updatedAt:Date? = nil) { self.id=id;self.directory=directory;self.title=title;self.updatedAt=updatedAt }
}
struct MacAntigravitySessionList {
    let state: MacAntigravitySessionState
    let choices: [MacAntigravitySessionChoice]
    let partial: Bool
    init(_ state: MacAntigravitySessionState, _ choices: [MacAntigravitySessionChoice] = [], partial: Bool = false) {
        self.state=state;self.choices=choices;self.partial=partial
    }
}
struct MacAntigravityApprovedMessage: Equatable {
    let role: String
    let text: String
    let turn: Int
    init(role:String,text:String,turn:Int=0){self.role=role;self.text=text;self.turn=turn}
}
struct MacAntigravityApprovedPreview: Equatable {
    let title: String
    let messages: [MacAntigravityApprovedMessage]
    let filtered: Bool
    let truncated: Bool
    init(title:String,messages:[MacAntigravityApprovedMessage],filtered:Bool=false,truncated:Bool=false){
        self.title=title;self.messages=messages;self.filtered=filtered;self.truncated=truncated
    }
}
struct MacAntigravitySessionReplay: Equatable {
    let state: MacAntigravitySessionState
    let title: String?
    let messages: [MacAntigravityApprovedMessage]
    let filtered: Bool
    let truncated: Bool
    var partial: Bool {filtered || truncated}
    init(_ state: MacAntigravitySessionState, title: String? = nil, messages: [MacAntigravityApprovedMessage] = [], filtered: Bool = false, truncated:Bool=false) {
        self.state=state;self.title=title;self.messages=messages;self.filtered=filtered;self.truncated=truncated
    }
}
struct MacAntigravitySessionBatch {
    let state:MacAntigravitySessionState
    let replays:[MacAntigravitySessionReplay]
    init(_ state:MacAntigravitySessionState,_ replays:[MacAntigravitySessionReplay]=[]){self.state=state;self.replays=replays}
}
enum MacAntigravityPreviewText {
    static let titleBytes=96, projectTitleBytes=48, messageBytes=384, rawMessageBytes=8192
    static let maxSelectedSessions=4, historyMessageBytes=16*1024, historyMessages=512, historySessionBytes=512*1024
    static func safeHistory(_ raw:String?)->String? {
        guard let raw,!raw.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,raw.utf8.count<=historyMessageBytes,
              raw.rangeOfCharacter(from:CharacterSet(charactersIn:"/\\@`<>"))==nil else{return nil}
        let range=NSRange(raw.startIndex...,in:raw)
        guard sensitive.firstMatch(in:raw,range:range)==nil,opaque.firstMatch(in:raw,range:range)==nil else{return nil}
        for scalar in raw.unicodeScalars {
            let category=scalar.properties.generalCategory
            if [.control,.format,.lineSeparator,.paragraphSeparator].contains(category) && scalar.value != 10 && scalar.value != 9{return nil}
        }
        return raw
    }
    // Only for completed, tool-free desktop answers. User text and CLI
    // messages still have to pass the original whole-message policy.
    static func desktopAnswer(_ raw: String, clipped: Bool, filtered: inout Bool, truncated: inout Bool) -> String? {
        var text = raw.replacingOccurrences(of: "\r\n", with: "\n")
        if !clipped, !text.contains("~~~"), let safe = safeHistory(text) { return safe }
        var shortened = clipped
        if clipped {
            truncated = true
            guard let end = text.lastIndex(of: "\n") else { return nil }
            text = String(text[..<end])
        }
        let gap = "[…]", end = "[… 原文未完整提供]"
        var output = "", remaining = historyMessageBytes - end.utf8.count - 1
        var fence: String?, hidden = false, skipNext = false
        for line in text.components(separatedBy: "\n") {
            let trim = line.trimmingCharacters(in: .whitespaces)
            if let closing = fence {
                if trim.hasPrefix(closing) { fence = nil }
                continue
            }
            if trim.hasPrefix("```") || trim.hasPrefix("~~~") || trim.hasPrefix("-----BEGIN ") {
                fence = trim.hasPrefix("-----BEGIN ") ? "-----END " : String(trim.prefix(3))
                hidden = true; filtered = true; continue
            }
            if trim.isEmpty { continue }
            if sensitive.firstMatch(in: line, range: NSRange(line.startIndex...,in:line)) != nil {
                skipNext = [":","：","="].contains(String(trim.suffix(1)))
                filtered = true; hidden = true; continue
            }
            if skipNext { skipNext = false; filtered = true; hidden = true; continue }
            if line.utf8.count > historyMessageBytes { shortened = true; break }
            var plain = line.replacingOccurrences(of: #"\[([^\[\]\r\n]+)\]\([^()\r\n]+\)"#, with:"$1", options:.regularExpression)
            plain = plain.replacingOccurrences(of: #"`([^`\r\n]+)`"#, with:"$1", options:.regularExpression)
            if plain.contains("/") || plain.contains("\\") || plain.contains("@") {
                plain = plain.replacingOccurrences(of: #"[^\s，。；、！？（）【】]*[/\\@][^\s，。；、！？（）【】]*"#, with:gap, options:.regularExpression)
            }
            if line != plain { filtered = true }
            guard safeHistory(plain) != nil, plain.rangeOfCharacter(from:.alphanumerics) != nil else {
                hidden = true; filtered = true; continue
            }
            let part = (output.isEmpty ? "" : "\n") + (hidden ? gap + "\n" : "") + plain
            if part.utf8.count > remaining { shortened = true; break }
            remaining -= part.utf8.count
            output += part
            hidden = false
        }
        if shortened { truncated = true }
        guard !output.isEmpty else { return nil }
        if shortened || hidden { output += "\n" + (shortened ? end : gap) }
        return safeHistory(output)
    }

    private static let sensitive = try! NSRegularExpression(pattern:#"password|passphrase|secret|token|api[ _-]*key|credential|authorization|bearer|cookie|private[ _-]*key|密码|口令|密钥|令牌|凭据|授权码"#,options:.caseInsensitive)
    private static let opaque = try! NSRegularExpression(pattern:#"[A-Za-z0-9_=-]{24,}"#)
    private static let whitespace = try! NSRegularExpression(pattern:#"\s+"#)
    static func safe(_ raw:String?,limit:Int) -> String? {
        guard let raw,!raw.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,raw.utf8.count<=rawMessageBytes,
              raw.rangeOfCharacter(from:CharacterSet(charactersIn:"/\\@`<>"))==nil else{return nil}
        let range=NSRange(raw.startIndex...,in:raw)
        guard sensitive.firstMatch(in:raw,range:range)==nil,opaque.firstMatch(in:raw,range:range)==nil else{return nil}
        for scalar in raw.unicodeScalars {
            if (scalar.properties.generalCategory == .control || scalar.properties.generalCategory == .format) &&
                !CharacterSet.whitespacesAndNewlines.contains(scalar) {return nil}
        }
        let clean=whitespace.stringByReplacingMatches(in:raw,range:range,withTemplate:" ").trimmingCharacters(in:.whitespacesAndNewlines)
        guard !clean.isEmpty else{return nil}
        if clean.utf8.count<=limit{return clean}
        var output="", bytes=0
        for char in clean {let next=String(char),n=next.utf8.count;if bytes+n>limit-3{break};output+=next;bytes+=n}
        return output+"…"
    }
}

/// Explicit local ACP v1 initialization, new, list, and selected load only.
/// Never prompt, resume, route execution, offer client capabilities/MCP, or approve.
enum MacAntigravityAcp {
    static let maxFrame = 65_536
    private static let readChunkSize = 4096
    private static let maxNotifications = 64
    static let maxListChoices = 96, maxListPages=4, maxReplayFrames = 8192, maxReplayBytes = 8*1024*1024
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
        private(set) var lastFrameBytes = 0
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
                    lastFrameBytes=frame.count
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

    private static func reply(frames: Frames, id: Int, replay: (([String:Any])->Bool)? = nil) throws -> (MacAntigravitySessionState, [String: Any]?) {
        var total=0
        for _ in 0..<(replay == nil ? maxNotifications:maxReplayFrames) {
            let frame = try frames.next()
            if replay != nil {total += frames.lastFrameBytes; if total>maxReplayBytes{return (.unavailable,nil)}}
            if let method = frame["method"] {
                guard method is String, frame["id"] == nil, replay?(frame) != false else { return (.incompatible, nil) }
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

    private static func initialize(frames:Frames,write:(Data)throws->Void) throws -> (MacAntigravitySessionState,Bool,Bool) {
        try write(request(id:0,method:"initialize",params:[
            "protocolVersion":1,"clientCapabilities":[String:Any](),
            "clientInfo":["name":"ai-bot","title":"AI-bot","version":"1"]
        ]))
        let (state,result)=try reply(frames:frames,id:0)
        guard state == .connected else{return(state,false,false)}
        guard let result,integer(result["protocolVersion"],1),let info=result["agentInfo"] as? [String:Any],
              info["title"] as? String == "Antigravity ACP Server" ||
              info["name"] as? String == "Antigravity ACP Server" ||
              info["name"] as? String == "antigravity-acp-server" else{return(.incompatible,false,false)}
        let capabilities=result["agentCapabilities"] as? [String:Any]
        let list=((capabilities?["sessionCapabilities"] as? [String:Any])?["list"] as? [String:Any]) != nil
        let load=(capabilities?["loadSession"] as? NSNumber).map {CFGetTypeID($0)==CFBooleanGetTypeID() && $0.boolValue} ?? false
        return(.connected,list,load)
    }
    private static func boundedID(_ id:String?) -> Bool {
        guard let id,!id.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,id.utf8.count<=1024 else{return false}
        return id.rangeOfCharacter(from:.controlCharacters)==nil
    }
    private static func sameDirectory(_ first:String,_ second:String)->Bool {
        !second.isEmpty && first.hasPrefix("/") && second.hasPrefix("/") && !second.hasPrefix("//") &&
            first.trimmingCharacters(in:CharacterSet(charactersIn:"/")) == second.trimmingCharacters(in:CharacterSet(charactersIn:"/"))
    }
    static func connect(frames:Frames,write:(Data)throws->Void,directory:String)->MacAntigravitySessionState {
        do {
            let (state,_,_)=try initialize(frames:frames,write:write)
            guard state == .connected else{return state}
            try write(request(id:1,method:"session/new",params:["cwd":directory,"mcpServers":[Any]()]))
            let (next,session)=try reply(frames:frames,id:1)
            guard next == .connected else{return next}
            return boundedID(session?["sessionId"] as? String) ? .connected:.incompatible
        }catch WireError.malformed{return .incompatible}catch{return .unavailable}
    }
    // Unscoped ACP discovery accepts only canonical local workspaces. Never
    // take a path from the device or traverse provider storage.
    static func validLocalDirectory(_ path:String)->Bool {
        guard path.hasPrefix("/"),path != "/", !path.hasPrefix("//"), !path.hasPrefix("/Volumes/"),
              !path.hasPrefix("/net/"), !path.hasPrefix("/Network/"),
              !path.split(separator:"/").contains(where:{$0=="." || $0==".."}) else{return false}
        let url=URL(fileURLWithPath:path,isDirectory:true)
        guard let resolved=realpath(path,nil) else{return false}
        defer {free(resolved)}
        let canonical=String(cString:resolved)
        // Foundation strips the system /private prefix on /var and /tmp.
        guard canonical == path || ((path.hasPrefix("/var/") || path.hasPrefix("/tmp/")) && canonical == "/private"+path),
              let values=try? url.resourceValues(forKeys:[.isDirectoryKey,.volumeIsLocalKey]) else{return false}
        return values.isDirectory == true && values.volumeIsLocal == true
    }
    static func list(frames:Frames,write:(Data)throws->Void,directory:String?,maxPages:Int=maxListPages)->MacAntigravitySessionList {
        do{
            let (state,list,load)=try initialize(frames:frames,write:write)
            guard state == .connected else{return .init(state)}
            guard list&&load&&(1...maxListPages).contains(maxPages) else{return .init(.incompatible)}
            var choices=[MacAntigravitySessionChoice](), ids=Set<String>(), cursors=Set<String>()
            var cursor:String?,partial=false
            for page in 1...maxPages {
                var params:[String:Any]=[:]
                if let directory { params["cwd"]=directory }
                if let cursor {params["cursor"]=cursor}
                try write(request(id:page,method:"session/list",params:params))
                let (next,result)=try reply(frames:frames,id:page)
                guard next == .connected else{return .init(next)}
                guard let result,let sessions=result["sessions"] as? [Any] else{return .init(.incompatible)}
                for raw in sessions {
                    guard let row=raw as? [String:Any],let id=row["sessionId"] as? String,boundedID(id),
                          let cwd=row["cwd"] as? String,cwd.hasPrefix("/"),cwd.utf8.count<=4096,
                          cwd.rangeOfCharacter(from:.controlCharacters)==nil,
                          directory.map({sameDirectory($0,cwd)}) ?? validLocalDirectory(cwd),ids.insert(id).inserted else{partial=true;continue}
                    if let extra=row["additionalDirectories"],!(extra is NSNull) && ((extra as? [Any])?.isEmpty != true){partial=true;continue}
                    if choices.count>=maxListChoices{partial=true;break}
                    let timestamp=(row["updatedAt"] as? String).flatMap { value -> Date? in
                        guard value.utf8.count <= 64 else {return nil}
                        let iso=ISO8601DateFormatter()
                        iso.formatOptions=[.withInternetDateTime,.withFractionalSeconds]
                        if let date=iso.date(from:value){return date}
                        iso.formatOptions=[.withInternetDateTime]
                        return iso.date(from:value)
                    }
                    choices.append(.init(id:id,directory:directory ?? cwd,title:MacAntigravityPreviewText.safe(row["title"] as? String,limit:MacAntigravityPreviewText.titleBytes),updatedAt:timestamp))
                }
                cursor=nil
                if let next=result["nextCursor"],!(next is NSNull){
                    guard let value=next as? String else{return .init(.incompatible)}
                    if !value.isEmpty{
                        guard value.utf8.count<=2048,value.rangeOfCharacter(from:.controlCharacters)==nil,cursors.insert(value).inserted else{return .init(.incompatible)}
                        cursor=value
                    }
                }
                if cursor==nil{break}
                if page==maxPages||choices.count>=maxListChoices{partial=true;break}
            }
            // Sort only known official timestamps, keeping unknown entries in
            // their original slots and ties in directory order. This metadata
            // is local to the chooser and never included in wire snapshots.
            let ordered=choices.enumerated().filter{$0.element.updatedAt != nil}.sorted { a,b in
                let first=a.element.updatedAt!,second=b.element.updatedAt!
                return first == second ? a.offset<b.offset:first>second
            }.map { $0.element }
            var known=ordered.makeIterator()
            choices=choices.map { $0.updatedAt == nil ? $0:(known.next() ?? $0) }
            return .init(.connected,choices,partial:partial)
        }catch WireError.malformed{return .init(.incompatible)}catch{return .init(.unavailable)}
    }

    private final class ReplayCollector {
        let expected:String
        private var messages=[MacAntigravityApprovedMessage]()
        private var role:String?, messageID:String?
        private var finishedIDs=Set<String>()
        private var pending="",bytes=0,retainedBytes=0,dropped=false,limitDropped=false,historyFull=false
        private var sourceTurn = -1, lastRetainedTurn = -1, visibleTurn = -1
        private(set) var filtered=false
        private(set) var truncated=false
        init(expected:String){self.expected=expected}
        private func flush(){
            if let role {
                if let messageID{finishedIDs.insert(messageID)}
                if !dropped,let text=MacAntigravityPreviewText.safeHistory(pending){
                    if historyFull||messages.count>=MacAntigravityPreviewText.historyMessages||retainedBytes+bytes>MacAntigravityPreviewText.historySessionBytes{
                        truncated=true;historyFull=true
                    }else{
                        if sourceTurn != lastRetainedTurn{visibleTurn+=1;lastRetainedTurn=sourceTurn}
                        messages.append(.init(role:role,text:text,turn:visibleTurn));retainedBytes+=bytes
                    }
                }else if limitDropped{truncated=true}
                else if !pending.isEmpty||dropped{filtered=true}
            }
            role=nil;messageID=nil;pending="";bytes=0;dropped=false;limitDropped=false
        }
        func notification(_ frame:[String:Any])->Bool {
            guard frame["method"] as? String == "session/update" else{return true}
            guard let params=frame["params"] as? [String:Any],params["sessionId"] as? String == expected,
                  let update=params["update"] as? [String:Any] else{return false}
            let nextRole:String
            switch update["sessionUpdate"] as? String {
            case "user_message_chunk":nextRole="user"
            case "agent_message_chunk":nextRole="assistant"
            default:
                if let kind=update["sessionUpdate"] as? String,["tool_call","tool_call_update","agent_thought_chunk","compaction_update","compaction_summary_chunk","subagent_update"].contains(kind){filtered=true}
                return true
            }
            let id=update["messageId"] as? String
            if update["messageId"] != nil && (id == nil || !MacAntigravityAcp.boundedID(id)){return false}
            if role != nextRole || messageID != id {
                flush()
                if let id,finishedIDs.contains(id){return false}
                if nextRole == "user" || sourceTurn<0{sourceTurn+=1}
                role=nextRole;messageID=id
            }
            guard let content=update["content"] as? [String:Any],content["type"] as? String == "text",let text=content["text"] as? String else{
                dropped=true;pending="";return true
            }
            if dropped{return true}
            bytes+=text.utf8.count
            if bytes>MacAntigravityPreviewText.historyMessageBytes{dropped=true;limitDropped=true;pending="";return true}
            pending+=text;return true
        }
        func finish()->[MacAntigravityApprovedMessage]{flush();return messages}
    }
    static func load(frames:Frames,write:(Data)throws->Void,directory:String,choice:MacAntigravitySessionChoice)->MacAntigravitySessionReplay {
        let batch=loadBatch(frames:frames,write:write,directory:directory,choices:[choice])
        return batch.replays.first ?? .init(batch.state)
    }
    static func loadBatch(frames:Frames,write:(Data)throws->Void,directory:String,choices:[MacAntigravitySessionChoice])->MacAntigravitySessionBatch {
        do{
            guard (1...MacAntigravityPreviewText.maxSelectedSessions).contains(choices.count),
                  choices.allSatisfy({sameDirectory(directory,$0.directory)&&boundedID($0.id)}),
                  Set(choices.map(\.id)).count==choices.count else{return .init(.incompatible)}
            let (state,_,load)=try initialize(frames:frames,write:write)
            guard state == .connected else{return .init(state)}
            guard load else{return .init(.incompatible)}
            var replays=[MacAntigravitySessionReplay]()
            for(index,choice) in choices.enumerated(){
                let id=index+1
                try write(request(id:id,method:"session/load",params:["cwd":directory,"sessionId":choice.id,"mcpServers":[Any]()]))
                let collector=ReplayCollector(expected:choice.id)
                let (next,_)=try reply(frames:frames,id:id,replay:collector.notification)
                guard next == .connected else{return .init(next)}
                let messages=collector.finish()
                replays.append(.init(.connected,title:choice.title,messages:messages,filtered:collector.filtered,truncated:collector.truncated))
            }
            return .init(.connected,replays)
        }catch WireError.malformed{return .init(.incompatible)}catch{return .init(.unavailable)}
    }
    static func supportedVersion(_ output:String)->Bool{
        let value=output.trimmingCharacters(in:.whitespacesAndNewlines)
        guard let regex=try? NSRegularExpression(pattern:#"^(?:(?:agy|Antigravity CLI)\s+(?:version\s+)?)?v?(\d+)\.(\d+)\.(\d+)(?:\s*\([^\r\n]*\))?$"#,options:.caseInsensitive),
              let match=regex.firstMatch(in:value,range:NSRange(value.startIndex...,in:value)) else{return false}
        let version=(1...3).compactMap{index -> Int? in guard let range=Range(match.range(at:index),in:value) else{return nil};return Int(value[range])}
        return version.count==3 && !version.lexicographicallyPrecedes([1,5,28])
    }

    static func observe(frames: Frames) {
        // Ignore notifications; disconnect on unrequested responses or reverse requests.
        while let frame = try? frames.next(), frame["method"] is String, frame["id"] == nil {}
    }
}
import CoreFoundation

/// Owned child only. All public state and callbacks are used from the main thread.
/// The worker emits fixed states and the explicitly selected bounded replay only.
final class MacAntigravityAcpConnection {
    private enum Intent { case newSession, selected([MacAntigravitySessionChoice]), list, localCatalog }
    private var child: Process?
    private var writer: FileHandle?
    private var storedReplays: [MacAntigravitySessionReplay]?
    private var listCompletion: ((MacAntigravitySessionList)->Void)?
    private(set) var state: MacAntigravitySessionState = .idle
    var publicationState: MacAntigravitySessionState {
        if state == .connected, child?.isRunning != true { return .disconnected }
        return state
    }
    var replays: [MacAntigravitySessionReplay]? {publicationState == .connected ? storedReplays:nil}
    var replay: MacAntigravitySessionReplay? {replays?.first}
    private let changed: () -> Void
    private let mayRead:()->Bool
    private let cancellationLock=NSLock()
    private var cancelled=false
    private func canWrite()->Bool {
        cancellationLock.lock();defer{cancellationLock.unlock()}
        return !cancelled && mayRead()
    }
    init(mayRead:@escaping ()->Bool = {true},changed: @escaping () -> Void) {
        self.mayRead=mayRead
        self.changed=changed
    }

    static func validExecutable(_ path: String) -> Bool {
        path.hasPrefix("/") && URL(fileURLWithPath: path).lastPathComponent == "agy" &&
            FileManager.default.isExecutableFile(atPath: path)
    }
    static func validWorkspace(_ path: String) -> Bool {
        var directory: ObjCBool = false
        return path.hasPrefix("/") && FileManager.default.fileExists(atPath: path, isDirectory: &directory) && directory.boolValue
    }
    private func set(_ value: MacAntigravitySessionState) { state = value; changed() }
    private func launch(executable:String,directory:String,argument:String) throws -> (Process,FileHandle,FileHandle) {
        guard mayRead() else{throw MacAntigravityAcp.WireError.readFailed}
        let process=Process(),input=Pipe(),output=Pipe()
        process.executableURL=URL(fileURLWithPath:executable)
        process.arguments=[argument]
        process.environment=ProcessInfo.processInfo.environment.merging(["AGY_CLI_DISABLE_AUTO_UPDATE":"true"]){_,new in new}
        process.currentDirectoryURL=URL(fileURLWithPath:directory,isDirectory:true)
        process.standardInput=input;process.standardOutput=output;process.standardError=FileHandle.nullDevice
        try process.run()
        return(process,input.fileHandleForWriting,output.fileHandleForReading)
    }
    func open(executable:String,directory:String){start(executable:executable,directory:directory,intent:.newSession)}
    func openSelected(executable:String,directory:String,choice:MacAntigravitySessionChoice){
        start(executable:executable,directory:directory,intent:.selected([choice]))
    }
    func openSelected(executable:String,directory:String,choices:[MacAntigravitySessionChoice]){
        start(executable:executable,directory:directory,intent:.selected(choices))
    }
    func browse(executable:String,directory:String,completion:@escaping (MacAntigravitySessionList)->Void) {
        guard state == .idle else {completion(.init(.unavailable));return}
        listCompletion=completion
        start(executable:executable,directory:directory,intent:.list)
    }
    func browseLocalCatalog(executable:String,completion:@escaping (MacAntigravitySessionList)->Void) {
        guard state == .idle else{completion(.init(.unavailable));return}
        listCompletion=completion
        start(executable:executable,directory:FileManager.default.homeDirectoryForCurrentUser.path,intent:.localCatalog)
    }
    private func start(executable:String,directory:String,intent:Intent) {
        guard state == .idle else{return}
        guard Self.validExecutable(executable) else{finishFailure(.missingExecutable);return}
        guard Self.validWorkspace(directory) else{finishFailure(.missingWorkspace);return}
        // Official 1.5.28 fixes ACP startup automatically resuming unrelated
        // interrupted conversations. Never start ACP on older/unknown versions.
        let launched:(Process,FileHandle,FileHandle)
        do{launched=try launch(executable:executable,directory:directory,argument:"--version")}
        catch{finishFailure(.unavailable);return}
        let (version,input,reader)=launched
        child=version;writer=input;try? input.close();writer=nil
        set(.connecting)
        DispatchQueue.main.asyncAfter(deadline:.now()+3){[weak self,weak version] in
            guard let self,let version,self.child === version,self.state == .connecting else{return}
            self.finishFailure(.incompatible)
        }
        DispatchQueue.global(qos:.utility).async{[weak self,weak version] in
            var bytes=Data(),valid=true
            do{
                while true{
                    let part=try MacAntigravityAcp.readChunk(from:reader)
                    if part.isEmpty{break}
                    if bytes.count+part.count>2048{valid=false;break}
                    bytes.append(part)
                }
            }catch{valid=false}
            try? reader.close()
            if valid {version?.waitUntilExit()}
            let supported=valid && version?.isRunning == false && version?.terminationStatus == 0 &&
                String(data:bytes,encoding:.utf8).map(MacAntigravityAcp.supportedVersion)==true
            DispatchQueue.main.async{[weak self,weak version] in
                guard let self,let version,self.child === version,self.state == .connecting else{return}
                if supported{
                    self.child=nil
                    self.startACP(executable:executable,directory:directory,intent:intent)
                }else{self.finishFailure(.incompatible)}
            }
        }
    }
    private func startACP(executable:String,directory:String,intent:Intent){
        let launched:(Process,FileHandle,FileHandle)
        do{launched=try launch(executable:executable,directory:directory,argument:"acp")}
        catch{finishFailure(.unavailable);return}
        let (process,handle,reader)=launched
        child=process;writer=handle
        let seconds:Double
        if case .selected(let choices)=intent{seconds=Double(max(12,choices.count*15))}else{seconds=12}
        DispatchQueue.main.asyncAfter(deadline:.now()+seconds){[weak self,weak process] in
            guard let self,let process,self.child === process,self.state == .connecting else{return}
            self.finishFailure(.unavailable)
        }
        DispatchQueue.global(qos:.utility).async{[weak self,weak process] in
            let frames=MacAntigravityAcp.Frames(read:{try MacAntigravityAcp.readChunk(from:reader)})
            let write:(Data)throws->Void={data in
                guard self?.canWrite()==true else{throw MacAntigravityAcp.WireError.readFailed}
                try handle.write(contentsOf:data)
            }
            var replays:[MacAntigravitySessionReplay]?, list:MacAntigravitySessionList?
            let result:MacAntigravitySessionState
            switch intent{
            case .newSession:result=MacAntigravityAcp.connect(frames:frames,write:write,directory:directory)
            case .selected(let choices):
                let loaded=MacAntigravityAcp.loadBatch(frames:frames,write:write,directory:directory,choices:choices)
                replays=loaded.replays;result=loaded.state
            case .list, .localCatalog:
                let scope:String?
                if case .localCatalog=intent {scope=nil} else {scope=directory}
                let listed=MacAntigravityAcp.list(frames:frames,write:write,directory:scope)
                list=listed;result=listed.state
            }
            let selectedReplays=replays, listedSessions=list
            DispatchQueue.main.async{[weak self,weak process] in
                guard let self,let process,self.child === process else{return}
                if let listedSessions {
                    let completion=self.listCompletion;self.listCompletion=nil
                    self.stop(listedSessions.state == .connected ? .disconnected:listedSessions.state)
                    completion?(listedSessions)
                }else if result == .connected && process.isRunning{
                    self.storedReplays=selectedReplays;self.set(.connected)
                }else{self.finishFailure(result == .connected ? .disconnected:result)}
            }
            // No background history updates. A selected connection stays live
            // solely for fixed metadata; subsequent notifications are discarded.
            if result == .connected && listedSessions == nil {MacAntigravityAcp.observe(frames:frames)}
            try? reader.close()
            DispatchQueue.main.async{[weak self,weak process] in
                guard let self,let process,self.child === process else{return}
                self.finishFailure(.disconnected)
            }
        }
    }
    private func finishFailure(_ result:MacAntigravitySessionState){
        let completion=listCompletion;listCompletion=nil
        stop(result);completion?(.init(result))
    }
    private func stop(_ result: MacAntigravitySessionState) {
        cancellationLock.lock();cancelled=true;cancellationLock.unlock()
        let process = child; child = nil; storedReplays=nil
        try? writer?.close(); writer = nil
        if let process, process.isRunning { process.terminate() }
        set(result)
    }
    func disconnect() { finishFailure(.disconnected) }
    deinit {
        try? writer?.close()
        if let child, child.isRunning { child.terminate() }
    }
}
