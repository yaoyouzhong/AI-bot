namespace AIBotBridge;
internal sealed class Tab5DisplaySettingsForm : Form
{
    private readonly CancellationTokenSource _stop=new();
    private readonly Func<Tab5DisplaySettings?,CancellationToken,Task<Tab5DisplaySettings>> _exchange;
    private Tab5DisplaySettings? _loaded;
    private readonly NumericUpDown _brightness=Number(10,100),_volume=Number(0,100);
    private readonly UiTextComboBox _interval=Options([10,15,30,60]),_saver=Options([0,1,5,10,30,60]);
    private readonly CheckBox _muted=UiText.Localize(new CheckBox(){Text="",AutoSize=true},"display.muted"),_cycle=UiText.Localize(new CheckBox(){Name="tab5-rotation",AutoSize=true},"display.cycle_pages"),_alerts=UiText.Localize(new CheckBox(){Text="",AutoSize=true},"display.alerts");
    private readonly UiTextComboBox _mode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=190};
    private readonly ListView _pages=new(){Name="tab5-display-pages",View=View.Details,CheckBoxes=true,FullRowSelect=true,MultiSelect=false,HideSelection=false,HeaderStyle=ColumnHeaderStyle.None,Height=200,Width=400};
    private readonly Label _status=new(){AutoSize=true,MaximumSize=new(460,0)};
    private readonly Button _read=UiText.Localize(new Button(){Text="",AutoSize=true},"display.read"),_save=UiText.Localize(new Button(){Text="",AutoSize=true},"display.save_device");
    private readonly TableLayoutPanel _body=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=4,Padding=Padding.Empty};
    private bool _busy,_disposed;
    private readonly Action _fitPages;
    private static UiTextComboBox Options(int[] values){var box=new UiTextComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=105,FormattingEnabled=true};foreach(int value in values)box.Items.Add(value);return box;}
    private static NumericUpDown Number(int min,int max)=>new(){Minimum=min,Maximum=max,Width=82};
    internal Tab5DisplaySettingsForm(Func<Tab5DisplaySettings?,CancellationToken,Task<Tab5DisplaySettings>> exchange) {
        _exchange=exchange;
        UiText.SetText(this,"display.tab5_window");
        Font=SettingsWindow.BodyFont();
        AutoScaleMode=AutoScaleMode.Dpi;
        AutoScaleDimensions=new(96,96);
        // The stock WinForms client size is in physical pixels, including on high-DPI monitors.
        ClientSize=new(Math.Max(510,LogicalToDeviceUnits(470)),Math.Max(480,LogicalToDeviceUnits(365)));
        MinimumSize=new(Math.Max(488,LogicalToDeviceUnits(440)),Math.Max(390,LogicalToDeviceUnits(280)));

        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new(22,18,22,18)};
        root.ColumnStyles.Add(new(SizeType.Percent,100));
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent,100));
        root.RowStyles.Add(new(SizeType.AutoSize));
        Controls.Add(root);
        var heading=Bar();
        heading.TabIndex=2;
        heading.TabStop=false;
        var title=UiText.Localize(SettingsWindow.Title(""),"display.title");
        title.Margin=Padding.Empty;
        heading.Controls.Add(title,0,0);
        var help=UiText.Localize(new LinkLabel{Name="tab5-gemini-help",AutoSize=true,Anchor=AnchorStyles.Right,
            LinkBehavior=LinkBehavior.HoverUnderline,Margin=Padding.Empty},"display.gemini_help");
        heading.Controls.Add(help,1,0);
        heading.Margin=new(0,0,SystemInformation.VerticalScrollBarWidth,12);
        root.Controls.Add(heading,0,0);

        var viewport=new Panel{Name="tab5-display-scroll",TabIndex=0,Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty};
        root.Controls.Add(viewport,0,1);
        viewport.Controls.Add(_body);
        _body.TabIndex=0;
        _body.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<_body.RowCount;i++)_body.RowStyles.Add(new(SizeType.AutoSize));

        // Model visibility is configured on the device. Help is local and never triggers an exchange.
        var hint=UiText.Localize(new Label{Name="tab5-overview-hint",AutoSize=true,Visible=false,UseMnemonic=false,
            Font=new Font(Font.FontFamily,8.5f),ForeColor=SettingsWindow.Muted,BackColor=SettingsWindow.Surface,Padding=new(10,8,10,8),
            Margin=new(0,0,0,10),Dock=DockStyle.Fill},"display.gemini_steps");
        _body.Controls.Add(hint,0,0);
        _body.SizeChanged+=(_,_)=>{
            if(_body.Width>0&&hint.MaximumSize.Width!=_body.Width)hint.MaximumSize=new(_body.Width,0);
        };
        help.LinkClicked+=(_,_)=>{
            hint.Visible=!hint.Visible;
            viewport.AutoScrollPosition=Point.Empty;
        };

        UiText.Options(_mode,"display.auto","display.tab5.0","display.tab5.1","display.tab5.2","display.tab5.3","display.tab5.4","display.tab5.5","display.tab5.6","display.tab5.7");
        _interval.Format+=(_,e)=>e.Value=UiText.Format("display.interval_short",e.ListItem);
        _saver.Format+=(_,e)=>e.Value=e.ListItem is 0?UiText.Get("common.close"):UiText.Format("display.minutes",e.ListItem);
        var fields=new TableLayoutPanel{Name="tab5-display-fields",ColumnCount=4,RowCount=3,Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
        for(int i=0;i<2;i++){
            fields.ColumnStyles.Add(new(SizeType.AutoSize));
            fields.ColumnStyles.Add(new(SizeType.Percent,50));
        }
        for(int i=0;i<3;i++)fields.RowStyles.Add(new(SizeType.AutoSize));
        void Field(int col,int row,string key,Control input){
            var label=UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new(col==0?0:22,0,10,0)},key);
            fields.Controls.Add(label,col,row);
            input.Margin=new(0,4,0,4);
            input.Anchor=AnchorStyles.Left|AnchorStyles.Right;
            fields.Controls.Add(input,col+1,row);
        }
        Field(0,0,"display.brightness_percent",_brightness);
        Field(2,0,"display.volume_percent",_volume);
        Field(0,1,"display.pages",_mode);
        Field(2,1,"display.screensaver",_saver);
        _alerts.Margin=_muted.Margin=new(0,5,0,10);
        fields.Controls.Add(_alerts,1,2);
        fields.Controls.Add(_muted,3,2);
        _body.Controls.Add(fields,0,1);

        var order=Bar(5);
        order.RowCount=2;
        order.RowStyles.Add(new(SizeType.AutoSize));
        order.Margin=new(0,6,0,8);
        _cycle.Font=SettingsWindow.SectionFont();
        _cycle.Anchor=AnchorStyles.Left;
        _cycle.Margin=Padding.Empty;
        order.Controls.Add(_cycle,0,1);
        order.Controls.Add(UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new(6,0,6,0)},"display.spacing"),1,1);
        _interval.Width=Math.Max(74,LogicalToDeviceUnits(65));
        _interval.Anchor=AnchorStyles.Left;
        _interval.Margin=new(0,0,10,0);
        order.Controls.Add(_interval,2,1);
        var up=UiText.Localize(new Button{Name="tab5-page-up",Margin=new(0,0,6,0)},"display.order_up");
        var down=UiText.Localize(new Button{Name="tab5-page-down",Margin=Padding.Empty},"display.order_down");
        order.Controls.Add(up,3,1);
        order.Controls.Add(down,4,1);
        // Give the checkbox its own line only when the localized row cannot fit.
        order.Layout+=(_,_)=>{
            int required=order.Controls.Cast<Control>().Sum(c=>
                (c.AutoSize?c.GetPreferredSize(Size.Empty).Width:c.Width)+c.Margin.Horizontal);
            bool wrap=required>order.DisplayRectangle.Width;
            if(order.GetRow(_cycle)==(wrap?0:1))return;
            order.SuspendLayout();
            order.SetRow(_cycle,wrap?0:1);
            order.SetColumnSpan(_cycle,wrap?order.ColumnCount:1);
            order.ResumeLayout(false);
        };
        _body.Controls.Add(order,0,2);
        _pages.Columns.Add(UiText.Get("display.cycle_pages"),300);
        _pages.Dock=DockStyle.Fill;
        _pages.Margin=Padding.Empty;
        _pages.TabIndex=2;
        _body.Controls.Add(_pages,0,3);
        void UpdateOrder(){
            int index=_pages.SelectedIndices.Count==1?_pages.SelectedIndices[0]:-1;
            up.Enabled=index>0;
            down.Enabled=index>=0&&index<_pages.Items.Count-1;
        }
        void Move(int step){
            if(_pages.SelectedIndices.Count!=1)return;
            int from=_pages.SelectedIndices[0],to=from+step;
            if(to<0||to>=_pages.Items.Count)return;
            var item=_pages.Items[from];
            _pages.Items.RemoveAt(from);
            _pages.Items.Insert(to,item);
            item.Selected=true;
            item.Focused=true;
            UpdateOrder();
        }
        _pages.SelectedIndexChanged+=(_,_)=>UpdateOrder();
        up.Click+=(_,_)=>Move(-1);
        down.Click+=(_,_)=>Move(1);
        UpdateOrder();

        var footer=Bar(3);
        footer.TabIndex=1;
        footer.Margin=new(0,14,SystemInformation.VerticalScrollBarWidth,0);
        _status.Anchor=AnchorStyles.Left;
        _status.ForeColor=SettingsWindow.Muted;
        _status.Margin=new(0,0,8,0);
        _read.Margin=new(0,0,8,0);
        _save.Margin=Padding.Empty;
        SettingsWindow.StyleButton(_save,true);
        SettingsWindow.StyleButton(_read);
        footer.Controls.Add(_status,0,0);
        footer.Controls.Add(_read,1,0);
        footer.Controls.Add(_save,2,0);
        root.Controls.Add(footer,0,2);
        footer.Layout+=(_,_)=>{
            int width=Math.Max(1,_read.Left-_status.Margin.Horizontal);
            if(width!=_status.MaximumSize.Width)_status.MaximumSize=new(width,0);
        };
        _read.Click+=async(_,_)=>await ExchangeAsync(false);_save.Click+=async(_,_)=>await ExchangeAsync(true);
        _cycle.CheckedChanged+=(_,_)=>{if(_cycle.Checked)_mode.SelectedIndex=0;};_mode.SelectedIndexChanged+=(_,_)=>{if(_mode.SelectedIndex>0)_cycle.Checked=false;};
        _fitPages=SettingsWindow.BindListContentHeight(_pages,()=>8,height=>{
            var style=_body.RowStyles[3];int rowHeight=height+_pages.Margin.Vertical;
            if(style.SizeType!=SizeType.Absolute||style.Height!=rowHeight){style.SizeType=SizeType.Absolute;style.Height=rowHeight;_body.PerformLayout();}
        },fitColumn:true);
        SettingsWindow.FitScrollTable(viewport,_body);
        UiText.Bind(_interval,c=>c.Relabel(),"options");UiText.Bind(_saver,c=>c.Relabel(),"options");
        UiText.Bind(this,form=>{foreach(ListViewItem item in form._pages.Items)item.Text=UiText.Get("display.tab5."+(int)item.Tag!);},"pages");Shown+=async(_,_)=>{_fitPages();await ExchangeAsync(false);};FormClosing+=(_,e)=>{if(_busy){e.Cancel=true;UiText.SetText(_status,"display.wait_close");}};FormClosed+=(_,_)=>_stop.Cancel();SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,viewport,()=>_body.Height);_save.Enabled=false;
        Shown+=(_,_)=>{if(_brightness.CanFocus)_brightness.Focus();};
    }
    private static TableLayoutPanel Bar(int columns=2){
        var bar=new TableLayoutPanel{ColumnCount=columns,RowCount=1,AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
        bar.RowStyles.Add(new(SizeType.AutoSize));
        bar.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=1;i<columns;i++)bar.ColumnStyles.Add(new(SizeType.AutoSize));
        return bar;
    }
    private async Task ExchangeAsync(bool save) {
        if(_busy)return;
        try {
            Tab5DisplaySettings? desired=null;
            if(save){if(_loaded is null)return;var enabled=new int[8];foreach(ListViewItem item in _pages.Items)enabled[(int)item.Tag!]=item.Checked?1:0;
                desired=_loaded with {Brightness=(int)_brightness.Value,Volume=(int)_volume.Value,Muted=_muted.Checked,Selected=_mode.SelectedIndex-1,Cycle=_cycle.Checked,Interval=(int)_interval.SelectedItem!,SaverMinutes=(int)_saver.SelectedItem!,Alerts=_alerts.Checked,Enabled=enabled,Order=_pages.Items.Cast<ListViewItem>().Select(i=>(int)i.Tag!).ToArray()};desired.Validate();}
            _busy=true;_body.Enabled=false;_read.Enabled=_save.Enabled=false;UiText.SetText(_status,save?"display.wait_device":"display.reading");
            var result=await _exchange(desired,_stop.Token);if(IsDisposed)return;LoadSettings(result);
            UiText.SetText(_status,save?"display.saved_device":"display.read_done");
        }catch(OperationCanceledException){}catch(Exception ex){_loaded=null;if(!IsDisposed)UiText.SetRawText(_status,ex.Message);}
        finally{_busy=false;if(!IsDisposed){_body.Enabled=true;_read.Enabled=true;_save.Enabled=_loaded is not null;}}
    }
    private void LoadSettings(Tab5DisplaySettings value) {
        value.Validate();_loaded=value;_brightness.Value=value.Brightness;_volume.Value=value.Volume;_muted.Checked=value.Muted;_mode.SelectedIndex=value.Selected+1;_cycle.Checked=value.Cycle;_interval.SelectedItem=value.Interval;_saver.SelectedItem=value.SaverMinutes;_alerts.Checked=value.Alerts;
        _pages.Items.Clear();foreach(int index in value.Order)_pages.Items.Add(new ListViewItem(UiText.Get("display.tab5."+index)){Tag=index,Checked=value.Enabled[index]==1});
        _fitPages();UnsavedChanges.MarkSaved(this);
    }
    protected override void Dispose(bool disposing){if(disposing&&!_disposed){_disposed=true;_stop.Cancel();_stop.Dispose();}base.Dispose(disposing);}
}
