using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Production windows with explicit offline dependencies. Never invokes save,
// browser login, notification delivery, download, installation or device I/O.
internal sealed class UiLanguageServicesValidation : IDisposable
{
    private sealed class OfflineCatalog : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content=new StringContent("[]") });
    }
    private readonly string _directory;
    private readonly UpdateService _updates = new(new OfflineCatalog());
    private readonly BridgeNotifications _notifications = new();
    private readonly Form[] _forms, _draftForms;
    private readonly Dictionary<string,string> _files;
    private readonly IntPtr[] _handles;
    private readonly string[] _drafts;
    private readonly ConfigurationBackupForm _backup;
    private readonly UpdateCenterForm _update;
    private readonly DataGridView _selection, _updateRows;
    private readonly int _updateRow;
    private int _selectionEvents, _restores, _installs;
    private bool _closed;
    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
    private static string Draft(Form form) => JsonSerializer.Serialize(Children(form).Select(c=>c switch {
        TextBox text when !text.ReadOnly => "text:"+text.Text,
        ComboBox combo => "option:"+combo.SelectedIndex,
        CheckBox box => "check:"+box.Checked,
        NumericUpDown number => "number:"+number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DateTimePicker date => "date:"+date.Value.Ticks,
        _=>null }).Where(v=>v is not null));
    private static void Check(bool value,string message) { if(!value)throw new InvalidOperationException("UI_LANGUAGE_SERVICES: "+message); }
    private static string Bytes(string path) => File.Exists(path)?Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))):"absent";
    internal UiLanguageServicesValidation(string directory)
    {
        _directory=directory;
        _files=new[]{"notifications.json","runtime-health.json"}.ToDictionary(UserPreferenceFile.PathFor,path=>Bytes(path));
        _notifications.Evaluate("attention","fixture","原始任务 Draft {0}{1}",new DateTimeOffset(2026,12,8,12,0,0,TimeSpan.Zero));
        var notices=new NotificationSettingsForm(_notifications);
        var runtime=new RuntimeHealthForm(new RuntimeHealthService(()=>null),()=>null);
        var accounts=MigratedDomestic.DomesticQuotaAuthForm.CreateLanguageValidation();
        _backup=new ConfigurationBackupForm(()=>_restores++);
        _update=new UpdateCenterForm(()=>[new("bridge","原始设备 Device {0}","0.6.43","offline",true,"bridge","",true),
            new("tab5","TAB5 原名 {1}","0.2.327-ui","offline",true,"upgrade-tab5","",false)],(_,_)=>{_installs++;throw new InvalidOperationException("Installation forbidden in language fixture");},_updates);
        var confirmation=new DesktopUpgradeConfirmation("0.6.43","9.0.0");
        _forms=[accounts,notices,runtime,_backup,_update,confirmation]; _draftForms=[accounts,notices,runtime];
        foreach(var form in _forms) { form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);if(_draftForms.Contains(form))UnsavedChanges.Track(form);form.Show(); }
        Application.DoEvents();
        foreach(var field in Children(accounts).OfType<TextBox>().Where(f=>f.Name.StartsWith("account-",StringComparison.Ordinal)))field.Text="草稿 Draft {0}{1}";
        var notificationOption=Children(notices).OfType<CheckBox>().First();notificationOption.Checked=!notificationOption.Checked;
        var number=Children(runtime).OfType<NumericUpDown>().First();number.Value=number.Value==number.Minimum?number.Minimum+1:number.Minimum;
        var settings=new Dictionary<string,string> { ["display_mode"]="auto",["display_cycle_enabled"]="1",["display_cycle_interval_seconds"]="15",
            ["display_cycle_pages"]="codex,weather",["screensaver_timeout_minutes"]="10",["weather_animation"]="robot",["stock_symbols"]="usAAPL" };
        var before=new ConfigurationArchive(1,DateTimeOffset.UnixEpoch,settings,[new("原始生日 Birthday {0}",1,2,false,false,3)]);
        var after=before with { Birthdays=[new("备份姓名 Backup {1}",2,3,true,false,1)] };
        _backup.ShowBackup(after,before);
        _selection=Children(_backup).OfType<DataGridView>().Single();_selection.Rows[0].Cells[0].Value=true;
        _updateRows=Children(_update).OfType<DataGridView>().Single();_updateRows.CurrentCell=_updateRows[0,1];_updateRow=_updateRows.CurrentCell!.RowIndex;
        _handles=_forms.Select(f=>f.Handle).ToArray();_drafts=_draftForms.Select(Draft).ToArray();
        foreach(var combo in _forms.SelectMany(Children).OfType<UiTextComboBox>())combo.SelectedIndexChanged+=(_,_)=>_selectionEvents++;
        Check(_draftForms.All(UnsavedChanges.HasChanges),"Actual service editor drafts were not dirty");
        CheckCurrent();
    }
    internal void CheckCurrent()
    {
        Check(_forms.Select(f=>f.Handle).SequenceEqual(_handles),"Locale replaced a service window");
        Check(_draftForms.Select(Draft).SequenceEqual(_drafts)&&_draftForms.All(UnsavedChanges.HasChanges),"Locale changed credentials, options or dirty state");
        Check(_selection.Rows[0].Cells[0].Value is true && _updateRows.CurrentCell?.RowIndex==_updateRow,"Locale changed backup or update selection");
        Check(_selectionEvents==0,"Relabel fired an account selection event");
        Check(_notifications.History.Single().Title=="原始任务 Draft {0}{1}" && _notifications.History.Single().Outcome=="已请求通知","Locale changed notification history semantics/content");
        foreach(var reason in Enum.GetValues<UpdateBlock>())Check(UiText.Get(UpdateService.BlockKey(reason))!=UpdateService.BlockKey(reason),"Unknown update reason resource");
    }
    internal void Capture(string prefix)
    {
        foreach(var form in _forms) {
            var tabs=Children(form).OfType<TabControl>().FirstOrDefault();int selected=tabs?.SelectedIndex??0;
            int pages=tabs?.TabCount??1;
            for(int index=0;index<pages;index++) {
                if(tabs is not null)tabs.SelectedIndex=index;
                Application.DoEvents();form.PerformLayout();
                CheckLongLabels(form);
                using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                bitmap.Save(Path.Combine(_directory,prefix+"-services-"+form.GetType().Name+"-"+index+".png"),ImageFormat.Png);
            }
            if(prefix=="en"&&form is NotificationSettingsForm or RuntimeHealthForm) {
                var original=form.Size;form.Size=form.MinimumSize;
                if(tabs is not null)tabs.SelectedIndex=form is RuntimeHealthForm?1:0;
                Application.DoEvents();form.PerformLayout();CheckLongLabels(form);
                using(var minimum=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(minimum,new Rectangle(Point.Empty,form.Size));minimum.Save(Path.Combine(_directory,"en-minimum-services-"+form.GetType().Name+".png"),ImageFormat.Png);}
                foreach(var scroll in Children(form).OfType<ScrollableControl>().Where(c=>c.Visible&&c.AutoScroll))scroll.AutoScrollPosition=new Point(0,int.MaxValue);
                Application.DoEvents();
                using(var bottom=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bottom,new Rectangle(Point.Empty,form.Size));bottom.Save(Path.Combine(_directory,"en-minimum-bottom-services-"+form.GetType().Name+".png"),ImageFormat.Png);}
                foreach(var scroll in Children(form).OfType<ScrollableControl>().Where(c=>c.AutoScroll))scroll.AutoScrollPosition=Point.Empty;
                form.Size=original;
            }
            if(tabs is not null)tabs.SelectedIndex=selected;
        }
    }
    private static void CheckLongLabels(Form form)
    {
        foreach(var box in Children(form).OfType<CheckBox>().Where(c=>c.Visible&&!c.AutoSize)) {
            int textWidth=Math.Max(1,box.Width-box.Font.Height-12);
            int required=TextRenderer.MeasureText(box.Text,box.Font,new Size(textWidth,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
            Check(box.Height>=required,"Long checkbox text is vertically clipped: "+box.Text);
            Check(box.Parent is not null&&box.Right<=box.Parent.ClientSize.Width,"Long checkbox exceeds its layout column: "+box.Text);
        }
        foreach(var choice in Children(form).OfType<ComboBox>().Where(c=>c.Visible&&c.Name is "account-product-choice" or "account-source-choice")) {
            int text=TextRenderer.MeasureText(choice.Text,choice.Font).Width+SystemInformation.VerticalScrollBarWidth+12;
            Check(choice.Width>=text,"Selected account source title is clipped: "+choice.Text);
        }
    }
    internal void Cancel()
    {
        CheckCurrent();var confirm=UnsavedChanges.Confirm;int discarded=0;
        try { UnsavedChanges.Confirm=form=>{if(_draftForms.Contains(form))discarded++;return true;};foreach(var form in _forms)form.Close(); }
        finally { UnsavedChanges.Confirm=confirm; }
        _closed=true;
        Check(discarded==_draftForms.Length && _forms.All(f=>f.IsDisposed),"Service editor cancel skipped guards or left windows open");
        Check(_files.All(p=>Bytes(p.Key)==p.Value)&&_restores==0&&_installs==0,"Language or cancel wrote service settings or invoked an action");
        Console.WriteLine("DESKTOP_UI_SERVICES_OK accounts notifications backup runtime updates install_confirmation real_windows opaque_credentials stable_selection dirty_cancel_no_save offline_only");
        Console.WriteLine("DESKTOP_UI_LONG_LABEL_LAYOUT_OK account_source notification_options runtime_options actual_controls minimum_scroll");
    }
    public void Dispose() { if(!_closed)foreach(var form in _forms)form.Dispose();_updates.Dispose(); }
}
