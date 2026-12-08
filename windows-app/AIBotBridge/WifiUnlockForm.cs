using System.Security.Cryptography;
namespace AIBotBridge;

internal sealed class WifiUnlockForm : Form
{
    private readonly WifiKeyboardAccessStore store;
    private readonly ITightVncController component;
    private readonly Func<bool> canEdit;
    private readonly Func<CancellationToken,Task> check;
    private readonly CancellationTokenSource closed=new();
    private readonly CancellationToken lifetime;
    private readonly Tab5PinSwitch enabled;
    private readonly Button action,remove,test,save;
    private readonly Label componentState,feedback;
    private readonly TableLayoutPanel body;
    private readonly LinkLabel requirements;
    private TightVncState snapshot=new(TightVncKind.Conflict,Detail:"正在检查组件…");
    private string nextAction="";
    private bool busy;
    private bool savedPassword;
    internal Func<bool> ConfirmRemoval {get;set;}
    internal WifiUnlockForm(WifiKeyboardAccessStore? store=null,Func<bool>? canEdit=null,Func<CancellationToken,Task>? check=null,ITightVncController? component=null) {
        lifetime=closed.Token;this.store=store??new();this.canEdit=canEdit??(()=>WindowsSessionLock.Read()==false);
        this.check=check??(async token=>{using var client=await WifiKeyboardRfb.ConnectAsync(token,initialize:false);});this.component=component??new TightVncController(this.store);
        ConfirmRemoval=()=>MessageBox.Show(this,UiText.Get("unlock.remove_note"),UiText.Get("unlock.remove_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK;
        UiText.SetText(this,"unlock.wifi_window");UnlockSettingsStyle.Apply(this,320);MinimumSize=new(496,300);
        var outer=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(28,24,28,24),ColumnCount=1,RowCount=2};
        outer.ColumnStyles.Add(new(SizeType.Percent,100));outer.RowStyles.Add(new(SizeType.Percent,100));outer.RowStyles.Add(new(SizeType.Absolute,60));Controls.Add(outer);
        var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty};outer.Controls.Add(viewport,0,0);
        body=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=1,RowCount=7,Margin=Padding.Empty};body.ColumnStyles.Add(new(SizeType.Percent,100));viewport.Controls.Add(body);
        for(int i=0;i<7;i++)body.RowStyles.Add(new(SizeType.Absolute,0));
        void Add(Control control,int row){control.Dock=DockStyle.Fill;control.Margin=Padding.Empty;body.Controls.Add(control,0,row);}
        Add(UiText.Localize(new Label{Text="",Font=SettingsWindow.TitleFont()},"unlock.wifi_title"),0);
        var toggleRow=new TableLayoutPanel{ColumnCount=2,RowCount=1,Margin=Padding.Empty};toggleRow.ColumnStyles.Add(new(SizeType.Percent,100));toggleRow.ColumnStyles.Add(new(SizeType.Absolute,52));Add(toggleRow,1);
        toggleRow.Controls.Add(UiText.Localize(new Label{Dock=DockStyle.Fill,Text="",TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty},"unlock.enable_wifi"),0,0);
        enabled=new Tab5PinSwitch{Name="wifi-enabled",AccessibleName=UiText.Get("unlock.enable_wifi"),Checked=this.store.Enabled,Size=new(52,32),Anchor=AnchorStyles.Right,Margin=Padding.Empty};toggleRow.Controls.Add(enabled,1,0);UiText.Bind(enabled,c=>c.AccessibleName=UiText.Get("unlock.enable_wifi"),"accessibility");
        Add(new Label{Text="TightVNC",Font=new Font(Font,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft},3);
        var componentRow=new TableLayoutPanel{ColumnCount=1,RowCount=2,Margin=Padding.Empty};componentRow.ColumnStyles.Add(new(SizeType.Percent,100));componentRow.RowStyles.Add(new(SizeType.AutoSize));componentRow.RowStyles.Add(new(SizeType.AutoSize));Add(componentRow,4);
        componentState=UiText.Localize(new Label{Name="wifi-component-state",Text="",TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill,Margin=Padding.Empty},"unlock.checking");componentRow.Controls.Add(componentState,0,0);
        var componentActions=new FlowLayoutPanel{WrapContents=true,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Anchor=AnchorStyles.Right,Margin=Padding.Empty,Padding=Padding.Empty};componentRow.Controls.Add(componentActions,0,1);
        action=UnlockSettingsStyle.Action("wifi-component-action",UiText.Get("unlock.install"),144);UiText.SetText(action,"unlock.install");UiText.FitButton(action);action.Anchor=AnchorStyles.Top|AnchorStyles.Left;action.Margin=new(0,0,12,0);componentActions.Controls.Add(action);
        remove=UnlockSettingsStyle.Action("wifi-component-remove",UiText.Get("unlock.uninstall"),108);UiText.SetText(remove,"unlock.uninstall");UiText.FitButton(remove);remove.Anchor=AnchorStyles.Top|AnchorStyles.Left;remove.ForeColor=Color.Firebrick;componentActions.Controls.Add(remove);
        requirements=UiText.Localize(new LinkLabel{Name="wifi-requirements",Text="",LinkColor=SettingsWindow.Accent,TextAlign=ContentAlignment.MiddleLeft},"unlock.requirements");Add(requirements,5);
        feedback=new Label{Name="wifi-feedback",ForeColor=SettingsWindow.Muted,Padding=new(0,8,0,0)};Add(feedback,6);
        feedback.TextChanged+=(_,_)=>{if(IsHandleCreated&&!IsDisposed)PaintState(readPassword:false);};
        var footer=UnlockSettingsStyle.Footer();outer.Controls.Add(footer,0,1);
        test=UnlockSettingsStyle.Action("wifi-check",UiText.Get("unlock.check_connection"),100);UiText.SetText(test,"unlock.check_connection");UiText.FitButton(test);footer.Controls.Add(test,0,0);
        save=UnlockSettingsStyle.Action("wifi-save",UiText.Get("common.save"),108,true);UiText.SetText(save,"common.save");UiText.FitButton(save);footer.Controls.Add(save,2,0);
        save.Click+=(_,_)=>Save();test.Click+=async(_,_)=>await CheckAsync();action.Click+=async(_,_)=>await ChangeAsync(nextAction);
        remove.Click+=async(_,_)=>{if(ConfirmRemoval())await ChangeAsync("uninstall");};
        requirements.LinkClicked+=(_,_)=>MessageBox.Show(this,snapshot.Detail+"\n\n"+UiText.Get("unlock.requirements_body"),UiText.Get("unlock.existing_config"),MessageBoxButtons.OK,MessageBoxIcon.Information);
        Shown+=async(_,_)=>await RefreshAsync();
        FormClosing+=(_,e)=>{if(busy){e.Cancel=true;UiText.SetText(feedback,"unlock.component_busy");}else closed.Cancel();};FormClosed+=(_,_)=>closed.Dispose();
        PaintState();UiText.Bind(this,form=>form.PaintState(readPassword:false),"state");UnlockSettingsStyle.Complete(this);
    }
    private bool HasSavedPassword() {
        byte[] bytes=[];try{bytes=store.Read().Password;return WifiKeyboardAccessStore.Usable(bytes);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException){return false;}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    private void PaintState(bool readPassword=true) {
        if(readPassword)savedPassword=HasSavedPassword();bool saved=savedPassword;float scale=IsHandleCreated?DeviceDpi/96f:1f;
        componentState.Text=snapshot.Kind switch{TightVncKind.Missing=>UiText.Get("unlock.not_installed"),TightVncKind.Managed=>snapshot.Running?(saved?UiText.Get("unlock.ready"):UiText.Get("unlock.auto_configure")):UiText.Get("unlock.service_stopped"),TightVncKind.Existing=>snapshot.Compatible?(saved?UiText.Get("unlock.existing_joined"):UiText.Get("unlock.auto_join_pending")):UiText.Get("unlock.check_settings"),TightVncKind.RestartRequired=>UiText.Get("unlock.restart_pending"),TightVncKind.CleanupRequired=>UiText.Get("unlock.cleanup_pending"),_=>UiText.Get("unlock.unmanaged")};
        nextAction=snapshot.Kind==TightVncKind.Missing?"install":snapshot.NeedsAuthorization?"authorize":(snapshot.Kind is TightVncKind.Managed or TightVncKind.Existing)&&snapshot.Compatible?(!snapshot.Running?"start":snapshot.Kind==TightVncKind.Existing||!saved?"authorize":""):"";
        action.Text=nextAction=="install"?UiText.Get("unlock.install"):nextAction=="start"?UiText.Get("unlock.start_join"):saved?UiText.Get("unlock.rejoin"):UiText.Get("unlock.auto_join");action.Visible=nextAction.Length>0;
        remove.Visible=snapshot.CanRemove;remove.Text=snapshot.Kind==TightVncKind.CleanupRequired?UiText.Get("unlock.finish_uninstall"):UiText.Get("unlock.uninstall");requirements.Visible=snapshot.Kind==TightVncKind.Conflict||snapshot.Kind==TightVncKind.Existing&&!snapshot.Compatible;
        int[] heights=[44,44,12,24,84,requirements.Visible?28:0,feedback.Text.Length>0?48:20];for(int i=0;i<heights.Length;i++)body.RowStyles[i].Height=heights[i]*scale;
        body.Height=(int)Math.Ceiling(body.RowStyles.Cast<RowStyle>().Sum(row=>row.Height));ClientSize=new(ClientSize.Width,body.Height+(int)(108*scale));SetBusy(busy);
    }
    private void SetBusy(bool value){busy=value;action.Enabled=remove.Enabled=enabled.Enabled=test.Enabled=save.Enabled=requirements.Enabled=!value;UseWaitCursor=value;}
    private Task UiAsync(Action update) {
        if(IsDisposed||Disposing||lifetime.IsCancellationRequested||!IsHandleCreated)return Task.CompletedTask;
        if(!InvokeRequired){update();return Task.CompletedTask;}
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try{BeginInvoke((Action)(()=>{try{if(!IsDisposed&&!Disposing&&!lifetime.IsCancellationRequested)update();done.SetResult();}catch(Exception ex){done.SetException(ex);}}));}
        catch(InvalidOperationException){done.SetResult();}
        return done.Task;
    }
    private async Task RefreshAsync() {
        if(IsDisposed||Disposing||lifetime.IsCancellationRequested)return;
        try{var state=await component.InspectAsync(lifetime);await UiAsync(()=>{snapshot=state;PaintState();});}
        catch(OperationCanceledException){}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){await UiAsync(()=>{snapshot=new(TightVncKind.Conflict,Detail:"组件检查未完成，请重试。");PaintState();});}
    }
    private void Save() {
        byte[] password=[];
        try {
            if(!canEdit()){UiText.SetText(feedback,"unlock.unlock_first");return;}password=store.Read().Password;
            if(enabled.Checked&&!WifiKeyboardAccessStore.Usable(password)){UiText.SetText(feedback,snapshot.Kind==TightVncKind.Missing?"unlock.install_first":"unlock.join_first");return;}
            if(!enabled.Checked&&password.Length==0){UiText.SetText(feedback,"unlock.wifi_off");return;}
            store.SaveExisting(enabled.Checked,password);UiText.SetText(feedback,enabled.Checked?"unlock.saved":"unlock.wifi_disabled");
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException){UiText.SetText(feedback,"unlock.check_not_saved");}
        finally{CryptographicOperations.ZeroMemory(password);}
    }
    private async Task CheckAsync() {
        if(enabled.Checked!=store.Enabled){UiText.SetText(feedback,"unlock.save_first");return;}SetBusy(true);UiText.SetText(feedback,"unlock.checking");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime);timeout.CancelAfter(4000);
        try{await check(timeout.Token);await UiAsync(()=>UiText.SetText(feedback,"unlock.connection_ok"));}
        catch(Exception ex) when(ex is IOException or System.Net.Sockets.SocketException or UnauthorizedAccessException or CryptographicException or OperationCanceledException or ArgumentException){await UiAsync(()=>UiText.SetText(feedback,"unlock.connection_failed"));}
        finally{await UiAsync(()=>SetBusy(false));await RefreshAsync();}
    }
    private async Task ChangeAsync(string operation) {
        if(busy||operation.Length==0)return;if(!canEdit()){UiText.SetText(feedback,"unlock.unlock_first");return;}SetBusy(true);UiText.SetText(feedback,operation=="uninstall"?"unlock.uninstalling":"unlock.configuring");
        try{var result=await component.ChangeAsync(operation,snapshot.Instance,lifetime);await UiAsync(()=>{UiText.SetRawText(feedback,result.Message);enabled.Checked=store.Enabled;});}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception){await UiAsync(()=>UiText.SetText(feedback,"unlock.operation_failed"));}
        finally{await UiAsync(()=>SetBusy(false));await RefreshAsync();}
    }
}
