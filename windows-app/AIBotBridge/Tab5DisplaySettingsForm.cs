namespace AIBotBridge;
internal sealed class Tab5DisplaySettingsForm : Form
{
    private readonly CancellationTokenSource _stop=new();
    private readonly Func<Tab5DisplaySettings?,CancellationToken,Task<Tab5DisplaySettings>> _exchange;
    private Tab5DisplaySettings? _loaded;
    private readonly NumericUpDown _brightness=Number(10,100),_volume=Number(0,100);
    private readonly UiTextComboBox _interval=Options([10,15,30,60]),_saver=Options([0,1,5,10,30,60]);
    private readonly CheckBox _muted=UiText.Localize(new CheckBox(){Text="",AutoSize=true},"display.muted"),_cycle=UiText.Localize(new CheckBox(){Text="",AutoSize=true},"display.cycle"),_alerts=UiText.Localize(new CheckBox(){Text="",AutoSize=true},"display.alerts");
    private readonly UiTextComboBox _mode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=190};
    private readonly ListView _pages=new(){Name="tab5-display-pages",View=View.Details,CheckBoxes=true,FullRowSelect=true,MultiSelect=false,HideSelection=false,HeaderStyle=ColumnHeaderStyle.None,Height=200,Width=400};
    private readonly Label _status=new(){AutoSize=true,MaximumSize=new(460,0)};
    private readonly Button _read=UiText.Localize(new Button(){Text="",AutoSize=true},"display.read"),_save=UiText.Localize(new Button(){Text="",AutoSize=true},"display.save_device");
    private readonly TableLayoutPanel _body=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=7,Padding=Padding.Empty};
    private bool _busy,_disposed;
    private readonly Action _fitPages;
    private static UiTextComboBox Options(int[] values){var box=new UiTextComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=105,FormattingEnabled=true};foreach(int value in values)box.Items.Add(value);return box;}
    private static NumericUpDown Number(int min,int max)=>new(){Minimum=min,Maximum=max,Width=82};
    internal Tab5DisplaySettingsForm(Func<Tab5DisplaySettings?,CancellationToken,Task<Tab5DisplaySettings>> exchange) {
        _exchange=exchange;UiText.SetText(this,"display.tab5_window");Font=SettingsWindow.BodyFont();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new(96,96);ClientSize=new(560,610);MinimumSize=new(530,620);
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new(24)};root.ColumnStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(root);var viewport=new Panel{Name="tab5-display-scroll",Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty};root.Controls.Add(viewport,0,0);viewport.Controls.Add(_body);
        _body.ColumnStyles.Add(new(SizeType.AutoSize));_body.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<7;i++)_body.RowStyles.Add(new(SizeType.AutoSize));
        // The overview model mask is stored on the TAB5 itself, not in the
        // desktop display settings protocol. Point to the real device picker
        // without inventing an editable host preference or changing polling.
        var overviewHint=UiText.Localize(new Label{Name="tab5-overview-hint",AutoSize=false,Dock=DockStyle.Fill,
            AutoEllipsis=false,UseMnemonic=false,ForeColor=SettingsWindow.Muted,Margin=new Padding(0,0,0,10)},"antigravity_quota.tab5_overview_hint");
        _body.Controls.Add(overviewHint,0,0);_body.SetColumnSpan(overviewHint,2);
        _body.RowStyles[0].SizeType=SizeType.Absolute;_body.RowStyles[0].Height=64;
        bool fittingHint=false;
        void FitHint(){
            if(fittingHint||overviewHint.IsDisposed||_body.ClientSize.Width<100)return;
            fittingHint=true;
            try{
                int width=Math.Max(1,_body.ClientSize.Width-_body.Padding.Horizontal-overviewHint.Margin.Horizontal);
                using var graphics=overviewHint.IsHandleCreated?overviewHint.CreateGraphics():null;
                var flags=TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix;
                int measured=(graphics is null?TextRenderer.MeasureText(overviewHint.Text,overviewHint.Font,new Size(width,int.MaxValue),flags):
                    TextRenderer.MeasureText(graphics,overviewHint.Text,overviewHint.Font,new Size(width,int.MaxValue),flags)).Height;
                int height=measured+overviewHint.Margin.Vertical+Math.Max(2,overviewHint.LogicalToDeviceUnits(4));
                if(_body.RowStyles[0].Height!=height){_body.RowStyles[0].Height=height;_body.PerformLayout();}
            }finally{fittingHint=false;}
        }
        _body.SizeChanged+=(_,_)=>FitHint();overviewHint.TextChanged+=(_,_)=>FitHint();overviewHint.FontChanged+=(_,_)=>FitHint();
        overviewHint.DpiChangedAfterParent+=(_,_)=>FitHint();overviewHint.HandleCreated+=(_,_)=>FitHint();
        void Row(int index,string title,params Control[] controls){var row=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true,Margin=new(0,2,0,2)};row.Controls.AddRange(controls);_body.Controls.Add(UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new(0,4,12,4)},title),0,index);_body.Controls.Add(row,1,index);}
        Row(1,"display.brightness_percent",_brightness);Row(2,"display.volume_percent",_volume,_muted);
        UiText.Options(_mode,"display.auto","display.tab5.0","display.tab5.1","display.tab5.2","display.tab5.3","display.tab5.4","display.tab5.5","display.tab5.6","display.tab5.7");_mode.Width=150;Row(3,"display.pages",_mode,_cycle);
        _interval.Format+=(_,e)=>e.Value=UiText.Format("display.seconds",e.ListItem);_saver.Format+=(_,e)=>e.Value=e.ListItem is 0?UiText.Get("common.close"):UiText.Format("display.minutes",e.ListItem);
        Row(4,"display.spacing",_interval,UiText.Localize(new Label{Text="",AutoSize=true,Margin=new(12,8,3,0)},"display.screensaver"),_saver);Row(5,"display.alert",_alerts);
        _pages.Columns.Add(UiText.Get("display.cycle_pages"),300);_pages.Dock=DockStyle.Fill;
        var up=UiText.Localize(new Button{Text="",AutoSize=true},"display.up");var down=UiText.Localize(new Button{Text="",AutoSize=true},"display.down");
        void Move(int step){if(_pages.SelectedIndices.Count!=1)return;int from=_pages.SelectedIndices[0],to=from+step;if(to<0||to>=8)return;var item=_pages.Items[from];_pages.Items.RemoveAt(from);_pages.Items.Insert(to,item);item.Selected=true;}
        up.Click+=(_,_)=>Move(-1);down.Click+=(_,_)=>Move(1);
        var order=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};order.Controls.Add(UiText.Localize(new Label{Text="",AutoSize=true},"display.cycle_page"));order.Controls.AddRange([up,down]);_body.Controls.Add(order,0,6);_body.Controls.Add(_pages,1,6);
        var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new(0,12,0,0)};
        var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};SettingsWindow.StyleButton(_save,true);SettingsWindow.StyleButton(_read);buttons.Controls.AddRange([_save,_read]);footer.Controls.Add(buttons);footer.Controls.Add(_status);root.Controls.Add(footer,0,1);
        footer.SizeChanged+=(_,_)=>_status.MaximumSize=new(Math.Max(100,footer.ClientSize.Width-footer.Padding.Horizontal-8),0);
        _read.Click+=async(_,_)=>await ExchangeAsync(false);_save.Click+=async(_,_)=>await ExchangeAsync(true);
        _cycle.CheckedChanged+=(_,_)=>{if(_cycle.Checked)_mode.SelectedIndex=0;};_mode.SelectedIndexChanged+=(_,_)=>{if(_mode.SelectedIndex>0)_cycle.Checked=false;};
        SettingsWindow.AddTitleKey(root,"display.title");
        _fitPages=SettingsWindow.BindListContentHeight(_pages,()=>8,height=>{
            var style=_body.RowStyles[6];int rowHeight=Math.Max(height+_pages.Margin.Vertical,order.GetPreferredSize(Size.Empty).Height);
            if(style.SizeType!=SizeType.Absolute||style.Height!=rowHeight){style.SizeType=SizeType.Absolute;style.Height=rowHeight;_body.PerformLayout();}
        },fitColumn:true);
        SettingsWindow.FitScrollTable(viewport,_body);FitHint();
        UiText.Bind(_interval,c=>c.Relabel(),"options");UiText.Bind(_saver,c=>c.Relabel(),"options");
        UiText.Bind(this,form=>{foreach(ListViewItem item in form._pages.Items)item.Text=UiText.Get("display.tab5."+(int)item.Tag!);},"pages");Shown+=async(_,_)=>{FitHint();_fitPages();await ExchangeAsync(false);};FormClosing+=(_,e)=>{if(_busy){e.Cancel=true;UiText.SetText(_status,"display.wait_close");}};FormClosed+=(_,_)=>_stop.Cancel();SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,viewport,()=>_body.Height);_save.Enabled=false;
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
