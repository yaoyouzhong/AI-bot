using System.IO.Ports;
using System.Reflection;
using System.Text.Json;

namespace AIBotBridge;
internal static class EspUpdateSelfTest
{
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    internal static (DeviceServiceManager Manager, RegisteredDevice Device) Fixture(BridgeRuntime runtime) {
        var manager=new DeviceServiceManager(runtime,0,CancellationToken.None);
        var device=DeviceRegistryStore.Create(HardwareKind.Esp8266,"Test ESP",null);
        return (manager,device);
    }
    internal static void Usb(DeviceServiceManager manager,string? version) {
        var json=JsonSerializer.SerializeToElement(new {version=1,type="pong",device="esp8266",firmware=version});
        string wire=version is null?"@AIBOT {\"version\":1,\"type\":\"pong\",\"device\":\"esp8266\"}":"@AIBOT "+json.GetRawText();
        Check(SerialPublisher.TryParsePong(wire,out _,out string? firmware),"ESP pong rejected");
        Set(manager.Serial,"_portName","COM7");Set(manager.Serial,"_lastStatusWrittenAt",Environment.TickCount64);Set(manager.Serial,"_usbFirmwareVersion",firmware);
    }
    private static void Set(object value,string name,object? field)=>value.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(value,field);
    internal static void Run() {
        using var runtime=new BridgeRuntime(startRefresh:false);
        var (manager,device)=Fixture(runtime);
        var package=new UpdateAsset("AI-bot-0.6.0-firmware-materials.zip",new Uri("https://github.com/yaoyouzhong/AI-bot/releases/download/esp8266-v0.6.0/AI-bot-0.6.0-firmware-materials.zip"),1);
        var release=new ComponentUpdate("esp8266","0.6.0",new Version(0,6,0),"",package,package);
        UpdateDevice Capture()=>UpdateDevice.From(device,manager.View(device));
        Check(UpdateService.PreparationBlocked(Capture(),release) is not null,"Unconnected target allowed");
        Usb(manager,null);var legacy=Capture();
        Check(legacy.Online&&legacy.Version==EspFirmwareVersion.Legacy,"Production device view lost legacy identity");
        Check(UpdateService.Blocked(legacy,release) is not null&&UpdateService.PreparationBlocked(legacy,release) is null,"Legacy migration is not distinct from upgrade");
        Check(UpdateReminder.Pending([legacy],new Dictionary<string,ComponentUpdate>{{"esp8266",release}},new()).Length==0,"Legacy unknown falsely notified as newer");
        Check(UpdateService.PreparationBlocked(legacy with {Online=false},release) is not null,"Offline legacy accepted");
        Check(UpdateService.PreparationBlocked(legacy with {Enabled=false},release) is not null,"Disabled legacy accepted");
        Check(UpdateService.PreparationBlocked(legacy,release with {Checksums=null}) is not null,"Legacy bypassed checksum gate");
        Usb(manager,"0.5.0");var older=Capture();Check(UpdateService.Blocked(older,release) is null,"Reported old firmware not updatable");
        Check(!UpdateService.SameTarget(legacy,older,release),"Version changed during download accepted");
        Usb(manager,"0.6.0");Check(UpdateService.PreparationBlocked(Capture(),release)=="已是最新版本","Equal firmware allowed");
        Usb(manager,"0.7.0");Check(UpdateService.PreparationBlocked(Capture(),release)=="当前版本较新，保留现有版本","Downgrade allowed");
        var catalog = new Dictionary<string,ComponentUpdate>{{"esp8266",release}};
        Usb(manager,"0.5.11-R2");
        var reported = Capture();
        Check(reported.Version=="0.5.11-R2" && reported.HasReport && UpdateService.BlockReason(reported,release) is null,
            "Internal ESP identity or higher release lost");
        Check(!ComponentUpdateCatalog.TryNumber(reported.Version,false,out _),"Device suffix accepted in release catalog");
        Check(!UpdateService.SameTarget(reported,reported with { Version="0.5.11-R3" },release),"Changed revision accepted");
        foreach(var (version,reason) in new[]{("0.6.0-R2",UpdateBlock.Current),("0.7.0-R10",UpdateBlock.Newer)}) {
            Usb(manager,version);
            Check(UpdateService.PreparationReason(Capture(),release)==reason &&
                UpdateReminder.Pending([Capture()],catalog,new()).Length==0,"Same or older release suggested");
        }
        foreach(string bad in new[]{"","v0.5.0","01.2.3","1.2.3.4","-1.2.3",new string('9',40),
            "0.5.11-R0", "0.5.11-R01", "0.5.11-R", "0.5.11-r2", "0.5.11-R-1",
            "0.5.11-R2-ui", "0.5.11-R2\n", "0.5.11-R２", "0.5.11-R2+meta", "0.5.11-ui",
            "0.5.11-R2-R3", "0.5.11-R2 ", "0.5.11-R2/extra", "2147483648.0.0-R1", "0.5.11-R1234567890123456789012345"}) {
            Usb(manager,bad);Check(Capture().Version==EspFirmwareVersion.Invalid&&UpdateService.PreparationBlocked(Capture(),release) is not null,"Malformed version treated as legacy");
        }
        Set(manager.Serial,"_portName",null);Set(manager,"<EspEnabled>k__BackingField",true);Set(manager,"_legacyLanAt",Environment.TickCount64);
        manager.Serial.ObserveLanFirmware("0.5.11-R2");Check(Capture().Version=="0.5.11-R2","LAN revision lost");
        manager.Serial.ObserveLanFirmware("0.5.0");Check(Capture().Version=="0.5.0","Wi-Fi version not used by production view");
        manager.Serial.ObserveLanFirmware(null);Check(UpdateService.IsLegacyEsp(Capture()),"Legacy Wi-Fi missing header not handled");
        manager.Serial.SetPairing(null);Check(Capture().Version=="待连接读取","Pairing reset retained firmware");
        Set(manager,"_legacyLanAt",0);Check(!Capture().Online&&UpdateService.PreparationBlocked(Capture(),release) is not null,"Disconnected identity reused");
        VerifyTab5Report();
        Console.WriteLine("ESP_UPDATE_OK production pong/view/selection, legacy manual-only, known/equal/newer/invalid/offline/changed versions, Wi-Fi and identity reset");
    }

