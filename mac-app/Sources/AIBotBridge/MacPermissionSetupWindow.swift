import AppKit

@MainActor
final class MacPermissionSetupWindow: NSWindowController, NSWindowDelegate {
    typealias Step = MacPermissionSetup.Step
    typealias State = MacPermissionSetup.State

    private let readState: (Step) async -> State
    private let request: (Step, State) async -> Void
    private let page = MacBridgeSettingsPage()
    private let closeButton = NSButton(title: UiText.get("permission.later"), target: nil, action: nil)
    private let revealAppButton = NSButton(title: UiText.get("permission.finder"), target: nil, action: nil)
    private let notificationSettingsButton = NSButton(title: UiText.get("permission.notification_settings"), target: nil, action: nil)
    private let subtitle = MacBridgeSettingsStyle.note("")
    private let progress = MacBridgeSettingsStyle.note("")
    private var rows: [Step: (view: NSView, detail: NSTextField, status: NSTextField, button: NSButton)] = [:]
    private var visibleSteps = Step.allCases
    private(set) var isVoiceRepair = false
    private var notificationRequestPending = false
    private var offerNotificationAfterGuide = false
    private var notificationTask: Task<Void, Never>?
    private var launchMode:MacPermissionSetup.LaunchMode?
    private var activeStep: Step?
    private var followUpAccessibilityRequest = false
    private var states: [Step: State] = [:]
    private var timer: Timer?
    private var refreshTask: Task<Void, Never>?
    private var requestTask: Task<Void, Never>?
    var onIdle: (() -> Void)?

