using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;
internal static class UpdateSelfTest
{
    internal sealed class Handler : HttpMessageHandler
    {
        internal Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> Reply=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("[]")});
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>
            request.RequestUri!.AbsolutePath.EndsWith("/contents/update-index.json")&&!HasIndex
                ?Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)):Reply(request,token);
        internal bool HasIndex {get;init;}
    }
    internal sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now=new(2026,11,21,0,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>_now;
        internal void Advance(TimeSpan elapsed)=>_now+=elapsed;
    }
    private static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    private static async Task Reject(Func<Task> action) {
        try{await action();}catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or OperationCanceledException or HttpRequestException){return;}
        throw new InvalidOperationException("Invalid update was accepted");
    }
    internal static byte[] Zip(Dictionary<string,byte[]> entries) {
        using var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))
            foreach(var pair in entries){using var stream=zip.CreateEntry(pair.Key).Open();stream.Write(pair.Value);}
        return memory.ToArray();
    }
    internal static object Release(string component,string version,string name,byte[] package,string? url=null,string checksumName="SHA256SUMS.txt",string? productTag=null,string? digest=null) {
        string tag=productTag??component+"-v"+version;
        string download=$"https://github.com/yaoyouzhong/AI-bot/releases/download/{tag}/";
        return new {tag_name=tag,draft=false,prerelease=false,body="## 更新\n- 示例更新说明",
            assets=new[]{new{name,browser_download_url=url??download+name,size=package.Length,digest},
                new{name=checksumName,browser_download_url=download+checksumName,size=100,digest=(string?)null}}};
    }
    private static async Task CheckDesktopDownloadAsync()
    {
        const string version = "0.6.35";
        const string internalVersion = "0.6.32-weather.20261126";
        const string name = "AI-bot-bridge-v" + version + "-windows-x64-setup.exe";
        byte[] bytes = new byte[32045638];
        bytes[0] = (byte)'M'; bytes[1] = (byte)'Z';
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        string catalog = JsonSerializer.Serialize(new[] { Release("bridge",version,name,bytes,productTag:"v1.0.44",digest:"sha256:"+hash.ToLowerInvariant()) });
        int ranges = 0, checksumRequests = 0;
        var handler = new Handler();
        handler.Reply = (request, _) => {
            if (request.RequestUri!.Host == "api.github.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(catalog) });
            if (!request.RequestUri.AbsolutePath.EndsWith(name)) {
                checksumRequests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(hash + "  " + name) });
            }
            var range = request.Headers.Range!.Ranges.Single();
            int start = checked((int)range.From!.Value), end = checked((int)range.To!.Value);
            var result = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes, start, end-start+1) };
            result.Content.Headers.ContentRange = new(start, end, bytes.Length);
            ranges++;
            return Task.FromResult(result);
        };
        using var service = new UpdateService(handler);
        await service.CheckAsync(default);
        var release = service.Available["bridge"];
        var installed = new UpdateDevice("bridge","AI-bot",internalVersion,"运行中",true,"bridge","打开安装程序");
        Check(UpdateService.PreparationBlocked(installed,release) is null &&
            UpdateService.SameTarget(installed,installed,release),
            "Internal Windows bridge version did not qualify for the newer official installer");
        Check(UpdateService.PreparationBlocked(installed with {Version="0.6.35-weather.20261126"},release) == "已是最新版本",
            "A same-base release must remain blocked");
        Check(UpdateService.PreparationBlocked(installed with {Version="0.6.36-preview"},release) == "当前版本较新，保留现有版本",
            "A newer internal bridge must not be downgraded");
        Check(UpdateService.PreparationBlocked(installed with {Version="0.6.32-weather..20261126"},release) is not null,
            "Malformed internal bridge version was accepted");
        Check(UpdateService.PreparationBlocked(installed,release with {Checksums=null}) is not null,
            "Internal bridge bypassed the installer checksum requirement");
        var downloaded = await service.DownloadAsync(release, internalVersion, null, default);
        downloaded.VerifyUnchanged();
