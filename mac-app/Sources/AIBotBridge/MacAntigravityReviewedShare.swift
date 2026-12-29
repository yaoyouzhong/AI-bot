import Foundation

/// Pure in-memory consent for locally reviewed immutable histories. Binding is
/// supplied by the independently authenticated current pair, not the requester.
final class MacAntigravityReviewedShare<Binding: Equatable> {
    static var protocolVersion: Int { 2 }
    static var maximumSessions: Int { 4 }
    static var maximumTitleBytes: Int { 96 }
    static var maximumMessages: Int { 512 }
    static var maximumMessageBytes: Int { 16 * 1024 }
    static var maximumHistoryBytes: Int { 512 * 1024 }
    static var maximumShareBytes: Int { 2 * 1024 * 1024 }
    static var maximumFragmentBytes: Int { 768 }
    static var maximumFragmentsPerPage: Int { 4 }
    static var maximumParts: Int { 40 }
    static var maximumPages: Int { 2048 }
    static var maximumResponseBytes: Int { 4096 }
    static var maximumAge: TimeInterval { 3 }
    private static var fragmentEscapeLimit: Int { 3000 }

    struct ListEntry {
        var countsKnown = true
        let id: String
        let snapshot: String
        let title: String
        let messageCount: Int
        let turnCount: Int
        let pageCount: Int
        let filtered: Bool
        let truncated: Bool
    }
    struct Project { let id: String; let title: String }
    struct Catalog { let share: String; let sessions: [ListEntry]; let project: Project?; let menu: [MacAntigravityBrowser.Row]? }
    struct HistoryEntry { let role: String; let text: String; let message: Int; let part: Int; let parts: Int }
    struct History { let share: String; let id: String; let snapshot: String; let turn:Int; let turnCount:Int; let page: Int; let pageCount: Int; let entries: [HistoryEntry] }
    private struct Frozen {
        let title: String
        let messageCount: Int
        let filtered: Bool
        let truncated: Bool
        let pageCount:Int
        let turns: [[[HistoryEntry]]]
    }
    private struct Entry { let id: String; let snapshot: String; let preview: Frozen }
    private let lock = NSLock()
    private var owner: AnyObject?, binding: Binding?, share: String?
    private var entries: [Entry] = []
    // Metadata belongs to one page. No provider IDs, paths or unloaded
    // histories are retained here. The epoch fences queued HTTP deliveries
    // even when the page share itself survives a change of selection.
    private var metadata: [ListEntry]?
    private var menu: [MacAntigravityBrowser.Row]?
    private var loading: String?
    private var epoch = UUID()
    func deliveryEpoch() -> UUID {lock.lock();defer{lock.unlock()};return epoch}
    private var project: Project?
    private var observedAt: TimeInterval = -.infinity
    private var notBeforeIssuedAt: Int64 = 0

    private static func validText(_ text: String, maximum: Int, title: Bool) -> Bool {
        guard !text.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty, text.utf8.count <= maximum else { return false }
        // Require the exact text already locally reviewed, never normalize or
        // trim it at the transport boundary.
        return title ? MacAntigravityPreviewText.safe(text,limit:maximum) == text
                     : MacAntigravityPreviewText.safeHistory(text) == text
    }
    private static func escapedUnit(_ unit:UInt16)->Int {
        (32...126).contains(unit) && ![34,92,60,62,38,39,43,96].contains(unit) ? 1 : 6
    }
    // Common conservative bound for Windows default JSON's UTF-16 escaping.
    private static func escapedBytes(_ value: String) -> Int { value.utf16.reduce(0) { $0 + escapedUnit($1) } }

