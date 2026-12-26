#nullable disable
using System.Drawing;

namespace AIBotBridge.MigratedWeather;

sealed class WeatherSettingsForm : Form
{
    readonly WeatherMonitor _weather;
    readonly Func<Task<WindowsLocation.Result>> _locatePosition;
    readonly Func<Task<bool>> _openLocationSettings;
    readonly TextBox _host = new() { Name="weather-host", Dock = DockStyle.Fill, PlaceholderText="abc.qweatherapi.com" };
    readonly TextBox _city = new() { Name="weather-city", Dock = DockStyle.Fill, PlaceholderText="例如：南京市雨花台区" };
    readonly TextBox _apiKey = new() { Name="weather-api-key", Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    readonly RadioButton _autoLocation = new() { Name="weather-auto-location", Text = "使用电脑当前位置", AutoSize = true };
    readonly RadioButton _manualLocation = new() { Name="weather-manual-location", Text = "指定城市或区县", AutoSize = true };
    readonly TableLayoutPanel _cityGroup;
    readonly TableLayoutPanel _locationRow;
    readonly RadioButton _free = new() { Name="weather-source-free",Text="免费天气 · Open-Meteo",AutoSize=true };
    readonly RadioButton _qweather = new() { Name="weather-source-qweather",Text="和风天气",AutoSize=true };
    readonly TableLayoutPanel _credentials;
    readonly FlowLayoutPanel _body;
    bool _fittingScroll;
    readonly Label _location = new() { AutoSize = true, ForeColor = Color.FromArgb(90, 106, 123) };
    readonly Label _status = new() { Name="weather-result",AutoSize = true, Padding = new Padding(10,6,10,6), BackColor = Color.FromArgb(232, 240, 249),Visible=false };
    readonly TextBox _attributions = new() { Name="weather-attributions", Multiline=true, ReadOnly=true,
        WordWrap=true, ScrollBars=ScrollBars.Vertical, Height=76, Dock=DockStyle.Fill, Visible=false };
    readonly Button _locate = new() { Name = "weather-locate", Text = "获取当前位置" };
    readonly Button _test = new() { Name="weather-test", Text = "测试连接" };
    readonly Button _save = new() { Text = "保存并刷新" };
    double _latitude;
    double _longitude;
    bool _busy;
    bool _permissionDenied;
    bool _settingsOpened;
    DateTimeOffset _positionVerifiedAt;

    public WeatherSettingsForm(WeatherMonitor weather,Func<Task<WindowsLocation.Result>> locatePosition=null,
        Func<Task<bool>> openLocationSettings=null)
    {
        _weather = weather;
        _locatePosition=locatePosition??WindowsLocation.Locate;
        _openLocationSettings=openLocationSettings??(async ()=>await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-location")));
        UiText.SetText(_autoLocation,"weather.auto");
        UiText.SetText(_manualLocation,"weather.manual");
        UiText.SetText(_free,"weather.free");
        UiText.SetText(_qweather,"weather.qweather");
        UiText.SetText(_locate,"weather.locate");
        UiText.SetText(_test,"weather.test");
        UiText.SetText(_save,"common.save_refresh");
        UiText.BindPlaceholder(_city,"weather.city_placeholder");
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SettingsWindow.BodyFont();
        UiText.SetText(this,"weather.window");
        ClientSize = new Size(620, 570);
        MinimumSize = new Size(560, 480);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        BackColor = Color.FromArgb(247, 249, 252);
        ForeColor = Color.FromArgb(29, 44, 63);

        var root = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=5, Margin=Padding.Empty };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var header = new TableLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, ColumnCount=1, Padding=new Padding(24,18,24,8), Margin=Padding.Empty, BackColor=Color.White };
        header.Controls.Add(UiText.Localize(new Label { Text=UiText.Get("weather.title"), AutoSize=true, Font=SettingsWindow.TitleFont(), Margin=new Padding(0,0,0,6) },"weather.title"));
        header.Controls.Add(UiText.Localize(new Label { Text=UiText.Get("weather.shared"), AutoSize=true, ForeColor=Color.FromArgb(90,106,123), Margin=Padding.Empty },"weather.shared"));
        root.Controls.Add(header,0,0);
        var body = _body = new FlowLayoutPanel { Name="weather-body", Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false, AutoScroll=true, Padding=new Padding(24,8,20,8), Margin=Padding.Empty };
        body.Controls.Add(UiText.Localize(new Label{Text=UiText.Get("weather.position"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(0,0,0,10)},"weather.position"));
        var modes=new FlowLayoutPanel{AutoSize=true,Margin=new Padding(0,0,0,12)};
        _autoLocation.Margin=new Padding(0,0,20,0);_manualLocation.Margin=Padding.Empty;modes.Controls.AddRange([_autoLocation,_manualLocation]);body.Controls.Add(modes);
        var locationDetails=new Panel{Name="weather-location-details",Margin=new Padding(0,0,0,14)};
        var locationRow = _locationRow = new TableLayoutPanel { AutoSize=true, Dock=DockStyle.Top, ColumnCount=2, Margin=Padding.Empty };
        locationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        locationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        locationRow.Controls.Add(_location,0,0);
        locationRow.Controls.Add(_locate,1,0);
        locationDetails.Controls.Add(locationRow);body.Controls.Add(locationDetails);
        _location.Margin=new Padding(0,0,10,0);_location.Dock=DockStyle.Fill;
        _location.TextAlign=ContentAlignment.MiddleLeft;
        _locate.Anchor=AnchorStyles.Right;
        _locate.Margin=Padding.Empty;
        locationRow.SizeChanged+=(_,_)=>_location.MaximumSize=new Size(Math.Max(100,locationRow.ClientSize.Width-_locate.Width-20),0);
        _cityGroup=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=1,Margin=Padding.Empty};_cityGroup.ColumnStyles.Add(new(SizeType.Percent,100));
        _city.Margin=new(0,0,0,4);_cityGroup.Controls.Add(_city,0,0);
        var cityNote=SourceNote("weather.fixed_note",Padding.Empty);_cityGroup.Controls.Add(cityNote,0,1);locationDetails.Controls.Add(_cityGroup);
        _cityGroup.SizeChanged+=(_,_)=>cityNote.MaximumSize=new(Math.Max(100,_cityGroup.Width),0);
        bool fittingLocation=false;
        void FitLocation(){
            if(fittingLocation)return;fittingLocation=true;
            try {
                locationRow.Width=_cityGroup.Width=locationDetails.ClientSize.Width;
                // Hidden TableLayoutPanel children are excluded from preferred size. Measure
                // both alternatives explicitly to keep the source anchored on every switch.
                int manualHeight=_city.PreferredHeight+_city.Margin.Vertical+cityNote.GetPreferredSize(new(Math.Max(100,locationDetails.Width),0)).Height;
                int autoHeight=Math.Max(_locate.GetPreferredSize(Size.Empty).Height+_locate.Margin.Vertical,
                    _location.GetPreferredSize(new(Math.Max(100,locationDetails.Width-_locate.Width-20),0)).Height+_location.Margin.Vertical);
                int height=Math.Max(manualHeight,autoHeight);
                if(locationDetails.Height!=height)locationDetails.Height=height;
            }finally{fittingLocation=false;}
        }
        locationDetails.Layout+=(_,_)=>FitLocation();
        body.Controls.Add(UiText.Localize(new Label{Name="weather-source-heading",Text=UiText.Get("weather.source"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(0,4,0,10)},"weather.source"));
        var sources=new TableLayoutPanel{AutoSize=true,ColumnCount=1,Margin=new(0,0,0,8)};
        sources.ColumnStyles.Add(new(SizeType.Percent,100));
        var choices = new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, Margin=Padding.Empty };
        _free.Margin = new Padding(0,0,20,0);
        _qweather.Margin = Padding.Empty;
        choices.Controls.AddRange([_free, _qweather]);
        sources.Controls.Add(choices,0,0);
        var sourceNote = SourceNote("",new Padding(0,4,0,4));
        sources.Controls.Add(sourceNote,0,1);
        var commonNote = SourceNote("weather.forecast_note",Padding.Empty);
        sources.Controls.Add(commonNote,0,2);
        void DescribeSource() {
            UiText.SetText(sourceNote,_qweather.Checked ? "weather.qweather_note" : "weather.free_note");
        }
        _qweather.CheckedChanged += (_,_) => DescribeSource();
        DescribeSource();
        sources.SizeChanged += (_,_) => {
            int width = Math.Max(100,sources.ClientSize.Width);
            sourceNote.MaximumSize = commonNote.MaximumSize = new Size(width,0);
        };
        body.Controls.Add(sources);
        _credentials=new TableLayoutPanel{Name="weather-credentials",AutoSize=true,ColumnCount=2,Margin=Padding.Empty,Padding=new(10),BackColor=Color.FromArgb(235,240,247)};
        _credentials.ColumnStyles.Add(new(SizeType.AutoSize));_credentials.ColumnStyles.Add(new(SizeType.Percent,100));
        _credentials.Controls.Add(new Label{Text="API Host",AutoSize=true,Margin=new(0,5,12,10)},0,0);_host.Margin=new(0,0,0,10);_credentials.Controls.Add(_host,1,0);
        _credentials.Controls.Add(new Label{Text="API Key",AutoSize=true,Margin=new(0,5,12,8)},0,1);_apiKey.Margin=new(0,0,0,8);_credentials.Controls.Add(_apiKey,1,1);
        var keyNote=SourceNote("weather.credentials_note",Padding.Empty);_credentials.Controls.Add(keyNote,0,2);_credentials.SetColumnSpan(keyNote,2);
        _credentials.SizeChanged+=(_,_)=>keyNote.MaximumSize=new(Math.Max(100,_credentials.ClientSize.Width-_credentials.Padding.Horizontal),0);body.Controls.Add(_credentials);
        var fallback=SourceNote("weather.fallback",new(0,8,0,0));fallback.Name="weather-fallback";body.Controls.Add(fallback);
        SettingsWindow.FitFlow(body);
        body.Layout+=(_,_)=>FitScrollRange();
        root.Controls.Add(body,0,1);
        _status.Margin=new Padding(24,10,24,0);_status.Dock=DockStyle.Fill;root.Controls.Add(_status,0,2);
        _attributions.Margin=new Padding(24,4,24,0);
        _attributions.AccessibleName=UiText.Get("weather.source");
        UiText.Bind(_attributions,target=>target.AccessibleName=UiText.Get("weather.source"),"weather-attributions-accessibility");
        root.Controls.Add(_attributions,0,3);
        root.SizeChanged+=(_,_)=>_status.MaximumSize=new Size(Math.Max(100,root.ClientSize.Width-_status.Margin.Horizontal),0);

        var footer = new TableLayoutPanel { Name="weather-actions", Dock=DockStyle.Fill, AutoSize=true, ColumnCount=3, Padding=SettingsWindow.DialogActionPadding, Margin=Padding.Empty, BackColor=Color.White };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var cancel = UiText.Localize(new Button { Text=UiText.Get("common.cancel"), DialogResult=DialogResult.Cancel },"common.cancel");
        cancel.Click+=(_,_)=>Close();
        foreach(var button in new[]{_locate,_test,_save,cancel})SettingsWindow.StyleButton(button,button==_save);
        _test.Margin=Padding.Empty; _save.Margin=new Padding(0,0,10,0); cancel.Margin=Padding.Empty;
        footer.Controls.Add(_test,0,0); footer.Controls.Add(_save,1,0); footer.Controls.Add(cancel,2,0);
        root.Controls.Add(footer,0,4);
        Controls.Add(root);

        _host.Text=WeatherMonitor.QWeatherApiHost;
        _city.Text=WeatherMonitor.City;
        _autoLocation.Checked=WeatherMonitor.AutoLocation;
        _manualLocation.Checked=!_autoLocation.Checked;
        _latitude=WeatherMonitor.Latitude; _longitude=WeatherMonitor.Longitude;
        UiText.BindPlaceholder(_apiKey,WeatherMonitor.HasQWeatherApiKey ? "weather.saved_key" : "weather.key_placeholder");
        _qweather.Checked=WeatherMonitor.Provider=="qweather";_free.Checked=!_qweather.Checked;
        UpdateSourceState();
        UpdateLocationState();
        _autoLocation.CheckedChanged+=(_,_)=>{UpdateLocationState();ClearAttributions();_status.Visible=false;};
        _qweather.CheckedChanged+=(_,_)=>{UpdateSourceState();ClearAttributions();_status.Visible=false;};
        _locate.Click+=async(_,_)=>await OnLocateClick();
        _test.Click+=async(_,_)=>await TestConnection();
        _save.Click+=async(_,_)=>await SaveSettings();
        AcceptButton=_save; CancelButton=cancel;
        cancel.CausesValidation=false;
        cancel.Click+=(_,_)=>Close();
        SettingsWindow.FitScreen(this);
        UiText.Bind(this,target=>target.FitScrollRange(),"scroll-range");
        ResumeLayout(true);
    }