    init(readState: @escaping (Step) async -> State, request: @escaping (Step, State) async -> Void) {
        self.readState = readState
        self.request = request
        let window = MacBridgeSettingsStyle.window(UiText.text("permission.title"), width: 680, height: 650, minimumHeight: 470)
        super.init(window: window)
        window.delegate = self
        window.contentView = MacBridgeSettingsShell(body: page, status: progress,
                                                    actions: [closeButton, revealAppButton, notificationSettingsButton])
        progress.identifier = .init("permission-summary")
        subtitle.identifier = .init("permission-subtitle")
        closeButton.identifier = .init("permission-close")
        page.heading(UiText.text("permission.title"))
        page.add(subtitle)
        configurePresentation()
        for (index, step) in Step.allCases.enumerated() {
            let status = MacBridgeSettingsStyle.note("")
            status.identifier = .init("permission-status-\(step)")
            let detail = MacBridgeSettingsStyle.note("")
            let button = NSButton(title: UiText.get("permission.authorize"), target: self, action: #selector(allow(_:)))
            button.tag = index
            button.identifier = .init("permission-\(step)")
            style(button)
            let labels = NSStackView(views: [MacBridgeSettingsStyle.label(UiText.text(step.uiTitleKey), weight: .semibold), detail])
            labels.orientation = .vertical
            labels.alignment = .leading
            labels.spacing = 3
            labels.setContentHuggingPriority(.defaultLow, for: .horizontal)
            status.setContentCompressionResistancePriority(.required, for: .horizontal)
            button.setContentCompressionResistancePriority(.required, for: .horizontal)
            let actions=MacBridgeSettingsStyle.row([status,button])
            let row=NSStackView(views:[labels,actions]);row.orientation = .vertical;row.alignment = .leading;row.spacing=8
            labels.widthAnchor.constraint(equalTo:row.widthAnchor).isActive=true
            actions.widthAnchor.constraint(equalTo:row.widthAnchor).isActive=true
            page.add(row)
            status.widthAnchor.constraint(equalTo:row.widthAnchor,multiplier:0.5).isActive=true
            rows[step] = (row, detail, status, button)
        }
        style(closeButton)
        closeButton.target = self; closeButton.action = #selector(dismiss)
        closeButton.keyEquivalent = "\u{1b}"
        UiText.set(revealAppButton,UiText.text("permission.finder"));UiText.set(notificationSettingsButton,UiText.text("permission.notification_settings"))
        style(revealAppButton)
        revealAppButton.target = self; revealAppButton.action = #selector(revealCurrentApp)
        style(notificationSettingsButton)
        notificationSettingsButton.identifier = .init("permission-notification-settings")
        notificationSettingsButton.target = self; notificationSettingsButton.action = #selector(openNotificationSettings)
        display([:])
        UiText.bind(self,slot:"permission-presentation") { controller in
            controller.relabelSubtitle();controller.present(controller.states,active:controller.activeStep,scrollActive:false)
        }
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    deinit { timer?.invalidate(); refreshTask?.cancel(); requestTask?.cancel(); notificationTask?.cancel() }

    private func style(_ button: NSButton) {
        button.controlSize = .large
        button.bezelStyle = .rounded
        button.heightAnchor.constraint(greaterThanOrEqualToConstant: 32).isActive = true
    }

    func configurePresentation(mode: MacPermissionSetup.LaunchMode? = nil, steps: [Step] = Step.allCases, voiceRepair: Bool = false) {
        let upgrade = mode == .upgrade
        isVoiceRepair = voiceRepair
        visibleSteps = upgrade || voiceRepair ? steps : Step.allCases
        launchMode=mode;relabelSubtitle()
        for (step, row) in rows { row.view.isHidden = !visibleSteps.contains(step) }
    }

    private func relabelSubtitle() {
        subtitle.stringValue = isVoiceRepair
            ? UiText.get("permission.voice_note")
            : launchMode == .upgrade
            ? UiText.get("permission.upgrade_note")
            : UiText.get("permission.initial_note")
    }

    func openVoiceRepair(steps: [Step]) {
        guard !steps.isEmpty else { return }
        open(steps: steps, voiceRepair: true)
    }

    func open(initial: [Step: State]? = nil, steps: [Step] = Step.allCases, mode: MacPermissionSetup.LaunchMode? = nil, voiceRepair: Bool = false) {
        if voiceRepair || isVoiceRepair { refreshTask?.cancel() }
        configurePresentation(mode: mode, steps: steps, voiceRepair: voiceRepair)
        if voiceRepair {
            // The click already observed denied/restricted status. Show the
            // matching Settings actions immediately, then refresh live state.
            display(Dictionary(uniqueKeysWithValues: steps.map { ($0, State.settings) }))
        }
        showWindow(nil)
        window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        if let initial, let mode {
            offerNotificationAfterGuide = steps.contains(.notifications) && initial[.notifications] == .request
            display(initial)
            run { [weak self] in
                guard let self else { return }
                await MacPermissionSetup.runInitial(steps: steps, mode: mode, state: self.readState) { step, state in
                    await self.perform(step, state)
                }
            }
        } else { refresh() }
        if timer == nil {
            timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
                Task { @MainActor in self?.refresh() }
            }
        }
    }

    func windowWillClose(_ notification: Notification) {
        timer?.invalidate(); timer = nil
        refreshTask?.cancel()
        followUpAccessibilityRequest = false
        offerNotificationAfterGuide = false
        // Cancel remaining steps; the current macOS dialog belongs to the OS.
        requestTask?.cancel()
    }

    func windowDidBecomeKey(_ notification: Notification) {
        refresh()
    }

    func resumeIfOpen() -> Bool {
        guard let window, window.isVisible || window.isMiniaturized else { return false }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        refresh()
        return true
    }

    private func refresh() {
        guard refreshTask == nil, requestTask == nil else { return }
        refreshTask = Task { [weak self] in
            guard let self else { return }
            var next: [Step: State] = [:]
            for step in self.visibleSteps {
                guard !Task.isCancelled else { break }
                next[step] = await self.readState(step)
            }
            let canApply = !Task.isCancelled
            if canApply { self.display(next) }
            self.refreshTask = nil
            if canApply, self.followUpAccessibilityRequest {
                if next[.accessibility] == .allowed { self.followUpAccessibilityRequest = false }
                if next[.accessibility] == .request {
                    // Accessibility is now trusted. Ask for event posting once
                    // if macOS still requires it, without waiting on Settings.
                    self.followUpAccessibilityRequest = false
                    self.run { [weak self] in await self?.perform(.accessibility, .request) }
                }
            }
            if canApply { self.offerNotificationIfReady() }
        }
    }

    func display(_ states: [Step: State], active: Step? = nil) {
        self.states = states
        activeStep = active
        present(states,active:active,scrollActive:true)
    }
    private func present(_ states:[Step:State],active:Step?,scrollActive:Bool) {
        for (step, row) in rows {
            let state = states[step] ?? .checking
            switch (step, state) {
            case (.accessibility, .conflictingCopy):
                row.status.stringValue = state.uiCaption
                row.detail.stringValue = UiText.get("permission.conflict_note")
                row.button.title = UiText.get("permission.authorize")
            case (.accessibility, .settings):
                row.status.stringValue = UiText.get("permission.app_denied")
                row.detail.stringValue = UiText.get("permission.accessibility_note")
                row.button.title = UiText.get("permission.authorize_app")
            case (.accessibility, .request):
                row.status.stringValue = UiText.get("permission.input_pending")
                row.detail.stringValue = UiText.get("permission.input_note")
                row.button.title = UiText.get("permission.confirm_input")
            case (.accessibility, _):
                row.status.stringValue = state.uiCaption
                row.detail.stringValue = step.uiDetail
                row.button.title = UiText.get("permission.authorize")
            case (.systemEvents, .openApp):
                row.status.stringValue = active == step ? UiText.get("permission.state.checking") : UiText.get("permission.unchecked")
                row.detail.stringValue = step.uiDetail + UiText.get("permission.unchecked_note")
                row.button.title = UiText.get("permission.check")
            case (.systemEvents, .request):
                row.status.stringValue = active == step ? UiText.get("permission.confirm_prompt") : state.uiCaption
                row.detail.stringValue = step.uiDetail
                row.button.title = UiText.get("permission.authorize_events")
            case (.notifications, .request):
                row.status.stringValue = notificationTask != nil ? UiText.get("permission.notification_prompt") :
                    notificationRequestPending ? UiText.get("permission.notification_pending") : state.uiCaption
                row.detail.stringValue = UiText.get("permission.notification_note")
                row.button.title = notificationRequestPending ? UiText.get("permission.retry_notification") : UiText.get("permission.allow_notification")
            case (.notifications, .settings):
                row.status.stringValue = state.uiCaption
                row.detail.stringValue = step.uiDetail
                row.button.title = UiText.get("permission.notification_settings")
            default:
                row.detail.stringValue = step.uiDetail
                row.status.stringValue = active == step ? UiText.get("permission.confirm_prompt") :
                    step == .localNetwork && state == .settings ? UiText.get("permission.system_managed") : state.uiCaption
                row.button.title = state == .openApp ? UiText.get("permission.open_authorize") : state == .settings ? UiText.get("permission.open_settings") : UiText.get("permission.authorize")
            }
            row.button.setAccessibilityLabel(row.button.title + " " + step.uiTitle)
            row.button.isHidden = !state.needsPermission
            row.button.isEnabled = state.needsPermission && requestTask == nil && (step != .notifications || notificationTask == nil)
        }
        let systemEventsUnchecked = visibleSteps.contains(.systemEvents) && states[.systemEvents] == .openApp
        let notificationOptional = visibleSteps.contains(.notifications) && states[.notifications]?.needsAttention == true
        let pending = visibleSteps.filter {
            $0 != .localNetwork && $0 != .notifications && ($0 != .systemEvents || !systemEventsUnchecked) &&
                states[$0]?.needsAttention == true
        }.count
        let summary = pending > 0 ? UiText.format("permission.pending",pending) :
            systemEventsUnchecked ? UiText.get("permission.events_unchecked") :
            notificationOptional ? UiText.get("permission.notification_optional") : UiText.get("permission.reviewed")
        progress.stringValue = active.map { UiText.format("permission.processing",$0.uiTitle) } ?? summary
        closeButton.title = pending > 0 || active != nil ? UiText.get("permission.later") : systemEventsUnchecked || notificationOptional ? UiText.get("common.close") : UiText.get("common.done")
        revealAppButton.isHidden = !visibleSteps.contains(.accessibility) || (states[.accessibility] != .settings && states[.accessibility] != .conflictingCopy)
            || (active != nil && active != .accessibility)
        notificationSettingsButton.isHidden = !visibleSteps.contains(.notifications) || states[.notifications] != .request
        page.needsLayout = true
        if scrollActive,let active, let row = rows[active]?.view {
            page.layoutSubtreeIfNeeded()
            row.scrollToVisible(row.bounds)
        }
    }

    private func run(_ operation: @escaping () async -> Void) {
        guard requestTask == nil else { return }
        refreshTask?.cancel()
        requestTask = Task { [weak self] in
            await operation()
            guard let self else { return }
            if Task.isCancelled { self.offerNotificationAfterGuide = false }
            self.requestTask = nil
            self.onIdle?()
            if self.window?.isVisible == true {
                self.display(self.states)
                self.offerNotificationIfReady()
                self.refresh()
            }
        }
    }

    private func perform(_ step: Step, _ state: State) async {
        if step == .accessibility, state == .settings { followUpAccessibilityRequest = true }
        display(states, active: step)
        await request(step, state)
        guard !Task.isCancelled else { return }
        var next = states
        next[step] = await readState(step)
        display(next)
    }

    @objc private func allow(_ sender: NSButton) {
        let step = Step.allCases[sender.tag]
        if step == .notifications {
            requestNotificationSeparately()
            return
        }
        run { [weak self] in
            guard let self else { return }
            let state = await self.readState(step)
            guard !Task.isCancelled, state.needsPermission else { return }
            await self.perform(step, state)
        }
    }
    private func offerNotificationIfReady() {
        guard offerNotificationAfterGuide, requestTask == nil, !followUpAccessibilityRequest,
              window?.isVisible == true else { return }
        requestNotificationSeparately(manual: false)
    }

    private func requestNotificationSeparately(manual: Bool = true) {
        guard notificationTask == nil, requestTask == nil else { return }
        offerNotificationAfterGuide = false
        notificationTask = Task { [weak self] in
            guard let self else { return }
            let state = await self.readState(.notifications)
            if !Task.isCancelled, manual || self.window?.isVisible == true,
               state == .request || (manual && state == .settings) {
                await self.request(.notifications, state)
            }
            let result = await self.readState(.notifications)
            self.notificationTask = nil
            self.notificationRequestPending = state == .request && result == .request
            guard self.window?.isVisible == true else { return }
            var next = self.states
            next[.notifications] = result
            self.display(next, active: self.activeStep)
        }
        display(states, active: activeStep)
    }
    @objc private func openNotificationSettings() { MacPermissionSetup.openSettings(.notifications) }
    @objc private func revealCurrentApp() {
        NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
    }
    @objc private func dismiss() { close() }
}
