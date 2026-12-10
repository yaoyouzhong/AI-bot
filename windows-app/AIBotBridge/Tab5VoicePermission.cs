using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace AIBotBridge;

// Request access on the UI thread. Checking or requesting access does not open an audio endpoint.
internal static class Tab5VoicePermission
{
    internal enum State { Unknown, PromptRequired, Denied, SystemBlocked, Allowed }
    internal const string RecordingHint="请在电脑授权麦克风后重试";
    private const string DeferredKey="voice_permission_startup_deferred_for";
    private static Tab5VoicePermissionForm? _shown;
    private static bool _requesting;

    internal static State Map(AppCapabilityAccessStatus access)=>access switch {
        AppCapabilityAccessStatus.Allowed=>State.Allowed,
        AppCapabilityAccessStatus.UserPromptRequired=>State.PromptRequired,
        AppCapabilityAccessStatus.DeniedByUser=>State.Denied,
        AppCapabilityAccessStatus.DeniedBySystem=>State.SystemBlocked,
        _=>State.Unknown
    };
    private static bool AccessError(Exception ex)=>ex is COMException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or OperationCanceledException;
    internal static State Check() {
        try{return Map(AppCapability.Create("microphone").CheckAccess());}
        catch(Exception ex) when(AccessError(ex)){return State.Unknown;}
    }
    internal static async Task<State> RequestAsync(){
        try{return Map(await AppCapability.Create("microphone").RequestAccessAsync());}
        catch(Exception ex) when(AccessError(ex)){return Check();}
    }
    internal static bool RelevantAtStartup(DeviceRegistry registry)=>registry.Devices.Length==0||
        registry.Devices.Any(d=>d.Kind==HardwareKind.Tab5&&d.Enabled);
    internal static bool NeedsAttention(State state)=>state is State.PromptRequired or State.Denied or State.SystemBlocked;
    internal static bool UsesDesktopPermission(Tab5VoiceSettings settings,bool forceTab5=false)=>settings.Provider=="doubao"||
        settings.Provider=="windows"&&!forceTab5&&settings.DjiId!=Tab5VoiceAudio.Tab5Selection;
    internal static bool ShouldOffer(bool relevant,Tab5VoiceSettings settings,State state,bool deferred)=>
        relevant&&!deferred&&UsesDesktopPermission(settings)&&NeedsAttention(state);

    private static string Identity()=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Application.ExecutablePath.ToUpperInvariant())));
    internal static void OfferAtStartup(bool relevant,Form? owner,CancellationToken token) {
        if(!relevant||token.IsCancellationRequested||AppPaths.IsPublicSelfTest||Environment.GetEnvironmentVariable("AIBOT_TAB5_MIC_DIAGNOSTIC")=="1")return;
        var config=BridgeSettings.Load();string identity=Identity();var voice=Tab5VoiceSettings.Load();
        bool deferred=config.Get(DeferredKey)==identity;
        if(deferred)return;
        var state=Check();
        if(!ShouldOffer(relevant,voice,state,deferred))return;
        void Defer(){
            if(!token.IsCancellationRequested)
                BridgeSettings.Load().SaveEditable(new Dictionary<string,string>{{DeferredKey,identity}},out _);
        }
        if(!TryRequestNative(state,RequestAsync,result=>{if(result!=State.Allowed)Defer();}))
            Show(owner,voice.Provider=="doubao",state,Defer);
    }
    internal static bool GuideRecording(Tab5VoiceSettings settings,bool forceTab5){
        if(AppPaths.IsPublicSelfTest||!UsesDesktopPermission(settings,forceTab5))return false;
        var state=Check();if(!NeedsAttention(state))return false;
        if(!TryRequestNative(state,RequestAsync))Show(null,settings.Provider=="doubao",state,null);
        return true;
    }
    internal static void ShowManually(Form owner,bool doubao){
        var state=Check();
        if(!TryRequestNative(state,RequestAsync))Show(owner,doubao,state,null);
    }
    internal static bool TryRequestNative(State state,Func<Task<State>> request,Action<State>? completed=null){
        if(_requesting)return true;
        if(state!=State.PromptRequired)return false;
        _requesting=true;
        _=RequestAndFinishAsync();
        return true;

        async Task RequestAndFinishAsync(){
            try{
                var result=await request();
                completed?.Invoke(result);
            }
            finally{_requesting=false;}
        }
    }
    private static void Show(Form? owner,bool doubao,State state,Action? defer){
        if(_shown is {IsDisposed:false} existing){SettingsWindow.Present(existing);return;}
        var form=new Tab5VoicePermissionForm(state,doubao,Check,OpenSettings,defer);
        _shown=form;
        if(SettingsWindow.DialogOwner(owner) is {} parent)form.Owner=parent;
        form.FormClosed+=(_,_)=>{if(ReferenceEquals(_shown,form))_shown=null;};
        SettingsWindow.Present(form);
    }
    internal static void Close() { _shown?.Dispose();_shown=null; }
    private static void OpenSettings()=>Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone"){UseShellExecute=true})?.Dispose();
}

