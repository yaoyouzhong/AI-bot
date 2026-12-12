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

    internal bool PublishPairedGemini(object ticket,string project,IReadOnlyList<AntigravityApprovedPreview> sessions)
    {
        if(!ShareAntigravityRequestedStatus(ticket,AntigravitySessionState.Connected,true,ticket))return false;
        if(CaptureAntigravityPreviewRecipient(ticket) is {} recipient &&
            ShareAntigravityHistory(ticket,sessions,recipient,project,ticket))return true;
        StopAntigravityShare(ticket);
        return false;
    }

    internal async Task ReadPairedGeminiAsync(object ticket)
    {
        if(ticket is not ReadRequest request || !AntigravityReadRequestCurrent(ticket))return;
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var executable=AntigravityQuota.FindExecutable(installedOnly:true);
            if(executable is null)return;
            var catalog=await AntigravityAcpConnection.BrowseAsync(executable,Path.GetDirectoryName(executable)!,
                timeout.Token,pairedCatalog:true);
            if(catalog.State!=AntigravitySessionState.Connected || !AntigravityReadRequestCurrent(ticket))return;
            var pages=GeminiPages(catalog.Choices).Where(p=>AntigravityAcpConnection.ValidWorkspace(p.Directory)).ToArray();
            string project="Gemini";
            var sessions=new List<AntigravityApprovedPreview>();
            using var connection=new AntigravityAcpConnection();
            if(pages.Length>0)
            {
                var (directory,items)=pages[request.Page%pages.Length];
                if(!AntigravityReadRequestCurrent(ticket))return;
                await connection.OpenSelectedAsync(executable,directory,items);
                if(connection.Replays is not {} replays||replays.Count!=items.Length)return;
                project=AntigravityPreviewText.Safe(Path.GetFileName(directory.TrimEnd('/')),48)??project;
                foreach(var replay in replays)
                {
                    if(replay.Messages.Count==0&&!replay.Partial)continue;
                    sessions.Add(new(replay.Title??$"Gemini {sessions.Count+1}",replay.Messages,replay.Filtered,replay.Truncated));
                }
            }
            Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            if(!PublishPairedGemini(ticket,project,sessions))return;
            while(AntigravityReadRequestCurrent(ticket) && ReviewedRequestClock()-Interlocked.Read(ref request.LastRead)<30000 &&
                (pages.Length==0||connection.State==AntigravitySessionState.Connected) &&
                ShareAntigravityRequestedStatus(ticket,AntigravitySessionState.Connected,false,ticket) &&
                ObserveAntigravityPreview(ticket,true))
                await Task.Delay(600);
        }
        finally
        {
            StopAntigravityShare(ticket);
            EndAntigravityReadRequest(ticket);
        }
    }
}
