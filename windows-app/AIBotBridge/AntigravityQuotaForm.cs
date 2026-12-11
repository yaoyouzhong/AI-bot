using System.Diagnostics;
using System.Globalization;

namespace AIBotBridge;

internal sealed class AntigravityQuotaForm : Form
{
    private readonly Func<AntigravityQuotaSnapshot?> _capture;
    private readonly Func<Task> _refresh;
    private readonly Panel _viewport=new(){Name="antigravity-quota-viewport",Dock=DockStyle.Fill,AutoScroll=true};
    private readonly Panel _content=new(){Name="antigravity-quota-content",Dock=DockStyle.Top};
    private readonly Label _title=new(){Name="antigravity-quota-title",Font=SettingsWindow.TitleFont(),ForeColor=SettingsWindow.Ink,UseMnemonic=false};
    private readonly Label _scope=Note("antigravity-quota-scope"),_status=Note("antigravity-quota-status"),_api=Note("antigravity-quota-api");
    private readonly CheckBox _enabled=new(){Name="antigravity-quota-enabled",AutoSize=false,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Button _refreshButton=new(){Name="antigravity-quota-refresh"},_studio=new(){Name="antigravity-quota-studio"};
    private readonly DataGridView _rows=new(){Name="antigravity-quota-rows",ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
        AllowUserToResizeRows=false,AllowUserToResizeColumns=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,
        AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        ScrollBars=ScrollBars.None,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,BorderStyle=BorderStyle.None};
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=1500};
    private bool _busy,_setting,_arranging,_queued,_shown;
    private AntigravityQuotaSnapshot? _last;
    private const int MinimumClientWidth=600,InitialClientWidth=700;
    private const TextFormatFlags Wrapped=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl;
    private static Label Note(string name)=>new(){Name=name,AutoSize=false,ForeColor=SettingsWindow.Muted,AutoEllipsis=false,UseMnemonic=false};

    internal AntigravityQuotaForm(Func<AntigravityQuotaSnapshot?> capture,Func<Task> refresh)
    {
        _capture=capture;_refresh=refresh;UiText.SetText(this,"antigravity_quota.title");Font=SettingsWindow.BodyFont();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new(InitialClientWidth,500);MinimumSize=new(620,460);
        Controls.Add(_viewport);_viewport.Controls.Add(_content);
        _content.Controls.AddRange([_title,_scope,_enabled,_rows,_status,_api,_studio,_refreshButton]);
        UiText.SetText(_title,"antigravity_quota.title");UiText.SetText(_scope,"antigravity_quota.scope");
        UiText.SetText(_enabled,"antigravity_quota.enable");_enabled.Checked=AntigravityQuota.Enabled;
        UiText.SetText(_api,"antigravity_quota.api_note");UiText.SetText(_refreshButton,"antigravity_quota.refresh");UiText.SetText(_studio,"antigravity_quota.studio");
        _rows.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _rows.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.True;
        foreach(var key in new[]{"antigravity_quota.group_window","antigravity_quota.remaining","antigravity_quota.reset"})
        {
            var column=new DataGridViewTextBoxColumn{ReadOnly=true,SortMode=DataGridViewColumnSortMode.NotSortable,MinimumWidth=12};
            _rows.Columns.Add(column);UiText.Column(column,key);
        }
        _rows.TabStop=false;
        _studio.Click+=(_,_)=>Process.Start(new ProcessStartInfo("https://aistudio.google.com/rate-limit"){UseShellExecute=true});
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
        SettingsWindow.StyleButton(_refreshButton,primary:true);SettingsWindow.FitScreen(this,new Size(InitialClientWidth,500));
        // Styling normally gives standalone buttons AutoSize. Here the measured
        // layout owns both requested size and position; leave native styling intact.
        _refreshButton.AutoSize=false;_studio.AutoSize=false;
        UiText.Bind(this,f=>{f.Present(force:true);f.UpdateMinimum();f.QueueReflow();},"quota-rows");
        foreach(var label in new[]{_title,_scope,_status,_api})label.TextChanged+=(_,_)=>QueueReflow();
        foreach(Control control in _content.Controls){control.FontChanged+=(_,_)=>QueueReflow();control.DpiChangedAfterParent+=(_,_)=>QueueReflow();}
        _enabled.TextChanged+=(_,_)=>QueueReflow();_refreshButton.TextChanged+=(_,_)=>QueueReflow();_studio.TextChanged+=(_,_)=>QueueReflow();
        _viewport.ClientSizeChanged+=(_,_)=>QueueReflow();DpiChanged+=(_,_)=>QueueReflow();
        Load+=(_,_)=>Reflow();
        Shown+=(_,_)=>{
            _shown=true;Present(force:true);UpdateMinimum();Reflow();
            // Fit the initial content once, within the screen bounds.
            var area=Screen.FromControl(this).WorkingArea;
            int chrome=Height-ClientSize.Height;
            int target=Math.Min(area.Height-32-chrome,Math.Max(MinimumSize.Height-chrome,_content.Height));
            if(target>0&&ClientSize.Height!=target)ClientSize=new(ClientSize.Width,target);
            if(StartPosition!=FormStartPosition.Manual)Top=Math.Max(area.Top,area.Top+(area.Height-Height)/2);
            Reflow();_timer.Start();
        };
        _timer.Tick+=(_,_)=>Present();FormClosed+=(_,_)=>_timer.Dispose();
    }

