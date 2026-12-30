import XCTest
@testable import AIBotBridge

// Synthetic data, temporary stores, stub clients and loopback only.
final class MacAntigravityReviewedShareTests: XCTestCase {
    private func preview(_ title: String, _ text: String, role: String = "assistant") -> MacAntigravityApprovedPreview {
        .init(title: title, messages: [.init(role: role, text: text)])
    }

    func testLazyCatalogPagesAndEmptySelection() throws {
        let owner=NSObject(),store=MacAntigravityReviewedShare<String>()
        let rows=(0..<6).map { i in
            MacAntigravityBrowser.Row(projectID:i==2 ? "b":"a",projectTitle:"Workspace",id:"row-\(i)",title:"Chat")
        }
        let first=MacAntigravityBrowser.page(rows,index:0)
        XCTAssertEqual(first.map(\.id),["row-0","row-1","row-3","row-4"])
        XCTAssertEqual(MacAntigravityBrowser.page(rows,index:1).map(\.id),["row-5"])
        XCTAssertEqual(MacAntigravityBrowser.page(rows,index:2).map(\.id),["row-2"])
        XCTAssertEqual(MacAntigravityBrowser.page(rows,index:3).map(\.id),first.map(\.id))
        XCTAssertTrue(store.beginCatalog(owner:owner,binding:"active",rows:first,now:1,notBefore:100))
        let page=try XCTUnwrap(store.readCatalog(binding:"active",now:1))
        let row=try XCTUnwrap(page.sessions.first)
        XCTAssertFalse(row.countsKnown)
        XCTAssertNil(store.select(owner:owner,binding:"active",share:page.share,id:row.id,snapshot:row.snapshot,now:1,issued:99))
        let (_,selection)=try XCTUnwrap(store.select(owner:owner,binding:"active",share:page.share,id:row.id,snapshot:row.snapshot,now:1,issued:100))
        XCTAssertNil(store.readCatalog(binding:"active",now:1))
        XCTAssertTrue(store.complete(owner:owner,binding:"active",selection:selection,preview:.init(title:"Chat",messages:[]),now:1))
        let empty=try XCTUnwrap(store.readCatalog(binding:"active",now:1)?.sessions.first)
        XCTAssertTrue(empty.countsKnown)
        XCTAssertEqual(empty.messageCount,0)
        XCTAssertFalse(empty.filtered || empty.truncated)
        XCTAssertNil(store.readHistory(binding:"active",share:page.share,id:empty.id,snapshot:empty.snapshot,turn:0,page:0,now:1))
        XCTAssertNil(store.readCatalog(binding:"rebound",now:1))
        XCTAssertFalse(store.complete(owner:owner,binding:"active",selection:selection,preview:preview("Chat","late"),now:1))
    }

