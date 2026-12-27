namespace AIBotBridge;
internal sealed record NotificationOptions(bool Completion=true,bool Attention=true,bool Quota=true,bool Sound=true,bool Quiet=false,int QuietStart=1320,int QuietEnd=480,bool Health=true)
{
    internal void Validate(){if(QuietStart is <0 or >=1440||QuietEnd is <0 or >=1440||Quiet&&QuietStart==QuietEnd)throw new InvalidOperationException("勿扰开始和结束时间须不同。");}
    internal bool IsQuiet(DateTime local){int minute=local.Hour*60+local.Minute;return Quiet&&(QuietStart<QuietEnd?minute>=QuietStart&&minute<QuietEnd:minute>=QuietStart||minute<QuietEnd);}
}
internal enum NotificationOutcome { OnDevice, Disabled, Quiet, Coalesced, Requested, BackupSound, SoundOff, Shown }
internal sealed record NotificationEntry(DateTimeOffset At,string Kind,string Title,NotificationOutcome Result)
{
    internal string OutcomeKey => Result switch { NotificationOutcome.OnDevice=>"notice.on_device",NotificationOutcome.Disabled=>"notice.disabled",NotificationOutcome.Quiet=>"notice.quiet_result",NotificationOutcome.Coalesced=>"notice.coalesced",NotificationOutcome.BackupSound=>"notice.backup_sound",NotificationOutcome.SoundOff=>"notice.sound_off",NotificationOutcome.Shown=>"notice.shown",_=>"notice.requested" };
    // Preserve the original diagnostic contract; language only affects presentation.
    internal string Outcome => UiText.Get(OutcomeKey,"zh-CN");
    internal string DisplayOutcome => UiText.Get(OutcomeKey);
}
internal sealed record NotificationDecision(bool Show,bool Sound);
internal sealed partial class Tab5Service
{
    // Delivery follows fresh authenticated traffic, not a configured device entry.
    // Device mute remains an intentional silence, rather than waking PC audio.
    internal bool CompletionNoticeAvailable {
        get {long now=Environment.TickCount64;bool Fresh(long at)=>at>0&&now-at<8000;
            return Fresh(Interlocked.Read(ref _usbAckAt))||Fresh(Interlocked.Read(ref _wifiRequestAt))||Fresh(Interlocked.Read(ref _bleAckAt));}
    }
}
internal sealed class BridgeNotifications
{
    private NotificationOptions? _options;
    private readonly List<NotificationEntry> _history=[];
    private readonly Dictionary<string,DateTimeOffset> _seen=[];
    private readonly Dictionary<string,DateTimeOffset> _lastShown=[];
    private NotificationEntry? _pendingBalloon;
    internal string? Error {get;private set;}
    internal NotificationOptions Options {
        get{if(_options is not null)return _options;try{var value=UserPreferenceFile.Read<NotificationOptions>("notifications.json")??new();value.Validate();_options=value;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException){Error="提醒设置未能读取，暂用默认设置："+ex.Message;_options=new();}return _options;}
    }
    internal void Save(NotificationOptions value){value.Validate();UserPreferenceFile.Write("notifications.json",value);_options=value;Error=null;}
    internal NotificationEntry[] History=>_history.AsEnumerable().Reverse().ToArray();
    internal void BalloonShown() {
        if(_pendingBalloon is {} pending&&DateTimeOffset.Now-pending.At<TimeSpan.FromSeconds(30)) {
            int index=_history.IndexOf(pending);if(index>=0)_history[index]=pending with {Result=NotificationOutcome.Shown};
        }
        _pendingBalloon=null;
    }
    internal void IgnoreUntrackedBalloon()=>_pendingBalloon=null;
    internal NotificationDecision Evaluate(string kind,string key,string title,DateTimeOffset at,bool completionOnDevice=false,bool quotaEscalation=false) {
        if(kind is not ("completion" or "attention" or "quota" or "health"))throw new ArgumentException("Unknown notification kind");
        var options=Options;
        foreach(var old in _seen.Where(p=>at-p.Value>TimeSpan.FromHours(24)).Select(p=>p.Key).ToArray())_seen.Remove(old);
        string identity=kind+":"+key;if(_seen.ContainsKey(identity))return new(false,false);
        if(_seen.Count>=512)_seen.Remove(_seen.MinBy(p=>p.Value).Key);_seen[identity]=at;
        bool enabled=kind switch{"completion"=>options.Completion,"attention"=>options.Attention,"health"=>options.Health,_=>options.Quota};
        var outcome=kind=="completion"&&completionOnDevice?NotificationOutcome.OnDevice:!enabled?NotificationOutcome.Disabled:options.IsQuiet(at.LocalDateTime)?NotificationOutcome.Quiet:
            // A confirmed L4 following L3 is a distinct alert, even within five minutes.
            !(kind=="quota"&&quotaEscalation)&&_lastShown.TryGetValue(kind,out var previous)&&at-previous<TimeSpan.FromSeconds(kind=="quota"?300:10)?NotificationOutcome.Coalesced:NotificationOutcome.Requested;
        bool deliver=outcome==NotificationOutcome.Requested,show=deliver&&kind!="completion";if(deliver)_lastShown[kind]=at;
        if(deliver&&kind=="completion")outcome=options.Sound?NotificationOutcome.BackupSound:NotificationOutcome.SoundOff;
        var entry=new NotificationEntry(at,kind,title,outcome);_history.Add(entry);if(show)_pendingBalloon=entry;
        if(_history.Count>100)_history.RemoveAt(0);
        return new(show,deliver&&options.Sound&&kind is "completion" or "health");
    }
}
internal sealed class NotificationSettingsForm : Form
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    internal NotificationSettingsForm(BridgeNotifications notifications)
    {
        UiText.SetText(this,"notice.window");
        Font = SettingsWindow.BodyFont();
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(580, 400);
        MinimumSize = SizeFromClientSize(new(465, 320));
        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new(14, 6) };
        var settings = UiText.Localize(new TabPage { Text="提醒设置"  , BackColor = Color.White, Padding = new(16) },"notice.settings");
        var history = UiText.Localize(new TabPage { Text="提醒记录"  , BackColor = Color.White, Padding = new(8) },"notice.history");
        tabs.TabPages.AddRange([settings, history]);
        Padding = new(12);
        Controls.Add(tabs);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        settings.Controls.Add(layout);
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll=true };
        var options = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        options.ColumnStyles.Add(new(SizeType.Percent, 100));
        viewport.Controls.Add(options);
        layout.Controls.Add(viewport, 0, 0);

        var value = notifications.Options;
        Label Section(string key) => UiText.Localize(new Label { Text = UiText.Get(key), Font = SettingsWindow.SectionFont(), AutoSize = true, Margin = new(3, 4, 3, 6) },key);
        CheckBox Toggle(string key, bool enabled) => UiText.Localize(new CheckBox { Text = UiText.Get(key), Checked = enabled, AutoSize = true, Margin = new(3, 4, 3, 4) },key);
        var types = Section("notice.types");
        options.Controls.Add(types, 0, 0); options.SetColumnSpan(types, 1);
        var attention = Toggle("notice.attention", value.Attention);
        var quota = Toggle("notice.quota", value.Quota);
        var health = Toggle("notice.health", value.Health);
        var completion = Toggle("notice.completion", value.Completion);
        var typeChoices=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
        typeChoices.Controls.AddRange([attention,quota,health,completion]);options.Controls.Add(typeChoices,0,1);
        AdaptiveCheckLayout.Attach(typeChoices,attention,quota,health,completion);
        var delivery = Section("notice.delivery");
        delivery.Margin = new(3, 14, 3, 6);
        options.Controls.Add(delivery, 0, 2);
        var sound = Toggle("notice.sound", value.Sound);
        var quiet = Toggle("notice.quiet_result", value.Quiet);
        var soundChoices=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
        soundChoices.Controls.Add(sound);options.Controls.Add(soundChoices,0,3);AdaptiveCheckLayout.Attach(soundChoices,sound);
        DateTimePicker Time(int minute) => new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm",
            ShowUpDown = true, Value = DateTime.Today.AddMinutes(minute), Width = Math.Max(92,TextRenderer.MeasureText("00:00",Font).Width+SystemInformation.VerticalScrollBarWidth+16) };
        var start = Time(value.QuietStart); var end = Time(value.QuietEnd);
        var hours = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill };
        var quietChoices=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};quietChoices.Controls.Add(quiet);options.Controls.Add(quietChoices,0,4);AdaptiveCheckLayout.Attach(quietChoices,quiet);
        hours.Controls.AddRange([start, UiText.Localize(new Label { Text = "至", AutoSize = true, Anchor = AnchorStyles.Left },"notice.to"), end]);
        options.Controls.Add(hours, 0, 5);
        options.SizeChanged+=(_,_)=>viewport.AutoScrollMinSize=new(0,options.Height);
        start.Enabled = end.Enabled = quiet.Checked;
        quiet.CheckedChanged += (_, _) => start.Enabled = end.Enabled = quiet.Checked;

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new(0, 8, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100)); footer.ColumnStyles.Add(new(SizeType.AutoSize));
        var status = new Label { Text = notifications.Error, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SettingsWindow.Muted };
        var save = UiText.Localize(new Button { Text = "保存设置" },"notice.save");
        SettingsWindow.StyleButton(save, true);
        footer.Controls.Add(status, 0, 0); footer.Controls.Add(save, 1, 0); layout.Controls.Add(footer, 0, 1);
        save.Click += (_, _) => {
            try {
                notifications.Save(new(completion.Checked, attention.Checked, quota.Checked, sound.Checked, quiet.Checked,
                    start.Value.Hour*60+start.Value.Minute, end.Value.Hour*60+end.Value.Minute, health.Checked));
                UiText.SetText(status,"notice.saved");
            } catch (Exception ex) { UiText.SetRawText(status, ex.Message); }
        };

        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, BackgroundColor = Color.White };
        foreach (string key in new[] { "notice.time", "notice.notification", "notice.outcome" }) {
            var column=grid.Columns[grid.Columns.Add(key,UiText.Get(key))]; column.SortMode=DataGridViewColumnSortMode.NotSortable; UiText.Column(column,key);
        }
        grid.Columns[0].AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        history.Controls.Add(grid);
        var empty = UiText.Localize(new Label { Text = "暂无提醒记录", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = SettingsWindow.Muted },"notice.empty");
        history.Controls.Add(empty);
        NotificationEntry[] displayed = []; string displayedLanguage = "";
        void RefreshHistory()
        {
            var entries = notifications.History;
            empty.Visible = entries.Length == 0;
            grid.Visible = entries.Length > 0;
            if (displayed.SequenceEqual(entries) && displayedLanguage == UiText.Language) return;
            displayedLanguage = UiText.Language;
            displayed = entries;
            grid.Rows.Clear();
            foreach (var entry in entries) grid.Rows[grid.Rows.Add(entry.At.ToLocalTime().ToString("MM-dd HH:mm:ss"), entry.Title, entry.DisplayOutcome)].Tag=entry;
        }
        tabs.SelectedIndexChanged += (_, _) => {
            _timer.Enabled = tabs.SelectedTab == history;
            if (_timer.Enabled) RefreshHistory();
        };
        _timer.Tick += (_, _) => RefreshHistory();
        UiText.Bind(grid, target => { foreach (DataGridViewRow row in target.Rows) if (row.Tag is NotificationEntry entry) row.Cells[2].Value=entry.DisplayOutcome; }, "history");
        Shown += (_, _) => {
            // Size from the rendered font, tab header, footer and DPI-scaled controls.
            // Toggling quiet hours only changes availability, so the layout stays still.
            int chromeWidth = Width - viewport.ClientSize.Width;
            int chromeHeight = Height - viewport.ClientSize.Height;
            var hoursSize = hours.GetPreferredSize(Size.Empty);
            int minWidth = Math.Max(MinimumSize.Width, chromeWidth + hoursSize.Width + hours.Margin.Horizontal);
            int minHeight = chromeHeight + options.GetPreferredSize(new(viewport.ClientSize.Width, 0)).Height;
            MinimumSize = new(minWidth, minHeight);
        };
        SettingsWindow.FitScreen(this);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
