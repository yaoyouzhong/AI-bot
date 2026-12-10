namespace AIBotBridge;

internal sealed record BridgeDeviceStatus(string Name,string Status,string Transport,string Firmware,string Id="",bool Enabled=false,ConnectionObservation? Health=null,bool HostWriteOnly=false,string Advice="");
internal sealed record BridgeDataStatus(string Name,string Status,string Updated);
internal sealed record BridgeStatusView(BridgeDeviceStatus[] Devices,BridgeDataStatus[] Data,int Enabled,string? Error)
{
    internal static BridgeStatusView Capture(DeviceRegistry registry,Func<RegisteredDevice,DeviceView> view,
        StatusSnapshot snapshot,DeviceDataDemand demand,string? error,Func<RegisteredDevice,ConnectionObservation>? health=null)
    {
        var devices=registry.Devices.Select(d=>{var v=view(d);return new BridgeDeviceStatus(d.Name,d.Enabled?v.Status:"已停用",v.Transport??"—",v.Firmware,d.Id,d.Enabled,health?.Invoke(d),d.Kind==HardwareKind.Esp8266&&v.Transport=="USB",ConnectionAdvice.For(d.Enabled,v));}).ToArray();
        var data=new List<BridgeDataStatus>();
        void Add(string name,string source,DateTimeOffset? at,bool stale,bool selected=true)=>data.Add(new(name,
            !demand.Sources.Contains(source)||!selected?"未启用":at is null?"暂无数据":stale?"旧缓存":"数据可用",at?.ToLocalTime().ToString("MM-dd HH:mm:ss")??"—"));
        Add("天气","weather",snapshot.Weather?.UpdatedAt,snapshot.Weather?.Stale??true);
        Add("股票","stocks",snapshot.Stocks?.UpdatedAt,snapshot.Stocks?.Stale??true);
        Add("Codex 额度","quotas",snapshot.Quotas?.Codex?.UpdatedAt,snapshot.Quotas?.Codex?.Stale??true);
        Add("Claude 额度","quotas",snapshot.Quotas?.Claude?.UpdatedAt,snapshot.Quotas?.Claude?.Stale??true);
        foreach(var (id,name,q) in new (string,string,DomesticProviderQuotaSnapshot?)[]{
            ("qwen","通义千问",snapshot.DomesticQuotas?.Alibaba),("kimi","Kimi",snapshot.DomesticQuotas?.Kimi),
            ("minimax","MiniMax",snapshot.DomesticQuotas?.MiniMax),("deepseek","DeepSeek",snapshot.DomesticQuotas?.DeepSeek),
            ("zhipu","智谱",snapshot.DomesticQuotas?.Zhipu),("stepfun","阶跃星辰",snapshot.DomesticQuotas?.StepFun),
            ("baidu","百度",snapshot.DomesticQuotas?.Baidu),("xiaomi","小米",snapshot.DomesticQuotas?.Xiaomi)})
            if(demand.Providers.Contains(id))Add(name+" 额度","quotas",q?.UpdatedAt,q?.Stale??true);
        return new(devices,data.ToArray(),registry.Devices.Count(d=>d.Enabled),error);
    }
}

