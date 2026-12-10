using Windows.Security.Authorization.AppCapabilityAccess;
using State = AIBotBridge.Tab5VoicePermission.State;

namespace AIBotBridge;

internal static class Tab5VoicePermissionSelfTest
{
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException("Voice permission: "+message);}
    private static void Complete(Task task){
        long until=Environment.TickCount64+4000;
        while(!task.IsCompleted&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}
        Check(task.IsCompleted,"test action completed");task.GetAwaiter().GetResult();
    }
    internal static void Run(string directory){
        Directory.CreateDirectory(directory);
        var normal=new Tab5VoiceSettings();
        foreach(var (os,expected) in new[]{(AppCapabilityAccessStatus.UserPromptRequired,State.PromptRequired),
            (AppCapabilityAccessStatus.DeniedByUser,State.Denied),(AppCapabilityAccessStatus.DeniedBySystem,State.SystemBlocked),
            (AppCapabilityAccessStatus.Allowed,State.Allowed),(AppCapabilityAccessStatus.NotDeclaredByApp,State.Unknown)})
            Check(Tab5VoicePermission.Map(os)==expected,"maps "+os);
        bool Offer(State s,Tab5VoiceSettings? v=null,bool relevant=true,bool deferred=false)=>Tab5VoicePermission.ShouldOffer(relevant,v??normal,s,deferred);
        Check(Offer(State.PromptRequired)&&Offer(State.Denied)&&Offer(State.SystemBlocked),"startup shows known permission issues");
        Check(!Offer(State.Allowed)&&!Offer(State.Unknown)&&!Offer(State.PromptRequired,relevant:false)&&!Offer(State.PromptRequired,deferred:true),"no popup for authorized, unknown, unrelated or deferred");
        var empty=new DeviceRegistry(1,true,false,false,[]);
        var tab=DeviceRegistryStore.Create(HardwareKind.Tab5,"TAB5","001122334455");
        var esp=DeviceRegistryStore.Create(HardwareKind.Esp8266,"小屏",null);
        Check(Tab5VoicePermission.RelevantAtStartup(empty)&&Tab5VoicePermission.RelevantAtStartup(empty with{Devices=[tab]})&&
            !Tab5VoicePermission.RelevantAtStartup(empty with{Devices=[esp]}),"first startup does not wait for pairing; established ESP-only startup is left alone");
        Check(!Offer(State.PromptRequired,normal with {Provider="windows",DjiId=Tab5VoiceAudio.Tab5Selection})&&
            Offer(State.PromptRequired,normal with {Provider="windows",DjiId=Tab5VoiceAudio.SystemSelection}),"TAB5-only local recognition does not need a desktop microphone");
        Check(!Tab5VoicePermission.UsesDesktopPermission(normal with {Provider="windows"},forceTab5:true),"device-forced TAB5 local audio requires no desktop permission");

        int requested=0,settings=0,deferred=0;
        var decision=new TaskCompletionSource<State>();
        Task<State> Request(){requested++;return decision.Task;}
        State? result=null;
        Check(!Tab5VoicePermission.TryRequestNative(State.Denied,Request)&&
            !Tab5VoicePermission.TryRequestNative(State.SystemBlocked,Request)&&requested==0,"Windows settings is used for denied or blocked access");
        Check(Tab5VoicePermission.TryRequestNative(State.PromptRequired,Request,s=>result=s)&&requested==1,"requests native access immediately");
        Check(Tab5VoicePermission.TryRequestNative(State.PromptRequired,Request)&&requested==1,"pending system dialog suppresses duplicate requests");
        decision.SetResult(State.Denied);Application.DoEvents();
        Check(result==State.Denied,"native denial is delivered without showing a custom form");
        decision=new();
        Check(Tab5VoicePermission.TryRequestNative(State.PromptRequired,Request)&&requested==2,"manual or recording route requests native access without a callback");
        decision.SetResult(State.Allowed);Application.DoEvents();
        Check(!Tab5VoicePermission.TryRequestNative(State.Allowed,Request),"authorized access returns without another request");
        Tab5VoicePermissionForm Create(State s,bool doubao=true,Action? later=null)=>new(s,doubao,()=>State.Allowed,
            ()=>settings++,later,preview:true);
        static Button Primary(Form f)=>(Button)f.Controls.Find("microphone-primary",true).Single();
        static Button Secondary(Form f)=>(Button)f.Controls.Find("microphone-later",true).Single();
        static Label Status(Form f)=>(Label)f.Controls.Find("microphone-status",true).Single();
        using(var form=Create(State.Allowed)){
            Capture(form,directory,"allowed");
            Check(Primary(form).Text=="完成"&&!Secondary(form).Visible&&Status(form).Text.Contains("已允许"),"positive OS decision changes current dialog");
            Primary(form).PerformClick();Check(form.IsDisposed&&deferred==0,"completion does not store a deferral");
        }
        using(var form=Create(State.Denied,later:()=>deferred++)){
            Capture(form,directory,"denied");
            Capture(form,directory,"compact",compact:true);
            Check(Primary(form).Text=="打开麦克风设置"&&Status(form).Text.Contains("未允许"),"refusal offers Windows Settings");
            Primary(form).PerformClick();Secondary(form).PerformClick();
            Check(settings==1&&deferred==1,"settings opens on click and Later only records deferral");
        }
        using(var form=Create(State.Unknown,false)){
            Capture(form,directory,"manual-unknown");
            Check(form.Controls.Find("doubao-permission-help",true).Length==0,"Windows local recognition has no third-party instruction");
            Primary(form).PerformClick();Check(settings==2&&requested==2,"manual fallback opens settings without requesting unknown access");
        }
        string originalLanguage=UiText.Language;
        try {
            UiText.Apply("en");
            foreach(var state in new[]{State.Allowed,State.Denied,State.SystemBlocked,State.PromptRequired,State.Unknown}){
                using var form=Create(state);
                Capture(form,directory,"en-"+state);
            }
        }finally{UiText.Apply(originalLanguage);}
        Tab5VoiceSelfTest.CheckPermissionGateOnUi(task=>{Complete(task);return task.Result;});
        Console.WriteLine("TAB5_VOICE_PERMISSION_OK startup routing, direct consent, denied, defer, reentry, native layout; actual API check="+Tab5VoicePermission.Check());
    }

    private static void Capture(Form form,string directory,string name,bool compact=false){
        form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);
        if(!form.Visible)form.Show();Application.DoEvents();
        if(compact)form.Size=form.MinimumSize;
        Application.DoEvents();form.PerformLayout();
        using var shot=new Bitmap(form.Width,form.Height);
        form.DrawToBitmap(shot,new Rectangle(Point.Empty,form.Size));
        shot.Save(Path.Combine(directory,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        var body=(FlowLayoutPanel)form.Controls.Find("microphone-content",true).Single();
        if(!compact)Check(!body.VerticalScroll.Visible,"Normal permission content needs vertical scroll");
        foreach(string id in new[]{"page-title","microphone-status","microphone-primary","microphone-later","doubao-permission-help"}){
            var item=form.Controls.Find(id,true).SingleOrDefault();if(item is not {Visible:true})continue;
            if(compact&&ReferenceEquals(item.Parent,body)){body.ScrollControlIntoView(item);Application.DoEvents();}
            Check(item.Left>=0&&item.Right<=item.Parent!.ClientSize.Width&&item.Top>=0&&item.Bottom<=item.Parent.ClientSize.Height,
                $"{name} clips {id}: {item.Bounds} in {item.Parent?.ClientSize}");
            if(item is Button){
                int bottom=form.PointToClient(item.PointToScreen(new Point(0,item.Height))).Y;
                int gutter=form.ClientSize.Height-bottom;
                Check(gutter>=20*form.DeviceDpi/96&&item.Height>=35*form.DeviceDpi/96,
                    $"{name}: {id} height {item.Height}, bottom padding {gutter}, DPI {form.DeviceDpi}");
            }
        }
    }
}
