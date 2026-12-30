namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    // Only local App and ACP results supply paths and IDs. Device input is a page action.
    internal static (string Directory, AntigravitySessionChoice[] Items)[] GeminiPages(
        IEnumerable<AntigravitySessionChoice> choices)
    {
        return choices.Select(c => (Choice:c, Directory:AntigravityAcp.TryWindowsWorkspace(c.Directory,true,out var path)?path:null))
            .Where(x=>x.Directory is not null)
            .GroupBy(x=>x.Directory!,StringComparer.OrdinalIgnoreCase)
            .SelectMany(g=>g.Select(x=>x.Choice).Chunk(AntigravityTab5ReviewedShare.MaximumSessions)
                .Select(items=>(g.Key,items))).ToArray();
    }

    internal sealed record GeminiHeading(int Group,string Project,string Title);
    internal static GeminiHeading[] GeminiDirectory(IReadOnlyList<AntigravitySessionChoice> items,string[] titles)
    {
        var groups=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var names=new List<string>();
        return items.Select((choice,i)=>{
            if(!AntigravityAcp.TryWindowsWorkspace(choice.Directory,true,out var path))
                throw new InvalidOperationException("Invalid App project");
            if(!groups.TryGetValue(path,out int group)){
                groups[path]=group=names.Count;
                var leaf=Path.GetFileName(path.TrimEnd('/','\\'));
                var label=AntigravityPreviewText.Safe(leaf=="brain"?"Antigravity":leaf,40)??"Gemini";
                string name=label;
                for(int suffix=2;names.Contains(name,StringComparer.OrdinalIgnoreCase);suffix++)name=$"{label} ({suffix})";
                names.Add(name);
            }
            return new GeminiHeading(group,names[group],titles[i]);
        }).ToArray();
    }

    // R13 and R14 use static LVGL labels for the directory and selected title.
    // DOT mode writes into that buffer. Keep each display label within a
    // single 308 px row. Identity remains the granted opaque ID and snapshot.
    internal static string[] GeminiMenuTitles(string[] titles)
    {
        var labels=new string[titles.Length];
        var used=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<titles.Length;i++){
            var title=titles[i];
            int units=0,end=0;
            foreach(var rune in title.EnumerateRunes()){
                int width=rune.Value is >= '0' and <= '9' or >= 'a' and <= 'z' or ' ' or '.' or '-' ? 18 : 26;
                if(units+width>286)break;
                units+=width;end+=rune.Utf16SequenceLength;
            }
            string label=end==title.Length?title:title[..end].TrimEnd()+"…";
            if(!used.Add(label)){
                int suffix=i+1;
                do {
                    label=string.Concat(title.EnumerateRunes().Take(6))+"… "+suffix++;
                }while(!used.Add(label));
            }
            labels[i]=label;
        }
        return labels;
    }

    internal bool PublishPairedGemini(object ticket,string project,IReadOnlyList<AntigravitySessionChoice> items)
    {
        if(!ShareAntigravityRequestedStatus(ticket,AntigravitySessionState.Connected,true,ticket))return false;
        var titles=items.Select((c,i)=>AntigravityPreviewText.Safe(c.Title,AntigravityPreviewText.TitleBytes)??$"Gemini {i+1}").ToArray();
        if(ticket is ReadRequest {Grouped:true})titles=GeminiMenuTitles(titles);
        lock(_reviewedLanGate)
        {
            if(ticket is ReadRequest request && CaptureAntigravityPreviewRecipient(ticket) is {} recipient &&
                ShareAntigravityHistory(ticket,[],recipient,project,ticket) &&
                _reviewedAntigravity.AttachMetadata(ticket,titles,request.Grouped))
            {
                if(request.Grouped){
                    request.Headings=GeminiDirectory(items,titles);
                    request.FocusMenu=items.ToArray();
                }
                request.Lazy=true;
                return true;
            }
            _reviewedAntigravity.Revoke(ticket);
        }
        StopAntigravityShare(ticket);
        return false;
    }

    internal static Task<bool> WaitForGeminiSelectionAsync(object ticket,CancellationToken stop)=>
        ((ReadRequest)ticket).Selected.WaitAsync(400,stop);

    internal AntigravityTab5ReviewedShare.Selection? PendingGeminiSelection(object ticket)
    {
        lock(_reviewedLanGate)
            return ticket is ReadRequest request && request.Selection is {} pending &&
                RequestCurrentLocked(request,true) && ReviewedBindingLocked(request.Pair,ticket) is {} binding &&
                _reviewedAntigravity.StillSelecting(ticket,request.Pair,binding.Key,pending,PublicationClock())?pending:null;
    }

    // The opaque row is an index into this ticket's immutable local page. The
    // device cannot supply either the workspace or the ACP session identifier.
    internal async Task<bool> LoadGeminiSelectionAsync(object ticket,AntigravityTab5ReviewedShare.Selection selection,
        string directory,AntigravitySessionChoice[] items,Func<Task<AntigravitySessionList>> relist,
        Func<AntigravitySessionChoice,Func<bool>,Task<AntigravitySessionReplay?>> load)
    {
        bool Current()=>selection is not null&&ReferenceEquals(PendingGeminiSelection(ticket),selection);
        if(!Current() || selection.Index<0 || selection.Index>=items.Length)return false;
        var selected=items[selection.Index];
        if(!AntigravityAcp.SameDirectory(directory,selected.Directory))return false;
        var scoped=await relist();
        if(scoped.State!=AntigravitySessionState.Connected || !Current())return false;
        var matches=scoped.Choices.Where(c=>c.Id==selected.Id&&AntigravityAcp.SameDirectory(directory,c.Directory)).ToArray();
        if(matches.Length!=1)return false;
        var replay=await load(matches[0],Current);
        var target=matches[0];
        string state="readonly";
        if(replay!=null && Current() && GeminiDesktop.IsApp(target) &&
           Guid.TryParseExact(target.Id.AsSpan(4),"D",out var id) && id!=Guid.Empty)
            state=GeminiCanReply(target)?await GeminiExchange(id,null,null):"busy";
        lock(_reviewedLanGate)
        {
            long wall=ReviewedWallClock();
            if(replay is null || wall<0 || wall>long.MaxValue-1000 || ticket is not ReadRequest request ||
               !Current() || ReviewedBindingLocked(request.Pair,ticket) is not {} binding ||
               !_reviewedAntigravity.CompleteSelection(ticket,request.Pair,binding.Key,selection,replay,
                   PublicationClock(),(wall/1000+1)*1000))return false;
            request.Selection=null;
            request.Target=state=="ready"?target:null;
            request.ReplyState=state;
            Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            return true;
        }
    }

    // Wake on the actual paired request, independent of the tray refresh.
    // Only one owner at a time. Coalesced requests always use the latest ticket.
    private readonly SemaphoreSlim _geminiRequested=new(0,1);
    // The directory stays local. Even a warm directory still needs a
    // fresh authenticated ticket. Selection always relists the local App.
    private sealed record GeminiIndex(Tab5Pairing Pair,string Registration,long Generation,
        long Revision,long At,AntigravitySessionList Catalog);
    private volatile GeminiIndex? _geminiIndex;
    private long _geminiRevision;

    private GeminiIndex? CurrentGeminiIndex(Tab5Pairing? pair)
    {
        var index=_geminiIndex;
        return index is not null && ReferenceEquals(index.Pair,pair) &&
            index.Generation==Interlocked.Read(ref _reviewedRequestRevocation) &&
            PublicationClock()-index.At is >=0 and <30000 &&
            index.Registration==AntigravityRegistration(pair) ? index : null;
    }

    internal long GeminiCatalogRevision(Tab5Pairing? pair)=>CurrentGeminiIndex(pair)?.Revision??0;

    private object? GeminiFocus(Tab5Pairing pair,ToolState? tool)
    {
        if(tool is not {State:"working", Running:1, GeminiFocus:{} focus} || CurrentGeminiIndex(pair)==null)return null;
        lock(_reviewedLanGate){
            if(!ReferenceEquals(pair,_store.Current) || (LinkEpochLocked(pair,"USB")<0 &&
               LinkEpochLocked(pair,"BLE")<0 && LinkEpochLocked(pair,"Wi-Fi")<0))return null;
            var request=_reviewedGrantRequest;
            if(request is {Grouped:true,Lazy:true} && ReferenceEquals(request.Pair,pair) && RequestCurrentLocked(request,true))
                return focus.Projection(DateTimeOffset.UtcNow,request.FocusMenu,request.FocusShare);
            return focus.Projection(DateTimeOffset.UtcNow,[],null);
        }
    }

    internal bool UpdateGeminiIndex(Func<AntigravitySessionList> catalog)
    {
        var pair=_store.Current;
        long generation=Interlocked.Read(ref _reviewedRequestRevocation);
        var registration=AntigravityRegistration(pair);
        bool Live(){
            lock(_reviewedLanGate)
                return pair is not null && ReferenceEquals(pair,_store.Current) &&
                    generation==Interlocked.Read(ref _reviewedRequestRevocation) &&
                    (LinkEpochLocked(pair,"USB")>=0 || LinkEpochLocked(pair,"BLE")>=0 || LinkEpochLocked(pair,"Wi-Fi")>=0);
        }
        if(pair is null||string.IsNullOrEmpty(registration)||!Live()){_geminiIndex=null;return false;}
        var next=catalog();
        if(!Live()||registration!=AntigravityRegistration(pair)){_geminiIndex=null;return false;}
        if(next.State!=AntigravitySessionState.Connected)return false;
        if(next.Choices.Count==0){_geminiIndex=null;return true;}
        var previous=CurrentGeminiIndex(pair);
        static (string,string,string?) Key(AntigravitySessionChoice c)=>(c.Id,c.Directory,c.Title);
        long revision=previous is not null && previous.Catalog.Choices.Select(Key).SequenceEqual(next.Choices.Select(Key))
            ? previous.Revision : Interlocked.Increment(ref _geminiRevision);
        _geminiIndex=new(pair,registration,generation,revision,PublicationClock(),next);
        return true;
    }

    private async Task MaintainGeminiIndexAsync(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested){
            bool ready=!BackgroundTransferPaused && UpdateGeminiIndex(GeminiDesktop.Local.Catalog);
            await Task.Delay(ready?10000:1500,stop);
        }
    }

    internal async Task RunPairedGeminiAsync(CancellationToken stop)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(stop);
        var index=Task.Run(()=>MaintainGeminiIndexAsync(lifetime.Token));
        var reads=ServeGeminiRequestsAsync(lifetime.Token);
        await Task.WhenAny(index,reads);
        lifetime.Cancel();
        try{await Task.WhenAll(index,reads);}
        finally{_geminiIndex=null;}
    }

    private async Task ServeGeminiRequestsAsync(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested){
            await _geminiRequested.WaitAsync(stop);
            if(!stop.IsCancellationRequested&&TakeAntigravityReadRequest() is {} ticket)
                await ReadPairedGeminiAsync(ticket,stop);
        }
    }

    internal async Task ReadPairedGeminiAsync(object ticket,CancellationToken stop=default)
    {
        if(ticket is not ReadRequest request || !AntigravityReadRequestCurrent(ticket))return;
        AntigravityAcpConnection? connection=null;
        using var lifetime=new CancellationTokenSource();
        try
        {
            var executable=request.Grouped?null:AntigravityQuota.FindExecutable(installedOnly:true);
            var app=GeminiDesktop.Local;
            var cached=request.Grouped?CurrentGeminiIndex(request.Pair):null;
            var desktop=cached?.Catalog??await Task.Run(app.Catalog);
            // An App page must not wait for a CLI launch or require CLI login.
            var appPages=GeminiPages(desktop.Choices);
            var catalog=request.Grouped || executable is null || request.Page<appPages.Length ? new AntigravitySessionList(AntigravitySessionState.Unavailable,[]) :
                await AntigravityAcpConnection.BrowseAsync(executable,Path.GetDirectoryName(executable)!,
                    lifetime.Token,pairedCatalog:true);
            if((catalog.State!=AntigravitySessionState.Connected && desktop.Choices.Count==0) ||
               !AntigravityReadRequestCurrent(ticket))return;
            var pages=appPages.Concat(GeminiPages(catalog.Choices)
                .Where(p=>AntigravityAcpConnection.ValidWorkspace(p.Directory))).ToArray();
            (string directory,AntigravitySessionChoice[] items)=pages.Length==0?("",Array.Empty<AntigravitySessionChoice>()):pages[request.Page%pages.Length];
            if(request.Grouped)items=appPages.SelectMany(p=>p.Items).ToArray();
            bool fromApp=items.Length>0&&GeminiDesktop.IsApp(items[0]);
            var label=Path.GetFileName(directory.TrimEnd('/'));
            var project=AntigravityPreviewText.Safe(fromApp?(label=="brain"?"Antigravity App":"App · "+label):label,48)??"Gemini";
            Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            if(!PublishPairedGemini(ticket,request.Grouped?"Gemini":project,items))return;
            while(!stop.IsCancellationRequested && AntigravityReadRequestCurrent(ticket) && ReviewedRequestClock()-Interlocked.Read(ref request.LastRead)<30000 &&
                (connection is null||connection.State==AntigravitySessionState.Connected) && Heartbeat())
            {
                if(PendingGeminiSelection(ticket) is not {} selection){
                    await WaitForGeminiSelectionAsync(ticket,stop);
                    continue;
                }
                connection?.Dispose();
                connection=null;
                if(fromApp){
                    if(selection.Index<0||selection.Index>=items.Length)return;
                    var reading=LoadGeminiSelectionAsync(ticket,selection,items[selection.Index].Directory,items,
                        ()=>Task.Run(app.Catalog),(choice,current)=>Task.Run(()=>app.Load(choice,current)));
                    while(await Task.WhenAny(reading,Task.Delay(400))!=reading)
                        if(!Heartbeat()){await reading;return;}
                    if(!await reading)return;
                    continue;
                }
                if(executable is null)return;
                var active=connection=new AntigravityAcpConnection();
                var loading=LoadGeminiSelectionAsync(ticket,selection,directory,items,
                    ()=>AntigravityAcpConnection.BrowseAsync(executable,directory,lifetime.Token),
                    async (choice,current)=>{
                        await active.OpenVerifiedAsync(executable,directory,choice,current);
                        return active.Replay;
                    });
                // The lease must stay live during a slow scoped list or replay.
                while(await Task.WhenAny(loading,Task.Delay(400))!=loading)
                {
                    if(Heartbeat())continue;
                    lifetime.Cancel();
                    active.Dispose();
                    await loading;
                    return;
                }
                if(!await loading)return;
            }
            bool Heartbeat()=>ShareAntigravityRequestedStatus(ticket,AntigravitySessionState.Connected,false,ticket) &&
                               ObserveAntigravityPreview(ticket,true);
        }
        finally
        {
            lifetime.Cancel();
            connection?.Dispose();
            StopAntigravityShare(ticket);
            EndAntigravityReadRequest(ticket);
        }
    }
}
