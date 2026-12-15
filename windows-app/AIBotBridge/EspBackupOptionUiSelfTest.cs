using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Native WinForms preview / interaction fixture. Offscreen, synthetic catalog,
// no discovery, real USB, process launch, installation, or hardware writes.
internal static class EspBackupOptionUiSelfTest
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        UiText.Initialize("zh-CN");
        CheckBackupDirectorySelection();
        CheckStandaloneReceipt();
        byte[] firmware = new byte[2048]; firmware[0] = 0xe9;
        byte[] package = UpdateSelfTest.Zip(new() { ["VERSION"] = "0.6.0"u8.ToArray(), ["firmware.bin"] = firmware });
        const string assetName = "AI-bot-0.6.0-firmware-materials.zip";
        string hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        string catalog = JsonSerializer.Serialize(new[] { UpdateSelfTest.Release("esp8266", "0.6.0", assetName, package) });
        using var service = new UpdateService(new UpdateSelfTest.Handler
        {
            Reply = (request, _) =>
            {
                string path = request.RequestUri!.AbsolutePath;
                byte[] content = path.EndsWith("SHA256SUMS.txt") ? Encoding.UTF8.GetBytes(hash + "  " + assetName + "\n")
                    : path.EndsWith(assetName) ? package : Encoding.UTF8.GetBytes(catalog);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
            }
        }, new UpdateSelfTest.Clock());
        UpdateDevice[] devices =
        [
            new("esp-a", "Fixture A", "0.5.10", "Online", true, "flash", "USB", true),
            new("esp-b", "Fixture B", "0.5.10", "Online", true, "flash", "USB", true),
            new("tab5", "Fixture TAB5", "0.2.133-ui", "Online", true, "upgrade-tab5", "Device", true),
            new("bridge", "Fixture bridge", "0.6.0", "Running", true, "bridge", "Desktop", true)
        ];
        var handoffs = new List<(string Id, bool Backup)>();
        using var update = new UpdateCenterForm(() => devices, (device, prepared, backup) =>
        {
            prepared.VerifyUnchanged();
            Check(device.Component == "esp8266", "Unexpected target handoff");
            handoffs.Add((device.Id, backup));
            // Capture the actual flash form with the selected value; never open a real flash operation.
            using var flash = new FirmwareFlashForm(preview: true, preparedFirmware: prepared.File, backupBefore: backup);
            ShowOffscreen(flash);
            Check(FindBox(flash, "esp-backup-before").Checked == backup, "Handoff checkbox not preserved");
            Save(flash, $"handoff-{handoffs.Count}-{UiText.Language}");
            return Task.FromResult(true);
        }, service);
        Place(update);
        Exception? failure = null;
        update.Shown += async (_, _) =>
        {
            try
            {
                await Wait(() => service.CheckedAt is not null);
                var grid = (DataGridView)update.Controls.Find("updates", true).Single();
                var action = (Button)update.Controls.Find("download", true).Single();
                var check = FindBox(update, "update-esp-backup-before");
                void Select(string name)
                {
                    var row = grid.Rows.Cast<DataGridViewRow>().Single(r => r.Cells[0].Value?.ToString() == name);
                    grid.CurrentCell = row.Cells[0];
                }
                foreach (var language in new[] { "zh-CN", "en" })
                {
                    UiText.Apply(language);
                    Check(UiText.Get("flash.backup_before") != "flash.backup_before", "Missing localized checkbox label");
                    using (var only = new FirmwareFlashForm(preview:true,backupOnlyMode:true))
                    {
                        ShowOffscreen(only);
                        var buttons = Descendants(only).OfType<Button>().Where(b=>b.Visible).ToArray();
                        var backup = buttons.Single(b=>b.Text==UiText.Get("flash.backup"));
                        Check(backup.Enabled && !FindBox(only,"esp-backup-before").Visible &&
                            !buttons.Any(b=>b.Text==UiText.Get("flash.start") || b.Text==UiText.Get("flash.pick")), "Backup-only exposed firmware actions");
                        Save(only,"backup-only-"+language);
                    }
                    using (var flash = new FirmwareFlashForm(preview: true))
                    {
                        ShowOffscreen(flash);
                        var option = FindBox(flash, "esp-backup-before");
                        CheckBoxVisible(option, false); Save(flash, "flash-direct-" + language);
                        option.Checked = true; CheckBoxVisible(option, true); Save(flash, "flash-backup-" + language);
                    }
                    foreach(var key in new[] {"flash.write_confirming","flash.write_connected","flash.write_unconfirmed","flash.backup_directory_title","flash.backup_directory_invalid"})
                        Check(UiText.Get(key)!=key,"Missing flash result/backup directory localization: "+key);
                    EspFlashUsbHandshake? observed = null;
                    int observations = 0;
                    using (var flash = new FirmwareFlashForm(preview: true,observeHandshake:() => { observations++; return observed; }))
                    {
                        ShowOffscreen(flash);
                        void Expect(string key) {
                            var status = Descendants(flash).OfType<Label>().Single(l=>l.Text == UiText.Get(key));
                            Check(status.Visible && status.Width>=status.GetPreferredSize(Size.Empty).Width,"Missing/clipped result status "+key);
                            Check(flash.LastSucceeded,"Connection confirmation must not turn verified write into a failure");
                        }
                        const string identity = @"USB\VID_1A86&PID_7523\FIXTURE";
                        flash.PreviewVerifiedOperation(false,true,identity,100,200);
                        Expect("flash.write_confirming"); Save(flash,"flash-confirming-"+language);
                        observed = new(identity,99); flash.PreviewReconnectTick(300); Expect("flash.write_confirming");
                        observed = new(identity,100); flash.PreviewReconnectTick(400); Expect("flash.write_confirming");
                        observed = new(@"USB\VID_1A86&PID_7523\WRONG",401); flash.PreviewReconnectTick(500); Expect("flash.write_confirming");
                        observed = new(identity,1000); flash.PreviewReconnectTick(501); Expect("flash.write_confirming");
                        observed = null; flash.PreviewReconnectTick(200+EspFlashReconnectReceipt.WaitMilliseconds); Expect("flash.write_unconfirmed"); Save(flash,"flash-unconfirmed-"+language);
                        observed = new(identity.ToLowerInvariant(),21_000);
                        flash.PreviewReconnectTick(21_001); Expect("flash.write_connected"); Save(flash,"flash-connected-"+language);
                        // Completion is a historical verified receipt, not a
                        // persistent guarantee of today’s USB connection.
                        observed = null; flash.PreviewReconnectTick(21_100); Expect("flash.write_connected");
                        int priorObservations=observations;
                        flash.PreviewVerifiedOperation(true,true,identity,21_200,21_300); Expect("flash.backup_ok");
                        flash.PreviewReconnectTick(21_500); Check(observations==priorObservations,"Backup-only operation must not start write reconnection observer");
                    }
                    using (var standalone = new FirmwareFlashForm(preview: true))
                    {
                        ShowOffscreen(standalone);
                        standalone.PreviewVerifiedOperation(false,true,"fixture",100,200);
                        Check(standalone.LastSucceeded&&Descendants(standalone).OfType<Label>().Any(l=>l.Text==UiText.Get("flash.write_unconfirmed")),"No resident handshake observer may claim connection");
                        standalone.PreviewVerifiedOperation(false,false,"fixture",100,200);
                        Check(Descendants(standalone).OfType<Label>().Any(l=>l.Text==UiText.Get("flash.write_start_bridge")),"Standalone without bridge must keep start-bridge guidance");
                    }
                    using (var install = new FirstInstallForm(HardwareKind.Esp8266, preview: true))
                    {
                        ShowOffscreen(install);
                        var option = FindBox(install, "esp-backup-before");
                        CheckBoxVisible(option, false); Save(install, "install-direct-" + language);
                        option.Checked = true; CheckBoxVisible(option, true); Save(install, "install-backup-" + language);
                    }
                    using (var restart = new FirstInstallForm(HardwareKind.Esp8266, preview: true, previewRestart: true))
                    {
                        ShowOffscreen(restart);
                        Check(!FindBox(restart, "esp-backup-before").Visible, "Restart must not show a new backup option");
                        var direct = UiText.Get("install.esp_verified_direct");
                        Check(direct != "install.esp_verified_direct" && Descendants(restart).OfType<Label>().Any(l => l.Visible && l.Text == direct), "Direct restart claims an incorrect result");
                        Check(!Descendants(restart).OfType<Label>().Any(l => l.Visible && l.Text == UiText.Get("install.verified")), "Direct restart falsely reports backup");
                        Save(restart, "install-direct-restart-" + language);
                    }
                    using (var tabService = new Tab5Service())
                    using (var tab = new FirstInstallForm(HardwareKind.Tab5, tabService, preview: true, returnToAdd: false))
                    {
                        ShowOffscreen(tab);
                        Check(tab.Controls.Find("esp-backup-before", true).Length == 0, "TAB5 first install must not have an ESP option");
                        Save(tab, "tab5-unchanged-" + language);
                    }
                    Select("Fixture A"); await Wait(() => check.Visible && action.Enabled);
                    CheckBoxVisible(check, false); Save(update, "update-direct-" + language);
                    check.Checked = true;
                    // A normal periodic refresh must not lose the current selection.
                    await Task.Delay(2200); CheckBoxVisible(check, true);
                    Save(update, "update-backup-" + language);
                    Select("Fixture B"); await Wait(() => check.Visible && !check.Checked);
                    check.Checked = true; Select("Fixture TAB5"); await Wait(() => !check.Visible);
                    Select("Fixture bridge"); await Wait(() => !check.Visible);
                    Select(UiText.Get("updates.gallery")); await Wait(() => !check.Visible);
                    Select("Fixture A"); await Wait(() => check.Visible && action.Enabled);
                    CheckBoxVisible(check, false);
                    int count = handoffs.Count;
                    check.Checked = true;
                    action.PerformClick();
                    await Wait(() => handoffs.Count == count + 1 && action.Enabled);
                    Check(handoffs[^1] == ("esp-a", true) && !check.Checked, "Checked selection not handed off/reset");
                    action.PerformClick();
                    await Wait(() => handoffs.Count == count + 2 && action.Enabled);
                    Check(handoffs[^1] == ("esp-a", false) && !check.Checked, "Default direct selection not handed off/reset");
                }
            }
            catch(Exception ex) { failure = ex; }
            finally { update.Close(); }
        };
        Application.Run(update);
        if (failure is not null) throw new InvalidOperationException("ESP8266 optional-backup native UI fixture failed", failure);
        File.WriteAllText(Path.Combine(directory, "native-ui-result.json"), JsonSerializer.Serialize(new
        {
            status = "pass", languages = new[] { "zh-CN", "en" }, synthetic = true,
            handoffs = handoffs.Select(item => new { item.Id, item.Backup })
        }));
        Console.WriteLine("ESP_BACKUP_OPTION_UI_OK isolated fixture; checked/direct handoffs, local remembered directory/cancel/invalid/no prompt, verified-write reconnect receipts; zh/en snapshots; TAB5 absent");

        void Save(Form form, string name)
        {
            form.PerformLayout();
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(Path.Combine(directory, name + ".png"));
        }
    }

    private static void CheckBackupDirectorySelection()
    {
        Check(AppPaths.IsPublicSelfTest,"Directory selection test requires isolated profile");
        int calls = 0;
        var skipped = EspBackupDirectoryChoice.SelectWithPicker(false, _ => throw new InvalidOperationException("Unchecked backup opened folder picker"));
        Check(skipped.Proceed && skipped.Directory is null,"Unchecked backup must skip picker and proceed");
        var defaultChoice = FirmwareFlasher.BackupDirectory;
        var cancel = EspBackupDirectoryChoice.SelectWithPicker(true, initial => {
            calls++; Check(initial==defaultChoice,"First picker must use original directory"); return null;
        });
        Check(!cancel.Proceed && cancel.Directory is null && calls==1,"Canceled backup choice must not proceed");
        var selectedDirectory=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"esp-backup-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(selectedDirectory);
        var sentinel=Path.Combine(selectedDirectory,"existing.txt");
        File.WriteAllText(sentinel,"unchanged");
        try {
            var selected=EspBackupDirectoryChoice.SelectWithPicker(true,initial=>{
                Check(initial==defaultChoice,"Canceled selection must not change preference");
                return selectedDirectory;
            });
            Check(selected.Proceed&&selected.Directory==selectedDirectory,"Explicit local selection must become operation directory");
            Check(EspBackupDirectoryChoice.CurrentDirectory()==selectedDirectory,"Remember explicit selection");
            Check(Directory.GetFiles(selectedDirectory).SequenceEqual(new[]{sentinel})&&File.ReadAllText(sentinel)=="unchanged","Writability check must not leave a file or touch existing content");
            var retry=EspBackupDirectoryChoice.SelectWithPicker(true,initial=>{
                Check(initial==selectedDirectory,"Next picker must start with last explicit selection");return null;
            });
            Check(!retry.Proceed&&EspBackupDirectoryChoice.CurrentDirectory()==selectedDirectory,"Cancel must not reset remembered directory");
            foreach(var bad in new[]{sentinel,Path.Combine(selectedDirectory,"does-not-exist")}) {
                bool rejected=false;
                try { _=EspBackupDirectoryChoice.SelectWithPicker(true,_=>bad); }
                catch(IOException ex) { rejected=ex.Message==UiText.Get("flash.backup_directory_invalid"); }
                Check(rejected&&EspBackupDirectoryChoice.CurrentDirectory()==selectedDirectory,"Invalid/unavailable directory must stop operation and retain preference");
            }
        } finally { Directory.Delete(selectedDirectory,true); }
    }

    private static void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    // Production window factory and real local pipe, no device scan or write.
    internal static void CheckStandaloneReceipt()
    {
        const string identity = @"USB\VID_1A86&PID_7523\TEST";
        var name = "AIBotBridge.FlashUsb.test." + Guid.NewGuid().ToString("N");
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int sideEffects = 0, queries = 0;
        EspFlashUsbHandshake? sample = null;
        var server = Task.Run(() => FlashUsbLease.ServeAsync(
            _ => { Interlocked.Increment(ref sideEffects); return Task.CompletedTask; },
            () => Interlocked.Increment(ref sideEffects),
            _ => { Interlocked.Increment(ref sideEffects); return Task.CompletedTask; },
            shutdown.Token, name, () => { Interlocked.Increment(ref queries); return Volatile.Read(ref sample); }));
        long now = Environment.TickCount64;
        long start = now - 30_100;
        using var form = FirmwareFlashForm.Standalone("COM7", preview: true, testPipe: name);
        void Expect(FirmwareFlashForm window, string key) =>
            Check(Descendants(window).OfType<Label>().Any(l => l.Text == UiText.Get(key)), key);
        void Poll()
        {
            var tick = form.PollReconnectAsync();
            long deadline = Environment.TickCount64 + 3000;
            while (!tick.IsCompleted)
            {
                if (Environment.TickCount64 >= deadline) throw new TimeoutException("Receipt query stalled");
                Application.DoEvents();
                Thread.Sleep(1);
            }
            tick.GetAwaiter().GetResult();
        }
        try
        {
            Poll();
            Check(!form.LastSucceeded && queries == 0, "No receipt before verified write");
            form.PreviewVerifiedOperation(true,true,identity,start,now);
            Poll(); Expect(form,"flash.backup_ok");
            form.PreviewVerifiedOperation(false,false,identity,start,now);
            Poll(); Expect(form,"flash.write_start_bridge");
            Check(queries == 0, "Backup and absent bridge do not query");
            form.PreviewVerifiedOperation(false,true,identity,start,now);
            Poll(); Expect(form,"flash.write_confirming");
            Volatile.Write(ref sample, new(identity,start));
            Poll(); Expect(form,"flash.write_confirming");
            Volatile.Write(ref sample, new(identity+"-OTHER",now));
            Poll(); Expect(form,"flash.write_confirming");
            Volatile.Write(ref sample, new(identity,long.MaxValue));
            Poll(); Expect(form,"flash.write_confirming");
            Volatile.Write(ref sample, null);
            form.PreviewVerifiedOperation(false,true,identity,start,now-30000);
            Poll(); Expect(form,"flash.write_unconfirmed");
            Volatile.Write(ref sample, new(identity.ToLowerInvariant(),now));
            Poll(); Expect(form,"flash.write_connected");
            int seen = queries;
            Poll();
            Check(seen == 6 && queries == seen && sideEffects == 0, "Read-only queries stop after success");

            using var local = new FirmwareFlashForm(preview:true,bridgeRunning:true,observeHandshake:()=>sample);
            local.PreviewVerifiedOperation(false,true,identity,start,now);
            Expect(local,"flash.write_connected");
            Check(queries == seen, "Device center uses its resident observer");
        }
        finally
        {
            shutdown.Cancel();
            server.GetAwaiter().GetResult();
        }
        form.PreviewVerifiedOperation(false,true,identity,start,now-30000);
        Poll(); Expect(form,"flash.write_unconfirmed");
        Console.WriteLine("ESP_RECONNECT_OK standalone/device-center/no-write/backup/no-bridge/missing/old/wrong/future/late/no-side-effects/unavailable");
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach(var descendant in Descendants(child)) yield return descendant;
        }
    }
    private static CheckBox FindBox(Form form, string name) => (CheckBox)form.Controls.Find(name, true).Single();
    private static void CheckBoxVisible(CheckBox box, bool expectedChecked)
    {
        Check(box.Visible && box.Enabled && box.Checked == expectedChecked, "Checkbox visibility, enabled state or checked value");
        Check(box.Text == UiText.Get("flash.backup_before"), "Checkbox localization not applied");
        Check(box.Width >= box.GetPreferredSize(Size.Empty).Width && box.Height >= box.GetPreferredSize(Size.Empty).Height,
            "Checkbox text may be clipped");
    }
    private static void Place(Form form)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new(-30000, -30000);
        form.ShowInTaskbar = false;
    }
    private static void ShowOffscreen(Form form)
    {
        Place(form); form.Show(); form.PerformLayout();
    }
    private static async Task Wait(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!done())
        {
            if (DateTime.UtcNow >= until) throw new TimeoutException("Optional-backup UI fixture did not reach expected state");
            await Task.Delay(20);
        }
    }
}
