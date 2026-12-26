using System.Drawing.Imaging;

namespace AIBotBridge;

internal static class UiLanguageSelfTest
{
    private static void Check(bool value,string reason){if(!value)throw new InvalidOperationException("UI_LANGUAGE: "+reason);}
    private static IEnumerable<Control> Children(Control root)=>root.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
    private sealed class OfflineSearch : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("v_hint=\"\";")});
    }
    private static string Draft(Form form)=>System.Text.Json.JsonSerializer.Serialize(Children(form).Select(control=>control switch {
        TextBox text when !text.ReadOnly=>"text:"+text.Text,
        ComboBox combo=>"option:"+combo.SelectedIndex,
        CheckBox checkbox=>"check:"+checkbox.Checked,
        RadioButton radio=>"radio:"+radio.Checked,
        NumericUpDown number=>"number:"+number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DateTimePicker date=>"date:"+date.Value.Ticks,
        _=>null
    }).Where(value=>value is not null));
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);UiText.Initialize("zh-CN");
        var store=new DeviceRegistryStore(Path.Combine(directory,"devices.json"));store.Migrate(null,false,false);
        store.Add(DeviceRegistryStore.Create(HardwareKind.Tab5,"保存 / current device {1}","001122334455"));
        using var menu=DeviceCenterMenu.Build(store.Snapshot,(_,_)=>{},_=>{});
        using var center=new DeviceCenterForm(store,_=>new(false,"离线","USB","0.2.327-ui"),(_,_)=>{},(_,_)=>Task.CompletedTask,()=>{},_=>{});
        center.ShowInTaskbar=false;center.StartPosition=FormStartPosition.Manual;center.Location=new(-20000,-20000);center.Show();
        var pages=Children(center).OfType<TabControl>().Single();pages.SelectedTab=pages.TabPages.Cast<TabPage>().Single(p=>p.Name=="bridge-settings");
        var selected=pages.SelectedTab;
        var control=Children(center).OfType<UiLanguageControl>().Single();
        var birthdaysBefore=System.Text.Json.JsonSerializer.Serialize(BirthdayStore.Load());
        using var editor=new BirthdaySettingsForm();UnsavedChanges.TrackKnown(editor);
        editor.ShowInTaskbar=false;editor.StartPosition=FormStartPosition.Manual;editor.Location=new(-20000,-20000);editor.Show();Application.DoEvents();
        var content=Children(editor).OfType<TextBox>().Single(field=>field.Name=="birthday-name");
        content.Text="草稿 Draft {0}{1}";
        var editorHandle=editor.Handle;var fingerprint=editor.EditFingerprint;
        Check(UnsavedChanges.HasChanges(editor),"Real birthday editor did not track its unsaved draft");
        string before=content.Text;
        void Capture(string name){center.PerformLayout();Application.DoEvents();using var image=new Bitmap(center.Width,center.Height);center.DrawToBitmap(image,new Rectangle(Point.Empty,center.Size));image.Save(Path.Combine(directory,name+".png"),ImageFormat.Png);}
        using var offlineHttp=new HttpClient(new OfflineSearch());
        var stockSettings=BridgeSettings.CreatePublicSelfTestSettings();
        using var stocks=new SettingsForm(stockSettings,includeDeviceSettings:false,search:new StockSearchService(offlineHttp));
        var agendaStore=new AgendaStore();var agendaBefore=System.Text.Json.JsonSerializer.Serialize(agendaStore.Snapshot());
        using var agenda=new AgendaForm(agendaStore);
        var voiceInitial=new Tab5VoiceSettings(true,"dji");int voiceWrites=0;
        using var voice=new Tab5VoiceSettingsForm(voiceInitial,()=>false,()=>voiceInitial,_=>voiceWrites++,preview:true,
            inspect:()=>Task.FromResult(new Tab5VoiceEnvironment([new("dji","DJI 原名 {0}"),new("builtin","麦克风 mic {0}{1}")],[],true,true,"zh-CN")));
        using var weather=new MigratedWeather.WeatherSettingsForm(new MigratedWeather.WeatherMonitor(),
            locatePosition:()=>throw new InvalidOperationException("Location I/O forbidden in language fixture"),openLocationSettings:()=>throw new InvalidOperationException("System settings forbidden in language fixture"));
        using var data=new DeviceDataForm(store,store.Snapshot.Devices.Single(device=>device.Kind==HardwareKind.Tab5).Id);
        using var pins=new Tab5TaskPinsForm([]);
        var extraEditors=new Form[]{stocks,agenda,voice,weather,data};
        pins.ShowInTaskbar=false;pins.StartPosition=FormStartPosition.Manual;pins.Location=new(-20000,-20000);pins.Show();
        foreach(var form in extraEditors){UnsavedChanges.Track(form);form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();}
        Application.DoEvents();
        var stockDraft=Children(stocks).OfType<TextBox>().Single(field=>field.Name=="stock-code");stockDraft.Text=before;
        var agendaDraft=Children(agenda).OfType<TextBox>().Single(field=>field.MaxLength==32);agendaDraft.Text=before;
        var weatherDraft=Children(weather).OfType<TextBox>().Single(field=>field.Name=="weather-city");weatherDraft.Text=before;
        var sourceDraft=Children(data).OfType<CheckBox>().First(field=>field.Name.StartsWith("source-",StringComparison.Ordinal));sourceDraft.Checked=!sourceDraft.Checked;
        var deviceRegistryBefore=System.Text.Json.JsonSerializer.Serialize(store.Snapshot);
        voice.SelectInput("builtin");voice.SelectProvider("windows");
        var stockMarket=Children(stocks).OfType<ComboBox>().Single(field=>field.Name=="stock-market");stockMarket.SelectedIndex=4;
        var extraHandles=extraEditors.Select(form=>form.Handle).ToArray();
        var extraDrafts=extraEditors.Select(Draft).ToArray();
        int localeSelectionEvents=0;
        foreach(var combo in extraEditors.SelectMany(Children).OfType<UiTextComboBox>())combo.SelectedIndexChanged+=(_,_)=>localeSelectionEvents++;
        Check(extraEditors.All(UnsavedChanges.HasChanges),"Actual editor draft was not dirty before switching");
        void CheckExtraEditors(){
            for(int i=0;i<extraEditors.Length;i++)Check(extraEditors[i].Handle==extraHandles[i]&&Draft(extraEditors[i])==extraDrafts[i]&&UnsavedChanges.HasChanges(extraEditors[i]),"Locale changed actual editor identity/body/options/dirty state");
            Check(ReferenceEquals(Children(stocks).OfType<TextBox>().Single(field=>field.Name=="stock-code"),stockDraft)&&stockDraft.Text==before&&agendaDraft.Text==before&&weatherDraft.Text==before,"Stock, agenda or weather text control/content replaced");
            Check(Children(voice).OfType<Label>().Single(label=>label.Name=="voice-availability").Text.Contains("麦克风 mic {0}{1}",StringComparison.Ordinal),"Locale restored an obsolete loading status or translated the device name");
            Check(localeSelectionEvents==0,"Relabeling an option fired a user selection event");
        }
        void CaptureEditors(string prefix){foreach(var form in extraEditors.Concat(new[]{pins})){form.PerformLayout();using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,prefix+"-"+form.GetType().Name+".png"),ImageFormat.Png);}using var birthday=new Bitmap(editor.Width,editor.Height);editor.DrawToBitmap(birthday,new Rectangle(Point.Empty,editor.Size));birthday.Save(Path.Combine(directory,prefix+"-BirthdaySettingsForm.png"),ImageFormat.Png);}
        using var services=new UiLanguageServicesValidation(directory);
        using var support=new UiLanguageSupportValidation(directory);
        using var remaining=new UiLanguageRemainingValidation(directory);
        using var tools=new UiLanguageToolsValidation(directory);
        Capture("zh-device-center");CaptureEditors("zh");services.Capture("zh");support.Capture("zh");remaining.Capture("zh");tools.Capture("zh");
        var switched=System.Diagnostics.Stopwatch.StartNew();
        control.Selector.SelectedIndex=1;Application.DoEvents();
        Console.WriteLine("DESKTOP_UI_SWITCH_MS direction=zh_to_en elapsed="+switched.ElapsedMilliseconds);
        Check(UiText.Language=="en"&&center.Text=="AI-bot · Device Center","Selection did not update the actual device center immediately");
        Check(pages.SelectedTab==selected&&content.Text==before&&!content.IsDisposed,"Switch replaced the current page or content");
        CheckEditor();CheckExtraEditors();services.CheckCurrent();support.Check();remaining.Check();tools.Check();
        Check(menu.Items[0].Text=="Device Center"&&menu.Items.Cast<ToolStripItem>().Any(i=>i.Text?.Contains("保存 / current device {1}")==true),"Menu or opaque device name changed incorrectly");
        Check(BridgeSettings.Load().Get(UiText.SettingKey)=="en","Fresh settings load did not retain the selection");
        Capture("en-device-center");CaptureEditors("en");services.Capture("en");support.Capture("en");remaining.Capture("en");tools.Capture("en");
        ValidateMinimumEditorLayouts(directory,store);UiLanguageSupportValidation.ValidateMinimumLayouts(directory);UiLanguageToolsValidation.ValidateMinimumLayouts(directory);
        using var failure=new UiLanguageControl(_=>(false,"simulated I/O"),"en");
        selected.Controls.Add(failure);failure.Selector.SelectedIndex=0;
        Check(UiText.Language=="en"&&failure.Selector.SelectedIndex==1&&failure.Receipt.Visible&&failure.Receipt.Text.StartsWith("Could not save",StringComparison.Ordinal),"Failed save applied a language or claimed success");
        selected.Controls.Remove(failure);
        switched.Restart();
        control.Selector.SelectedIndex=0;Application.DoEvents();
        Console.WriteLine("DESKTOP_UI_SWITCH_MS direction=en_to_zh elapsed="+switched.ElapsedMilliseconds);
        Check(UiText.Language=="zh-CN"&&center.Text=="AI-bot · 设备中心"&&content.Text==before,"Switch back changed content");
        CheckEditor();CheckExtraEditors();services.CheckCurrent();support.Check();remaining.Check();tools.Check();services.Cancel();support.Complete();remaining.Complete();tools.Complete();
        void CheckEditor(){Check(editor.Handle==editorHandle,"Real editor window identity changed");Check(ReferenceEquals(Children(editor).OfType<TextBox>().Single(field=>field.Name=="birthday-name"),content),"Real editor field identity changed");Check(editor.EditFingerprint==fingerprint,"Real editor draft changed");Check(UnsavedChanges.HasChanges(editor),"Real editor dirty state was reset");}
        var confirm=UnsavedChanges.Confirm;bool cancelled=false;
        try{UnsavedChanges.Confirm=form=>{cancelled=ReferenceEquals(form,editor);return true;};((Button)editor.CancelButton!).PerformClick();}
        finally{UnsavedChanges.Confirm=confirm;}
        Check(cancelled&&editor.IsDisposed&&System.Text.Json.JsonSerializer.Serialize(BirthdayStore.Load())==birthdaysBefore,"Cancel saved the real editor or skipped its draft guard");
        var folder=Path.Combine(directory,"settings-contract");
        var settings=BridgeSettings.CreatePublicSelfTestSettings();
        Check(settings.SaveEditable(new Dictionary<string,string>{{UiText.SettingKey,"en"}},out _,folder),"Settings save");
        Check(BridgeSettings.LoadCurrentFromDirectory(folder).Get(UiText.SettingKey)=="en","Settings restart load");
        var oldWindow=BridgeSettings.CreatePublicSelfTestSettings();
        Check(oldWindow.SaveEditable(new Dictionary<string,string>{{"stock_symbols","sz399001"}},out _,folder)&&BridgeSettings.LoadCurrentFromDirectory(folder).Get(UiText.SettingKey)=="en","An older settings editor overwrote the language preference");
        var bytes=File.ReadAllBytes(Path.Combine(folder,"settings.json"));
        Check(!settings.SaveEditable(new Dictionary<string,string>{{UiText.SettingKey,"fr"}},out _,folder)&&File.ReadAllBytes(Path.Combine(folder,"settings.json")).SequenceEqual(bytes),"Invalid locale damaged stored settings");
        int discarded=0;confirm=UnsavedChanges.Confirm;
        try{UnsavedChanges.Confirm=form=>{if(extraEditors.Contains(form))discarded++;return true;};foreach(var form in extraEditors){if(form.CancelButton is Button cancelButton)cancelButton.PerformClick();else form.Close();}}
        finally{UnsavedChanges.Confirm=confirm;}
        Check(discarded==extraEditors.Length&&extraEditors.All(form=>form.IsDisposed)&&voiceWrites==0&&System.Text.Json.JsonSerializer.Serialize(agendaStore.Snapshot())==agendaBefore&&System.Text.Json.JsonSerializer.Serialize(store.Snapshot)==deviceRegistryBefore,"Cancelling actual advanced editors changed storage or skipped dirty checks");
        center.Close();Console.WriteLine("DESKTOP_UI_ADVANCED_OK birthday agenda stocks weather data voice pins real_windows opaque_drafts stable_options no_selection_events dirty_cancel_no_save");Console.WriteLine("DESKTOP_UI_NATIVE_OK immediate_selection persistence failure_preserved real_editor_identity_body_dirty_cancel_unchanged_store menu current_page");
    }
    private static void ValidateMinimumEditorLayouts(string directory,DeviceRegistryStore store)
    {
        foreach(float scale in new[]{1f,1.75f}) {
            using var http=new HttpClient(new OfflineSearch());
            using var stocks=new SettingsForm(BridgeSettings.CreatePublicSelfTestSettings(),includeDeviceSettings:false,search:new StockSearchService(http));
            using var weather=new MigratedWeather.WeatherSettingsForm(new MigratedWeather.WeatherMonitor(),
                locatePosition:()=>throw new InvalidOperationException("Location forbidden in layout fixture"),openLocationSettings:()=>throw new InvalidOperationException("Settings forbidden in layout fixture"));
            using var data=new DeviceDataForm(store,store.Snapshot.Devices.Single(d=>d.Kind==HardwareKind.Tab5).Id);
            var forms=new Form[]{stocks,weather,data};
            foreach(var form in forms) {
                form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);
                if(scale!=1) { float size=form.Font.Size;form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(scale,scale));form.Font=new Font(form.Font.FontFamily,size*scale,form.Font.Style); }
                form.Size=form.MinimumSize;form.Show();
            }
            for(int i=0;i<6;i++)Application.DoEvents();
            var list=Children(stocks).OfType<ListView>().Single(view=>view.Items.Count>0);
            Children(stocks).OfType<Panel>().Single(panel=>panel.Name=="stock-editor-viewport").ScrollControlIntoView(list);
            for(int i=0;i<6;i++)Application.DoEvents();
            foreach(ListViewItem item in list.Items)Check(list.Columns[1].Width>=TextRenderer.MeasureText(item.SubItems[1].Text,list.Font).Width,"Minimum stock market column clips its actual label");
            var first=list.RectangleToScreen(list.Items[0].Bounds);bool rowVisible=list.Items[0].Bounds.Bottom<=list.ClientSize.Height;
            for(Control? parent=list.Parent;parent is not null;parent=parent.Parent) {
                var clip=parent.RectangleToScreen(parent.ClientRectangle);rowVisible&=first.Top>=clip.Top-1&&first.Bottom<=clip.Bottom+1;
            }
            if(!rowVisible) { using var failed=new Bitmap(stocks.Width,stocks.Height);stocks.DrawToBitmap(failed,new Rectangle(Point.Empty,stocks.Size));failed.Save(Path.Combine(directory,"failed-minimum-watchlist.png"),ImageFormat.Png); }
            Check(rowVisible,$"Minimum watchlist clips the first complete row; item={list.Items[0].Bounds};client={list.ClientSize};size={list.Size};minimum={list.MinimumSize};parent={list.Parent?.ClientSize}");
            var music=Children(data).OfType<CheckBox>().Single(box=>box.Name=="source-music");
            Check(music.Width>=music.GetPreferredSize(Size.Empty).Width,"Minimum data checkbox clips Music information");
            var viewport=Children(weather).OfType<FlowLayoutPanel>().Single(panel=>panel.Name=="weather-body");
            var fallback=Children(weather).OfType<Label>().Single(label=>label.Name=="weather-fallback");
            viewport.ScrollControlIntoView(fallback);for(int i=0;i<6;i++)Application.DoEvents();
            var visible=viewport.RectangleToClient(fallback.RectangleToScreen(fallback.ClientRectangle));
            Check(visible.Top>=-1&&visible.Bottom<=viewport.ClientSize.Height+1,"Minimum weather fallback is not fully reachable by scrolling");
            foreach(var form in forms) {
                using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                string name="en-minimum-"+form.GetType().Name+"-synthetic-"+scale.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture);
                bitmap.Save(Path.Combine(directory,name+".png"),ImageFormat.Png);
                var metadata=System.Text.Json.JsonSerializer.Serialize(new{form.DeviceDpi,FontPixels=form.Font.Height,Scale=scale,form.Size,form.MinimumSize});File.WriteAllText(Path.Combine(directory,name+".json"),metadata);Console.WriteLine("DESKTOP_UI_MINIMUM_RENDER "+metadata);form.Close();
            }
        }
        Console.WriteLine("DESKTOP_UI_MINIMUM_LAYOUT_OK stock_market_width weather_fallback_scroll data_music_label actual_controls synthetic_scale_1_1.75 not_monitor_dpi_evidence");
    }
}
