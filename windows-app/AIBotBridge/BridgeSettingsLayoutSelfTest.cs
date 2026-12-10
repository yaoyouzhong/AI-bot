using System.Text.Json;
using System.Runtime.InteropServices;
namespace AIBotBridge;

// Exercise the actual settings page with offline delegates. No startup registration,
// account, device, permission, installation or daily-profile action is invoked.
internal static class BridgeSettingsLayoutSelfTest
{
    internal static async Task RunAsync(string directory)
    {
        string original=UiText.Language;var records=new List<object>();
        try {
            foreach(string language in new[]{"zh-CN","en"})foreach(float scale in new[]{1f,1.75f}) {
                UiText.Apply(language);bool enabled=false;int actions=0,writes=0;
                string diagnostic=language=="en"
                    ?"Offline demonstration: Windows could not save this setting. Check the configured startup location and try again. No system changes were attempted. "
                    :"离线演示：系统无法保存设置，请检查开机启动位置后重试。本测试未尝试修改系统设置。";
                var store=new DeviceRegistryStore(Path.Combine(directory,$"layout-{language}-{scale:0.00}-devices.json"));store.Migrate(null,false,false);
                using var form=new DeviceCenterForm(store,_=>new(false,"离线","",""),(_,_)=>actions++,(_,_)=>{actions++;return Task.CompletedTask;},()=>actions++,_=>actions++,_=>enabled,_=>{writes++;return Task.FromException(new IOException(diagnostic+diagnostic));});
                form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();form.ShowPage("bridge-settings");await Settle();
                using var geometry=new OffscreenGeometry(form);
                // Model font and geometry together. DeviceDpi remains separately recorded;
                // this is a synthetic stress test, not a claim about the monitor's DPI.
                if(scale!=1) {
                    var fonts=Descendants(form).Append(form).Select(c=>(Control:c,Font:c.Font)).ToArray();
                    form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(scale,scale));
                    foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*scale,font.Style);
                }
                var startup=(StartupSettingControl)form.Controls.Find("startup-setting",true).Single();
                var feedback=(Label)form.Controls.Find("startup-feedback",true).Single();
                var viewport=(FlowLayoutPanel)startup.Parent!.Parent!;
                var cards=Descendants(viewport).OfType<DeviceActionButton>().ToArray();
                var about=cards.Single(c=>c.Text==UiText.Get("desktop.about"));
                var languageControl=form.Controls.Find("ui-language",true).Single();
                await SetNormalSize();
                Capture("normal-idle");
                Check(!feedback.Visible&&feedback.Text=="","Idle feedback is not collapsed");
                Check(!viewport.VerticalScroll.Visible&&!viewport.HorizontalScroll.Visible,"Normal logical-size settings require scrolling");
                Check(cards.All(card=>VisibleIn(viewport,card))&&VisibleIn(viewport,languageControl),"Normal logical-size settings hide an action or language setting");
                CheckSettingAlignment(startup,languageControl,cards[0].Parent!,"Normal logical size",requireInline:true);
                // Prove collapse has a real layout effect, rather than checking only Visible.
                int idleHeight=startup.Height;
                await startup.ChangeAsync();await Settle();
                Capture("normal-error");
                Check(writes==1&&feedback.Visible&&feedback.Text.Contains(diagnostic),"Offline error receipt missing");
                Check(startup.Height>idleHeight,"Error receipt does not participate in layout");
                CheckFeedback();
                string other=language=="en"?"zh-CN":"en";
                UiText.Apply(other);await Settle();
                Check(ReferenceEquals(startup,form.Controls.Find("startup-setting",true).Single())&&ReferenceEquals(feedback,form.Controls.Find("startup-feedback",true).Single()),"Language switch replaced the startup control");
                Check(feedback.Visible&&feedback.Text.Contains(diagnostic),"Language switch lost the original error detail");
                UiText.Apply(language);await Settle();
                geometry.Resize(form.MinimumSize);await Settle();
                Check(form.Size==form.MinimumSize,"Native minimum outer size does not match the original minimum");
                viewport.ScrollControlIntoView(feedback);await Settle();Capture("minimum-error");CheckFeedback();
                Check(VisibleIn(viewport,feedback),"Minimum settings cannot scroll to the complete error receipt");
                viewport.ScrollControlIntoView(about);await Settle();Capture("minimum-about");
                Check(VisibleIn(viewport,about),"Minimum settings cannot scroll to About");
                viewport.ScrollControlIntoView(languageControl);await Settle();Capture("minimum-language");
                Check(VisibleIn(viewport,languageControl),"Minimum settings cannot scroll to language");
                Check(!viewport.HorizontalScroll.Visible,"Minimum settings require horizontal scrolling");
                // An external readback change clears stale acknowledgement and its binding.
                enabled=true;startup.RefreshState();await Settle();
                UiText.Apply(other);UiText.Apply(language);await Settle();
                Check(!feedback.Visible&&feedback.Text=="","Cleared error returned after language switching");
                await SetNormalSize();viewport.AutoScrollPosition=Point.Empty;await Settle();
                Capture("restored-idle");
                Check(!viewport.VerticalScroll.Visible&&!viewport.HorizontalScroll.Visible,"Restored normal size retains unnecessary scrolling");
                Check(cards.All(card=>VisibleIn(viewport,card))&&VisibleIn(viewport,languageControl),"Restored normal size hides an action or language setting");
                Check(actions==0&&writes==1,"Layout test invoked a business action");
                form.Close();

                async Task SetNormalSize() {
                    var target=new Size((int)(1180*scale),(int)(660*scale));
                    // Form.SetBoundsCore itself clamps to SystemInformation.MaxWindowTrackSize,
                    // before WM_GETMINMAXINFO. Resize only this fixture's HWND directly;
                    // its normal WM_SIZE/layout route updates the real controls.
                    var actual=NativeClientSize(form);var chrome=new Size(form.Width-actual.Width,form.Height-actual.Height);
                    var outer=new Size(target.Width+chrome.Width,target.Height+chrome.Height);
                    geometry.MaximumOuter=outer;geometry.Resize(outer);await Settle();
                    Check(NativeClientSize(form)==target,$"Offscreen native client does not match requested logical geometry: requested {target}, actual {NativeClientSize(form)}, outer {form.Size}");
                }
                void CheckFeedback() {
                    Check(feedback.Height>=feedback.GetPreferredSize(new(feedback.Width,0)).Height,"Long receipt is vertically clipped");
                    Check(feedback.Right<=startup.ClientSize.Width-startup.Padding.Right+2,"Receipt exceeds its card width");
                }
                void Capture(string state) {
                    string file=$"bridge-settings-{language}-synthetic-{scale:0.00}-{state}.png";
                    using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,file));
                    records.Add(new{language,syntheticScale=scale,deviceDpi=form.DeviceDpi,state,file,client=form.ClientSize,nativeClient=NativeClientSize(form),outer=form.Size,workArea=Screen.FromControl(form).WorkingArea,viewport=viewport.ClientRectangle,display=viewport.DisplayRectangle,scroll=viewport.AutoScrollPosition,verticalScroll=viewport.VerticalScroll.Visible,horizontalScroll=viewport.HorizontalScroll.Visible,startup=startup.Bounds,feedback=feedback.Bounds,feedbackVisible=feedback.Visible,about=about.RectangleToScreen(about.ClientRectangle)});
                }
            }
        }finally{UiText.Apply(original);File.WriteAllText(Path.Combine(directory,"bridge-settings-layout.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));}
        Console.WriteLine("BRIDGE_SETTINGS_LAYOUT_OK bilingual idle collapse; long error wrapping; minimum error/About scroll; restored normal no scroll; same controls; zero business actions; synthetic scale labeled");
    }
    // Fixed physical client from the field receipt. Add only the ratio needed
    // to reach 168 DPI; an actual 168-DPI host must not be scaled a second time.
    internal static async Task RunFieldAsync(string directory,string language="zh-CN")
    {
        string original=UiText.Language;var records=new List<object>();
        try {
            UiText.Apply(language);bool enabled=false;int actions=0,writes=0;
            string diagnostic="离线演示：系统无法保存设置，请检查开机启动位置后重试。本测试未尝试修改系统设置。 Offline demonstration: Windows could not save the setting; no system changes were attempted.";
            var store=new DeviceRegistryStore(Path.Combine(directory,"field-devices.json"));store.Migrate(null,false,false);
            using var form=new DeviceCenterForm(store,_=>new(false,"离线","",""),(_,_)=>actions++,(_,_)=>{actions++;return Task.CompletedTask;},()=>actions++,_=>actions++,_=>enabled,_=>{writes++;return Task.FromException(new IOException(diagnostic));});
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();form.ShowPage("bridge-settings");await Settle();
            using var geometry=new OffscreenGeometry(form){ClampMinimumToMaximum=true};
            Size originalMinimumOuter=form.MinimumSize;
            const int desiredDpi=168;
            int actualDpi=form.DeviceDpi;
            float scale=(float)desiredDpi/actualDpi;
            bool manualScaleApplied=Math.Abs(scale-1f)>.0001f;
            bool nativeFieldChecksRun=actualDpi==desiredDpi&&!manualScaleApplied;
            string modelLimitations=nativeFieldChecksRun
                ?"Native 168-DPI field geometry: strict simultaneous visibility and no-scroll checks enabled; normal installed-host verification remains separate."
                :"Synthetic font/tree scaling is not equivalent to production native 168-DPI layout; it does not prove simultaneous field visibility or absence of vertical scrolling.";
            Console.WriteLine($"BRIDGE_SETTINGS_FIELD_SCOPE actualDpi={actualDpi} desiredDpi={desiredDpi} modelScale={scale:0.00} nativeFieldChecksRun={nativeFieldChecksRun}; {modelLimitations}");
            if(manualScaleApplied) {
                var fonts=Descendants(form).Append(form).Select(c=>(Control:c,Font:c.Font)).ToArray();
                form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(scale,scale));
                foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*scale,font.Style);
            }
            Size modeledMinimumOuter=form.MinimumSize;
            var startup=(StartupSettingControl)form.Controls.Find("startup-setting",true).Single();
            var feedback=(Label)form.Controls.Find("startup-feedback",true).Single();
            var viewport=(FlowLayoutPanel)startup.Parent!.Parent!;
            var about=Descendants(viewport).OfType<DeviceActionButton>().Single(c=>c.Text==UiText.Get("desktop.about"));
            var languageControl=form.Controls.Find("ui-language",true).Single();
            var phraseMeasurements=new List<object>();
            if(language=="en") {
                foreach(var phrase in new[]{
                    (Title:"desktop.microphone_permission",Detail:"desktop.check_and_repair_voice_permissions",Original:"Check and repair voice permissions"),
                    (Title:"desktop.notifications",Detail:"desktop.quiet_hours_and_notification_history",Original:"Quiet hours and notification history"),
                    (Title:"desktop.about",Detail:"desktop.version_licenses_and_project_information",Original:"Version, licenses and project information")}) {
                    var card=Descendants(viewport).OfType<DeviceActionButton>().Single(c=>c.Text==UiText.Get(phrase.Title));
                    string current=UiText.Get(phrase.Detail);
                    int originalWidth=TextRenderer.MeasureText(phrase.Original,card.Font).Width;
                    int currentWidth=TextRenderer.MeasureText(current,card.Font).Width;
                    phraseMeasurements.Add(new{key=phrase.Detail,original=phrase.Original,current,originalWidth,currentWidth});
                    Check(currentWidth<originalWidth,"Reviewed English detail did not become narrower: "+phrase.Detail);
                }
            }
            await ResizeClient(new(1180,660));Capture("idle");
            Check(!feedback.Visible&&feedback.Text=="","Field idle feedback is not collapsed");
            Check(!viewport.HorizontalScroll.Visible,"Field-sized settings require horizontal scrolling");
            CheckIdleCards(language);
            if(language=="en") {
                UiText.Apply("zh-CN");await Settle();Capture("chinese-idle");CheckIdleCards("Chinese switch");
                Check(ReferenceEquals(startup,form.Controls.Find("startup-setting",true).Single()),"Language switch replaced the field startup control");
                UiText.Apply(language);await Settle();Capture("english-return-idle");CheckIdleCards("English return");
            }
            geometry.MaximumOuter=new Size(1183,712);geometry.Resize(geometry.MaximumOuter);await Settle();
            Check(form.Size==new Size(1183,712),"Original screenshot outer window was not reached");
            enabled=true;startup.RefreshState();await Settle();Capture("1183x712-outer-enabled");CheckIdleCards("1183x712 outer "+language);
            enabled=false;startup.RefreshState();await Settle();
            await ResizeClient(new(1034,628));Capture("1034x628-client-idle");CheckIdleCards("1034x628 client "+language,requireAllVisible:false,preferSingleLine:true);
            await CheckOuterReachability("1034x628-client");
            geometry.MaximumOuter=new Size(1034,628);geometry.Resize(geometry.MaximumOuter);await Settle();
            Check(form.Size==new Size(1034,628),"Screenshot-sized outer window was not reached");
            Capture("1034x628-outer-idle");CheckIdleCards("1034x628 outer "+language,requireAllVisible:false,preferSingleLine:true);
            await CheckOuterReachability("1034x628-outer");
            form.SetAvailableUpdates(2);await Settle();Capture("1034x628-outer-update-count");CheckIdleCards("1034x628 outer updates "+language,requireAllVisible:false,preferSingleLine:true);
            await CheckOuterReachability("1034x628-outer-update");
            form.SetAvailableUpdates(0);await Settle();
            await ResizeClient(new(820,500));await Settle();Capture("small-idle");
            CheckIdleCards("Small "+language,requireAllVisible:false);
            await ResizeClient(new(1180,660));await Settle();
            await startup.ChangeAsync();await Settle();viewport.ScrollControlIntoView(feedback);await Settle();Capture("long-error");
            Check(writes==1&&feedback.Visible&&feedback.Text.Contains(diagnostic),"Field error receipt missing");
            Check(feedback.Height>=feedback.GetPreferredSize(new(feedback.Width,0)).Height&&VisibleIn(viewport,feedback),"Field error receipt is not fully reachable");
            viewport.ScrollControlIntoView(about);await Settle();Capture("about-bottom");
            Check(VisibleIn(viewport,about),"Field-sized settings cannot scroll to About");
            viewport.ScrollControlIntoView(languageControl);await Settle();Capture("language-reachable");
            Check(VisibleIn(viewport,languageControl),"Field-sized settings cannot scroll to interface language");
            if(language=="en") {
                await ResizeClient(new(820,500));viewport.ScrollControlIntoView(about);await Settle();Capture("small-about");
                Check(VisibleIn(viewport,about)&&!viewport.HorizontalScroll.Visible,"Small English field cannot reach About without horizontal scrolling");
                viewport.ScrollControlIntoView(languageControl);await Settle();Capture("small-language");
                Check(VisibleIn(viewport,languageControl)&&!viewport.HorizontalScroll.Visible,"Small English field cannot reach interface language without horizontal scrolling");
            }
            enabled=true;startup.RefreshState();await Settle();
            await ResizeClient(new(2065,1155));viewport.AutoScrollPosition=Point.Empty;await Settle();Capture("expanded-idle");
            Check(!feedback.Visible&&feedback.Text=="","Expanded idle retains old error feedback");
            Check(!viewport.VerticalScroll.Visible&&!viewport.HorizontalScroll.Visible,"Expanded logical-size settings require scrolling");
            Check(actions==0&&writes==1,"Field layout test invoked a business action");form.Close();

            async Task CheckOuterReachability(string state) {
                if(!viewport.VerticalScroll.Visible) {
                    Check(VisibleIn(viewport,languageControl)&&VisibleIn(viewport,startup)&&Descendants(viewport).OfType<DeviceActionButton>().All(c=>VisibleIn(viewport,c)),state+" hides controls without a scroll route");
                    return;
                }
                // A 1034px physical outer window at 175% has a small effective
                // workspace. Capture the real overflow for visual review rather
                // than compress the content to satisfy a fixed-height assertion.
                foreach(var child in Descendants(viewport).OfType<DeviceActionButton>().Cast<Control>().Prepend(startup).Prepend(languageControl)) {
                    viewport.ScrollControlIntoView(child);await Settle();
                    Check(VisibleIn(viewport,child),state+" setting cannot be reached: "+child.Text);
                }
                Capture(state+"-bottom");
                viewport.AutoScrollPosition=Point.Empty;await Settle();
            }
            void CheckIdleCards(string state,bool requireAllVisible=true,bool preferSingleLine=false) {
                var cards=Descendants(viewport).OfType<DeviceActionButton>().ToArray();
                Check(cards.Length==7,state+" field is missing a settings card");
                CheckSettingAlignment(startup,languageControl,cards[0].Parent!,state,requireInline:requireAllVisible);
                Check(cards.Max(c=>c.Height)<=cards.Max(c=>c.PreferredHeightForWidth(c.Width))+2,state+" cards are stretched beyond natural content");
                Check(cards.Select(c=>c.Height).Distinct().Count()==1,state+" card heights are inconsistent");
                var rows=cards.GroupBy(c=>c.Top).OrderBy(r=>r.Key).ToArray();
                for(int i=1;i<rows.Length;i++)Check(rows[i].Key-rows[i-1].Max(c=>c.Bottom)>=Math.Max(14,cards[0].Font.Height*3/4)-2,state+" card rows are crowded");
                Check(!viewport.HorizontalScroll.Visible,state+" idle field requires horizontal scrolling");
                if(nativeFieldChecksRun&&requireAllVisible) {
                    Check(cards.All(card=>VisibleIn(viewport,card)),state+" native168 field hides a settings card");
                    Check(VisibleIn(viewport,startup)&&VisibleIn(viewport,languageControl),state+" hides startup or interface language");
                    Check(VisibleIn(startup,startup.Controls.Find("startup-toggle",true).Single())&&VisibleIn(languageControl,languageControl.Controls.Find("ui-language-choice",true).Single()),state+" clips an actual setting");
                    Check(!viewport.VerticalScroll.Visible,state+" native168 idle field requires vertical scrolling");
                }
                foreach(var card in cards){
                    Check(card.ContentFits,state+" field truncates card title or wrapped description: "+card.Text);
                    if(nativeFieldChecksRun&&(requireAllVisible||preferSingleLine))Check(SingleLine(card),state+" native168 description wraps: "+card.Text+" · "+card.AccessibleDescription);
                }
            }
            static bool SingleLine(DeviceActionButton card)=>card.DescriptionFitsOneLine(card.Width);
            async Task ResizeClient(Size target) {
                var actual=NativeClientSize(form);var outer=new Size(target.Width+form.Width-actual.Width,target.Height+form.Height-actual.Height);
                geometry.MaximumOuter=outer;geometry.Resize(outer);await Settle();
                if(NativeClientSize(form)!=target)Capture("geometry-mismatch");
                Check(NativeClientSize(form)==target,$"Field native client geometry mismatch: requested {target}, actual {NativeClientSize(form)}");
            }
            void Capture(string state) {
                string file=$"bridge-settings-field-{language}-physical-model-{scale:0.00}-{state}.png";
                using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,file));
                var content=Descendants(viewport).Where(c=>c.Visible&&c is Label or CheckBox or ComboBox or DeviceActionButton).ToArray();
                int lastControlBottom=content.Max(c=>viewport.RectangleToClient(c.RectangleToScreen(c.ClientRectangle)).Bottom);
                records.Add(new{caseName="field-physical-1180x660",language=UiText.Language,modelScale=scale,manualScaleApplied,desiredDpi,actualDpi,nativeFieldChecksRun,modelLimitations,phraseMeasurements=phraseMeasurements.ToArray(),originalMinimumOuter,modeledMinimumOuter,fieldMinimumTrackingClamped=geometry.ClampMinimumToMaximum,deviceDpi=form.DeviceDpi,fieldObservationDpi=168,state,file,nativeClient=NativeClientSize(form),outer=form.Size,workArea=Screen.FromControl(form).WorkingArea,viewport=viewport.ClientRectangle,display=viewport.DisplayRectangle,scroll=viewport.AutoScrollPosition,verticalScroll=viewport.VerticalScroll.Visible,horizontalScroll=viewport.HorizontalScroll.Visible,scrollMaximum=viewport.VerticalScroll.Maximum,scrollLargeChange=viewport.VerticalScroll.LargeChange,viewport.AutoScrollMinSize,viewport.AutoScrollMargin,feedback=feedback.Bounds,feedbackVisible=feedback.Visible,startupRows=startup.GetRowHeights(),lastControlBottom,trailingDisplayBlank=viewport.DisplayRectangle.Bottom-lastControlBottom,about=viewport.RectangleToClient(about.RectangleToScreen(about.ClientRectangle)),cards=Descendants(viewport).OfType<DeviceActionButton>().Select(c=>new{c.Text,c.AccessibleDescription,c.Width,c.PreferredCardWidth,c.ContentFits,singleLine=SingleLine(c),descriptionHeight=c.DescriptionHeight(c.Width),bounds=viewport.RectangleToClient(c.RectangleToScreen(c.ClientRectangle))}).ToArray(),children=viewport.Controls.Cast<Control>().Select(c=>new{type=c.GetType().Name,c.Name,c.Visible,c.Bounds,c.Margin,c.MinimumSize,c.MaximumSize}).ToArray()});
            }
        }finally{UiText.Apply(original);File.WriteAllText(Path.Combine(directory,"bridge-settings-field-layout.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));}
        Console.WriteLine("BRIDGE_SETTINGS_FIELD_LAYOUT_OK physical1180x660 desiredDpi168 actualDpi-relative model idle/error/About; native geometry and trailing blank recorded; expanded recovery; no business actions");
    }
    internal static void RunDeviceCenterField(string directory)
    {
        Directory.CreateDirectory(directory);Exception? failure=null;
        using var loop=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new(1,1)};
        loop.Shown+=async(_,_)=>{try{await VerifyAsync();}catch(Exception ex){failure=ex;}finally{loop.Close();}};
        Application.Run(loop);if(failure is not null)throw new InvalidOperationException("Device Center field layout validation failed",failure);
        Console.WriteLine("DEVICE_CENTER_FIELD_LAYOUT_OK two device pages zh/en, ContentFits, native physical clients, final connection card scroll, online/transport labels, opaque name/firmware; isolated and zero actions");

        async Task VerifyAsync() {
            string original=UiText.Language;var records=new List<object>();int actions=0;
            var store=new DeviceRegistryStore(Path.Combine(directory,"device-center-field-devices.json"));store.Migrate(null,false,false);
            var tab=DeviceRegistryStore.Create(HardwareKind.Tab5,"演示 TAB5 {0}","001122334455");
            var esp=DeviceRegistryStore.Create(HardwareKind.Esp8266,"客厅 ESP8266 {1}",null);store.Add(tab);store.Add(esp);
            try {
                foreach(string language in new[]{"zh-CN","en"}) {
                    UiText.Apply(language);
                    using var center=new DeviceCenterForm(store,View,(_,_)=>actions++,(_,_)=>{actions++;return Task.CompletedTask;},()=>actions++,_=>actions++,_=>false,_=>{actions++;return Task.CompletedTask;});
                    center.ShowInTaskbar=false;center.StartPosition=FormStartPosition.Manual;center.Location=new(-30000,-30000);center.Show();await Settle();
                    var identity=center.Handle;
                    using var geometry=new OffscreenGeometry(center){ClampMinimumToMaximum=true};
                    const int desiredDpi=168;int actualDpi=center.DeviceDpi;float modelScale=(float)desiredDpi/actualDpi;
                    bool manualScaleApplied=Math.Abs(modelScale-1f)>.0001f;
                    if(manualScaleApplied) {
                        var fonts=Descendants(center).Append(center).Select(c=>(Control:c,Font:c.Font)).ToArray();
                        center.AutoScaleMode=AutoScaleMode.None;center.Scale(new SizeF(modelScale,modelScale));
                        foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*modelScale,font.Style);
                    }
                    foreach(var device in new[]{tab,esp}) {
                        center.SelectDevice(device.Id);await Settle();
                        var grid=Descendants(center).OfType<TableLayoutPanel>().Single(c=>c.Name=="device-actions"&&c.Visible);
                        var viewport=(FlowLayoutPanel)grid.Parent!;
                        var cards=grid.Controls.OfType<DeviceActionButton>().ToArray();
                        var last=cards.Single(c=>c.Text==UiText.Get("desktop.connection_settings"));
                        await ResizeClient(new(1180,660));viewport.AutoScrollPosition=Point.Empty;await Settle();Capture("initial");
                        Check(cards.Length==(device.Kind==HardwareKind.Tab5?9:4),"Device page actions are missing");
                        CheckCards("field");CheckStatus();
                        viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);await Settle();Capture("bottom");
                        Check(VisibleIn(viewport,last),"Final connection action cannot be reached at field size: "+device.Kind+" "+language);
                        await ResizeClient(new(820,500));viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);await Settle();Capture("small-bottom");
                        Check(VisibleIn(viewport,last),"Final connection action cannot be reached in small window: "+device.Kind+" "+language);
                        CheckCards("small");CheckStatus();
                        Check(center.Handle==identity&&actions==0,"Device field fixture replaced its window or invoked business actions");
                        Check(store.Snapshot.Devices.Single(d=>d.Id==device.Id).Name==device.Name,"Device name was translated or changed");

                        void CheckCards(string state) {
                            Check(!viewport.HorizontalScroll.Visible,"Device page requires horizontal scrolling: "+state+" "+device.Kind+" "+language);
                            foreach(var card in cards)Check(card.ContentFits,"Device card title/wrapped description clipped: "+state+" "+device.Kind+" "+language+" "+card.Text);
                        }
                        void CheckStatus() {
                            string online=language=="en"?"Online":"在线",connected=language=="en"?"Connected":"已连接",standby=language=="en"?"Standby":"待命";
                            var labels=Descendants(center).OfType<Label>().Where(c=>c.Visible).ToArray();
                            Check(labels.Any(c=>c.Text==online),"Visible online state language is wrong");
                            Check(labels.Any(c=>c.Text==device.Name),"Opaque device name is missing");
                            Check(labels.Any(c=>c.Text==UiText.Get("desktop.firmware")+View(device).Firmware),"Opaque firmware changed");
                            string usb=center.Controls.Find("transport-0",true).Single().Text,wifi=center.Controls.Find("transport-1",true).Single().Text;
                            Check(usb==(device.Kind==HardwareKind.Tab5?connected:"USB · "+connected),"Visible USB state language is wrong");
                            Check(wifi==(device.Kind==HardwareKind.Tab5?connected:"Wi-Fi · "+standby),"Visible Wi-Fi state language is wrong");
                        }
                        async Task ResizeClient(Size target) {
                            var actual=NativeClientSize(center);var outer=new Size(target.Width+center.Width-actual.Width,target.Height+center.Height-actual.Height);
                            geometry.MaximumOuter=outer;geometry.Resize(outer);await Settle();
                            Check(NativeClientSize(center)==target,"Device field native client does not match requested physical size");
                        }
                        void Capture(string state) {
                            string file=$"device-center-{device.Kind}-{language}-{state}.png";
                            using var bitmap=new Bitmap(center.Width,center.Height);center.DrawToBitmap(bitmap,new(Point.Empty,center.Size));bitmap.Save(Path.Combine(directory,file));
                            records.Add(new{device=device.Kind.ToString(),language,state,file,desiredDpi,actualDpi,modelScale,manualScaleApplied,nativeDpi=actualDpi==desiredDpi&&!manualScaleApplied,modelLimitations=manualScaleApplied?"Synthetic tree scaling does not prove native168 simultaneous visibility":"Native168 geometry; no device or normal installed-host actions",nativeClient=NativeClientSize(center),outer=center.Size,viewport=viewport.ClientRectangle,display=viewport.DisplayRectangle,scroll=viewport.AutoScrollPosition,verticalScroll=viewport.VerticalScroll.Visible,horizontalScroll=viewport.HorizontalScroll.Visible,last=viewport.RectangleToClient(last.RectangleToScreen(last.ClientRectangle)),cards=cards.Select(c=>new{c.Text,c.AccessibleDescription,c.Width,c.Height,c.ContentFits,bounds=viewport.RectangleToClient(c.RectangleToScreen(c.ClientRectangle))}).ToArray(),status=Descendants(center).OfType<Label>().Where(c=>c.Visible).Select(c=>new{c.Name,c.Text}).ToArray(),actions});
                        }
                    }
                    center.Close();
                }
            }finally{UiText.Apply(original);File.WriteAllText(Path.Combine(directory,"device-center-field-layout.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));}
            Check(actions==0,"Device field fixture invoked business actions");
            static DeviceView View(RegisteredDevice device)=>device.Kind==HardwareKind.Tab5
                ?new(true,"在线","已连接","0.2.327-ui {0}","已连接","已联网 · 桥接正常","已连接","Wi-Fi")
                :new(true,"在线","已连接","0.5.0 {1}","已连接","待命",null,"USB");
        }
    }
    // This adapter is created only by the isolated test. It never subclasses a
    // production Form or changes global display metrics, limits or settings.
    internal sealed class OffscreenGeometry : NativeWindow,IDisposable
    {
        internal Size MaximumOuter {get;set;}
        internal bool ClampMinimumToMaximum {get;set;}
        internal OffscreenGeometry(Form form){AssignHandle(form.Handle);}
        internal void Resize(Size outer) {
            if(!SetWindowPos(Handle,IntPtr.Zero,0,0,outer.Width,outer.Height,0x0002|0x0004|0x0010))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        protected override void WndProc(ref Message message) {
            base.WndProc(ref message);
            if(message.Msg==0x0024&&!MaximumOuter.IsEmpty) {
                var limits=Marshal.PtrToStructure<MinMaxInfo>(message.LParam);
                limits.MaxSize=new(MaximumOuter.Width,MaximumOuter.Height);
                limits.MaxTrackSize=limits.MaxSize;
                // Opt-in only for the observed physical-size field case: its
                // synthetic model may have enlarged the minimum beyond that
                // real viewport. Original normal/minimum tests retain theirs.
                if(ClampMinimumToMaximum)limits.MinTrackSize=new(
                    Math.Min(limits.MinTrackSize.X,MaximumOuter.Width),
                    Math.Min(limits.MinTrackSize.Y,MaximumOuter.Height));
                Marshal.StructureToPtr(limits,message.LParam,false);
                message.Result=IntPtr.Zero;
            }
        }
        public void Dispose(){if(Handle!=IntPtr.Zero)ReleaseHandle();}
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo {public Point Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;}
    [DllImport("user32.dll",SetLastError=true)]
    private static extern bool SetWindowPos(IntPtr window,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",SetLastError=true)]
    private static extern bool GetClientRect(IntPtr window,out NativeRect rectangle);
    internal static Size NativeClientSize(Form form) {
        if(!GetClientRect(form.Handle,out var rectangle))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new(rectangle.Right-rectangle.Left,rectangle.Bottom-rectangle.Top);
    }
    private static void CheckSettingAlignment(StartupSettingControl startup,Control language,Control grid,string state,bool requireInline=false) {
        var preferences=(BridgePreferencesRow)startup.Parent!;
        var heading=preferences.Parent!.Controls.OfType<Label>().Single();
        Check(ReferenceEquals(language.Parent,preferences),state+" language and startup are not grouped");
        Check(heading.Left==preferences.Left&&preferences.Left==grid.Left,state+" heading, settings and cards have inconsistent left edges");
        Check(preferences.Top-heading.Bottom>=Math.Max(16,preferences.Parent.Font.Height)-2,state+" heading crowds preferences");
        int line=Math.Max(16,preferences.Parent.Font.Height);
        Check(grid.Top-preferences.Bottom>=Math.Max(20,line*6/5)-2,state+" settings crowd cards");
        var toggle=startup.Controls.Find("startup-toggle",true).Single();
        var languageTitle=language.Controls.Find("ui-language-title",true).Single();
        var selector=language.Controls.Find("ui-language-choice",true).Single();
        Check(heading is BridgeEdgeLabel&&languageTitle is BridgeEdgeLabel,state+" labels retain native text inset");
        Check(Math.Abs(languageTitle.PointToScreen(Point.Empty).X-grid.PointToScreen(Point.Empty).X)<=2,state+" language is not aligned to the grid");
        if(requireInline)Check(preferences.SideBySide,state+" normal window does not show preferences on one line");
        if(preferences.SideBySide) {
            Check(preferences.GetRow(startup)==preferences.GetRow(language)&&preferences.GetColumn(language)==0&&preferences.GetColumn(startup)==1,state+" startup is not on the right of language");
            int selectorCenter=selector.PointToScreen(new Point(0,selector.Height/2)).Y;
            int toggleCenter=toggle.PointToScreen(new Point(0,toggle.Height/2)).Y;
            Check(Math.Abs(selectorCenter-toggleCenter)<=3,state+" preferences are not vertically centered");
            Check(Math.Abs(toggle.PointToScreen(new Point(toggle.Width,0)).X-grid.PointToScreen(new Point(grid.Width,0)).X)<=2,state+" startup is not anchored to right grid edge");
        } else Check(language.Bottom<startup.Top,state+" narrow preferences overlap");
        Check(toggle.Text==(UiText.Language=="en"?"Start on startup":"开机启动")&&startup.Controls.Find("startup-title",true).Length==0&&!startup.Controls.Find("startup-state",true).Single().Visible,state+" startup has redundant idle text");
    }
    private static async Task Settle(){for(int i=0;i<4;i++){Application.DoEvents();await Task.Delay(20);}}
    private static bool VisibleIn(Control viewport,Control child){var clip=viewport.RectangleToScreen(viewport.ClientRectangle);clip.Inflate(2,2);return clip.Contains(child.RectangleToScreen(child.ClientRectangle));}
    private static IEnumerable<Control> Descendants(Control parent){foreach(Control child in parent.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}}
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}
