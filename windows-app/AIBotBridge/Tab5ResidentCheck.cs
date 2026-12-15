using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Fixed, device-local operations only. Never deserialize caller data as an automation action.
internal static class Tab5ResidentCheck
{
    // Stable, local-only reason codes. Never include peer or device data.
    internal enum Denial {
        local_session, local_process, local_identity, local_machine, local_lock, local_desktop, target_changed,
        device_mismatch, host_unverified, usb_inactive, stale_ack, stale_claim, page_missing
    }
    internal static InvalidOperationException Denied(Denial reason) => new(reason.ToString());
    internal static void CheckAck(bool confirmed,bool active,long age,bool lease,int page)
    {
        if(!confirmed)throw Denied(Denial.host_unverified);
        if(!active)throw Denied(Denial.usb_inactive);
        if(age is <0 or >=6000)throw Denied(Denial.stale_ack);
        if(!lease)throw Denied(Denial.stale_claim);
        if(page<0)throw Denied(Denial.page_missing);
    }
    internal sealed record State(Tab5ScreenPreview.Context Context,string Owner,long Generation,
        long GalleryGeneration,int Page,bool Authenticated,bool Busy,bool RpcActive=false);
    internal sealed record Receipt(string Operation,string Request,int Page,int Width,int Height,string? Rgb565Sha256,bool? Open=null,int? Provider=null);
    internal sealed record Action(string Name,string Target,int From,int To,bool Before,bool After,int Provider=-1);
    internal static Action? Resolve(string name)=>name switch {
        "nav.quota"=>new(name,name,0,1,false,false,1),
        "quota.open"=>new(name,name,1,1,false,true),
        "quota.close"=>new(name,name,1,1,true,false),
        _ when name.StartsWith("quota.select.",StringComparison.Ordinal)&&int.TryParse(name[13..],out int id)&&
            id is >=0 and <12&&name=="quota.select."+id=>new(name,"quota.select",1,1,true,false,id),
        _=>null
    };
    internal static bool Supports(string op)=>op is "probe" or "screen" or "inspect"||Resolve(op)!=null;
    internal static async Task<Receipt> RunAsync(string operation,string device,Func<State?> current,
        Tab5UIAutomation ui,Tab5ScreenPreview screen,CancellationToken token)
    {
        if(!Supports(operation))throw new InvalidOperationException("unsupported");
        State Require(State? expected,bool checkingFrame=false)
        {
            token.ThrowIfCancellationRequested();
            var s=current();
            if(s is null||!s.Authenticated||string.IsNullOrEmpty(s.Owner)||string.IsNullOrEmpty(s.Context.Host))
                throw Denied(Denial.host_unverified);
            if(s.Context.Device!=device)throw Denied(Denial.device_mismatch);
            if(!s.Context.Transports.Contains("USB"))throw Denied(Denial.usb_inactive);
            if(s.Page<0)throw Denied(Denial.page_missing);
            if(s.Busy||!s.Context.Available||(!checkingFrame&&s.RpcActive))throw new InvalidOperationException("busy");
            if(expected!=null&&(s.Generation!=expected.Generation||s.Owner!=expected.Owner||
               s.Context.Host!=expected.Context.Host||s.GalleryGeneration!=expected.GalleryGeneration||
               s.Page!=expected.Page))throw new InvalidOperationException("target_changed");
            return s;
        }
        var initial=Require(null);
        if(operation=="inspect"||Resolve(operation)!=null){
            var action=Resolve(operation);
            if(action!=null&&initial.Page!=action.From)throw new InvalidOperationException("wrong_page");
            async Task<Tab5UIAutomation.Result> Round(Action? step,string? ticket){
                Require(initial);
                string request=ui.BeginCheck(initial.Owner,step,ticket);
                try{
                    using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(5));
                    while(true){
                        await Task.Delay(40,deadline.Token).ConfigureAwait(false);
                        var live=Require(null);
                        if(live.Page!=initial.Page&&live.Page!=step?.To)throw new InvalidOperationException("wrong_page");
                        Require(initial with {Page=live.Page});
                        if(ui.Snapshot() is not {} ack||ack.Request!=request||ack.Status==1)continue;
                        if(ack.Status!=2||ack.Page!=live.Page)throw new InvalidOperationException("unsupported_or_rejected");
                        return ack;
                    }
                }finally{ui.CancelRequest(request);}
            }
            var state=await Round(null,null).ConfigureAwait(false);
            if(action!=null){
                if(state.Page!=action.From||state.Open!=action.Before)throw new InvalidOperationException("wrong_control_state");
                int expected=action.Provider<0?state.Provider:action.Provider;
                state=await Round(action,state.Request).ConfigureAwait(false);
                if(state.Page!=action.To||state.Open!=action.After||state.Provider!=expected)
                    throw new InvalidOperationException("result_mismatch");
            }
            return new(operation,state.Request,state.Page,state.Width,state.Height,null,state.Open,state.Provider);
        }
        var id=ui.Begin(JsonSerializer.SerializeToElement(new{op="probe"}),owner:initial.Owner);
        Tab5UIAutomation.Result result;
        try {
            using var probe=CancellationTokenSource.CreateLinkedTokenSource(token);
            probe.CancelAfter(TimeSpan.FromSeconds(6));
            while(true) {
                await Task.Delay(60,probe.Token).ConfigureAwait(false);
                Require(initial);
                if(ui.Snapshot() is not {} ack||ack.Request!=id||ack.Status==1)continue;
                if(ack.Status!=2)throw new InvalidOperationException("probe_rejected");
                result=ack;break;
            }
        } finally {ui.CancelRequest(id);}
        if(operation=="probe")return new(operation,id,initial.Page,result.Width,result.Height,null);

        // New stream only. A visible preview, including an in-flight old frame,
        // is never replaced, renewed, returned or stopped by this check.
        var context=Require(initial).Context with {Transports=["USB"]};
        var lease=screen.JoinScreenshot(context);
        if(!lease.Owned)throw new InvalidOperationException("preview_in_use");
        try {
            using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
            wait.CancelAfter(TimeSpan.FromSeconds(32));
            screen.Renew(lease.Token,context);
            while(true) {
                await Task.Delay(100,wait.Token).ConfigureAwait(false);
                // The authenticated preview chunks themselves briefly occupy
                // the RPC worker. Never dispatch or accept a result while it is busy.
                var live=Require(initial,checkingFrame:true);
                if(live.RpcActive)continue;
                var sample=screen.UiSnapshot(lease.Token);
                if(sample.Notice.Code=="live"&&!sample.Stale&&sample.Frame is {} frame) {
                    string sha=Convert.ToHexString(SHA256.HashData(frame.Pixels)).ToLowerInvariant();
                    Require(initial);
                    return new(operation,id,initial.Page,frame.Width,frame.Height,sha);
                }
                if(sample.Notice.Code is not ("connecting" or "progress"))
                    throw new InvalidOperationException("screen_unavailable");
                screen.Renew(lease.Token,live.Context with {Transports=["USB"]});
            }
        } finally {screen.Stop(lease.Token);}
    }
}
