using System.Text.Json;

namespace AIBotBridge;
internal sealed partial class Tab5Service
{
    internal static async Task WirelessBootSelfTestAsync() {
        if(!AppPaths.IsPublicSelfTest)AppPaths.BeginPublicSelfTest();
        int checks=0;
        void Check(bool value,string message){Interlocked.Increment(ref checks);if(!value)throw new Exception(message);}
        Check(!SupportsWirelessBoot("0.2.225-ui")&&SupportsWirelessBoot("0.2.226-ui"),"Wireless capability version boundary");
        string folder=Path.Combine(Path.GetTempPath(),"tab5-wireless-boot-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try {
            string path=Path.Combine(folder,"test.bin");File.WriteAllBytes(path,TestFirmwareImage.Create("0.2.226-ui"));
            // Each simulated transport owns its pairing store, delivery and verification state.
            async Task VerifyTransportAsync(string transport) {
                var image=Tab5OtaPackage.Load(path);
                var store=new Tab5PairingStore(Path.Combine(folder,transport));var pair=store.Pair("001122aabbcc","USB\\FIXTURE");
                using var service=new Tab5Service(store);service.UsbDevices=()=>[];
                service.Publish(new(1,"12:00",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),0,DateTimeOffset.UtcNow,new("idle",null),new("idle",null)));
                service.ObserveFirmware(pair.DeviceId,image.Version);service.OfferOta(image);
                if(transport=="Wi-Fi")service._wifiRequestAt=Environment.TickCount64;else service._bleAckAt=Environment.TickCount64;
                JsonElement Report(string id,long uptime,string hash,int state=2)=>JsonSerializer.SerializeToElement(new {
                    kind="boot-verify",requestId=id,session=service._session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    hello=new{type="tab5_hello",version=1,deviceId=pair.DeviceId,firmware=image.Version,uptimeMs=uptime,uiAgeMs=50,flushCount=20,flushErrors=0},
                    diagnostic=new{type="tab5_ota_diagnostic",firmware=image.Version,elfSha256=hash,partition="ota_1",address=0x700000,state,stateError=0}});
                async Task<(int Status,JsonElement Body)> Rpc(JsonElement root,bool validProof=true) {
                    string nonce=Guid.NewGuid().ToString("N");byte[] key=Convert.FromBase64String(pair.Key),packet=Tab5Protocol.Encrypt(key,nonce,JsonSerializer.SerializeToUtf8Bytes(root));
                    string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(packet)).ToLowerInvariant();
                    var result=await service.RpcAsync(pair.DeviceId,nonce,validProof?Tab5Protocol.Proof(key,$"POST|/tab5/v1/rpc|{pair.DeviceId}|{nonce}|{digest}"):new string('0',64),packet,CancellationToken.None,transport:transport);
                    if(result.Packet is null)return(result.Status,default);
                    using var reply=JsonDocument.Parse(Tab5Protocol.Decrypt(key,nonce,result.Packet));return(reply.RootElement.GetProperty("status").GetInt32(),reply.RootElement.GetProperty("body").Clone());
                }
                Check((await Rpc(Report(new string('a',32),100,image.ElfSha256))).Status==409,"Unsolicited report rejected");
                using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                Task verify=service.VerifyWirelessBootAsync(image,pair.DeviceId,cancel.Token);string previousId="";
                for(int i=0;i<3;i++) {
                    BootProbe? probe;
                    while((probe=service._bootProbe) is null||probe.Id==previousId)await Task.Delay(10,cancel.Token);
                    previousId=probe.Id;
                    Check(service.Busy,"Verification owns lifecycle gate");
                    Check(probe.Transport==transport,"Transport stays fixed");
                    Check(service.ReceiveBootProbe(Report(probe.Id,100+i,image.ElfSha256),"ffeeddccbbaa",transport).Status==409,"Wrong paired device rejected");
                    Check(service.ReceiveBootProbe(Report(probe.Id,100+i,image.ElfSha256),pair.DeviceId,transport=="BLE"?"Wi-Fi":"BLE").Status==409,"Cross-transport report rejected");
                    Check((await Rpc(Report(new string('f',32),100+i,image.ElfSha256))).Status==409,"Wrong challenge rejected");
                    Check((await Rpc(Report(probe.Id,100+i,image.ElfSha256),false)).Status!=200,"Forged authentication rejected");
                    Check((await Rpc(Report(probe.Id,100+i,image.ElfSha256))).Status==200,"Authenticated live sample accepted");
                    Check((await Rpc(Report(probe.Id,100+i,image.ElfSha256))).Status==409,"Consumed request cannot be replayed with fresh envelope");
                }
                await verify;Check(service._verifiedBoot?.ElfSha256==image.ElfSha256,"Three live samples establish exact boot");
                Check(!service.Busy&&service._bootProbe is null,"Gate and command cleared on completion");
                foreach(var invalid in new[]{Report("a",100,new string('0',64)),Report("a",100,image.ElfSha256,1),Report("a",99,image.ElfSha256)}) {
                    bool rejected=false;try{ValidateWirelessBootReport(invalid,image,pair.DeviceId,99);}catch(IOException){rejected=true;}Check(rejected,"Wrong hash, pending state or nonadvancing uptime rejected");
                }
                using var stop=new CancellationTokenSource();var pending=service.VerifyWirelessBootAsync(image,pair.DeviceId,stop.Token);stop.Cancel();
                try{await pending;throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
                Check(service._verifiedBoot is null&&!service.Busy&&service._bootProbe is null,"Cancellation clears verification, gate and request");

                service.RecordVerifiedBoot(Report("",100,image.ElfSha256).GetProperty("diagnostic"),image,pair.DeviceId);
                var range=JsonSerializer.SerializeToElement(new{kind="ota",sha256=image.Sha256,offerId=image.OfferId,offset=image.Image.Length-1,count=1});
                Check(service.RpcOta(range,transport,false,false).Status==200,"Final range was refused");
                Check(service.AutoBootPending&&service.UpgradeStatusText.State=="等待核验"&&!service.CanStartOta&&
                    service._verifiedBoot is null,"Final delivery must clear old proof and arm automatic verification");
                var delivery=service._otaDelivery!;
                long finalAt=delivery.FinalAt;
                Check(service.RpcOta(range,transport,false,false).Status==200&&delivery.FinalAt==finalAt,"Repeated final range restarted verification");
                using var automaticStop=new CancellationTokenSource(TimeSpan.FromSeconds(40));
                async Task<BootProbe> NextAutomaticProbe(string previous) {
                    BootProbe? probe;
                    while((probe=service._bootProbe) is null||probe.Id==previous)await Task.Delay(10,automaticStop.Token);
                    return probe;
                }
                var oldBoot=await NextAutomaticProbe("");
                Check(service.UpgradeStatusText.State=="正在核验"&&Environment.TickCount64<service._rpcOtaUntil,
                    "Wireless verification did not start during the post-transfer lease");
                Check((await Rpc(Report(oldBoot.Id,3_600_000,image.ElfSha256))).Status==200,"Pre-reboot report did not reach verification");
                string lastId=oldBoot.Id;
                for(int i=0;i<4;i++) {
                    var probe=await NextAutomaticProbe(lastId);lastId=probe.Id;
                    if(transport=="Wi-Fi")service._wifiRequestAt=Environment.TickCount64;else service._bleAckAt=Environment.TickCount64;
                    Check((await Rpc(Report(probe.Id,100,image.ElfSha256,state:1))).Status==200,"Pending confirmation did not reach verification");
                    Check(service.AutoBootPending&&service._verifiedBoot is null,"Pending firmware was treated as success or exhausted retries");
                }
                for(int i=0;i<3;i++) {
                    var probe=await NextAutomaticProbe(lastId);lastId=probe.Id;
                    Check(service._verifiedBoot is null,"Pre-transfer boot was accepted automatically");
                    if(transport=="Wi-Fi")service._wifiRequestAt=Environment.TickCount64;else service._bleAckAt=Environment.TickCount64;
                    Check((await Rpc(Report(probe.Id,100+i*1200,image.ElfSha256))).Status==200,"Post-reboot report rejected");
                }
                while(!delivery.VerificationFinished||service.Busy)await Task.Delay(10,automaticStop.Token);
                Check(service.UpgradeBootSummary=="启动核验通过"&&service.UpgradeStatusText.State=="已核验"&&service._bootProbe is null,
                    "Transfer did not automatically produce an exact boot result");
                using var retryStop=new CancellationTokenSource();
                var retry=service.VerifyUpgradeAsync(retryStop.Token);retryStop.Cancel();
                try{await retry;throw new Exception("Manual retry ignored cancellation");}catch(OperationCanceledException){}
                Check(!service.AutoBootPending,"A manual retry reopened completed automatic verification");
            }
            await Task.WhenAll(VerifyTransportAsync("Wi-Fi"),VerifyTransportAsync("BLE"));
            Console.WriteLine($"WIRELESS_BOOT_OK checks={checks}; authenticated Wi-Fi/BLE 3-sample lifecycle, identity/transport/challenge/auth/replay rejection, hash/state/uptime checks, cancellation and automatic post-transfer verification");
        }finally{Directory.Delete(folder,true);}
    }
}
