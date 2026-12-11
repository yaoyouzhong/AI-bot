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
                    using (var flash = new FirmwareFlashForm(preview: true))
                    {
                        ShowOffscreen(flash);
                        var option = FindBox(flash, "esp-backup-before");
                        CheckBoxVisible(option, false); Save(flash, "flash-direct-" + language);
                        option.Checked = true; CheckBoxVisible(option, true); Save(flash, "flash-backup-" + language);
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
        Console.WriteLine("ESP_BACKUP_OPTION_UI_OK isolated fixture; checked/direct handoffs and resets; zh/en snapshots; TAB5 absent");

        void Save(Form form, string name)
        {
            form.PerformLayout();
            using var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(Path.Combine(directory, name + ".png"));
        }
    }

    private static void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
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
