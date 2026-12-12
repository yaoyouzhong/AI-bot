import AppKit

final class MacAntigravitySessionWindow: NSWindowController, NSWindowDelegate, NSTextViewDelegate {
    private let executable = NSTextField(), workspace = NSTextField(), draft = NSTextView()
    private let status = NSTextField(wrappingLabelWithString: "")
    private let start = NSButton(), disconnect = NSButton(), copyDraftButton = NSButton(), guide = NSButton()
    private let browseSavedButton=NSButton(), reviewHistoryButton=NSButton()
    private let chooseExecutable = NSButton(), chooseWorkspace = NSButton()
    private let shareStatus = UiText.checkbox("antigravity.session.share_tab5_status")
    private let sharePreview = UiText.checkbox("antigravity.session.share_reviewed")
    private weak var previewOwner: MacAntigravityAcpConnection?
    private var sharedPreview: [MacAntigravityApprovedPreview]?
    private weak var tab5: MacTab5Service?
    private var connection: MacAntigravityAcpConnection?
    private var browseConnection: MacAntigravityAcpConnection?
    private var localNotice: MacAntigravitySessionState?
    private var reviewedPreview: [MacAntigravityApprovedPreview]?
    private let previewOnly: Bool
    private let requestedReadOnly: Bool
    private let authorizationRequest:AnyObject?
    private var mayUseRequest:Bool {
        !requestedReadOnly || (authorizationRequest.map { tab5?.antigravityReadRequestCurrent($0)==true } ?? false)
    }
    static func projectTitle(workspace:String,english:Bool)->String {
        let name=URL(fileURLWithPath:workspace).lastPathComponent
        return MacAntigravityPreviewText.safe(name,limit:MacAntigravityPreviewText.projectTitleBytes) ?? (english ? "Project":"项目")
    }
    private var previewState: MacAntigravitySessionState?