    private static func fragments(_ text:String)->[String] {
        var output:[String]=[], builder=""
        var bytes=0, escaped=0
        for scalar in text.unicodeScalars {
            let value=String(scalar)
            let count=value.utf8.count
            let cost=escapedBytes(value)
            if !builder.isEmpty && (bytes+count>maximumFragmentBytes || escaped+cost>fragmentEscapeLimit) {
                output.append(builder);builder="";bytes=0;escaped=0
            }
            builder.unicodeScalars.append(scalar);bytes+=count;escaped+=cost
        }
        if !builder.isEmpty { output.append(builder) }
        return output
    }
    private static func build(_ source:[MacAntigravityApprovedPreview], projectTitle:String? = nil, allowEmpty:Bool = false)->[Frozen]? {
        guard (1...maximumSessions).contains(source.count) else { return nil }
        if let projectTitle, !validText(projectTitle,maximum:MacAntigravityPreviewText.projectTitleBytes,title:true) { return nil }
        var copies:[Frozen]=[], catalogSize=512+(projectTitle.map { 128+escapedBytes($0) } ?? 0), shareBytes=0
        for preview in source {
            guard validText(preview.title,maximum:maximumTitleBytes,title:true),
                  preview.messages.count<=maximumMessages,
                  allowEmpty || !preview.messages.isEmpty || preview.filtered || preview.truncated else { return nil }
            catalogSize += 256 + escapedBytes(preview.title)
            guard catalogSize<=maximumResponseBytes else { return nil }
            var historyBytes=0, pageSize=512, totalPages=0, currentTurn = -1
            var turns:[[[HistoryEntry]]]=[], pages:[[HistoryEntry]]=[], page:[HistoryEntry]=[]
            func flushPage(){pages.append(page);page=[];pageSize=512;totalPages+=1}
            func flushTurn(){
                if !page.isEmpty {flushPage()}
                if !pages.isEmpty {turns.append(pages)}
                pages=[]
            }
            for (index,message) in preview.messages.enumerated() {
                guard ["user","assistant"].contains(message.role),
                      validText(message.text,maximum:maximumMessageBytes,title:false),
                      message.turn>=0,message.turn<maximumMessages,
                      message.turn>=currentTurn,message.turn<=currentTurn+1,
                      message.role != "user" || message.turn != currentTurn else { return nil }
                // Source turn boundaries survive omitted user text; never
                // infer a new turn from adjacent retained roles.
                if message.turn != currentTurn {flushTurn();currentTurn=message.turn}
                let count=message.text.utf8.count
                historyBytes+=count;shareBytes+=count
                guard historyBytes<=maximumHistoryBytes,shareBytes<=maximumShareBytes else { return nil }
                let parts=fragments(message.text)
                guard (1...maximumParts).contains(parts.count) else { return nil }
                for (part,text) in parts.enumerated() {
                    let size=128+escapedBytes(text)
                    guard size+512<=maximumResponseBytes else { return nil }
                    if page.count>=maximumFragmentsPerPage || pageSize+size>maximumResponseBytes { flushPage() }
                    page.append(.init(role:message.role,text:text,message:index,part:part,parts:parts.count))
                    pageSize+=size
                    guard totalPages<maximumPages else { return nil }
                }
            }
            flushTurn()
            guard totalPages<=maximumPages,turns.count<=maximumMessages else { return nil }
            copies.append(.init(title:preview.title,messageCount:preview.messages.count,filtered:preview.filtered,
                                truncated:preview.truncated,pageCount:totalPages,turns:turns))
        }
        return copies
    }

    static func freeze(_ source: [MacAntigravityApprovedPreview]) -> [MacAntigravityApprovedPreview]? {
        guard build(source) != nil else { return nil }
        return source
    }

    private static func identifier() -> String { UUID().uuidString.replacingOccurrences(of:"-",with:"").lowercased() }

    @discardableResult func begin(owner: AnyObject, binding: Binding?, connected: Bool,
                                  reviewed: [MacAntigravityApprovedPreview], now: TimeInterval, notBeforeIssuedAt: Int64 = 0, projectTitle:String? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        validateLocked(binding, now: now)
        if let current = self.owner, current !== owner { return false }
        clearLocked()
        guard let binding, connected, now.isFinite, now >= 0, notBeforeIssuedAt >= 0, let snapshots = Self.build(reviewed,projectTitle:projectTitle) else { return false }
        self.owner = owner; self.binding = binding; observedAt = now; self.notBeforeIssuedAt = notBeforeIssuedAt; share = Self.identifier()
        entries = snapshots.map { Entry(id:Self.identifier(),snapshot:Self.identifier(),preview:$0) }
        project=projectTitle.map { Project(id:Self.identifier(),title:$0) }
        return true
    }

    func beginCatalog(owner:AnyObject,binding:Binding,rows:[MacAntigravityBrowser.Row],grouped:Bool = false,now:TimeInterval,notBefore:Int64)->Bool {
        lock.lock();defer{lock.unlock()}
        validateLocked(binding,now:now)
        guard self.owner == nil,now.isFinite,now>=0,notBefore>=0,rows.count <= (grouped ? 96 : Self.maximumSessions),
              rows.allSatisfy({(grouped || $0.projectID == rows.first?.projectID) && Self.validText($0.title,maximum:Self.maximumTitleBytes,title:true)}) else{return false}
        clearLocked()
        self.owner=owner;self.binding=binding;observedAt=now;notBeforeIssuedAt=notBefore
        share=Self.identifier()
        project=Project(id:rows.first?.projectID ?? Self.identifier(),title:rows.first?.projectTitle ?? "Gemini")
        menu = grouped ? rows : nil
        metadata=rows.map{ListEntry(countsKnown:false,id:$0.id,snapshot:Self.identifier(),title:$0.title,
                                      messageCount:0,turnCount:0,pageCount:0,filtered:false,truncated:false)}
        return true
    }

