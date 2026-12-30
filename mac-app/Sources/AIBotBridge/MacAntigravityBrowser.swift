import Foundation

/// Main-queue only. One browser per authenticated TAB5 tap. Paths and ACP IDs
/// stay local, and no history is fetched while building the directory.
final class MacAntigravityBrowser {
    static func installedCLI()->String? {
        let home=FileManager.default.homeDirectoryForCurrentUser
        return [home.appendingPathComponent(".local/bin/agy").path,"/opt/homebrew/bin/agy","/usr/local/bin/agy"]
            .first(where:MacAntigravityAcpConnection.validExecutable)
    }
    struct Row {
        let projectID:String, projectTitle:String, id:String, title:String
    }
    private let current:()->Bool
    private let executable:String?
    private let desktop: MacGeminiDesktop?
    private let pageIndex: Int
    private let grouped: Bool
    private var cached: [MacAntigravitySessionChoice]?
    private var appRows = Set<String>()
    private(set) var appSelection: MacGeminiDesktop.Selection?
    private var peer:MacAntigravityAcpConnection?
    private var choices:[String:MacAntigravitySessionChoice]=[:]
    private var rows:[Row]?
    private(set) var stopped=false
    private var selection:String?
    private var generation=UUID()
    private var loaded:MacAntigravityApprovedPreview?
    init(executable:String?, desktop: MacGeminiDesktop? = nil, pageIndex: Int = 0,
         grouped: Bool = false, cached: [MacAntigravitySessionChoice]? = nil, current:@escaping ()->Bool) {
        self.desktop = desktop
        self.pageIndex = pageIndex
        self.grouped = grouped
        self.cached = cached
        self.current=current
        self.executable=executable
    }

    private func valid()->Bool {
        guard !stopped else{return false}
        guard current() else{cancel();return false}
        return true
    }
    private func monitor() {
        guard valid() else{return}
        DispatchQueue.main.asyncAfter(deadline:.now()+0.25){[weak self] in self?.monitor()}
    }
    func cancel() {
        stopped=true
        rows=nil
        cached = nil
        appRows.removeAll()
        choices.removeAll()
        clearSelection()
    }
    private func clearSelection() {
        generation=UUID()
        selection=nil
        loaded=nil
        appSelection=nil
        let old=peer
        peer=nil
        old?.disconnect()
    }
    func start() {
        guard valid(),peer==nil,rows==nil else{return}
        monitor()
        guard let desktop else { browseCLI(after: []); return }
        if grouped, let cached { self.cached = nil; rows = menu(cached); return }
        DispatchQueue.global(qos: .utility).async { [weak self, current] in
            let result = desktop.entries(names: true, current: current)
            DispatchQueue.main.async {
                guard let self, self.valid() else { return }
                if self.grouped {
                    guard let result else { self.cancel(); return }
                    self.rows = self.menu(result.map { $0.choice })
                    return
                }
                let rows = self.makeRows((result ?? []).map { $0.choice }, app: true)
                let pages = Dictionary(grouping: rows, by: { $0.projectID }).values.reduce(0) { $0 + ($1.count + 3) / 4 }
                if self.pageIndex < pages { self.rows = rows }
                else { self.browseCLI(after: rows) }
            }
        }
    }

    // Match the single-line LVGL title budget. Keep the original choice local,
    // including when two workspaces or two shortened titles look identical.
    private func menu(_ values: [MacAntigravitySessionChoice]) -> [Row] {
        let groups = Dictionary(grouping: values, by: { $0.groupKey })
        var visited = Set<String>(), labels = Set<String>(), titles = Set<String>()
        var result = [Row]()
        for item in values where visited.insert(item.groupKey).inserted {
            let leaf = item.groupLabel
            let base = MacAntigravityPreviewText.safe(leaf == "brain" ? "Antigravity" : leaf, limit: 40) ?? "Gemini"
            var label = base, number = 2
            while !labels.insert(label.lowercased()).inserted { label = base + " (\(number))"; number += 1 }
            let project = MacTab5Protocol.identifier()
            for choice in groups[item.groupKey] ?? [] {
                let raw = choice.title ?? "Gemini"
                var text = "", width = 0
                for scalar in raw.unicodeScalars {
                    width += "0123456789abcdefghijklmnopqrstuvwxyz .-".unicodeScalars.contains(scalar) ? 18 : 26
                    if width > 286 { text = text.trimmingCharacters(in: .whitespaces) + "…"; break }
                    text.unicodeScalars.append(scalar)
                }
                var suffix = result.count + 1
                while !titles.insert(text).inserted {
                    text = String(raw.unicodeScalars.prefix(6)) + "… \(suffix)"
                    suffix += 1
                }
                let alias = MacTab5Protocol.identifier()
                choices[alias] = choice
                appRows.insert(alias)
                result.append(.init(projectID: project, projectTitle: label, id: alias, title: text))
            }
        }
        return result
    }

