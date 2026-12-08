using System.Drawing.Imaging;

namespace AIBotBridge;

internal static class UiLanguageSelfTest
{
    private static void Check(bool value,string reason){if(!value)throw new InvalidOperationException("UI_LANGUAGE: "+reason);}
    private static IEnumerable<Control> Children(Control root)=>root.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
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
        editor.ShowInTaskbar=false;editor.StartPosition=FormStartPosition.Manual;editor.Location=new(-20000,-20000);editor.Show();
        var content=Children(editor).OfType<TextBox>().Single(field=>field.Name=="birthday-name");
        content.Text="草稿 Draft {0}{1}";
        var editorHandle=editor.Handle;var fingerprint=editor.EditFingerprint;
        Check(UnsavedChanges.HasChanges(editor),"Real birthday editor did not track its unsaved draft");
        string before=content.Text;
        void Capture(string name){center.PerformLayout();Application.DoEvents();using var image=new Bitmap(center.Width,center.Height);center.DrawToBitmap(image,new Rectangle(Point.Empty,center.Size));image.Save(Path.Combine(directory,name+".png"),ImageFormat.Png);}
        Capture("zh-device-center");
        control.Selector.SelectedIndex=1;control.SaveButton.PerformClick();Application.DoEvents();
        Check(UiText.Language=="en"&&center.Text=="AI-bot · Device Center","Save did not update the actual device center immediately");
        Check(pages.SelectedTab==selected&&content.Text==before&&!content.IsDisposed,"Switch replaced the current page or content");
        Check(editor.Handle==editorHandle&&ReferenceEquals(Children(editor).OfType<TextBox>().Single(field=>field.Name=="birthday-name"),content)&&editor.EditFingerprint==fingerprint&&UnsavedChanges.HasChanges(editor),"Switch replaced the real editor or its unsaved state");
        Check(menu.Items[0].Text=="Device Center"&&menu.Items.Cast<ToolStripItem>().Any(i=>i.Text?.Contains("保存 / current device {1}")==true),"Menu or opaque device name changed incorrectly");
        Check(BridgeSettings.Load().Get(UiText.SettingKey)=="en","Fresh settings load did not retain the selection");
        Capture("en-device-center");
        using var failure=new UiLanguageControl(_=>(false,"simulated I/O"),"en");
        selected.Controls.Add(failure);failure.Selector.SelectedIndex=0;failure.SaveButton.PerformClick();
        Check(UiText.Language=="en"&&failure.Receipt.Text.StartsWith("Could not save",StringComparison.Ordinal),"Failed save applied a language or claimed success");
        selected.Controls.Remove(failure);
        control.Selector.SelectedIndex=0;control.SaveButton.PerformClick();
        Check(UiText.Language=="zh-CN"&&center.Text=="AI-bot · 设备中心"&&content.Text==before,"Switch back changed content");
        Check(editor.Handle==editorHandle&&ReferenceEquals(Children(editor).OfType<TextBox>().Single(field=>field.Name=="birthday-name"),content)&&editor.EditFingerprint==fingerprint&&UnsavedChanges.HasChanges(editor),"Switch back reset the real editor draft");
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
        center.Close();Console.WriteLine("DESKTOP_UI_NATIVE_OK immediate_save persistence failure_preserved real_editor_identity_body_dirty_cancel_unchanged_store menu current_page");
    }
}