    func testReviewedShareBoundsAndConsent() throws {
        typealias Store = MacAntigravityReviewedShare<String>
        let quote = String(repeating:"\"",count:16*1024)
        let cjk=String(repeating:"界",count:5459)+"\n\t末"
        let messages:[MacAntigravityApprovedMessage]=[
            .init(role:"assistant",text:"Initial greeting",turn:0),
            .init(role:"user",text:"Question\n\tDetails",turn:1),
            .init(role:"assistant",text:quote,turn:1),.init(role:"assistant",text:cjk,turn:1),
            .init(role:"assistant",text:"Reply with omitted original user text",turn:2),
            .init(role:"user",text:"Incomplete next question",turn:3)
        ]
        let first=MacAntigravityApprovedPreview(title:"Reviewed one",messages:messages,filtered:true,truncated:true)
        let second=preview("另一个","合成普通文本 B",role:"user")
        let empty=MacAntigravityApprovedPreview(title:"Only approved title",messages:[],filtered:true)
        let samples=[first,second,empty]
        let store=Store(),owner=NSObject(),other=NSObject()
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:1))
        XCTAssertFalse(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:1,projectTitle:String(repeating:"a",count:49)))
        XCTAssertFalse(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:1,projectTitle:String(repeating:"界",count:17)))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:1,projectTitle:String(repeating:"界",count:16)))
        XCTAssertEqual(store.readCatalog(binding:"pair+reg",now:1)?.project?.title.utf8.count,48)
        store.revokeAll()
        XCTAssertFalse(store.begin(owner:owner,binding:nil,connected:true,reviewed:samples,now:1))
        XCTAssertFalse(store.begin(owner:owner,binding:"pair+reg",connected:false,reviewed:samples,now:1))
        XCTAssertFalse(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:.nan))

        let invalid:[[MacAntigravityApprovedPreview]]=[
            [],Array(repeating:first,count:Store.maximumSessions+1),
            [preview(String(repeating:"a",count:97),"x")],
            [preview("title",String(repeating:"\"",count:Store.maximumMessageBytes+1))],
            [preview("title",String(repeating:"界",count:5462))],
            [preview("title","x",role:"tool")],[.init(title:"title",messages:[])],
            [preview("title\n","x")],[preview("title","x\u{0}")],
            [preview("title","Synthetic /private/path")],[preview("title","Example credential label")],
            [preview("title","Line\rbreak")],
            [.init(title:"title",messages:Array(repeating:.init(role:"assistant",text:"a"),count:513))],
            [.init(title:"title",messages:Array(repeating:.init(role:"assistant",text:quote),count:33))],
            [.init(title:"title",messages:[.init(role:"assistant",text:"Invalid first turn",turn:1)])],
            [.init(title:"title",messages:[.init(role:"user",text:"One"),.init(role:"user",text:"Two")])],
            [.init(title:"title",messages:[.init(role:"assistant",text:"First"),.init(role:"assistant",text:"Skipped",turn:2)])]
        ]
        for source in invalid {XCTAssertNil(Store.freeze(source))}
        let boundary=MacAntigravityApprovedPreview(title:String(repeating:"a ",count:47)+"ab",
            messages:Array(repeating:.init(role:"assistant",text:quote),count:32))
        XCTAssertNotNil(Store.freeze(Array(repeating:boundary,count:4)))

        var approved=samples+[preview("Mutable fixture","Synthetic approved original")]
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:approved,now:1,notBeforeIssuedAt:12000))
        approved[3]=preview("Changed","CHANGED AFTER REVIEW");approved=[]
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:1,issuedAt:11999))
        let catalog=try XCTUnwrap(store.readCatalog(binding:"pair+reg",now:1,issuedAt:12000))
        XCTAssertEqual(catalog.sessions.count,4);XCTAssertEqual(Set(catalog.sessions.map(\.id)).count,4)
        XCTAssertEqual(Set(catalog.sessions.map(\.snapshot)).count,4)
        XCTAssertTrue(catalog.sessions.allSatisfy{$0.id.count==32 && $0.snapshot.count==32})
        XCTAssertFalse(store.begin(owner:other,binding:"pair+reg",connected:true,reviewed:samples,now:1.1))
        let entry=catalog.sessions[0]
        XCTAssertEqual(entry.messageCount,messages.count);XCTAssertEqual(entry.turnCount,4)
        XCTAssertTrue(entry.filtered);XCTAssertTrue(entry.truncated);XCTAssertGreaterThan(entry.pageCount,4)
        var rebuilt:[Int:String]=[:],nextPart:[Int:Int]=[:],totalPages=0
        for turn in 0..<entry.turnCount {
            let initial=try XCTUnwrap(store.readHistory(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:entry.snapshot,turn:turn,page:0,now:1.2))
            let count=initial.pageCount;totalPages+=count
            for page in 0..<count {
                let history=try XCTUnwrap(store.readHistory(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:entry.snapshot,turn:turn,page:page,now:1.2))
                XCTAssertEqual(history.turn,turn);XCTAssertEqual(history.turnCount,4)
                XCTAssertEqual(history.page,page);XCTAssertEqual(history.pageCount,count)
                XCTAssertFalse(history.entries.isEmpty);XCTAssertLessThanOrEqual(history.entries.count,Store.maximumFragmentsPerPage)
                let wire=try MacTab5Protocol.json(["status":200,"body":["v":2,"share":history.share,"id":history.id,
                    "snapshot":history.snapshot,"turn":history.turn,"turnCount":history.turnCount,"page":history.page,
                    "pageCount":history.pageCount,"entries":history.entries.map{fragment -> [String:Any] in
                        ["role":fragment.role,"text":fragment.text,"message":fragment.message,"part":fragment.part,"parts":fragment.parts]
                    }]])
                XCTAssertLessThanOrEqual(wire.count,Store.maximumResponseBytes)
                for fragment in history.entries {
                    XCTAssertTrue(messages.indices.contains(fragment.message))
                    guard messages.indices.contains(fragment.message) else {continue}
                    XCTAssertEqual(messages[fragment.message].turn,turn);XCTAssertEqual(messages[fragment.message].role,fragment.role)
                    XCTAssertLessThanOrEqual(fragment.text.utf8.count,Store.maximumFragmentBytes)
                    XCTAssertTrue((1...Store.maximumParts).contains(fragment.parts))
                    XCTAssertEqual(fragment.part,nextPart[fragment.message,default:0])
                    nextPart[fragment.message,default:0]+=1;rebuilt[fragment.message,default:""]+=fragment.text
                }
            }
        }
        XCTAssertEqual(totalPages,entry.pageCount);XCTAssertEqual(rebuilt.count,messages.count)
        for (index,message) in messages.enumerated() {XCTAssertEqual(rebuilt[index],message.text)}
        let secondEntry=catalog.sessions[1],emptyEntry=catalog.sessions[2],mutableEntry=catalog.sessions[3]
        XCTAssertEqual(store.readHistory(binding:"pair+reg",share:catalog.share,id:secondEntry.id,snapshot:secondEntry.snapshot,turn:0,page:0,now:1.2)?.entries.first?.text,"合成普通文本 B")
        XCTAssertEqual(emptyEntry.turnCount,0);XCTAssertEqual(emptyEntry.messageCount,0);XCTAssertEqual(emptyEntry.pageCount,0)
        XCTAssertNil(store.readHistory(binding:"pair+reg",share:catalog.share,id:emptyEntry.id,snapshot:emptyEntry.snapshot,turn:0,page:0,now:1.2))
        XCTAssertEqual(store.readHistory(binding:"pair+reg",share:catalog.share,id:mutableEntry.id,snapshot:mutableEntry.snapshot,turn:0,page:0,now:1.2)?.entries.first?.text,"Synthetic approved original")
        XCTAssertNil(store.readHistory(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:secondEntry.snapshot,turn:0,page:0,now:1.2))
        XCTAssertNil(store.readHistory(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:entry.snapshot,turn:4,page:0,now:1.2))
        XCTAssertNil(store.readHistory(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:entry.snapshot,turn:0,page:99,now:1.2))
        XCTAssertTrue(store.canLease(binding:"pair+reg",share:catalog.share,id:nil,snapshot:nil,now:3.9,issuedAt:12000))
        XCTAssertTrue(store.canLease(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:entry.snapshot,now:3.9,issuedAt:12000))
        XCTAssertFalse(store.canLease(binding:"pair+reg",share:catalog.share,id:entry.id,snapshot:secondEntry.snapshot,now:3.9))
        XCTAssertFalse(store.observe(owner:other,binding:"pair+reg",connected:true,now:3.9))
        XCTAssertFalse(store.canLease(binding:"pair+reg",share:catalog.share,id:nil,snapshot:nil,now:4))
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:4))
        XCTAssertFalse(store.observe(owner:owner,binding:"pair+reg",connected:true,now:4.1))

        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:5))
        let before=try XCTUnwrap(store.readCatalog(binding:"pair+reg",now:5.1))
        XCTAssertTrue(store.observe(owner:owner,binding:"pair+reg",connected:true,now:7))
        XCTAssertTrue(store.isCurrent(binding:"pair+reg",share:before.share,now:7.1))
        store.revoke(owner:owner)
        XCTAssertFalse(store.isCurrent(binding:"pair+reg",share:before.share,now:7.2))
        XCTAssertFalse(store.observe(owner:owner,binding:"pair+reg",connected:true,now:7.3))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:8))
        let previous=try XCTUnwrap(store.readCatalog(binding:"pair+reg",now:8.1))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:[second],now:8.2))
        let next=try XCTUnwrap(store.readCatalog(binding:"pair+reg",now:8.2))
        XCTAssertNotEqual(previous.share,next.share);XCTAssertNotEqual(previous.sessions[1].id,next.sessions[0].id)
        XCTAssertNotEqual(previous.sessions[1].snapshot,next.sessions[0].snapshot)
        XCTAssertFalse(store.isCurrent(binding:"pair+reg",share:previous.share,now:8.2))
        XCTAssertFalse(store.canLease(binding:"pair+reg",share:previous.share,id:nil,snapshot:nil,now:8.2))
        XCTAssertNil(store.readCatalog(binding:"other-pair+reg",now:8.3));XCTAssertNil(store.readCatalog(binding:"pair+reg",now:8.4))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:9))
        XCTAssertNil(store.readCatalog(binding:"pair+new-registration",now:9.1))
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:9.2))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:10))
        XCTAssertFalse(store.observe(owner:owner,binding:"pair+reg",connected:false,now:10.1))
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:10.2))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:11))
        XCTAssertNil(store.readCatalog(binding:nil,now:11.1));XCTAssertNil(store.readCatalog(binding:"pair+reg",now:11.2))
        XCTAssertTrue(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:samples,now:12))
        XCTAssertFalse(store.begin(owner:owner,binding:"pair+reg",connected:true,reviewed:[],now:12.1))
        XCTAssertNil(store.readCatalog(binding:"pair+reg",now:12.2))
    }

    @MainActor func testAuthenticatedReviewedReadRPC() throws {try authenticatedFixture(direct:false)}
    @MainActor func testDirectPairedCatalogRPC() throws {try authenticatedFixture(direct:true)}
    @MainActor func testGeminiDesktopThroughAuthenticatedRPC() throws { try authenticatedFixture(direct:true, app:true) }
    @MainActor func testR21GroupedUSB() throws { try authenticatedFixture(direct:true, app:true, groupedLink:"USB") }
    @MainActor func testR21GroupedBLE() throws { try authenticatedFixture(direct:true, app:true, groupedLink:"BLE") }
    @MainActor func testR21GroupedWiFi() throws { try authenticatedFixture(direct:true, app:true, groupedLink:"Wi-Fi") }
    @MainActor func testR25RestartPreparesUSBIndexButRequiresFirstConfirmedStatus() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", restart:true)
    }
    @MainActor func testR25OldStandbyProjectsDuringRestartIsTransientButNeverResumed() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"Wi-Fi", restart:true)
    }
    @MainActor func testR22USBChatDefersDuplicateWiFiStatusOnlyWhileOwned() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", checkStandby:true)
    }
    @MainActor func testR22USBToWiFiHTTPFirstPoll() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true)
    }
    @MainActor func testR22USBToWiFiFirstCatalog() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true)
    }
    @MainActor func testR25ImmediateUSBHandoffUsesFreshGrantForSameDirectory() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, fastHandoff:true)
    }
    @MainActor func testR25WiFiFirstHTTPStatusKeepsLiveTitlesWithoutOldGrant() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.active)
    }
    @MainActor func testR25StandbyStatusLetsWiFiRequestNewTitlesBeforeNextPoll() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, handoff:.standby)
    }
    @MainActor func testR25MissingPostGrantSampleDoesNotBlockGeneralStatus() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.stalled)
    }
    @MainActor func testR25WiFiTitlesExpireAtOriginalLeaseAndCannotBeResumed() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.expire)
    }
    @MainActor func testR25WiFiHandoffDoesNotSurviveRevocation() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.revoke)
    }
    @MainActor func testR25WiFiHandoffCannotResurrectAfterRegistrationChange() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.registration)
    }
    @MainActor func testR25UnconfirmedTitlesAreNotHandedOff() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.noLease)
    }
    @MainActor func testR25PartialDirectoryCannotKeepTitlesEvenWithLease() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.partial)
    }
    @MainActor func testR25NoTitleHandoffDuringScreenSaver() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.saver)
    }
    @MainActor func testR25NoTitleHandoffAfterSelection() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", switchRoute:true, httpPoll:true, handoff:.selected)
    }
    func testR25DetachedBrowserIsNeverAReadGrantOrRenewableStatus() {
        var tick = 10.0
        let status = MacAntigravityTab5Status(clock:{tick})
        let owner = MacAntigravityTab5Status.Owner(registration:"fixture",device:"test",revision:1)
        let token = NSObject()
        XCTAssertTrue(status.enable(owner:owner,state:.connected,connection:token))
        tick = 12
        XCTAssertTrue(status.detachTitles(owner:owner,connection:token,lastLease:11))
        XCTAssertFalse(status.holdsTitles(owner:nil,connection:NSObject()))
        XCTAssertTrue(status.holdsTitles(owner:owner,connection:token))
        XCTAssertNil(status.connectedGeneration(owner:owner,connection:token))
        XCTAssertFalse(status.update(owner:owner,state:.connected,connection:token))
        XCTAssertFalse(status.detachTitles(owner:owner,connection:token,lastLease:12))
        tick = 16
        XCTAssertNil(status.access(owner:owner).wire)
        tick = 20
        XCTAssertTrue(status.enable(owner:owner,state:.connected,connection:token))
        XCTAssertTrue(status.detachTitles(owner:owner,connection:token,lastLease:20))
        tick = 19
        XCTAssertNil(status.access(owner:owner).wire)
    }
    private enum HandoffCase {
        case active, standby, stalled, expire, revoke, registration, noLease, partial, saver, selected
        var keepsStatus: Bool { [.active,.standby,.stalled,.expire,.revoke,.registration].contains(self) }
    }
    @MainActor func testR22GroupedWiFiManagedReply() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"Wi-Fi", managedReply:true)
    }
    @MainActor func testR22GroupedUSBManagedReply() throws {
        try authenticatedFixture(direct:true, app:true, groupedLink:"USB", managedReply:true)
    }
    @MainActor private func authenticatedFixture(direct:Bool, app:Bool = false, groupedLink:String? = nil, checkStandby:Bool = false, managedReply:Bool = false, switchRoute:Bool = false, httpPoll:Bool = false, fastHandoff:Bool = false, handoff:HandoffCase? = nil, restart:Bool = false) throws {
        // Isolated fixture stores, synthetic pairing key and no real transport.
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:directory,withIntermediateDirectories:true)
        let suite = "aibot.reviewed.rpc." + UUID().uuidString
        let defaults = try XCTUnwrap(UserDefaults(suiteName:suite))
        defer { defaults.removePersistentDomain(forName:suite); try? FileManager.default.removeItem(at:directory) }
        let key = Data(repeating:37,count:32), device = "001122334456"
        let pair = MacTab5Pairing(deviceId:device,usbPath:"/dev/cu.reviewed-fixture",key:key,confirmed:true)
        final class State {
            private let lock = NSLock()
            private var clock:TimeInterval = 100
            private var wallClock:Int64 = Int64(Date().timeIntervalSince1970*1000)-30000
            private var registration:UInt64? = 1
            private var activity = true
            func tick()->TimeInterval { lock.lock();defer{lock.unlock()};return clock }
            func setTick(_ tick:TimeInterval){lock.lock();clock=tick;lock.unlock()}
            func wall()->Int64{lock.lock();defer{lock.unlock()};return wallClock}
            func advanceWall(){lock.lock();wallClock=(wallClock/1000+1)*1000;lock.unlock()}
            func setRegistration(_ revision:UInt64?){lock.lock();registration=revision;lock.unlock()}
            func setActivity(_ enabled:Bool){lock.lock();activity=enabled;lock.unlock()}
            func source(_ id:String)->Bool {lock.lock();defer{lock.unlock()};return id=="activity" && activity}
            func owner(_ device:String)->MacAntigravityTab5Status.Owner? {
                lock.lock();defer{lock.unlock()}
                return registration.map { .init(registration:"synthetic-registration",device:device,revision:$0) }
            }
        }
        let state = State()
        var requested:[AnyObject]=[]
        var requestReady:XCTestExpectation?
        let privateStore = MacTab5PrivateStore(root:directory.appendingPathComponent("codex"),key:{key})
        let claudeStore = MacTab5PrivateStore(root:directory.appendingPathComponent("claude"),key:{key})
        let claudeRoot = directory.appendingPathComponent("empty-projects")
        let codex = MacTab5Codex(store:privateStore,enabled:{false},sendEnabled:{false},call:{_,_ in throw MacTab5Error.unavailable})
        let claude = MacClaudeWorkspace(store:claudeStore,backend:MacClaudeWorkspaceBackend(root:claudeRoot,
            store:claudeStore,key:{key},executable:{nil},legacyFixture:true),enabled:{false})
        let cli=directory.appendingPathComponent("agy")
        if direct {
            let script = #"""
            #!/bin/sh
            [ "$1" = --version ] && { echo 1.5.28; exit 0; }
            [ "$1" = acp ] || exit 1
            cd -P "$(dirname "$0")" || exit 2
            IFS= read -r line || exit 3
            echo '{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server"},"agentCapabilities":{"loadSession":true,"sessionCapabilities":{"list":{}}}}}'
            IFS= read -r line || exit 4
            method=$(printf '%s' "$line" | /usr/bin/plutil -extract method raw -o - -)
            echo "$method" >> trace
            case "$method" in
              session/list)
                printf '{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"first","cwd":"%s","title":"Demo"},{"sessionId":"second","cwd":"%s","title":"Other"}]}}\n' "$PWD" "$PWD"
                ;;
              session/load)
                sid=$(printf '%s' "$line" | /usr/bin/plutil -extract params.sessionId raw -o - -)
                case "$sid" in first|second) ;; *) exit 6;; esac
                echo "$sid" >> trace
                printf '{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"%s","update":{"sessionUpdate":"user_message_chunk","messageId":"u","content":{"type":"text","text":"Question %s"}}}}\n' "$sid" "$sid"
                printf '{"jsonrpc":"2.0","id":1,"result":{}}\n'
                ;;
              *) exit 5;;
            esac
            IFS= read -r line && echo unexpected >> trace
            """#
            XCTAssertTrue(FileManager.default.createFile(atPath:cli.path,contents:Data(script.utf8),attributes:[.posixPermissions:0o700]))
        }
        let fixture = app ? try GeminiFixture(directory) : nil
        let target = try fixture?.add()
        let distinctTitles = groupedLink == "BLE" && !switchRoute && !managedReply
        var selectedTarget = target
        var senderOnline = true
        if let fixture, let target {
            try fixture.append(target, 2, String(repeating:"画", count:2100), user:false)
            try fixture.append(target, 3, "second request")
            try fixture.append(target, 4, "latest reply", user:false)
            try fixture.add("Project", rank:0)
            if groupedLink != nil {
                for i in 0..<8 {
                    let id = try fixture.add(i < 4 ? "Project" : "Folder\(i)/Same", rank: -1-i)
                    if i == 7 {
                        selectedTarget = id
                        for j in 1...5 {
                            try fixture.append(id, j*2, "Question \(j)")
                            try fixture.append(id, j*2+1, "Answer \(j)", user:false)
                        }
                    }
                }
                try fixture.sql("UPDATE conversation_summaries SET title='同一段很长的中文标题 mixed English long title'")
                if distinctTitles, let selectedTarget {
                    try fixture.sql("UPDATE conversation_summaries SET title=CASE WHEN conversation_id='\(selectedTarget)' THEN 'Active A' ELSE 'Newer B' END")
                }
            }
        }
        let calls = NSLock()
        var submissions = 0
        let peer = app ? LocalGeminiPeer(MacGeminiSidecar(managed: { true }) { argv in
            guard let target = selectedTarget, argv == ["agentapi","send-message","--as-user","--",target,"hello 中文"] else {
                return .notStarted
            }
            calls.lock(); submissions += 1; calls.unlock()
            return .finished(exit:0, acceptedConversation:UUID(uuidString:target))
        }) : nil
        defer { peer?.stop() }
        let submit = peer.map { MacGeminiSidecar.submitter(connection:$0.connection) }
        let service = MacTab5Service(port:0,host:{nil},gallery:MacTab5Gallery(directory:directory),
            computer:MacTab5Computer(defaults:defaults,backend:.init(read:{[:]},perform:{_,_,_ in false})),
            codex:codex,voice:MacTab5Voice(enabled:{false}),birthdays:MacBirthdays(directory:directory),
            agenda:MacAgenda(directory:directory),unlock:MacHostUnlock(defaults:defaults,read:{nil},write:{_ in},remove:{},locked:{nil}),
            sourceEnabled:{state.source($0)},claudeReplies:MacClaudeReplyReader(root:claudeRoot,enabled:{false}),
            load:{pair},save:{_ in},claudeWorkspace:claude,hostInput:{(state.tick(),0)},wifiClock:{state.tick()},
            antigravityOwner:{state.owner($0)},reviewedWallClock:{state.wall()},antigravityCLI:direct ? {cli.path}:nil,
            geminiDesktop:fixture?.desktop,geminiSubmit:groupedLink == nil || managedReply ? submit : nil,
            geminiAvailable:{senderOnline},antigravityReadRequest:{ token in requested.append(token);requestReady?.fulfill() })
        defer { service.stop() }
        let date = groupedLink == nil ? Date(timeIntervalSince1970:1_800_000_000) : Date(timeIntervalSince1970:Double(state.wall()-1600)/1000)
        let snapshot = MacStatusSnapshot(version:1,time:"12:00:00",epochUtc:Int64(date.timeIntervalSince1970),utcOffsetSeconds:0,capturedAt:date,
            codex:.init(state:"idle",ageSeconds:0),claude:.init(state:"idle",ageSeconds:0),musicPlaying:nil,weather:nil,stocks:nil,
            systemMetrics:nil,quotas:nil,music:nil)
        let owner = NSObject()
        let approved = MacAntigravityApprovedPreview(title:"Reviewed fixture",messages:[
            .init(role:"user",text:"Synthetic question",turn:0),.init(role:"assistant",text:"Reviewed synthetic answer",turn:0),
            .init(role:"user",text:"Second question",turn:1),.init(role:"assistant",text:String(repeating:"界",count:2500),turn:1)],
            filtered:true,truncated:true)
        let secondPreview = preview("Second reviewed conversation","Second session text")
        let approvedBatch = [approved,secondPreview]
        service.publish(snapshot)
        XCTAssertNil(service.captureAntigravityPreviewRecipient(owner:owner))
        service.setLANReady(true)
        func observeLink() throws {
            // Direct authenticated status invocation, no LAN connection.
            for _ in 0..<100 {
                let nonce = MacTab5Protocol.identifier()
                let reply = service.status(device:device,nonce:nonce,proof:MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(nonce)"))
                if reply.0 == 200 {
                    if groupedLink == "Wi-Fi" {
                        let clear = try MacTab5Protocol.decrypt(reply.1,key:key,challenge:nonce)
                        let body = try XCTUnwrap(try MacTab5Protocol.object(clear)["data"] as? [String:Any])
                        XCTAssertGreaterThan(body["geminiCatalogRevision"] as? Int ?? 0, 0, "First valid Wi-Fi route after restart")
                    }
                    return
                }
                Thread.sleep(forTimeInterval:0.01)
            }
            XCTFail("Synthetic authenticated status link not ready")
        }
        if checkStandby {
            func ack(_ page: Int = 8, _ active: String = "USB", saver: Int = 0) {
                service.usbState("fixture", confirmed:true)
                service.observeUSBInfo(["deviceId":device,"active":active,"uiPage":page,"saverActive":saver],
                    requestStarted:ProcessInfo.processInfo.systemUptime,sequence:1)
            }
            func status() -> Int {
                let nonce = MacTab5Protocol.identifier()
                return service.status(device:device,nonce:nonce,proof:MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(nonce)")).0
            }
            try observeLink()
            ack(7); try observeLink()
            ack(8,"Wi-Fi"); try observeLink()
            ack(saver:1); try observeLink()
            ack(); XCTAssertEqual(status(),503)
            let challenge = MacTab5Protocol.identifier()
            let auth = MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(challenge)")
            func pollStandby(_ proof: String, _ flag: String) -> (Int,Data) {
                service.status(device:device,nonce:challenge,proof:proof,headers:["x-tab5-wifi-standby":flag])
            }
            let receipt = pollStandby(auth,"1")
            XCTAssertEqual(receipt.0,503)
            XCTAssertEqual(receipt.1,Data(MacTab5Protocol.proof(key:key,message:"WIFI-STANDBY|\(device)|\(challenge)").utf8))
            XCTAssertTrue(pollStandby(auth,"0").1.isEmpty)
            XCTAssertEqual(pollStandby("invalid","1").0,401)
            XCTAssertTrue(pollStandby("invalid","1").1.isEmpty)
            // Keep the listener alive through USB loss and the first normal poll.
            let server = HTTPStatusServer(port:0,token:{ nil },tab5:service,loopbackOnly:true,snapshot:{ Data() })
            try server.start()
            defer { server.stop() }
            for _ in 0..<100 where server.boundPort == nil {
                RunLoop.current.run(until:Date().addingTimeInterval(0.02))
            }
            let port = try XCTUnwrap(server.boundPort)
            let url = try XCTUnwrap(URL(string:"http://127.0.0.1:\(port)/tab5/v1/status"))
            var request = URLRequest(url:url,timeoutInterval:2)
            let nonce = MacTab5Protocol.identifier()
            request.setValue(device,forHTTPHeaderField:"X-AIBot-Device")
            request.setValue(nonce,forHTTPHeaderField:"X-AIBot-Nonce")
            request.setValue(MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(nonce)"),forHTTPHeaderField:"X-AIBot-Proof")
            request.setValue("1",forHTTPHeaderField:"X-Tab5-Wifi-Standby")
            let expected = Data(MacTab5Protocol.proof(key:key,message:"WIFI-STANDBY|\(device)|\(nonce)").utf8)
            XCTAssertNotEqual(expected,receipt.1)
            let done = expectation(description:"USB owns chat, Wi-Fi receipt only")
            let client = URLSession(configuration:.ephemeral)
            defer { client.invalidateAndCancel() }
            client.dataTask(with:request) { data,response,_ in
                defer { done.fulfill() }
                XCTAssertEqual((response as? HTTPURLResponse)?.statusCode,503)
                XCTAssertEqual(response?.expectedContentLength,64)
                XCTAssertEqual(data,expected)
            }.resume()
            wait(for:[done],timeout:3)

            service.usbState("disconnected"); try observeLink()
            ack(); XCTAssertEqual(status(),503)
            service.rejectUSBHost(); try observeLink()
            state.setTick(100); service.publish(snapshot); ack()
            state.setTick(107.99); service.publish(snapshot); XCTAssertEqual(status(),503)
            state.setTick(108); service.publish(snapshot); try observeLink()
            XCTAssertEqual(requested.count,0)
            return
        }
        func grantStatus() throws {
            XCTAssertTrue(service.enableAntigravityStatus(.connected,connection:owner))
            try observeLink()
        }
        func begin(_ advanceWall:Bool = true)->Bool {
            guard let recipient=service.captureAntigravityPreviewRecipient(owner:owner) else{return false}
            let ok=service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:recipient)
            if ok && advanceWall {state.advanceWall()}
            return ok
        }
        func request(_ op:String)->[String:Any] {
            ["kind":"antigravity-read","v":2,"op":op,"session":service.session,"issuedAt":state.wall()]
        }
        func seal(_ root:[String:Any]) throws -> (nonce:String,proof:String,packet:Data) {
            let nonce = MacTab5Protocol.identifier()
            let packet = try MacTab5Protocol.encrypt(MacTab5Protocol.json(root),key:key,challenge:nonce)
            let proof = MacTab5Protocol.proof(key:key,message:"POST|/tab5/v1/rpc|\(device)|\(nonce)|\(MacTab5Protocol.sha256(packet))")
            return (nonce,proof,packet)
        }
        func rpc(_ root:[String:Any],transport:String="Wi-Fi",guarded:Bool=true) throws -> (status:Int,body:[String:Any],delivery:(() -> Bool)?) {
            let request = try seal(root)
            var delivery:(() -> Bool)?
            let capture: MacTab5ReviewedDelivery? = guarded ? { delivery = $0 } : nil
            let reply = service.rpc(device:device,nonce:request.nonce,proof:request.proof,packet:request.packet,transport:transport,reviewedDelivery:capture)
            guard reply.0 == 200 else { return (reply.0,[:],delivery) }
            let clear = try MacTab5Protocol.decrypt(reply.1,key:key,challenge:request.nonce)
            XCTAssertLessThanOrEqual(clear.count,MacAntigravityReviewedShare<String>.maximumResponseBytes)
            let decoded = try MacTab5Protocol.object(clear)
            return (try XCTUnwrap(decoded["status"] as? Int),try XCTUnwrap(decoded["body"] as? [String:Any]),delivery)
        }
        func history(_ share:String,_ id:String,_ revision:String,_ turn:Int=0,_ page:Int=0)->[String:Any] {
            var root=request("history");root["share"]=share;root["id"]=id;root["snapshot"]=revision
            root["turn"]=turn;root["page"]=page;return root
        }
        func lease(_ share:String,_ id:String?=nil,_ revision:String?=nil)->[String:Any] {
            var root=request("lease");root["share"]=share
            if let id{root["id"]=id};if let revision{root["snapshot"]=revision};return root
        }
        if let link = groupedLink {
            func call(_ body:[String:Any]) throws -> (status:Int,body:[String:Any],delivery:(() -> Bool)?) {
                try rpc(body,transport:link)
            }
            func live() throws {
                if link == "USB" {
                    service.usbState("fixture",confirmed:true)
                    service.observeUSBInfo(["deviceId":device],requestStarted:ProcessInfo.processInfo.systemUptime,sequence:1)
                } else if link == "BLE" {
                    service.observeBLEInfo([:],nonce:"fixture",statusConfirmed:true)
                    service.bleState("fixture",confirmed:true)
                } else { try observeLink() }
            }
            func frame() throws -> [String:Any] {
                let data = try MacTab5Protocol.object(service.statusFrame(includeResources:false).data)
                return try XCTUnwrap(data["data"] as? [String:Any])
            }
            func pause() { RunLoop.current.run(until:Date().addingTimeInterval(0.02)) }
            func list() throws -> [String:Any] {
                let until = Date().addingTimeInterval(4)
                repeat {
                    let result = try call(request("project-list"))
                    if result.status == 200 { return result.body }
                    pause()
                } while Date() < until
                throw MacTab5Error.unavailable
            }
            func row(_ body:[String:Any]) throws -> [String:Any] {
                let sessions = try XCTUnwrap(body["sessions"] as? [[String:Any]])
                XCTAssertEqual(sessions.count,1)
                return try XCTUnwrap(sessions.first)
            }
            var refreshes = 0
            service.refreshGeminiStatus = { refreshes += 1 }
            XCTAssertEqual(try call(request("projects")).status,403)
            // A paired cold start still needs a confirmed link and a first scan.
            // R22 treats an advertised USB/BLE route with revision 0 as a refusal.
            let cold = try frame()
            XCTAssertEqual(cold["geminiCatalogRevision"] as? Int, 0)
            XCTAssertNil(cold["geminiTransportVersion"])
            XCTAssertNil(cold["antigravitySession"])
            XCTAssertEqual(service.beginStandbyShutdown(),0)
            if restart && link == "Wi-Fi" {
                var old = request("projects")
                old["session"] = MacTab5Protocol.identifier()
                var wrong = old
                wrong["issuedAt"] = state.wall()-6001
                XCTAssertEqual(try rpc(wrong).status,400)
                for op in ["project-list","directory","lease","select","history","send"] {
                    wrong = old
                    wrong["op"] = op
                    if op == "send" { wrong["kind"] = "gemini-reply" }
                    XCTAssertEqual(try rpc(wrong).status,400)
                }
                wrong = old
                wrong["share"] = MacTab5Protocol.identifier()
                XCTAssertEqual(try rpc(wrong).status,400)
                XCTAssertEqual(try rpc(old,transport:"USB").status,400)
                state.setActivity(false)
                XCTAssertEqual(try rpc(old).status,400)
                state.setActivity(true)
                let sealed = try seal(old)
                func staleResponse() throws -> Int? {
                    let response = service.rpc(device:device,nonce:sealed.nonce,proof:sealed.proof,packet:sealed.packet,
                                               transport:"Wi-Fi",reviewedDelivery:{ _ in XCTFail("No old delivery") })
                    let clear = try MacTab5Protocol.decrypt(response.1,key:key,challenge:sealed.nonce)
                    return try MacTab5Protocol.object(clear)["status"] as? Int
                }
                XCTAssertEqual(try staleResponse(),503)
                XCTAssertEqual(try staleResponse(),409)
                XCTAssertNil(service.antigravityBrowser)
                XCTAssertNil(try frame()["antigravitySession"])
                XCTAssertEqual(try rpc(request("projects")).status,403)
                state.setTick(106)
                XCTAssertEqual(try rpc(old).status,400)
                XCTAssertEqual(calls.withLock { submissions },0)
                return
            }
            if restart {
                state.setActivity(false)
                service.prepareCatalogAfterUSBClaim(pair)
                state.setActivity(true)
                XCTAssertNil(try frame()["geminiTransportVersion"])
                service.prepareCatalogAfterUSBClaim(pair)
                let first = try frame()
                XCTAssertGreaterThan(first["geminiCatalogRevision"] as? Int ?? 0,0)
                XCTAssertNil(first["antigravitySession"])
                XCTAssertEqual(try call(request("projects")).status,403)
                service.usbState("closed before first ACK")
                XCTAssertNil(try frame()["geminiTransportVersion"])
                service.prepareCatalogAfterUSBClaim(pair)
                XCTAssertGreaterThan(try frame()["geminiCatalogRevision"] as? Int ?? 0,0)
                XCTAssertEqual(try call(request("projects")).status,403)
            }
            try live()
            let until = Date().addingTimeInterval(4)
            while try frame()["geminiCatalogRevision"] as? Int == 0 && Date() < until { pause() }
            while refreshes == 0 && Date() < until { pause() }
            XCTAssertEqual(refreshes,1)
            let data = try frame()
            XCTAssertEqual(data["geminiTransportVersion"] as? Int,1)
            XCTAssertEqual(data["geminiProjectVersion"] as? Int,1)
            XCTAssertGreaterThan(try XCTUnwrap(data["geminiCatalogRevision"] as? Int),0)
            XCTAssertEqual(data["geminiReplyVersion"] as? Int,managedReply ? 1 : nil)
            XCTAssertFalse(String(decoding:try MacTab5Protocol.json(data),as:UTF8.self).contains("同一段"))
            func cycleUnrelatedListener() throws {
                guard link == "USB" || link == "BLE" else { return }
                for ready in [false, true] {
                    service.setLANReady(ready)
                    XCTAssertEqual(try frame()["geminiCatalogRevision"] as? Int, data["geminiCatalogRevision"] as? Int)
                }
            }
            try cycleUnrelatedListener()
            XCTAssertEqual(try call(request("projects")).status,202)
            // A network listener can become ready between the 202 and the first catalog.
            try cycleUnrelatedListener()
            let initial = try list(), share = try XCTUnwrap(initial["share"] as? String)
            let wakeDeadline = Date().addingTimeInterval(0.5)
            while refreshes == 1 && Date() < wakeDeadline { pause() }
            XCTAssertEqual(refreshes,2, "one index change and one grant, without waiting for the timer")
            // A frame captured before the grant must not start a request dated before it.
            let previous = try frame()
            XCTAssertNil(previous["antigravitySession"])
            var stale = request("project-list")
            stale["issuedAt"] = previous["epochMilliseconds"]
            XCTAssertEqual(try call(stale).status, 403)
            func publishFresh() {
                let granted = Date(timeIntervalSince1970:Double(state.wall()+100)/1000)
                service.publish(MacStatusSnapshot(version:1,time:snapshot.time,epochUtc:Int64(granted.timeIntervalSince1970),
                    utcOffsetSeconds:0,capturedAt:granted,codex:snapshot.codex,claude:snapshot.claude,
                    musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil))
            }
            publishFresh()
            let current = try frame()
            XCTAssertNotNil(current["antigravitySession"])
            var fresh = request("project-list")
            fresh["issuedAt"] = current["epochMilliseconds"]
            XCTAssertEqual(try call(fresh).body["share"] as? String,share)
            if link != "Wi-Fi" {
                let pending = try call(lease(share))
                XCTAssertEqual(pending.status, 200)
                try cycleUnrelatedListener()
                XCTAssertEqual(pending.delivery?(), true)
                XCTAssertEqual(try call(lease(share)).status, 200)
                if !fastHandoff && handoff != .standby { try observeLink() }
                XCTAssertEqual(try rpc(lease(share),transport:"Wi-Fi").status,403)
                XCTAssertEqual(try call(request("project-list")).body["share"] as? String,share)
            }
            XCTAssertNil(try row(initial)["turnCount"])
            func offset(_ op:String,_ i:Int) -> [String:Any] {
                var cmd = lease(share); cmd["op"]=op; cmd["offset"]=i; return cmd
            }
            var menu = [[String:Any]]()
            for i in handoff == .partial ? [0] : [0,8] {
                let batch = try call(offset("directory",i))
                XCTAssertEqual(batch.body["total"] as? Int,10)
                let entries = try XCTUnwrap(batch.body["entries"] as? [[String:Any]])
                XCTAssertEqual(entries.count,i==0 ? 8 : 2)
                menu += entries
            }
            var focusedRow: Int?
            if !switchRoute, let fixture, let selectedTarget {
                // The active root is last. BLE distinguishes A/B, other routes also exercise identical names.
                try fixture.sql("UPDATE conversation_summaries SET not_fully_idle=1 WHERE conversation_id='\(selectedTarget)'")
                let tick = Date(timeIntervalSince1970:Double(state.wall()+100)/1000)
                var live = MacStatusSnapshot(version:1,time:snapshot.time,epochUtc:Int64(tick.timeIntervalSince1970),
                    utcOffsetSeconds:0,capturedAt:tick,codex:snapshot.codex,claude:snapshot.claude,
                    musicPlaying:nil,weather:nil,stocks:nil,systemMetrics:nil,quotas:nil,music:nil)
                live.gemini = MacGeminiActivity(desktop:fixture.desktop,appRunning:{ true }).capture(now:Date())
                service.publish(live)
                let data = try frame()
                let gemini = try XCTUnwrap(data["gemini"] as? [String:Any])
                XCTAssertEqual(gemini["running"] as? Int,1)
                XCTAssertEqual(gemini["state"] as? String,"working")
                let focused = try XCTUnwrap(data["geminiFocus"] as? [String:Any])
                focusedRow = try XCTUnwrap(focused["row"] as? Int)
                XCTAssertEqual(focusedRow,9)
                XCTAssertEqual(focused["grant"] as? String,String(share.prefix(16)))
                if distinctTitles {
                    XCTAssertEqual(focused["title"] as? String,"Active A")
                    XCTAssertEqual(menu.first?["title"] as? String,"Newer B")
                } else {
                    XCTAssertTrue((focused["title"] as? String)?.hasPrefix("同一段") == true)
                }
                XCTAssertFalse(String(decoding:try MacTab5Protocol.json(focused),as:UTF8.self).contains(selectedTarget))
                XCTAssertEqual(calls.withLock { submissions },0)
                if managedReply {
                    try fixture.sql("UPDATE conversation_summaries SET not_fully_idle=0")
                    publishFresh()
                    XCTAssertNil(try frame()["geminiFocus"])
                }
            }
            let expectedGroups = handoff == .partial ? [0,0,0,0,0,0,1,2] : [0,0,0,0,0,0,1,2,3,4]
            XCTAssertEqual(menu.compactMap{$0["group"] as? Int},expectedGroups)
            XCTAssertEqual(Set(menu.compactMap{$0["project"] as? String}).count,Set(expectedGroups).count)
            XCTAssertEqual(Set(menu.compactMap{$0["title"] as? String}).count,expectedGroups.count)
            XCTAssertTrue(menu.allSatisfy{Set($0.keys)==["group","project","title"]})
            XCTAssertNil(service.antigravityBrowser?.appSelection)
            XCTAssertFalse(FileManager.default.fileExists(atPath:directory.appendingPathComponent("trace").path))
            if switchRoute {
                let original = try XCTUnwrap(data["geminiCatalogRevision"] as? Int)
                let oldDelivery = try call(offset("directory",0)).delivery
                XCTAssertEqual(oldDelivery?(),true)
                if let handoff, handoff != .noLease {
                    XCTAssertEqual(try call(lease(share)).status,200)
                }
                let item = try row(initial)
                let oldID = try XCTUnwrap(item["id"] as? String)
                let oldSnapshot = try XCTUnwrap(item["snapshot"] as? String)
                var select = lease(share,oldID,oldSnapshot)
                select["op"] = "select"
                if handoff == .selected { XCTAssertEqual(try call(select).status,202) }
                let beforeLoss = try service.statusFrame(includeResources:false)
                service.observeUSBInfo(["deviceId":device,"active":"USB","uiPage":8,"saverActive":handoff == .saver ? 1 : 0],
                    requestStarted:ProcessInfo.processInfo.systemUptime,sequence:2)
                func poll() -> (Int, Data, String) {
                    let nonce = MacTab5Protocol.identifier()
                    let proof = MacTab5Protocol.proof(key:key, message:"GET|\(device)|\(nonce)")
                    let response = service.status(device:device, nonce:nonce, proof:proof)
                    return (response.0, response.1, nonce)
                }
                if handoff == .standby || handoff == .active {
                    let bad = MacTab5Protocol.identifier()
                    XCTAssertEqual(service.status(device:device,nonce:bad,proof:"").0,401)
                    if handoff == .standby { state.advanceWall() }
                    let limit = Date().addingTimeInterval(1)
                    var standby = poll()
                    while standby.0 == 503 && Date() < limit { pause(); standby = poll() }
                    guard standby.0 == 200 else { return XCTFail("No authenticated standby status before unplug") }
                    let sealed = try MacTab5Protocol.decrypt(standby.1,key:key,challenge:standby.2)
                    let full = try MacTab5Protocol.object(sealed)
                    let entry = try XCTUnwrap(full["data"] as? [String:Any])
                    if handoff == .standby {
                        XCTAssertEqual(MacTab5Protocol.integer(entry["epochMilliseconds"]),state.wall(),
                                       "TAB5 builds the first projects and project-list clocks from this standby response")
                    }
                    XCTAssertEqual((entry["pcInput"] as? [String:Any])?["session"] as? String,service.session)
                    XCTAssertEqual(entry["geminiCatalogRevision"] as? Int,original)
                    XCTAssertEqual((entry["antigravitySession"] as? [String:String])?["state"],"connected")
                    XCTAssertNil(entry["resource"])
                    XCTAssertEqual(try rpc(lease(share)).status,403)
                    XCTAssertEqual(try rpc(offset("directory",0)).status,403)
                    XCTAssertEqual(oldDelivery?(),true)
                    if handoff == .standby {
                        XCTAssertEqual(service.beginStandbyShutdown(),6.35,accuracy:0.001)
                        XCTAssertEqual(poll().0,503)
                        XCTAssertEqual(try rpc(request("projects")).status,503)
                        XCTAssertEqual(try call(lease(share)).status,200)
                        state.setTick(101)
                        XCTAssertEqual(service.beginStandbyShutdown(),5.35,accuracy:0.001)
                        service.cancelStandbyShutdown()
                        XCTAssertEqual(poll().0,200)
                    }
                } else if handoff == .partial || handoff == .noLease || handoff == .selected {
                    XCTAssertEqual(poll().0,503)
                }
                service.usbState("disconnected")
                XCTAssertEqual(oldDelivery?(),false)
                XCTAssertFalse(service.isCurrentStatusFrame(beforeLoss,pair:pair))
                state.setTick(handoff != nil ? 101.7 : fastHandoff ? 100.5 : 109)
                if handoff == .standby {
                    XCTAssertEqual(try rpc(lease(share)).status,403)
                    XCTAssertEqual(try rpc(request("projects")).status,202)
                    XCTAssertEqual(try call(lease(share)).status,403)
                    XCTAssertEqual(calls.withLock { submissions },0)
                    return
                }
                if fastHandoff {
                    // Even a recently served list cannot bypass the same-link
                    // throttle or reactivate a share when USB reconnects.
                    try live()
                    XCTAssertEqual(try call(lease(share)).status,403)
                    XCTAssertEqual(try call(request("projects")).status,403)
                    service.usbState("disconnected")
                }
                service.publish(snapshot)
                var result: (Int, Data, String)
                if httpPoll {
                    if handoff != nil {
                        // Let the browser's own validity monitor run after USB is lost.
                        RunLoop.current.run(until:Date().addingTimeInterval(0.32))
                    }
                    let server = HTTPStatusServer(port:0, token:{ nil }, tab5:service, loopbackOnly:true, snapshot:{ Data() })
                    try server.start()
                    defer { server.stop() }
                    for _ in 0..<100 where server.boundPort == nil { pause() }
                    let port = try XCTUnwrap(server.boundPort)
                    let nonce = MacTab5Protocol.identifier()
                    let url = try XCTUnwrap(URL(string:"http://127.0.0.1:\(port)/tab5/v1/status"))
                    var req = URLRequest(url:url, timeoutInterval:2)
                    req.setValue(device, forHTTPHeaderField:"X-AIBot-Device")
                    req.setValue(nonce, forHTTPHeaderField:"X-AIBot-Nonce")
                    req.setValue(MacTab5Protocol.proof(key:key, message:"GET|\(device)|\(nonce)"), forHTTPHeaderField:"X-AIBot-Proof")
                    if handoff == .active {
                        req.setValue("0.2.337-ui",forHTTPHeaderField:"X-Tab5-Firmware")
                        req.setValue(MacTab5Protocol.proof(key:key,message:"FIRMWARE|\(nonce)|0.2.337-ui"),forHTTPHeaderField:"X-Tab5-Firmware-Proof")
                    }
                    let done = expectation(description:"First status after USB loss")
                    let expectedSession = service.session
                    let client = URLSession(configuration:.ephemeral)
                    defer { client.invalidateAndCancel() }
                    client.dataTask(with:req) { data, response, _ in
                        defer { done.fulfill() }
                        XCTAssertEqual((response as? HTTPURLResponse)?.statusCode,200)
                        guard let data, let clear = try? MacTab5Protocol.decrypt(data,key:key,challenge:nonce),
                              let expanded = try? MacTab5BLEStatusTests.expandStatus(clear),
                              let body = try? MacTab5Protocol.object(expanded)["data"] as? [String:Any]
                        else { return XCTFail("Missing authenticated frame") }
                        if handoff == .active { XCTAssertLessThan(clear.count,expanded.count) }
                        XCTAssertEqual((body["pcInput"] as? [String:Any])?["session"] as? String,expectedSession)
                        XCTAssertEqual(body["geminiCatalogRevision"] as? Int, original)
                        if handoff?.keepsStatus != true {
                            XCTAssertNil(body["antigravitySession"])
                        } else {
                            XCTAssertEqual(body["antigravitySession"] as? [String:String],
                                           ["scope":"owned_cli_acp","state":"connected"])
                        }
                    }.resume()
                    wait(for:[done],timeout:3)
                    guard let handoff else { return }
                    let sentBy = Date().addingTimeInterval(1)
                    while !server.statusDiagnosticSummary.contains("发送完成 1，发送失败 0"), Date() < sentBy { pause() }
                    XCTAssertTrue(server.statusDiagnosticSummary.contains("发送完成 1，发送失败 0"))
                    XCTAssertEqual(try rpc(lease(share)).status,403)
                    XCTAssertEqual(try rpc(offset("directory",0)).status,403)
                    XCTAssertEqual(try rpc(request("project-list")).status,403)
                    XCTAssertEqual(try rpc(offset("row",0)).status,403)
                    XCTAssertEqual(try rpc(select).status,403)
                    XCTAssertEqual(try rpc(history(share,oldID,oldSnapshot)).status,403)
                    var send = lease(share,oldID,oldSnapshot)
                    send["kind"]="gemini-reply"; send["op"]="send"; send["message"]="synthetic"
                    XCTAssertEqual(try rpc(send).status,403)
                    XCTAssertEqual(oldDelivery?(),false)
                    XCTAssertNil(try frame()["antigravitySession"],"Never publish detached status on USB or BLE")
                    XCTAssertEqual(calls.withLock { submissions },0)
                    guard handoff.keepsStatus else { return }
                    let held = try service.statusFrame(includeResources:false)
                    XCTAssertTrue(service.isCurrentStatusFrame(held,pair:pair))
                    switch handoff {
                    case .active, .stalled:
                        state.advanceWall()
                        XCTAssertEqual(try rpc(request("projects")).status,202)
                        let end = Date().addingTimeInterval(3)
                        var result = try rpc(request("project-list"))
                        while result.status != 200 && Date() < end { pause(); result = try rpc(request("project-list")) }
                        let fresh = try XCTUnwrap(result.body["share"] as? String)
                        XCTAssertNotEqual(fresh,share)
                        // A status sampled before the new grant would make R25
                        // drop the old pixels on its next UI tick.
                        RunLoop.current.run(until:Date().addingTimeInterval(0.08))
                        XCTAssertEqual(poll().0,503)
                        if handoff == .stalled { state.setTick(102.71) } else { publishFresh() }
                        var next = poll()
                        while next.0 == 503 && Date() < end { pause(); next = poll() }
                        XCTAssertEqual(next.0,200)
                        let clear = try MacTab5Protocol.decrypt(next.1,key:key,challenge:next.2)
                        let view = try XCTUnwrap(try MacTab5Protocol.object(clear)["data"] as? [String:Any])
                        XCTAssertEqual(view["geminiCatalogRevision"] as? Int,original)
                        if handoff == .stalled {
                            XCTAssertNil(view["antigravitySession"])
                            XCTAssertEqual(try rpc(lease(share)).status,403)
                            return
                        }
                        XCTAssertEqual((view["antigravitySession"] as? [String:String])?["state"],"connected")
                        var directory = offset("directory",0)
                        directory["share"]=fresh
                        XCTAssertEqual(try rpc(directory).status,200)
                        XCTAssertEqual(try rpc(lease(fresh)).status,200)
                        XCTAssertEqual(try rpc(lease(share)).status,403)
                    case .expire:
                        state.setTick(105.99)
                        service.publish(snapshot)
                        let last = poll()
                        XCTAssertEqual(last.0,200)
                        let packet = try MacTab5Protocol.decrypt(last.1,key:key,challenge:last.2)
                        let body = try XCTUnwrap(try MacTab5Protocol.object(packet)["data"] as? [String:Any])
                        XCTAssertNotNil(body["antigravitySession"])
                        state.setTick(106)
                        // No new publication after the exact lease boundary.
                        // The same authenticated HTTP GET must obtain fresh,
                        // ungranted state without waiting for another poll.
                        let retry = expectation(description:"Detached lease expired")
                        let challenge = MacTab5Protocol.identifier()
                        req.setValue(challenge, forHTTPHeaderField:"X-AIBot-Nonce")
                        req.setValue(MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(challenge)"),forHTTPHeaderField:"X-AIBot-Proof")
                        client.dataTask(with:req) { data,response,_ in
                            defer { retry.fulfill() }
                            XCTAssertEqual((response as? HTTPURLResponse)?.statusCode,200)
                            guard let data, let clear = try? MacTab5Protocol.decrypt(data,key:key,challenge:challenge),
                                  let view = try? MacTab5Protocol.object(clear)["data"] as? [String:Any]
                            else { return XCTFail("Expected a fresh authenticated status") }
                            XCTAssertNil(view["antigravitySession"])
                            XCTAssertEqual(view["geminiCatalogRevision"] as? Int,original)
                        }.resume()
                        wait(for:[retry],timeout:3)
                    case .revoke: service.revokeAntigravityStatus()
                    case .registration: state.setRegistration(2)
                    case .noLease, .saver, .partial, .selected, .standby: XCTFail("Unexpected title handoff")
                    }
                    XCTAssertFalse(service.isCurrentStatusFrame(held,pair:pair))
                    if handoff != .active {
                        XCTAssertNil(try frame()["antigravitySession"])
                        XCTAssertEqual(try rpc(lease(share)).status,403)
                    }
                    XCTAssertNil(service.antigravityBrowser?.appSelection)
                    XCTAssertEqual(calls.withLock { submissions },0)
                    return
                }
                // A verified GET may prefetch titles but cannot itself grant access.
                XCTAssertEqual(poll().0, 503)
                XCTAssertEqual(try rpc(request("projects")).status, 403)
                let deadline = Date().addingTimeInterval(3)
                // Allow the periodic publisher to run between the first GET
                // and the next firmware poll, after the brief publication hold.
                while try frame()["geminiCatalogRevision"] as? Int == 0 && Date() < deadline { pause() }
                let warmed = try XCTUnwrap(try frame()["geminiCatalogRevision"] as? Int)
                XCTAssertEqual(warmed, original, "A change of link does not change the titles")
                state.setTick(fastHandoff ? 102.6 : 111.1)
                service.publish(snapshot)
                XCTAssertEqual(try frame()["geminiCatalogRevision"] as? Int, warmed)
                XCTAssertEqual(try rpc(request("projects")).status, 403)
                result = poll()
                while result.0 == 503 && Date() < deadline {
                    pause()
                    result = poll()
                }
                XCTAssertEqual(result.0, 200)
                let clear = try MacTab5Protocol.decrypt(result.1, key:key, challenge:result.2)
                let payload = try XCTUnwrap(try MacTab5Protocol.object(clear)["data"] as? [String:Any])
                XCTAssertGreaterThan(try XCTUnwrap(payload["geminiCatalogRevision"] as? Int), 0,
                                     "R22 stops reconnecting after a zero Wi-Fi revision")
                XCTAssertNil(payload["antigravitySession"])
                XCTAssertEqual(try rpc(lease(share)).status, 403)
                let opened = try rpc(request("projects"))
                XCTAssertEqual(opened.status, 202)
                guard opened.status == 202 else { return }
                let until = Date().addingTimeInterval(3)
                var next = try rpc(request("project-list"))
                while next.status != 200 && Date() < until {
                    pause()
                    next = try rpc(request("project-list"))
                }
                let fresh = try XCTUnwrap(next.body["share"] as? String)
                XCTAssertNotEqual(fresh, share)
                var dir = offset("directory",0)
                dir["share"] = fresh
                let batch = try rpc(dir)
                XCTAssertEqual(batch.status, 200)
                XCTAssertEqual(batch.body["total"] as? Int, 10)
                XCTAssertEqual(try rpc(lease(fresh)).status, 200)
                XCTAssertNil(service.antigravityBrowser?.appSelection)
                XCTAssertEqual(calls.withLock { submissions },0)
                // Return to USB while Wi-Fi is still fresh. The two grants must
                // not be interchangeable even when the title revision is stable.
                try live()
                XCTAssertEqual(try call(lease(fresh)).status,403)
                XCTAssertEqual(try call(request("projects")).status,202)
                let returned = try XCTUnwrap(try list()["share"] as? String)
                XCTAssertNotEqual(returned,fresh)
                XCTAssertEqual(try call(lease(returned)).status,200)
                XCTAssertEqual(try rpc(lease(fresh)).status,403)
                XCTAssertEqual(try frame()["geminiCatalogRevision"] as? Int, original)
                XCTAssertNil(service.antigravityBrowser?.appSelection)
                XCTAssertEqual(calls.withLock { submissions },0)
                state.setRegistration(2)
                XCTAssertEqual(try call(lease(returned)).status,403)
                XCTAssertEqual(try frame()["geminiCatalogRevision"] as? Int,0)
                let newDeadline = Date().addingTimeInterval(3)
                while try frame()["geminiCatalogRevision"] as? Int == 0 && Date() < newDeadline { pause() }
                let replacement = try XCTUnwrap(try frame()["geminiCatalogRevision"] as? Int)
                XCTAssertGreaterThan(replacement,original)
                service.usbState("disconnected")
                state.setTick(state.tick()+31)
                XCTAssertEqual(try frame()["geminiCatalogRevision"] as? Int,0)
                XCTAssertNil(try frame()["geminiTransportVersion"])
                try live()
                let expiryDeadline = Date().addingTimeInterval(3)
                while try frame()["geminiCatalogRevision"] as? Int == 0 && Date() < expiryDeadline { pause() }
                XCTAssertGreaterThan(try XCTUnwrap(try frame()["geminiCatalogRevision"] as? Int),replacement)
                state.setActivity(false)
                XCTAssertNil(try frame()["geminiCatalogRevision"])
                XCTAssertEqual(try call(request("projects")).status,403)
                return
            }
            XCTAssertEqual(try call(offset("row",10)).status,403)
            XCTAssertEqual(try rpc(offset("row",9),transport:link=="USB" ? "BLE":"USB").status,403)
            let selected = try row(call(offset("row",XCTUnwrap(focusedRow))).body)
            XCTAssertEqual(selected["title"] as? String,menu[9]["title"] as? String)
            let id = try XCTUnwrap(selected["id"] as? String)
            var select = lease(share,id,try XCTUnwrap(selected["snapshot"] as? String))
            select["op"]="select"
            XCTAssertEqual(try call(select).status,202)
            let ready = try row(list())
            let revision = try XCTUnwrap(ready["snapshot"] as? String)
            XCTAssertEqual(service.antigravityBrowser?.appSelection?.entry.choice.id, selectedTarget)
            XCTAssertEqual(ready["turnCount"] as? Int,6)
            XCTAssertEqual(ready["id"] as? String,id)
            XCTAssertEqual(try call(select).status,403)
            XCTAssertEqual(try call(lease(share,id,revision)).status,200)
            var reply = lease(share,id,revision)
            reply["kind"]="gemini-reply"
            if managedReply {
                XCTAssertEqual(try call(reply).body["reply"] as? String,"ready")
                var send = reply
                send["op"] = "send"
                send["message"] = "hello 中文"
                senderOnline = false
                XCTAssertNil(try frame()["geminiReplyVersion"])
                XCTAssertEqual(try call(send).body["reply"] as? String,"offline")
                XCTAssertEqual(calls.withLock { submissions },0)
                senderOnline = true
                XCTAssertEqual(try frame()["geminiReplyVersion"] as? Int,1)
                XCTAssertEqual(try call(send).body["reply"] as? String,"pending")
                _ = try call(send)
                let deadline = Date().addingTimeInterval(2)
                while try call(reply).body["reply"] as? String == "pending" && Date() < deadline { pause() }
                XCTAssertEqual(try call(reply).body["reply"] as? String,"sent")
                XCTAssertEqual(calls.withLock { submissions },1)
                return
            }
            XCTAssertEqual(try call(reply).body["reply"] as? String,"readonly")
            for i in (0...5).reversed() {
                XCTAssertEqual(try call(history(share,id,revision,i)).body["turn"] as? Int,i)
            }
            for _ in 0..<18 { XCTAssertEqual(try call(lease(share)).status,200) }
            XCTAssertEqual(try row(list())["id"] as? String,id)
            let latest = try call(history(share,id,revision,5))
            XCTAssertEqual((latest.body["entries"] as? [[String:Any]])?.last?["text"] as? String,"Answer 5")
            XCTAssertEqual(latest.delivery?(),true)
            XCTAssertEqual(refreshes,2, "lease renewals must not force more frames")
            XCTAssertEqual(calls.withLock { submissions },0)
            try fixture?.sql("UPDATE conversation_summaries SET not_fully_idle=0")
            publishFresh()
            XCTAssertNil(try frame()["geminiFocus"])
            if link=="USB" { service.usbState("offline") }
            else if link=="BLE" { service.bleState("offline") }
            else { service.setLANReady(false); service.setLANReady(true) }
            state.setTick(109)
            service.publish(snapshot)
            try live()
            XCTAssertEqual(latest.delivery?(),false)
            XCTAssertEqual(try call(lease(share)).status,403)
            XCTAssertEqual(try call(request("projects")).status,202)
            let again = try list()
            XCTAssertNotEqual(again["share"] as? String,share)
            XCTAssertNil(try row(again)["turnCount"])
            XCTAssertNil(service.antigravityBrowser?.appSelection)
            let liveTitles = try call(request("project-list"))
            state.setActivity(false)
            XCTAssertEqual(liveTitles.delivery?(),false)
            XCTAssertEqual(try call(request("projects")).status,403)
            XCTAssertNil(try frame()["geminiCatalogRevision"])
            XCTAssertEqual(submissions,0)
            return
        }
        let startOp=direct ? "catalog":"request"
        XCTAssertEqual(try rpc(request(startOp)).status,403) // no fresh Wi-Fi
        try observeLink()
        XCTAssertEqual(try rpc(request(startOp),transport:"USB").status,403)
        XCTAssertEqual(try rpc(request(startOp),transport:"BLE").status,403)
        XCTAssertEqual(try rpc(request(startOp),guarded:false).status,403)
        var extraRequest=request(startOp);extraRequest["cwd"]="/Synthetic/Forbidden"
        XCTAssertEqual(try rpc(extraRequest).status,400)
        let duplicateBytes=Data(("{\"kind\":\"antigravity-read\",\"v\":2,\"op\":\"send\",\"op\":\"request\",\"session\":\""+service.session+"\",\"issuedAt\":\(state.wall())}").utf8)
        let duplicateNonce=MacTab5Protocol.identifier()
        let duplicatePacket=try MacTab5Protocol.encrypt(duplicateBytes,key:key,challenge:duplicateNonce)
        let duplicateProof=MacTab5Protocol.proof(key:key,message:"POST|/tab5/v1/rpc|\(device)|\(duplicateNonce)|\(MacTab5Protocol.sha256(duplicatePacket))")
        let duplicateRejected=service.rpc(device:device,nonce:duplicateNonce,proof:duplicateProof,packet:duplicatePacket,
            transport:"Wi-Fi",reviewedDelivery:{_ in XCTFail("duplicate fields delivered")})
        XCTAssertTrue([400,401].contains(duplicateRejected.0)) // OS JSON parser may reject before strict wire validation
        var expiredRequest=request(startOp);expiredRequest["issuedAt"]=state.wall()-7000
        XCTAssertEqual(try rpc(expiredRequest).status,409)
        if direct {
            state.setRegistration(nil)
            XCTAssertEqual(try rpc(request(startOp)).status,403)
            XCTAssertNil(service.antigravityBrowser)
            state.setRegistration(2)
            let tap=try rpc(request(startOp))
            XCTAssertEqual(tap.status,202)
            let deadline=Date().addingTimeInterval(5)
            while service.antigravityBrowser?.catalog()==nil && Date()<deadline {
                RunLoop.current.run(until:Date().addingTimeInterval(0.01))
            }
            let browser=try XCTUnwrap(service.antigravityBrowser)
            let row=try XCTUnwrap(browser.catalog()?.first)
            XCTAssertEqual(row.title,"Demo")
            XCTAssertTrue(requested.isEmpty)
            XCTAssertEqual(try rpc(request("send")).status,400)
            XCTAssertEqual(try rpc(request("request")).status,400)
            XCTAssertEqual(try rpc(request("browse")).status,400)
            func catalog() throws -> [[String:Any]] {
                let until=Date().addingTimeInterval(5)
                repeat {
                    let result=try rpc(request("project-list"))
                    if result.status==200 {return try XCTUnwrap(result.body["sessions"] as? [[String:Any]])}
                    XCTAssertEqual(result.status,403)
                    RunLoop.current.run(until:Date().addingTimeInterval(0.02))
                } while Date()<until
                throw MacTab5Error.unavailable
            }
            let rows=try catalog()
            XCTAssertEqual(rows.count,2)
            for item in rows { XCTAssertEqual(Set(item.keys),Set(["id","snapshot","title"])) }
            let firstPage=try rpc(request("project-list"))
            let share=try XCTUnwrap(firstPage.body["share"] as? String)
            let trace=directory.appendingPathComponent("trace")
            if !app { XCTAssertEqual(try String(contentsOf:trace,encoding:.utf8),"session/list\n") }
            let firstID=try XCTUnwrap(rows[0]["id"] as? String)
            let firstSnapshot=try XCTUnwrap(rows[0]["snapshot"] as? String)
            func select(_ id:String,_ snapshot:String)->[String:Any]{
                var payload=lease(share,id,snapshot);payload["op"]="select";return payload
            }
            XCTAssertEqual(try rpc(select(firstID,MacTab5Protocol.identifier())).status,403)
            XCTAssertEqual(try rpc(select(firstID,firstSnapshot),transport:"USB").status,403)
            XCTAssertEqual(try rpc(select(firstID,firstSnapshot)).status,202)
            XCTAssertFalse(firstPage.delivery?() ?? true)
            XCTAssertEqual(try rpc(select(firstID,firstSnapshot)).status,403)
            let loaded=try catalog()
            if app, let fixture, let target {
                let frame = try MacTab5Protocol.object(service.frame(includeResources:false))
                XCTAssertEqual((frame["data"] as? [String:Any])?["geminiReplyVersion"] as? Int, 1)
                XCTAssertFalse(FileManager.default.fileExists(atPath:trace.path))
                XCTAssertEqual(loaded[0]["turnCount"] as? Int,2)
                XCTAssertEqual(loaded[0]["messageCount"] as? Int,4)
                XCTAssertGreaterThan(try XCTUnwrap(loaded[0]["pageCount"] as? Int),2)
                let revision = try XCTUnwrap(loaded[0]["snapshot"] as? String)
                let latest = try rpc(history(share,firstID,revision,1))
                let entries = try XCTUnwrap(latest.body["entries"] as? [[String:Any]])
                XCTAssertEqual(entries.compactMap { $0["text"] as? String }, ["second request","latest reply"])
                let encoded = String(decoding:try MacTab5Protocol.json(firstPage.body),as:UTF8.self)
                XCTAssertFalse(encoded.contains(target) || encoded.contains(directory.path))
                var query = lease(share,firstID,revision)
                query["kind"] = "gemini-reply"
                XCTAssertEqual(try rpc(query).body["reply"] as? String,"ready")
                var send = query
                send["op"] = "send"
                XCTAssertEqual(try rpc(send).status,400)
                for invalid in ["","  ","a\u{0}b",String(repeating:"字",count:667)] {
                    send["message"] = invalid
                    XCTAssertEqual(try rpc(send).status,400)
                }
                send["message"] = "hello 中文"
                for key in send.keys {
                    var missing = send
                    missing[key] = nil
                    XCTAssertNotEqual(try rpc(missing).status,200)
                }
                for key in ["share","id","snapshot"] {
                    var wrong = send
                    wrong[key] = MacTab5Protocol.identifier()
                    XCTAssertEqual(try rpc(wrong).status,403)
                }
                var wrong = send
                wrong["id"] = loaded[1]["id"]
                XCTAssertEqual(try rpc(wrong).status,403)
                wrong = send
                wrong["issuedAt"] = state.wall() - 6001
                XCTAssertEqual(try rpc(wrong).status,409)
                wrong = send
                wrong["cwd"] = directory.path
                XCTAssertEqual(try rpc(wrong).status,400)
                for transport in ["USB","BLE"] { XCTAssertEqual(try rpc(send,transport:transport).status,403) }
                let alien = try seal(send)
                XCTAssertNotEqual(service.rpc(device:"other",nonce:alien.nonce,proof:alien.proof,packet:alien.packet,
                                              transport:"Wi-Fi",reviewedDelivery:{_ in}).0,200)
                XCTAssertEqual(try rpc(send).body["reply"] as? String,"pending")
                _ = try rpc(send)
                let deadline = Date().addingTimeInterval(2)
                while try rpc(query).body["reply"] as? String == "pending" && Date() < deadline {
                    RunLoop.current.run(until:Date().addingTimeInterval(0.02))
                }
                XCTAssertEqual(try rpc(send).body["reply"] as? String,"sent")
                calls.lock(); let count = submissions; calls.unlock()
                XCTAssertEqual(count,1)
                try fixture.append(target,5,"new turn")
                XCTAssertEqual(try rpc(select(firstID,revision)).status,202)
                let updated = try catalog()
                XCTAssertNotEqual(updated[0]["snapshot"] as? String, revision)
                XCTAssertEqual(updated[0]["turnCount"] as? Int,3)
                XCTAssertEqual(try rpc(send).status,403)
                let next = try XCTUnwrap(updated[0]["snapshot"] as? String)
                send["snapshot"] = next
                state.setRegistration(nil)
                XCTAssertEqual(try rpc(send).status,403)
                XCTAssertFalse(latest.delivery?() ?? true)
                return
            }
            XCTAssertEqual(loaded[0]["turnCount"] as? Int,1)
            XCTAssertNil(loaded[1]["turnCount"])
            let revision=try XCTUnwrap(loaded[0]["snapshot"] as? String)
            XCTAssertNotEqual(firstSnapshot,revision)
            let answer=try rpc(history(share,firstID,revision))
            XCTAssertEqual((answer.body["entries"] as? [[String:Any]])?.first?["text"] as? String,"Question first")
            let secondID=try XCTUnwrap(loaded[1]["id"] as? String)
            let secondSnapshot=try XCTUnwrap(loaded[1]["snapshot"] as? String)
            XCTAssertNotEqual(secondSnapshot,rows[1]["snapshot"] as? String)
            XCTAssertEqual(try rpc(select(secondID,secondSnapshot)).status,202)
            XCTAssertFalse(answer.delivery?() ?? true)
            XCTAssertEqual(try rpc(history(share,firstID,revision)).status,403)
            let switched=try catalog()
            XCTAssertNil(switched[0]["turnCount"])
            let secondRevision=try XCTUnwrap(switched[1]["snapshot"] as? String)
            let other=try rpc(history(share,secondID,secondRevision))
            XCTAssertEqual((other.body["entries"] as? [[String:Any]])?.first?["text"] as? String,"Question second")
            var cliSend = lease(share, secondID, secondRevision)
            cliSend["kind"] = "gemini-reply"
            cliSend["op"] = "send"
            cliSend["message"] = "test"
            XCTAssertEqual(try rpc(cliSend).body["reply"] as? String, "readonly")
            XCTAssertEqual(try String(contentsOf:trace,encoding:.utf8),"session/list\nsession/list\nsession/load\nfirst\nsession/list\nsession/load\nsecond\n")
            state.setRegistration(nil)
            XCTAssertFalse(tap.delivery?() ?? true)
            XCTAssertFalse(other.delivery?() ?? true)
            XCTAssertNil(browser.catalog())
            state.setRegistration(3)
            XCTAssertFalse(browser.select(project:row.projectID,id:row.id))
            XCTAssertEqual(try rpc(history(share,secondID,secondRevision)).status,403)
            return
        }
        let firstRequestReady=expectation(description:"one local chooser")
        requestReady=firstRequestReady
        let pending=try rpc(request("request"))
        XCTAssertEqual(pending.status,202);XCTAssertEqual(Set(pending.body.keys),Set(["v","pending"]))
        XCTAssertEqual(pending.body["pending"] as? Bool,true);XCTAssertEqual(pending.delivery?(),true)
        XCTAssertEqual(try rpc(request("request")).status,202) // no duplicate window
        let duplicate=try seal(request("request"))
        let first=service.rpc(device:device,nonce:duplicate.nonce,proof:duplicate.proof,packet:duplicate.packet,transport:"Wi-Fi",reviewedDelivery:{_ in})
        XCTAssertEqual(first.0,200)
        let replayed=service.rpc(device:device,nonce:duplicate.nonce,proof:duplicate.proof,packet:duplicate.packet,transport:"Wi-Fi",reviewedDelivery:{_ in XCTFail("replayed authorization delivered")})
        XCTAssertEqual(try MacTab5Protocol.object(MacTab5Protocol.decrypt(replayed.1,key:key,challenge:duplicate.nonce))["status"] as? Int,409)
        XCTAssertEqual(try rpc(request("project-list")).status,403)
        wait(for:[firstRequestReady],timeout:2);requestReady=nil
        XCTAssertEqual(requested.count,1)
        let localRequest=try XCTUnwrap(requested.last)
        XCTAssertTrue(service.antigravityReadRequestCurrent(localRequest))
        XCTAssertTrue(service.enableAntigravityStatus(.connected,connection:owner,request:localRequest))
        try observeLink()
        let localConsent=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner,request:localRequest))
        XCTAssertFalse(service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:localConsent,projectTitle:"/private/path",request:localRequest))
        XCTAssertTrue(service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:localConsent,projectTitle:"Synthetic Project",request:localRequest))
        XCTAssertEqual(try rpc(request("project-list")).status,403) // request predates local approval
        state.advanceWall()
        let projectList=try rpc(request("project-list"))
        XCTAssertEqual(projectList.status,200);XCTAssertEqual(projectList.delivery?(),true)
        XCTAssertEqual(Set(projectList.body.keys),Set(["v","share","project","sessions"]))
        let project=try XCTUnwrap(projectList.body["project"] as? [String:Any])
        XCTAssertEqual(Set(project.keys),Set(["id","title"]));XCTAssertEqual(project["title"] as? String,"Synthetic Project")
        XCTAssertEqual((project["id"] as? String)?.count,32)
        XCTAssertEqual(Set(try rpc(request("list")).body.keys),Set(["v","share","sessions"]))
        let previousShare=try XCTUnwrap(projectList.body["share"] as? String)
        let previous=try XCTUnwrap((projectList.body["sessions"] as? [[String:Any]])?.first)
        let previousID=try XCTUnwrap(previous["id"] as? String),previousSnapshot=try XCTUnwrap(previous["snapshot"] as? String)

        // New explicit request replaces an already authorized project. A
        // stale chooser or old grant cannot re-open/publish after replacement.
        state.setTick(106)
        // At exactly six seconds, the previous sampled frame is no
        // longer fresh. Reject it before modeling the manager's new
        // publication; the test must not relax the sample-age fence.
        let staleNonce=MacTab5Protocol.identifier()
        let stalePublication=service.status(device:device,nonce:staleNonce,
            proof:MacTab5Protocol.proof(key:key,message:"GET|\(device)|\(staleNonce)"))
        XCTAssertEqual(stalePublication.0,503)
        XCTAssertTrue(stalePublication.1.isEmpty)
        service.publish(snapshot)
        let secondRequestReady=expectation(description:"replacement local chooser")
        requestReady=secondRequestReady
        XCTAssertEqual(try rpc(request("request")).status,202)
        XCTAssertFalse(service.antigravityReadRequestCurrent(localRequest))
        XCTAssertEqual(projectList.delivery?(),false)
        XCTAssertEqual(try rpc(request("list")).status,403)
        XCTAssertEqual(try rpc(history(previousShare,previousID,previousSnapshot)).status,403)
        XCTAssertEqual(try rpc(lease(previousShare)).status,403)
        XCTAssertFalse(service.enableAntigravityStatus(.connected,connection:owner,request:localRequest))
        XCTAssertFalse(service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:localConsent,projectTitle:"Old grant",request:localRequest))
        service.finishAntigravityReadRequest(localRequest)
        wait(for:[secondRequestReady],timeout:2);requestReady=nil
        XCTAssertEqual(requested.count,2)
        let replacementRequest=try XCTUnwrap(requested.last)
        XCTAssertTrue(service.antigravityReadRequestCurrent(replacementRequest))
        XCTAssertTrue(service.enableAntigravityStatus(.connected,connection:owner,request:replacementRequest))
        try observeLink()
        let replacementConsent=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner,request:replacementRequest))
        XCTAssertTrue(service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:replacementConsent,projectTitle:"Second Project",request:replacementRequest))
        state.advanceWall()
        let replacementProject=try rpc(request("project-list"))
        let replaced=try XCTUnwrap(replacementProject.body["project"] as? [String:Any])
        XCTAssertEqual(replaced["title"] as? String,"Second Project")
        XCTAssertNotEqual(replaced["id"] as? String,project["id"] as? String)
        XCTAssertNotEqual(replacementProject.body["share"] as? String,previousShare)
        service.finishAntigravityReadRequest(replacementRequest)
        XCTAssertEqual(replacementProject.delivery?(),false)
        XCTAssertFalse(service.antigravityReadRequestCurrent(replacementRequest))
        XCTAssertEqual(try rpc(request("project-list")).status,403)

        // Binding loss before the queued callback is processed prevents any UI.
        state.setTick(112)
        let stalePending=try rpc(request("request"))
        XCTAssertEqual(stalePending.status,202)
        state.setActivity(false)
        XCTAssertEqual(stalePending.delivery?(),false)
        RunLoop.main.run(until:Date().addingTimeInterval(0.05))
        XCTAssertEqual(requested.count,2)
        state.setActivity(true)
        state.setTick(118);service.publish(snapshot);try observeLink()
        let recoveredPending=try rpc(request("request"))
        XCTAssertEqual(recoveredPending.status,202)
        // Simulate a suspended main queue: no ticket check occurs during the
        // freshness gap, then a verified status packet restores connectivity.
        state.setTick(127);service.publish(snapshot);try observeLink()
        XCTAssertEqual(recoveredPending.delivery?(),false)
        RunLoop.main.run(until:Date().addingTimeInterval(0.05))
        XCTAssertEqual(requested.count,2)

        let expiredPending=try rpc(request("request"))
        XCTAssertEqual(expiredPending.status,202)
        // Keep every synthetic heartbeat fresh so only the request TTL
        // expires. The queued callback still cannot open a chooser.
        for tick in stride(from:133,through:247,by:6) {
            state.setTick(Double(tick));service.publish(snapshot);try observeLink()
        }
        XCTAssertEqual(expiredPending.delivery?(),false) // 120s ticket expires
        RunLoop.main.run(until:Date().addingTimeInterval(0.05))
        XCTAssertEqual(requested.count,2)
        state.setTick(100) // restore original synthetic legacy fixture clock
        service.publish(snapshot);try grantStatus()
        XCTAssertEqual(try rpc(request("list")).status,403)
        let legacyRecipient=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner))
        XCTAssertFalse(service.enableAntigravityHistory(owner:owner,snapshots:approvedBatch,recipient:legacyRecipient,projectTitle:"Project without request"))
        let oldListRequest=request("list")
        XCTAssertTrue(begin(false))
        XCTAssertEqual(try rpc(request("list")).status,403)
        state.advanceWall()
        XCTAssertEqual(try rpc(oldListRequest).status,403)
        let list=try rpc(request("list"))
        XCTAssertEqual(list.status,200);XCTAssertEqual(list.delivery?(),true)
        XCTAssertEqual(Set(list.body.keys),Set(["v","share","sessions"]));XCTAssertEqual(list.body["v"] as? Int,2)
        let share=try XCTUnwrap(list.body["share"] as? String)
        let entries=try XCTUnwrap(list.body["sessions"] as? [[String:Any]])
        XCTAssertEqual(entries.count,2)
        XCTAssertEqual(Set(entries[0].keys),Set(["id","snapshot","title","messageCount","turnCount","pageCount","filtered","truncated"]))
        XCTAssertEqual(entries[0]["title"] as? String,approved.title);XCTAssertEqual(entries[0]["turnCount"] as? Int,2)
        XCTAssertEqual(entries[0]["messageCount"] as? Int,4);XCTAssertEqual(entries[0]["filtered"] as? Bool,true)
        XCTAssertEqual(entries[0]["truncated"] as? Bool,true)
        let alias=try XCTUnwrap(entries[0]["id"] as? String),revision=try XCTUnwrap(entries[0]["snapshot"] as? String)
        let alias2=try XCTUnwrap(entries[1]["id"] as? String),revision2=try XCTUnwrap(entries[1]["snapshot"] as? String)
        let selected=try rpc(history(share,alias,revision))
        XCTAssertEqual(selected.status,200);XCTAssertEqual(selected.delivery?(),true)
        XCTAssertEqual(Set(selected.body.keys),Set(["v","share","id","snapshot","turn","turnCount","page","pageCount","entries"]))
        XCTAssertEqual(selected.body["share"] as? String,share);XCTAssertEqual(selected.body["id"] as? String,alias)
        XCTAssertEqual(selected.body["snapshot"] as? String,revision)
        XCTAssertEqual(selected.body["turn"] as? Int,0);XCTAssertEqual(selected.body["turnCount"] as? Int,2)
        let messages=try XCTUnwrap(selected.body["entries"] as? [[String:Any]])
        XCTAssertEqual(messages.count,2)
        XCTAssertEqual(messages[0]["text"] as? String,"Synthetic question")
        XCTAssertEqual(messages[1]["text"] as? String,"Reviewed synthetic answer")
        let nextTurn=try rpc(history(share,alias,revision,1))
        XCTAssertEqual(nextTurn.status,200);XCTAssertEqual(nextTurn.body["turn"] as? Int,1)
        XCTAssertGreaterThan(nextTurn.body["pageCount"] as? Int ?? 0,1)
        let nextMessages=try XCTUnwrap(nextTurn.body["entries"] as? [[String:Any]])
        XCTAssertEqual(nextMessages.first?["message"] as? Int,2)
        let nextPage=try rpc(history(share,alias,revision,1,1))
        XCTAssertEqual(nextPage.status,200);XCTAssertEqual(nextPage.body["page"] as? Int,1)
        XCTAssertEqual(nextPage.body["pageCount"] as? Int,nextTurn.body["pageCount"] as? Int)
        let switched=try rpc(history(share,alias2,revision2))
        XCTAssertEqual(switched.status,200)
        XCTAssertEqual((switched.body["entries"] as? [[String:Any]])?.first?["text"] as? String,"Second session text")
        let listLease=try rpc(lease(share)),detailLease=try rpc(lease(share,alias,revision))
        XCTAssertEqual(listLease.status,200);XCTAssertEqual(Set(listLease.body.keys),Set(["v","share"]))
        XCTAssertEqual(detailLease.status,200);XCTAssertEqual(Set(detailLease.body.keys),Set(["v","share","id","snapshot"]))
        XCTAssertEqual(detailLease.body["snapshot"] as? String,revision)
        XCTAssertEqual(try rpc(lease(share,alias,revision2)).status,403)
        XCTAssertEqual(try rpc(lease(share,alias)).status,400)
        XCTAssertEqual(try rpc(history(share,String(repeating:"0",count:32),revision)).status,403)
        XCTAssertEqual(try rpc(history(String(repeating:"0",count:32),alias,revision)).status,403)
        XCTAssertEqual(try rpc(history(share,alias,revision2)).status,403)
        XCTAssertEqual(try rpc(history(share,alias,revision,2)).status,403)
        XCTAssertEqual(try rpc(history(share,alias,revision,0,999)).status,403)
        XCTAssertEqual(try rpc(request("list"),transport:"USB").status,403)
        XCTAssertEqual(try rpc(request("list"),transport:"BLE").status,403)
        XCTAssertEqual(try rpc(request("list"),guarded:false).status,403)
        XCTAssertEqual(try rpc(request("send")).status,400)
        var extra=history(share,alias,revision);extra["message"]="Never accepted"
        XCTAssertEqual(try rpc(extra).status,400)
        var stale=request("list");stale["issuedAt"]=state.wall()-7000
        XCTAssertEqual(try rpc(stale).status,409)
        var future=request("list");future["v"]=1
        XCTAssertEqual(try rpc(future).status,400)

        let signed = try seal(request("list"))
        XCTAssertEqual(service.rpc(device:"ffffffffffff",nonce:signed.nonce,proof:signed.proof,packet:signed.packet,
            transport:"Wi-Fi",reviewedDelivery:{_ in XCTFail("wrong device delivery")}).0,401)
        XCTAssertEqual(service.rpc(device:device,nonce:signed.nonce,proof:String(repeating:"0",count:64),packet:signed.packet,
            transport:"Wi-Fi",reviewedDelivery:{_ in XCTFail("forged proof delivery")}).0,401)
        XCTAssertEqual(service.rpc(device:device,nonce:signed.nonce,proof:signed.proof,packet:signed.packet,
            transport:"Wi-Fi",reviewedDelivery:{_ in}).0,200)
        let replay = service.rpc(device:device,nonce:signed.nonce,proof:signed.proof,packet:signed.packet,
            transport:"Wi-Fi",reviewedDelivery:{_ in XCTFail("replayed delivery")})
        let replayBody = try MacTab5Protocol.object(MacTab5Protocol.decrypt(replay.1,key:key,challenge:signed.nonce))
        XCTAssertEqual(replayBody["status"] as? Int,409)
        let statusText = String(decoding:try service.frame(includeResources:false),as:UTF8.self)
        XCTAssertFalse(statusText.contains(approved.title));XCTAssertFalse(statusText.contains("Reviewed synthetic answer"))
        XCTAssertFalse(statusText.contains(share));XCTAssertFalse(statusText.contains(alias))
        service.revokeAntigravityPreview(owner:owner)
        XCTAssertEqual(selected.delivery?(),false);XCTAssertEqual(list.delivery?(),false)
        XCTAssertEqual(detailLease.delivery?(),false);XCTAssertEqual(try rpc(lease(share)).status,403)
        XCTAssertEqual(try rpc(request("list")).status,403)
        XCTAssertFalse(service.updateAntigravityPreview(owner:owner,connected:true))
        XCTAssertTrue(begin())
        let renewed = try rpc(request("list"))
        XCTAssertNotEqual(renewed.body["share"] as? String,share)
        XCTAssertEqual(try rpc(history(share,alias,revision)).status,403)
        XCTAssertFalse(service.updateAntigravityPreview(owner:owner,connected:false));XCTAssertEqual(renewed.delivery?(),false)
        XCTAssertTrue(begin())
        state.setTick(103)
        XCTAssertEqual(try rpc(request("list")).status,403)
        XCTAssertFalse(service.updateAntigravityPreview(owner:owner,connected:true))
        service.publish(snapshot);try grantStatus()
        XCTAssertTrue(begin())
        state.setRegistration(nil)
        XCTAssertEqual(try rpc(request("list")).status,403)
        state.setRegistration(2)
        XCTAssertEqual(try rpc(request("list")).status,403)
        try grantStatus()
        XCTAssertTrue(begin())
        state.setActivity(false)
        XCTAssertEqual(try rpc(request("list")).status,403)
        state.setActivity(true)
        XCTAssertEqual(try rpc(request("list")).status,403)
        try grantStatus()
        let statusToken=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner))
        service.revokeAntigravityStatus();try grantStatus()
        XCTAssertFalse(service.enableAntigravityPreview(owner:owner,preview:approved,recipient:statusToken))
        XCTAssertTrue(begin())
        let pairLease = try rpc(request("list"))
        let modalToken=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner))
        let replacement = try service.preparePairing(device:device,path:"/dev/cu.reviewed-replacement")
        XCTAssertEqual(pairLease.delivery?(),false)
        XCTAssertEqual(try rpc(request("list")).status,401)
        try service.confirmPairing(replacement)
        service.publish(snapshot);try grantStatus()
        XCTAssertEqual(try rpc(request("list")).status,403)
        XCTAssertFalse(service.updateAntigravityPreview(owner:owner,connected:true))
        XCTAssertFalse(service.enableAntigravityPreview(owner:owner,preview:approved,recipient:modalToken))
        let lanToken=try XCTUnwrap(service.captureAntigravityPreviewRecipient(owner:owner))
        service.setLANReady(false);service.setLANReady(true)
        XCTAssertNil(service.captureAntigravityPreviewRecipient(owner:owner))
        try observeLink()
        XCTAssertFalse(service.enableAntigravityPreview(owner:owner,preview:approved,recipient:lanToken))
        XCTAssertTrue(begin())
        service.setLANReady(false)
        XCTAssertEqual(try rpc(request("list")).status,403)
        XCTAssertFalse(service.updateAntigravityPreview(owner:owner,connected:true))
    }
}