    private static void VerifyTab5Report() {
        var directory=Path.Combine(Path.GetTempPath(),"aibot-firmware-report-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try {
            var store=new Tab5PairingStore(Path.Combine(directory,"pair.dat"));
            var pair=store.Pair("001122334455",@"USB\UPDATE_TEST");
            using var tasks=new Tab5CodexTasks((_,_,_)=>Task.FromResult(default(JsonElement)),()=>[]);
            using var service=new Tab5Service(store,tasks);
            var device=DeviceRegistryStore.Create(HardwareKind.Tab5,"Test TAB5",null);
            UpdateDevice Capture()=>UpdateDevice.From(device,service.DeviceView);
            var package=new UpdateAsset("TAB5-upgrade-0.2.328-ui.zip",new Uri("https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.53/TAB5-upgrade-0.2.328-ui.zip"),1);
            var release=new ComponentUpdate("tab5","0.2.328-ui",new Version(0,2,328),"",package,package);
            var catalog=new Dictionary<string,ComponentUpdate>{{"tab5",release}};
            var now=DateTimeOffset.UtcNow;
            service.Publish(new StatusSnapshot(1,"12:00",now.ToUnixTimeSeconds(),0,now,new("idle",0),new("idle",0)));
            var key=Convert.FromBase64String(pair.Key);
            void Report(string? version,bool signed=true) {
                string nonce=Guid.NewGuid().ToString("N");
                Check(service.Respond(pair.DeviceId,nonce,Tab5Protocol.Proof(key,"GET|"+pair.DeviceId+"|"+nonce),firmware:version,
                    firmwareProof:version is null||!signed?null:Tab5Protocol.Proof(key,"FIRMWARE|"+nonce+"|"+version)) is not null,"Fixture Wi-Fi status failed");
            }
            void Count(int expected) {
                var view=Capture();
                Check(UpdateReminder.AvailableDevices([view],catalog).Length==expected&&UpdateReminder.Pending([view],catalog,new()).Length==expected,
                    "TAB5 availability and notification disagree with live report");
            }
            Report("0.2.327-ui");Count(1);
            Set(service,"_wifiRequestAt",0L);Count(0);
            Check(!Capture().Online&&Capture().Version=="0.2.327-ui"&&!Capture().FreshVersion,"Cache was cleared or treated as current");
            Report(null);Count(0);
            Check(Capture().Online&&!Capture().FreshVersion,"Reconnect without version revived cache");
            Report("0.2.327-ui",false);Count(0);
            Report("0.2.329-ui");Count(0);
            Check(UpdateService.BlockReason(Capture(),release)==UpdateBlock.Newer,"Candidate would downgrade");
            Report("0.2.328-ui");Count(0);
            Report("0.2.327-ui");Count(1);
            Check(!UpdateService.SameTarget(Capture(),Capture() with {Online=false},release),"Disconnect during download allowed");
            Console.WriteLine("TAB5_UPDATE_REPORT_OK signed Wi-Fi, offline cache, reconnect unknown, newer/equal/older, reminder");
        } finally {Directory.Delete(directory,true);}
    }