    private int D(int logical)=>Math.Max(1,LogicalToDeviceUnits(logical));
    private static int MeasureFontHeight(Graphics graphics,Font font)=>(int)Math.Ceiling(font.GetHeight(graphics));
    private static int TextHeight(Graphics graphics,string text,Font font,int width)=>Math.Max(MeasureFontHeight(graphics,font),TextRenderer.MeasureText(graphics,text,font,new Size(Math.Max(1,width),int.MaxValue),Wrapped).Height);
    private int LabelHeight(Graphics graphics,Label label,int width)=>TextHeight(graphics,label.Text,label.Font,width)+D(3);
    private int CheckHeight(Graphics graphics,int width)=>Math.Max(MeasureFontHeight(graphics,_enabled.Font)+D(8),TextHeight(graphics,_enabled.Text,_enabled.Font,width-MeasureFontHeight(graphics,_enabled.Font)-D(18))+D(6));
    private int ActionWidth(Graphics graphics,Button button)=>Math.Max(D(84),TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width+button.Padding.Horizontal+D(18));
    private int ActionHeight(Graphics graphics)=>Math.Max(D(34),Math.Max(MeasureFontHeight(graphics,_studio.Font),MeasureFontHeight(graphics,_refreshButton.Font))+D(14));
    private int StatusHeight(Graphics graphics,int width,bool worstCase)
    {
        int height=LabelHeight(graphics,_status,width);
        if(!worstCase)return height;
        // Account transitions should never make the minimum extent depend on
        // one short status message. Include the longest cached/error receipt.
        string suffix=" · "+UiText.Format("antigravity_quota.cached_at","2032-01-06 13:00");
        foreach(var key in new[]{"waiting","off","refreshing","not_installed","unsupported_version","unavailable","unsupported_format","save_failed","ok"})
            height=Math.Max(height,TextHeight(graphics,UiText.Get("antigravity_quota."+key)+suffix,_status.Font,width)+D(3));
        return height;
    }
    private int GridHeight(Graphics graphics,int width,bool apply)
    {
        int usable=Math.Max(D(60),width-D(2));
        // Give the longer model/group and local-reset headings enough room at
        // minimum width. Wrap all headers/cells rather than truncating either.
        int[] columns=[usable*48/100,usable*21/100,usable-usable*48/100-usable*21/100];
        int padX=D(6),padY=D(4);
        Font headerFont=_rows.ColumnHeadersDefaultCellStyle.Font??_rows.Font;
        int headerHeight=Math.Max(D(28),_rows.Columns.Cast<DataGridViewColumn>().Select((c,i)=>
            TextHeight(graphics,c.HeaderText,headerFont,columns[i]-2*padX-D(3))+2*padY+D(2)).Max());
        int total=headerHeight+D(3),emptyHeight=Math.Max(D(26),MeasureFontHeight(graphics,_rows.Font)+2*padY+D(2));
        if(apply){
            _rows.DefaultCellStyle.Padding=new Padding(padX,padY,padX,padY);
            _rows.ColumnHeadersDefaultCellStyle.Padding=new Padding(padX,padY,padX,padY);
            for(int i=0;i<columns.Length;i++)_rows.Columns[i].Width=Math.Max(_rows.Columns[i].MinimumWidth,columns[i]);
            _rows.ColumnHeadersHeight=headerHeight;
        }
        foreach(DataGridViewRow row in _rows.Rows){
            int rowHeight=emptyHeight;
            for(int i=0;i<columns.Length;i++)rowHeight=Math.Max(rowHeight,TextHeight(graphics,Convert.ToString(row.Cells[i].Value,CultureInfo.InvariantCulture)??"",_rows.Font,columns[i]-2*padX-D(3))+2*padY+D(2));
            if(apply)row.Height=rowHeight;
            total+=rowHeight;
        }
        // Keep the empty/unknown view stable and preserve space for all five
        // known model windows before the first sample. Expand for an extra row
        // if the bounded wire contract supplies one in a future compatible host.
        return total+Math.Max(0,5-_rows.Rows.Count)*emptyHeight;
    }
    private int Arrange(int outerWidth,bool apply,bool worstCase=false)
    {
        // Measure on this window's device context, not the system monitor's
        // default DC; a per-monitor DPI change reflows the actual native fonts.
        using var graphics=_content.CreateGraphics();
        int inset=D(16),width=Math.Max(D(80),outerWidth-2*inset),y=inset;
        void Place(Control control,int height,int gap=8){
            if(apply)control.SetBounds(inset,y,width,height);
            y+=height+D(gap);
        }
        Place(_title,LabelHeight(graphics,_title,width),6);
        Place(_scope,LabelHeight(graphics,_scope,width));
        Place(_enabled,CheckHeight(graphics,width),8);
        int gridHeight=GridHeight(graphics,width,apply);
        Place(_rows,gridHeight,8);
        Place(_status,StatusHeight(graphics,width,worstCase),12);
        Place(_api,LabelHeight(graphics,_api,width),8);
        int studioWidth=Math.Min(width,ActionWidth(graphics,_studio)),refreshWidth=Math.Min(width,ActionWidth(graphics,_refreshButton));
        int actionHeight=ActionHeight(graphics);
        if(studioWidth+refreshWidth+D(8)<=width){
            if(apply){_studio.SetBounds(inset,y,studioWidth,actionHeight);_refreshButton.SetBounds(inset+width-refreshWidth,y,refreshWidth,actionHeight);}
            y+=actionHeight;
        }else{
            Place(_studio,actionHeight);if(apply)_refreshButton.SetBounds(inset,y,width,actionHeight);y+=actionHeight;
        }
        return y+inset;
    }
    private void UpdateMinimum()
    {
        if(!_shown||IsDisposed||Disposing)return;
        var area=Screen.FromControl(this).WorkingArea;
        int chromeWidth=Width-ClientSize.Width,chromeHeight=Height-ClientSize.Height;
        int clientWidth=Math.Max(D(300),Math.Min(D(MinimumClientWidth),area.Width-32-chromeWidth));
        // Measure against the same vertical scrollbar gutter the actual
        // viewport uses during reflow; never rely on AutoSize row guesses.
        int height=Arrange(clientWidth-SystemInformation.VerticalScrollBarWidth,apply:false,worstCase:true);
        var minimum=new Size(Math.Min(area.Width-32,clientWidth+chromeWidth),Math.Min(area.Height-32,height+chromeHeight));
        if(MinimumSize!=minimum)MinimumSize=minimum;
    }
    private void QueueReflow()
    {
        if(_queued||!IsHandleCreated||IsDisposed||Disposing)return;
        _queued=true;
        try{BeginInvoke((Action)(()=>{_queued=false;UpdateMinimum();Reflow();}));}
        catch(InvalidOperationException){_queued=false;}
    }
    private void Reflow()
    {
        if(_arranging||IsDisposed||Disposing||_viewport.ClientSize.Width<100)return;
        _arranging=true;
        Point scroll=_viewport.AutoScrollPosition;
        _viewport.SuspendLayout();_content.SuspendLayout();
        try{
            // Use the entire width when the content fits; reserve the gutter
            // before a vertical scrollbar appears on a very small work area.
            // Dock.Top then tracks the resulting native viewport width.
            int fullWidth=_viewport.Width;
            int width=Arrange(fullWidth,apply:false)<=_viewport.Height?fullWidth:
                Math.Min(_viewport.ClientSize.Width,fullWidth-SystemInformation.VerticalScrollBarWidth);
            int height=Arrange(width,apply:true);
            if(_content.Height!=height)_content.Height=height;
            var extent=new Size(0,height);
            if(_viewport.AutoScrollMinSize!=extent)_viewport.AutoScrollMinSize=extent;
        }finally{
            _content.ResumeLayout(true);_viewport.ResumeLayout(true);_arranging=false;
        }
        if(_viewport.AutoScrollPosition.X!=0||_viewport.AutoScrollPosition.Y!=scroll.Y)_viewport.AutoScrollPosition=new Point(0,-scroll.Y);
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
        if(force||sample!=_last){_last=sample;_rows.Rows.Clear();foreach(var row in FormatRows(sample))_rows.Rows.Add(row);_rows.ClearSelection();QueueReflow();}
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
