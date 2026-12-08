import AppKit
import CoreFoundation

struct MacStockSearchResult: Equatable {
    let symbol: String, name: String, pinyin: String
    var marketTitle: String { UiText.get(["sh":"stocks.market_sh", "sz":"stocks.market_sz", "bj":"stocks.market_bj", "hk":"stocks.market_hk", "us":"stocks.market_us"][String(symbol.prefix(2))] ?? "stocks.pending") }
    var market: String { ["sh":"沪市", "sz":"深市", "bj":"北交所", "hk":"港股", "us":"美股"][String(symbol.prefix(2))] ?? "" }
}
enum MacStockSearch {
    static func parse(_ text: String) throws -> [MacStockSearchResult] {
        let expression = try NSRegularExpression(pattern: #"^\s*v_hint\s*=\s*("(?:[^"\\]|\\.)*")\s*;?\s*$"#, options: [.dotMatchesLineSeparators])
        guard let m = expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)), let range = Range(m.range(at: 1), in: text), let encoded = String(text[range]).data(using: .utf8), let payload = try? JSONDecoder().decode(String.self, from: encoded) else { throw MacTab5LocalError.invalid("无法识别搜索服务的响应。") }
        var results: [MacStockSearchResult] = [], seen = Set<String>()
        for entry in payload.split(separator: "^") {
            let fields = entry.components(separatedBy: "~")
            guard fields.count >= 5, ["GP", "GP-A", "ZS", "ETF", "FJ", "LOF"].contains(fields[4]), MacProfileValidation.text(fields[2], limit: 100) else { continue }
            let code = fields[0] == "us" ? fields[1].replacingOccurrences(of: #"\.(oq|n|ps|am)$"#, with: "", options: [.regularExpression, .caseInsensitive]) : fields[1]
            guard let symbol = MacDataService.normalizeStock(fields[0] + code), seen.insert(symbol).inserted else { continue }
            results.append(.init(symbol: symbol, name: fields[2], pinyin: fields[3])); if results.count == 20 { break }
        }
        return results
    }
    static func search(_ query: String) async throws -> [MacStockSearchResult] {
        let query = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard MacProfileValidation.text(query, limit: 40) else { throw MacTab5LocalError.invalid("请输入不超过 40 个字符的代码、名称或拼音。") }
        var url = URLComponents(string: "https://smartbox.gtimg.cn/s3/")!; url.queryItems = [.init(name: "q", value: query), .init(name: "t", value: "all")]
        var request = URLRequest(url: url.url!); request.timeoutInterval = 8
        let (bytes, response) = try await URLSession.shared.bytes(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw MacTab5LocalError.invalid("股票搜索暂不可用。") }
        var data = Data(); for try await byte in bytes { guard data.count < 65_536 else { throw MacTab5LocalError.invalid("搜索响应过大，请缩小查询范围。") }; data.append(byte) }
        let encoding = String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue)))
        guard let text = String(data: data, encoding: encoding) else { throw MacTab5LocalError.invalid("搜索响应编码无效。") }
        return try parse(text)
    }
}

