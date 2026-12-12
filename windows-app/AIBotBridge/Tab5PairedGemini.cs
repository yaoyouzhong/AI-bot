namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    // Only local ACP results supply paths and IDs. Device input is a page action.
    internal static (string Directory, AntigravitySessionChoice[] Items)[] GeminiPages(
        IEnumerable<AntigravitySessionChoice> choices)
    {
        return choices.Select(c => (Choice:c, Directory:AntigravityAcp.TryWindowsWorkspace(c.Directory,true,out var path)?path:null))
            .Where(x=>x.Directory is not null)
            .GroupBy(x=>x.Directory!,StringComparer.OrdinalIgnoreCase)
            .SelectMany(g=>g.Select(x=>x.Choice).Chunk(AntigravityTab5ReviewedShare.MaximumSessions)
                .Select(items=>(g.Key,items))).ToArray();
    }

    internal bool PublishPairedGemini(object ticket,string project,IReadOnlyList<AntigravitySessionChoice> items)
    {
        if(!ShareAntigravityRequestedStatus(ticket,AntigravitySessionState.Connected,true,ticket))return false;
        var titles=items.Select((c,i)=>AntigravityPreviewText.Safe(c.Title,AntigravityPreviewText.TitleBytes)??$"Gemini {i+1}").ToArray();
        lock(_reviewedLanGate)
        {
            if(ticket is ReadRequest request && CaptureAntigravityPreviewRecipient(ticket) is {} recipient &&
                ShareAntigravityHistory(ticket,[],recipient,project,ticket) &&
                _reviewedAntigravity.AttachMetadata(ticket,titles))
            {
                request.Lazy=true;
                return true;
            }
            _reviewedAntigravity.Revoke(ticket);
        }
        StopAntigravityShare(ticket);
        return false;
    }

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
        lock(_reviewedLanGate)
        {
            long wall=ReviewedWallClock();
            if(replay is null || wall<0 || wall>long.MaxValue-1000 || ticket is not ReadRequest request ||
               !Current() || ReviewedBindingLocked(request.Pair,ticket) is not {} binding ||
               !_reviewedAntigravity.CompleteSelection(ticket,request.Pair,binding.Key,selection,replay,
                   PublicationClock(),(wall/1000+1)*1000))return false;
            request.Selection=null;
            Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            return true;
        }
    }

    internal async Task ReadPairedGeminiAsync(object ticket)
    {
        if(ticket is not ReadRequest request || !AntigravityReadRequestCurrent(ticket))return;
        AntigravityAcpConnection? connection=null;
        using var lifetime=new CancellationTokenSource();
        try
        {
            var executable=AntigravityQuota.FindExecutable(installedOnly:true);
            if(executable is null)return;
            var catalog=await AntigravityAcpConnection.BrowseAsync(executable,Path.GetDirectoryName(executable)!,
                lifetime.Token,pairedCatalog:true);
            if(catalog.State!=AntigravitySessionState.Connected || !AntigravityReadRequestCurrent(ticket))return;
            var pages=GeminiPages(catalog.Choices).Where(p=>AntigravityAcpConnection.ValidWorkspace(p.Directory)).ToArray();
            (string directory,AntigravitySessionChoice[] items)=pages.Length==0?("",Array.Empty<AntigravitySessionChoice>()):pages[request.Page%pages.Length];
            var project=AntigravityPreviewText.Safe(Path.GetFileName(directory.TrimEnd('/')),48)??"Gemini";
            Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            if(!PublishPairedGemini(ticket,project,items))return;
            while(AntigravityReadRequestCurrent(ticket) && ReviewedRequestClock()-Interlocked.Read(ref request.LastRead)<30000 &&
                (connection is null||connection.State==AntigravitySessionState.Connected) && Heartbeat())
            {
                if(PendingGeminiSelection(ticket) is not {} selection){await Task.Delay(400);continue;}
                connection?.Dispose();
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
