namespace AIBotBridge;

internal sealed class Tab5ConnectionForm : Form
{
    private readonly CancellationTokenSource _stop=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=1000};
    private bool _resourcesDisposed;
    private readonly TabControl _tabs;
    private readonly TabPage[] _connectionPages;
    private readonly TabPage _upgradePage;
    internal void SelectTools(bool upgrade) {
        if(_tabs.TabPages.Count!=0 && _tabs.TabPages.Contains(_upgradePage)==upgrade)return;
        _tabs.SuspendLayout();
        _tabs.TabPages.Clear();
        if(upgrade)_tabs.TabPages.Add(_upgradePage);
        else _tabs.TabPages.AddRange(_connectionPages);
        _tabs.SelectedIndex=0;
        _tabs.ResumeLayout(true);
    }
    internal Tab5ConnectionForm(Tab5Service service,bool loadNetworks=true,bool showUpgrade=false,Func<IReadOnlyList<FlashUsbDevice>>? discover=null,bool watch=true,Func<CancellationToken,Task<Tab5Service.SavedWifiNetwork[]>>? readNetworks=null)
    {
        discover ??= FlashDeviceDiscovery.Read;readNetworks ??= service.ReadWifiNetworksAsync;
        SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=SettingsWindow.BodyFont();UiText.SetText(this,"tab5.connection.title");
        ClientSize=new Size(640,530);MinimumSize=new Size(560,520);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.White;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=3};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(layout);
        var state=new Label{Name="connection-summary",AutoSize=true,Dock=DockStyle.Fill,Text=service.ConnectionSummary,Padding=new Padding(12),BackColor=Color.White,Margin=new Padding(0,0,0,12)};
        layout.Controls.Add(state,0,0);
        var tabs=new TabControl{Name="connection-tabs",Dock=DockStyle.Fill,Padding=new Point(12,6),Margin=Padding.Empty};layout.Controls.Add(tabs,0,1);
        Panel Page(string key,bool content=false) {
            var tab=UiText.Localize(new TabPage{BackColor=Color.White,Padding=new Padding(4)},key);tabs.TabPages.Add(tab);
            Panel panel=key=="tab5.connection.wifi"?new WifiPage{Dock=DockStyle.Fill,Padding=new Padding(10)}:content?new ContentPage{Dock=DockStyle.Fill,Padding=new Padding(10)}:
                new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(10)};
            tab.Controls.Add(panel);if(panel is FlowLayoutPanel flow&&panel is not WifiPage)SettingsWindow.FitFlow(flow);return panel;
        }
        var network=Page("tab5.connection.wifi");var usb=Page("tab5.connection.usb");var upgrade=Page("tab5.connection.upgrade",true);
        var benchmark=Page("tab5.connection.benchmark",true);
        _tabs=tabs;_upgradePage=(TabPage)upgrade.Parent!;
        _connectionPages=[(TabPage)network.Parent!,(TabPage)usb.Parent!,(TabPage)benchmark.Parent!];
        SelectTools(showUpgrade);
        var benchmarkMode=new UiTextComboBox{Name="benchmark-mode",DropDownStyle=ComboBoxStyle.DropDownList,Width=150};
        UiText.Options(benchmarkMode,"tab5.benchmark.gallery","tab5.benchmark.transport");UiText.FitOptions(benchmarkMode);benchmarkMode.SelectedIndex=0;
        var benchmarkStart=UiText.Localize(new Button{Text=""},"tab5.benchmark.start");var benchmarkStop=UiText.Localize(new Button{Text="",Enabled=false},"tab5.benchmark.stop");
        var benchmarkActions=Buttons(benchmarkStart,benchmarkStop);benchmarkActions.Controls.Add(benchmarkMode);benchmarkActions.Controls.SetChildIndex(benchmarkMode,0);
        StyleCompactButton(benchmarkStart,true);benchmark.Controls.Add(benchmarkActions);
        var benchmarkHint=Note("");benchmark.Controls.Add(benchmarkHint);
        void UpdateBenchmarkHint()=>UiText.SetText(benchmarkHint,benchmarkMode.SelectedIndex==0?"tab5.benchmark.gallery_hint":"tab5.benchmark.transport_hint");
        benchmarkMode.SelectedIndexChanged+=(_,_)=>UpdateBenchmarkHint();UpdateBenchmarkHint();
        string benchmarkValue=service.BenchmarkDiagnostic;bool benchmarkExpanded=false;
        var benchmarkDetailsLink=UiText.Localize(new LinkLabel{Text="",AutoSize=true,Margin=new Padding(0,8,0,6)},"tab5.benchmark.details");benchmark.Controls.Add(benchmarkDetailsLink);
        var benchmarkResult=new TextBox{Name="benchmark-result",Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Color.White,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Text=Tab5Service.FormatBenchmarkOverview(benchmarkValue,true)};benchmark.Controls.Add(benchmarkResult);
        void RenderBenchmark()=>UiText.SetRawText(benchmarkResult,benchmarkExpanded?Tab5Service.FormatBenchmark(benchmarkValue,true):Tab5Service.FormatBenchmarkOverview(benchmarkValue,true));
        UiText.Bind(benchmarkResult,_=>RenderBenchmark(),"benchmark-display");
        benchmarkDetailsLink.LinkClicked+=(_,_)=>{benchmarkExpanded=!benchmarkExpanded;UiText.SetText(benchmarkDetailsLink,benchmarkExpanded?"tab5.benchmark.collapse":"tab5.benchmark.details");RenderBenchmark();};
        CancellationTokenSource? benchmarkCancel=null;
        benchmarkStop.Click+=(_,_)=>benchmarkCancel?.Cancel();
        async Task RunBenchmark() {
            benchmarkStart.Enabled=false;benchmarkStop.Enabled=true;benchmarkCancel=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            benchmarkMode.Enabled=false;benchmarkValue="running;starting";RenderBenchmark();
            try {
                void Progress(string value){if(!IsDisposed){benchmarkValue=value;RenderBenchmark();}}
                string value=benchmarkMode.SelectedIndex==0?await service.GalleryBenchmarkAsync(Progress,benchmarkCancel.Token):await service.BenchmarkAsync(Progress,benchmarkCancel.Token);
                Progress(value);
            }
            catch(OperationCanceledException){if(!IsDisposed){benchmarkValue="cancelled";RenderBenchmark();}}
            catch(Exception ex){if(!IsDisposed){benchmarkValue=ex.Message;RenderBenchmark();}}
            finally{benchmarkCancel.Dispose();benchmarkCancel=null;if(!IsDisposed){benchmarkStart.Enabled=true;benchmarkStop.Enabled=false;benchmarkMode.Enabled=true;}}
        }
        benchmarkStart.Click+=async(_,_)=>await RunBenchmark();
        var result=new Label{AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,8,0,0),MinimumSize=new Size(0,30),Text="",ForeColor=Color.FromArgb(64,83,101)};
        layout.Controls.Add(result,0,2);
        network.Controls.Add(Heading("tab5.wifi.saved"));
        var saved=new ListView{Name="connection-saved-networks",View=View.Details,FullRowSelect=true,MultiSelect=false,HideSelection=false,Height=118,Margin=new Padding(0,6,0,4)};
        foreach(string key in new[]{"tab5.wifi.ssid","tab5.wifi.label","tab5.wifi.state"}){var column=saved.Columns.Add("");UiText.Column(column,key);}
        saved.SizeChanged+=(_,_)=>{int width=Math.Max(100,saved.ClientSize.Width-24);saved.Columns[0].Width=width*45/100;saved.Columns[1].Width=width*35/100;saved.Columns[2].Width=width-width*45/100-width*35/100;};network.Controls.Add(saved);
        var refreshWifi=UiText.Localize(new Button{Text=""},"tab5.wifi.refresh");var addWifi=UiText.Localize(new Button{Text=""},"tab5.wifi.add");var forget=UiText.Localize(new Button{Text="",Enabled=false},"tab5.wifi.forget");network.Controls.Add(Buttons(refreshWifi,addWifi,forget));
        var fields=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=3,Margin=new Padding(0,4,0,4)};
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));network.Controls.Add(fields);
        TextBox Field(string caption,string placeholder,int row,bool secret=false) {
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            fields.Controls.Add(UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,6,12,6)},caption),0,row);
            var input=new TextBox{Name=caption,UseSystemPasswordChar=secret,Dock=DockStyle.Fill,Margin=new Padding(0,4,0,4)};UiText.BindPlaceholder(input,placeholder);UiText.Bind(input,c=>c.AccessibleName=UiText.Get(caption),"accessibility");fields.Controls.Add(input,1,row);return input;
        }
        var ssid=Field("tab5.wifi.ssid","tab5.wifi.network",0);var wifiLabel=Field("tab5.wifi.label","tab5.wifi.optional",1);var password=Field("tab5.wifi.password","tab5.wifi.password_hint",2,true);
        var wifi=UiText.Localize(new Button{Name="wifi-save-connect",Text=""},"tab5.wifi.save_connect");var saveLabel=UiText.Localize(new Button{Name="wifi-save-label",Text=""},"tab5.wifi.save_label");network.Controls.Add(Buttons(wifi,saveLabel));StyleCompactButton(wifi,true);
        usb.Controls.Add(Heading("tab5.connection.usb"));
        var ports=new ComboBox{Name="connection-ports",DropDownStyle=ComboBoxStyle.DropDownList,DisplayMember="Name",Margin=new Padding(0,8,0,8)};usb.Controls.Add(ports);
        var refresh=UiText.Localize(new Button{Text=""},"tab5.connection.refresh_ports");var pair=UiText.Localize(new Button{Text=""},"tab5.connection.pair");usb.Controls.Add(Buttons(refresh,pair));
        usb.Controls.Add(NoteKey("tab5.connection.first_hint"));
        var firstInstall=UiText.Localize(new Button{Text=""},"tab5.connection.first_install");usb.Controls.Add(Buttons(firstInstall));
        firstInstall.Click+=(_,_)=> {
            using var installer=new FirstInstallForm(HardwareKind.Tab5,service,returnToAdd:false);UiText.Bind(installer,f=>f.Text=Text+" · "+UiText.Get("tab5.connection.install_title"));
            if(installer.ShowDialog(this)==DialogResult.OK){tabs.SelectedIndex=1;RefreshPorts();UiText.SetText(result,"tab5.connection.install_verified");}
        };
        void RefreshPorts() {
            var selected=(ports.SelectedItem as FlashUsbDevice)?.Port;
            ports.DataSource=discover().Where(d=>d.Identity.Contains("VID_303A",StringComparison.OrdinalIgnoreCase)).ToArray();
            for(int i=0;i<ports.Items.Count;i++)if(ports.Items[i] is FlashUsbDevice device&&device.Port==selected)ports.SelectedIndex=i;
        }
        refresh.Click+=(_,_)=>RefreshPorts();
        var otaStatus=new Tab5UpgradeStatusView();upgrade.Controls.Add(otaStatus);
        var offerOta=UiText.Localize(new Button{Text=""},"tab5.upgrade.pick");var cancelOta=UiText.Localize(new Button{Name="ota-stop",Text=""},"tab5.upgrade.cancel");var startOta=UiText.Localize(new Button{Text=""},"tab5.upgrade.start");upgrade.Controls.Add(Buttons(startOta,offerOta,cancelOta));StyleCompactButton(startOta,true);
        var bootRow=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,8,0,8)};
        bootRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bootRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var bootState=new Label{AutoSize=true,Anchor=AnchorStyles.Left,ForeColor=SettingsWindow.Muted,Margin=new Padding(0,4,8,4)};
        var verifyOta=UiText.Localize(new Button{Text="",Anchor=AnchorStyles.Right,Margin=Padding.Empty},"tab5.upgrade.verify");StyleCompactButton(verifyOta);bootRow.Controls.Add(bootState,0,0);bootRow.Controls.Add(verifyOta,1,0);upgrade.Controls.Add(bootRow);
        bool verifying=false,otaResult=false,otaFailed=false;
        var releaseNotes=new Tab5ReleaseNotes{Dock=DockStyle.Fill};upgrade.Controls.Add(releaseNotes);
        verifyOta.Click+=async(_,_)=>{verifying=true;otaFailed=false;verifyOta.Enabled=false;UiText.SetText(bootState,"tab5.upgrade.verifying");try{await service.VerifyUpgradeAsync(_stop.Token);if(!IsDisposed){UiText.SetRawText(result,"");otaResult=false;}}catch(OperationCanceledException){}catch(Exception ex){if(!IsDisposed){UiText.SetRawText(result,ex.Message);otaResult=otaFailed=true;}}finally{verifying=false;if(!IsDisposed)UpdateOffer();}};
        void UpdateOffer() {
            var presentation=service.UpgradeStatusText;otaStatus.SetStatus(presentation);
            if(otaResult&&!otaFailed&&presentation.State is "设备已运行" or "已核验" or "等待校验" or "等待核验" or "正在核验" or "核验未通过" or "正在停止" or "已停止"){UiText.SetRawText(result,"");otaResult=false;}
            bool autoBootPending=service.AutoBootPending;
            startOta.Enabled=service.CanStartOta;offerOta.Enabled=service.CanSelectOta;
            UiText.SetText(startOta,service.SameOtaVersion?"tab5.upgrade.reinstall":"tab5.upgrade.start");
            if(!verifying)UiText.SetText(bootState,service.UpgradeBootPresentation);
            verifyOta.Enabled=!autoBootPending&&!verifying&&service.CanVerifyUpgrade;
            bootRow.Visible=service.HasOta;
            releaseNotes.Visible=service.HasOta;
            UiText.SetText(cancelOta,presentation.State=="正在停止"?"tab5.upgrade.stopping":service.OtaStarted?"tab5.upgrade.stop":"tab5.upgrade.cancel");
            cancelOta.Enabled=service.CanStopOta||(!service.OtaStarted&&service.HasOta&&!service.Busy);releaseNotes.SetNotes(service.OtaNotes);
        }
        void UpdateConnection() {
            var text=service.ConnectionSummary;
            UiText.SetText(state,service.ConnectionPresentation);
            state.AccessibleDescription=text;
        }
        tabs.SelectedIndexChanged+=(_,_)=>UpdateConnection();UpdateConnection();
        UpdateOffer();
        startOta.Click+=async(_,_)=> {
            if(service.SameOtaVersion&&MessageBox.Show(this,UiText.Get("tab5.upgrade.reinstall_body"), UiText.Get("tab5.upgrade.reinstall_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
            startOta.Enabled=false;otaResult=true;otaFailed=false;UiText.SetText(result,"tab5.upgrade.preparing");
            try {await service.StartOtaAsync(_stop.Token);if(!IsDisposed)UiText.SetRawText(result,service.RemoteOtaStatus);}
            catch(OperationCanceledException){}
            catch(Exception ex) when(ex is IOException or InvalidOperationException){if(!IsDisposed){UiText.SetRawText(result,ex.Message);otaFailed=true;}}
            finally{if(!IsDisposed)UpdateOffer();}
        };
        offerOta.Click+=(_,_)=> {
            using var pick=new OpenFileDialog{Title=UiText.Get("tab5.upgrade.pick_title"),Filter=UiText.Get("tab5.upgrade.pick_filter"),CheckFileExists=true};
            if(pick.ShowDialog(this)!=DialogResult.OK)return;
            try{
                var candidate=Tab5OtaPackage.Load(pick.FileName);
                if(MessageBox.Show(this,UiText.Format("tab5.upgrade.confirm_body",candidate.Version,candidate.Image.Length.ToString("N0",System.Globalization.CultureInfo.InvariantCulture),candidate.Sha256,candidate.Notes), UiText.Get("tab5.upgrade.confirm"),MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
                service.OfferOta(candidate);otaFailed=otaResult=false;UpdateOffer();UiText.SetText(result,"tab5.upgrade.offered");
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException){UiText.SetRawText(result,ex.Message);}
        };
        cancelOta.Click+=(_,_)=>{try{if(service.OtaStarted)service.StopOta();else service.CancelOta();UiText.SetRawText(result,"");otaResult=otaFailed=false;UpdateOffer();}catch(InvalidOperationException ex){UiText.SetRawText(result,ex.Message);}};
        bool busy=false,loading=false;
        FormClosing+=(_,e)=>{
            if(busy||verifying||service.Busy||benchmarkCancel is not null) {
                e.Cancel=true;UiText.SetText(result,"tab5.connection.close_busy");
            }
        };
        Tab5Service.SavedWifiNetwork? Selected()=>saved.SelectedItems.Count==1?saved.SelectedItems[0].Tag as Tab5Service.SavedWifiNetwork:null;
        void FillSelection() {
            var selected=Selected();forget.Enabled=!busy&&selected is not null;
            if(loading||selected is null)return;
            ssid.Text=selected.Ssid;ssid.ReadOnly=true;wifiLabel.Text=selected.Label;password.Clear();UiText.SetRawText(result,"");
        }
        saved.SelectedIndexChanged+=(_,_)=>FillSelection();
        UiText.Bind(saved,list=>{foreach(ListViewItem item in list.Items)if(item.Tag is Tab5Service.SavedWifiNetwork row)item.SubItems[2].Text=row.Connected?UiText.Get("tab5.wifi.connected"):row.Selected?UiText.Get("tab5.wifi.selected"):"";},"network-states");
        async Task RefreshNetworks() {
            var rows=await readNetworks(_stop.Token);if(IsDisposed||_resourcesDisposed)return;
            var selected=Selected()?.Ssid;loading=true;saved.BeginUpdate();
            try {
                saved.Items.Clear();
                foreach(var row in rows) {
                    var item=new ListViewItem(new[]{row.Ssid,row.Label,row.Connected?UiText.Get("tab5.connection.online"):row.Selected?UiText.Get("tab5.wifi.selected"):""}){Tag=row};saved.Items.Add(item);
                    if(row.Ssid==selected)item.Selected=true;
                }
            }finally{saved.EndUpdate();loading=false;}
            forget.Enabled=Selected() is not null;
            if(rows.Length==0)UiText.SetText(result,"tab5.wifi.empty");
        }
        async Task Run(Func<Task> action,UiText.Value? done,bool quiet=false) {
            if(busy)return;busy=true;
            pair.Enabled=wifi.Enabled=refresh.Enabled=saveLabel.Enabled=refreshWifi.Enabled=forget.Enabled=addWifi.Enabled=saved.Enabled=fields.Enabled=false;if(!quiet)UiText.SetText(result,"tab5.connection.working");
            try{await action();if(!IsDisposed&&!_resourcesDisposed&&!quiet){if(done is null)UiText.SetRawText(result,"");else UiText.SetText(result,done);}}
            catch(OperationCanceledException){}
            catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or ArgumentException or System.Security.Cryptography.CryptographicException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or KeyNotFoundException){if(!IsDisposed&&!_resourcesDisposed)UiText.SetRawText(result,ex.Message);}
            finally{busy=false;if(!IsDisposed&&!_resourcesDisposed){pair.Enabled=wifi.Enabled=refresh.Enabled=saveLabel.Enabled=refreshWifi.Enabled=addWifi.Enabled=saved.Enabled=fields.Enabled=true;forget.Enabled=Selected() is not null;}}
        }
        refreshWifi.Click+=async(_,_)=>await Run(RefreshNetworks,null);
        addWifi.Click+=(_,_)=>{saved.SelectedItems.Clear();ssid.ReadOnly=false;ssid.Clear();wifiLabel.Clear();password.Clear();ssid.Focus();UiText.SetRawText(result,"");};
        forget.Click+=async(_,_)=> {
            var selected=Selected();if(selected is null)return;
            string warning=selected.Connected?UiText.Get("tab5.wifi.forget_warning"):"";
            if(MessageBox.Show(this,UiText.Format("tab5.wifi.delete_body",selected.Ssid,warning),UiText.Get("tab5.wifi.delete_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
            await Run(async()=>{await service.ForgetWifiAsync(selected.Ssid,_stop.Token);await RefreshNetworks();ssid.ReadOnly=false;ssid.Clear();wifiLabel.Clear();password.Clear();},UiText.Message("tab5.wifi.deleted"));
        };
        pair.Click+=async(_,_)=>{if(ports.SelectedItem is FlashUsbDevice device)await Run(async()=>{await service.PairUsbAsync(device,_stop.Token);await RefreshNetworks();},UiText.Message("tab5.connection.paired"));else UiText.SetText(result,"tab5.connection.connect_usb");};
        wifi.Click+=async(_,_)=> {
            if(password.Text.Length==0&&MessageBox.Show(this,UiText.Get("tab5.wifi.empty_password"),UiText.Get("tab5.wifi.empty_password_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            await Run(async()=>{await service.ConfigureWifiAsync(ssid.Text,password.Text,_stop.Token,wifiLabel.Text.Trim());password.Clear();await RefreshNetworks();},UiText.Message("tab5.wifi.connecting"));
        };
        saveLabel.Click+=async(_,_)=>await Run(async()=>{await service.ConfigureWifiLabelAsync(ssid.Text,wifiLabel.Text.Trim(),_stop.Token);await RefreshNetworks();},UiText.Message("tab5.wifi.label_saved"));
        long nextRefresh=Environment.TickCount64+10000;
        _timer.Tick+=async(_,_)=> {
            UpdateConnection();
            UpdateOffer();
            benchmarkStart.Enabled=benchmarkCancel is null&&!service.Busy&&service.DeviceView.Usb=="已连接";
            if(loadNetworks&&!busy&&!fields.ContainsFocus&&tabs.SelectedTab==network.Parent&&Environment.TickCount64>=nextRefresh){nextRefresh=Environment.TickCount64+10000;await Run(RefreshNetworks,null,true);}
        };
        if(loadNetworks)Shown+=async(_,_)=>{if(tabs.SelectedTab==network.Parent)await Run(RefreshNetworks,null);};
        if(watch)_timer.Start();RefreshPorts();SettingsWindow.FitScreen(this);ResumeLayout(true);
    }
    // FlowLayoutPanel's implicit scroll extent can omit the bottom of a nested
    // auto-sized action row when both scrollbars appear after DPI scaling.
    private sealed class WifiPage : FlowLayoutPanel {
        private bool _arranging,_queued;
        internal WifiPage(){Name="connection-wifi-viewport";FlowDirection=FlowDirection.TopDown;WrapContents=false;AutoScroll=true;}
        protected override void OnLayout(LayoutEventArgs e) {
            if(_arranging){base.OnLayout(e);return;}_arranging=true;
            try {
                base.OnLayout(e);
                int clientWidth=ClientSize.Width;
                int width=Math.Max(1,clientWidth-Padding.Horizontal);
                foreach(Control child in Controls) {
                    int available=Math.Max(1,width-child.Margin.Horizontal);
                    if(child is Label label)label.MaximumSize=new(available,0);
                    else if(child is TableLayoutPanel or FlowLayoutPanel) {
                        child.MinimumSize=new(available,0);child.MaximumSize=new(available,0);child.Width=available;
                    } else if(child is not Button)child.Width=available;
                }
                base.OnLayout(e);
                int bottom=Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom-AutoScrollPosition.Y+c.Margin.Bottom).DefaultIfEmpty(Padding.Top).Max()+Padding.Bottom;
                var extent=new Size(0,bottom);
                if(AutoScrollMinSize!=extent)AutoScrollMinSize=extent;
                if(ClientSize.Width!=clientWidth&&IsHandleCreated&&!_queued) {
                    _queued=true;BeginInvoke((Action)(()=>{_queued=false;if(!IsDisposed)PerformLayout();}));
                }
            }finally{_arranging=false;}
        }
    }
    // Keep the actions visible while notes/results scroll inside their own row.
    private sealed class ContentPage : TableLayoutPanel {
        private bool _arranging;
        internal ContentPage(){ColumnCount=1;ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));}
        protected override void OnControlAdded(ControlEventArgs e) {
            int row=Controls.Count-1;RowCount=Controls.Count;SetCellPosition(e.Control!,new(0,row));
            RowStyles.Add(new RowStyle(e.Control!.Dock==DockStyle.Fill?SizeType.Percent:SizeType.AutoSize,e.Control.Dock==DockStyle.Fill?100:0));
            if(e.Control.Dock!=DockStyle.Fill)e.Control.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            base.OnControlAdded(e);
        }
        protected override void OnLayout(LayoutEventArgs e) {
            if(_arranging){base.OnLayout(e);return;}_arranging=true;
            try {
                int width=Math.Max(80,ClientSize.Width-Padding.Horizontal);
                foreach(Control child in Controls) {
                    int available=Math.Max(1,width-child.Margin.Horizontal);
                    if(child is Label label)label.MaximumSize=new(available,0);
                    if(child is FlowLayoutPanel)child.MaximumSize=new(available,0);
                }
                base.OnLayout(e);
            }finally{_arranging=false;}
        }
    }
    private static Label Note(string text)=>new(){Text=text,AutoSize=true,ForeColor=Color.FromArgb(86,102,117),Margin=new Padding(0,4,0,8)};
    private static Label NoteKey(string key)=>UiText.Localize(Note(""),key);
    private static Label Heading(string key)=>UiText.Localize(new Label{AutoSize=true,Font=SettingsWindow.SectionFont(),Margin=new Padding(0,8,0,4)},key);
    private static FlowLayoutPanel Buttons(params Button[] buttons) {
        var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=new Padding(0,2,0,2)};
        foreach(var button in buttons){StyleCompactButton(button);button.Margin=new Padding(0,0,6,2);row.Controls.Add(button);}return row;
    }
    private static void StyleCompactButton(Button button,bool primary=false) {
        SettingsWindow.StyleButton(button,primary);
    }
    protected override void Dispose(bool disposing) {
        if(disposing&&!_resourcesDisposed) {
            _resourcesDisposed=true;_timer.Stop();_stop.Cancel();_timer.Dispose();_stop.Dispose();
            // Only attached pages are disposed by the TabControl.
            foreach(var page in _connectionPages.Append(_upgradePage))if(page.Parent is null)page.Dispose();
        }
        base.Dispose(disposing);
    }
}