    func select(owner:AnyObject,binding:Binding,share:String,id:String,snapshot:String,now:TimeInterval,issued:Int64)->(String,UUID)? {
        lock.lock();defer{lock.unlock()}
        validateLocked(binding,now:now)
        guard self.owner === owner,self.share == share,let project,issued>=notBeforeIssuedAt,
              let metadata,metadata.contains(where:{$0.id==id && $0.snapshot==snapshot}) else{return nil}
        entries=[];loading=id;epoch=UUID()
        self.metadata=metadata.map{ListEntry(countsKnown:false,id:$0.id,snapshot:Self.identifier(),title:$0.title,
                                             messageCount:0,turnCount:0,pageCount:0,filtered:false,truncated:false)}
        return (menu?.first(where: { $0.id == id })?.projectID ?? project.id,epoch)
    }

    func complete(owner:AnyObject,binding:Binding?,selection:UUID,preview:MacAntigravityApprovedPreview,now:TimeInterval)->Bool {
        lock.lock();defer{lock.unlock()}
        validateLocked(binding,now:now)
        guard self.owner === owner,epoch==selection,let loading,let row=metadata?.first(where:{$0.id==loading}),
              let frozen=Self.build([preview],allowEmpty:true)?.first else{return false}
        entries=[Entry(id:row.id,snapshot:row.snapshot,preview:frozen)]
        self.loading=nil
        return true
    }

    @discardableResult func observe(owner: AnyObject, binding: Binding?, connected: Bool, now: TimeInterval) -> Bool {
        lock.lock(); defer { lock.unlock() }
        validateLocked(binding, now: now)
        guard self.owner === owner else { return false }
        guard connected else { clearLocked(); return false }
        observedAt = now
        return true
    }

    func readCatalog(binding: Binding?, now: TimeInterval, issuedAt: Int64 = .max) -> Catalog? {
        lock.lock(); defer { lock.unlock() }
        validateLocked(binding, now: now)
        guard let share,issuedAt>=notBeforeIssuedAt,loading==nil else{return nil}
        let loaded = entries.map { ListEntry(id:$0.id,snapshot:$0.snapshot,title:$0.preview.title,
            messageCount:$0.preview.messageCount,turnCount:$0.preview.turns.count,pageCount:$0.preview.pageCount,filtered:$0.preview.filtered,truncated:$0.preview.truncated) }
        let sessions=metadata?.map { row in loaded.first(where:{$0.id==row.id}) ?? row } ?? loaded
        return Catalog(share:share,sessions:sessions,project:project,menu:menu)
    }

    func readHistory(binding: Binding?, share: String, id: String, snapshot:String, turn:Int, page:Int,
                     now: TimeInterval, issuedAt:Int64 = .max) -> History? {
        lock.lock(); defer { lock.unlock() }
        validateLocked(binding, now: now)
        guard self.share == share, issuedAt >= notBeforeIssuedAt,
              let entry = entries.first(where:{ $0.id==id && $0.snapshot==snapshot }), entry.preview.turns.indices.contains(turn) else { return nil }
        let pages=entry.preview.turns[turn]
        guard pages.indices.contains(page) else {return nil}
        return History(share:share,id:id,snapshot:snapshot,turn:turn,turnCount:entry.preview.turns.count,
                       page:page,pageCount:pages.count,entries:pages[page])
    }

    /// Authorization-only heartbeat checks existing local approval, never
    /// refreshes it or returns any session content.
    func canLease(binding:Binding?,share:String,id:String?,snapshot:String?,now:TimeInterval,issuedAt:Int64 = .max)->Bool {
        lock.lock();defer{lock.unlock()}
        validateLocked(binding,now:now)
        guard self.share==share,issuedAt>=notBeforeIssuedAt else{return false}
        if id==nil && snapshot==nil{return true}
        guard let id,let snapshot else{return false}
        return entries.contains{$0.id==id && $0.snapshot==snapshot}
    }

    func isCurrent(binding: Binding?, share: String, now: TimeInterval, delivery:UUID? = nil) -> Bool {
        lock.lock(); defer { lock.unlock() }
        validateLocked(binding, now: now)
        return self.share == share && (delivery==nil || delivery==epoch)
    }

    func revoke(owner: AnyObject) {
        lock.lock(); defer { lock.unlock() }
        if self.owner === owner { clearLocked() }
    }
    func revokeAll() { lock.lock(); defer { lock.unlock() }; clearLocked() }

    private func validateLocked(_ binding: Binding?, now: TimeInterval) {
        guard owner != nil else { return }
        let age = now - observedAt
        if binding == nil || binding != self.binding || !age.isFinite || age < 0 || age >= Self.maximumAge { clearLocked() }
    }
    private func clearLocked() {
        menu=nil;metadata=nil;loading=nil;epoch=UUID()
        owner = nil; binding = nil; share = nil; entries = []; project = nil; observedAt = -.infinity; notBeforeIssuedAt = 0
    }
}