internal sealed class Tab5VoicePermissionForm : Form
{
    private readonly Func<Tab5VoicePermission.State> _check;
    private readonly Action _settings;
    private readonly Action? _defer;
    private Tab5VoicePermission.State _state;
    private bool _openedSettings;
    private readonly bool _preview;
    private readonly Label _status=new(){Name="microphone-status",AutoSize=true,Margin=new(0,0,0,10)};
    private readonly Label _instruction=new(){AutoSize=true,Margin=new(0,0,0,8),ForeColor=SettingsWindow.Muted};
    private readonly Button _primary=new(){Name="microphone-primary"},_later=new(){Name="microphone-later"};
    private readonly FlowLayoutPanel _footer,_body;
    internal Tab5VoicePermissionForm(Tab5VoicePermission.State state,bool doubao,Func<Tab5VoicePermission.State> check,
        Action settings,Action? defer=null,bool preview=false) {
        _state=state;_check=check;_settings=settings;_defer=defer;_preview=preview;
        UiText.SetText(this,"microphone.window");Font=SettingsWindow.BodyFont();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(488,180);MinimumSize=new Size(420,170);MinimizeBox=MaximizeBox=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty,Padding=new(16,14,16,0)};
        layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.Absolute,1));layout.RowStyles.Add(new(SizeType.AutoSize));
        Controls.Add(layout);
        var body=_body=new FlowLayoutPanel{Name="microphone-content",Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Margin=new(0,0,0,8)};
        layout.Controls.Add(body,0,0);SettingsWindow.FitFlow(body);
        var title=UiText.Localize(SettingsWindow.Title(""),"microphone.title");title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);title.Margin=new(0,0,0,10);
        _status.Font=SettingsWindow.SectionFont();
        body.Controls.Add(title);
        body.Controls.Add(_status);
        body.Controls.Add(_instruction);
        if(doubao)body.Controls.Add(UiText.Localize(new Label{Name="doubao-permission-help",AutoSize=true,ForeColor=SettingsWindow.Muted,
            Text="",Margin=Padding.Empty},"microphone.doubao"));
        layout.Controls.Add(new Panel{Dock=DockStyle.Fill,BackColor=SettingsWindow.Border,Margin=Padding.Empty},0,1);
        _footer=new FlowLayoutPanel{Name="microphone-actions",AutoSize=true,WrapContents=true,Dock=DockStyle.Fill,
            FlowDirection=FlowDirection.RightToLeft,Padding=new(0,8,0,20),BackColor=Color.White,Margin=Padding.Empty};
        _primary.Margin=Padding.Empty;_footer.Controls.AddRange([_primary,_later]);layout.Controls.Add(_footer,0,2);
        SettingsWindow.StyleButton(_primary,true);SettingsWindow.StyleButton(_later);SettingsWindow.FitScreen(this);Shown+=(_,_)=>FitContentHeight();
        _primary.Click+=(_,_)=>Primary();_later.Click+=(_,_)=>Close();
        AcceptButton=_primary;CancelButton=_later;
        Activated+=(_,_)=>{if(_openedSettings){_state=_check();_openedSettings=_state!=Tab5VoicePermission.State.Allowed;Render();}};
        FormClosing+=(_,e)=>{if(_state!=Tab5VoicePermission.State.Allowed&&e.CloseReason==CloseReason.UserClosing)_defer?.Invoke();};
        UiText.Bind(this,_=>Render(),"permission-state");
    }
    protected override bool ShowWithoutActivation=>_preview;
    protected override void OnLoad(EventArgs e){
        base.OnLoad(e);float scale=DeviceDpi/96f;
        ClientSize=new Size((int)(488*scale),(int)(180*scale));
        MinimumSize=new Size((int)(420*scale),(int)(170*scale));
        SizeActions(DeviceDpi);
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e){
        base.OnDpiChanged(e);
        SizeActions(e.DeviceDpiNew);
        if(Visible)BeginInvoke((Action)FitContentHeight);
    }
    private void SizeActions(int dpi){
        int Scale(int dip)=>dip*dpi/96;
        _footer.Padding=new Padding(0,Scale(8),0,Scale(20));
        _primary.MinimumSize=_later.MinimumSize=new Size(Scale(64),Scale(36));
        _later.Margin=new Padding(0,0,Scale(8),0);
    }
    private void FitContentHeight(){
        if(IsDisposed||!Visible)return;
        PerformLayout();_body.PerformLayout();
        int content=_body.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom-_body.AutoScrollPosition.Y).DefaultIfEmpty(0).Max()+_body.Padding.Bottom;
        int desired=Height-_body.ClientSize.Height+content;
        int available=Math.Max(1,Screen.FromControl(this).WorkingArea.Height-32);
        int height=Math.Min(available,Math.Max(MinimumSize.Height,desired));
        if(height!=Height){Height=height;if(StartPosition!=FormStartPosition.Manual){var area=Screen.FromControl(this).WorkingArea;Top=Math.Clamp(Top,area.Top,Math.Max(area.Top,area.Bottom-Height));}}
    }
    private void Primary(){
        if(_state==Tab5VoicePermission.State.Allowed){Close();return;}
        try{_openedSettings=true;_settings();}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){
            _openedSettings=false;UiText.SetText(_status,"microphone.settings");
        }
    }
    private void Render(){
        bool allowed=_state==Tab5VoicePermission.State.Allowed;
        _later.Visible=!allowed;_later.Text=_defer is null?UiText.Get("microphone.close"):UiText.Get("microphone.later");
        _primary.Text=allowed?UiText.Get("microphone.done"):UiText.Get("microphone.open");
        _status.Text=_state switch {
            Tab5VoicePermission.State.Allowed=>UiText.Get("microphone.allowed"),
            Tab5VoicePermission.State.SystemBlocked=>UiText.Get("microphone.blocked"),
            Tab5VoicePermission.State.Denied=>UiText.Get("microphone.denied"),
            Tab5VoicePermission.State.PromptRequired=>UiText.Get("microphone.prompt"),
            _=>UiText.Get("microphone.unknown")
        };
        _status.ForeColor=allowed?Color.FromArgb(24,123,72):_state==Tab5VoicePermission.State.SystemBlocked?Color.Firebrick:SettingsWindow.Ink;
        _instruction.Text=allowed?UiText.Get("microphone.retry"):UiText.Get("microphone.allow_retry");
        if(Visible&&IsHandleCreated)BeginInvoke((Action)FitContentHeight);
    }
}
