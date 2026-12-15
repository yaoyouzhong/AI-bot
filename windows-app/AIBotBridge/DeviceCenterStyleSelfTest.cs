using System.Net;
using System.Text.Json;
namespace AIBotBridge;

// Real Forms with an isolated profile and offline callbacks. No saves, pairing,
// microphone capture, firmware writes or vendor browser initialization.
internal static class DeviceCenterStyleSelfTest
{
    internal static void Run(string directory,string? only=null) {
        Directory.CreateDirectory(directory);Exception? failure=null;
        using var loop=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new(1,1)};
        loop.Shown+=async(_,_)=>{try{await CaptureAll();}catch(Exception ex){failure=ex;}finally{loop.Close();}};
        Application.Run(loop);if(failure is not null)throw new InvalidOperationException("Device Center style validation failed",failure);
        Console.WriteLine("DEVICE_CENTER_STYLE_OK all child windows and nested tabs; 100/150/200 percent default and minimum layouts, text and controls checked; isolated offline profile, no settings saved or hardware written");

        async Task CaptureAll() {
            var store=new DeviceRegistryStore(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"style-fixtures","devices.json"));store.Migrate(null,false,false);
            var tab=DeviceRegistryStore.Create(HardwareKind.Tab5,"M5Stack TAB5","001122334455");var esp=DeviceRegistryStore.Create(HardwareKind.Esp8266,"ESP8266 小屏",null);store.Add(tab);store.Add(esp);
            using var tab5=new Tab5Service();tab5.UsbDevices=()=>[];
            using var voice=new Tab5VoiceHost(new Tab5VoiceSettings());
            tab5.AttachVoice(voice);
            var weather=new MigratedWeather.WeatherMonitor();
            var display=new Tab5DisplaySettings("12345678",75,35,false,-1,true,15,5,true,[1,1,1,1,1,1,1,0],[0,1,2,3,4,5,6,7]);
            var notifications=new BridgeNotifications();notifications.Evaluate("completion","fixture","任务完成",DateTimeOffset.Now);
            var sources=new[]{"天气","股票","Codex 额度","Claude 额度","DeepSeek 额度","智谱额度","通义千问额度","Kimi 额度"};
            using var updates=new UpdateService(new UpdateSelfTest.Handler{Reply=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("[]")})});
            UpdateDevice[] devices=[new("bridge","电脑端 AI-bot","0.6.3","运行中",true,"bridge","安装程序"),new("tab5","M5Stack TAB5","0.2.156-ui","在线",true,"upgrade-tab5","在设备上确认",true)];
            var pages=new List<(string Name,Func<Form> Create,Action<Form>? Prepare)> {
                ("devices",Center,f=>((DeviceCenterForm)f).ShowPage("devices")),
                ("devices-work-area",Center,f=>((DeviceCenterForm)f).ShowPage("devices")),
                ("tab-wifi-bridge-pending",()=>CenterWith(new(true,"在线","USB","0.2.204-ui",Usb:"已连接",Wifi:"已联网 · 桥接未通",Bluetooth:"已连接")),null),
                ("tab-wifi-bridge-ready",()=>CenterWith(new(true,"在线","Wi-Fi","0.2.204-ui",Usb:"未连接",Wifi:"已联网 · 桥接正常",Bluetooth:"未连接")),null),
                ("tab-wifi-offline",()=>CenterWith(new(true,"在线","USB","0.2.204-ui",Usb:"已连接",Wifi:"未联网",Bluetooth:"已连接")),null),
                ("tab-wifi-unknown",()=>CenterWith(new(false,"离线","无","0.2.204-ui",Usb:"未连接",Wifi:"等待设备回报",Bluetooth:"未连接")),null),
                ("esp-usb-interrupted",()=>CenterWith(new(true,"在线","Wi-Fi","0.5.1",Usb:"COM7 · 连接中断",Wifi:"已连接")),f=>((DeviceCenterForm)f).SelectDevice(esp.Id)),
                ("esp-usb-missing",()=>CenterWith(new(true,"在线","Wi-Fi","0.5.1",Usb:"未找到已绑定的 USB 设备",Wifi:"已连接")),f=>((DeviceCenterForm)f).SelectDevice(esp.Id)),
                ("esp-usb-connected",()=>CenterWith(new(true,"在线","USB","0.5.1",Usb:"已连接",Wifi:"待命")),f=>((DeviceCenterForm)f).SelectDevice(esp.Id)),
                ("tab-usb-connecting",()=>CenterWith(new(true,"在线","Wi-Fi","0.2.156-ui",Usb:"正在连接 COM9",Wifi:"已连接",Bluetooth:"未连接")),f=>((DeviceCenterForm)f).SelectDevice(tab.Id)),
                ("accounts",Center,f=>((DeviceCenterForm)f).ShowPage("accounts")),
                ("bridge-settings",Center,f=>((DeviceCenterForm)f).ShowPage("bridge-settings")),
                ("add-device",()=>new AddDeviceForm(new(1,true,false,false,[]),preview:true),null),
                ("add-device-complete",()=>new AddDeviceForm(store.Snapshot,preview:true),null),
                ("tab5-data",()=>new DeviceDataForm(store,tab.Id),null),
                ("esp-data",()=>new DeviceDataForm(store,esp.Id),null),
                ("display",()=>new Tab5DisplaySettingsForm((_,_)=>Task.FromResult(display)),null),
                ("esp-display",()=>new CycleSettingsForm(()=>Task.FromException<UsbDeviceInfo>(new IOException("USB 未连接")),_=>false),null),
                ("appearance",()=>new DeviceAppearanceForm("robot",_=>{},_=>{},_=>{},_=>{}),null),
                ("esp-connection",()=>new LegacyDeviceSettingsForm(view:()=>new(true,"在线","USB","0.5.1",Usb:"已连接",Wifi:"待命",Transport:"USB"),resetNetwork:()=>{},usbReady:()=>true,details:()=>{},fallback:()=>{}),null),
                ("birthday",()=>new BirthdaySettingsForm(preview:true),null),
                ("task-pins",()=>new Tab5TaskPinsForm(Enumerable.Range(0,12).Select(i=>new Tab5CodexTask(Guid.NewGuid().ToString(),i%2==0?"继续 Windows 功能对齐开发，检查语音识别、电脑校对后发送及任务排队状态":"检查任务回复与待处理操作",i%2==0?"AI-bot":"M5Stack TAB5",0)).ToArray()),null),
                ("voice",()=>voice.CreateSettings(preview:true),null),
                ("model-accounts",()=>new DomesticQuotaAuthForm(null!,initializeBrowser:false),null),
                ("weather",()=>new MigratedWeather.WeatherSettingsForm(weather),null),
                ("stocks",()=>new SettingsForm(includeDeviceSettings:false,quotes:[]),null),
                ("quota-history",()=>new QuotaTrendForm(),null),
                ("status",()=>new BridgeStatusForm(()=>new([new("M5Stack TAB5","在线","Wi-Fi","0.2.156-ui"),new("ESP8266 小屏","在线","USB","0.5.1")],sources.Select(s=>new BridgeDataStatus(s,"数据可用","10-09 23:00:00")).ToArray(),2,null)),null),
                ("updates",()=>new UpdateCenterForm(()=>devices,(_,_)=>Task.FromResult(true),updates),null),
                ("art-gallery",()=>new GalleryPackForm(updates),null),
                ("configuration-backup",()=>new ConfigurationBackupForm(()=>{}),null),
                ("configuration-review",()=>new ConfigurationBackupForm(()=>{}),form=>{
                    var current=ConfigurationBackup.Capture();
                    var settings=new Dictionary<string,string>(current.Settings){["display_cycle_interval_seconds"]="60"};
                    ((ConfigurationBackupForm)form).ShowBackup(current with {Settings=settings},current);
                }),
                ("notifications",()=>new NotificationSettingsForm(notifications),null),
                ("notification-history",()=>new NotificationSettingsForm(notifications),form=>Descendants(form).OfType<TabControl>().Single().SelectedIndex=1),
                ("about",()=>new AboutForm(),null),
                ("pet-gallery",()=>new PetGalleryForm(_=>{},load:false),null),
                ("esp-flash",()=>new FirmwareFlashForm(preview:true),null),
                ("tab5-install",()=>new FirstInstallForm(HardwareKind.Tab5,tab5,preview:true,returnToAdd:false),null),
                ("tab5-install-restart",()=>new FirstInstallForm(HardwareKind.Tab5,tab5,preview:true,previewRestart:true),null),
                ("esp-install",()=>new FirstInstallForm(HardwareKind.Esp8266,preview:true),null),
                ("esp-install-restart",()=>new FirstInstallForm(HardwareKind.Esp8266,preview:true,previewRestart:true),null)
            };
            foreach(int index in Enumerable.Range(0,4)) {int selected=index;pages.Add(("tab5-connection-"+index,()=>new Tab5ConnectionForm(tab5,loadNetworks:false,showUpgrade:selected==2),f=>Descendants(f).OfType<TabControl>().Single().SelectedIndex=selected switch {2=>0,3=>2,_=>selected}));}
            var pairingStore=new Tab5PairingStore(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"style-fixtures","remote-pair.dat"));
            var pairing=pairingStore.Pair("001122aabbcc",@"USB\OFFLINE-STYLE");
            using var remoteTab5=new Tab5Service(pairingStore);remoteTab5.UsbDevices=()=>[];
            foreach(string state in new[]{"ready","legacy","reported","reported-usb","verified"}) {
                string fixture=state;
                pages.Add(("tab5-upgrade-"+state,()=> {
                    var snapshot=new StatusSnapshot(1,"12:00",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),0,DateTimeOffset.UtcNow,new("idle",null),new("idle",null));
                    remoteTab5.Publish(snapshot);remoteTab5.ObserveFirmware(pairing.DeviceId,fixture=="legacy"?"0.2.188-ui":"0.2.190-ui");
                    string nonce=Guid.NewGuid().ToString("N");remoteTab5.Respond(pairing.DeviceId,nonce,Tab5Protocol.Proof(Convert.FromBase64String(pairing.Key),$"GET|{pairing.DeviceId}|{nonce}"));
                    var image=new Tab5OtaPackage(new byte[1024],new string('a',64),fixture=="ready"?"0.2.191-ui":"0.2.190-ui",new string('b',32),"## 固件升级\n- 支持在电脑端开始升级\n## 兼容\n- 保留配对、图库和自动轮播");
                    remoteTab5.OfferOta(image);
                    typeof(Tab5Service).GetField("_otaTransferDiagnostic",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                        .SetValue(remoteTab5,fixture=="reported-usb"?"USB；已提供：6686880/6686880；等待设备校验":fixture is "reported" or "verified"?"Wi-Fi 分块压缩；镜像：7175664；实际传输：4565309/4565309；耗时毫秒：13407；等待设备校验":"尚无升级传输");
                    if(fixture=="verified")remoteTab5.RecordVerifiedBoot(JsonSerializer.SerializeToElement(new{type="tab5_ota_diagnostic",firmware=image.Version,elfSha256=image.ElfSha256,partition="ota_0",address=0x20000,state=2,stateError=0}),image,pairing.DeviceId);
                    return new Tab5ConnectionForm(remoteTab5,loadNetworks:false,showUpgrade:true);
                },f=>Descendants(f).OfType<TabControl>().Single().SelectedIndex=0));
            }
            foreach(bool detail in new[]{false,true})pages.Add(("tab5-speed-"+(detail?"details":"summary"),()=>new Tab5ConnectionForm(tab5,loadNetworks:false),f=> {
                Descendants(f).OfType<TabControl>().Single().SelectedIndex=2;
                string sample="complete;gallery,Wi-Fi,8,2199663,7876,6900,1800,42,0;gallery_rpc,10,5800,120,5,8;gallery_io,2199663,2199663,200,900,80,8,4194304,128";
                ((TextBox)f.Controls.Find("benchmark-result",true).Single()).Text=detail?Tab5Service.FormatBenchmark(sample):Tab5Service.FormatBenchmarkOverview(sample);
                if(detail)Descendants(f).OfType<LinkLabel>().Single().Text="收起详细数据";
            }));
            foreach(string phase in new[]{"transferring","stopping","stopped","finalizing"}) {
                string fixture=phase;
                pages.Add(("ota-stop-"+fixture,()=> {
                    var peer=new Tab5Service(pairingStore);peer.UsbDevices=()=>[];
                    peer.Publish(new StatusSnapshot(1,"12:00",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),0,DateTimeOffset.UtcNow,new("idle",null),new("idle",null)));
                    peer.ObserveFirmware(pairing.DeviceId,"0.2.254-ui");string n=Guid.NewGuid().ToString("N");
                    peer.Respond(pairing.DeviceId,n,Tab5Protocol.Proof(Convert.FromBase64String(pairing.Key),$"GET|{pairing.DeviceId}|{n}"));
                    peer.OfferOta(new Tab5OtaPackage(new byte[65536],new string('a',64),"0.2.255-ui",Guid.NewGuid().ToString("N"),"## 升级控制\n- 支持传输中安全停止\n- 保留现有配对和设置"));
                    Tab5Service.OtaStopSelfTest.StagePreview(peer,fixture);
                    var form=new Tab5ConnectionForm(peer,loadNetworks:false,showUpgrade:true);form.Disposed+=(_,_)=>peer.Dispose();return form;
                },f=> {
                    var button=(Button)f.Controls.Find("ota-stop",true).Single();
                    if(button.Enabled!=(fixture=="transferring")||button.Text!=(fixture=="stopping"?"正在停止…":"停止升级"))throw new Exception("Upgrade stop action contradicts phase");
                    var actions=button.Parent!.Controls.OfType<Button>().ToArray();
                    if(actions.Single(b=>b.Text=="开始升级").Enabled||actions.Single(b=>b.Text=="选择固件…").Enabled!=(fixture=="stopped"))throw new Exception("Start/select enabled during transfer, verification or pending stop");
                }));
            }
            foreach(string component in new[]{"bridge","tab5","esp8266"})pages.Add(("release-notes-"+component,()=>new UpdateNotesForm(new Dictionary<string,ComponentUpdate>(),devices,component),null));
            if(only is not null){var selected=only.Split(',').ToHashSet(StringComparer.Ordinal);pages.RemoveAll(p=>!selected.Contains(p.Name));if(pages.Count!=selected.Count)throw new ArgumentException("Unknown page filter");}
            if(pages.Any(p=>p.Name=="task-pins"))CheckTaskPinEditing();
            var issues=new HashSet<string>();var captures=new List<object>();
            foreach(var page in pages)foreach(float scale in new[]{1f,1.5f,1.75f,2f})foreach(bool minimum in new[]{false,true}) {
                long createdAt=Environment.TickCount64;
                using var form=page.Create();long createdMs=Environment.TickCount64-createdAt;
                form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.ShowInTaskbar=false;form.Show();page.Prepare?.Invoke(form);
                if(page.Name=="voice") {
                    Console.WriteLine($"VOICE_SETTINGS_CREATE ms={createdMs}");
                    var input=form.Controls.Find("voice-inputs",true).Single();
                    while(!input.Enabled&&Environment.TickCount64-createdAt<15000)await Task.Delay(30);
                    Check(input.Enabled,"Voice device loading did not complete");
                }
                if(page.Name.StartsWith("tab5-upgrade-",StringComparison.Ordinal)) {
                    var status=Descendants(form).OfType<Tab5UpgradeStatusView>().Single();var expected=remoteTab5.UpgradeStatusText;
                    for(int update=0;update<8;update++){status.SetStatus(new("未选择固件","","选择固件后可查看版本和更新内容。","",""));form.PerformLayout();status.SetStatus(expected);form.PerformLayout();}
                }
                if(minimum)form.Size=form.MinimumSize;if(scale!=1)form.Scale(new SizeF(scale,scale));form.PerformLayout();await Task.Delay(30);Application.DoEvents();
                if(page.Name=="devices-work-area") {
                    var area=Screen.PrimaryScreen!.WorkingArea;var limit=new Size(Math.Min(area.Width-32,1248),Math.Min(area.Height-32,648));
                    form.MinimumSize=new(Math.Min(form.MinimumSize.Width,limit.Width),Math.Min(form.MinimumSize.Height,limit.Height));
                    form.Size=new(Math.Min(form.Width,limit.Width),Math.Min(form.Height,limit.Height));
                    form.PerformLayout();await Task.Delay(30);Application.DoEvents();
                }
                string name=$"{page.Name}-{scale:0.0#}-{(minimum?"minimum":"normal")}";
                if(page.Name=="notifications") {
                    var quiet=Descendants(form).OfType<CheckBox>().Single(c=>c.Text=="勿扰时段");
                    quiet.Checked=true;
                    form.PerformLayout();
                    foreach(var item in Descendants(form).Where(c=>c.Visible && c is CheckBox or DateTimePicker or Button)) {
                        var bounds=item.RectangleToScreen(item.ClientRectangle);
                        for(Control? parent=item.Parent;parent!=null;parent=parent.Parent) {
                            var available=parent.RectangleToScreen(parent.ClientRectangle);
                            available.Inflate(1,1);
                            Check(available.Contains(bounds),"Notification option clipped: "+item.Text+" "+name);
                        }
                    }
                    Check(!Descendants(form).OfType<ScrollableControl>().Any(c=>c.Visible && c.VerticalScroll.Visible),
                        "Notification settings require vertical scrolling: "+name);
                }
                if(page.Name is "configuration-review" or "notification-history") {
                    var grid=Descendants(form).OfType<DataGridView>().Single();
                    Check(grid.DisplayedRowCount(false)>=1,"No fully visible record: "+name);
                    if(page.Name=="configuration-review"){
                        var apply=Descendants(form).OfType<Button>().Single(button=>button.Text=="恢复所选");
                        Check(!apply.Enabled,"Restore enabled without selection: "+name);
                        grid.Rows[0].Cells[0].Value=true;
                        Check(apply.Enabled,"Selecting an item did not enable restore: "+name);
                    }
                }
                if(page.Name is "devices" or "devices-work-area") {
                    var grid=Descendants(form).OfType<TableLayoutPanel>().Single(c=>c.Name=="device-actions"&&c.Visible);
                    var cards=grid.Controls.OfType<DeviceActionButton>().OrderBy(c=>grid.GetRow(c)).ThenBy(c=>grid.GetColumn(c)).ToArray();
                    Check(cards.Select(c=>c.Text).SequenceEqual(new[]{"显示设置","数据设置","连接设置","语音设置","日历生日","日程待办","电脑控制","屏保图库","常用任务"}),"Device action missing or reordered: "+name);
                    var viewport=(FlowLayoutPanel)grid.Parent!;
                    File.WriteAllText(Path.Combine(directory,name+"-bounds.json"),JsonSerializer.Serialize(new {dpi=form.DeviceDpi,font=form.Font.Height,workArea=Screen.PrimaryScreen!.WorkingArea,viewport=viewport.Bounds,client=viewport.ClientRectangle,display=viewport.DisplayRectangle,scroll=viewport.AutoScrollPosition,children=viewport.Controls.Cast<Control>().Select(c=>new{type=c.GetType().Name,c.Text,c.Bounds,c.MinimumSize,c.MaximumSize,c.Visible})},new JsonSerializerOptions{WriteIndented=true}));
                    Check(!viewport.HorizontalScroll.Visible,"Horizontal scrolling required: "+name);
                    foreach(var card in cards)Check(card.Width>=card.PreferredCardWidth,"Card description clipped: "+name+" "+card.Text);
                    if(!minimum&&page.Name=="devices") {
                        var visible=viewport.RectangleToScreen(viewport.ClientRectangle);
                        Check(cards.All(c=>visible.Contains(c.RectangleToScreen(c.ClientRectangle))),"Default viewport hides device actions: "+name);
                    }
                    viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);await Task.Delay(20);Application.DoEvents();
                    Check(viewport.RectangleToScreen(viewport.ClientRectangle).Contains(cards[^1].RectangleToScreen(cards[^1].ClientRectangle)),"Last device setting cannot be reached: "+name);
                    if(minimum){using var scrolled=new Bitmap(form.Width,form.Height);form.DrawToBitmap(scrolled,new(Point.Empty,form.Size));scrolled.Save(Path.Combine(directory,name+"-scrolled.png"));}
                    viewport.AutoScrollPosition=Point.Empty;await Task.Delay(20);Application.DoEvents();
                }
                Check(form.BackColor==Color.White,"Non-white window: "+page.Name);
                if(page.Name is "tab5-install-restart" or "esp-install" or "esp-install-restart") {
                    var viewport=Descendants(form).OfType<FlowLayoutPanel>().Single(p=>p.AutoScroll);
                    Check(!viewport.HorizontalScroll.Visible&&!viewport.VerticalScroll.Visible&&
                        viewport.Controls.Cast<Control>().Where(c=>c.Visible).All(c=>viewport.ClientRectangle.Contains(c.Bounds)),
                        "First-install instructions or verified-write status clipped: "+name);
                }
                if(page.Name=="esp-connection") {
                    var saver=form.Controls.Find("esp-screensaver-minutes",true).Single();
                    var footer=((Button)form.AcceptButton!).Parent!;
                    var saverBounds=form.RectangleToClient(saver.RectangleToScreen(saver.ClientRectangle));
                    var footerBounds=form.RectangleToClient(footer.RectangleToScreen(footer.ClientRectangle));
                    var reset=form.Controls.Find("esp-reset-network",true).Single();
                    var resetBounds=form.RectangleToClient(reset.RectangleToScreen(reset.ClientRectangle));
                    Check(reset.Visible&&reset.Enabled&&saverBounds.Bottom<=resetBounds.Top&&resetBounds.Bottom<=footerBounds.Top,
                        "Network reset action overlaps connection settings or its footer: "+name);
                    var tools=new[]{"esp-details","esp-wifi-fallback"}.Select(key=>form.Controls.Find(key,true).Single()).ToArray();
                    var bounds=tools.Select(b=>form.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))).ToArray();
                    Check(tools.All(b=>b.Visible && b.Enabled) && bounds[0].Right<=bounds[1].Left &&
                          bounds.All(b=>resetBounds.Bottom<=b.Top && b.Bottom<=footerBounds.Top && form.ClientRectangle.Contains(b)),
                          "ESP details or fallback test clipped: "+name);
                    Check(!Descendants(form).OfType<ScrollableControl>().Any(c=>c.AutoScroll),"Connection settings unexpectedly require scrolling: "+name);
                }
                if(page.Name.StartsWith("tab5-upgrade-",StringComparison.Ordinal)||page.Name.StartsWith("tab5-speed-",StringComparison.Ordinal)) {
                    var selectedTab=Descendants(form).OfType<TabControl>().Single().SelectedTab!;
                    var viewport=selectedTab.Controls.OfType<ScrollableControl>().Single();
                    if(viewport.HorizontalScroll.Visible) {
                        Console.WriteLine($"UPGRADE_WIDTH {name} viewport={viewport.ClientSize} pad={viewport.Padding} display={viewport.DisplayRectangle} scrollMin={viewport.AutoScrollMinSize} scrollMargin={viewport.AutoScrollMargin} minimum={viewport.MinimumSize}");
                        foreach(Control child in viewport.Controls)Console.WriteLine($"UPGRADE_CHILD {child.GetType().Name} text={child.Text} bounds={child.Bounds} margin={child.Margin} min={child.MinimumSize} max={child.MaximumSize}");
                    }
                    Check(!viewport.HorizontalScroll.Visible,"Upgrade page requires horizontal scrolling: "+name);
                    if(page.Name.StartsWith("tab5-upgrade-",StringComparison.Ordinal)) {
                        var status=Descendants(form).OfType<Tab5UpgradeStatusView>().Single();
                        Check(status.Height<=status.GetPreferredSize(new(status.Width,0)).Height+2,"Upgrade status stretched after updates: "+name);
                        Check(Descendants(form).OfType<Tab5ReleaseNotes>().Single().Height>=32,"Release notes squeezed out by status: "+name);
                        var transfer=form.Controls.Find("upgrade-transfer",true).Single();var progress=form.Controls.Find("upgrade-progress",true).Single();
                        if(page.Name=="tab5-upgrade-reported-usb")Check(!transfer.Visible&&progress.Text=="已通过 USB 传输 · 6.38 MiB","USB channel detached from transfer result: "+name);
                        if(transfer.Visible&&progress.Visible)Check(progress.Top-transfer.Bottom<20*scale*form.DeviceDpi/96f,"Transfer progress separated from its caption: "+name);
                    }
                }
                if(page.Name=="task-pins") {
                    var grid=(DataGridView)form.Controls.Find("task-pin-list",true).Single();
                    Check(grid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible)<=grid.ClientSize.Width,"Task columns require horizontal scroll");
                    var title=grid.Rows[0].Cells[2];var padding=title.InheritedStyle.Padding;
                    if(TextRenderer.MeasureText((string)title.Value!,grid.Font).Width>title.Size.Width-padding.Horizontal)
                        Check(grid.Rows[0].Height>grid.Font.Height+padding.Vertical,"Long task title did not wrap: "+name);
                }
                if(scale==1)Check(Math.Abs(form.Font.SizeInPoints-9.5)<.01,"Body typography differs: "+page.Name);
                foreach(var cancel in Descendants(form).OfType<Button>().Where(b=>b.Text=="取消"&&b.Visible)) {
                    var save=cancel.Parent!.Controls.OfType<Button>().FirstOrDefault(b=>b.Text is "保存" or "保存设置");
                    if(save is not null)Check(save.Right<=cancel.Left,"Save/Cancel order differs: "+page.Name);
                }
                foreach(Control control in Descendants(form).Where(c=>c.Visible)) {
                    if(control is Button button&&button.GetType()==typeof(Button)) {
                        Check(button.FlatStyle==FlatStyle.Flat,"Button style differs: "+page.Name+" "+button.Text);
                        Check(TextRenderer.MeasureText(button.Text,button.Font).Width<=button.ClientSize.Width+2,"Button text clipped: "+name+" "+button.Text);
                    }
                    if(control is Label label&&label.AutoSize)Check(label.Height+2>=label.GetPreferredSize(new(label.Width,0)).Height,"Label text clipped: "+name+" "+label.Text);
                    if(control is Label transport&&transport.Name.StartsWith("transport-",StringComparison.Ordinal)) {
                        var line=TextRenderer.MeasureText(transport.Text,transport.Font,Size.Empty,TextFormatFlags.SingleLine);
                        bool wrappedWifi=!transport.AutoEllipsis;
                        var required=wrappedWifi?TextRenderer.MeasureText(transport.Text,transport.Font,new Size(transport.ClientSize.Width,int.MaxValue),TextFormatFlags.WordBreak):line;
                        Check(!transport.AutoSize&&transport.Height>=required.Height,"Transport text clipped vertically: "+name+" "+transport.Text);
                        if(page.Name=="esp-usb-interrupted")Check(transport.Width>=line.Width,"Reported interruption text truncated: "+name+" "+transport.Text);
                    }
                    if(control is not (Label or Button or ComboBox or TextBox or NumericUpDown or CheckBox or ListView or CheckedListBox))continue;
                    var bounds=control.RectangleToScreen(control.ClientRectangle);bool scrolling=false;
                    for(Control? parent=control.Parent;parent is not null;parent=parent.Parent) {
                        scrolling|=parent is ScrollableControl{AutoScroll:true};var clip=parent.RectangleToScreen(parent.ClientRectangle);clip.Inflate(2,2);
                        Check(bounds.Left>=clip.Left&&bounds.Right<=clip.Right,"Horizontal clipping: "+name+" "+control.Text+" by "+parent.GetType().Name);
                        if(!scrolling)Check(bounds.Top>=clip.Top&&bounds.Bottom<=clip.Bottom,"Vertical clipping: "+name+" "+control.Text+" by "+parent.GetType().Name);
                    }
                }
                using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new(Point.Empty,form.Size));string file=name+".png";image.Save(Path.Combine(directory,file));captures.Add(new{page=page.Name,scale,minimum,file,width=form.Width,height=form.Height});form.Close();
            }
            File.WriteAllText(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(new{pages=pages.Count,captures,issues},new JsonSerializerOptions{WriteIndented=true}));
            if(issues.Count>0)throw new InvalidOperationException(string.Join("\n",issues));
            void Check(bool ok,string issue){if(!ok)issues.Add(issue);}
            Form Center()=>new DeviceCenterForm(store,_=>new(true,"在线","Wi-Fi","0.2.156-ui",Usb:"待命",Wifi:"已连接",Bluetooth:"待命",Transport:"Wi-Fi"),(_,_)=>{},(_,_)=>Task.CompletedTask,()=>{},_=>{});
            Form CenterWith(DeviceView view)=>new DeviceCenterForm(store,_=>view,(_,_)=>{},(_,_)=>Task.CompletedTask,()=>{},_=>{});
        }
    }
    private static void CheckTaskPinEditing() {
        var before=Tab5TaskPins.Load();var confirm=UnsavedChanges.Confirm;
        string hidden=Guid.NewGuid().ToString(),first=Guid.NewGuid().ToString(),second=Guid.NewGuid().ToString();
        Tab5CodexTask[] tasks=[new(first,"First","Project",0),new(second,"Second","Project",0)];
        try {
            Tab5TaskPins.Save([hidden,first]);
            using(var form=new Tab5TaskPinsForm(tasks)) {
                form.Show();Application.DoEvents();var grid=(DataGridView)form.Controls.Find("task-pin-list",true).Single();
                grid.Rows[0].Cells[0].Value=false;grid.Rows[1].Cells[0].Value=true;
                Descendants(form).OfType<Button>().Single(b=>b.Text=="保存").PerformClick();
                if(!form.IsDisposed||!Tab5TaskPins.Load().ToHashSet().SetEquals([hidden,second]))throw new Exception("Task pin save lost hidden selection");
            }
            using(var form=new Tab5TaskPinsForm(tasks)) {
                form.Show();Application.DoEvents();var grid=(DataGridView)form.Controls.Find("task-pin-list",true).Single();grid.Rows[0].Cells[0].Value=true;
                UnsavedChanges.Confirm=_=>false;((Button)form.CancelButton!).PerformClick();
                if(form.IsDisposed)throw new Exception("Task pin edits discarded without confirmation");
                UnsavedChanges.Confirm=_=>true;((Button)form.CancelButton!).PerformClick();
                if(!form.IsDisposed||!Tab5TaskPins.Load().ToHashSet().SetEquals([hidden,second]))throw new Exception("Task pin cancel wrote settings");
            }
            Console.WriteLine("TASK_PINS_EDIT_OK save hidden_pins cancel unsaved_guard");
        }finally{UnsavedChanges.Confirm=confirm;Tab5TaskPins.Save(before);}
    }
    private static IEnumerable<Control> Descendants(Control root){foreach(Control control in root.Controls){yield return control;foreach(var child in Descendants(control))yield return child;}}
}
