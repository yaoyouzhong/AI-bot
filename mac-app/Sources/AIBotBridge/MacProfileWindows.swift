import AppKit

final class MacBirthdayWindow: NSWindowController {
    private let store: MacBirthdays
    private let list = MacSettingsTable(keys: ["common.name", "birthday.reminder_column"], headerHints: ["common.name", "birthday.reminder_column_help"])
    private let apply = MacSettingsButton(UiText.text("birthday.add")) {}
    private let name = NSTextField(), month = MacSettingsControls.popup(values: (1...12).map { UiText.text("birthday.month_option", $0) })
    private let day = MacSettingsControls.popup(values: (1...31).map { UiText.text("birthday.day_option", $0) }), calendar = MacSettingsControls.popup(keys: ["birthday.solar", "birthday.lunar"])
    private let leap = UiText.checkbox("birthday.leap_detail")
    private let remind = MacSettingsControls.popup(values: (0...30).map { $0 == 0 ? UiText.text("birthday.remind_today") : UiText.text("birthday.remind_days", $0) })
    private let status = MacBridgeSettingsStyle.note("")
    private var draft: [MacBirthday] = [], original: [MacBirthday] = []
    private var editing: Int?
    private var draftGuard:MacSettingsDraft?
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    init(store: MacBirthdays = .shared, confirmDiscard: (() -> Bool)? = nil) {
        self.store = store
        super.init(window: MacBridgeSettingsStyle.window(UiText.text("birthday.title"), width: 780, height: 600))
        window?.contentMinSize = NSSize(width: 720, height: 480)
        let left = MacBridgeSettingsPage(), right = MacBridgeSettingsPage()
        left.heading(UiText.text("desktop.calendar_and_birthdays"), subtitle: UiText.text("birthday.limit_note"))
        left.add(list); list.heightAnchor.constraint(equalToConstant: 330).isActive = true
        left.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("common.add")) { [weak self] in self?.beginNew() }, MacSettingsButton(UiText.text("common.remove")) { [weak self] in self?.remove() }]))
        right.heading(UiText.text("birthday.details")); right.field(UiText.text("common.name"), name); right.field(UiText.text("birthday.calendar_short"), calendar)
        right.add(MacBridgeSettingsStyle.row([month, day])); right.add(leap); right.field(UiText.text("common.reminder"), remind)
        apply.target = self; apply.action = #selector(applyDraft); right.add(apply)
        calendar.target = self; calendar.action = #selector(calendarChanged)
        right.add(MacBridgeSettingsStyle.note(UiText.text("birthday.storage_note")))
        window?.contentView = MacBridgeSettingsShell(body: MacSettingsControls.columns(left, right), status: status, actions: [MacSettingsButton(key: "common.save_and_sync", role: .primary) { [weak self] in self?.save() }, MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        list.selected = { [weak self] index in self?.select(index) }
        UiText.bind(self, slot: "rows") { $0.refresh() }
        reload()
        name.identifier = .init("birthday-name"); calendar.identifier = .init("birthday-calendar"); remind.identifier = .init("birthday-remind")
        draftGuard = MacSettingsDraft(window) { [weak self] in guard let self else { return "" }; let value = MacBirthday(name:self.name.stringValue.trimmingCharacters(in:.whitespacesAndNewlines),month:self.month.indexOfSelectedItem+1,day:self.day.indexOfSelectedItem+1,lunar:self.calendar.indexOfSelectedItem == 1,leap:self.leap.state == .on,remind:self.remind.indexOfSelectedItem)
            let pending = !value.name.isEmpty && (self.editing.flatMap { self.draft.indices.contains($0) ? self.draft[$0]:nil } != value)
            return String(describing:self.draft) + String(pending) }
        draftGuard?.confirmDiscard = confirmDiscard
    }
    required init?(coder: NSCoder) { fatalError() }
    func open() { if window?.isVisible != true { reload() }; MacSettingsControls.open(self) }
    private func reload() { do { original = try store.file.read(); draft = original; refresh(); beginNew(); UiText.raw(status, ""); draftGuard?.markSaved() } catch { UiText.raw(status, error.localizedDescription) } }
    private func refresh() { list.translatedRows(draft.map { [$0.name, UiText.format("birthday.summary", UiText.get($0.lunar ? "birthday.lunar" : "birthday.solar"), $0.leap ? UiText.get("birthday.leap_prefix") : "", $0.month, $0.day, $0.remind)] }) }
    private func beginNew() { editing = nil; list.select(-1); name.stringValue = ""; calendar.selectItem(at: 0); month.selectItem(at: 0); day.selectItem(at: 0); remind.selectItem(at: 3); leap.state = .off; calendarChanged(); UiText.set(apply, UiText.text("birthday.add")) }
    private func select(_ index: Int) { guard draft.indices.contains(index) else { return }; editing = index; let v = draft[index]; name.stringValue = v.name; calendar.selectItem(at: v.lunar ? 1 : 0); month.selectItem(at: v.month - 1); day.selectItem(at: v.day - 1); remind.selectItem(at: v.remind); leap.state = v.leap ? .on : .off; calendarChanged(); UiText.set(apply, UiText.text("birthday.update")) }
    @objc private func calendarChanged() { leap.isEnabled = calendar.indexOfSelectedItem == 1; if !leap.isEnabled { leap.state = .off } }
    @objc private func applyDraft() { updateDraft() }
    @discardableResult private func updateDraft() -> Bool {
        window?.makeFirstResponder(nil)
        let value = MacBirthday(name: name.stringValue.trimmingCharacters(in: .whitespacesAndNewlines), month: month.indexOfSelectedItem + 1, day: day.indexOfSelectedItem + 1, lunar: calendar.indexOfSelectedItem == 1, leap: leap.state == .on, remind: remind.indexOfSelectedItem)
        do { var values = draft; if let editing, values.indices.contains(editing) { values[editing] = value } else { values.append(value) }; try MacBirthdays.validate(values); draft = values; let row = editing ?? values.count - 1; refresh(); list.select(row); select(row); UiText.set(status, UiText.text("birthday.updated_pending_mac")); return true }
        catch { UiText.raw(status, error.localizedDescription); return false }
    }
    private func remove() { guard draft.indices.contains(list.selectedRow) else { return }; draft.remove(at: list.selectedRow); refresh(); beginNew() }
    private func save() {
        if !name.stringValue.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && !updateDraft() { return }
        do { try store.file.update { values in guard values == original else { throw MacTab5LocalError.invalid(UiText.get("birthday.changed")) }; values = draft }; close() }
        catch { UiText.raw(status, error.localizedDescription) }
    }
}