    // Read-only physical acceptance: the normal bridge lease releases USB first.
    // No reset, backup, erase or write command is sent to the ESP8266.
    internal static async Task ReadHardwareAsync(string portName,string output) {
        var device=FlashDeviceDiscovery.Read().Single(d=>d.Port.Equals(portName,StringComparison.OrdinalIgnoreCase));
        if(device.Identity.Contains("VID_303A",StringComparison.OrdinalIgnoreCase))throw new IOException("TAB5 is not an ESP8266 update target");
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var lease=await FlashUsbLease.AcquireAsync(stop.Token);
        try {
            using var port=new SerialPort(portName,460800){NewLine="\n",ReadTimeout=3000,WriteTimeout=2000,DtrEnable=false,RtsEnable=false};
            FlashDeviceSelection.RequireSame(device,FlashDeviceDiscovery.Read());
            port.Open();port.DiscardInBuffer();port.WriteLine("@AIBOT {\"version\":1,\"type\":\"ping\"}");
            string? version=null;bool received=false;
            var until=DateTime.UtcNow.AddSeconds(5);
            while(DateTime.UtcNow<until){if(SerialPublisher.TryParsePong(port.ReadLine().Trim(),out _,out version)){received=true;break;}}
            Check(received,"No real ESP8266 pong");
            using var runtime=new BridgeRuntime(startRefresh:false);
            var (manager,target)=Fixture(runtime);Set(manager.Serial,"_portName",portName);Set(manager.Serial,"_lastStatusWrittenAt",Environment.TickCount64);Set(manager.Serial,"_usbFirmwareVersion",version);
            var row=UpdateDevice.From(target,manager.View(target));
            using var updates=new UpdateService();await updates.CheckAsync(stop.Token);var release=updates.Available["esp8266"];
            string? blocked=UpdateService.PreparationBlocked(row,release);
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output,"hardware-readonly.json"),JsonSerializer.Serialize(new {port=portName,firmware=row.Version,row.Online,available=release.Version,manual=UpdateService.IsLegacyEsp(row),blocked,hardwareWritten=false},new JsonSerializerOptions{WriteIndented=true}));
            Check(blocked is null||blocked=="已是最新版本"||blocked=="当前版本较新，保留现有版本","Physical target update route blocked: "+blocked);
            Console.WriteLine("ESP_HARDWARE_READONLY_OK "+row.Version+"; available="+release.Version+"; write=false");
        }finally{await lease.ReleaseAsync(false);}
    }
}
