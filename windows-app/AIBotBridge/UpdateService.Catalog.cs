using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal sealed partial class UpdateService
{
    private const string Api="https://api.github.com/repos/yaoyouzhong/AI-bot";
    private sealed record Snapshot(DateTimeOffset Time, Dictionary<string,ComponentUpdate> Devices,
        Dictionary<string,GalleryUpdate> Art);
    private readonly string? _snapshotFile;
    private Snapshot? _snapshot;
    internal DateTimeOffset? DisplayTime=>CheckedAt??_snapshot?.Time;
    internal IReadOnlyDictionary<string,ComponentUpdate> DisplayDevices=>_snapshot?.Devices??Available;
    internal IReadOnlyDictionary<string,GalleryUpdate> DisplayArt=>_snapshot?.Art??Galleries;
    internal bool Verified=>CheckedAt!=null&&Error==null&&!IsCheckDue(UpdateCheckTrigger.Foreground);
    private DateTimeOffset _retryAfter;
    private Task? _pending;
    private CancellationTokenSource? _request;
    private readonly object _sync=new();
    private int _clients;

    private void LoadDisplay() {
        if(_snapshotFile==null)return;
        try {
            if(new FileInfo(_snapshotFile) is not {Exists:true,Length:>0 and <=2097152})return;
            var data=JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(_snapshotFile));
            if(data==null||data.Devices==null||data.Art==null||data.Time>_clock.GetUtcNow()||
               data.Devices.Any(k=>k.Value?.Component!=k.Key||k.Value.Number==null||k.Value.Notes==null||k.Value.Version==null)||
               data.Art.Any(k=>k.Value?.Category!=k.Key||k.Value.Number==null||k.Value.Version==null))return;
            _snapshot=data;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){}
    }
    private void SaveDisplay(Snapshot data) {
        if(_snapshotFile==null)return;
        string temp=_snapshotFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(_snapshotFile)!);
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(data));
            File.Move(temp,_snapshotFile,true);
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        finally {try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    internal async Task CheckAsync(CancellationToken cancellation,UpdateCheckTrigger trigger=UpdateCheckTrigger.Manual) {
        cancellation.ThrowIfCancellationRequested();
        Task pending;
        lock(_sync) {
            if(_pending is not {IsCompleted:false}||_request!.IsCancellationRequested) {
                if(!IsCheckDue(trigger))return;
                if(_clock.GetUtcNow()<_retryAfter)throw new HttpRequestException(Error);
                _request=new();
                _pending=RefreshAsync(_request.Token);
                _clients=0;
            }
            pending=_pending;
            _clients++;
        }
        try {await pending.WaitAsync(cancellation);}
        finally {
            lock(_sync) {
                if(pending==_pending&&--_clients==0) {
                    if(!pending.IsCompleted)_request!.Cancel();
                    _request!.Dispose();_pending=null;
                }
            }
        }
    }
    private async Task RefreshAsync(CancellationToken token) {
        await Task.Yield();
        try {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            var data=await Task.Run(()=>FetchAsync(deadline.Token),deadline.Token);
            token.ThrowIfCancellationRequested();
            Available=data.Devices;Galleries=data.Art;CheckedAt=data.Time;
            _snapshot=null;_failedAt=null;Error=null;
            SaveDisplay(data);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception ex) {
            token.ThrowIfCancellationRequested();
            _failedAt=_clock.GetUtcNow();
            if(Limited(ex))_retryAfter=_failedAt.Value.AddMinutes(1);
            Error=ex is OperationCanceledException?"检查超时":ex.Message;
            Changed?.Invoke();throw;
        }
        Changed?.Invoke();
    }
    private static bool Limited(Exception ex)=>ex is HttpRequestException {StatusCode:HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests};
    private static void MergePage(JsonElement rows,Snapshot result) {
        foreach(var item in ComponentUpdateCatalog.Read(rows))
            if(!result.Devices.TryGetValue(item.Key,out var old)||ComponentUpdateCatalog.Prefer(item.Value,old))
                result.Devices[item.Key]=item.Value;
        foreach(var item in GalleryUpdateCatalog.Read(rows))
            if(!result.Art.TryGetValue(item.Key,out var old)||item.Value.Number>old.Number)
                result.Art[item.Key]=item.Value;
    }
    private async Task<Snapshot> FetchAsync(CancellationToken token) {
        using(var fast=CancellationTokenSource.CreateLinkedTokenSource(token)) {
            fast.CancelAfter(TimeSpan.FromSeconds(6));
            try {
                using var doc=JsonDocument.Parse(await ReadAsync(new(Api+"/contents/update-index.json?ref=main"),2*1024*1024,fast.Token));
                var root=doc.RootElement;
                var win=root.GetProperty("windows");
                var shared=root.GetProperty("payload").GetString()??"";
                if(!Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shared))).Equals(
                    root.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                long head=root.GetProperty("head").GetInt64();
                var payload=win.GetProperty("payload").GetString()??"";
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
                if(root.GetProperty("schema").GetInt32()!=1||win.GetProperty("schema").GetInt32()!=1||
                   head<=0||win.GetProperty("head").GetInt64()!=head||
                   !hash.Equals(win.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                using var rows=JsonDocument.Parse(payload);
                var result=new Snapshot(_clock.GetUtcNow(),new(),new());
                MergePage(rows.RootElement,result);
                var files=win.GetProperty("files").EnumerateArray().Select(x=>x.GetString()).ToArray();
                string[] selected=[Name(result.Devices["bridge"]),Name(result.Devices["esp8266"]),Name(result.Devices["tab5"]),
                    Gallery(result.Art["painting"]),Gallery(result.Art["calligraphy"])];
                if(root.GetProperty("files").GetArrayLength()!=5||!files.SequenceEqual(selected)||!root.GetProperty("files").EnumerateArray().Select(x=>x.GetString()).Skip(1).SequenceEqual(selected.Skip(1)))
                    throw new InvalidDataException();
                using var latest=JsonDocument.Parse(await ReadAsync(new(Api+"/releases?per_page=1"),512*1024,fast.Token));
                var top=latest.RootElement[0];
                if(top.GetProperty("id").GetInt64()==head&&!top.GetProperty("draft").GetBoolean()&&!top.GetProperty("prerelease").GetBoolean())
                {
                    // Only the Releases API can attest a digest. Always obtain the
                    // actual release checksum for a package selected by the index.
                    var bridge=result.Devices["bridge"];
                    result.Devices["bridge"]=bridge with {Package=bridge.Package! with {Sha256=null}};
                    return result with {Time=_clock.GetUtcNow()};
                }
            }
            catch(Exception ex) when(!token.IsCancellationRequested&&!Limited(ex)&&
                ex is JsonException or KeyNotFoundException or InvalidDataException or InvalidOperationException or
                FormatException or IndexOutOfRangeException or HttpRequestException or OperationCanceledException or IOException or ArgumentException) {
                // The index is optional until the first closeout publishes it.
            }
        }
        var history=new Snapshot(_clock.GetUtcNow(),new(),new());
        for(int page=1;page<=10;page++) {
            using var doc=JsonDocument.Parse(await ReadAsync(new($"{Api}/releases?per_page=100&page={page}"),2*1024*1024,token));
            MergePage(doc.RootElement,history);
            if(doc.RootElement.GetArrayLength()<100)return history with {Time=_clock.GetUtcNow()};
        }
        throw new InvalidDataException("发布记录超过查询范围，请稍后重试。");

        static string Name(ComponentUpdate item)=>Checked(item.Package,item.Checksums);
        static string Gallery(GalleryUpdate item)=>Checked(item.Package,item.Checksums);
        static string Checked(UpdateAsset? pack,UpdateAsset? sums)=>
            pack is {Size:>0}&&sums is {Size:>0}?pack.Name:throw new InvalidDataException();
    }
}