final class MacAgendaWindow: NSWindowController {
    private let store: MacAgenda
    private let list = MacSettingsTable(keys: ["agenda.item", "agenda.state"])
    private let filter = MacSettingsControls.popup(keys: ["agenda.today_pending", "agenda.all_items"])
    private let name = NSTextField(), timed = UiText.checkbox("agenda.timed_mac")
    private let start = MacSettingsControls.datePicker(), end = MacSettingsControls.datePicker()
    private let repeats = MacSettingsControls.popup(keys: ["agenda.never", "agenda.daily", "agenda.weekdays", "agenda.weekly", "agenda.workdays_detail"])
    private let lead = MacSettingsControls.popup(keys: ["agenda.at_time", "agenda.before_1", "agenda.before_3", "agenda.before_5", "agenda.before_10", "agenda.before_15", "agenda.before_30", "agenda.before_60"])
    private let leads = [0,1,3,5,10,15,30,60]
    private let status = MacBridgeSettingsStyle.note("")
    private var draftGuard:MacSettingsDraft?
    private var items: [MacAgendaItem] = [], editing: MacAgendaItem?, timer: Timer?
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    init(store: MacAgenda = .shared, confirmDiscard: (() -> Bool)? = nil) {
        self.store = store; super.init(window: MacBridgeSettingsStyle.window(UiText.text("agenda.title"), width: 760, height: 590))
        window?.contentMinSize = NSSize(width: 700, height: 500)
        let left = MacBridgeSettingsPage(), right = MacBridgeSettingsPage()
        left.heading(UiText.text("agenda.title"), subtitle: UiText.text("agenda.sync_note"))
        filter.selectItem(at: 1); left.add(filter); filter.target = self; filter.action = #selector(refresh)
        left.add(list); list.heightAnchor.constraint(equalToConstant: 340).isActive = true
        left.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("common.remove")) { [weak self] in self?.remove() }, MacSettingsButton(UiText.text("agenda.snooze_mac")) { [weak self] in self?.snooze() }]))
        right.heading(UiText.text("agenda.details")); right.add(MacSettingsButton(UiText.text("agenda.new")) { [weak self] in self?.beginNew() })
        name.identifier = .init("agenda-name")
        right.field(UiText.text("agenda.name"), name); right.add(timed); timed.target = self; timed.action = #selector(updateTimed)
        right.field(UiText.text("common.start"), start); right.field(UiText.text("common.end"), end); right.field(UiText.text("common.repeat"), repeats); right.field(UiText.text("common.reminder"), lead)
        right.add(MacSettingsButton(UiText.text("agenda.save"), role: .primary) { [weak self] in self?.save() })
        start.target = self; start.action = #selector(startChanged)
        window?.contentView = MacBridgeSettingsShell(body: MacSettingsControls.columns(left, right, leftWidth: 310), status: status, actions: [MacSettingsButton(key: "common.refresh", role: .utility) { [weak self] in self?.refresh() }, MacSettingsButton(key: "common.close", role: .utility) { [weak self] in self?.window?.performClose(nil) }])
        list.selected = { [weak self] index in self?.select(index) }
        UiText.bind(self, slot: "rows") { $0.renderRows(now: MacAgendaRules.civil(Date())) }
        refresh(); beginNew()
        draftGuard = MacSettingsDraft(window) { [weak self] in guard let self else { return "" }; return MacSettingsDraft.values([self.name,self.timed,self.start,self.end,self.repeats,self.lead]) }
        draftGuard?.confirmDiscard = confirmDiscard
        timer = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { [weak self] _ in self?.refresh() }
    }
    required init?(coder: NSCoder) { fatalError() }
    deinit { timer?.invalidate() }
    func open() { if window?.isVisible != true { beginNew(); UiText.raw(status, "") }; refresh(); MacSettingsControls.open(self) }
    @objc private func startChanged() { if end.dateValue <= start.dateValue { end.dateValue = start.dateValue.addingTimeInterval(3600) } }
    @objc private func updateTimed() { for control in [start, end, repeats, lead] as [NSControl] { control.isEnabled = timed.state == .on } }
    @objc private func refresh() {
        do {
            let now = MacAgendaRules.civil(Date())
            items = try store.file.read().items.filter { item in let v = MacAgendaRules.view(item, now: now); return filter.indexOfSelectedItem == 1 || !v.ended && (item.due == 0 || v.occurrence / 86400 <= now / 86400) }.sorted { a, b in
                let av = MacAgendaRules.view(a, now: now), bv = MacAgendaRules.view(b, now: now)
                if av.ended != bv.ended { return !av.ended }
                let ak = a.due == 0 ? Int64.max : av.ended ? -av.occurrence : av.occurrence
                let bk = b.due == 0 ? Int64.max : bv.ended ? -bv.occurrence : bv.occurrence
                return ak == bk ? a.id < b.id : ak < bk
            }
            let previous = editing
            renderRows(now: now)
            if let previous, let row = items.firstIndex(where: { $0.id == previous.id && $0.edit == previous.edit }) {
                // Refreshing the clock never replaces an unsaved editor draft.
                let handler = list.selected; list.selected = nil; list.select(row); list.selected = handler
            }
        } catch { UiText.raw(status, error.localizedDescription) }
    }
    private func renderRows(now: Int64) {
        list.translatedRows(items.map { item in
            let state = MacAgendaRules.view(item, now: now)
            let date = item.due == 0 ? UiText.get("agenda.no_time") : (MacAgendaRules.localDate(state.occurrence).map { DateFormatter.localizedString(from: $0, dateStyle: .short, timeStyle: .short) } ?? "")
            return [item.title, state.calendarPending ? UiText.get("agenda.holidays_pending") : (state.ended ? UiText.get("agenda.ended_prefix") : "") + date]
        })
    }
    private func beginNew() { editing = nil; list.select(-1); name.stringValue = ""; timed.state = .on; start.dateValue = Date().addingTimeInterval(3600); end.dateValue = start.dateValue.addingTimeInterval(3600); repeats.selectItem(at: 0); lead.selectItem(at: 0); updateTimed(); draftGuard?.markSaved() }
    private func select(_ index: Int) { guard items.indices.contains(index) else { return }; let i = items[index]; editing = i; name.stringValue = i.title; timed.state = i.due == 0 ? .off : .on; start.dateValue = MacAgendaRules.localDate(i.due) ?? Date(); end.dateValue = MacAgendaRules.localDate(i.end > 0 ? i.end : i.due + 3600) ?? Date(); repeats.selectItem(at: i.repeat); lead.selectItem(at: leads.firstIndex(of: i.lead) ?? 0); updateTimed(); draftGuard?.markSaved() }
    private func save() {
        window?.makeFirstResponder(nil)
        do {
            let due = timed.state == .on ? MacAgendaRules.civil(start.dateValue) / 60 * 60 : 0
            let ends = timed.state == .on ? MacAgendaRules.civil(end.dateValue) / 60 * 60 : 0
            if timed.state == .on && ends <= due { throw MacTab5LocalError.invalid(UiText.get("agenda.end_range")) }
            let item = MacAgendaItem(id: editing?.id ?? MacProfileValidation.id(), title: name.stringValue.trimmingCharacters(in: .whitespacesAndNewlines), due: due, end: ends, repeat: due == 0 ? 0 : repeats.indexOfSelectedItem, lead: due == 0 ? 0 : leads[lead.indexOfSelectedItem])
            try store.save(item, expected: editing?.edit); beginNew(); refresh(); UiText.set(status, UiText.text("agenda.saved_mac"))
        } catch { UiText.raw(status, error.localizedDescription) }
    }
    private func remove() { guard let editing else { return }; let alert = NSAlert(); alert.messageText = UiText.get("agenda.delete"); alert.informativeText = UiText.format("agenda.delete_confirmation", editing.title); alert.addButton(withTitle: UiText.get("common.delete")); alert.addButton(withTitle: UiText.get("common.cancel")); guard alert.runModal() == .alertFirstButtonReturn else { return }; do { try store.remove(id: editing.id, edit: editing.edit); beginNew(); refresh(); UiText.set(status, UiText.text("agenda.deleted_mac")) } catch { UiText.raw(status, error.localizedDescription) } }
    private func snooze() {
        guard let editing else { return }; let now = MacAgendaRules.civil(Date()), v = MacAgendaRules.view(editing, now: MacAgendaRules.civil(Date()))
        guard editing.due > 0, !v.ended, !v.calendarPending, v.alertAt <= now, now + 600 < editing.ends(at: v.occurrence) else { UiText.set(status, UiText.text("agenda.snooze_unavailable")); return }
        let result = store.handle(["op": "sync", "workdaySupport": 1, "actions": [["id": editing.id, "edit": editing.edit, "occurrence": v.occurrence, "op": "snooze", "until": now + 600]]])
        UiText.set(status, UiText.text(result.status == 200 ? "agenda.snoozed" : "agenda.changed")); refresh()
    }
}