    void FitScrollRange()
    {
        if(_fittingScroll||_body.IsDisposed)return;_fittingScroll=true;
        try {
            int bottom=_body.Controls.Cast<Control>().Where(control=>control.Visible).Select(control=>control.Bottom+control.Margin.Bottom-_body.AutoScrollPosition.Y).DefaultIfEmpty(0).Max()+_body.Padding.Bottom;
            if(_body.AutoScrollMinSize.Height!=bottom)_body.AutoScrollMinSize=new(0,bottom);
        }finally{_fittingScroll=false;}
    }

    static Label SourceNote(string key,Padding margin){var label=new Label{AutoSize=true,ForeColor=Color.FromArgb(90,106,123),Margin=margin};return key.Length==0?label:UiText.Localize(label,key);}
    string SelectedProvider=>_qweather.Checked?"qweather":"open-meteo";
    void UpdateSourceState()=>_credentials.Visible=_qweather.Checked;

    void UpdateLocationState()
    {
        _city.Enabled=!_busy&&!_autoLocation.Checked;
        _cityGroup.Visible=!_autoLocation.Checked;
        _locationRow.Visible=_autoLocation.Checked;
        _locate.Enabled=!_busy&&_autoLocation.Checked;
        _locate.Visible=_autoLocation.Checked;
        UiText.SetText(_locate,_settingsOpened?"weather.relocate"
            : (_permissionDenied||_weather.LocationNeedsPermission)&&_positionVerifiedAt==default?"weather.reauthorize":"weather.locate");
        UiText.SetText(_location,_positionVerifiedAt!=default?"weather.located_ready"
            : _settingsOpened?"weather.allow_then_locate"
            : _permissionDenied?"weather.denied"
            : _latitude!=0||_longitude!=0 ? _weather.LocationNeedsPermission?"weather.expired":_weather.LocationStatus.Contains("不可用")?"weather.location_unavailable":"weather.check_on_save"
            : "weather.location_needed");
    }