    private func makeRows(_ values: [MacAntigravitySessionChoice], app: Bool) -> [Row] {
        var projects = [String: String]()
        return values.map { item in
            let project = projects[item.groupKey] ?? MacTab5Protocol.identifier()
            projects[item.groupKey] = project
            let label = item.groupLabel
            let name = app ? (label == "brain" ? "Antigravity App" : "App · " + label) : label
            let id = MacTab5Protocol.identifier()
            choices[id] = item
            if app { appRows.insert(id) }
            return Row(projectID: project, projectTitle: MacAntigravityPreviewText.safe(name, limit: 48) ?? "Project",
                       id: id, title: item.title ?? "Gemini")
        }
    }

    private func browseCLI(after app: [Row]) {
        guard let executable else {
            if app.isEmpty { cancel() } else { rows = app }
            return
        }
        let client=MacAntigravityAcpConnection(mayRead:current,changed:{})
        peer=client
        client.browseLocalCatalog(executable:executable){[weak self,weak client] result in
            guard let self,let client,self.peer === client,self.valid() else{return}
            self.peer=nil
            if result.state != .connected && app.isEmpty { self.cancel(); return }
            self.rows = app + self.makeRows(result.state == .connected ? result.choices : [], app: false)
        }
    }
    static func page(_ rows:[Row],index:Int)->[Row] {
        var groups=[[Row]]()
        var visited=Set<String>()
        for first in rows where visited.insert(first.projectID).inserted {
            let group=rows.filter{$0.projectID==first.projectID}
            for offset in stride(from:0,to:group.count,by:4) {groups.append(Array(group.dropFirst(offset).prefix(4)))}
        }
        return groups.isEmpty ? []:groups[index % groups.count]
    }
    // Same immutable order as the grouped directory, never a fresh sort by time or title.
    func appMenu(_ page: [Row]) -> [MacAntigravitySessionChoice] {
        let matched = page.compactMap { choices[$0.id] }
        return grouped && matched.count == page.count ? matched : []
    }

    func catalog()->[Row]? { valid() ? rows:nil }

    /// Only an explicit selection may call this method. Revalidate the
    /// directory and ID against a scoped list before asking for the replay.
    func select(project:String,id:String,permitted:@escaping ()->Bool = {true},
                completed:@escaping (MacAntigravityApprovedPreview?)->Void = {_ in})->Bool {
        guard valid(),let choice=choices[id],rows?.contains(where:{$0.id==id && $0.projectID==project})==true,
              MacAntigravityAcp.validLocalDirectory(choice.directory) else{return false}
        guard permitted() else{return false}
        clearSelection()
        selection=id
        let token=generation
        let allowed={ [current] in current() && permitted() }
        if appRows.contains(id), let desktop {
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let item = desktop.load(choice, current: allowed)
                DispatchQueue.main.async {
                    guard let self, self.generation == token, self.valid(), allowed() else { return }
                    self.appSelection = item
                    self.loaded = item?.preview
                    completed(self.loaded)
                }
            }
            return true
        }
        guard let executable else { return false }
        let check=MacAntigravityAcpConnection(mayRead:allowed,changed:{})
        peer=check
        check.browse(executable:executable,directory:choice.directory){[weak self] result in
            guard let self,self.generation==token,self.valid() else{return}
            guard allowed(),result.state == .connected,result.choices.contains(where:{$0.id==choice.id && $0.directory==choice.directory}),
                  MacAntigravityAcp.validLocalDirectory(choice.directory) else{self.clearSelection();completed(nil);return}
            let loader=MacAntigravityAcpConnection(mayRead:allowed){[weak self] in
                guard let self,self.generation==token,self.valid(),let client=self.peer else{return}
                if client.state == .connecting{return}
                guard allowed(),let replay=client.replay else{self.clearSelection();completed(nil);return}
                self.loaded = .init(title:choice.title ?? "Gemini",messages:replay.messages,
                                    filtered:replay.filtered,truncated:replay.truncated)
                completed(self.loaded)
            }
            self.peer=loader
            loader.openSelected(executable:executable,directory:choice.directory,choice:choice)
        }
        return true
    }
    func detail(project:String,id:String)->MacAntigravityApprovedPreview? {
        guard valid(),selection==id,appSelection != nil || peer?.publicationState == .connected,
              rows?.contains(where:{$0.id==id && $0.projectID==project})==true else{return nil}
        return loaded
    }
}