#if AIBOT_USER_TRAY_TRIAL
        int opens=0;
        Check(DesktopUpdate.OpenInteractive(downloaded,start=>{
            opens++;
            Check(start.FileName==downloaded.File&&start.UseShellExecute&&string.IsNullOrEmpty(start.Verb)&&
                string.IsNullOrEmpty(start.Arguments)&&start.ArgumentList.Count==0,"Unexpected silent or privileged relay");
            try {using var changed=File.OpenWrite(downloaded.File);return false;}
            catch(IOException){return true;}
        }),"Installer handoff must lock the verified bytes");
        Check(!DesktopUpdate.OpenInteractive(downloaded,_=>{opens++;throw new System.ComponentModel.Win32Exception(1223);}),
            "Cancellation must leave the current tray running");
        foreach(var invalid in new[]{downloaded with{Release=release with{Component="esp8266"}},
            downloaded with{Sha256=new string('a',64)},downloaded with{File=downloaded.File+".old"},
            downloaded with{Release=release with{Checksums=null}}})
        {
            try {DesktopUpdate.OpenInteractive(invalid,_=>{opens++;return true;});throw new Exception("Bad update accepted");}
            catch(InvalidDataException){}
        }
        Check(opens==2,"Invalid package launched a process");
#endif
        Check(ranges == 4 && checksumRequests==1, "Initial installer transfer or checksum verification failed");
        using var reopened = new UpdateService(new Handler { Reply=handler.Reply });
        await reopened.CheckAsync(default);
        var cached=await reopened.DownloadAsync(reopened.Available["bridge"],internalVersion,null,default);
        Check(cached.File==downloaded.File && ranges==4 && checksumRequests==1, "Restart did not prefer the verified cached installer");
        using(var changed=File.OpenWrite(cached.File)){changed.WriteByte(0);}
#if AIBOT_USER_TRAY_TRIAL
        try {DesktopUpdate.OpenInteractive(cached,_=>{opens++;return true;});throw new Exception("Changed package accepted");}
        catch(InvalidDataException){}
        Check(opens==2,"Corrupt installer opened");
        Console.WriteLine("USER_TRAY_UPDATE_HANDOFF_OK synthetic launch, lock, cancellation and 5 rejected packages");