    async Task OnLocateClick()
    {
        if(_busy)return;
        if(!_settingsOpened&&_positionVerifiedAt==default&&(_permissionDenied||_weather.LocationNeedsPermission)) {
            using var prompt=new BridgeConfirmationDialog(UiText.Get("weather.permission_title"),UiText.Get("weather.permission_question"),
                UiText.Get("weather.permission_body"),
                UiText.Get("weather.permission_denied_note"),
                UiText.Get("weather.request_permission"),UiText.Get("common.cancel"),settingsText:UiText.Get("weather.location_settings"));
            var choice=prompt.ShowDialog(this);
            if(choice==DialogResult.Retry) {
                SetBusy(true,"weather.opening_settings");
                try {
                    _settingsOpened=await _openLocationSettings();
                    if(!IsDisposed)UiText.SetText(_status,_settingsOpened?"weather.settings_opened":"weather.settings_failed");
                }
                catch(Exception ex) { if(!IsDisposed)UiText.SetText(_status,"weather.settings_error",ex.Message); }
                finally { if(!IsDisposed)SetBusy(false); }
                return;
            }
            if(choice!=DialogResult.OK)return;
        }
        await Locate();
    }

    internal async Task Locate()
    {
        if(_busy)return;
        SetBusy(true,"weather.locating_windows");
        try {
            var result=await _locatePosition();
            if(IsDisposed)return;
            _latitude=result.Latitude; _longitude=result.Longitude;
            _permissionDenied=_settingsOpened=false;
            _positionVerifiedAt=DateTimeOffset.UtcNow;
            UpdateLocationState();
            UiText.SetText(_status,"weather.located_test");
        }
        catch(UnauthorizedAccessException) {
            if(IsDisposed)return;
            _positionVerifiedAt=default;
            _permissionDenied=true;
            _settingsOpened=false;
            UiText.SetText(_status,"weather.permission_missing");
        }
        catch(Exception ex) { if(!IsDisposed)UiText.SetRawText(_status,ex.Message.Trim()); }
        finally { if(!IsDisposed)SetBusy(false); }
    }

