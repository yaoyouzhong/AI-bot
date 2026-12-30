using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Existing authenticated RPC middleware using synthetic pairing/status/approved
// content only. No sockets, device, installed CLI, session store or account.
internal static class AntigravityTab5ReviewedRpcSelfTest
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Antigravity reviewed RPC: " + message);
    }

    internal static void Run()
    {
        AntigravityTab5ReviewedShareSelfTest.Run();
        if (!AppPaths.IsPublicSelfTest) throw new InvalidOperationException("Requires isolated self-test profile.");
        var store = new Tab5PairingStore(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AI-bot", "synthetic-antigravity-reviewed-pair.dat"));
        var pair = store.Pair("001122334456", @"USB\REVIEWED-FIXTURE");
        using var tasks = new Tab5CodexTasks(new Tab5CodexDesktop("unused-antigravity-reviewed-fixture"), () => [], new Tab5CodexJournal());
        using var service = new Tab5Service(store, tasks, presentationOnly: true) { DiagnosticInputClock = () => 0 };
        long clock = 10000, wall = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 30000,requestClock=10000,linkClock=10000;
        service.ReviewedRequestClock=()=>requestClock;service.ReviewedWifiClock=()=>linkClock;
        service.PublicationClock = () => clock;
        service.ReviewedWallClock = () => wall;
        var now = DateTimeOffset.UtcNow;
        var snapshot = new StatusSnapshot(1, "12:00", now.ToUnixTimeSeconds(), 0, now, new("idle", null), new("idle", null));
        service.SetBinding(new LanPairing(IPAddress.Parse("192.0.2.10"), 8765, "fixture"));
        string? registration = "synthetic-registration";
        service.AntigravityRegistryAllows = id => id == pair.DeviceId ? registration : null;
        service.ActivitySourceEnabled = true;
        service.Publish(snapshot);
        using var initial = JsonDocument.Parse(service.CurrentFrame!);
        string session = initial.RootElement.GetProperty("session").GetString()!;
        byte[] key = Convert.FromBase64String(pair.Key);
        var owner = new object();
        var preview = new AntigravityApprovedPreview("Reviewed fixture", [
            new("user", "Synthetic question", 0), new("assistant", "Reviewed synthetic answer", 0),
            new("user", "Second question", 1), new("assistant", new string('界', 2500), 1)], filtered:true, truncated:true);
        var secondPreview = new AntigravityApprovedPreview("Second reviewed conversation", [new("assistant","Second session text",0)]);
        var approved = new[] { preview, secondPreview };
        Check(service.CaptureAntigravityPreviewRecipient(owner) is null, "preview recipient available without authenticated live status consent");

        byte[]? ReadLink()
        {
            // Direct in-process middleware, not a network request.
            string nonce = Guid.NewGuid().ToString("N");
            return service.Respond(pair.DeviceId, nonce, Tab5Protocol.Proof(key, "GET|" + pair.DeviceId + "|" + nonce));
        }
        void ObserveLink() => Check(ReadLink() is not null, "synthetic authenticated status link");
        void GrantStatus()
        {
            Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,begin:true), "current status consent");
            service.RefreshPublication(); ObserveLink();
        }
        bool Begin(bool advanceWall = true)
        {
            var recipient = service.CaptureAntigravityPreviewRecipient(owner);
            bool ok = recipient is not null && service.ShareAntigravityHistory(owner,approved,recipient);
            if (ok && advanceWall) wall = (wall / 1000 + 1) * 1000;
            return ok;
        }
        Dictionary<string, object?> Request(string op) => new()
        {
            ["kind"] = "antigravity-read", ["v"] = 2, ["op"] = op,
            ["session"] = session, ["issuedAt"] = wall
        };

        (string Nonce, string Proof, byte[] Packet) Seal(Dictionary<string, object?> request)
        {
            string nonce = Guid.NewGuid().ToString("N");
            var packet = Tab5Protocol.Encrypt(key, nonce, JsonSerializer.SerializeToUtf8Bytes(request, JsonDefaults.Options));
            string digest = Convert.ToHexString(SHA256.HashData(packet)).ToLowerInvariant();
            return (nonce, Tab5Protocol.Proof(key, $"POST|/tab5/v1/rpc|{pair.DeviceId}|{nonce}|{digest}"), packet);
        }

        (int Status, JsonElement Body, Func<bool>? Delivery) Rpc(Dictionary<string, object?> request,
            string transport = "Wi-Fi", bool guard = true)
        {
            var sealedRequest = Seal(request);
            Func<bool>? delivery = null;
            var result = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet,
                CancellationToken.None, transport: transport, reviewedDelivery: guard ? valid => delivery = valid : null)
                .GetAwaiter().GetResult();
            if (result.Status != 200 || result.Packet is null) return (result.Status, default, delivery);
            var clear = Tab5Protocol.Decrypt(key, sealedRequest.Nonce, result.Packet);
            Check(clear.Length <= AntigravityTab5ReviewedShare.MaximumResponseBytes, "decoded response bounds");
            using var doc = JsonDocument.Parse(clear);
            return (doc.RootElement.GetProperty("status").GetInt32(), doc.RootElement.GetProperty("body").Clone(), delivery);
        }

        // The two previous device operations cannot trigger prefetch or an approval window.
        Check(Rpc(Request("request")).Status==400&&Rpc(Request("browse")).Status==400&&
            service.TakeAntigravityReadRequest() is null,"old operations fail closed");
        Check(Rpc(Request("catalog")).Status==403&&service.TakeAntigravityReadRequest() is null,"request without Wi-Fi");
        AntigravitySessionList Index(string title)=>new(AntigravitySessionState.Connected,
            [new("private-session-id",@"C:\private-project",title)]);
        Check(!service.UpdateGeminiIndex(()=>throw new InvalidOperationException("unpaired probe")),"no authenticated link");
        ObserveLink();
        Check(service.UpdateGeminiIndex(()=>Index("private-heading")),"index available");
        var version=service.GeminiCatalogRevision(pair);
        Check(version>0&&service.UpdateGeminiIndex(()=>Index("private-heading"))&&
            version==service.GeminiCatalogRevision(pair),"stable revision");
        service.RefreshPublication();
        using(var indexFrame=JsonDocument.Parse(service.CurrentFrame!)){
            Check(indexFrame.RootElement.GetProperty("data").GetProperty("geminiCatalogRevision").GetInt64()==version&&
                !indexFrame.RootElement.GetRawText().Contains("private-"),"status never contains directory data");
        }
        Check(!service.UpdateGeminiIndex(()=>new(AntigravitySessionState.Unavailable,[]))&&
            version==service.GeminiCatalogRevision(pair),"short index failure keeps the last directory");
        Check(service.UpdateGeminiIndex(()=>Index("changed"))&&version<service.GeminiCatalogRevision(pair),"changed title");
        registration=null;
        Check(service.GeminiCatalogRevision(pair)==0&&!service.UpdateGeminiIndex(()=>throw new InvalidOperationException("revoked probe")),"registration revoked");
        registration="synthetic-registration";
        Check(service.GeminiCatalogRevision(pair)==0,"registration cannot resurrect old directory");
        Check(Rpc(Request("catalog"),"USB").Status==403&&Rpc(Request("catalog"),"BLE").Status==403&&
            Rpc(Request("catalog"),guard:false).Status==403,"no authorization from another link or without delivery checks");
        Check(Rpc(Request("catalog"),"USB").Status==403&&Rpc(Request("catalog")).Status==202,"a Wi-Fi heartbeat does not authorize USB");
        var automatic=service.TakeAntigravityReadRequest()!;
        Check(service.PublishPairedGemini(automatic,"Gemini",[]),"empty paired catalog without desktop confirmation");
        service.RefreshPublication();ObserveLink();wall+=1000;
        var emptyCatalog=Rpc(Request("project-list"));
        Check(emptyCatalog.Status==200&&emptyCatalog.Body.GetProperty("sessions").GetArrayLength()==0,"empty directory is a valid response");
        service.StopAntigravityShare(automatic);service.EndAntigravityReadRequest(automatic);
        Check(emptyCatalog.Delivery?.Invoke()==false,"closed catalog cannot be delivered");

        // Test the same encrypted catalog, selection, text and receipt path
        // without exposing any real session or dispatching to an app.
        foreach(string link in new[]{"USB","BLE"})
        {
            requestClock+=10000;
            service.ObserveReviewedMailbox(link,pair);
            Check(Rpc(Request("catalog"),link,guard:false).Status==403,"mailbox writer required");
            Check(Rpc(Request("catalog"),link).Status==202,link+" catalog");
            var mailboxTicket=service.TakeAntigravityReadRequest()!;
            var targetId=Guid.NewGuid();
            AntigravitySessionChoice[] demo=[new("app:"+targetId,"C:/Demo","Local")];
            int deliveries=0;
            service.GeminiCanReply=c=>c.Id==demo[0].Id;
            service.GeminiExchange=(id,value,current)=>{
                if(value is null)return Task.FromResult("ready");
                Check(id==targetId&&value=="fixture"&&current?.Invoke()==true,"bound mailbox delivery");
                Interlocked.Increment(ref deliveries);return Task.FromResult("sent");
            };
            Check(service.PublishPairedGemini(mailboxTicket,"Demo",demo),"mailbox publish");
            wall+=1000;
            var catalogReply=Rpc(Request("project-list"),link);
            Check(catalogReply.Status==200&&catalogReply.Delivery?.Invoke()==true&&
                Rpc(Request("project-list")).Status==403,"no cross-link grant");
            var mailboxAlias=catalogReply.Body.GetProperty("share").GetString()!;
            var row=catalogReply.Body.GetProperty("sessions")[0];
            var select=Lease(mailboxAlias,RowId(row),RowToken(row));select["op"]="select";
            Check(Rpc(select,link).Status==202&&service.LoadGeminiSelectionAsync(mailboxTicket,
                service.PendingGeminiSelection(mailboxTicket)!,"C:/Demo",demo,
                ()=>Task.FromResult(new AntigravitySessionList(AntigravitySessionState.Connected,demo)),
                (_,_)=>Task.FromResult<AntigravitySessionReplay?>(new AntigravitySessionReplay(
                    AntigravitySessionState.Connected,"Demo",preview.Messages))).GetAwaiter().GetResult(),"mailbox selection");
            wall+=1000;
            row=Rpc(Request("project-list"),link).Body.GetProperty("sessions")[0];
            var detail=Rpc(History(mailboxAlias,RowId(row),RowToken(row)),link);
            Check(detail.Status==200&&detail.Body.GetProperty("entries")[1].GetProperty("text").GetString()=="Reviewed synthetic answer",
                "mailbox selected history");
            var query=Lease(mailboxAlias,RowId(row),RowToken(row));query["kind"]="gemini-reply";
            var submit=new Dictionary<string,object?>(query){["op"]="send",["message"]="fixture"};
            Check(Rpc(submit).Status==403&&Rpc(submit,link).Status==200&&Rpc(submit,link).Status==200&&
                SpinWait.SpinUntil(()=>Rpc(query,link).Body.GetProperty("reply").GetString()=="sent",2000)&&deliveries==1,
                "same link, one delivery with receipt");
            service.ObserveReviewedMailbox(link,null);
            service.ObserveReviewedMailbox(link,pair);
            Check(detail.Delivery?.Invoke()==false&&Rpc(query,link).Status==403&&!service.AntigravityReadRequestCurrent(mailboxTicket),
                "reconnection cannot resurrect the previous grant");
            service.StopAntigravityShare(mailboxTicket);service.EndAntigravityReadRequest(mailboxTicket);
            service.ObserveReviewedMailbox(link,null);
        }
        // A revoked response must stop even when a fragment was already sent.
        byte[] frame=new byte[132];frame[0]=1;frame[6]=124;
        int fragments=0;
        var pump=new Tab5BleVoice(_=>Task.FromResult(frame),(_,_)=>{
            fragments++;return Task.CompletedTask;},(_,_,_,_)=>{
                Tab5BleVoice.BindDelivery(()=>fragments==0);
                return Task.FromResult<(int Status,byte[]? Packet)>((200,new byte[500]));
            },247);
        try{pump.PumpAsync(CancellationToken.None).GetAwaiter().GetResult();Check(false,"revoked fragment escaped");}
        catch(IOException e) when(e.Message=="Mailbox response revoked"){Check(fragments==1,"only one fragment before revocation");}
        requestClock+=10000;service.RefreshPublication();ObserveLink();
        Check(Rpc(Request("catalog")).Status==202,"automatic re-entry");
        automatic=service.TakeAntigravityReadRequest()!;
        const string directory="C:/Fixture";
        var testId=Guid.NewGuid();
        string alpha="app:"+testId;
        int sent=0;
        const string sample="--你好 & '%'\n原会话";
        service.GeminiCanReply=choice=>choice.Id==alpha;
        service.GeminiExchange=(id,message,current)=>{
            if(message is null)return Task.FromResult("ready");
            Check(id==testId&&message==sample&&current?.Invoke()==true,"original target, literal message and live authorization");
            Interlocked.Increment(ref sent);
            return Task.FromResult("sent");
        };
        AntigravitySessionChoice[] items=[new(alpha,"/C:/Fixture","First"),new("beta","/c/Fixture","Second")];
        Check(service.PublishPairedGemini(automatic,"Fixture",items),"publish only local catalog metadata");
        service.RefreshPublication();ObserveLink();wall+=1000;
        var direct=Rpc(Request("project-list"));var directRows=direct.Body.GetProperty("sessions");
        string pageShare=direct.Body.GetProperty("share").GetString()!;
        string RowId(JsonElement row)=>row.GetProperty("id").GetString()!;
        string RowToken(JsonElement row)=>row.GetProperty("snapshot").GetString()!;
        Dictionary<string,object?> SelectRow(JsonElement row)
        {
            var query=Lease(pageShare,RowId(row),RowToken(row));query["op"]="select";return query;
        }
        int loads=0;
        bool LoadSelected(AntigravitySessionChoice[] scoped)=>service.LoadGeminiSelectionAsync(automatic,
            service.PendingGeminiSelection(automatic)!,directory,items,
            ()=>Task.FromResult(new AntigravitySessionList(AntigravitySessionState.Connected,scoped)),
            (choice,current)=>{
                Check(current(),"current before actual load");
                loads++;
                var source=choice.Id==alpha?preview:secondPreview;
                return Task.FromResult<AntigravitySessionReplay?>(new AntigravitySessionReplay(
                    AntigravitySessionState.Connected,choice.Title,source.Messages,source.Filtered,source.Truncated));
            }).GetAwaiter().GetResult();
        Check(directRows.GetArrayLength()==2&&directRows.EnumerateArray().All(row=>row.EnumerateObject().Count()==3&&
            !row.TryGetProperty("messageCount",out _))&&service.PendingGeminiSelection(automatic) is null&&
            Rpc(History(pageShare,RowId(directRows[0]),RowToken(directRows[0]))).Status==403,
            "unknown counts, no selected load or history before tap");
        var wake=Tab5Service.WaitForGeminiSelectionAsync(automatic,CancellationToken.None);
        var wrongRow=SelectRow(directRows[0]);wrongRow["snapshot"]=RowToken(directRows[1]);
        var wrongPage=SelectRow(directRows[0]);wrongPage["share"]=new string('0',32);
        var staleClick=SelectRow(directRows[0]);staleClick["issuedAt"]=wall-7000;
        Check(Rpc(wrongRow).Status==403&&Rpc(wrongPage).Status==403&&Rpc(staleClick).Status==409&&
            Rpc(SelectRow(directRows[0]),"USB").Status==403&&service.PendingGeminiSelection(automatic) is null,
            "stale, foreign, unpaired transport and mixed aliases rejected before load");
        Check(!wake.IsCompleted,"invalid request must not wake reader");
        Check(Rpc(SelectRow(directRows[0])).Status==202&&wake.GetAwaiter().GetResult()&&direct.Delivery?.Invoke()==false&&
            Rpc(Request("project-list")).Status==403&&Rpc(SelectRow(directRows[0])).Status==403,"single pending selection");
        Check(!LoadSelected([new(alpha,"C:/Other",null)])&&!LoadSelected([items[1]])&&loads==0,
            "workspace and session must still match before load");
        Check(LoadSelected(items)&&loads==1,"only clicked session loaded");
        wall+=1000;
        var loaded=Rpc(Request("project-list"));var loadedRows=loaded.Body.GetProperty("sessions");
        Check(loaded.Body.GetProperty("share").GetString()==pageShare&&RowId(loadedRows[0])==RowId(directRows[0])&&
            RowToken(loadedRows[0])!=RowToken(directRows[0])&&loadedRows[0].GetProperty("turnCount").GetInt32()==2&&
            loadedRows[1].EnumerateObject().Count()==3&&Rpc(SelectRow(directRows[1])).Status==403,"stable page, fresh generation");
        Dictionary<string,object?> ReplyQuery(JsonElement row,string? message=null)
        {
            var q=Lease(pageShare,RowId(row),RowToken(row));
            q["kind"]="gemini-reply";
            if(message!=null){q["op"]="send";q["message"]=message;}
            return q;
        }
        string Receipt(JsonElement row)=>Rpc(ReplyQuery(row)).Body.GetProperty("reply").GetString()!;
        var send=ReplyQuery(loadedRows[0],sample);
        Check(Receipt(loadedRows[0])=="ready"&&Rpc(send,"USB").Status==403&&Rpc(send,"BLE").Status==403&&
            Rpc(ReplyQuery(directRows[0],sample)).Status==403&&Rpc(ReplyQuery(loadedRows[1],sample)).Status==403&&
            Rpc(ReplyQuery(loadedRows[0]," ")).Status==400&&Rpc(ReplyQuery(loadedRows[0],new string('中',667))).Status==400&&
            Rpc(new Dictionary<string,object?>(send){["kind"]="antigravity-read"}).Status==400&&
            Rpc(new Dictionary<string,object?>(send){["target"]=testId}).Status==400&&sent==0,"no unbound sends");
        Check(Rpc(send).Body.GetProperty("reply").GetString()=="pending"&&Rpc(send).Status==200&&
            SpinWait.SpinUntil(()=>Receipt(loadedRows[0])=="sent",2000)&&sent==1,"one delivery per selection");
        var firstHistory=Rpc(History(pageShare,RowId(loadedRows[0]),RowToken(loadedRows[0])));
        Check(firstHistory.Body.GetProperty("entries")[1].GetProperty("text").GetString()=="Reviewed synthetic answer"&&
            Rpc(SelectRow(loadedRows[1])).Status==202&&firstHistory.Delivery?.Invoke()==false&&
            Rpc(History(pageShare,RowId(loadedRows[0]),RowToken(loadedRows[0]))).Status==403,"switch revokes first history");
        Check(LoadSelected(items)&&loads==2,"second click loads only second");
        wall+=1000;
        var switchedPage=Rpc(Request("project-list"));var nextRows=switchedPage.Body.GetProperty("sessions");
        Check(Rpc(send).Status==403&&Receipt(nextRows[1])=="readonly"&&
            Rpc(ReplyQuery(nextRows[1],sample)).Body.GetProperty("reply").GetString()=="readonly"&&sent==1,"revoked and CLI cannot send");
        var nextHistory=Rpc(History(pageShare,RowId(nextRows[1]),RowToken(nextRows[1])));
        Check(nextRows[0].EnumerateObject().Count()==3&&nextHistory.Body.GetProperty("entries")[0].GetProperty("text").GetString()=="Second session text"&&
            Rpc(Lease(pageShare,RowId(loadedRows[0]),RowToken(loadedRows[0]))).Status==403,"second result bound to second click only");
        Check(Rpc(SelectRow(nextRows[0])).Status==202&&nextHistory.Delivery?.Invoke()==false,"switch clears queued result");
        Check(service.LoadGeminiSelectionAsync(automatic,service.PendingGeminiSelection(automatic)!,directory,items,
            ()=>Task.FromResult(new AntigravitySessionList(AntigravitySessionState.Connected,items)),
            (_,_)=>Task.FromResult<AntigravitySessionReplay?>(new AntigravitySessionReplay(
                AntigravitySessionState.Connected,null,[]))).GetAwaiter().GetResult(),"real empty session");
        wall+=1000;
        var emptyPage=Rpc(Request("project-list"));var emptyRow=emptyPage.Body.GetProperty("sessions")[0];
        Check(emptyRow.GetProperty("turnCount").GetInt32()==0&&!emptyRow.GetProperty("filtered").GetBoolean()&&
            !emptyRow.GetProperty("truncated").GetBoolean()&&
            Rpc(History(pageShare,RowId(emptyRow),RowToken(emptyRow))).Status==403,"genuine zero has no fake content or omission");
        Check(Rpc(SelectRow(emptyPage.Body.GetProperty("sessions")[1])).Status==202,"pending before page switch");
        var deferred=new TaskCompletionSource<AntigravitySessionList>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingLoad=service.LoadGeminiSelectionAsync(automatic,service.PendingGeminiSelection(automatic)!,directory,items,
            ()=>deferred.Task,(_,_)=>throw new InvalidOperationException("stale load attempted"));
        Check(Rpc(Request("catalog")).Status==202&&emptyPage.Delivery?.Invoke()==false,"next page revokes prior snapshot immediately");
        deferred.SetResult(new(AntigravitySessionState.Connected,items));
        Check(!pendingLoad.GetAwaiter().GetResult(),"late metadata cannot load a session on the next page");
        service.StopAntigravityShare(automatic);service.EndAntigravityReadRequest(automatic);
        service.EndAntigravityReadRequest(service.TakeAntigravityReadRequest()!);
        requestClock+=10000;service.RefreshPublication();ObserveLink();
        Check(Rpc(Request("projects")).Status==202,"explicit App directory");
        var menu=service.TakeAntigravityReadRequest()!;
        string full="多客户端项目管理与会话选择及阅读历史";
        var labels=Tab5Service.GeminiMenuTitles([full,full+"续","Short",new string('W',40),"项目😀测试"]);
        Check(labels.Distinct().Count()==5&&labels[0].EndsWith("…")&&labels[0].Length<=12&&
              labels[2]=="Short"&&labels[3].Length<=12&&labels[4]=="项目😀测试","display-safe distinct labels");
        var ten=Enumerable.Range(0,10).Select(i=>new AntigravitySessionChoice($"app:{Guid.NewGuid():D}",
            i<6?"C:/Fixture":"C:/Other",i==6?full:$"Row {i}")).ToArray();
        Check(service.PublishPairedGemini(menu,"Gemini",ten),"directory beyond one legacy page");
        service.RefreshPublication();ObserveLink();wall+=1000;
        var firstMenu=Rpc(Request("project-list"));
        string menuAlias=firstMenu.Body.GetProperty("share").GetString()!;
        Dictionary<string,object?> At(string op,int offset){
            var query=Request(op);query["share"]=menuAlias;query["offset"]=offset;return query;
        }
        var batch=Rpc(At("directory",0));var tail=Rpc(At("directory",8));
        Check(batch.Status==200&&batch.Body.GetProperty("total").GetInt32()==10&&
            batch.Body.GetProperty("entries").GetArrayLength()==8&&tail.Body.GetProperty("entries").GetArrayLength()==2&&
            tail.Body.GetProperty("entries")[1].GetProperty("project").GetString()=="Other"&&
            Rpc(At("row",9)).Body.GetProperty("sessions")[0].GetProperty("title").GetString()=="Row 9"&&
            Rpc(At("row",10)).Status==403&&Rpc(At("directory",-1)).Status==403,"complete bounded menu, last row and offset guards");
        var wrong=At("row",0);wrong["share"]=pageShare;
        Check(Rpc(wrong).Status==403&&service.PendingGeminiSelection(menu)==null,"old share denied, no implicit load");
        // Exercise the full grouped path, including a previously resolved row and
        // a row beyond both the legacy page and the first metadata batch.
        foreach(int index in new[]{9,0,6,9}){
            var menuRow=Rpc(At("row",index)).Body.GetProperty("sessions")[0];
            var heading=(index<8?batch:tail).Body.GetProperty("entries")[index%8].GetProperty("title").GetString();
            Check(menuRow.GetProperty("title").GetString()==heading&&(index!=6||heading==labels[0]),
                "directory and row keep identical compact title");
            var selection=Lease(menuAlias,RowId(menuRow),RowToken(menuRow));selection["op"]="select";
            Check(Rpc(selection).Status==202,"select grouped row");
            var pending=service.PendingGeminiSelection(menu)!;
            Check(pending.Index==index&&Rpc(Request("project-list")).Status==403,"loading cannot expose old grant");
            Check(service.LoadGeminiSelectionAsync(menu,pending,ten[index].Directory,ten,
                ()=>Task.FromResult(new AntigravitySessionList(AntigravitySessionState.Connected,ten)),
                (choice,current)=>Task.FromResult<AntigravitySessionReplay?>(choice==ten[index]&&current()
                    ?new(AntigravitySessionState.Connected,choice.Title,preview.Messages,false,false):null))
                .GetAwaiter().GetResult(),"load selected grouped session");
            wall+=1000;
            var result=Rpc(Request("project-list"));
            var rows=result.Body.GetProperty("sessions");var resolved=rows[0];
            Check(rows.GetArrayLength()==1&&RowId(resolved)==RowId(menuRow)&&RowToken(resolved)!=RowToken(menuRow)
                &&result.Delivery?.Invoke()==true,"one fresh resolved alias");
            var read=History(menuAlias,RowId(resolved),RowToken(resolved),1);
            var latest=Rpc(read);
            Check(latest.Status==200&&latest.Delivery?.Invoke()==true&&latest.Body.GetProperty("turn").GetInt32()==1,
                "read latest turn in selected project");
            var renewed=Lease(menuAlias,RowId(resolved),RowToken(resolved));renewed["kind"]="gemini-reply";
            Check(Rpc(renewed).Status==200&&Rpc(selection).Status==403,"lease current only, stale selection denied");
        }
        service.StopAntigravityShare(menu);service.EndAntigravityReadRequest(menu);
        Check(batch.Delivery?.Invoke()==false&&Rpc(At("directory",0)).Status==403,"menu revoked with ticket");
        requestClock+=10000;service.RefreshPublication();ObserveLink();
        var extraRequest=Request("catalog");extraRequest["path"]=@"C:\Synthetic\Project";
        Check(Rpc(extraRequest).Status==400,"remote project selection rejected");
        var staleRequest=Request("catalog");staleRequest["issuedAt"]=wall-7000;
        Check(Rpc(staleRequest).Status==409,"expired device intent rejected");
        var sealedIntent=Seal(Request("catalog"));
        var intentResponse=service.RpcAsync(pair.DeviceId,sealedIntent.Nonce,sealedIntent.Proof,sealedIntent.Packet,CancellationToken.None,
            transport:"Wi-Fi",reviewedDelivery:_=>{}).GetAwaiter().GetResult();
        using(var intentJson=JsonDocument.Parse(Tab5Protocol.Decrypt(key,sealedIntent.Nonce,intentResponse.Packet!)))
        {
            var body=intentJson.RootElement.GetProperty("body");
            Check(intentResponse.Status==200&&intentJson.RootElement.GetProperty("status").GetInt32()==202&&body.EnumerateObject().Count()==2&&
                body.GetProperty("v").GetInt32()==2&&body.GetProperty("pending").GetBoolean(),"nonconnected request acknowledged without contents");
        }
        var replayIntent=service.RpcAsync(pair.DeviceId,sealedIntent.Nonce,sealedIntent.Proof,sealedIntent.Packet,CancellationToken.None,
            transport:"Wi-Fi",reviewedDelivery:_=>{}).GetAwaiter().GetResult();
        using(var replayJson=JsonDocument.Parse(Tab5Protocol.Decrypt(key,sealedIntent.Nonce,replayIntent.Packet!)))
            Check(replayJson.RootElement.GetProperty("status").GetInt32()==409,"replayed device intent rejected");
        var ticket=service.TakeAntigravityReadRequest();
        Check(ticket is not null&&service.AntigravityReadRequestCurrent(ticket)&&service.TakeAntigravityReadRequest() is null&&
            Rpc(Request("catalog")).Status==202&&service.TakeAntigravityReadRequest() is null,"one pending window; duplicate deduplication");
        Check(Rpc(Request("project-list")).Status==403&&Rpc(Request("list")).Status==403,"pending does not authorize either list");
        Check(service.ShareAntigravityRequestedStatus(owner,AntigravitySessionState.Connected,true,ticket!),"request-bound status consent");
        service.RefreshPublication();ObserveLink();
        var projectRecipient=service.CaptureAntigravityPreviewRecipient(owner)!;
        Check(!service.ShareAntigravityHistory(owner,approved,projectRecipient,@"C:\Sensitive\Path",ticket)
            &&!service.ShareAntigravityHistory(owner,approved,projectRecipient,new string('界',17),ticket)
            &&!service.ShareAntigravityHistory(owner,approved,projectRecipient,"Fixture",new object()),"path, oversized and unbound request cannot grant");
        Check(service.ShareAntigravityHistory(owner,approved,projectRecipient,"Fixture",ticket),"explicit reviewed project approval");
        Check(Rpc(Request("project-list")).Status==403,"same-second project catalog refused");
        wall=(wall/1000+1)*1000;
        var firstProject=Rpc(Request("project-list"));var firstList=Rpc(Request("list"));
        var project=firstProject.Body.GetProperty("project");string firstId=project.GetProperty("id").GetString()!;
        string firstGrant=firstProject.Body.GetProperty("share").GetString()!;
        var firstSelection=firstProject.Body.GetProperty("sessions")[0];
        string firstAlias=firstSelection.GetProperty("id").GetString()!,firstSnapshot=firstSelection.GetProperty("snapshot").GetString()!;
        Check(firstProject.Status==200&&firstProject.Body.EnumerateObject().Count()==4&&project.EnumerateObject().Count()==2&&
            project.GetProperty("title").GetString()=="Fixture"&&firstId.Length==32&&firstId.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')&&
            firstList.Status==200&&firstList.Body.EnumerateObject().Count()==3&&firstList.Body.GetProperty("share").GetString()==firstGrant,
            "new project-list while legacy catalog shape remains intact");
        Check(Rpc(History(firstGrant,firstAlias,firstSnapshot)).Status==200&&Rpc(Lease(firstGrant)).Status==200,"project retains existing history and lease");
        Check(Rpc(Request("catalog")).Status==403&&firstProject.Delivery?.Invoke()==true,"short rate limit does not revoke existing consent");
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==202&&!service.AntigravityReadRequestCurrent(ticket!)&&firstProject.Delivery?.Invoke()==false&&
            firstList.Delivery?.Invoke()==false&&Rpc(Request("list")).Status==403&&Rpc(Request("project-list")).Status==403&&
            Rpc(History(firstGrant,firstAlias,firstSnapshot)).Status==403&&Rpc(Lease(firstGrant)).Status==403,"replacement revokes old project and all content");
        Check(!service.ShareAntigravityHistory(owner,approved,projectRecipient,"Old project",ticket),"old window approval cannot restore consent");
        service.EndAntigravityReadRequest(ticket!); // Late close of old form.
        var replacement=service.TakeAntigravityReadRequest();
        Check(replacement is not null&&service.AntigravityReadRequestCurrent(replacement)&&!ReferenceEquals(ticket,replacement),"old close cannot cancel replacement");
        Check(!service.ShareAntigravityRequestedStatus(owner,AntigravitySessionState.Connected,true,ticket!),"old request cannot attach new status");
        Check(service.ShareAntigravityRequestedStatus(owner,AntigravitySessionState.Connected,true,replacement!),"replacement request-bound status");
        service.RefreshPublication();ObserveLink();
        Check(service.ShareAntigravityHistory(owner,approved,service.CaptureAntigravityPreviewRecipient(owner)!,"Another project",replacement),"explicit new project");
        wall=(wall/1000+1)*1000;
        var secondProject=Rpc(Request("project-list"));
        Check(secondProject.Status==200&&secondProject.Body.GetProperty("project").GetProperty("id").GetString()!=firstId&&
            secondProject.Body.GetProperty("project").GetProperty("title").GetString()=="Another project","new opaque project id");
        service.EndAntigravityReadRequest(replacement!);
        Check(Rpc(Request("project-list")).Status==403&&secondProject.Delivery?.Invoke()==false,"closing form revokes shared project");
        service.StopAntigravityShare(owner);
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==202,"queued request");
        requestClock+=120000;
        Check(service.TakeAntigravityReadRequest() is null&&Rpc(Request("project-list")).Status==403,"pending queue expires");
        Check(Rpc(Request("catalog")).Status==202,"new request after expiry");
        var takenTicket=service.TakeAntigravityReadRequest()!;
        requestClock+=120000;GrantStatus();
        Check(!service.AntigravityReadRequestCurrent(takenTicket)&&
            !service.ShareAntigravityHistory(owner,approved,service.CaptureAntigravityPreviewRecipient(owner)!,"Timed out",takenTicket),
            "open unapproved window expires and cannot grant late");
        service.StopAntigravityShare(owner);
        Check(Rpc(Request("catalog")).Status==202,"new request after open window expires");
        var disabledTicket=service.TakeAntigravityReadRequest()!;
        service.ActivitySourceEnabled=false;service.ActivitySourceEnabled=true;
        Check(!service.AntigravityReadRequestCurrent(disabledTicket)&&service.TakeAntigravityReadRequest() is null,"disable/re-enable revokes pending ticket");
        service.Publish(snapshot);ObserveLink();
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==202,"request after disable");
        var wifiTicket=service.TakeAntigravityReadRequest()!;
        Check(service.ShareAntigravityRequestedStatus(owner,AntigravitySessionState.Connected,true,wifiTicket),"Wi-Fi gap status consent");
        service.RefreshPublication();ObserveLink();
        var wifiRecipient=service.CaptureAntigravityPreviewRecipient(owner)!;
        Check(service.ShareAntigravityHistory(owner,approved,wifiRecipient,"Wi-Fi gap project",wifiTicket),"grant before unobserved Wi-Fi gap");
        wall=(wall/1000+1)*1000;
        var wifiProject=Rpc(Request("project-list"));
        Check(wifiProject.Status==200&&wifiProject.Delivery?.Invoke()==true,"gap fixture active");
        linkClock+=8000;
        // No intermediate reader/observer of loss. The next heartbeat itself
        // must change the independent LAN epoch and revoke all old approvals.
        ObserveLink();
        Check(!service.AntigravityReadRequestCurrent(wifiTicket)&&service.TakeAntigravityReadRequest() is null&&
            wifiProject.Delivery?.Invoke()==false&&Rpc(Request("project-list")).Status==403&&
            !service.ShareAntigravityHistory(owner,approved,wifiRecipient,"Old Wi-Fi project",wifiTicket)&&
            !service.ShareAntigravityPreview(owner,preview,wifiRecipient),"unobserved reconnect cannot revive window, grant or modal token");
        service.StopAntigravityShare(owner);
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==202,"request after Wi-Fi recovery");
        var lanTicket=service.TakeAntigravityReadRequest()!;
        service.SetBinding(null);service.SetBinding(new LanPairing(IPAddress.Parse("192.0.2.10"),8765,"fixture"));
        // StopAntigravityShare above invalidated the connected status frame.
        // A real manager publishes the next generation asynchronously; an
        // isolated presentation-only service has no publisher loop. First
        // demonstrate fail-closed rejection, not an implicit refresh in GET.
        Check(ReadLink() is null&&service.CurrentFrame is null,"revoked status publication refused after LAN replacement");
        Check(!service.AntigravityReadRequestCurrent(lanTicket)&&service.TakeAntigravityReadRequest() is null,"LAN generation replacement");
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==403&&service.TakeAntigravityReadRequest() is null,
            "rejected status frame cannot establish a new authorization request");
        service.RefreshPublication();
        using(var refreshed=JsonDocument.Parse(service.CurrentFrame!))
            Check(!refreshed.RootElement.GetProperty("data").TryGetProperty("antigravitySession",out _),
                "fresh publication omits revoked connection status");
        ObserveLink();
        Check(Rpc(Request("project-list")).Status==403,"fresh authenticated link is not project consent");
        Check(Rpc(Request("catalog")).Status==202,"request after LAN replacement");
        var pairTicket=service.TakeAntigravityReadRequest()!;
        store.Pair(pair.DeviceId,@"USB\REQUEST-REPLACEMENT");
        ObserveLink();
        Check(!service.AntigravityReadRequestCurrent(pairTicket)&&service.TakeAntigravityReadRequest() is null,"pair object replacement");
        requestClock+=10000;
        Check(Rpc(Request("catalog")).Status==202,"request after pairing");
        var registryTicket=service.TakeAntigravityReadRequest()!;
        service.RevokeAntigravityShare();
        Check(!service.AntigravityReadRequestCurrent(registryTicket)&&service.TakeAntigravityReadRequest() is null,"registration revocation epoch");
        // Continue unchanged legacy list/history lease regression.
        GrantStatus();
        Check(Rpc(Request("list")).Status == 403, "default-off list");
        var oldListRequest = Request("list");
        Check(Begin(advanceWall:false), "explicit reviewed preview rejected");
        Check(Rpc(Request("list")).Status == 403, "same-second request disclosed new grant");
        wall = (wall / 1000 + 1) * 1000;
        Check(Rpc(oldListRequest).Status == 403, "pre-approval list request disclosed newer choice");
        var list = Rpc(Request("list"));
        Check(list.Status == 200 && list.Delivery?.Invoke() == true, "authenticated list");
        Check(list.Body.EnumerateObject().Count() == 3 && list.Body.GetProperty("v").GetInt32() == 2, "list schema");
        string grant = list.Body.GetProperty("share").GetString()!;
        var entries = list.Body.GetProperty("sessions");
        Check(entries.GetArrayLength() == 2 && entries[0].EnumerateObject().Count() == 8
            && entries[0].GetProperty("title").GetString() == preview.Title
            && entries[0].GetProperty("turnCount").GetInt32() == 2
            && entries[0].GetProperty("messageCount").GetInt32() == 4
            && entries[0].GetProperty("filtered").GetBoolean() && entries[0].GetProperty("truncated").GetBoolean(),
            "only approved list and truthful history metadata");
        string alias = entries[0].GetProperty("id").GetString()!, revision = entries[0].GetProperty("snapshot").GetString()!;
        string alias2 = entries[1].GetProperty("id").GetString()!, revision2 = entries[1].GetProperty("snapshot").GetString()!;
        Dictionary<string, object?> History(string share, string id, string revision, int turn = 0, int page = 0)
        {
            var request = Request("history");
            request["share"] = share; request["id"] = id; request["snapshot"] = revision;
            request["turn"] = turn; request["page"] = page;
            return request;
        }
        Dictionary<string, object?> Lease(string share, string? id = null, string? revision = null)
        {
            var request = Request("lease"); request["share"] = share;
            if (id is not null) request["id"] = id;
            if (revision is not null) request["snapshot"] = revision;
            return request;
        }
        var history = Rpc(History(grant, alias, revision));
        Check(history.Status == 200 && history.Delivery?.Invoke() == true, "selected history");
        Check(history.Body.EnumerateObject().Count() == 9 && history.Body.GetProperty("share").GetString() == grant
            && history.Body.GetProperty("id").GetString() == alias && history.Body.GetProperty("snapshot").GetString() == revision
            && history.Body.GetProperty("turn").GetInt32() == 0 && history.Body.GetProperty("turnCount").GetInt32() == 2
            && history.Body.GetProperty("entries")[1].GetProperty("text").GetString() == "Reviewed synthetic answer", "exact selected turn");
        var nextTurn = Rpc(History(grant,alias,revision,1));
        Check(nextTurn.Status == 200 && nextTurn.Body.GetProperty("turn").GetInt32() == 1
            && nextTurn.Body.GetProperty("pageCount").GetInt32() > 1
            && nextTurn.Body.GetProperty("entries")[0].GetProperty("message").GetInt32() == 2, "actual logical next turn");
        var nextPage = Rpc(History(grant,alias,revision,1,1));
        Check(nextPage.Status==200&&nextPage.Body.GetProperty("page").GetInt32()==1
            &&nextPage.Body.GetProperty("pageCount").GetInt32()==nextTurn.Body.GetProperty("pageCount").GetInt32(), "intra-turn pagination");
        var switched=Rpc(History(grant,alias2,revision2));
        Check(switched.Status==200&&switched.Body.GetProperty("entries")[0].GetProperty("text").GetString()=="Second session text",
            "switch explicitly approved immutable session");
        var listLease=Rpc(Lease(grant));var detailLease=Rpc(Lease(grant,alias,revision));
        Check(listLease.Status==200&&listLease.Body.EnumerateObject().Count()==2&&listLease.Body.GetProperty("share").GetString()==grant
            &&detailLease.Status==200&&detailLease.Body.EnumerateObject().Count()==4&&detailLease.Body.GetProperty("snapshot").GetString()==revision,
            "authorization-only lease no private content");
        Check(Rpc(Lease(grant,alias,revision2)).Status==403 && Rpc(Lease(grant,alias)).Status==400,"wrong lease selection");
        Check(Rpc(History(grant, new string('0', 32),revision)).Status == 403 && Rpc(History(new string('0', 32), alias,revision)).Status == 403
            &&Rpc(History(grant,alias,revision2)).Status==403&&Rpc(History(grant,alias,revision,2)).Status==403,"wrong grant/alias/snapshot/turn");
        Check(Rpc(History(grant,alias,revision,0,999)).Status==403,"wrong page");
        Check(Rpc(Request("list"), "USB").Status == 403 && Rpc(Request("list"), "BLE").Status == 403, "queued transports fail closed");
        Check(Rpc(Request("list"), guard: false).Status == 403, "missing final delivery guard fail closed");
        Check(Rpc(Request("send")).Status == 400, "no mutating operation");
        var extra = History(grant,alias,revision); extra["message"] = "Never accepted";
        Check(Rpc(extra).Status == 400, "no extra or write fields");
        var old = Request("list"); old["issuedAt"] = wall - 7000;
        Check(Rpc(old).Status == 409, "stale read request");
        var future = Request("list"); future["v"] = 1;
        Check(Rpc(future).Status == 400, "v1 pilot must not masquerade as v2 history");

        var sealedRequest = Seal(Request("list"));
        var wrongPair = service.RpcAsync("ffffffffffff", sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("unauthenticated delivery")).GetAwaiter().GetResult();
        Check(wrongPair.Status == 401 && wrongPair.Packet is null, "wrong device");
        var forged = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, new string('0',64), sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("unauthenticated delivery")).GetAwaiter().GetResult();
        Check(forged.Status == 401 && forged.Packet is null, "forged proof");
        var accepted = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => { }).GetAwaiter().GetResult();
        Check(accepted.Status == 200 && accepted.Packet is not null, "fresh authenticated packet");
        var replay = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("replayed delivery")).GetAwaiter().GetResult();
        using (var replayBody = JsonDocument.Parse(Tab5Protocol.Decrypt(key, sealedRequest.Nonce, replay.Packet!)))
            Check(replayBody.RootElement.GetProperty("status").GetInt32() == 409, "nonce replay");

        string publicFrame = System.Text.Encoding.UTF8.GetString(service.CurrentFrame!);
        Check(!publicFrame.Contains(preview.Title) && !publicFrame.Contains("Reviewed synthetic answer")
            && !publicFrame.Contains(grant) && !publicFrame.Contains(alias), "history leaked into status");
        service.StopAntigravityPreview(owner);
        Check(history.Delivery?.Invoke() == false && list.Delivery?.Invoke() == false && detailLease.Delivery?.Invoke()==false
            && Rpc(Lease(grant)).Status==403 && Rpc(Request("list")).Status == 403,
            "revocation after encryption/before actual writer");
        Check(!service.ObserveAntigravityPreview(owner, true), "heartbeat revived revoked grant");
        Check(Begin(), "explicit new grant");
        var fresh = Rpc(Request("list"));
        Check(fresh.Body.GetProperty("share").GetString() != grant && Rpc(History(grant, alias,revision)).Status == 403, "old grant survived selection");
        Check(!service.ObserveAntigravityPreview(owner, false) && fresh.Delivery?.Invoke() == false, "connection loss");
        Check(Begin(), "explicit grant after disconnect");
        clock += AntigravityTab5ReviewedShare.FreshMilliseconds;
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner, true), "lease expiry");
        service.Publish(snapshot); GrantStatus();
        Check(Begin(), "explicit grant after expiry");
        registration = null;
        Check(Rpc(Request("list")).Status == 403, "registration removed");
        registration = "new-registration";
        Check(Rpc(Request("list")).Status == 403, "registration recreated cannot revive grant");
        GrantStatus();
        Check(Begin(), "new registration explicit grant");
        service.ActivitySourceEnabled = false;
        Check(Rpc(Request("list")).Status == 403, "activity disabled");
        service.ActivitySourceEnabled = true;
        Check(Rpc(Request("list")).Status == 403, "activity re-enable did not restore grant");
        GrantStatus();
        var statusToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        service.StopAntigravityShare(owner); GrantStatus();
        Check(!service.ShareAntigravityPreview(owner,preview,statusToken), "revoked status modal approval reused");
        Check(Begin(), "new grant before pairing replacement");
        var pairLease = Rpc(Request("list"));
        var modalToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        store.Pair(pair.DeviceId, @"USB\REVIEWED-REPLACEMENT");
        Check(pairLease.Delivery?.Invoke() == false && Rpc(Request("list")).Status == 403, "pair replacement revoked in-flight data");
        service.Publish(snapshot); GrantStatus();
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner, true)
            && !service.ShareAntigravityPreview(owner,preview,modalToken), "re-pair cannot inherit consent/modal approval");
        var lanToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        service.SetBinding(null);
        service.SetBinding(new LanPairing(IPAddress.Parse("192.0.2.10"),8765,"fixture"));
        Check(service.CaptureAntigravityPreviewRecipient(owner) is null, "old Wi-Fi status inherited after LAN rebind");
        ObserveLink();
        Check(!service.ShareAntigravityPreview(owner,preview,lanToken), "LAN epoch modal approval reused");
        Check(Begin(), "new grant before listener loss");
        service.SetBinding(null);
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner,true), "listener loss");
        Console.WriteLine("ANTIGRAVITY_REVIEWED_RPC_SELF_TEST_OK authenticated USB/BLE/Wi-Fi catalog/project-list/select/list/history/lease and isolated App reply; pending dedup/replacement/stale/replay/wrong device/alias/transport/revoke; no public status");
    }
}
