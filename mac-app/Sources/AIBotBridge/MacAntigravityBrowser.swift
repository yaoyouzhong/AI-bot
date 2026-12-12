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
    private let executable:String
    private var peer:MacAntigravityAcpConnection?
    private var choices:[String:MacAntigravitySessionChoice]=[:]
    private var rows:[Row]?
    private(set) var stopped=false
    private var selection:String?
    private var generation=UUID()
    private var loaded:MacAntigravityApprovedPreview?
    init(executable:String,current:@escaping ()->Bool) {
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
        choices.removeAll()
        clearSelection()
    }
    private func clearSelection() {
        generation=UUID()
        selection=nil
        loaded=nil
        let old=peer
        peer=nil
        old?.disconnect()
    }
    func start() {
        guard valid(),peer==nil,rows==nil else{return}
        monitor()
        let client=MacAntigravityAcpConnection(mayRead:current,changed:{})
        peer=client
        client.browseLocalCatalog(executable:executable){[weak self,weak client] result in
            guard let self,let client,self.peer === client,self.valid() else{return}
            self.peer=nil
            guard result.state == .connected else{self.cancel();return}
            var projects=[String:String](), output=[Row]()
            for item in result.choices {
                let project=projects[item.directory] ?? MacTab5Protocol.identifier()
                projects[item.directory]=project
                let label=URL(fileURLWithPath:item.directory).lastPathComponent
                let id=MacTab5Protocol.identifier()
                self.choices[id]=item
                output.append(Row(projectID:project,projectTitle:MacAntigravityPreviewText.safe(label,limit:48) ?? "Project",
                                  id:id,title:item.title ?? "Gemini"))
            }
            self.rows=output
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
            loader.openSelected(executable:self.executable,directory:choice.directory,choice:choice)
        }
        return true
    }
    func detail(project:String,id:String)->MacAntigravityApprovedPreview? {
        guard valid(),selection==id,peer?.publicationState == .connected,
              rows?.contains(where:{$0.id==id && $0.projectID==project})==true else{return nil}
        return loaded
    }
}
