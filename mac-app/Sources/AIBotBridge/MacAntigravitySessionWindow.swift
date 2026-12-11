import AppKit

final class MacAntigravitySessionWindow: NSWindowController, NSWindowDelegate, NSTextViewDelegate {
    private let executable = NSTextField(), workspace = NSTextField(), draft = NSTextView()
    private let status = NSTextField(wrappingLabelWithString: "")
    private let start = NSButton(), disconnect = NSButton(), copyDraftButton = NSButton(), guide = NSButton()
    private let chooseExecutable = NSButton(), chooseWorkspace = NSButton()
    private let shareStatus = UiText.checkbox("antigravity.session.share_tab5_status")
    private weak var tab5: MacTab5Service?
    private var connection: MacAntigravityAcpConnection?
    private let previewOnly: Bool
    private var previewState: MacAntigravitySessionState?

    init(previewOnly: Bool = false, tab5: MacTab5Service? = nil) {
        self.previewOnly = previewOnly; self.tab5 = previewOnly ? nil:tab5
        let panel = NSWindow(contentRect: NSRect(x: 0,y: 0,width: 660,height: 605),
            styleMask: [.titled,.closable,.miniaturizable,.resizable], backing: .buffered, defer: false)
        panel.contentMinSize = NSSize(width: 620,height: 585)
        panel.isReleasedWhenClosed = false
        super.init(window: panel)
        panel.delegate = self
        status.identifier = .init("antigravity-status")
        start.identifier = .init("antigravity-start")
        disconnect.identifier = .init("antigravity-disconnect")
        copyDraftButton.identifier = .init("antigravity-copy")
        UiText.bind(panel) { $0.title = UiText.get("antigravity.session.title") }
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
        add(label("antigravity.session.scope"), minimumHeight: 68)
        add(label("antigravity.session.executable"))
        button(chooseExecutable,"antigravity.session.browse",#selector(selectExecutable))
        add(path(executable,chooseExecutable),minimumHeight:32)
        add(label("antigravity.session.workspace"))
        button(chooseWorkspace,"antigravity.session.browse",#selector(selectWorkspace))
        add(path(workspace,chooseWorkspace),minimumHeight:32)

        button(start,"antigravity.session.start",#selector(connect))
        button(disconnect,"antigravity.session.disconnect",#selector(stop))
        status.setContentHuggingPriority(.defaultLow, for: .horizontal)
        status.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        add(row([status,start,disconnect]), minimumHeight: 40)
        shareStatus.identifier = .init("antigravity-share-tab5-status")
        shareStatus.state = .off; shareStatus.target = self; shareStatus.action = #selector(changeSharing)
        add(shareStatus, minimumHeight:24)
        let shareNote = MacBridgeSettingsStyle.noteKey("antigravity.session.share_tab5_status_note")
        shareNote.identifier = .init("antigravity-share-tab5-note")
        add(shareNote,minimumHeight:34)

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
        UiText.bind(status) { [weak self] _ in self?.refresh() }
        refresh()
    }

    required init?(coder: NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self) }

    @objc private func selectExecutable() {
        guard !previewOnly else { return }
        let panel = NSOpenPanel(); panel.canChooseFiles = true; panel.canChooseDirectories = false; panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, let path = panel.url?.path, MacAntigravityAcpConnection.validExecutable(path) {
            if path != executable.stringValue { clearSelection() }
            executable.stringValue = path
        }
        refresh()
    }
    @objc private func selectWorkspace() {
        guard !previewOnly else { return }
        let panel = NSOpenPanel(); panel.canChooseFiles = false; panel.canChooseDirectories = true; panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, let path = panel.url?.path {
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
        guard !previewOnly, start.isEnabled, confirm("antigravity.session.connect_confirm") else { return }
        clearSelection()
        let owned = MacAntigravityAcpConnection { [weak self] in self?.refresh() }; connection = owned
        owned.open(executable: executable.stringValue, directory: workspace.stringValue)
    }
    @objc private func stop() { connection?.disconnect(); refresh() }
    @objc private func openGuide() {
        guard !previewOnly, let url = URL(string:"https://antigravity.google/docs/cli/acp/") else { return }
        if !NSWorkspace.shared.open(url) {
            let alert=NSAlert(); alert.messageText=UiText.get("antigravity.session.guide_failed"); alert.runModal()
        }
    }
    private func clearSelection() {
        // Revoke before disconnect callbacks or a new path/session selection.
        shareStatus.state = .off; tab5?.revokeAntigravityStatus()
        connection?.disconnect(); connection = nil
    }
    func shutdown() { clearSelection() }
    @objc private func changeSharing() {
        guard !previewOnly, let state=connection?.publicationState, let tab5 else { shareStatus.state = .off; return }
        if shareStatus.state == .on {
            if !tab5.enableAntigravityStatus(state) { shareStatus.state = .off }
        } else { tab5.revokeAntigravityStatus() }
        refreshSharing()
    }
    // Existing main-window status tick and ACP callbacks refresh observation
    // only. No subprocess calls, persistence, remote control, or auto-consent.
    func refreshSharing() {
        if previewOnly {
            shareStatus.state = .off
            shareStatus.isEnabled = previewState.map { $0 != .idle } ?? false
            return
        }
        guard let tab5, let connection else {
            shareStatus.state = .off; shareStatus.isEnabled = false; return
        }
        if shareStatus.state == .on && !tab5.updateAntigravityStatus(connection.publicationState) {
            shareStatus.state = .off
        }
        shareStatus.isEnabled = tab5.canShareAntigravityStatus
    }
    @objc private func copyDraft() {
        guard !previewOnly, copyDraftButton.isEnabled, confirm("antigravity.session.copy_confirm") else { return }
        let text = draft.string
        NSPasteboard.general.clearContents()
        if !NSPasteboard.general.setString(text, forType: .string) {
            let alert = NSAlert(); alert.messageText = UiText.get("antigravity.session.copy_failed"); alert.runModal()
        }
    }
    private func refresh() {
        let state = previewState ?? connection?.state ?? .idle
        status.stringValue = UiText.get("antigravity.session.state." + state.rawValue)
        let active = state == .connecting || state == .connected
        start.isEnabled = !active && (previewOnly ? !executable.stringValue.isEmpty : MacAntigravityAcpConnection.validExecutable(executable.stringValue) &&
            MacAntigravityAcpConnection.validWorkspace(workspace.stringValue))
        disconnect.isEnabled = active
        chooseExecutable.isEnabled = !active; chooseWorkspace.isEnabled = !active
        copyDraftButton.isEnabled = !draft.string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && draft.string.utf8.count <= 2000
        refreshSharing()
    }
    func setPreview(_ value: MacAntigravitySessionState) {
        precondition(previewOnly)
        executable.stringValue = "/Synthetic/agy"; workspace.stringValue = "/Synthetic/Project"
        draft.string = "合成草稿 / Synthetic draft"; previewState = value; refresh()
    }
    func textDidChange(_ notification: Notification) { refresh() }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        previewOnly || draft.string.isEmpty || confirm("antigravity.session.discard_confirm")
    }
    func windowWillClose(_ notification: Notification) {
        shutdown()
        executable.stringValue = ""; workspace.stringValue = ""; draft.string = ""
        refresh()
    }
}
