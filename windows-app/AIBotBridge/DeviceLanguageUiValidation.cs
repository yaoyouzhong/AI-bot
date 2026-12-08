using System.Reflection;
namespace AIBotBridge;

internal static class DeviceLanguageUiValidation
{
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);UiText.Initialize("zh-CN");int writes=0,controls=0;
        UsbDeviceInfo info=new("AI-bot",1,"","auto",70,true,true,1,1,0,DeviceId:"esp8266-aabbccddeeff",DisplayLanguage:"zh-CN",DisplayLanguageSupported:true);
        Task<UsbDeviceInfo> Read()=>Task.FromResult(info);
        Task<UsbDeviceInfo> Change(string value)=>DeviceDisplayLanguage.ChangeAsync(value,Read,v=>{writes++;info=info with{DisplayLanguage=v};return Task.FromResult(true);},_=>{});
        using(var window=new CycleSettingsForm(Read,_=>{controls++;return false;},_=>controls++,Change)) {
            window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;window.Location=new(-20000,-20000);window.Show();Application.DoEvents();
            var selector=window.Controls.Find("device-display-language",true).OfType<ComboBox>().Single();
            if(!selector.Enabled||selector.SelectedIndex!=0)throw new InvalidOperationException("Capability selection missing.");
            UiText.Apply("en");Application.DoEvents();if(writes!=0||selector.SelectedIndex!=0)throw new InvalidOperationException("App language changed device preference.");
            selector.SelectedIndex=1;typeof(ComboBox).GetMethod("OnSelectionChangeCommitted",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(selector,[EventArgs.Empty]);Application.DoEvents();
            if(writes!=1||selector.SelectedIndex!=1||info.DisplayLanguage!="en"||controls!=0)throw new InvalidOperationException("Device selector changed controls or did not confirm.");
            foreach(string appLanguage in new[]{"en","zh-CN"}) {
                UiText.Apply(appLanguage);window.PerformLayout();Application.DoEvents();
                if(selector.SelectedIndex!=1||writes!=1||controls!=0)throw new InvalidOperationException("UI relabel performed a device action.");
                var bounds=window.RectangleToClient(selector.RectangleToScreen(selector.ClientRectangle));if(!window.ClientRectangle.Contains(bounds))throw new InvalidOperationException("Device language selector clipped.");
                using var bitmap=new Bitmap(window.Width,window.Height);window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(output,appLanguage+"-esp-display.png"));
            }
            window.Close();
        }
        info=info with{DisplayLanguage=null,DisplayLanguageSupported=null};
        using(var legacy=new CycleSettingsForm(Read,_=>false,null,Change)){legacy.ShowInTaskbar=false;legacy.StartPosition=FormStartPosition.Manual;legacy.Location=new(-20000,-20000);legacy.Show();Application.DoEvents();if(legacy.Controls.Find("device-display-language",true).OfType<ComboBox>().Single().Enabled)throw new InvalidOperationException("Legacy firmware selector enabled.");legacy.Close();}
        var now=DateTimeOffset.FromUnixTimeSeconds(1796774400);
        var snapshot=new StatusSnapshot(1,"00:00:00",1796774400,0,now,new ToolState("idle",null),new ToolState("idle",null),Weather:new("原城市 Raw {0}","冻毛毛雨",20,25,15,60,57,null,142,"fixture",now,true));
        foreach(var mode in new[]{"weather","screensaver"}){using var bitmap=MirrorForm.RenderSnapshot(snapshot,mode,"en");bitmap.Save(Path.Combine(output,"en-mirror-"+mode+".png"));}
        Console.WriteLine("DEVICE_LANGUAGE_NATIVE_UI_OK isolated; outer language preserves selection; one setting write; zero control actions; legacy disabled");
    }
}