    async Task TestConnection()
    {
        if(_busy)return;
        SetBusy(true,"weather.testing");
        try {
            var snapshot=await _weather.TestSettings(_host.Text,_apiKey.Text,_city.Text,_autoLocation.Checked,_latitude,_longitude,SelectedProvider);
            if(!IsDisposed) {
                UiText.SetText(_status,"weather.test_result",snapshot.Source=="open-meteo"?"Open-Meteo":"QWeather",snapshot.City,snapshot.Condition,snapshot.Temperature.ToString("F0"),snapshot.AirQuality);
                var entries=snapshot.Source=="qweather"?snapshot.QWeatherAttributions():[];
                _attributions.Text=string.Join(Environment.NewLine,entries);
                _attributions.Visible=entries.Length>0;
            }
        }
        catch(Exception ex) { if(!IsDisposed)UiText.SetRawText(_status,ex.Message.Trim()); }
        finally { if(!IsDisposed)SetBusy(false); }
    }

    internal async Task SaveSettings()
    {
        if(_busy)return;
        _status.Visible=true;
        if(!_autoLocation.Checked&&string.IsNullOrWhiteSpace(_city.Text)) {UiText.SetText(_status,"weather.enter_region");return;}
        bool automatic=_autoLocation.Checked;
        SetBusy(true,automatic?"weather.verifying_location":"weather.saving");
        try {
            // Persisted coordinates are not proof that this executable is authorized.
            // Request access on the foreground UI thread before accepting auto mode.
            if(automatic&&DateTimeOffset.UtcNow-_positionVerifiedAt>TimeSpan.FromMinutes(1)) {
                _positionVerifiedAt=default;
                var position=await _locatePosition();
                if(IsDisposed)return;
                _latitude=position.Latitude;_longitude=position.Longitude;
                _positionVerifiedAt=DateTimeOffset.UtcNow;
            }
            _weather.ApplySettings(_host.Text,_city.Text,_autoLocation.Checked,_latitude,_longitude,_apiKey.Text,SelectedProvider);
            DialogResult=DialogResult.OK; Close();
        }
        catch(UnauthorizedAccessException) when(automatic&&_positionVerifiedAt==default) {
            if(!IsDisposed){_permissionDenied=true;_settingsOpened=false;UiText.SetText(_status,"weather.unsaved_permission");}
        }
        catch(Exception ex) {if(!IsDisposed){_positionVerifiedAt=default;UiText.SetText(_status,"weather.unsaved_error",ex.Message.Trim());}}
        finally {if(!IsDisposed)SetBusy(false);}
    }

    void ClearAttributions() { _attributions.Visible=false; _attributions.Clear(); }

    void SetBusy(bool busy,string message=null)
    {
        _busy=busy;
        _autoLocation.Enabled=_manualLocation.Enabled=_free.Enabled=_qweather.Enabled=_host.Enabled=_apiKey.Enabled=_test.Enabled=_save.Enabled=!busy;
        UpdateLocationState();
        if(message!=null){ClearAttributions();UiText.SetText(_status,message);_status.Visible=true;}
        UseWaitCursor=busy;
    }

    internal void UsePreviewData()
    {
        _host.Text="example.qweatherapi.com"; _city.Text="南京市秦淮区"; _apiKey.Clear();
        UiText.BindPlaceholder(_apiKey,"weather.saved_key"); _autoLocation.Checked=true;_qweather.Checked=true;
        _latitude=32; _longitude=119; UpdateLocationState();
        UiText.SetText(_location,"weather.location_unavailable");
    }
}