#endif
        var repaired=await reopened.DownloadAsync(reopened.Available["bridge"],internalVersion,null,default);
        repaired.VerifyUnchanged();
        Check(ranges==8 && checksumRequests==2, "Damaged installer was not downloaded and verified again");
    }

    private static async Task CheckCompactAsync() {
        string[] names=["AI-bot-bridge-v0.6.55-windows-x64-setup.exe","AI-bot-esp8266-0.5.12-flash.zip",
            "AI-bot-tab5-0.2.335-ui-upgrade.zip","AI-bot-gallery-painting-standard-2026.12.23.16.zip",
            "AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip"];
        var rows=names.Select((name,i)=>Release("unused","",name,[1],checksumName:name+".sha256",digest:"sha256:"+new string('a',64),productTag:"v1.0."+(64-i))).ToArray();
        string payload=JsonSerializer.Serialize(rows);
        string[] mac=["AI-bot-bridge-v0.6.55-macos-arm64.zip",..names.Skip(1)];
        string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        string Index(string data)=>JsonSerializer.Serialize(new {schema=1,head=123,files=mac,payload="[]",sha256=Hash("[]"),
            windows=new {schema=1,head=123,files=names,payload=data,sha256=Hash(data)}});
        string path=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"test-index.json");
        int history=0,heads=0,requests=0;
        string mode="ok";
        var wait=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler=new Handler{HasIndex=true,Reply=async(req,token)=>{
            if(mode=="offline")throw new HttpRequestException("offline");
            if(req.RequestUri!.AbsolutePath.EndsWith("/contents/update-index.json")){
                Interlocked.Increment(ref requests);
                Check(req.Headers.Accept.ToString()=="application/vnd.github.raw+json","Missing raw content type");
                if(mode=="limit")return new(HttpStatusCode.TooManyRequests);
                if(mode=="missing")return new(HttpStatusCode.NotFound);
                if(mode=="slow")await wait.Task.WaitAsync(token);
                return new(HttpStatusCode.OK){Content=new StringContent(mode switch {
                    "corrupt"=>Index(payload).Replace(Hash(payload),new string('0',64)),
                    "partial"=>Index(JsonSerializer.Serialize(rows.Take(4))),
                    "old"=>"""{"schema":1}""",_=>Index(payload)})};
            }
            if(req.RequestUri.Query=="?per_page=1"){
                heads++;
                return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new[]{new{id=mode=="stale"?124:123,draft=false,prerelease=false}}))};
            }
            history++;
            return new(HttpStatusCode.OK){Content=new StringContent(payload)};
        }};
        using var service=new UpdateService(handler,snapshotFile:path);
        await service.CheckAsync(default);
        Check(requests==1&&heads==1&&history==0&&service.Verified&&service.Available.Count==3&&service.Galleries.Count==2,"Fast catalog");
        Check(service.Available["bridge"].Package!.Sha256==null,"Index cannot attest a release digest");
        Check(service.Galleries["calligraphy"].Package!.Url.AbsolutePath.Contains("v1.0.60/")&&
              service.Available["bridge"].Package!.Url.AbsolutePath.Contains("v1.0.64/"),"Independent tags");
        foreach(var failure in new[]{"missing","corrupt","partial","old","stale"}){
            mode=failure;int previous=history;
            await service.CheckAsync(default);
            Check(history==previous+1&&service.Verified,"No history fallback "+failure);
        }
        using var reopened=new UpdateService(handler,snapshotFile:path);
        Check(reopened.DisplayDevices.Count==3&&reopened.DisplayArt.Count==2&&reopened.DisplayTime!=null&&
            reopened.Available.Count==0&&reopened.Galleries.Count==0&&!reopened.Verified,"Disk snapshot is display only");
        mode="offline";await Reject(()=>reopened.CheckAsync(default));
        Check(reopened.DisplayDevices.Count==3&&!reopened.Verified,"Offline snapshots");
        mode="slow";int before=requests;
        using var stop=new CancellationTokenSource();
        var one=reopened.CheckAsync(stop.Token);var two=reopened.CheckAsync(default);
        stop.Cancel();await Reject(()=>one);wait.SetResult();await two;
        Check(requests==before+1&&reopened.Verified,"Shared query cancellation");
        mode="limit";before=requests;
        await Reject(()=>reopened.CheckAsync(default));await Reject(()=>reopened.CheckAsync(default));
        Check(requests==before+1&&history==5&&!reopened.Verified,"Rate limit must not page or immediately retry");
        Console.WriteLine("WIN_INDEX_OK independent releases, snapshot, offline, cancellation, dedup, five fallbacks, throttle");
    }
    internal static async Task RunAsync() {
        await CheckCompactAsync();
        ComponentUpdateSelfTest.Run();
        await CheckCadenceAsync();
        await CheckDesktopDownloadAsync();
        byte[] image=new byte[2048];image[0]=0xe9;
        byte[] zip=Zip(new(){["VERSION"]="0.6.0\n"u8.ToArray(),["firmware.bin"]=image,["COMPONENT.json"]="{\"component\":\"esp8266\",\"version\":\"0.6.0\",\"protocolVersion\":1}"u8.ToArray()});
        string name="AI-bot-esp8266-0.6.0-flash.zip",hash=Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        string json=JsonSerializer.Serialize(new[]{Release("esp8266","0.6.0",name,zip,checksumName:name+".sha256",productTag:"v0.6.26")});
        var handler=new Handler();bool corrupt=false,fail=false;int requests=0;
        handler.Reply=(request,token)=>{requests++;string path=request.RequestUri!.AbsolutePath;
            if(fail)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            byte[] bytes=path.EndsWith(name+".sha256")?Encoding.UTF8.GetBytes(hash+"  "+name+"\n"):path.EndsWith(".zip")?(corrupt?zip.Select((b,i)=>i==0?(byte)(b^1):b).ToArray():zip):Encoding.UTF8.GetBytes(json);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});};
        using var service=new UpdateService(handler);await service.CheckAsync(default);
        var release=service.Available["esp8266"];
        Check(release.Package?.Name==name&&release.Checksums?.Name==name+".sha256","Compact ESP package did not bind to its checksum");
        var device=new UpdateDevice("esp","小屏","0.5.0","在线",true,"flash","USB",true);
        Check(UpdateService.Blocked(device,release) is null,"New ESP update unavailable");
        Check(UpdateService.Blocked(device with{Version="0.6.0"},release) is not null,"Equal version allowed");
        Check(UpdateService.Blocked(device with{Version="0.7.0"},release) is not null,"Downgrade allowed");
        Check(UpdateService.Blocked(device with{Version="待连接读取"},release) is not null,"Unknown version allowed");
        Check(UpdateService.Blocked(device with{Enabled=false},release) is not null,"Disabled target allowed");
        var ready=await service.DownloadAsync(release,"0.5.1",null,default);ready.VerifyUnchanged();
        Check(ready.Tab5 is null&&File.ReadAllBytes(ready.File).SequenceEqual(zip),"Download changed package");
        string root=Path.GetDirectoryName(Path.GetDirectoryName(ready.File))!;
        int before=Directory.GetDirectories(root).Length;File.Delete(ready.File);corrupt=true;
        await Reject(async()=>await service.DownloadAsync(release,"0.5.1",null,default));
        Check(Directory.GetDirectories(root).Length==before,"Corrupt download changed cache directory count");corrupt=false;
        using(var stop=new CancellationTokenSource()){stop.Cancel();await Reject(async()=>await service.DownloadAsync(release,"0.5.1",null,stop.Token));}
        fail=true;await Reject(()=>service.CheckAsync(default));Check(service.Available["esp8266"]==release&&service.Error is not null,"Failure replaced last good catalog");fail=false;
        ready=await service.DownloadAsync(release,"0.5.1",null,default);
        File.AppendAllText(ready.File,"changed");await Reject(()=>{ready.VerifyUnchanged();return Task.CompletedTask;});
        await Reject(()=>{UpdateService.ReadChecksum(hash+"  "+name+"\n"+hash+"  "+name,name);return Task.CompletedTask;});
        using(var unsafeDoc=JsonDocument.Parse(JsonSerializer.Serialize(new[]{Release("esp8266","0.6.0",name,zip,"https://example.org/firmware.zip",name+".sha256")})))
            Check(!ComponentUpdateCatalog.Read(unsafeDoc.RootElement).ContainsKey("esp8266"),"Untrusted compact package URL accepted");
        string path=Path.Combine(Path.GetDirectoryName(ready.File)!,"wrong.zip");
        var incompatible=Zip(new(){["VERSION"]="0.6.0"u8.ToArray(),["firmware.bin"]=image,["COMPONENT.json"]="{\"component\":\"esp8266\",\"version\":\"0.6.0\",\"protocolVersion\":1,\"minimumBridgeVersion\":\"9.0.0\"}"u8.ToArray()});
        File.WriteAllBytes(path,incompatible);await Reject(()=>{UpdateService.ValidatePackage(release,path,Convert.ToHexString(SHA256.HashData(incompatible)),"0.5.1");return Task.CompletedTask;});
        var preferences=new UpdatePreferences();var pending=UpdateReminder.Pending([device],service.Available,preferences);Check(pending.Length==1,"Missing reminder");
        UpdateReminder.Remember(preferences,pending);Check(UpdateReminder.Pending([device],service.Available,UpdateReminder.Read()).Length==0,"Reminder repeated after reload");
        handler.Reply=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect){Headers={Location=new Uri("https://example.org/redirect")}});
        await Reject(async()=>await service.DownloadAsync(release,"0.5.1",null,default));
        Console.WriteLine("UNIFIED_UPDATE_OK metadata, trusted URLs, exact hash/download, cancellation, corruption cleanup, stale catalog, device/version gates, minimum bridge, reminder persistence; no device write");
    }

    private static async Task CheckCadenceAsync()
    {
        var clock=new Clock();
        var handler=new Handler();
        var release=new byte[]{1};
        const string name="AI-bot-bridge-v0.6.27-windows-x64-setup.exe";
        var published=JsonSerializer.Serialize(new[]{Release("bridge","0.6.27",name,release,productTag:"v0.6.27")});
        bool offline=false,newVersion=false;
        int requests=0;
        var firstResponse=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Reply=async(_,token)=>{
            requests++;
            await firstResponse.Task.WaitAsync(token);
            return new HttpResponseMessage(offline?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
                {Content=new StringContent(newVersion?published:"[]")};
        };
        using var service=new UpdateService(handler,clock);
        var background=service.CheckAsync(default,UpdateCheckTrigger.Background);
        var foreground=service.CheckAsync(default,UpdateCheckTrigger.Foreground);
        firstResponse.SetResult();
        await Task.WhenAll(background,foreground);
        Check(requests==1,"Opening the page during a background check should share the resulting catalog");
        clock.Advance(TimeSpan.FromMinutes(5)-TimeSpan.FromSeconds(1));
        await service.CheckAsync(default,UpdateCheckTrigger.Foreground);
        Check(requests==1,"Opening the page should reuse a fresh catalog");
        clock.Advance(TimeSpan.FromSeconds(1));
        Check(service.IsCheckDue(UpdateCheckTrigger.Foreground)&&!service.IsCheckDue(UpdateCheckTrigger.Background),
            "Opening the page must refresh before the next background check");
        await service.CheckAsync(default,UpdateCheckTrigger.Foreground);
        Check(requests==2,"Opening the page with an old catalog must query GitHub");
        clock.Advance(TimeSpan.FromMinutes(59));
        await service.CheckAsync(default,UpdateCheckTrigger.Background);
        Check(requests==2,"Background should wait one hour from the latest successful check");
        clock.Advance(TimeSpan.FromMinutes(1));
        offline=true;
        await Reject(()=>service.CheckAsync(default,UpdateCheckTrigger.Background));
        Check(requests==3&&service.Error is not null&&!service.IsCheckDue(UpdateCheckTrigger.Foreground),
            "An offline attempt must back off without discarding the last successful result");
        clock.Advance(TimeSpan.FromMinutes(1));
        Check(service.IsCheckDue(UpdateCheckTrigger.Foreground)&&!service.IsCheckDue(UpdateCheckTrigger.Background),
            "Reopening the page must allow earlier recovery from a failed background check");
        clock.Advance(TimeSpan.FromMinutes(14));
        offline=false;
        newVersion=true;
        await service.CheckAsync(default,UpdateCheckTrigger.Background);
        var installed=new UpdateDevice("bridge","AI-bot","0.6.26","运行中",true,"bridge","打开安装程序");
        Check(requests==4&&service.Error is null&&UpdateReminder.Pending([installed],service.Available,new()).SequenceEqual(["bridge:0.6.27"]),
            "Background must recover after fifteen minutes and report the new release");
        await service.CheckAsync(default);
        Check(requests==5,"Manual check must bypass the cache");
        Console.WriteLine("UPDATE_CHECK_CADENCE_OK cache, hourly background, offline retry, manual refresh");
    }
}
