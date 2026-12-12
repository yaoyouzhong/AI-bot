namespace AIBotBridge;

internal sealed record DeviceView(bool Online,string Status,string Connection,string Firmware,
    string? Usb=null,string? Wifi=null,string? Bluetooth=null,string? Transport=null,string? UpdateFirmware=null);

internal sealed class DeviceCenterForm : Form
{
    private readonly DeviceRegistryStore _store;
    private readonly Func<RegisteredDevice,DeviceView> _view;
    private readonly Action<string,string> _action;
    private readonly Func<RegisteredDevice,bool,Task> _change;
    private readonly Action _add;
    private readonly Action<string> _common;
    private readonly Func<string,bool> _setting;
    private readonly StartupSettingControl _startup;
    private DeviceActionButton? _updateCard;
    private int _availableUpdates;
    private readonly TabControl _pages=new(){Dock=DockStyle.Fill,Padding=new(18,9)};
    private readonly ListBox _list=new(){Dock=DockStyle.Fill,DisplayMember="Name",IntegralHeight=false,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=36};
    private readonly TableLayoutPanel _deviceLayout=new(){Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
    private readonly TableLayoutPanel _deviceSidebar=new(){Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8),BackColor=Color.FromArgb(243,246,249),Margin=new Padding(0,0,12,0)};
    private readonly FlowLayoutPanel _detail=Column(measuredCards:true);
    private readonly FlowLayoutPanel _accounts=Column();
    private readonly FlowLayoutPanel _bridge=Column(measuredCards:true);
    private readonly FlowLayoutPanel _legacy=Column();
    private readonly Label _state=new(){AutoSize=true};
    private readonly Label _firmware=new(){AutoSize=true,ForeColor=Color.DimGray};
    private readonly TableLayoutPanel _health=new(){AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,6)};
    private readonly Label _connection=new(){AutoSize=true,ForeColor=Color.DimGray};
    private readonly TableLayoutPanel _transport=new(){Name="connection-transports",ColumnCount=3,RowCount=2,Margin=new Padding(0,8,0,12)};
    private readonly TransportStatusLabel[] _transportLabels=[new(0),new(1),new(2)];
    private readonly Label[] _transportTitles=[new(),new(),new()];
    private readonly ToolTip _transportTips=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=1500};
    private readonly List<(Button Button,string Action)> _actions=[];
    private readonly ContextMenuStrip _manage=new();
    private readonly Button _addButton;
    private bool _reloading,_fittingBridgeSpacing;
    private RegisteredDevice? Selected=>_list.SelectedItem as RegisteredDevice;
    private TabPage PageKey(string key,string name) => UiTextBind(Page(UiText.Get(key),name),key);
    private static T UiTextBind<T>(T control,string key) where T:Control { UiText.Bind(control,c=>c.Text=UiText.Get(key));return control; }
    private void HeadingKey(Control parent,string key,float size=14,Padding? margin=null) { var label=new Label{AutoSize=true,Font=new Font(Font.FontFamily,size,FontStyle.Bold),Margin=margin??new Padding(0,4,0,10)};parent.Controls.Add(UiTextBind(label,key)); }
    private static void NoteKey(Control parent,string key) { parent.Controls.Add(UiTextBind(new Label{AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(0,0,0,12)},key)); }
    internal static Button ButtonKey(string key,Action click,bool primary=false) => UiTextBind(Button(UiText.Get(key),click,primary),key);
    private static DeviceActionButton CardKeys(TableLayoutPanel grid,string title,string detail,Action action,bool compactVertical=false) {
        var card=Card(grid,UiText.Get(title),UiText.Get(detail),action,compactVertical);
        UiText.Bind(card,c=>{c.Text=UiText.Get(title);c.AccessibleName=c.Text;c.SetDescription(UiText.Get(detail));c.Parent?.PerformLayout();});return card;
    }

    internal DeviceCenterForm(DeviceRegistryStore store,Func<RegisteredDevice,DeviceView> view,Action<string,string> action,
        Func<RegisteredDevice,bool,Task> change,Action add,Action<string> common,Func<string,bool>? setting=null,Func<bool,Task>? changeStartup=null)
    {
        _store=store;_view=view;_action=action;_change=change;_add=add;_common=common;_setting=setting??(_=>false);
        _startup=new StartupSettingControl(()=>_setting("startup"),changeStartup??(_=>{_common("startup");return Task.CompletedTask;}));
        _health.ColumnStyles.Add(new(SizeType.AutoSize));_health.ColumnStyles.Add(new(SizeType.Percent,100));_health.RowStyles.Add(new(SizeType.AutoSize));_state.Margin=new Padding(0,0,18,0);_firmware.Margin=Padding.Empty;_health.Controls.Add(_state,0,0);_health.Controls.Add(_firmware,1,0);
        for(int i=0;i<3;i++){_transport.ColumnStyles.Add(new(SizeType.Absolute));var label=_transportLabels[i];label.Name="transport-"+i;label.AutoSize=false;label.AutoEllipsis=true;label.UseMnemonic=false;label.TextAlign=ContentAlignment.MiddleLeft;label.Dock=DockStyle.Fill;label.Margin=new Padding(0,0,12,0);label.FontChanged+=(_,_)=>FitTransports();_transport.Controls.Add(label,i,1);var title=_transportTitles[i];title.Text=new[]{"USB","Wi-Fi",UiText.Get("desktop.bluetooth")}[i];title.AutoSize=false;title.Dock=DockStyle.Fill;title.ForeColor=SettingsWindow.Muted;title.Margin=new Padding(0,0,12,4);_transport.Controls.Add(title,i,0);}
        _transport.RowStyles.Add(new(SizeType.Absolute,0));_transport.RowStyles.Add(new(SizeType.Percent,100));_transport.SizeChanged+=(_,_)=>FitTransports();
        Text=UiText.Get("desktop.ai_bot_device_center");Font=SettingsWindow.BodyFont();AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new(1180,660);MinimumSize=new(820,500);StartPosition=FormStartPosition.CenterScreen;BackColor=Color.White;Padding=new Padding(12);
        var devicesPage=PageKey("nav.my_devices","devices");PageKey("nav.accounts","accounts").Controls.Add(_accounts);PageKey("nav.bridge_settings","bridge-settings").Controls.Add(_bridge);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};
        body.ColumnStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.AutoSize));
        var split=_deviceLayout;
        split.ColumnStyles.Add(new(SizeType.Absolute,184));split.ColumnStyles.Add(new(SizeType.Percent,100));split.RowStyles.Add(new(SizeType.Percent,100));
        var sidebar=_deviceSidebar;
        sidebar.ColumnStyles.Add(new(SizeType.Percent,100));sidebar.RowStyles.Add(new(SizeType.Percent,100));sidebar.RowStyles.Add(new(SizeType.AutoSize));
        _list.BackColor=sidebar.BackColor;sidebar.Controls.Add(_list,0,0);
        _addButton=ButtonKey("desktop.add",_add,true);_addButton.Name="add-device";_addButton.Dock=DockStyle.Fill;sidebar.Controls.Add(_addButton,0,1);
        split.Controls.Add(sidebar,0,0);split.Controls.Add(_detail,1,0);body.Controls.Add(split,0,0);
        _legacy.Dock=DockStyle.Top;_legacy.AutoSize=true;_legacy.AutoScroll=false;_legacy.Padding=new Padding(12,8,12,8);_legacy.Margin=new Padding(0,4,0,0);_legacy.BackColor=Color.FromArgb(242,246,252);body.Controls.Add(_legacy,0,1);
        devicesPage.Controls.Add(body);Controls.Add(_pages);
        _list.DrawItem+=DrawDevice;_list.SizeChanged+=(_,_)=>FitDeviceNames();_list.FontChanged+=(_,_)=>FitDeviceNames();_list.SelectedIndexChanged+=(_,_)=>{if(!_reloading)Render();};
        _bridge.Layout+=(_,_)=>FitBridgeSpacing();
        _timer.Tick+=(_,_)=>RefreshStatus();_timer.Start();Reload();SettingsWindow.FitScreen(this);
        UiText.Bind(this,form=>{
            form.Text=UiText.Get("desktop.ai_bot_device_center");
            form._transportTitles[2].Text=UiText.Get("desktop.bluetooth");
            form.Render();form.RenderLegacy();
            if(form._updateCard is { } updates){updates.Text=UiText.Get("desktop.software_and_firmware");updates.AccessibleName=updates.Text;updates.SetDescription(form.UpdateDescription);}
            form.RefreshStatus();form.PerformLayout();
        });
    }
    private TabPage Page(string title,string name){var page=new TabPage(title){Name=name,Padding=new Padding(10),BackColor=Color.White};_pages.TabPages.Add(page);return page;}
    internal void ShowPage(string name){if(_pages.TabPages.ContainsKey(name))_pages.SelectedTab=_pages.TabPages[name];}
    internal void SelectDevice(string id){ShowPage("devices");for(int i=0;i<_list.Items.Count;i++)if(_list.Items[i] is RegisteredDevice d&&d.Id==id){_list.SelectedIndex=i;return;}}
    private void DrawDevice(object? sender,DrawItemEventArgs e) {
        if(e.Index<0||_list.Items[e.Index] is not RegisteredDevice d)return;
        bool selected=(e.State&DrawItemState.Selected)!=0;
        using var background=new SolidBrush(selected?Color.FromArgb(221,234,252):_list.BackColor);e.Graphics.FillRectangle(background,e.Bounds);
        var rect=Rectangle.Inflate(e.Bounds,-8,-7);
        TextRenderer.DrawText(e.Graphics,d.Name,e.Font,rect,!d.Enabled?Color.DimGray:selected?Color.FromArgb(24,81,163):Color.FromArgb(35,42,52),TextFormatFlags.WordBreak|TextFormatFlags.VerticalCenter);
        e.DrawFocusRectangle();
    }
    private void FitDeviceNames(){
        if(_list.Items.Count==0||_list.ClientSize.Width<40)return;
        using var graphics=_list.CreateGraphics();
        int preferred=_list.Items.Cast<RegisteredDevice>().Max(d=>TextRenderer.MeasureText(graphics,d.Name,_list.Font).Width)+64;
        int minimum=_list.Font.Height*8,maximum=Math.Max(minimum,Math.Min(_list.Font.Height*10,_deviceLayout.ClientSize.Width*28/100));
        int width=Math.Clamp(preferred,minimum,maximum);if(_deviceLayout.ColumnStyles.Count>0&&_deviceLayout.ColumnStyles[0].Width!=width)_deviceLayout.ColumnStyles[0].Width=width;
        int height=_list.Items.Cast<RegisteredDevice>().Max(d=>TextRenderer.MeasureText(graphics,d.Name,_list.Font,new Size(_list.ClientSize.Width-16,int.MaxValue),TextFormatFlags.WordBreak).Height)+24;
        if(_list.ItemHeight!=height)_list.ItemHeight=height;
    }
    internal void Reload() {
        string? id=Selected?.Id;var devices=_store.Snapshot.Devices;
        _reloading=true;try{_list.DataSource=devices;_list.SelectedIndex=devices.Length==0?-1:Math.Max(0,Array.FindIndex(devices,d=>d.Id==id));}finally{_reloading=false;}
        FitDeviceNames();
        Render();RenderShared();RenderLegacy();
    }
    private void Render() {
        bool hasDevices=_list.Items.Count>0;
        _deviceSidebar.Visible=hasDevices;
        if(!hasDevices)_deviceLayout.ColumnStyles[0].Width=0;
        else if(_deviceLayout.ColumnStyles[0].Width==0)_deviceLayout.ColumnStyles[0].Width=184;
        _detail.SuspendLayout();_detail.Controls.Remove(_health);_detail.Controls.Remove(_connection);_detail.Controls.Remove(_transport);Clear(_detail);_actions.Clear();_manage.Items.Clear();
        if(Selected is not { } d) {
            HeadingKey(_detail,"desktop.connect_the_device_to_your_computer_with_a_usb_data_cable");
            _detail.Controls.Add(ButtonKey("desktop.add_your_first_device",_add,true));
        } else {
            var heading=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(0,0,0,6)};
            heading.ColumnStyles.Add(new(SizeType.Percent,100));heading.ColumnStyles.Add(new(SizeType.AutoSize));heading.RowStyles.Add(new(SizeType.AutoSize));
            heading.Controls.Add(new Label{Text=d.Name,AutoSize=true,MaximumSize=new(400,0),Font=new Font(Font.FontFamily,12,FontStyle.Bold),Anchor=AnchorStyles.Left,Margin=new Padding(0,3,8,3)},0,0);
            var manage=ButtonKey("desktop.manage",()=>{});manage.Click+=(_,_)=>_manage.Show(manage,new Point(0,manage.Height));heading.Controls.Add(manage,1,0);_detail.Controls.Add(heading);
            _manage.Items.Add(UiText.Get("desktop.rename"),null,(_,_)=>Rename(d));
            _manage.Items.Add(d.Enabled?UiText.Get("desktop.disable_device"):UiText.Get("desktop.enable_device"),null,async(_,_)=>await Change(d,false));
            _manage.Items.Add(new ToolStripSeparator());
            void ManageAction(string label,string key) {
                var item=new ToolStripMenuItem(UiText.Get(label)){Tag=key};
                item.Click+=(_,_)=>_action(d.Id,key);_manage.Items.Add(item);
            }
            ManageAction("tab5.connection.upgrade",d.Kind==HardwareKind.Tab5?"upgrade-tab5":"flash");
            if(d.Kind==HardwareKind.Esp8266){
                ManageAction("flash.backup","backup");
                ManageAction("desktop.device_information","info");
                ManageAction("desktop.connection_diagnostics","fallback");
            }
            _manage.Items.Add(new ToolStripSeparator());_manage.Items.Add(UiText.Get("desktop.remove_device"),null,async(_,_)=>await Change(d,true));
            _connection.Margin=new Padding(0,0,0,12);_detail.Controls.Add(_health);_detail.Controls.Add(_transport);_detail.Controls.Add(_connection);
            var grid=ActionGrid(_detail,wrapDetails:true);
            string[] actions=d.Kind==HardwareKind.Esp8266?["cycle","data","legacy-settings","appearance"]:["tab5-display","data","tab5","voice","birthday-settings","agenda","computer-control","gallery-browser","task-pins"];
            foreach(string action in actions) {
                if(action=="data"){
                    Card(grid,UiText.Get("desktop.data_settings"),Description(action),()=>{using var dialog=new DeviceDataForm(_store,d.Id);if(dialog.ShowDialog(this)==DialogResult.OK){_action(d.Id,"data-changed");Reload();}});continue;
                }
                string title=UiText.Get(action switch {"birthday-settings"=>"desktop.calendar_and_birthdays","legacy-settings" or "tab5"=>"desktop.connection_settings","cycle" or "tab5-display"=>"desktop.display_settings","appearance"=>"desktop.appearance","voice"=>"desktop.voice_settings","agenda"=>"desktop.events_and_reminders","computer-control"=>"desktop.computer_control","gallery-browser"=>"desktop.screensaver_gallery","task-pins"=>"desktop.pinned_tasks",_=>"desktop.data_settings"});
                var button=Card(grid,title,Description(action),()=>_action(d.Id,action));_actions.Add((button,action));
            }
            RefreshStatus();
        }
        _detail.ResumeLayout(true);
    }
    private void RenderLegacy() {
        Clear(_legacy);_legacy.Visible=_store.Snapshot.LegacyDecisionPending;
        if(!_store.Snapshot.LegacyDecisionPending)return;
        var row=Row();row.Margin=Padding.Empty;
        row.Controls.Add(new Label{Text=UiText.Get("desktop.previous_esp8266_settings_found"),AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(0,7,12,7)});
        row.Controls.Add(ButtonKey("desktop.import_esp8266",()=>_action("","migrate-legacy")));row.Controls.Add(ButtonKey("desktop.do_not_show_again",()=>_action("","dismiss-legacy")));_legacy.Controls.Add(row);
    }
    internal void SetAvailableUpdates(int count) {
        _availableUpdates=count;
        _updateCard?.SetDescription(UpdateDescription);
        _updateCard?.SetUpgradeAvailable(count>0);
    }

    private string UpdateDescription => _availableUpdates>0?UiText.Format("updates.available",_availableUpdates):UiText.Get("desktop.check_software_firmware_and_gallery_updates");

    private void RenderShared() {
        Clear(_accounts);HeadingKey(_accounts,"nav.accounts",17);
        var accounts=ActionGrid(_accounts,compact:true);
        CardKeys(accounts,"desktop.model_accounts","desktop.sign_in_and_authorize_model_accounts",()=>_common("authorize"));
        CardKeys(accounts,"desktop.weather_location","desktop.city_location_and_weather_source",()=>_common("weather-settings"));
        CardKeys(accounts,"desktop.watchlist","desktop.manage_stocks_you_follow",()=>_common("stocks-settings"));
        CardKeys(accounts,"desktop.quota_history","desktop.view_codex_quota_history",()=>_common("quota-trend"));
        _bridge.SuspendLayout();
        // Preserve the live startup control (and its pending action) when the
        // device center reloads; the preferences row itself is presentation.
        _startup.Parent?.Controls.Remove(_startup);Clear(_bridge);
        _bridge.Padding=new Padding(8,12,8,12);
        var heading=new BridgeEdgeLabel{AutoSize=true,Font=new Font(Font.FontFamily,13,FontStyle.Bold),Margin=new Padding(0,0,0,18)};
        _bridge.Controls.Add(UiTextBind(heading,"nav.bridge_settings"));
        _startup.Padding=new Padding(0,6,0,6);_startup.BackColor=Color.White;
        _startup.RefreshState();
        var language=new UiLanguageControl{Padding=new Padding(0,6,0,6),BackColor=Color.White};
        _bridge.Controls.Add(new BridgePreferencesRow(language,_startup){Margin=new Padding(0,0,0,22)});
        var bridge=ActionGrid(_bridge,wrapDetails:true,balancedBridge:true);
        CardKeys(bridge,"desktop.microphone_permission","desktop.check_and_repair_voice_permissions",()=>_common("microphone-permission"),compactVertical:true);
        _updateCard=Card(bridge,UiText.Get("desktop.software_and_firmware"),UpdateDescription,()=>_common("updates"),compactVertical:true);
        _updateCard.SetUpgradeAvailable(_availableUpdates>0);
        CardKeys(bridge,"desktop.service_status","desktop.connections_and_data_updates",()=>_common("status"),compactVertical:true);
        CardKeys(bridge,"desktop.configuration_backup","desktop.back_up_preview_and_restore_selected_settings",()=>_common("configuration-backup"),compactVertical:true);
        CardKeys(bridge,"desktop.notifications","desktop.quiet_hours_and_notification_history",()=>_common("notifications"),compactVertical:true);
        CardKeys(bridge,"desktop.runtime_monitoring","desktop.vpn_pac_and_computer_performance",()=>_common("runtime-health"),compactVertical:true);
        CardKeys(bridge,"desktop.about","desktop.version_licenses_and_project_information",()=>_common("about"),compactVertical:true);
        FitBridgeSpacing();
        _bridge.ResumeLayout(true);
    }
    private void FitBridgeSpacing() {
        if(_fittingBridgeSpacing||_bridge.Controls.Count!=3||
            _bridge.Controls[0] is not Label title||_bridge.Controls[1] is not BridgePreferencesRow preferences)return;
        // The approved native density remains in the cards. Both global
        // preferences now share a single line, with whitespace between groups.
        int line=Math.Max(16,_bridge.Font.Height);
        int edge=Math.Max(8,line/3),verticalEdge=Math.Max(12,line*3/5);
        var padding=new Padding(edge,verticalEdge,edge,verticalEdge);
        var headingMargin=new Padding(0,0,0,line);
        var groupMargin=new Padding(0,0,0,Math.Max(20,line*6/5));
        if(_bridge.Padding==padding&&title.Margin==headingMargin&&preferences.Margin==groupMargin)return;
        _fittingBridgeSpacing=true;_bridge.SuspendLayout();
        try {
            _bridge.Padding=padding;
            title.Margin=headingMargin;preferences.Margin=groupMargin;
        }finally{_bridge.ResumeLayout(true);_fittingBridgeSpacing=false;}
    }
    private async Task Change(RegisteredDevice d,bool remove) {
        if(remove&&MessageBox.Show(this,UiText.Format("devices.remove_confirm",d.Name),UiText.Get("devices.remove_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
        Enabled=false;try{await _change(d,remove);Reload();}catch(Exception ex){MessageBox.Show(this,ex.Message,UiText.Get("desktop.device_operation_incomplete"));}finally{if(!IsDisposed)Enabled=true;}
    }
    private void Rename(RegisteredDevice d) {
        using var form=new Form{Text=UiText.Get("desktop.rename_device"),ClientSize=new(360,125),StartPosition=FormStartPosition.CenterParent,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
        var name=new TextBox{Text=d.Name,MaxLength=40,Dock=DockStyle.Top};var save=ButtonKey("common.save",()=>{try{_store.Update(d with{Name=name.Text.Trim()});form.DialogResult=DialogResult.OK;}catch(Exception ex){MessageBox.Show(form,ex.Message);}},true);
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(16)};name.Width=310;panel.Controls.Add(name);panel.Controls.Add(save);form.Controls.Add(panel);form.AcceptButton=save;SettingsWindow.FitScreen(form);
        if(form.ShowDialog(this)==DialogResult.OK){_action(d.Id,"renamed");Reload();}
    }
    private void RefreshStatus() {
        if(Selected is not { } d)return;var v=_view(d);
        string state=d.Enabled?DeviceStatusText.Status(v.Status):UiText.Get("devices.disabled_state");if(_state.Text!=state)_state.Text=state;_state.ForeColor=d.Enabled&&v.Online?Color.FromArgb(24,123,72):Color.DimGray;
        string firmware=UiText.Get("desktop.firmware")+DeviceStatusText.Firmware(v.Firmware);if(_firmware.Text!=firmware)_firmware.Text=firmware;
        bool structured=v.Usb is not null;_transport.Visible=structured;
        string?[] values=[v.Usb,v.Wifi,v.Bluetooth];string[] names=["USB","Wi-Fi",UiText.Get("desktop.bluetooth")];
        for(int i=0;i<3;i++){var label=_transportLabels[i];string value=DeviceStatusText.Status(values[i]??UiText.Get("desktop.not_supported"));string text=names[i]+" · "+value;string shown=d.Kind==HardwareKind.Tab5?value:text;if(d.Kind==HardwareKind.Tab5&&i==1)shown=values[i] switch{"已联网 · 桥接正常"=>UiText.Get("desktop.connected"),"已联网 · 桥接未通"=>UiText.Get("desktop.bridge_unavailable"),"等待设备回报"=>UiText.Get("desktop.waiting_for_status"),_=>shown};if(label.Text!=shown){label.Text=shown;}_transportTips.SetToolTip(label,text);label.AccessibleName=text;label.ForeColor=!d.Enabled?Color.DimGray:values[i] is "已连接" or "已联网 · 桥接正常"?Color.FromArgb(24,123,72):values[i]=="已联网 · 桥接未通"?Color.FromArgb(162,112,25):Color.DimGray;}
        _transportLabels[2].Visible=d.Kind==HardwareKind.Tab5;FitTransports();
        _connection.Visible=!structured;string connection=DeviceStatusText.Status(v.Connection);if(_connection.Text!=connection)_connection.Text=connection;
        foreach(var (button,action) in _actions)button.Enabled=DeviceCapabilities.Allows(d,action)&&(!DeviceCapabilities.RequiresOnline(action)||v.Online);
        foreach(var item in _manage.Items.OfType<ToolStripMenuItem>().Where(i=>i.Tag is string))item.Enabled=DeviceCapabilities.Allows(d,(string)item.Tag!)&&(!DeviceCapabilities.RequiresOnline((string)item.Tag!)||v.Online);
    }
    private void FitTransports() {
        if(_transport.ColumnStyles.Count!=3)return;
        bool tab=Selected?.Kind==HardwareKind.Tab5;
        foreach(var title in _transportTitles)title.Visible=false;
        foreach(var label in _transportLabels){label.ShowSymbol=tab;label.Padding=tab?new Padding(label.Font.Height+18,0,0,0):Padding.Empty;}
        if(tab){
            _transport.Padding=new Padding(8);_transport.BackColor=SettingsWindow.Surface;
            int tabWidth=Math.Max(3,_transport.ClientSize.Width-_transport.Padding.Horizontal);
            int heading=0,tabHeight=Font.Height+8;
            _transport.RowStyles[0].Height=heading;
            for(int i=0;i<3;i++){
                int width=i==2?tabWidth-2*(tabWidth/3):tabWidth/3;_transport.ColumnStyles[i].Width=width;
                var label=_transportLabels[i];label.AutoEllipsis=false;
                tabHeight=Math.Max(tabHeight,TextRenderer.MeasureText(label.Text,label.Font,new Size(Math.Max(1,width-label.Margin.Horizontal-label.Padding.Horizontal),int.MaxValue),TextFormatFlags.WordBreak).Height);
            }
            _transport.Height=heading+tabHeight+_transport.Padding.Vertical+2;return;
        }
        _transport.Padding=Padding.Empty;_transport.BackColor=Color.White;_transport.RowStyles[0].Height=0;
        int count=2;
        int[] widths=_transportLabels.Take(count).Select(label=>TextRenderer.MeasureText(label.Text,label.Font,Size.Empty,TextFormatFlags.SingleLine).Width+label.Margin.Horizontal).ToArray();
        int total=widths.Sum(),available=Math.Max(1,_transport.ClientSize.Width);
        int height=_transportLabels.Take(count).Max(label=>TextRenderer.MeasureText("USB",label.Font,Size.Empty,TextFormatFlags.SingleLine).Height);
        int used=0;
        for(int i=0;i<3;i++){
            int width=i>=count?0:i==count-1?Math.Max(0,available-used):total<=available?widths[i]:available*widths[i]/Math.Max(1,total);
            if(count==3)width=i==0?Math.Min(widths[0],available/3):i==1?Math.Max(1,available-used-Math.Min(widths[2],available/3)):Math.Max(0,available-used);
            if(_transport.ColumnStyles[i].Width!=width)_transport.ColumnStyles[i].Width=width;used+=width;
            bool wrap=i==1&&Selected?.Kind==HardwareKind.Tab5;
            _transportLabels[i].AutoEllipsis=!wrap;
            if(wrap){
                var label=_transportLabels[i];int contentWidth=Math.Max(1,width-label.Margin.Horizontal);
                string text=(_transportTips.GetToolTip(label)??label.Text).Replace(UiText.Get("desktop.bridge"),UiText.Get("transport.bridge_newline"),StringComparison.Ordinal);
                if(TextRenderer.MeasureText(text.Split('\n')[0],label.Font).Width>contentWidth)text=text.Replace("Wi-Fi · ","Wi-Fi\n",StringComparison.Ordinal);
                if(label.Text!=text)label.Text=text;
                height=Math.Max(height,TextRenderer.MeasureText(text,label.Font,new Size(contentWidth,int.MaxValue),TextFormatFlags.WordBreak).Height);
            }
        }
        if(_transport.Height!=height)_transport.Height=height;
    }
    private static string Description(string action)=>action switch {
        "agenda"=>UiText.Get("desktop.manage_events_and_reminders"),
        "gallery-browser"=>UiText.Get("desktop.browse_paintings_and_calligraphy"),
        "tab5"=>UiText.Get("desktop.wi_fi_and_usb"), "tab5-display"=>UiText.Get("desktop.adjust_brightness_and_sound"), "voice"=>UiText.Get("desktop.configure_voice_and_microphone"), "birthday-settings"=>UiText.Get("desktop.configure_calendar_and_reminders"), "task-pins"=>UiText.Get("desktop.prioritize_pinned_tasks"), "computer-control"=>UiText.Get("desktop.favorite_apps_and_folders"), "data"=>UiText.Get("desktop.choose_data_sources"),
        "legacy-settings"=>UiText.Get("desktop.configure_connection_and_screensaver"), "cycle"=>UiText.Get("desktop.configure_brightness_and_rotation"), "mirror"=>UiText.Get("desktop.preview_the_device_display"),
        "flash"=>UiText.Get("desktop.select_firmware_and_install"), "pet-gallery"=>UiText.Get("desktop.browse_companion_assets"), "appearance"=>UiText.Get("desktop.choose_animations_and_companions"), _=>""
    };
    private static void Clear(Control panel){foreach(Control c in panel.Controls.Cast<Control>().ToArray())c.Dispose();panel.Controls.Clear();}
    private static FlowLayoutPanel Column(bool measuredCards=false){
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(4),Margin=Padding.Empty,BackColor=Color.White};
        SettingsWindow.FitFlow(panel,measuredCards?width=>{
            int height=panel.Padding.Vertical;
            foreach(Control child in panel.Controls)if(child.Visible) {
                int available=Math.Max(80,width-child.Margin.Horizontal);
                height+=child.Margin.Vertical+(child.Tag is Func<int,int> measure?measure(available):child.AutoSize?child.GetPreferredSize(new(available,0)).Height:child.Height);
            }
            // Use the no-scroll viewport, not a transient horizontal scrollbar's
            // smaller ClientSize, while evaluating the full-width candidate.
            return height<=panel.Height;
        }:null);
        // FitFlow constrains each child after the viewport changes. Recompute
        // FlowLayout's cached scroll extent from those final child bounds.
        panel.SizeChanged+=(_,_)=>{if(panel.IsHandleCreated&&!panel.IsDisposed)panel.BeginInvoke((Action)(()=>{if(!panel.IsDisposed)panel.PerformLayout();}));};
        return panel;
    }
    private void Heading(Control parent,string text,float size=14)=>parent.Controls.Add(new Label{Text=text,AutoSize=true,Font=new Font(Font.FontFamily,size,FontStyle.Bold),Margin=new Padding(0,4,0,10)});
    private static void Note(Control parent,string text)=>parent.Controls.Add(new Label{Text=text,AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(0,0,0,12)});
    private static TableLayoutPanel ActionGrid(Control parent,bool compact=false,bool wrapDetails=false,bool balancedBridge=false) {
        var grid=new TableLayoutPanel{Name="device-actions",AutoSize=!wrapDetails,ColumnCount=2,Margin=wrapDetails?Padding.Empty:new Padding(0,4,0,0)};
        if(wrapDetails)grid.Tag=(Func<int,int>)(width=>MeasureCardGrid(grid.Controls.OfType<DeviceActionButton>().ToArray(),width,balancedBridge).Height);
        bool arranging=false;
        void Arrange() {
            if(arranging||grid.IsDisposed||grid.Controls.Count==0)return;
            arranging=true;grid.SuspendLayout();
            try {
                var cards=grid.Controls.Cast<DeviceActionButton>().ToArray();
                int gap=Math.Max(6,grid.Font.Height/3);
                int minimum=cards.Max(c=>c.PreferredCardWidth)+gap;
                int columns=cards.Length>=6&&grid.ClientSize.Width>=minimum*3?3:2;
                var plan=wrapDetails?MeasureCardGrid(cards,grid.ClientSize.Width,balancedBridge):null;
                if(plan is not null){columns=plan.Columns;gap=plan.Gap;}
                int rowGap=plan?.VerticalGap??gap;
                if(balancedBridge&&plan is not null&&grid.ColumnCount==columns&&grid.RowCount==plan.Rows.Length&&grid.Height==plan.Height&&
                    grid.RowStyles.Count==plan.Rows.Length&&Enumerable.Range(0,plan.Rows.Length).All(i=>grid.RowStyles[i].Height==plan.Rows[i]+(i<plan.Rows.Length-1?rowGap:0))&&
                    cards.Select((c,i)=>(c,i)).All(x=>grid.GetColumn(x.c)==x.i%columns&&grid.GetRow(x.c)==x.i/columns&&x.c.Height==plan.Rows[x.i/columns]))return;
                grid.ColumnCount=columns+(compact?1:0);grid.RowCount=(cards.Length+columns-1)/columns;
                grid.ColumnStyles.Clear();grid.RowStyles.Clear();
                int compactWidth=Math.Min(grid.ClientSize.Width/columns,minimum+grid.Font.Height*2);
                for(int i=0;i<columns;i++)grid.ColumnStyles.Add(compact
                    ?new(SizeType.Absolute,compactWidth):new(SizeType.Percent,100f/columns));
                if(compact)grid.ColumnStyles.Add(new(SizeType.Percent,100));
                int[]? heights=plan?.Rows;
                for(int i=0;i<grid.RowCount;i++)grid.RowStyles.Add(heights is null?new(SizeType.AutoSize):new(SizeType.Absolute,heights[i]+(i<grid.RowCount-1?rowGap:0)));
                for(int i=0;i<cards.Length;i++) {
                    cards[i].Margin=new Padding(i%columns==0?0:gap/2,0,i%columns==columns-1?0:gap-gap/2,wrapDetails&&i/columns==grid.RowCount-1?0:rowGap);
                    cards[i].Height=wrapDetails?heights![i/columns]:cards[i].PreferredCardHeight;
                    grid.SetCellPosition(cards[i],new(i%columns,i/columns));
                }
                if(plan is not null)grid.Height=plan.Height;
            }finally{grid.ResumeLayout(true);arranging=false;}
        }
        grid.SizeChanged+=(_,_)=>Arrange();grid.FontChanged+=(_,_)=>Arrange();grid.ControlAdded+=(_,e)=>{if(e.Control is {} control){control.TextChanged+=(_,_)=>Arrange();control.FontChanged+=(_,_)=>Arrange();}Arrange();};
        if(wrapDetails)grid.Layout+=(_,_)=>Arrange();
        if(wrapDetails&&parent is FlowLayoutPanel column) {
            bool queued=false;
            void QueueExtent() {
                if(queued||grid.IsDisposed||column.IsDisposed||!column.IsHandleCreated)return;queued=true;
                column.BeginInvoke((Action)(()=>{
                    queued=false;if(grid.IsDisposed||column.IsDisposed)return;
                    int bottom=column.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom-column.AutoScrollPosition.Y).DefaultIfEmpty(column.Padding.Top).Max()+column.Padding.Bottom;
                    var minimumSize=new Size(0,bottom>column.ClientSize.Height?bottom:0);if(column.AutoScrollMinSize!=minimumSize)column.AutoScrollMinSize=minimumSize;
                }));
            }
            LayoutEventHandler layout=(_,_)=>QueueExtent();EventHandler handle=(_,_)=>QueueExtent();
            grid.Layout+=layout;column.Layout+=layout;column.HandleCreated+=handle;
            grid.Disposed+=(_,_)=>{column.Layout-=layout;column.HandleCreated-=handle;if(!column.IsDisposed&&!column.Disposing)column.AutoScrollMinSize=Size.Empty;};
        }
        parent.Controls.Add(grid);return grid;
    }
    private sealed record CardGridPlan(int Columns,int Gap,int[] Rows,int VerticalGap) {
        internal int Height=>Rows.Sum()+VerticalGap*Math.Max(0,Rows.Length-1);
    }
    private static CardGridPlan MeasureCardGrid(DeviceActionButton[] cards,int width,bool balancedBridge=false) {
        if(cards.Length==0)return new(1,0,[],0);
        int gap=balancedBridge?Math.Max(10,cards[0].Font.Height/2):Math.Max(6,cards[0].Font.Height/3);
        int rowGap=balancedBridge?Math.Max(14,cards[0].Font.Height*3/4):gap;
        int CardWidth(int count)=>Math.Max(1,width/count-(count>1?gap:0));
        int[] Rows(int count)=>Enumerable.Range(0,(cards.Length+count-1)/count).Select(row=>cards.Skip(row*count).Take(count).Max(c=>c.PreferredHeightForWidth(CardWidth(count)))).ToArray();
        var candidates=Enumerable.Range(1,Math.Min(3,cards.Length))
            .Where(n=>n==1||cards.All(c=>c.PreferredTitleWidth<=CardWidth(n)&&c.DescriptionHeight(CardWidth(n))<=Math.Max(c.Font.Height,TextRenderer.MeasureText("Ag",c.Font).Height)*2))
            .Select(n=>new CardGridPlan(n,gap,Rows(n),rowGap)).ToArray();
        // Bridge settings prefer a readable single-line description at two or
        // three columns. At genuinely narrow widths retain the wrapped fallback.
        var singleLine=balancedBridge?candidates.Where(p=>p.Columns>=2&&cards.All(c=>c.DescriptionFitsOneLine(CardWidth(p.Columns)))).ToArray():[];
        var plan=(singleLine.Length>0?singleLine:candidates).OrderBy(p=>p.Height).ThenByDescending(p=>p.Columns).First();
        // Match the compact native Mac rhythm: use the largest natural row,
        // not the viewport height, for all seven cards.
        return balancedBridge?plan with {Rows=Enumerable.Repeat(plan.Rows.Max(),plan.Rows.Length).ToArray()}:plan;
    }
    private static DeviceActionButton Card(TableLayoutPanel grid,string title,string description,Action action,bool compactVertical=false) {
        int index=grid.Controls.Count;
        var card=new DeviceActionButton(title,description){Dock=DockStyle.Fill,TabIndex=index,WrapDescription=grid.Tag is Func<int,int>,CompactVertical=compactVertical};
        card.Click+=(_,_)=>action();grid.Controls.Add(card);return card;
    }
    internal static FlowLayoutPanel Row()=>new(){AutoSize=true,WrapContents=true,Margin=new Padding(0,4,0,8)};
    internal static Button Button(string text,Action click,bool primary=false) {var b=new Button{Text=text,AutoSize=true};SettingsWindow.StyleButton(b,primary);b.Click+=(_,_)=>click();return b;}
    protected override void Dispose(bool disposing){if(disposing){_timer.Stop();_timer.Dispose();_manage.Dispose();_transportTips.Dispose();_health.Dispose();_connection.Dispose();_transport.Dispose();}base.Dispose(disposing);}
}
