namespace AIBotBridge;

// A resident presentation host, not a second BridgeRuntime or device service.
// Normal zero-argument startup never selects this profile.
internal sealed class IsolatedDesktopUi : ApplicationContext
{
    private readonly DeviceCenterForm _center;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly List<Form> _windows=[];
    private bool _quitting;
    internal IsolatedDesktopUi(bool interactive=true)
    {
        if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Isolated UI profile required.");
        UiText.Initialize(BridgeSettings.Load().Get(UiText.SettingKey));
        var store=new DeviceRegistryStore();store.Migrate(null,false,false);
        _menu=DeviceCenterMenu.Build(store.Snapshot,(_,_)=>{},Handle);
        _center=new DeviceCenterForm(store,_=>new(false,"","",""),(_,_)=>{},(_,_)=>Task.CompletedTask,()=>{},Handle,
            _=>false,_=>throw new InvalidOperationException("Startup changes unavailable in isolated UI."));
        _center.ShowPage("bridge-settings");
        UiText.Bind(_center,form=>form.Text=UiText.Format("isolated.title",UiText.Get("nav.device_center")),"isolated");
        _center.FormClosing+=(_,e)=>{if(!_quitting){e.Cancel=true;_center.Hide();}};
        _icon=new NotifyIcon{Icon=AppIcon.Load(),Text="AI-bot · Isolated UI",ContextMenuStrip=_menu,Visible=interactive};
        _icon.MouseUp+=(_,e)=>{if(e.Button==MouseButtons.Left)SettingsWindow.Present(_center);};
        if(!interactive){_center.ShowInTaskbar=false;_center.StartPosition=FormStartPosition.Manual;_center.Location=new(-20000,-20000);}
        _center.Show();
    }
    private void Handle(string action)
    {
        if(action=="exit"){ExitThread();return;}
        if(action=="devices"){SettingsWindow.Present(_center);return;}
        Form? form=action switch {
            "about"=>new AboutForm(_=>{}),
            "status"=>new BridgeStatusForm(()=>new([],[],0,null)),
            _=>null
        };
        if(form is null)return;_windows.Add(form);form.FormClosed+=(_,_)=>_windows.Remove(form);form.Show();
    }
    internal string Probe(string operation)
    {
        static IEnumerable<Control> Descendants(Control view)=>view.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Descendants(c)));
        var language=Descendants(_center).OfType<UiLanguageControl>().Single();
        var original=_center.Handle;
        if(operation!="read") {
            if(!UiText.IsSupported(operation))throw new ArgumentException("Invalid probe language.");
            language.Selector.SelectedIndex=operation=="en"?1:0;Application.DoEvents();
        }
        if(_center.Handle!=original||UiText.Normalize(BridgeSettings.Load().Get(UiText.SettingKey))!=UiText.Language||
            _menu.Items.OfType<ToolStripMenuItem>().First().Text!=UiText.Get("nav.device_center"))throw new InvalidOperationException("Isolated UI switch/persistence/menu failed.");
        return System.Text.Json.JsonSerializer.Serialize(new{result="DESKTOP_UI_ISOLATED_HOST_OK",language=UiText.Language,servicesStarted=false,credentialAccess=false,normalResidentAcceptance=false});
    }
    protected override void ExitThreadCore(){_quitting=true;_center.Close();base.ExitThreadCore();}
    protected override void Dispose(bool disposing)
    {
        if(disposing){_quitting=true;foreach(var form in _windows.ToArray())form.Dispose();_center.Dispose();_icon.Visible=false;_icon.Dispose();_menu.Dispose();}
        base.Dispose(disposing);
    }
}
