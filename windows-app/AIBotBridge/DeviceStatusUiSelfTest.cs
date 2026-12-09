using System.Text.Json;
namespace AIBotBridge;

internal static class DeviceStatusUiSelfTest
{
    internal static void Run(string directory) {
        Directory.CreateDirectory(directory);Exception? failure=null;
        using var loop=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new(1,1)};
        loop.Shown+=async(_,_)=>{try{await Verify();}catch(Exception ex){failure=ex;}finally{loop.Close();}};
        Application.Run(loop);if(failure is not null)throw new InvalidOperationException("Device Center status UI validation failed",failure);
        Console.WriteLine("DEVICE_CENTER_STATUS_UI_OK Windows live state/firmware/transports, opaque name/version/diagnostic, same window, zero actions");

        async Task Verify() {
            string previous=UiText.Language;int actions=0;var records=new List<object>();
            try {
                const string name="用户设备 · 等待设备连接 {0}";
                var store=new DeviceRegistryStore(Path.Combine(directory,"devices.json"));store.Migrate(null,false,false);
                var device=DeviceRegistryStore.Create(HardwareKind.Tab5,name,"001122334455");store.Add(device);
                DeviceView value=new(false,"离线","原始诊断：等待设备连接 {1}","待连接读取","未连接","等待设备回报","未连接","无");
                using var center=new DeviceCenterForm(store,_=>value,(_,_)=>actions++,(_,_)=>{actions++;return Task.CompletedTask;},()=>actions++,_=>actions++,_=>false,_=>{actions++;return Task.CompletedTask;});
                center.ShowInTaskbar=false;center.StartPosition=FormStartPosition.Manual;center.Location=new(-30000,-30000);center.Show();center.SelectDevice(device.Id);
                var identity=center.Handle;
                foreach(string language in new[]{"zh-CN","en","zh-CN"}) {
                    UiText.Apply(language);Application.DoEvents();await Task.Delay(40);
                    foreach(var (raw,key) in DeviceStatusText.Keys) {
                        Check(DeviceStatusText.Status(raw)==UiText.Get(key),"Owned state mapping mismatch");
                        Check(language=="zh-CN"?DeviceStatusText.Status(raw)==raw:DeviceStatusText.Status(raw)!=raw,"Owned state language mismatch");
                    }
                    foreach(string raw in new[]{name,value.Connection,"0.2.327-ui","未知"}) {
                        Check(DeviceStatusText.Status(raw)==raw&&DeviceStatusText.Firmware(raw)==raw,"Opaque value changed");
                    }
                    var labels=Descendants(center).Where(c=>c.Visible).OfType<Label>().ToArray();
                    Check(labels.Any(c=>c.Text==DeviceStatusText.Status("离线")),"Live state did not switch");
                    Check(labels.Any(c=>c.Text==UiText.Get("desktop.firmware")+UiText.Get("tab5.connection.wait_firmware")),"Live firmware placeholder did not switch");
                    Check(labels.Any(c=>c.Text==UiText.Get("desktop.waiting_for_status")),"Live Wi-Fi label did not switch");
                    Check(center.Handle==identity&&store.Snapshot.Devices.Single().Name==name&&actions==0,"Window/name/action changed");
                    string file=$"device-status-{records.Count}-{language}.png";
                    using var bitmap=new Bitmap(center.Width,center.Height);center.DrawToBitmap(bitmap,new(Point.Empty,center.Size));bitmap.Save(Path.Combine(directory,file));
                    records.Add(new{language,file,sameWindow=true,actions,labels=labels.Select(c=>c.Text).ToArray()});
                }
                // A reported version remains opaque through the actual label refresh.
                value=value with {Firmware="固件原文 {0} · 0.2.327-ui"};UiText.Apply("en");Application.DoEvents();
                Check(Descendants(center).OfType<Label>().Any(c=>c.Text==UiText.Get("desktop.firmware")+value.Firmware),"Reported firmware changed");
                center.Close();
            } finally {UiText.Apply(previous);File.WriteAllText(Path.Combine(directory,"device-status.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));}
        }
    }
    private static IEnumerable<Control> Descendants(Control root){foreach(Control child in root.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}}
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
}
