using System.Runtime.InteropServices;

namespace AIBotBridge.MigratedDomestic;

sealed partial class DomesticQuotaAuthForm
{
    // The current account window also owns a compact local-account section.
    // Do not put local providers into the domestic catalog, whose IDs drive
    // browser and API jobs. The view consumes existing quota snapshots only.
    private FlowLayoutPanel? _localQuotaNavigation;
    private Control? _domesticQuotaContent;
    private AntigravityQuotaPanel? _googleDetails;
    private readonly Dictionary<string,(Control Group,Label Status,Label Values)> _localQuotaRows=new();
    private readonly Dictionary<string,ProviderConfigurationStatus> _localQuotaStates=new();
    private IReadOnlyDictionary<string,ProviderConfigurationStatus> _lastObservedLocalStates=new Dictionary<string,ProviderConfigurationStatus>();
    private System.Windows.Forms.Timer? _localQuotaTimer;
    private Button? _googleDetailsButton;
    private bool _googleDetailsOpen;
    private static readonly string[] LocalQuotaIds=["codex","claude","antigravity"];

    private void InitializeLocalQuotaNavigation()
    {
        if(_service.LocalSubscriptionQuotas is null)return;
        var navigation=new FlowLayoutPanel{
            Name="local-subscription-quota-navigation",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0,0,0,8),Padding=new Padding(8,6,8,6),BackColor=Color.White,
        };
        _localQuotaNavigation=navigation;
        foreach(var id in LocalQuotaIds){
            var group=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Margin=Padding.Empty};
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            void Add(Control c){
                int row=group.RowCount++;
                group.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                group.Controls.Add(c,0,row);
            }
            if(id=="antigravity"){
                var button=_googleDetailsButton=new Button{
                    Name="local-subscription-quota-antigravity",Text="Gemini",
                    AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,4,0,2),TabStop=true,
                    MinimumSize=new Size(0,30),TextAlign=ContentAlignment.MiddleLeft
                };
                SettingsWindow.StyleButton(button);
                button.AccessibleDescription=UiText.Get("antigravity_quota.card_note");
                UiText.Bind(button,b=>b.AccessibleDescription=UiText.Get("antigravity_quota.card_note"),"quota-description");
                button.Click+=(_,_)=>OpenGoogleDetails();
                Add(button);
            }else{
                Add(new Label{Text=id=="codex"?"Codex":"Claude",AutoSize=true,Dock=DockStyle.Fill,
                    Font=new Font(Font.FontFamily,9.5f,FontStyle.Bold),ForeColor=SettingsWindow.Ink,Margin=new Padding(0,3,0,1)});
            }
            var state=new Label{Name="local-quota-configuration-"+id,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,1),ForeColor=SettingsWindow.Muted};
            var values=new Label{Name="local-quota-values-"+id,AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,8),ForeColor=SettingsWindow.Ink};
            _localQuotaRows[id]=(group,state,values);
            Add(state);Add(values);navigation.Controls.Add(group);
        }
        var note=UiText.Localize(new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Margin=new Padding(0,2,0,3)},"accounts.local_note");
        navigation.Controls.Add(note);
        bool fitting=false;
        navigation.Layout+=(_,_)=>{
            if(fitting)return;fitting=true;
            try{
                int width=Math.Max(20,navigation.ClientSize.Width-navigation.Padding.Horizontal);
                foreach(Control child in navigation.Controls){
                    int childWidth=Math.Max(20,width-child.Margin.Horizontal);
                    if(child.MaximumSize.Width!=childWidth)child.MaximumSize=new Size(childWidth,0);
                    if(child is TableLayoutPanel group){
                        if(group.MinimumSize.Width!=childWidth)group.MinimumSize=new Size(childWidth,0);
                        foreach(var label in group.Controls.OfType<Label>()){
                            int labelWidth=Math.Max(20,childWidth-label.Margin.Horizontal);
                            if(label.MaximumSize.Width!=labelWidth)label.MaximumSize=new Size(labelWidth,0);
                        }
                    }
                }
            }finally{fitting=false;}
        };
        _providerList.Controls.Add(navigation);
        _localQuotaTimer=new System.Windows.Forms.Timer{Interval=1500};
        _localQuotaTimer.Tick+=(_,_)=>PresentLocalQuotaSummary();
        VisibleChanged+=(_,_)=>{
            if(Visible&&!_backgroundRefresh){PresentLocalQuotaSummary();_localQuotaTimer.Start();}
            else _localQuotaTimer.Stop();
        };
        Shown+=(_,_)=>{if(!_backgroundRefresh&&_localQuotaStates.Count==0)RefreshLocalQuotaConfiguration();};
        Disposed+=(_,_)=>_localQuotaTimer.Dispose();
        UiText.Bind(this,f=>f.PresentLocalQuotaSummary(),"local-subscription-quota-language");
    }
    private void InitializeGoogleDetails(){
        if(_service.LocalSubscriptionQuotas is not {} local)return;
        _googleDetails=new AntigravityQuotaPanel(()=>local.Capture()?.Antigravity,local.RefreshGoogle,local.GoogleSelected,local.Diagnostic){Visible=false};
        Controls.Add(_googleDetails);
    }
    private void RefreshLocalQuotaConfiguration(){
        if(_service.LocalSubscriptionQuotas is not {} local||_localQuotaNavigation is null)return;
        // Explicitly opening the account window can inspect the same local
        // readiness flags as Device Data. Periodic display ticks never read
        // credentials or invoke a provider.
        foreach(var id in LocalQuotaIds)_localQuotaStates[id]=local.ReadLocalConfiguration(id);
        _lastObservedLocalStates=new Dictionary<string,ProviderConfigurationStatus>(local.Configuration(),StringComparer.Ordinal);
        PresentLocalQuotaSummary();
        if(Visible&&!_backgroundRefresh)_localQuotaTimer?.Start();
    }
    private void PresentLocalQuotaSummary(){
        if(_service.LocalSubscriptionQuotas is not {} local||_localQuotaNavigation is null||IsDisposed||Disposing||_backgroundRefresh)return;
        var states=local.Configuration();
        foreach(var id in LocalQuotaIds)
            if(states.TryGetValue(id,out var state)&&
                (!_lastObservedLocalStates.TryGetValue(id,out var previous)||previous!=state||!_localQuotaStates.ContainsKey(id)))_localQuotaStates[id]=state;
        _lastObservedLocalStates=new Dictionary<string,ProviderConfigurationStatus>(states,StringComparer.Ordinal);
        var quota=local.Capture();
        string windows((string FiveHour,string Weekly) pair)=>UiText.Get("antigravity_quota.five_hour")+" "+pair.FiveHour+" · "+UiText.Get("antigravity_quota.weekly")+" "+pair.Weekly;
        foreach(var id in LocalQuotaIds){
            var row=_localQuotaRows[id];
            var state=_localQuotaStates.GetValueOrDefault(id,ProviderConfigurationStatus.Unconfirmed);
            row.Status.Text=UiText.Get(ProviderConfigurationPresentation.TextKey(state));
            row.Status.ForeColor=state==ProviderConfigurationStatus.ConfiguredUnavailable?Color.FromArgb(120,53,15):
                ProviderConfigurationPresentation.IsConfigured(state)?Color.FromArgb(20,83,45):SettingsWindow.Muted;
            var main=id=="codex"?quota?.Codex:id=="claude"?quota?.Claude:null;
            var google=id=="antigravity"?quota?.Antigravity:null;
            var values=id=="antigravity"?LocalSubscriptionQuotaPresentation.GeminiRemaining(google,UiText.Get("antigravity_quota.unreported")):
                LocalSubscriptionQuotaPresentation.MainUsed(main);
            string receipt=id=="antigravity"?UiText.Get("antigravity_quota.remaining"):UiText.Get("history.used");
            string collectionState=id=="antigravity"
                ? !local.GoogleSelected()?" · "+UiText.Get("service_status.data_disabled")
                    : google is null?" · "+UiText.Get("service_status.data_empty")
                    : google.Status!="ok"?" · "+UiText.Get("antigravity_quota.unreported"):""
                : main is null?" · "+UiText.Get("service_status.data_empty"):"";
            row.Values.Text=receipt+" · "+windows(values)+collectionState+((main?.Stale==true||google?.UpdatedAt is not null&&(google.Stale||!local.GoogleSelected()))?UiText.Get("accounts.stale"):"");
        }
        var order=ProviderConfigurationPresentation.OrderedIds(LocalQuotaIds,_localQuotaStates).ToArray();
        if(order.Select((id,i)=>_localQuotaNavigation.Controls.GetChildIndex(_localQuotaRows[id].Group)==i).All(equal=>equal))return;
        bool focused=_googleDetailsButton?.Focused==true;
        _localQuotaNavigation.SuspendLayout();
        try{for(int i=0;i<order.Length;i++){
            var group=_localQuotaRows[order[i]].Group;
            if(_localQuotaNavigation.Controls.GetChildIndex(group)!=i)_localQuotaNavigation.Controls.SetChildIndex(group,i);
        }}finally{_localQuotaNavigation.ResumeLayout(true);}
        if(focused&&_googleDetailsButton is {} button&&button.CanFocus&&!button.Focused)button.Focus();
    }
    private void OpenGoogleDetails(){
        if(_googleDetails is null||_domesticQuotaContent is null||_backgroundRefresh||IsDisposed)return;
        if(_googleDetailsOpen)return;
        _googleDetailsOpen=true;
        // Explicit view switch only. Cancel unfinished page callbacks; neither
        // the detail link nor its timer navigates/authorizes a browser.
        _navigationGeneration++;
        try{_web.CoreWebView2?.Stop();}catch(Exception ex) when(ex is InvalidOperationException or COMException){}
        _domesticQuotaContent.Visible=false;
        foreach(var card in _providerCards.Values)card.BackColor=Color.White;
        _googleDetails.Visible=true;_googleDetails.Present(force:true);
        if(_googleDetailsButton is {} b)b.BackColor=Color.FromArgb(224,242,254);
    }
    private void CloseGoogleDetails(){
        if(!_googleDetailsOpen)return;
        _googleDetailsOpen=false;
        if(_googleDetails is {} details)details.Visible=false;
        if(_domesticQuotaContent is {} content)content.Visible=true;
        if(_googleDetailsButton is {} b)b.BackColor=Color.White;
    }
}