final class MacTaskPinsWindow: NSWindowController {
    private let store: MacTaskPins, codex: MacTab5Codex
    private let page = MacBridgeSettingsPage(), status = MacBridgeSettingsStyle.note("")
    private let count = MacBridgeSettingsStyle.label("")
    private var choices: [(String, NSButton)] = [], original: [String] = []
    private var loaded = false, draftGuard: MacSettingsDraft?
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    init(codex: MacTab5Codex, store: MacTaskPins = .shared, confirmDiscard: (() -> Bool)? = nil, permissions: @escaping () -> Void) {
        self.codex = codex; self.store = store
        super.init(window: MacBridgeSettingsStyle.window(UiText.text("pins.title"), width: 600, height: 470))
        page.stack.spacing = 8
        page.heading(UiText.text("pins.title"), subtitle: UiText.text("pins.note"))
        count.identifier = .init("task-pin-count"); page.add(count)
        func add(_ id: String, _ title: String, selected: Bool, placeholder: Bool = false) {
            let button = NSButton(checkboxWithTitle: "", target: self, action: #selector(selectionChanged(_:)))
            button.state = selected ? .on : .off; button.identifier = .init("task-pin-" + id)
            button.setAccessibilityLabel(title)
            let label = MacBridgeSettingsStyle.label(title); label.identifier = .init("task-pin-title")
            if placeholder { UiText.set(label, UiText.text("pins.not_loaded", id)); UiText.bind(button, slot: "accessibility") { $0.setAccessibilityLabel(UiText.format("pins.not_loaded", id)) } }
            label.lineBreakMode = .byWordWrapping; label.maximumNumberOfLines = 0
            label.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            let row = NSView(); button.translatesAutoresizingMaskIntoConstraints = false; label.translatesAutoresizingMaskIntoConstraints = false
            row.addSubview(button); row.addSubview(label)
            NSLayoutConstraint.activate([
                button.leadingAnchor.constraint(equalTo: row.leadingAnchor), button.widthAnchor.constraint(equalToConstant: 28),
                button.heightAnchor.constraint(equalToConstant: 28), button.centerYAnchor.constraint(equalTo: row.centerYAnchor),
                label.leadingAnchor.constraint(equalTo: button.trailingAnchor, constant: 8), label.trailingAnchor.constraint(equalTo: row.trailingAnchor),
                label.topAnchor.constraint(equalTo: row.topAnchor, constant: 4), label.bottomAnchor.constraint(equalTo: row.bottomAnchor, constant: -4),
                row.heightAnchor.constraint(greaterThanOrEqualToConstant: 34)])
            page.add(row); choices.append((id, button))
        }
        do {
            original = try store.read(); loaded = true; var seen = Set<String>()
            for task in codex.taskPinCatalog() {
                guard let id = task["id"] as? String, seen.insert(id).inserted else { continue }
                add(id, (task["folder"] as? String ?? "Codex") + " · " + (task["title"] as? String ?? id), selected: original.contains(id))
            }
            for id in original where !seen.contains(id) { add(id, UiText.format("pins.not_loaded", id), selected: true, placeholder: true) }
            if choices.isEmpty { page.add(MacBridgeSettingsStyle.note(UiText.text("pins.empty"))) }
        } catch { UiText.raw(status, error.localizedDescription) }
        refreshCount()
        window?.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() }, MacSettingsButton(UiText.text("pins.permissions"), permissions), MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        draftGuard = MacSettingsDraft(window) { [weak self] in self?.selectedIDs().joined(separator: "|") ?? "" }; draftGuard?.confirmDiscard = confirmDiscard
    }
    required init?(coder: NSCoder) { fatalError() }
    func open() { MacSettingsControls.open(self, fitInitialHeight: true) }
    private func selectedIDs() -> [String] {
        let selected = choices.filter { $0.1.state == .on }.map(\.0)
        return original.filter { selected.contains($0) } + selected.filter { !original.contains($0) }
    }
    private func refreshCount() { UiText.set(count, UiText.text("pins.count", selectedIDs().count)) }
    @objc private func selectionChanged(_ sender: NSButton) {
        if selectedIDs().count > 32 { sender.state = .off; UiText.set(status, UiText.text("pins.limit")) }
        else { UiText.set(status, UiText.text("pins.unsaved")) }
        refreshCount()
    }
    private func save() {
        do {
            guard loaded, try store.read() == original else { throw MacTab5LocalError.invalid("常用任务已改变，请重新打开。") }
            try store.save(selectedIDs()); draftGuard?.markSaved(); close()
        } catch { UiText.raw(status, error.localizedDescription) }
    }
}
