using System.Diagnostics;
using System.Globalization;

namespace AIBotBridge;

internal sealed class AntigravityQuotaForm : Form
{
    private readonly Func<AntigravityQuotaSnapshot?> _capture;
    private readonly Func<Task> _refresh;
    private readonly CheckBox _enabled=new(){AutoSize=true};
    private readonly Button _refreshButton=new(){AutoSize=true};
    private readonly Label _status=new(){AutoSize=true,ForeColor=Color.DimGray,Dock=DockStyle.Fill};
    private readonly DataGridView _rows=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=1500};
    private bool _busy,_setting;
    private AntigravityQuotaSnapshot? _last;

    internal AntigravityQuotaForm(Func<AntigravityQuotaSnapshot?> capture,Func<Task> refresh)
    {
        _capture=capture;_refresh=refresh;UiText.SetText(this,"antigravity_quota.title");Font=SettingsWindow.BodyFont();
        AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new(680,500);MinimumSize=new(560,410);
        var page=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new(16)};page.ColumnStyles.Add(new(SizeType.Percent,100));
        foreach(var style in new[]{new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.Percent,100),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize)})page.RowStyles.Add(style);
        Controls.Add(page);page.Controls.Add(UiText.Localize(SettingsWindow.Title(""),"antigravity_quota.title"),0,0);
        page.Controls.Add(UiText.Localize(new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray,Margin=new(0,0,0,12)},"antigravity_quota.scope"),0,1);
        UiText.SetText(_enabled,"antigravity_quota.enable");_enabled.Checked=AntigravityQuota.Enabled;page.Controls.Add(_enabled,0,2);
        foreach(var (key,weight) in new[]{("antigravity_quota.group_window",48f),("antigravity_quota.remaining",20f),("antigravity_quota.reset",32f)})
        {
            var c=new DataGridViewTextBoxColumn{ReadOnly=true,FillWeight=weight};UiText.Bind(_rows,g=>c.HeaderText=UiText.Get(key),key);_rows.Columns.Add(c);
        }
        page.Controls.Add(_rows,0,3);page.Controls.Add(_status,0,4);
        var footer=new TableLayoutPanel{ColumnCount=1,AutoSize=true,Dock=DockStyle.Fill};
        footer.Controls.Add(UiText.Localize(new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray,Margin=new(0,8,0,3)},"antigravity_quota.api_note"));
        var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        UiText.SetText(_refreshButton,"antigravity_quota.refresh");actions.Controls.Add(_refreshButton);
        var studio=UiText.Localize(new Button{AutoSize=true},"antigravity_quota.studio");actions.Controls.Add(studio);
        footer.Controls.Add(actions);page.Controls.Add(footer,0,5);
        studio.Click+=(_,_)=>Process.Start(new ProcessStartInfo("https://aistudio.google.com/rate-limit"){UseShellExecute=true});
        _refreshButton.Click+=async(_,_)=>await RefreshQuotaAsync();
        _enabled.CheckedChanged+=async(_,_)=>{
            if(_setting)return;
            _setting=true;
            if(!BridgeSettings.Load().SaveEditable(new Dictionary<string,string>{[AntigravityQuota.Setting]=_enabled.Checked?"true":"false"},out _))
            {
                _enabled.Checked=AntigravityQuota.Enabled;_setting=false;UiText.SetText(_status,"antigravity_quota.save_failed");return;
            }
            _setting=false;await RefreshQuotaAsync();
        };
        UiText.Bind(this,f=>f.Present(force:true),"quota-rows");
        Shown+=(_,_)=>{Present(force:true);_timer.Start();};_timer.Tick+=(_,_)=>Present();FormClosed+=(_,_)=>_timer.Dispose();
        SettingsWindow.StyleButton(_refreshButton,primary:true);SettingsWindow.FitScreen(this);
    }
    private async Task RefreshQuotaAsync()
    {
        if(_busy)return;_busy=true;Present(force:true);
        try{await _refresh();}catch(OperationCanceledException){}finally{_busy=false;if(!IsDisposed)Present(force:true);}
    }
    private void Present(bool force=false)
    {
        var sample=_enabled.Checked?_capture():null;
        _refreshButton.Enabled=_enabled.Checked&&!_busy;_enabled.Enabled=!_busy;
        if(force||sample!=_last){_last=sample;_rows.Rows.Clear();foreach(var row in FormatRows(sample))_rows.Rows.Add(row);}
        var key=_busy?"refreshing":!_enabled.Checked?"off":sample?.Status??"waiting";
        string status=UiText.Get("antigravity_quota."+key);
        if(sample?.UpdatedAt is {} stamp)status+=" · "+UiText.Format(sample.Stale?"antigravity_quota.cached_at":"antigravity_quota.updated_at",stamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture));
        UiText.SetRawText(_status,status);
    }
    internal static string[][] FormatRows(AntigravityQuotaSnapshot? sample)=>sample?.Groups.SelectMany(group=>group.Windows.Select(window=>new[]{
        UiText.Get("antigravity_quota.group."+group.Id)+" · "+UiText.Get(window.DurationSeconds==18000?"antigravity_quota.five_hour":"antigravity_quota.weekly"),
        window.Disabled==true?UiText.Get("antigravity_quota.unreported"):window.RemainingPercent is double percent?(percent is >0 and <0.01?"<0.01":percent.ToString("0.##",CultureInfo.InvariantCulture))+"%":window.RemainingCount is double count?(count is >0 and <0.01?"<0.01":count.ToString("0.##",CultureInfo.InvariantCulture)):"—",
        window.ResetAt?.ToLocalTime().ToString("MM-dd HH:mm",CultureInfo.InvariantCulture)??"—"})).ToArray()??[];
}