// User-facing status; raw snapshots remain available through local diagnostics.
internal sealed class BridgeStatusForm : Form
{
    private readonly Func<BridgeStatusView> _capture;
    private readonly Label _summary=new(){AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray};
    private readonly Label _updated=new(){Name="status-updated",AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray,Margin=new Padding(0,3,0,2)};
    private readonly Label _error=new(){AutoSize=true,ForeColor=Color.Firebrick,Visible=false};
    private readonly DataGridView _devices=Grid();
    private readonly DataGridView _data=Grid();
    private readonly TableLayoutPanel _layout;
    private readonly Label _health=new(){Name="status-health",AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray,Margin=new Padding(0,0,0,3)};
    private readonly Button _reconnect=new(){Name="status-reconnect",Text="重新连接",AutoSize=true};
    private readonly Panel _viewport;
    private BridgeDeviceStatus[] _rows=[];
    private BridgeStatusView? _latest;
    private DateTime _latestRead;
    private bool _busy,_fitting,_presenting,_readFailed;
    private readonly bool _canReconnect;
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=2000};
    internal BridgeStatusForm(Func<BridgeStatusView> capture,Func<string,Task>? reconnect=null,Action<string>? export=null)
    {
        _capture=capture;_canReconnect=reconnect is not null;UiText.SetText(this,"service_status.window");Font=SettingsWindow.BodyFont();
        AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new(760,660);MinimumSize=new(680,580);StartPosition=FormStartPosition.CenterScreen;BackColor=Color.White;
        _devices.Name="status-devices";_data.Name="status-data";
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};shell.ColumnStyles.Add(new(SizeType.Percent,100));shell.RowStyles.Add(new(SizeType.Percent,100));shell.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(shell);
        var viewport=_viewport=new Panel{Name="status-viewport",Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty};shell.Controls.Add(viewport,0,0);
        var root=_layout=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=8,Padding=new Padding(16,16,16,8),Margin=Padding.Empty};viewport.Controls.Add(root);
        root.ColumnStyles.Add(new(SizeType.Percent,100));
        foreach(var style in new[]{new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.Absolute,100),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.Absolute,200),new RowStyle(SizeType.AutoSize),new RowStyle(SizeType.AutoSize)})root.RowStyles.Add(style);
        var heading=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Margin=Padding.Empty};heading.ColumnStyles.Add(new(SizeType.Percent,100));heading.Controls.Add(UiText.Localize(SettingsWindow.Title(""),"service_status.title"),0,0);heading.Controls.Add(_summary,0,1);
        root.Controls.Add(heading,0,0);root.Controls.Add(Title("service_status.devices"),0,1);root.Controls.Add(_devices,0,2);
        root.Controls.Add(Title("service_status.data"),0,3);root.Controls.Add(_data,0,4);root.Controls.Add(_error,0,5);root.Controls.Add(_updated,0,6);
        root.RowStyles.Add(new(SizeType.AutoSize));root.Controls.Add(_health,0,7);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Padding=new Padding(16,4,16,12),Margin=Padding.Empty};
        var exportButton=UiText.Localize(new Button{Name="status-export",AutoSize=true,Enabled=export is not null},"service_status.export");
        UiText.SetText(_reconnect,"service_status.reconnect");
        actions.Controls.Add(_reconnect);actions.Controls.Add(exportButton);shell.Controls.Add(actions,0,1);SettingsWindow.FitScrollTable(viewport,root);
        _reconnect.Click+=async(_,_)=>{
            var row=Selected();if(_busy||row is null||reconnect is null)return;
            _busy=true;_reconnect.Enabled=false;
            try{await reconnect(row.Id);ShowError(UiText.Message("service_status.restarted"));}
            catch(Exception ex){ShowError(ex.Message);}
            finally{_busy=false;if(!IsDisposed)UpdateHealth(reconnect is not null);}
        };
        exportButton.Click+=(_,_)=>{
            using var pick=new SaveFileDialog{Filter=UiText.Get("service_status.zip_filter"),FileName="AI-bot-diagnostics-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip"};
            if(pick.ShowDialog(this)!=DialogResult.OK)return;
            try{export?.Invoke(pick.FileName);ShowError(UiText.Message("service_status.exported"));}
            catch(Exception ex){ShowError(UiText.Message("service_status.export_failed",ex.Message));}
        };
        _devices.CurrentCellChanged+=(_,_)=>{if(!_presenting)UpdateHealth(reconnect is not null);};
        AddColumns(_devices,["service_status.device","service_status.state","service_status.transport","service_status.firmware"],[32,18,18,32]);
        AddColumns(_data,["service_status.source","service_status.state","service_status.last_update"],[32,24,44]);
        root.SizeChanged+=(_,_)=>{foreach(var label in new[]{_summary,_error,_updated,_health}){var maximum=new Size(Math.Max(1,root.ClientSize.Width-root.Padding.Horizontal-label.Margin.Horizontal),0);if(label.MaximumSize!=maximum)label.MaximumSize=maximum;}FitDeviceRows();};
        UiText.Bind(this,form=>{if(form._latest is {} value)form.PresentSnapshot(value);form.FitDeviceRows();},"snapshot");FontChanged+=(_,_)=>FitDeviceRows();
        _timer.Tick+=(_,_)=>RefreshStatus();Shown+=(_,_)=>{RefreshStatus();SizeForDataRows();_timer.Start();};SettingsWindow.FitScreen(this);
    }
    internal void RefreshStatus()
    {
        Point scroll=_viewport.AutoScrollPosition;
        try{
            _latest=_capture();_latestRead=DateTime.Now;_readFailed=false;PresentSnapshot(_latest);
            if(_latest.Error is null)ShowError("");else ShowError(UiText.Message("service_status.connection_error",_latest.Error));
        }catch(Exception ex){_readFailed=true;ShowError(UiText.Message("service_status.read_failed",ex.Message));UpdateHealth(_canReconnect);}
        finally{if(_viewport.AutoScrollPosition!=scroll)_viewport.AutoScrollPosition=new(-scroll.X,-scroll.Y);}
    }
    private void PresentSnapshot(BridgeStatusView snapshot)
    {
        SetLocalized(_summary,UiText.Message("service_status.summary",snapshot.Enabled,snapshot.Devices.Length));
        // Do not rebuild rows, focus controls, or force AllCells sizing on
        // every timer tick. Keep selected device identity across real changes.
        string? selectedId=Selected()?.Id;
        int previousColumn=_devices.CurrentCell?.ColumnIndex??0;
        Point scroll=_viewport.AutoScrollPosition;
        int firstDevice=_devices.FirstDisplayedScrollingRowIndex,firstData=_data.FirstDisplayedScrollingRowIndex;
        bool changed;
        _presenting=true;
        try {
            _rows=snapshot.Devices;
            changed=SetRows(_devices,snapshot.Devices.Length==0?[[UiText.Get("service_status.no_devices"),"—","—","—"]]:snapshot.Devices.Select(d=>new[]{d.Name,d.Status,d.Transport,d.Firmware}).ToArray());
            changed|=SetRows(_data,snapshot.Data.Select(d=>new[]{d.Name,d.Status,d.Updated}).ToArray());
            if(!string.IsNullOrEmpty(selectedId)){
                int index=Array.FindIndex(_rows,r=>r.Id==selectedId);
                if(index>=0&&_devices.CurrentCell?.RowIndex!=index)_devices.CurrentCell=_devices[previousColumn,index];
            }
        }finally{_presenting=false;}
        if(changed)FitDeviceRows();
        UpdateHealth(_canReconnect);
        RestoreScroll(_devices,firstDevice);RestoreScroll(_data,firstData);
        if(_viewport.AutoScrollPosition!=scroll)_viewport.AutoScrollPosition=new(-scroll.X,-scroll.Y);
        static void RestoreScroll(DataGridView grid,int first){
            if(first>=0&&first<grid.Rows.Count&&grid.FirstDisplayedScrollingRowIndex!=first)
                grid.FirstDisplayedScrollingRowIndex=first;
        }
    }
    private static void SetLocalized(Label label,UiText.Value value){
        if(label.Text!=UiText.Format(value.Key,value.Arguments))UiText.SetText(label,value);
    }
    private void ShowError(string text){if(_error.Text!=text)UiText.SetRawText(_error,text);if(_error.Visible!=(text.Length>0))_error.Visible=text.Length>0;}
    private void ShowError(UiText.Value value){SetLocalized(_error,value);if(!_error.Visible)_error.Visible=true;}
    private BridgeDeviceStatus? Selected(){int index=_devices.CurrentCell?.RowIndex??-1;return index>=0&&index<_rows.Length?_rows[index]:null;}
    private void FitDeviceRows() {
        if(_fitting)return;_fitting=true;
        try {
            float scale=DeviceDpi/96f;
            void Fit(DataGridView grid,int row,int capacity,int maximum) {
                foreach(DataGridViewColumn column in grid.Columns){int minimum=Math.Max((int)(60*scale),TextRenderer.MeasureText(column.HeaderText,grid.ColumnHeadersDefaultCellStyle.Font??grid.Font).Width+(int)(24*scale));if(column.MinimumWidth!=minimum)column.MinimumWidth=minimum;}
                int first=grid.Rows.Count==0?(int)(28*scale):grid.Rows[0].Height;
                int content=grid.ColumnHeadersHeight+grid.Rows.Cast<DataGridViewRow>().Take(capacity).Sum(r=>r.Height)+SystemInformation.HorizontalScrollBarHeight+8;
                int height=Math.Max(grid.ColumnHeadersHeight+first+SystemInformation.HorizontalScrollBarHeight+8,Math.Min((int)(maximum*scale),content));
                if(_layout.RowStyles[row].Height!=height)_layout.RowStyles[row].Height=height;
            }
            Fit(_devices,2,4,220);Fit(_data,4,8,640);
        } finally {_fitting=false;}
    }
    private void SizeForDataRows() {
        FitDeviceRows();_layout.PerformLayout();
        int frame=Height-ClientSize.Height,available=Screen.FromControl(this).WorkingArea.Height-frame-32;
        ClientSize=new(ClientSize.Width,Math.Min(available,ClientSize.Height+Math.Max(0,_layout.Height-_viewport.ClientSize.Height)));
    }
    private void UpdateHealth(bool canReconnect) {
        var row=Selected();bool enabled=canReconnect&&!_busy&&row?.Enabled==true;
        if(_reconnect.Enabled!=enabled)_reconnect.Enabled=enabled;
        var health=row?.Health;
        string time=health?.LastCommunication?.ToString("HH:mm:ss")??"—";
        string text="";
        if(_readFailed)SetLocalized(_updated,UiText.Message("service_status.retry"));
        else if(_latest is not null)SetLocalized(_updated,health is null
            ?UiText.Message("service_status.updated",_latestRead.ToString("HH:mm:ss"))
            :UiText.Message(row!.HostWriteOnly?"service_status.times_sent":"service_status.times_communication",_latestRead.ToString("HH:mm:ss"),time));
        if(health is {} h) {
            text=_readFailed?UiText.Format(row!.HostWriteOnly?"service_status.sent":"service_status.communication",time,h.Recoveries,h.ManualRestarts)
                :UiText.Format("service_status.counts",h.Recoveries,h.ManualRestarts);
            if(h.LastDisconnected is {} at)text+=UiText.Format("service_status.disconnected",at.ToString("MM-dd HH:mm:ss"),h.Reason);
        }
        if(row?.Advice==ConnectionAdvice.Healthy)text+=(text.Length>0?" · ":"")+UiText.Get("service_status.healthy_short");
        else if(!string.IsNullOrWhiteSpace(row?.Advice))text+=(text.Length>0?"\n":"")+row.Advice;
        if(_health.Text!=text)_health.Text=text;
        if(_health.Visible!=(text.Length>0))_health.Visible=text.Length>0;
    }
    private static Label Title(string key)=>UiText.Localize(new Label{AutoSize=true,Margin=new Padding(0,12,0,6)},key);
    private static DataGridView Grid()=>new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize};
    private static void AddColumns(DataGridView grid,string[] names,int[] widths)
    {
        grid.DefaultCellStyle.Padding=new Padding(4,5,4,5);grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(244,247,250);grid.DefaultCellStyle.SelectionForeColor=Color.Black;
        for(int i=0;i<names.Length;i++){var column=new DataGridViewTextBoxColumn{FillWeight=widths[i],SortMode=DataGridViewColumnSortMode.NotSortable};grid.Columns.Add(column);UiText.Column(column,names[i]);}
    }
    private static bool SetRows(DataGridView grid,string[][] values)
    {
        bool changed=grid.Rows.Count!=values.Length;
        while(grid.Rows.Count>values.Length)grid.Rows.RemoveAt(grid.Rows.Count-1);
        while(grid.Rows.Count<values.Length)grid.Rows.Add();
        for(int r=0;r<values.Length;r++)for(int c=0;c<values[r].Length;c++)if(!Equals(grid[c,r].Value,values[r][c])){grid[c,r].Value=values[r][c];changed=true;}
        foreach(DataGridViewRow row in grid.Rows){
            var cell=row.Cells[1];string status=cell.Value?.ToString()??"";
            Color color=status is "在线" or "数据可用"?Color.FromArgb(24,123,72):status is "旧缓存" or "连接异常"?Color.FromArgb(146,88,0):Color.DimGray;
            string tip=status=="旧缓存"?UiText.Get("service_status.cached_tip"):"";
            if(cell.Style.ForeColor!=color)cell.Style.ForeColor=color;
            if(cell.Style.SelectionForeColor!=color)cell.Style.SelectionForeColor=color;
            if(cell.ToolTipText!=tip)cell.ToolTipText=tip;
        }
        return changed;
    }
    protected override void Dispose(bool disposing){if(disposing){_timer.Stop();_timer.Dispose();}base.Dispose(disposing);}
}