final class MacStocksWindow: NSWindowController, NSTextFieldDelegate {
    private let query = NSTextField(), batch = NSTextField()
    private let market = MacSettingsControls.popup(keys: ["stocks.all_markets", "stocks.market_sh", "stocks.market_sz", "stocks.market_bj", "stocks.market_hk", "stocks.market_us"])
    private let results = MacSettingsTable(keys: ["stocks.name", "stocks.market", "stocks.symbol"]), selected = MacSettingsTable(keys: ["stocks.name", "stocks.market", "stocks.symbol"])
    private let status = MacBridgeSettingsStyle.note("")
    private var matches: [MacStockSearchResult] = [], shown: [MacStockSearchResult] = [], symbols: [String] = []
    private var search: Task<Void, Never>?, generation = 0
    private var debounce: Timer?, names: [String:String] = [:]
    private var draftGuard:MacSettingsDraft?
    private let defaults: UserDefaults
    private let lookup: (String) async throws -> [MacStockSearchResult]
    var hasUnsavedChanges: Bool { draftGuard?.hasChanges == true }
    private let didSave: () -> Void
    init(quotes:[StockQuote] = [], defaults: UserDefaults = .standard, confirmDiscard: (() -> Bool)? = nil, lookup: @escaping (String) async throws -> [MacStockSearchResult] = MacStockSearch.search, didSave: @escaping () -> Void) {
        names = Dictionary(quotes.map { ($0.symbol,$0.name) },uniquingKeysWith:{ first,_ in first })
        self.defaults = defaults; self.lookup = lookup; self.didSave = didSave; symbols = MacDataPreferences.load(defaults).symbols
        super.init(window: MacBridgeSettingsStyle.window(UiText.text("stocks.title"), width: 720, height: 680))
        window?.contentMinSize = NSSize(width: 620, height: 520)
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("stocks.title"),subtitle:UiText.text("stocks.subtitle_search"))
        query.identifier = .init("stock-query")
        UiText.placeholder(query,"stocks.input_placeholder_mac"); query.delegate = self; query.target = self; query.action = #selector(searchNow)
        market.target = self; market.action = #selector(filter)
        let entry = MacBridgeSettingsStyle.row([market,query,MacSettingsButton(UiText.text("stocks.search")) { [weak self] in self?.performSearch() }]); query.setContentHuggingPriority(.defaultLow,for:.horizontal); page.add(entry)
        page.add(results); results.heightAnchor.constraint(equalToConstant:180).isActive = true
        results.table.target = self; results.table.doubleAction = #selector(pick)
        page.add(MacSettingsButton(UiText.text("stocks.add_watchlist")) { [weak self] in self?.addSelected() })
        page.section(UiText.text("stocks.watchlist")); page.add(selected); selected.heightAnchor.constraint(equalToConstant:220).isActive = true
        page.add(MacBridgeSettingsStyle.row([MacSettingsButton(UiText.text("common.remove_selected")) { [weak self] in self?.remove() },MacSettingsButton(UiText.text("stocks.up")) { [weak self] in self?.move(-1) },MacSettingsButton(UiText.text("stocks.down")) { [weak self] in self?.move(1) },MacSettingsButton(UiText.text("stocks.batch_more")) { [weak self] in self?.showBatch() }]))
        window?.contentView = MacBridgeSettingsShell(body:page,status:status,actions:[MacSettingsButton(key: "common.save", role: .primary) { [weak self] in self?.save() },MacSettingsButton(key: "common.cancel", role: .cancel) { [weak self] in self?.window?.performClose(nil) }])
        UiText.bind(self, slot: "rows") { $0.renderSearchRows(); $0.renderSelectionRows() }
        refreshSelection()
        draftGuard = MacSettingsDraft(window) { [weak self] in guard let self else { return "" }; return self.symbols.joined(separator:",") + "|" + self.query.stringValue + "|" + String(self.market.indexOfSelectedItem) }
        draftGuard?.confirmDiscard = confirmDiscard
    }
    required init?(coder: NSCoder) { fatalError() }
    deinit { search?.cancel(); debounce?.invalidate() }
    func open() { MacSettingsControls.open(self) }
    func controlTextDidChange(_ notification:Notification) {
        debounce?.invalidate(); search?.cancel(); generation += 1
        guard !query.stringValue.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else { matches = []; filter(); return }
        debounce = Timer.scheduledTimer(withTimeInterval:0.35,repeats:false) { [weak self] _ in self?.performSearch() }
    }
    @objc private func searchNow() { performSearch() }
    @objc private func pick() { addSelected() }
    private func showBatch() {
        let form = MacBridgeSettingsForm(UiText.text("stocks.batch"),subtitle:UiText.text("stocks.batch_limit_note"),height:380)
        batch.stringValue = ""; batch.placeholderString = "sh000001, hk00700, usAAPL"; form.page.field(UiText.text("stocks.codes"),batch)
        if form.run() { addBatch() }
    }
    private func performSearch() {
        debounce?.invalidate(); search?.cancel(); generation += 1; let g = generation, text = query.stringValue
        UiText.set(status, UiText.text("stocks.searching"))
        search = Task { [weak self, lookup] in
            do { let result = try await lookup(text); guard !Task.isCancelled else { return }; await MainActor.run { guard let self, self.generation == g else { return }; self.matches = result; for item in result { self.names[item.symbol] = item.name }; self.filter(); UiText.set(self.status, UiText.text("stocks.found_mac", result.count)) } }
            catch { guard !Task.isCancelled else { return }; await MainActor.run { guard let self, self.generation == g else { return }; UiText.set(self.status, UiText.text("stocks.search_failed_mac")) } }
        }
    }
    @objc private func filter() { shown = matches.filter { market.indexOfSelectedItem == 0 || String($0.symbol.prefix(2)) == ["", "sh", "sz", "bj", "hk", "us"][market.indexOfSelectedItem] }; renderSearchRows() }
    private func refreshSelection() { renderSelectionRows(); UiText.set(status, UiText.text("stocks.count_mac", symbols.count)) }
    private func renderSearchRows() { results.translatedRows(shown.map { [$0.name, $0.marketTitle, $0.symbol] }) }
    private func renderSelectionRows() { selected.translatedRows(symbols.map { symbol in [names[symbol] ?? symbol, MacStockSearchResult(symbol:symbol,name:"",pinyin:"").marketTitle, symbol] }) }
    private func add(_ values: [String]) { var draft = symbols; for value in values where !draft.contains(value) { draft.append(value) }; guard draft.count <= 20 else { UiText.set(status, UiText.text("stocks.limit_mac")); return }; symbols = draft; refreshSelection() }
    private func addSelected() { guard shown.indices.contains(results.selectedRow) else { return }; add([shown[results.selectedRow].symbol]); query.stringValue = "" }
    private func addBatch() { let parts = batch.stringValue.components(separatedBy: CharacterSet(charactersIn: ",，;； \n\t")).filter { !$0.isEmpty }; let values = parts.compactMap(MacDataService.normalizeStock); guard values.count == parts.count else { UiText.set(status, UiText.text("stocks.prefix_required")); return }; add(values) }
    private func remove() { guard symbols.indices.contains(selected.selectedRow) else { return }; symbols.remove(at: selected.selectedRow); refreshSelection() }
    private func move(_ direction: Int) { let from = selected.selectedRow, to = from + direction; guard symbols.indices.contains(from), symbols.indices.contains(to) else { return }; symbols.swapAt(from, to); refreshSelection(); selected.select(to) }
    private func save() { defaults.set(symbols, forKey: "stock_symbols"); didSave(); close() }
}