    init(previewOnly: Bool = false, tab5: MacTab5Service? = nil, requestedReadOnly:Bool=false, authorizationRequest:AnyObject?=nil) {
        self.previewOnly = previewOnly; self.tab5 = previewOnly ? nil:tab5
        self.requestedReadOnly=requestedReadOnly;self.authorizationRequest=authorizationRequest
        let panel = NSWindow(contentRect: NSRect(x: 0,y: 0,width: 700,height: 760),
            styleMask: [.titled,.closable,.miniaturizable,.resizable], backing: .buffered, defer: false)
        panel.contentMinSize = NSSize(width: 620,height: 710)
        panel.isReleasedWhenClosed = false
        super.init(window: panel)
        panel.delegate = self
        status.identifier = .init("antigravity-status")
        start.identifier = .init("antigravity-start")
        disconnect.identifier = .init("antigravity-disconnect")
        copyDraftButton.identifier = .init("antigravity-copy")
        browseSavedButton.identifier = .init("antigravity-browse-saved")
        reviewHistoryButton.identifier = .init("antigravity-review-history")
        UiText.bind(panel) { $0.title = UiText.get(requestedReadOnly ? "antigravity.session.request_title":"antigravity.session.title") }
        let root = NSView()
        panel.contentView = root
        let stack = NSStackView(); stack.orientation = .vertical; stack.alignment = .leading; stack.spacing = 8
        stack.translatesAutoresizingMaskIntoConstraints = false; root.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: 16),
            stack.trailingAnchor.constraint(equalTo: root.trailingAnchor, constant: -16),
            stack.topAnchor.constraint(equalTo: root.topAnchor, constant: 16),
            stack.bottomAnchor.constraint(equalTo: root.bottomAnchor, constant: -16)
        ])
        func add(_ view: NSView, minimumHeight: CGFloat? = nil) {
            stack.addArrangedSubview(view)
            view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
            if let minimumHeight { view.heightAnchor.constraint(greaterThanOrEqualToConstant: minimumHeight).isActive = true }
        }
        func label(_ key: String) -> NSTextField {
            let field = NSTextField(wrappingLabelWithString: ""); field.font = .systemFont(ofSize: NSFont.systemFontSize)
            field.textColor = .labelColor; UiText.bind(field) { $0.stringValue = UiText.get(key) }
            return field
        }
        func button(_ control: NSButton, _ key: String, _ action: Selector) {
            control.bezelStyle = .rounded; control.target = self; control.action = action
            UiText.bind(control) { $0.title = UiText.get(key) }
            control.setContentCompressionResistancePriority(.required, for: .horizontal)
            control.heightAnchor.constraint(greaterThanOrEqualToConstant: 32).isActive = true
        }
        func path(_ field: NSTextField, _ control: NSButton) -> NSStackView {
            field.isEditable = false; field.isSelectable = true; field.lineBreakMode = .byTruncatingMiddle
            field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            let row = NSStackView(views: [field,control]); row.orientation = .horizontal; row.spacing = 8
            return row
        }
        func row(_ views: [NSView]) -> NSStackView {
            let row = NSStackView(views: views); row.orientation = .horizontal; row.spacing = 8; return row
        }
        add(label(requestedReadOnly ? "antigravity.session.request_scope":"antigravity.session.scope"), minimumHeight: 68)
        add(label("antigravity.session.executable"))
        button(chooseExecutable,"antigravity.session.browse",#selector(selectExecutable))
        add(path(executable,chooseExecutable),minimumHeight:32)
        add(label("antigravity.session.workspace"))
        button(chooseWorkspace,"antigravity.session.browse",#selector(selectWorkspace))
        add(path(workspace,chooseWorkspace),minimumHeight:32)

        if !requestedReadOnly {button(start,"antigravity.session.start",#selector(connect))}
        button(disconnect,"antigravity.session.disconnect",#selector(stop))
        status.setContentHuggingPriority(.defaultLow, for: .horizontal)
        status.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        add(status,minimumHeight:24)
        let actionsSpacer=NSView();actionsSpacer.setContentHuggingPriority(.defaultLow,for:.horizontal)
        add(row(requestedReadOnly ? [disconnect,actionsSpacer]:[start,disconnect,actionsSpacer]),minimumHeight:32)
        button(browseSavedButton,"antigravity.session.browse_saved",#selector(browseSaved))
        button(reviewHistoryButton,"antigravity.session.review_history",#selector(reviewHistory))
        let browseSpacer=NSView();browseSpacer.setContentHuggingPriority(.defaultLow,for:.horizontal)
        add(row([browseSavedButton,reviewHistoryButton,browseSpacer]),minimumHeight:32)
        shareStatus.identifier = .init("antigravity-share-tab5-status")
        shareStatus.state = .off; shareStatus.target = self; shareStatus.action = #selector(changeSharing)
        add(shareStatus, minimumHeight:24)
        let shareNote = MacBridgeSettingsStyle.noteKey("antigravity.session.share_tab5_status_note")
        shareNote.identifier = .init("antigravity-share-tab5-note")
        add(shareNote,minimumHeight:34)
        sharePreview.identifier = .init("antigravity-share-reviewed")
        sharePreview.state = .off;sharePreview.target=self;sharePreview.action=#selector(changePreviewSharing)
        add(sharePreview,minimumHeight:24)
        let previewNote=MacBridgeSettingsStyle.noteKey("antigravity.session.share_reviewed_note")
        previewNote.identifier = .init("antigravity-share-preview-note");add(previewNote,minimumHeight:42)

        if !requestedReadOnly {
            add(label("antigravity.session.draft_help"), minimumHeight: 52)
            let scroll = NSScrollView(); scroll.borderType = .bezelBorder; scroll.hasVerticalScroller = true
            draft.isRichText = false; draft.importsGraphics = false; draft.isAutomaticLinkDetectionEnabled = false
            draft.isAutomaticQuoteSubstitutionEnabled = false; draft.isAutomaticDashSubstitutionEnabled = false
            draft.font = .systemFont(ofSize: NSFont.systemFontSize); draft.delegate = self
            draft.isVerticallyResizable = true; draft.isHorizontallyResizable = false
            draft.autoresizingMask = [.width]; draft.textContainer?.widthTracksTextView = true
            draft.textContainerInset = NSSize(width: 8,height: 8)
            scroll.documentView = draft
            scroll.setContentHuggingPriority(.defaultLow, for: .vertical)
            add(scroll, minimumHeight: 90)
            button(copyDraftButton,"antigravity.session.copy",#selector(copyDraft))
            button(guide,"antigravity.session.guide",#selector(openGuide))
            let spacer = NSView(); spacer.setContentHuggingPriority(.defaultLow, for: .horizontal)
            add(row([copyDraftButton,guide,spacer]), minimumHeight: 32)
        } else {
            // No compose, copy, new-session or execution affordance.
            let spacer=NSView();spacer.setContentHuggingPriority(.defaultLow,for:.vertical)
            add(spacer)
        }
        UiText.bind(status) { [weak self] _ in self?.refresh() }
        refresh()
    }

    required init?(coder: NSCoder) { fatalError() }
    func open() {
        guard mayUseRequest else{return}
        MacSettingsControls.open(self)
    }
    func closeIfRequestInvalid() {
        guard requestedReadOnly,window?.isVisible==true else{return}
        if !mayUseRequest {window?.close()}
        else {refreshSharing()}
    }

    @objc private func selectExecutable() {
        guard !previewOnly,mayUseRequest else { return }
        let panel = NSOpenPanel(); panel.canChooseFiles = true; panel.canChooseDirectories = false; panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, mayUseRequest, let path = panel.url?.path, MacAntigravityAcpConnection.validExecutable(path) {
            if path != executable.stringValue { clearSelection() }
            executable.stringValue = path
        }
        refresh()
    }
    @objc private func selectWorkspace() {
        guard !previewOnly,mayUseRequest else { return }
        let panel = NSOpenPanel(); panel.canChooseFiles = false; panel.canChooseDirectories = true; panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, mayUseRequest, let path = panel.url?.path {
            if path != workspace.stringValue { clearSelection() }
            workspace.stringValue = path
        }
        refresh()
    }
    private func confirm(_ key: String) -> Bool {
        let alert = NSAlert(); alert.messageText = UiText.get("antigravity.session.title")
        alert.informativeText = UiText.get(key); alert.alertStyle = .informational
        alert.addButton(withTitle: UiText.get("antigravity.session.confirm")); alert.addButton(withTitle: UiText.get("common.cancel"))
        return alert.runModal() == .alertFirstButtonReturn
    }
    @objc private func connect() {
        guard !previewOnly,!requestedReadOnly, start.isEnabled, confirm("antigravity.session.connect_confirm") else { return }
        clearSelection()
        let owned = MacAntigravityAcpConnection { [weak self] in self?.refresh() }; connection = owned
        owned.open(executable: executable.stringValue, directory: workspace.stringValue)
    }
    @objc private func stop() { clearSelection();localNotice = .disconnected;refresh() }
    @objc private func browseSaved() {
        guard !previewOnly,mayUseRequest,browseSavedButton.isEnabled,confirm("antigravity.session.browse_confirm"),mayUseRequest else{return}
        clearSelection()
        let selectedExecutable=executable.stringValue,selectedDirectory=workspace.stringValue
        let owned=MacAntigravityAcpConnection{[weak self] in self?.refresh()};browseConnection=owned
        owned.browse(executable:selectedExecutable,directory:selectedDirectory){[weak self,weak owned] result in
            guard let self,let owned,self.browseConnection === owned,self.mayUseRequest else{return}
            self.browseConnection=nil
            if result.state != .connected{self.localNotice=result.state;self.refresh();self.notice("antigravity.session.state."+result.state.rawValue);return}
            self.refresh()
            guard !result.choices.isEmpty else{self.notice("antigravity.session.list_empty");return}
            guard let choices=self.chooseSaved(result),self.confirm("antigravity.session.load_confirm"),
                  self.executable.stringValue==selectedExecutable,self.workspace.stringValue==selectedDirectory,self.mayUseRequest else{return}
            self.clearSelection()
            let selected=MacAntigravityAcpConnection{[weak self] in self?.refresh()};self.connection=selected
            selected.openSelected(executable:selectedExecutable,directory:selectedDirectory,choices:choices)
        }
        refresh()
    }
    private func notice(_ key:String){
        let alert=NSAlert();alert.messageText=UiText.get(key);alert.runModal()
    }
    private func chooseSaved(_ result:MacAntigravitySessionList)->[MacAntigravitySessionChoice]?{
        let alert=NSAlert();alert.messageText=UiText.get("antigravity.session.select_saved_title")
        if result.partial{alert.informativeText=UiText.get("antigravity.session.list_partial")}
        let scroll=NSScrollView(frame:NSRect(x:0,y:0,width:500,height:300))
        scroll.borderType = .bezelBorder;scroll.hasVerticalScroller=true;scroll.autohidesScrollers=true
        let body=NSView(frame:NSRect(x:0,y:0,width:476,height:300))
        let stack=NSStackView();stack.orientation = .vertical;stack.alignment = .leading;stack.spacing=8
        stack.translatesAutoresizingMaskIntoConstraints=false;body.addSubview(stack)
        NSLayoutConstraint.activate([stack.leadingAnchor.constraint(equalTo:body.leadingAnchor,constant:8),
            stack.trailingAnchor.constraint(equalTo:body.trailingAnchor,constant:-8),stack.topAnchor.constraint(equalTo:body.topAnchor,constant:8)])
        var checks=[NSButton]()
        for(index,choice) in result.choices.enumerated(){
            let title=String(index+1)+". "+(choice.title ?? UiText.get("antigravity.session.untitled"))
            let check=NSButton(checkboxWithTitle:title,target:nil,action:nil)
            check.state = .off;checks.append(check);stack.addArrangedSubview(check)
            check.widthAnchor.constraint(equalTo:stack.widthAnchor).isActive=true
        }
        scroll.documentView=body;body.layoutSubtreeIfNeeded()
        body.frame.size.height=max(300,stack.fittingSize.height+16)
        scroll.contentView.scroll(to:NSPoint(x:0,y:max(0,body.frame.height-scroll.contentSize.height)))
        scroll.reflectScrolledClipView(scroll.contentView);alert.accessoryView=scroll
        let proceed=alert.addButton(withTitle:UiText.get("antigravity.session.confirm"))
        alert.addButton(withTitle:UiText.get("common.cancel"))
        let selection=MacAntigravityReviewSelection(checks:checks,proceed:proceed)
        guard withExtendedLifetime(selection,{alert.runModal()}) == .alertFirstButtonReturn else{return nil}
        let chosen=checks.indices.filter{checks[$0].state == .on}
        guard (1...MacAntigravityPreviewText.maxSelectedSessions).contains(chosen.count) else{return nil}
        return chosen.map{result.choices[$0]}
    }
    private func historyBody(_ approved:MacAntigravityApprovedPreview,index:Int)->String{
        var parts=[String(index+1)+". "+approved.title]
        if approved.filtered{parts.append(UiText.get("antigravity.session.history_filtered"))}
        if approved.truncated{parts.append(UiText.get("antigravity.session.history_truncated"))}
        if approved.messages.isEmpty{parts.append(UiText.get("antigravity.session.reviewed_empty"))}
        parts += approved.messages.map{UiText.get("antigravity.session."+$0.role)+": "+$0.text}
        return parts.joined(separator:"\n\n")
    }
    private func historyScroll(_ text:String)->NSScrollView{
        let scroll=NSScrollView(frame:NSRect(x:0,y:0,width:500,height:320))
        scroll.borderType = .bezelBorder;scroll.hasVerticalScroller=true
        let field=NSTextView(frame:scroll.bounds);field.isEditable=false;field.isSelectable=true;field.isRichText=false
        field.isAutomaticLinkDetectionEnabled=false;field.isVerticallyResizable=true;field.isHorizontallyResizable=false
        field.minSize=NSSize(width:0,height:scroll.contentSize.height)
        field.maxSize=NSSize(width:CGFloat.greatestFiniteMagnitude,height:CGFloat.greatestFiniteMagnitude)
        field.autoresizingMask=[.width];field.textContainer?.widthTracksTextView=true
        field.string=text;scroll.documentView=field
        return scroll
    }
    @objc private func reviewHistory(){
        guard !previewOnly,mayUseRequest,let owner=connection,let replays=owner.replays else{return}
        revokePreview();reviewedPreview=nil;refresh()
        var approvals=[MacAntigravityApprovedPreview]()
        for(index,replay) in replays.enumerated(){
            let approved=MacAntigravityApprovedPreview(title:replay.title ?? UiText.get("antigravity.session.untitled"),
                                                      messages:replay.messages,filtered:replay.filtered,truncated:replay.truncated)
            let alert=NSAlert();alert.messageText=UiText.get("antigravity.session.review_title")
            alert.informativeText=UiText.get("antigravity.session.review_note")
            alert.accessoryView=historyScroll(historyBody(approved,index:index))
            let proceed=alert.addButton(withTitle:UiText.get("antigravity.session.confirm"))
            alert.addButton(withTitle:UiText.get("antigravity.session.review_skip"))
            proceed.isEnabled = !approved.messages.isEmpty || approved.filtered || approved.truncated
            let decision=alert.runModal()
            guard window?.isVisible==true,mayUseRequest,connection === owner,owner.replays==replays else{return}
            if decision == .alertFirstButtonReturn && proceed.isEnabled{approvals.append(approved)}
        }
        reviewedPreview=approvals.isEmpty ? nil:approvals;refresh()
    }
    private func revokePreview(){
        if let owner=previewOwner{tab5?.revokeAntigravityPreview(owner:owner)}
        previewOwner=nil;sharedPreview=nil;sharePreview.state = .off
    }
    private func confirmReviewedPreview(_ approved:[MacAntigravityApprovedPreview],project:String?=nil)->Bool{
        let alert=NSAlert();alert.messageText=UiText.get("antigravity.session.review_title")
        alert.informativeText=UiText.get("antigravity.session.share_reviewed_confirm")
        if let project {
            // The exact exported label is shown in the final review, before
            // the user can accept or reject. No absolute workspace path.
            alert.informativeText += "\n"+UiText.format("antigravity.session.project_label",project)
        }
        alert.accessoryView=historyScroll(approved.enumerated().map{historyBody($0.element,index:$0.offset)}.joined(separator:"\n\n"))
        alert.addButton(withTitle:UiText.get("antigravity.session.confirm"));alert.addButton(withTitle:UiText.get("common.cancel"))
        return alert.runModal() == .alertFirstButtonReturn
    }
    @objc private func changePreviewSharing(){
        if previewOnly {sharePreview.state = .off;return}
        if sharePreview.state != .on{revokePreview();return}
        guard mayUseRequest,shareStatus.state == .on,let owner=connection,owner.replays != nil,let approved=reviewedPreview,let tab5 else{revokePreview();return}
        // The modal confirmation may run timers and pairing changes. Capture
        // one opaque exact recipient/status lease before displaying it, and
        // compare that same lease at commit; never resample a new recipient.
        let selectedDirectory=workspace.stringValue
        let project=requestedReadOnly ? Self.projectTitle(workspace:selectedDirectory,english:UiText.language=="en"):nil
        let consent=Self.confirmBoundPreview(
            capture:{tab5.captureAntigravityPreviewRecipient(owner:owner,request:self.authorizationRequest)},
            confirm:{self.confirmReviewedPreview(approved,project:project)},
            stillSelected:{self.window?.isVisible==true && self.mayUseRequest && self.workspace.stringValue==selectedDirectory && self.shareStatus.state == .on && self.sharePreview.state == .on &&
                self.connection === owner && owner.replays != nil && self.reviewedPreview == approved && self.tab5 === tab5},
            begin:{recipient in tab5.enableAntigravityHistory(owner:owner,snapshots:approved,recipient:recipient,projectTitle:project,request:self.authorizationRequest)})
        guard consent == .granted else{
            revokePreview()
            if consent == .unavailable && window?.isVisible==true{notice("antigravity.session.share_reviewed_unavailable")}
            return
        }
        previewOwner=owner;sharedPreview=approved
    }
    enum PreviewConsentOutcome: Equatable {case granted,cancelled,unavailable}
    static func confirmBoundPreview(capture:()->AnyObject?,confirm:()->Bool,stillSelected:()->Bool,begin:(AnyObject)->Bool)->PreviewConsentOutcome{
        guard let recipient=capture() else{return .unavailable}
        guard confirm() else{return .cancelled}
        guard stillSelected() else{return .unavailable}
        return begin(recipient) ? .granted:.unavailable
    }
    private func refreshPreviewSharing(_ state:MacAntigravitySessionState){
        if previewOnly{sharePreview.state = .off;sharePreview.isEnabled=state == .connected;return}
        let available=mayUseRequest && shareStatus.state == .on && state == .connected && connection?.replays != nil &&
            reviewedPreview != nil && tab5?.canShareAntigravityStatus == true
        if let owner=previewOwner,(!available || connection !== owner || sharedPreview != reviewedPreview ||
            sharePreview.state != .on || tab5?.updateAntigravityPreview(owner:owner,connected:true,request:authorizationRequest) != true){
            revokePreview()
        }
        sharePreview.isEnabled=available
    }
    @objc private func openGuide() {
        guard !previewOnly, !requestedReadOnly, let url = URL(string:"https://antigravity.google/docs/cli/acp/") else { return }
        if !NSWorkspace.shared.open(url) {
            let alert=NSAlert(); alert.messageText=UiText.get("antigravity.session.guide_failed"); alert.runModal()
        }
    }
    private func clearSelection() {
        // Revoke before disconnect callbacks or a new path/session selection.
        revokePreview()
        shareStatus.state = .off; if mayUseRequest {tab5?.revokeAntigravityStatus()}
        reviewedPreview=nil;localNotice=nil
        let previous=connection;connection=nil;previous?.disconnect()
        let browser=browseConnection;browseConnection=nil;browser?.disconnect()
    }
    func shutdown() { clearSelection() }
    @objc private func changeSharing() {
        guard !previewOnly,mayUseRequest, let connection, let tab5 else { shareStatus.state = .off; return }
        let state=connection.publicationState
        if shareStatus.state == .on {
            if !tab5.enableAntigravityStatus(state,connection:connection,request:authorizationRequest) { shareStatus.state = .off }
        } else { revokePreview();tab5.revokeAntigravityStatus() }
        refreshSharing()
    }
    // Existing main-window status tick and ACP callbacks refresh observation
    // only. No subprocess calls, persistence, remote control, or auto-consent.
    func refreshSharing() {
        if previewOnly {
            shareStatus.state = .off
            shareStatus.isEnabled = previewState.map { $0 != .idle } ?? false
            refreshPreviewSharing(previewState ?? .idle);return
        }
        guard mayUseRequest,let tab5, let connection else {
            revokePreview();shareStatus.state = .off; shareStatus.isEnabled = false;refreshPreviewSharing(.idle);return
        }
        if shareStatus.state == .on && !tab5.updateAntigravityStatus(connection.publicationState,connection:connection,request:authorizationRequest) {
            revokePreview();shareStatus.state = .off
        }
        shareStatus.isEnabled = tab5.canShareAntigravityStatus
        refreshPreviewSharing(connection.publicationState)
    }
    @objc private func copyDraft() {
        guard !previewOnly,!requestedReadOnly, copyDraftButton.isEnabled, confirm("antigravity.session.copy_confirm") else { return }
        let text = draft.string
        NSPasteboard.general.clearContents()
        if !NSPasteboard.general.setString(text, forType: .string) {
            let alert = NSAlert(); alert.messageText = UiText.get("antigravity.session.copy_failed"); alert.runModal()
        }
    }
    private func refresh() {
        let state = previewState ?? (browseConnection != nil ? .connecting:connection?.state ?? localNotice ?? .idle)
        status.stringValue = UiText.get("antigravity.session.state." + state.rawValue)
        let active = state == .connecting || state == .connected
        let browseReady = !active && mayUseRequest && (previewOnly ? !executable.stringValue.isEmpty : MacAntigravityAcpConnection.validExecutable(executable.stringValue) &&
            MacAntigravityAcpConnection.validWorkspace(workspace.stringValue))
        start.isEnabled = !requestedReadOnly && browseReady
        disconnect.isEnabled = active && browseConnection == nil
        browseSavedButton.isEnabled = browseReady
        if connection?.replays == nil { reviewedPreview=nil }
        reviewHistoryButton.isEnabled = mayUseRequest && (previewOnly ? state == .connected:connection?.replays != nil)
        chooseExecutable.isEnabled = !active && mayUseRequest; chooseWorkspace.isEnabled = !active && mayUseRequest
        copyDraftButton.isEnabled = !requestedReadOnly && !draft.string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && draft.string.utf8.count <= 2000
        refreshSharing()
    }
    func setPreview(_ value: MacAntigravitySessionState) {
        precondition(previewOnly)
        executable.stringValue = "/Synthetic/agy"; workspace.stringValue = "/Synthetic/Project"
        draft.string = "合成草稿 / Synthetic draft"; previewState = value; refresh()
    }
    func textDidChange(_ notification: Notification) { refresh() }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        requestedReadOnly || previewOnly || draft.string.isEmpty || confirm("antigravity.session.discard_confirm")
    }
    func windowWillClose(_ notification: Notification) {
        shutdown()
        if let authorizationRequest {tab5?.finishAntigravityReadRequest(authorizationRequest)}
        executable.stringValue = ""; workspace.stringValue = ""; draft.string = ""
        refresh()
    }
}

private final class MacAntigravityReviewSelection:NSObject {
    private let checks:[NSButton],proceed:NSButton
    init(checks:[NSButton],proceed:NSButton){
        self.checks=checks;self.proceed=proceed;super.init()
        for check in checks {check.target=self;check.action=#selector(changed)}
        changed()
    }
    @objc private func changed(){
        let count=checks.filter{$0.state == .on}.count
        proceed.isEnabled=count>0 && count<=MacAntigravityPreviewText.maxSelectedSessions
    }
}
