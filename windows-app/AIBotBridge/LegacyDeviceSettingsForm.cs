namespace AIBotBridge;

internal sealed class LegacyDeviceSettingsForm : Form
{
    private readonly UiTextComboBox _mode=new(){DropDownStyle=ComboBoxStyle.DropDownList,Name="esp-connection-mode"};
    internal EspConnectionMode SelectedMode=>(EspConnectionMode)_mode.SelectedIndex;
    internal LegacyDeviceSettingsForm(SerialPublisher? serial=null,EspConnectionMode mode=EspConnectionMode.Auto,Func<DeviceView>? view=null,Action? resetNetwork=null,
        Func<bool>? usbReady=null,Action? details=null,Action? fallback=null) {
        SuspendLayout();
        var settings=BridgeSettings.Load();UiText.SetText(this,"connection.esp_title");Font=SettingsWindow.BodyFont();AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        int resetHeight=(resetNetwork is null?0:52)+(details is null?0:44);
        ClientSize=new(460,365+resetHeight);MinimumSize=SizeFromClientSize(new(440,360+resetHeight));StartPosition=FormStartPosition.CenterScreen;MaximizeBox=false;MinimizeBox=false;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=8};
        root.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<8;i++)root.RowStyles.Add(new(i==6?SizeType.Percent:SizeType.AutoSize,i==6?100:0));
        root.Controls.Add(UiText.Localize(SettingsWindow.Title(""),"connection.title"),0,0);
        var modeGroup=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Margin=Padding.Empty};modeGroup.ColumnStyles.Add(new(SizeType.Percent,100));
        modeGroup.Controls.Add(UiText.Localize(new Label{Text="",AutoSize=true,Margin=new(0,0,0,6)},"connection.method"),0,0);
        _mode.Dock=DockStyle.Fill;_mode.Margin=Padding.Empty;
        UiText.Options(_mode,"connection.auto","connection.usb_only","connection.wifi_only");_mode.SelectedIndex=(int)mode;modeGroup.Controls.Add(_mode,0,1);
        var hint=new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Margin=new(0,8,0,18)};modeGroup.Controls.Add(hint,0,2);modeGroup.SizeChanged+=(_,_)=>hint.MaximumSize=new(Math.Max(100,modeGroup.ClientSize.Width),0);
        void Explain()=>UiText.SetText(hint,SelectedMode switch {
            EspConnectionMode.Usb=>"connection.usb_note",
            EspConnectionMode.Wifi=>"connection.wifi_note",
            _=>"connection.auto_note"});
        _mode.SelectedIndexChanged+=(_,_)=>Explain();Explain();
        root.Controls.Add(modeGroup,0,1);
        var connection=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=2,Margin=new(0,0,0,18)};
        connection.ColumnStyles.Add(new(SizeType.AutoSize));connection.ColumnStyles.Add(new(SizeType.Percent,100));
        Label Status(string caption,string name,int index) {
            connection.Controls.Add(UiText.Localize(new Label{AutoSize=true,ForeColor=SettingsWindow.Muted,Margin=new(0,0,20,8)},caption),0,index);
            var value=new Label{Name=name,AutoSize=true,Dock=DockStyle.Fill,Margin=new(0,0,0,8)};connection.Controls.Add(value,1,index);return value;
        }
        var transport=Status("connection.current","esp-current-transport",0);var usb=Status("connection.usb","esp-usb-state",1);var wifi=Status("connection.wifi","esp-wifi-state",2);
        var reset=resetNetwork is null?null:DeviceCenterForm.ButtonKey("connection.reset",resetNetwork);
        if(reset is not null){
            reset.Name="esp-reset-network";
            reset.Anchor=AnchorStyles.Left;
            reset.Margin=new Padding(0,14,0,0);
            root.Controls.Add(reset,0,4);
        }
        bool Ready()=>SelectedMode!=EspConnectionMode.Wifi && mode!=EspConnectionMode.Wifi && usbReady?.Invoke()==true;
        bool CanTest()=>mode==EspConnectionMode.Auto && SelectedMode==EspConnectionMode.Auto && Ready();
        Button? test=null;
        if(details is not null) {
            var tools=DeviceCenterForm.Row();
            tools.Dock=DockStyle.Fill;tools.Margin=new Padding(0,10,0,0);tools.WrapContents=false;
            var info=DeviceCenterForm.ButtonKey("connection.esp_details",()=>{
                if(Ready())details();
                else MessageBox.Show(this,UiText.Get("connection.esp_offline"),UiText.Get("connection.esp_details"));
            });
            info.Name="esp-details";tools.Controls.Add(info);
            if(fallback is not null) {
                test=DeviceCenterForm.ButtonKey("tray.fallback_title",()=>{if(CanTest())fallback();});
                test.Name="esp-wifi-fallback";tools.Controls.Add(test);
                _mode.SelectedIndexChanged+=(_,_)=>test.Visible=CanTest();
            }
            root.Controls.Add(tools,0,5);
        }
        void RefreshConnection(){
            if(test is not null)test.Visible=CanTest();
            var current=view?.Invoke();
            if(current?.Transport is {} channel)UiText.SetRawText(transport,channel);else UiText.SetText(transport,serial?.PortName is null?"connection.none":"connection.usb");
            if(current?.Usb is {} usbState)UiText.SetRawText(usb,usbState);else if(serial?.PortName is {} port)UiText.SetText(usb,"connection.connected_port",port);else UiText.SetText(usb,"connection.disconnected");
            if(current?.Wifi is {} wifiState)UiText.SetRawText(wifi,wifiState);else UiText.SetText(wifi,"connection.disconnected");
            if(reset is not null)reset.Enabled=current?.Online==true;
        }
        RefreshConnection();
        var timer=new System.Windows.Forms.Timer{Interval=1500};timer.Tick+=(_,_)=>RefreshConnection();timer.Start();Disposed+=(_,_)=>timer.Dispose();
        root.Controls.Add(connection,0,2);
        var saverRow=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=3,Margin=Padding.Empty};
        saverRow.ColumnStyles.Add(new(SizeType.AutoSize));saverRow.ColumnStyles.Add(new(SizeType.Absolute,82));saverRow.ColumnStyles.Add(new(SizeType.Percent,100));
        saverRow.Controls.Add(UiText.Localize(new Label{Text="",AutoSize=true,Anchor=AnchorStyles.Left,Margin=new(0,0,16,0)},"connection.saver"),0,0);
        var saver=new NumericUpDown{Name="esp-screensaver-minutes",Dock=DockStyle.Fill,Margin=Padding.Empty,Minimum=0,Maximum=1440,Value=int.TryParse(settings.Get("screensaver_timeout_minutes"),out int minutes)?Math.Clamp(minutes,0,1440):0};saverRow.Controls.Add(saver,1,0);
        saverRow.Controls.Add(UiText.Localize(new Label{Text="",AutoSize=true,Anchor=AnchorStyles.Left,ForeColor=SettingsWindow.Muted,Margin=new(10,0,0,0)},"connection.minutes_off"),2,0);root.Controls.Add(saverRow,0,3);
        var row=DeviceCenterForm.Row();row.Dock=DockStyle.Fill;row.Margin=Padding.Empty;row.Padding=new(0,16,0,0);row.FlowDirection=FlowDirection.RightToLeft;row.WrapContents=false;
        var save=DeviceCenterForm.ButtonKey("common.save",()=> {
            if(!settings.SaveEditable(new Dictionary<string,string>{["screensaver_timeout_minutes"]=((int)saver.Value).ToString()},out string error)){MessageBox.Show(this,error);return;}
            DialogResult=DialogResult.OK;Close();
        },true);var cancel=DeviceCenterForm.ButtonKey("common.cancel",Close);cancel.DialogResult=DialogResult.Cancel;cancel.CausesValidation=false;
        row.Controls.Add(cancel);row.Controls.Add(save);CancelButton=cancel;AcceptButton=save;root.Controls.Add(row,0,7);Controls.Add(root);SettingsWindow.FitScreen(this);ResumeLayout(false);
    }
}