private final class MacQuotaChart: NSView {
    var days: [MacQuotaTrend.Day] = [] { didSet { needsDisplay = true } }
    var points = false { didSet { needsDisplay = true } }
    private let percent = NumberFormatter()

    override init(frame: NSRect) {
        super.init(frame: frame)
        percent.locale = Locale(identifier: "en_US_POSIX")
    }

    required init?(coder: NSCoder) { fatalError() }

    override func setFrameSize(_ newSize: NSSize) {
        let resized = frame.size != newSize
        super.setFrameSize(newSize)
        if resized { needsDisplay = true }
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.controlBackgroundColor.setFill(); bounds.fill()
        let maxValue = points ? 100 : max(1, days.compactMap(\.used).max() ?? 1)
        let step = (bounds.width - 24) / CGFloat(max(1, days.count))
        guard step > 0 else { return }
        let valueFont = NSFont.systemFont(ofSize: 11)
        let dateStyle: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 10), .foregroundColor: NSColor.secondaryLabelColor]
        func formattedLabels(decimals: Int, suffix: String) -> [NSAttributedString] {
            percent.maximumFractionDigits = decimals
            let minimum = decimals == 0 ? 1.0 : 0.1
            let belowMinimum = decimals == 0 ? "<1" : "<0.1"
            return days.map { day in
                let value = day.used.flatMap { amount in
                    amount > 0 && amount < minimum ? belowMinimum : percent.string(from: NSNumber(value: amount))
                }
                return NSAttributedString(string: value.map { $0 + suffix } ?? "—", attributes: [.font: valueFont,
                    .foregroundColor: day.used == nil ? NSColor.secondaryLabelColor : NSColor.labelColor])
            }
        }
        func needsMoreRoom(_ labels: [NSAttributedString]) -> Bool { labels.contains { $0.size().width + 2 > step } }

        var labels = points ? [] : formattedLabels(decimals: 1, suffix: "%")
        var unit: NSAttributedString?
        if needsMoreRoom(labels) {
            labels = formattedLabels(decimals: 0, suffix: "%")
            if needsMoreRoom(labels) {
                labels = formattedLabels(decimals: 0, suffix: "")
                unit = NSAttributedString(string: UiText.get("history.weekly_percent"), attributes: dateStyle)
            }
        }
        let vertical = needsMoreRoom(labels)
        let sizes = labels.map { $0.size() }
        let labelHeight = sizes.map { vertical ? $0.width : $0.height }.max() ?? 0
        let headerHeight = unit == nil ? CGFloat(0) : 16
        let plotHeight = max(1, bounds.height - max(62, 42 + labelHeight) - headerHeight)
        unit?.draw(at: NSPoint(x: 12, y: bounds.height - 18))
        let line = NSBezierPath()
        for (index, day) in days.enumerated() {
            let x = 12 + CGFloat(index) * step, center = x + step / 2
            let height = day.used.map { max(1, CGFloat($0 / maxValue) * plotHeight) } ?? 2
            if points {
                if let value = day.used {
                    let point = NSPoint(x: center, y: 30 + CGFloat(value / maxValue) * plotHeight)
                    if line.isEmpty { line.move(to: point) } else { line.line(to: point) }
                } else {
                    NSColor.separatorColor.setFill(); NSRect(x: x + 2, y: 30, width: max(1, step - 4), height: height).fill()
                }
            } else {
                let fill: NSColor = day.used == nil ? .separatorColor : day.partial ? .systemOrange : .controlAccentColor
                fill.setFill()
                NSRect(x: x + 2, y: 30, width: max(1, step - 4), height: height).fill()
                let label = labels[index], size = sizes[index], top = 34 + height
                if vertical, day.used != nil {
                    NSGraphicsContext.saveGraphicsState()
                    let transform = NSAffineTransform()
                    transform.translateX(by: center + size.height / 2, yBy: top)
                    transform.rotate(byDegrees: 90)
                    transform.concat()
                    label.draw(at: .zero)
                    NSGraphicsContext.restoreGraphicsState()
                } else {
                    label.draw(at: NSPoint(x: center - size.width / 2, y: top))
                }
            }
            if days.count <= 7 || index % max(1, days.count / 6) == 0 {
                let label = NSAttributedString(string: day.label, attributes: dateStyle)
                let x = min(max(0, center - label.size().width / 2), max(0, bounds.width - label.size().width))
                label.draw(at: NSPoint(x: x, y: 10))
            }
        }
        if points { NSColor.controlAccentColor.setStroke(); line.lineWidth = 2; line.stroke() }
    }
}
final class MacQuotaHistoryWindow: NSWindowController {
    private let store: MacDataStore
    private let days = MacSettingsControls.popup(keys:["history.range7","history.range30"]), chart = MacQuotaChart()
    private let metric = MacSettingsControls.popup(keys:["history.daily_metric","history.hourly_metric"])
    private var timer: Timer?
    private var displayedDays: [MacQuotaTrend.Day] = []
    private let detail = MacBridgeSettingsStyle.note(UiText.text("history.select_date"))
    private let table = MacSettingsTable(keys:["history.date_beijing","history.observed","history.integrity"]), status = MacBridgeSettingsStyle.note("")
    init(store: MacDataStore) {
        self.store = store; super.init(window: MacBridgeSettingsStyle.window(UiText.text("history.title"), width: 820, height: 700))
        let page = MacBridgeSettingsPage(); page.heading(UiText.text("history.title"), subtitle: UiText.text("history.mac_note"))
        page.add(MacBridgeSettingsStyle.row([metric,days])); days.target = self; days.action = #selector(refresh); metric.target = self; metric.action = #selector(refresh)
        page.add(chart); chart.heightAnchor.constraint(equalToConstant: 200).isActive = true
        page.add(table); table.heightAnchor.constraint(equalToConstant: 300).isActive = true
        page.add(detail); table.selected = { [weak self] index in if self?.chart.points == false { self?.showDetail(index) } }
        window?.contentView = MacBridgeSettingsShell(body: page, status: status, actions: [MacSettingsButton(key: "common.refresh", role: .utility) { [weak self] in self?.refresh() }]); refresh()
        UiText.bind(self,slot:"history") { $0.present() }
        timer = Timer.scheduledTimer(withTimeInterval:30,repeats:true) { [weak self] _ in if self?.window?.isVisible == true { self?.refresh() } }
    }
    deinit { timer?.invalidate() }
    required init?(coder: NSCoder) { fatalError() }
    func open() { refresh(); MacSettingsControls.open(self) }
    private var cachedTrend:MacQuotaTrend?, cachedHourly:[MacQuotaHistory.Observation]=[]
    @objc private func refresh() {
        let count=days.indexOfSelectedItem==0 ? 7:30
        cachedTrend=store.history(days:count);cachedHourly=store.hourlyHistory(days:count);present()
    }
    private func present() {
        let selected=table.selectedRow
        defer { if selected>=0 && selected<table.rows.count { table.select(selected);if !chart.points { showDetail(selected) } } }
        chart.points = metric.indexOfSelectedItem == 1
        if chart.points {
            displayedDays = []; detail.stringValue = UiText.get("history.hourly_valid")
            let values = cachedHourly, formatter = DateFormatter(); formatter.dateFormat = "MM-dd HH:mm"; formatter.timeZone = TimeZone(identifier:"Asia/Shanghai")
            chart.days = values.map { .init(date:formatter.string(from:$0.at),label:formatter.string(from:$0.at),used:$0.primary,partial:false) }
            for (column,title) in zip(table.table.tableColumns,["history.sample_beijing","history.five_hour","history.reset_at"].map { UiText.get($0) }) { column.title = title }
            table.rows = values.reversed().map { [formatter.string(from:$0.at),$0.primary.map { String(format:"%.2f",$0) } ?? "—",$0.primaryReset.map(formatter.string(from:)) ?? "—"] }
            status.stringValue = UiText.get("history.hourly_mac_note"); return
        }
        guard let value = cachedTrend else { status.stringValue = UiText.get("history.no_history"); return }
        for (column,title) in zip(table.table.tableColumns,["history.date_beijing","history.observed","history.integrity"].map { UiText.get($0) }) { column.title = title }
        chart.days = value.days; displayedDays = value.days.reversed()
        table.rows = displayedDays.map { [$0.date, $0.used.map { String(format: "%.2f", $0) } ?? "—", ($0.carryOver ?? 0) > 0 ? UiText.format("history.carry_mac",String(format:"%.2f",$0.carryOver!)) : ($0.partial ? UiText.get("history.partial_sample") : UiText.get("history.full_sample"))] }
        showDetail(table.selectedRow)
        let complete = value.days.filter { !$0.partial && $0.used != nil }
        let average = complete.isEmpty ? UiText.get("history.no_complete") : UiText.format("history.average_mac",String(format:"%.2f",complete.compactMap(\.used).reduce(0,+)/Double(complete.count)),complete.count)
        status.stringValue = value.storageWarning ? UiText.get("history.storage_warning") : UiText.format("history.unit_mac",average)
    }
    private func showDetail(_ index: Int) {
        guard displayedDays.indices.contains(index) else { detail.stringValue = UiText.get("history.select_detail"); return }
        let day = displayedDays[index]
        detail.stringValue = UiText.format("history.sample_detail",day.samples,day.resets,day.uncertainResets,day.gaps,coverage(day))
    }
    private func coverage(_ day:MacQuotaTrend.Day)->String {
        guard let samples=day.coverageSamples,samples.count==4 else { return day.coverage ?? UiText.get("history.coverage_unknown") }
        let clock=DateFormatter();clock.timeZone=TimeZone(identifier:"Asia/Shanghai");clock.dateFormat="MM-dd HH:mm:ss"
        let values=samples.map { sample -> String in
            guard let at=sample.at else { return "—" }
            return UiText.format("history.sample_value",clock.string(from:at),sample.weekly.map { String(format:"%.2f%%",$0) } ?? UiText.get("history.unknown"))
        }
        return UiText.format("history.coverage",values[0],values[1],values[2],values[3])
    }

}
