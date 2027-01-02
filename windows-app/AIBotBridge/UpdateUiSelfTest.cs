using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace AIBotBridge;
internal static class UpdateUiSelfTest
{
    internal static void Run(string directory,bool offlineOnly=false) {
        Directory.CreateDirectory(directory);
        {
            string cache=Path.Combine(directory,"cached-check.json");
            var rows=JsonSerializer.Serialize(new[]{UpdateSelfTest.Release("bridge","0.6.56","AI-bot-bridge-v0.6.56-windows-x64-setup.exe",[1])});
            using(var seed=new UpdateService(new UpdateSelfTest.Handler {Reply=(_,_)=>Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(rows)})},snapshotFile:cache))
                Task.Run(()=>seed.CheckAsync(default)).GetAwaiter().GetResult();
            int calls=0;
            var h=new UpdateSelfTest.Handler {Reply=async(_,ct)=>{Interlocked.Increment(ref calls);await Task.Delay(Timeout.Infinite,ct);return new(HttpStatusCode.OK){Content=new StringContent("[]")};}};
            using var test=new UpdateService(h,snapshotFile:cache);
            using var view=new UpdateCenterForm(()=>[new UpdateDevice("bridge","AI-bot","0.6.55","",true,"bridge","")],(_,_)=>Task.FromResult(false),test);
            view.StartPosition=FormStartPosition.Manual;view.Location=new(-30000,-30000);view.ShowInTaskbar=false;
            Exception? error=null;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            view.Shown+=async(_,_)=>{try{
                var table=(DataGridView)view.Controls.Find("updates",true).Single();
                var upgrade=(Button)view.Controls.Find("download",true).Single();
                if(table.Rows[0].Cells[2].Value?.ToString()!="0.6.56"||upgrade.Enabled||
                    view.Controls.Find("last-check",true).Single().Text.Length==0)
                    throw new Exception("Snapshot must be visible but not installable");
                table.CurrentCell=table.Rows[table.Rows.Count-1].Cells[0];
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while(Volatile.Read(ref calls)==0)await Task.Delay(10,timeout.Token);
                await Task.Delay(50);
                var button=(Button)view.Controls.Find("download",true).Single();
                var again=(Button)view.Controls.Find("check",true).Single();
                again.PerformClick();again.PerformClick();
                File.WriteAllText(Path.Combine(directory,"sample.txt"),$"ms={watch.ElapsedMilliseconds} gallery={button.Enabled} calls={calls} checked={test.CheckedAt!=null}");
                if(!button.Enabled||test.CheckedAt!=null||calls!=1)throw new Exception("Slow catalog blocked gallery or duplicated check");
                bool managed=false;
                view.BeginInvoke(async ()=>{
                    var gallery=Application.OpenForms.OfType<GalleryPackForm>().Single();
                    try {
                        await Task.Delay(30);
                        managed=gallery.Controls.Find("gallery-import",true).Single().Enabled&&
                            gallery.Controls.Find("gallery-browse",true).Single().Enabled&&
                            !gallery.Controls.Find("painting-update",true).Single().Enabled;
                    }finally{gallery.Close();}
                });
                button.PerformClick();
                if(!managed||calls!=1||test.CheckedAt!=null)throw new Exception("Gallery blocked or duplicate query during check");
                var cancelCheck=(Button)view.Controls.Find("update-cancel",true).Single();
                cancelCheck.PerformClick();
                while(cancelCheck.Visible)await Task.Delay(10,timeout.Token);
                if(cancelCheck.Visible||test.CheckedAt!=null||!button.Enabled)throw new Exception("Cancel check");
            }catch(Exception ex){error=ex;}finally{view.Close();}};
            Application.Run(view);if(error!=null)throw error;
        }
        byte[] firmware=new byte[2048];firmware[0]=0xe9;
        byte[] package=UpdateSelfTest.Zip(new(){["VERSION"]="0.6.0"u8.ToArray(),["firmware.bin"]=firmware});
        string name="AI-bot-0.6.0-firmware-materials.zip",hash=Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        byte[] installer="MZ offline test fixture"u8.ToArray();
        const string installedBridge="0.6.32-weather.20261126", releasedBridge="0.6.35", bridgeTag="v1.0.44";
        string installerName=$"AI-bot-bridge-v{releasedBridge}-windows-x64-setup.exe";
        string installerHash=Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        string releases=JsonSerializer.Serialize(new[]{UpdateSelfTest.Release("esp8266","0.6.0",name,package),
            UpdateSelfTest.Release("tab5","0.2.133-ui","TAB5-upgrade-0.2.133-ui.zip",[]),
            UpdateSelfTest.Release("bridge",releasedBridge,installerName,installer,productTag:bridgeTag),
            UpdateSelfTest.Release("gallery","2026.11.01","AI-bot-gallery-painting-standard-2026.11.01.zip",[1])});
        string installedPath=Path.Combine(GalleryPack.Root,"painting","PACK.json");
        Directory.CreateDirectory(Path.GetDirectoryName(installedPath)!);
        File.WriteAllText(installedPath,JsonSerializer.Serialize(new GalleryPackManifest(1,"2026.10.01","painting",1,1,[]),JsonDefaults.Options));
        var handler=new UpdateSelfTest.Handler();bool hold=false,catalogOffline=false,badInstaller=false;int catalogRequests=0, installerRequests=0;var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Reply=async(request,token)=>{
            string path=request.RequestUri!.AbsolutePath;
            if(request.RequestUri.Host=="api.github.com"){
                Interlocked.Increment(ref catalogRequests);
                if(Volatile.Read(ref catalogOffline))throw new HttpRequestException("Simulated offline release catalog");
            }
            if (path.EndsWith(installerName)) Interlocked.Increment(ref installerRequests);
            if(hold&&path.EndsWith("SHA256SUMS.txt"))await waiting.Task.WaitAsync(token);
            byte[] data=path.EndsWith("SHA256SUMS.txt")
                ?Encoding.UTF8.GetBytes(path.Contains($"/{bridgeTag}/")?installerHash+"  "+installerName+"\n":hash+"  "+name+"\n")
                :path.EndsWith(".zip")?package:path.EndsWith(".exe")?(badInstaller?installer.Select((b,i)=>i==0?(byte)(b^0xff):b).ToArray():installer):Encoding.UTF8.GetBytes(releases);
            return new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
        };
        var clock=new UpdateSelfTest.Clock();
        using var service=new UpdateService(handler,clock);
        using var runtime=new BridgeRuntime(startRefresh:false);
        var (manager,esp)=EspUpdateSelfTest.Fixture(runtime);EspUpdateSelfTest.Usb(manager,"0.5.0");
        UpdateDevice[] devices=[new("bridge","电脑端 AI-bot",releasedBridge,"运行中",true,"bridge","安装程序"),new("tab","M5Stack TAB5","0.2.131-ui","在线",true,"upgrade-tab5","在设备上确认安装",true),UpdateDevice.From(esp,manager.View(esp))];
        int handoffs=0;string? target=null;
        using var form=new UpdateCenterForm(()=>devices,(d,p)=>{p.VerifyUnchanged();target=d.Id;if(d.Component=="bridge")return Task.FromResult(false);handoffs++;return Task.FromResult(true);},service);
        form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.ShowInTaskbar=false;
        var grid=(DataGridView)form.Controls.Find("updates",true).Single();var action=(Button)form.Controls.Find("download",true).Single();var state=(Label)form.Controls.Find("state",true).Single();
        var notes=(LinkLabel)form.Controls.Find("release-notes",true).Single();var requirement=(Label)form.Controls.Find("requirement",true).Single();
        async Task Wait(Func<bool> done){var until=DateTime.UtcNow.AddSeconds(20);while(!done()){if(DateTime.UtcNow>until)throw new TimeoutException("Update UI: "+state.Text);await Task.Delay(5);}}
        Exception? failure=null;
        // Use the same persistent UI message loop as production. DoEvents-only
        // pumping can uninstall the WinForms synchronization context between awaits.
        form.Shown+=async(_,_)=>{try {
        await Wait(()=>service.CheckedAt is not null);
        // Use row identities from here on: available rows can move as the device reconnects.
        void Select(string name){
            var row=grid.Rows.Cast<DataGridViewRow>().Single(r=>r.Cells[0].Value?.ToString()==name);
            grid.CurrentCell=row.Cells[0];
        }
        // Exercise the real update-center row, reminder and count projections with a cached catalog.
        void AssertCount(int count) {
            if(UpdateReminder.AvailableDevices(devices,service.Available).Length!=count||
               UpdateReminder.Pending(devices,service.Available,new()).Length!=count)
                throw new Exception("Firmware badge and reminder disagree with current connections");
        }
        Select(devices[0].Name);
        await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="已是最新版本");
        int firmwareCatalogRequests=Volatile.Read(ref catalogRequests);
        AssertCount(2);
        devices[1]=devices[1] with {Online=false,FreshVersion=false};
        devices[2]=devices[2] with {Online=false};
        AssertCount(0);
        var existingPreferences=new UpdatePreferences(true,["another-device:0.1.0"]);
        if(UpdateReminder.Pending(devices,service.Available,existingPreferences).Length!=0||
           !existingPreferences.Notified!.SequenceEqual(["another-device:0.1.0"]))
            throw new Exception("Offline check changed the existing notification history");
        Select(devices[1].Name);
        await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="等待连接"&&!action.Enabled);
        if(grid.CurrentRow?.Cells[1].Value?.ToString()!="上次：0.2.131-ui")throw new Exception("Offline history is not labelled");
        foreach(var language in new[]{"zh-CN","en"}) {
            UiText.Apply(language);
            if(grid.CurrentRow?.Cells[3].Value?.ToString()!=UiText.Get("updates.offline_status"))throw new Exception("Offline row not localized");
            using var capture=new Bitmap(form.Width,form.Height);form.DrawToBitmap(capture,new(Point.Empty,form.Size));capture.Save(Path.Combine(directory,$"firmware-offline-{language}.png"));
        }
        // Missing versions on either offline hardware have identical wording;
        // a valid cached version remains explicitly historical.
        var cachedTab=devices[1];var cachedEsp=devices[2];
        devices[1]=cachedTab with{Version="—"};devices[2]=cachedEsp with{Version="—",FreshVersion=false};
        foreach(var language in new[]{"zh-CN","en"}){
            UiText.Apply(language);
            await Wait(()=>grid.Rows.Cast<DataGridViewRow>().Where(r=>new[]{cachedTab.Name,cachedEsp.Name}.Contains(r.Cells[0].Value?.ToString())).All(r=>r.Cells[1].Value?.ToString()==UiText.Get("updates.connect_version")&&r.Cells[3].Value?.ToString()==UiText.Get("updates.offline_status")));
        }
        devices[1]=cachedTab;devices[2]=cachedEsp;
        UiText.Apply("zh-CN");
        devices[1]=devices[1] with {Online=true};
        AssertCount(0);
        await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="版本待确认");
        devices[1]=devices[1] with {FreshVersion=true,Version="0.2.134-ui"};
        AssertCount(0);
        await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="版本较新");
        devices[1]=devices[1] with {Version="0.2.131-ui"};
        devices[2]=devices[2] with {Online=true};
        AssertCount(2);
        await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="有更新"&&action.Enabled);
        if(Volatile.Read(ref catalogRequests)!=firmwareCatalogRequests||
           !UpdateReminder.Pending(devices,service.Available,existingPreferences).Contains("tab:0.2.133-ui")||
           UpdateReminder.Pending(devices,service.Available,existingPreferences with {Notified=["tab:0.2.133-ui"]}).Contains("tab:0.2.133-ui"))
            throw new Exception("Reconnect did not reuse catalog and preserve device-version reminder deduplication");
        if(grid.Rows.Cast<DataGridViewRow>().Single(r=>r.Cells[0].Value?.ToString()=="屏保图库").Cells[3].Value?.ToString()!="有更新")
            throw new Exception("Firmware availability changed the gallery update row");
        Console.WriteLine("FIRMWARE_UPDATE_UI_OK offline history, en/zh, two-device count and cached reconnect reminder");
        if(offlineOnly)return;

        var checkButton=(Button)form.Controls.Find("check",true).Single();
        int requestsBeforeFocus=Volatile.Read(ref catalogRequests);
        form.FocusUpdate(null);
        if(Volatile.Read(ref catalogRequests)!=requestsBeforeFocus)throw new Exception("Fresh catalog was fetched again on opening");
        clock.Advance(TimeSpan.FromMinutes(5));
        form.FocusUpdate(null);
        await Wait(()=>Volatile.Read(ref catalogRequests)>requestsBeforeFocus&&checkButton.Enabled);
        if(Volatile.Read(ref catalogRequests)!=requestsBeforeFocus+1)throw new Exception("Opening with a stale catalog did not check exactly once");
        string? SelectedName()=>grid.CurrentRow?.Cells[0].Value?.ToString();
        devices[0]=devices[0] with {Version=installedBridge};
        using(var focused=new UpdateCenterForm(()=>devices,(_,_)=>Task.FromResult(true),service)){
            focused.StartPosition=FormStartPosition.Manual;focused.Location=new(-30000,-30000);focused.ShowInTaskbar=false;focused.Show();
            var list=(DataGridView)focused.Controls.Find("updates",true).Single();
            focused.FocusUpdate(esp.Id);
            if(list.CurrentRow?.Cells[0].Value?.ToString()!=esp.Name)throw new Exception("Notification did not select the named device");
            focused.FocusUpdate(null);
            if(list.CurrentRow?.Cells[0].Value?.ToString()!=devices[0].Name||list.Rows[0].Cells[3].Value?.ToString()!="有更新")
                throw new Exception("Available updates were not prioritized");
        }
        form.FocusUpdate(UpdateCenterForm.GalleryId);
        await Wait(()=>SelectedName()=="屏保图库"&&action.Enabled&&action.Text=="管理图库…");
        if(grid.CurrentRow?.Cells[3].Value?.ToString()!="有更新"||!requirement.Text.Contains("2026.10.01 → 2026.11.01")||notes.Visible)
            throw new Exception("Gallery row did not show its update and version details");
        using(var capture=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(capture,new(Point.Empty,form.Size));capture.Save(Path.Combine(directory,"updates-gallery.png"));}
        int requestsBeforeOpening=Volatile.Read(ref catalogRequests);
        bool openedGallery=false;
        Exception? galleryFailure=null;
        form.BeginInvoke(async ()=> {
            if(Application.OpenForms.OfType<GalleryPackForm>().SingleOrDefault() is not {} gallery)return;
            openedGallery=true;
            try {
                var checkGallery=(Button)gallery.Controls.Find("gallery-check",true).Single();
                var paint=(Button)gallery.Controls.Find("painting-update",true).Single();
                await Wait(()=>checkGallery.Enabled);
                if(Volatile.Read(ref catalogRequests)!=requestsBeforeOpening||!paint.Enabled)
                    throw new Exception("Opening gallery management did not reuse the successful update catalog");
                if(form.ShowActiveGalleryInstall())throw new Exception("Idle gallery prevented exit");

                checkGallery.PerformClick();
                await Wait(()=>checkGallery.Enabled);
                if(Volatile.Read(ref catalogRequests)!=requestsBeforeOpening+1)
                    throw new Exception("Manual gallery refresh did not query the catalog");

                hold=true;
                paint.PerformClick();
                gallery.WindowState=FormWindowState.Minimized;
                if(!form.ShowActiveGalleryInstall()||gallery.WindowState!=FormWindowState.Normal)
                    throw new Exception("An exit request did not restore the active gallery install window");
                ((Button)gallery.Controls.Find("gallery-cancel",true).Single()).PerformClick();
                await Wait(()=>checkGallery.Enabled);
                if(form.ShowActiveGalleryInstall())throw new Exception("Cancelled gallery install still prevented exit");
            }catch(Exception ex){galleryFailure=ex;}
            finally{hold=false;gallery.Close();}
        });
        action.PerformClick();
        if(galleryFailure is not null)throw galleryFailure;
        if(!openedGallery||target is not null)throw new Exception("Gallery action went to the device installer instead of gallery management");
        form.FocusUpdate("bridge");
        await Wait(()=>action.Enabled&&SelectedName()==devices[0].Name);
        if(action.Text!="一键升级"||grid.CurrentRow?.Cells[3].Value?.ToString()!="有更新")
            throw new Exception("Internal bridge did not expose the one-click official upgrade");
        async Task ConfirmDesktop(bool approve,bool escape=false) {
            int prompts=0;
            using var timer=new System.Windows.Forms.Timer { Interval=25 };
            timer.Tick+=(_,_)=>{
                var dialog=Application.OpenForms.OfType<DesktopUpgradeConfirmation>().SingleOrDefault();
                if(dialog is null)return;
                prompts++;
                var labels=Descendants(dialog).OfType<Label>().Select(l=>l.Text).ToArray();
                if(action.Enabled||target is not null||state.Text!="安装包已校验，等待确认安装。"||
                    !labels.Any(t=>t.Contains(installedBridge)&&t.Contains(releasedBridge))||
                    !labels.Any(t=>t.Contains("自动打开"))||
                    ((Button)dialog.AcceptButton!).Text!="立即安装"||((Button)dialog.CancelButton!).Text!="稍后")
                    throw new Exception("Verified installer confirmation must show versions, restart details and explicit actions before handoff");
                if (!approve) {
                    CheckConfirmationSpacing(dialog);
                    using var bitmap=new Bitmap(dialog.Width,dialog.Height);
                    dialog.DrawToBitmap(bitmap,new(Point.Empty,dialog.Size));
                    bitmap.Save(Path.Combine(directory,"desktop-upgrade-confirmation.png"));
                }
                if(escape) {
                    var handled=(bool)typeof(Form).GetMethod("ProcessDialogKey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(dialog,[Keys.Escape])!;
                    if(!handled)throw new Exception("Escape did not invoke the defer action");
                }else ((Button)(approve ? dialog.AcceptButton! : dialog.CancelButton!)).PerformClick();
            };
            timer.Start();
            action.PerformClick();
            await Wait(()=>action.Enabled && prompts>0);
            if(prompts!=1)throw new Exception("Expected exactly one installation confirmation");
        }
        async Task RejectDesktop() {
            int prompts=0;
            using var timer=new System.Windows.Forms.Timer {Interval=25};
            timer.Tick+=(_,_)=>{
                if(Application.OpenForms.OfType<DesktopUpgradeConfirmation>().SingleOrDefault() is {} dialog){
                    prompts++;((Button)dialog.CancelButton!).PerformClick();
                }
            };
            badInstaller=true;timer.Start();
            action.PerformClick();
            await Wait(()=>action.Enabled);
            timer.Stop();badInstaller=false;
            if(prompts!=0||target is not null||!state.Text.StartsWith("更新未继续")||!state.Text.Contains("校验失败"))
                throw new Exception("Invalid installer must be rejected before confirmation");
        }
        await RejectDesktop();
        await ConfirmDesktop(false);
        if(target is not null || Volatile.Read(ref installerRequests)!=2 || state.Text!="已保留安装包，可稍后安装。")
            throw new Exception($"Deferring must retain the downloaded package and skip installation: {state.Text} ({installerRequests} downloads)");
        string cachedInstaller=Directory.GetFiles(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AI-bot","updates","package-downloads"),installerName,SearchOption.AllDirectories).Single();
        if(!File.ReadAllBytes(cachedInstaller).SequenceEqual(installer))throw new Exception("Defer did not preserve verified installer bytes");
        await ConfirmDesktop(false,escape:true);
        if(target is not null||Volatile.Read(ref installerRequests)!=2||state.Text!="已保留安装包，可稍后安装。"||
            !File.ReadAllBytes(cachedInstaller).SequenceEqual(installer))
            throw new Exception("Escape must preserve the installer and leave the installed software untouched");
        Console.WriteLine("ALIGNMENT-PASS WinUpgradeDeferAndEscape");
        using(var damaged=File.OpenWrite(cachedInstaller))damaged.WriteByte((byte)(installer[0]^0xff));
        await RejectDesktop();
        await ConfirmDesktop(true);
        if(Volatile.Read(ref installerRequests)!=4 || state.Text!="安装包已下载，尚未安装。"||
            !File.ReadAllBytes(cachedInstaller).SequenceEqual(installer))
            throw new Exception("Retry did not revalidate or replace a damaged installer");
        if(target!="bridge"||handoffs!=0)throw new Exception("Cancelled installer reported as handed off");
        Console.WriteLine("ALIGNMENT-PASS WinUpgradeConfirmedAfterVerification");
        Console.WriteLine("ALIGNMENT-PASS WinUpgradeVerifiedCacheReuse");
        using(var capture=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(capture,new(Point.Empty,form.Size));capture.Save(Path.Combine(directory,"installer-cancelled.png"));}
        devices[0]=devices[0] with {Version=releasedBridge};
        Select(esp.Name);await Wait(()=>action.Enabled);
        action.PerformClick();await Wait(()=>handoffs==1);
        if(target!=esp.Id)throw new Exception("Wrong device handoff");
        EspUpdateSelfTest.Usb(manager,null);devices[2]=UpdateDevice.From(esp,manager.View(esp));
        await Wait(()=>action.Enabled&&action.Text=="手动准备小屏升级");
        if(grid.CurrentRow?.Cells[3].Value?.ToString()?.Contains("有更新")==true)throw new Exception("Unknown version advertised as newer");
        using(var capture=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(capture,new(Point.Empty,form.Size));capture.Save(Path.Combine(directory,"legacy-esp.png"));}
        action.PerformClick();await Wait(()=>handoffs==2);
        await Wait(()=>action.Enabled);hold=true;waiting=new(TaskCreationOptions.RunContinuationsAsynchronously);action.PerformClick();await Wait(()=>!action.Enabled);
        EspUpdateSelfTest.Usb(manager,"0.5.0");devices[2]=UpdateDevice.From(esp,manager.View(esp));waiting.SetResult();await Wait(()=>state.Text.StartsWith("更新未继续"));
        if(handoffs!=2)throw new Exception("Changed version during download accepted");
        waiting=new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Wait(()=>action.Enabled);hold=true;action.PerformClick();await Wait(()=>!action.Enabled);
        devices=devices.Where(d=>d.Id!=esp.Id).ToArray();waiting.SetResult();await Wait(()=>state.Text.StartsWith("更新未继续")&&grid.Rows.Count==3);
        if(handoffs!=2)throw new Exception("Removed device still received update");
        Select(devices[0].Name);await Wait(()=>!action.Visible);
        if(action.Enabled||requirement.Visible||!notes.Enabled)throw new Exception("Equal version advertises an upgrade or repeats status");
        foreach(bool offline in new[]{false,true,false}) {
            Volatile.Write(ref catalogOffline,offline);
            int before=Volatile.Read(ref catalogRequests);
            Exception? notesFailure=null;bool opened=false;
            form.BeginInvoke(async ()=>{
                if(Application.OpenForms.OfType<UpdateNotesForm>().SingleOrDefault() is not {} dialog)return;
                dialog.Location=form.Location;
                opened=true;
                try {
                    var source=(ComboBox)dialog.Controls.Find("notes-source",true).First();
                    await Wait(()=>source.Enabled);
                    var displayed=(UpdateNotesForm.Source)source.SelectedItem!;
                    var expected=offline?UpdateNotesForm.Bundled("bridge").Notes:service.Available["bridge"].Notes;
                    if(displayed.Notes!=expected||(displayed.Presentation?.Key=="notes.published_source")!=!offline||
                        Volatile.Read(ref catalogRequests)!=before+1)
                        throw new Exception("The notes link did not refresh GitHub or fall back to the bundled body when offline");
                }catch(Exception ex){notesFailure=ex;}
                finally{dialog.Close();}
            });
            typeof(Control).GetMethod("InvokeOnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(notes,[notes,EventArgs.Empty]);
            if(notesFailure is not null)throw notesFailure;
            if(!opened)throw new Exception("All Release Notes link did not open its dialog");
        }
        foreach(int index in new[]{0,1}) {
            devices[index]=devices[index] with {Version=index==0?"99.0.0":"99.0.0-ui"};
            Select(devices[index].Name);await Wait(()=>grid.CurrentRow?.Cells[3].Value?.ToString()=="版本较新"&&!action.Visible&&notes.Text=="查看全部更新说明");
            if(action.Enabled||requirement.Visible||!notes.Enabled)throw new Exception("Newer local version advertises an upgrade");
            int before=handoffs;action.PerformClick();if(handoffs!=before)throw new Exception("Hidden downgrade action reached installer");
        }
        foreach(float scale in new[]{1f,1.5f,2f}) {
            using var confirmation = new DesktopUpgradeConfirmation("0.6.36", "0.6.37") {
                StartPosition = FormStartPosition.Manual, Location = new(-30000, -30000)
            };
            confirmation.Show(form);
            if (scale != 1) confirmation.Scale(new SizeF(scale, scale));
            confirmation.PerformLayout();
            CheckConfirmationSpacing(confirmation);
            using (var preview = new Bitmap(confirmation.Width, confirmation.Height)) {
                confirmation.DrawToBitmap(preview, new(Point.Empty, confirmation.Size));
                preview.Save(Path.Combine(directory, $"desktop-upgrade-{scale}.png"));
            }
            confirmation.Close();
            using var view=new UpdateCenterForm(()=>devices,(_,_)=>Task.FromResult(true),service);view.StartPosition=FormStartPosition.Manual;view.Location=new(-30000,-30000);view.ShowInTaskbar=false;view.Show();
            var list=(DataGridView)view.Controls.Find("updates",true).Single();var detail=view.Controls.Find("update-actions",true).Single();
            await Wait(()=>list.Rows.Count==devices.Length+1&&!view.Controls.Find("download",true).Single().Visible);
            if(scale!=1)view.Scale(new SizeF(scale,scale));view.PerformLayout();await Task.Yield();
            int bottom=list.RectangleToScreen(list.ClientRectangle).Bottom;
            if(detail.RectangleToScreen(detail.ClientRectangle).Top-bottom>24*scale)throw new Exception("Unused grid space separates actions from rows");
            var footer=view.Controls.Find("update-footer",true).Single();
            int allowance=footer.Parent!.Padding.Bottom+2;
            await Wait(()=>view.RectangleToScreen(view.ClientRectangle).Bottom-footer.RectangleToScreen(footer.ClientRectangle).Bottom<=allowance);
            int empty=view.RectangleToScreen(view.ClientRectangle).Bottom-footer.RectangleToScreen(footer.ClientRectangle).Bottom;
            if(empty>allowance)throw new Exception("Unused space remains above or below footer: "+empty);
            using var bitmap=new Bitmap(view.Width,view.Height);view.DrawToBitmap(bitmap,new(Point.Empty,view.Size));bitmap.Save(Path.Combine(directory,$"updates-{scale}.png"));view.Close();
        }
        UpdateNotesSelfTest.Run(directory);
        }catch(Exception ex){failure=ex;}finally{form.Close();}};
        Application.Run(form);
        if(failure is not null)throw new InvalidOperationException("Update UI regression failed",failure);
        if(offlineOnly)return;
        Console.WriteLine("UPDATE_UI_OK notification focus, gallery row, catalog reuse, install exit protection, available-first ordering, cancelled installer, production ESP view, known and legacy downloads, changed/removed target blocked, equal/newer versions hide upgrade and repeated status, aggregate notes, content-height window, 1x/1.5x/2x captures; no real installation");
    }
    private static void CheckConfirmationSpacing(DesktopUpgradeConfirmation dialog) {
        var install = (Button)dialog.AcceptButton!;
        var later = (Button)dialog.CancelButton!;
        var client = dialog.RectangleToScreen(dialog.ClientRectangle);
        var primary = install.Parent!.RectangleToScreen(install.Bounds);
        var secondary = later.Parent!.RectangleToScreen(later.Bounds);
        int bottom = client.Bottom - primary.Bottom;
        int right = client.Right - primary.Right;
        if (bottom < dialog.LogicalToDeviceUnits(20) || Math.Abs(right - bottom) > 2 ||
            secondary.Bottom != primary.Bottom || secondary.Right >= primary.Left)
            throw new InvalidOperationException($"Update confirmation button spacing: bottom={bottom}, right={right}, primary={primary}, secondary={secondary}");
    }

    private static IEnumerable<Control> Descendants(Control root) {
        foreach(Control child in root.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
}
