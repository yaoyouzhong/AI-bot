using System.Drawing.Imaging;
using System.Net;
namespace AIBotBridge;

// Actual production windows with isolated stores and offline capabilities. Locale
// updates must not turn into user actions or reload an artwork from disk.
internal sealed class UiLanguageRemainingValidation : IDisposable
{
    private sealed class OfflineComponent : ITightVncController {
        internal int Reads,Actions;
        public Task<TightVncState> InspectAsync(CancellationToken token){Reads++;return Task.FromResult(new TightVncState(TightVncKind.Existing,true,true,Detail:"原诊断 Raw {0}{1}"));}
        public Task<TightVncResult> ChangeAsync(string action,string instance,CancellationToken token){Actions++;throw new InvalidOperationException("Component action forbidden");}
    }
    private readonly string _directory,_launchers;
    private readonly Form[] _forms;
    private readonly IntPtr[] _handles;
    private readonly string[] _drafts;
    private readonly (Form Form,string Key)[] _captions;
    private const string DeviceName="设备 Device {0}{1}";
    private readonly OfflineComponent _component=new();
    private readonly UpdateService _updates;
    private readonly GalleryBrowserForm _browser,_emptyBrowser;
    private readonly GalleryImageView _image;
    private readonly GalleryReaderTabs _reader,_emptyReader;
    private readonly string _work,_original;
    private readonly int _revision,_reads;
    private int _actions,_exchanges,_brightnessReads;
    private readonly int _initialExchanges,_initialBrightness;
    internal UiLanguageRemainingValidation(string directory) {
        _directory=directory;_launchers=Path.Combine(directory,"remaining-launchers.json");
        var computer=new ComputerControlForm(new(_launchers));
        var access=new WifiKeyboardAccessStore(Path.Combine(directory,"remaining-wifi.dat"));
        var setup=new ComputerUnlockSetup(access,_component,helper:()=>false,installHelper:()=>{_actions++;throw new InvalidOperationException("Installer forbidden");},check:_=>{_actions++;throw new InvalidOperationException("Connection forbidden");});
        var pin=new Tab5PinForm(new(Path.Combine(directory,"remaining-pin.dat")),()=>null,()=>{_actions++;return false;},setup);
        var wifi=new WifiUnlockForm(access,()=>{_actions++;return false;},_=>{_actions++;throw new InvalidOperationException("Connection forbidden");},_component);
        var history=new QuotaTrendForm(new(Path.Combine(directory,"remaining-history")),presentationOnly:true);history.SetTestView(0,1,true);
        var displayValue=new Tab5DisplaySettings("00112233",50,40,false,-1,true,15,5,true,[1,1,1,1,1,1,1,1],[0,1,2,3,4,5,6,7]);
        var display=new Tab5DisplaySettingsForm((value,_)=>{_exchanges++;if(value is not null){_actions++;throw new InvalidOperationException("Device write forbidden");}return Task.FromResult(displayValue);});
        var cycle=new CycleSettingsForm(()=>{_brightnessReads++;return Task.FromResult(new UsbDeviceInfo("esp8266",1,"127.0.0.1","auto",50,false,false,0,0,0));},_=>{_actions++;return false;},_=>_actions++);
        var connection=new LegacyDeviceSettingsForm(view:()=>new(false,"原状态 Raw {0}","USB","raw-version"),resetNetwork:()=>_actions++);
        var pets=new PetGalleryForm(_=>_actions++,load:false);
        var fixture=GalleryBrowserSelfTest.Fixture(Path.Combine(directory,"remaining-art-fixture"));
        _browser=new GalleryBrowserForm(fixture,new DateOnly(2026,1,1));
        string legacyRoot=Path.Combine(directory,"remaining-art-legacy"),legacyCategory=Path.Combine(legacyRoot,"calligraphy");Directory.CreateDirectory(legacyCategory);
        foreach(string source in Directory.EnumerateFiles(Path.Combine(directory,"remaining-art-fixture","calligraphy")))
            if(Path.GetFileName(source)!="guides.zh.json")File.Copy(source,Path.Combine(legacyCategory,Path.GetFileName(source)),true);
        _emptyBrowser=new GalleryBrowserForm(new Tab5Gallery(Path.Combine(legacyRoot,"legacy"),legacyRoot),new DateOnly(2026,1,1));
        _updates=new UpdateService(new UpdateSelfTest.Handler{Reply=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("[]")})});
        var catalog=_updates.CheckAsync(CancellationToken.None);while(!catalog.IsCompleted){Application.DoEvents();Thread.Sleep(10);}catalog.GetAwaiter().GetResult();
        var gallery=new GalleryPackForm(_updates,_=>_actions++,()=>{_actions++;return null;});
        _forms=[computer,pin,wifi,history,display,cycle,connection,pets,_browser,gallery,_emptyBrowser];
        _captions=[(computer,"computer.title"),(display,"display.title"),(cycle,"display.title"),(connection,"connection.title"),(pets,"petgallery.assets"),(_browser,"gallery.browser"),(_emptyBrowser,"gallery.browser")];
        foreach(var (form,key) in _captions)UiText.DeviceTitle(form,()=>DeviceName,key);
        foreach(var form in _forms){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();}
        var limit=DateTime.UtcNow.AddSeconds(15);
        while((_browser.PendingLoads>0||_browser.SelectedWorkId is null||_emptyBrowser.PendingLoads>0||_emptyBrowser.SelectedWorkId is null)&&DateTime.UtcNow<limit){Application.DoEvents();Thread.Sleep(10);}
        Application.DoEvents();Require(_browser.PendingLoads==0&&_browser.SelectedWorkId is not null&&_emptyBrowser.PendingLoads==0&&_emptyBrowser.SelectedWorkId is not null,"Actual artwork did not load");
        Children(computer).OfType<TextBox>().First(t=>!t.ReadOnly).Text="草稿 Draft {0}{1}";
        foreach(var text in Children(pin).OfType<TextBox>())text.Text="draft{0}{1}";
        _reader=Children(_browser).OfType<GalleryReaderTabs>().Single();_emptyReader=Children(_emptyBrowser).OfType<GalleryReaderTabs>().Single();
        ((Button)_emptyBrowser.Controls.Find("browse-toggle-reading",true).Single()).PerformClick();
        _reader.SelectedIndex=2;_reader.Bodies["原文"].Select(3,7);
        ((Button)_browser.Controls.Find("browse-toggle-reading",true).Single()).PerformClick();
        _image=Children(_browser).OfType<GalleryImageView>().Single();_image.ZoomAt(2,new(_image.Width/2,_image.Height/2));
        _work=_browser.SelectedWorkId!;_original=_reader.Bodies["原文"].Text;_revision=_image.ImageRevision;
        _handles=_forms.Select(f=>f.Handle).ToArray();_drafts=_forms.Select(Draft).ToArray();
        _reads=_component.Reads;_initialExchanges=_exchanges;_initialBrightness=_brightnessReads;Check();
    }
    private static IEnumerable<Control> Children(Control view)=>view.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
    private static string Draft(Form form)=>System.Text.Json.JsonSerializer.Serialize(Children(form).Select(c=>c switch{TextBox t when !t.ReadOnly=>"text:"+t.Text,ComboBox p=>"option:"+p.SelectedIndex,CheckBox b=>"check:"+b.Checked,NumericUpDown n=>"number:"+n.Value,ListView list=>"list:"+string.Join(",",list.Items.Cast<ListViewItem>().Select(i=>i.Tag+":"+i.Checked)),_=>null}).Where(x=>x is not null));
    private static void Require(bool value,string message){if(!value)throw new InvalidOperationException("Remaining UI: "+message);}
    internal void Check(){
        Require(_captions.All(item=>item.Form.Text==DeviceName+" · "+UiText.Get(item.Key)),"Actual device-window caption changed the device name or missed its language");
        Require(_forms.Select((f,i)=>f.Handle==_handles[i]&&Draft(f)==_drafts[i]).All(v=>v),"Locale changed a window/control draft or selection");
        Require(_actions==0&&_component.Actions==0&&_component.Reads==_reads&&_exchanges==_initialExchanges&&_brightnessReads==_initialBrightness,"Locale invoked a component/device/network/installation action or reread");
        Require(_emptyReader.Bodies["简介"].Text==UiText.Get("gallery.no_introduction"),"Missing-introduction interface hint did not follow the language");
        Require(_browser.SelectedWorkId==_work&&_browser.PendingLoads==0&&_image.ImageRevision==_revision&&_image.Zoom==2&&_reader.SelectedIndex==2&&_reader.Bodies["原文"].Text==_original&&_reader.Bodies["原文"].SelectionStart==3&&_reader.Bodies["原文"].SelectionLength==7,"Locale reset an artwork, image, zoom, reading chapter or original-text selection");
        Require(UnsavedChanges.HasChanges(_forms[0])&&!File.Exists(_launchers),"Actual computer draft was saved or lost");
    }
    internal void Capture(string prefix){foreach(var form in _forms){form.PerformLayout();Application.DoEvents();using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(_directory,prefix+"-remaining-"+form.GetType().Name+(ReferenceEquals(form,_emptyBrowser)?"-missing-introduction":"")+".png"),ImageFormat.Png);}}
    internal void Complete(){Check();var previous=UnsavedChanges.Confirm;try{UnsavedChanges.Confirm=_=>true;foreach(var form in _forms)form.Close();}finally{UnsavedChanges.Confirm=previous;}Require(!File.Exists(_launchers),"Cancel saved a launcher draft");Console.WriteLine("DESKTOP_UI_REMAINING_OK quota computer unlock display connection gallery pets actual_windows opaque_drafts original_selection zoom stable_options zero_actions_no_reread cancel_no_save");}
    public void Dispose(){foreach(var form in _forms)form.Dispose();_updates.Dispose();}
}
