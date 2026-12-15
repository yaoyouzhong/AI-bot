using System.Text.Json;

namespace AIBotBridge;
internal sealed partial class Tab5Service
{
    private int _benchmarkRunning; // 1: transport probe; 2: gallery receive/card test
    private int _firmwareProbeRunning;
    private int _bleWriteWindowSupported;
    private volatile string _benchmarkDiagnostic="尚未测速";
    private volatile string _wifiPowerDiagnostic="未采样";
    private bool _bleOtaProbeSupported;
    private bool _bleOtaIsolationSupported;
    private bool _bleFirmwareProbeSupported;
    private bool _gallerySpeedSupported;
    private volatile string _bleRadioDiagnostic="未采样",_wifiIsolationDiagnostic="未采样";
    private volatile string _bleOtaProbeDiagnostic="尚未预检";
    private readonly Tab5BleProbeTrace _bleProbeTrace=new();
    private readonly Tab5BleQueueComparison _bleQueueComparison=new();
    internal string BleQueueComparisonSummary=>_bleQueueComparison.Summary;
    internal string BleOtaProbeDiagnostic=>_bleOtaProbeDiagnostic;
    internal string BenchmarkDiagnostic=>_benchmarkDiagnostic;
    internal static string FormatBenchmarkOverview(string result,bool ui=false) {
        string T(string key,string legacy,params object?[] args)=>ui?UiText.Format("benchmark."+key,args):legacy;
        static string N(double value,string format)=>value.ToString(format,System.Globalization.CultureInfo.InvariantCulture);
        string[] rows=result.Split(';',StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length==0||rows[0]=="尚未测速")return T("prompt","选择测试类型，然后开始测速。");
        string state=rows[0] switch {"running"=>T("running","测速中…"),"complete"=>T("complete","测速完成"),"failed"=>T("failed","测速未全部完成"),"cancelled"=>T("cancelled","测速已停止"),_=>FormatBenchmark(rows[0],ui)};
        var lines=new List<string>{state};
        var samples=new List<(string Link,string Direction,long Bytes,long Ms,int Error)>();
        foreach(string row in rows.Skip(1)) {
            string[] fields=row.Split(',');
            if(fields.Length==9&&fields[0]=="gallery") {
                if(!fields.Skip(2).Take(6).All(x=>uint.TryParse(x,out _))||uint.Parse(fields[2])>8||
                    !int.TryParse(fields[8],System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out int galleryError)){lines.Add(T("invalid_sample","样本数据无效，请查看详细数据。"));continue;}
                uint bytes=uint.Parse(fields[3]),ms=uint.Parse(fields[4]);
                lines.Add(T("gallery",$"图库写卡 · {fields[1]} · {fields[2]}/8 个样本",fields[1],fields[2]));
                if(ms>0)lines.Add(T("rate",$"{bytes*1000.0/ms/1024:F1} KiB/s   {bytes/1048576.0:F2} MiB / {ms/1000.0:F2} 秒",N(bytes*1000.0/ms/1024,"F1"),N(bytes/1048576.0,"F2"),N(ms/1000.0,"F2")));
                if(galleryError==-4)lines.Add(T("gallery_memory","TAB5 可用内存不足，请稍后重试（-4）。"));
                else if(galleryError!=0)lines.Add(T("error",$"错误状态 {fields[8]}，请查看详细数据。",fields[8]));
            } else if(fields.Length>=6&&fields[0] is "USB" or "Wi-Fi" or "BLE"&&fields[1] is "up" or "down"&&
                long.TryParse(fields[3],out long bytes)&&bytes>=0&&long.TryParse(fields[4],out long ms)&&ms>=0&&int.TryParse(fields[5],out int error))
                samples.Add((fields[0],fields[1],bytes,ms,error));
        }
        foreach(var link in samples.GroupBy(x=>x.Link)) {
            var rates=new List<string>();
            foreach(string direction in new[]{"up","down"}) {
                var valid=link.Where(x=>x.Direction==direction&&x.Error==0&&x.Bytes>0&&x.Ms>0).ToArray();
                if(valid.Length>0)rates.Add(T("direction_rate",$"{(direction=="up"?"上传":"下载")} {valid.Sum(x=>(double)x.Bytes)*1000/valid.Sum(x=>(double)x.Ms)/1024:F1} KiB/s",T(direction=="up"?"up":"down",direction=="up"?"上传":"下载"),N(valid.Sum(x=>(double)x.Bytes)*1000/valid.Sum(x=>(double)x.Ms)/1024,"F1")));
            }
            if(rates.Count>0)lines.Add(link.Key+"   "+string.Join("   ",rates));
        }
        int failures=samples.Count(x=>x.Error!=0);if(failures>0)lines.Add(T("failures",$"{failures} 个样本失败，请查看详细数据。",failures));
        return string.Join(Environment.NewLine,lines);
    }
    internal static string FormatBenchmark(string result,bool ui=false) {
        string T(string key,string legacy,params object?[] args)=>ui?UiText.Format("benchmark."+key,args):legacy;
        static string N(double value,string format)=>value.ToString(format,System.Globalization.CultureInfo.InvariantCulture);
        string[] rows=result.Split(';',StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length==0)return T("not_tested","尚未测速");
        var lines=new List<string>{rows[0] switch {"running"=>T("running_detail","测速中（仅统计有效数据）"), "complete"=>T("complete_detail","已完成可用通道测速"), "cancelled"=>T("cancelled_detail","已停止"), "failed"=>T("failed","测速未全部完成"), "unavailable"=>T("unavailable","当前模式没有可测速的连接"),
            "failed:isolation_mode"=>T("isolation_mode","暂停 Wi-Fi 的预检需要仅蓝牙模式，并保留 USB 连接。"),
            "failed:isolation_busy"=>T("isolation_busy","Wi-Fi 正在恢复，请稍后重试。"),
            "failed:isolation_prepare"=>T("isolation_prepare","未确认 Wi-Fi 已暂停，本次未开始传输。"),
            "failed:isolation_restore"=>T("isolation_restore","Wi-Fi 恢复尚未确认，请检查连接与网络。"),
            _=>rows[0]}};
        foreach(string row in rows.Skip(1)) {
            var fields=row.Split(',');
            if(fields.Length==3&&fields[0]=="image") {lines.Add(T("image",$"完整固件 SHA-256：{fields[1]}；{fields[2]} 字节",fields[1],fields[2]));continue;}
            if(fields.Length==9&&fields[0]=="gallery"&&fields.Skip(2).All(x=>long.TryParse(x,out _))) {
                long bytes=long.Parse(fields[3]),elapsed=long.Parse(fields[4]);
                lines.Add(T("gallery_detail",$"图库 → TF 卡 · {fields[1]} · 完成 {fields[2]}/8 个样本",fields[1],fields[2]));
                lines.Add(T("gallery_rate",$"实际接收 {bytes/1048576.0:F2} MiB · 总耗时 {elapsed/1000.0:F2} 秒 · {(elapsed>0?bytes*1000.0/elapsed/1024:0):F1} KiB/s",N(bytes/1048576.0,"F2"),N(elapsed/1000.0,"F2"),N(elapsed>0?bytes*1000.0/elapsed/1024:0,"F1")));
                lines.Add(T("gallery_phases",$"接收阶段 {long.Parse(fields[5])/1000.0:F2} 秒 · 写卡 {long.Parse(fields[6])/1000.0:F2} 秒 · 写卡期间收到数据 {fields[7]} 次",N(long.Parse(fields[5])/1000.0,"F2"),N(long.Parse(fields[6])/1000.0,"F2"),fields[7]));
                lines.Add(T("gallery_overlap","耗时包含实际样本校验与落盘；接收与写卡有重叠，两项时间不能相加。原图库保留。"));
                if(fields[8]=="-4")lines.Add(T("gallery_memory","TAB5 可用内存不足，请稍后重试（-4）。"));
                else if(fields[8]!="0")lines.Add(T("error_code",$"错误状态：{fields[8]}",fields[8]));
                continue;
            }
            if(fields[0] is "gallery_io" or "gallery_rpc" or "gallery_rx" or "usb_rx") {
                int expected=fields[0] switch {"gallery_io"=>9,"gallery_rpc"=>6,"gallery_rx"=>5,_=>12};
                if(fields.Length!=expected||!fields.Skip(1).All(x=>uint.TryParse(x,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out _))){lines.Add(T("invalid_phases","分段耗时数据无效"));continue;}
                if(expected==9) {
                    lines.Add(T("io",$"读卡 {fields[3]} ms / {uint.Parse(fields[1])/1048576.0:F2} MiB · 写卡 {fields[4]} ms / {uint.Parse(fields[2])/1048576.0:F2} MiB · 落盘 {fields[5]} ms（{fields[6]} 次）",fields[3],N(uint.Parse(fields[1])/1048576.0,"F2"),fields[4],N(uint.Parse(fields[2])/1048576.0,"F2"),fields[5],fields[6]));
                    lines.Add(T("aligned",$"对齐批量读写 {uint.Parse(fields[7])/1048576.0:F2} MiB · 边缘读写 {fields[8]} B",N(uint.Parse(fields[7])/1048576.0,"F2"),fields[8]));
                } else if(expected==6) lines.Add(T("rpc",$"请求编码 {fields[1]} ms · 传输及服务等待 {fields[2]} ms · 解密解码 {fields[3]} ms · 等待写卡 {fields[4]} ms（流式传输） · {fields[5]} 次请求",fields[1],fields[2],fields[3],fields[4],fields[5]));
                else if(expected==5) lines.Add(T("rx",$"网络批量读取 {fields[1]} ms · 等待接收数据 {fields[2]} ms · 并行接收 {fields[3]} 次 · 缓冲最高 {uint.Parse(fields[4])/1024.0:F1} KiB",fields[1],fields[2],fields[3],N(uint.Parse(fields[4])/1024.0,"F1")));
                else {
                    string wake=uint.Parse(fields[7])<=180_000_000?fields[7]+" μs":"--";
                    lines.Add(T("usb_rx",$"USB 收包 {uint.Parse(fields[1])/1024.0:F1} KiB · 缓冲读取 {fields[4]} ms · 数据复制 {fields[5]} ms · 接收唤醒最长 {wake}",N(uint.Parse(fields[1])/1024.0,"F1"),fields[4],fields[5],wake));
                }
                continue;
            }
            if(fields.Length>=4) {
                string direction=T(fields[1]=="up"?"up":"down",fields[1]=="up"?"上传":"下载");
                if(fields.Length>=6&&long.TryParse(fields[3],out long bytes)&&long.TryParse(fields[4],out long ms)) {
                    lines.Add(T("sample",$"{fields[0]} {direction} 第 {fields[2]} 次：{bytes/1024.0:F0} KiB，{ms/1000.0:F2} 秒，{(ms>0?bytes*1000.0/ms/1024:0):F1} KiB/s",fields[0],direction,fields[2],N(bytes/1024.0,"F0"),N(ms/1000.0,"F2"),N(ms>0?bytes*1000.0/ms/1024:0,"F1"))+(fields[5]=="0"?"":T("sample_failure",$"，失败代码 {fields[5]}",fields[5])));
                    if(fields.Length==15)lines.Add(T("sample_memory",$"  编码 {fields[7]} ms · 传输等待 {fields[8]} ms · 解码 {fields[9]} ms；内部内存最低 {fields[12]} B，最大连续块最低 {fields[14]} B",fields[7],fields[8],fields[9],fields[12],fields[14]));
                }
                else lines.Add(T("sample_bytes",$"{fields[0]} {direction} 第 {fields[2]} 次：{fields[3]} 字节",fields[0],direction,fields[2],fields[3]));
            } else lines.Add(row switch {"starting"=>T("starting","正在准备…"),"wifi_pause"=>T("wifi_pause","正在临时暂停 Wi-Fi…"),"wifi_restore"=>T("wifi_restore","正在恢复 Wi-Fi…"),_=>row});
        }
        return string.Join(Environment.NewLine,lines);
    }
    internal static string ProbeAction(bool supported,bool isolationSupported,bool isolateWifi) {
        if(!supported)throw new NotSupportedException("此固件尚不支持短时预检，请先通过 USB 或 Wi-Fi 安装 0.2.111-ui 或更新版本。");
        if(isolateWifi&&!isolationSupported)throw new NotSupportedException("暂停 Wi-Fi 的对照预检需要 0.2.113-ui；可取消勾选先测原链路。");
        return isolateWifi?"ble_ota_probe_isolated":"ble_ota_probe";
    }
    internal static string NumericProbeDiagnostic(JsonElement reply,string name,int count) {
        if(!reply.TryGetProperty(name,out var value))return "unsupported";
        if(value.ValueKind!=JsonValueKind.String||value.GetString() is not {} text||text.Length>256)return "invalid";
        string[] parts=text.Split(',');
        return parts.Length==count&&parts[0]=="1"&&parts.All(x=>long.TryParse(x,System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out _))?text:"invalid";
    }
    private async Task<string> BenchmarkCommandAsync(string action,CancellationToken token) {
        await _usbGate.WaitAsync(token);
        try {
            var pair=_store.Current;
            if(pair is null)throw new IOException("TAB5 尚未配对。");
            async Task<System.IO.Ports.SerialPort> OpenPairedPort() {
                var device=UsbDevices().FirstOrDefault(d=>d.Identity.Equals(pair.UsbIdentity,StringComparison.OrdinalIgnoreCase));
                if(device is null)throw new IOException("请连接已升级 TAB5 的 USB，USB 用于读取测速结果。");
                var opened=GetOrOpenUsbPort(device.Port);
                if(await ReadIdentityAsync(opened,token)!=pair.DeviceId)throw new InvalidDataException("测速设备不匹配");
                await ClaimUsbHostAsync(opened,pair,token);
                return opened;
            }
            var port=_usbPort??await OpenPairedPort();
            bool recovered=false;
            async Task Recover(Exception cause) {
                if(_store.Current!=pair)throw new InvalidOperationException("测速期间配对设备已变更。");
                if(cause is Tab5UsbHostRequired) {
                    if(!await TryRecoverUsbHostAsync(cause,pair,token))throw new IOException("测速 USB 主机重新认证失败。",cause);
                } else {
                    // Discard any late reply before asking the same paired device for status.
                    CloseUsbPort();
                    port=await OpenPairedPort();
                }
                recovered=true;
            }
            async Task<string> Exchange(string command) {
                token.ThrowIfCancellationRequested();
                if(_store.Current!=pair)throw new InvalidOperationException("测速期间配对设备已变更。");
                Send(port,new{version=1,type="tab5_benchmark",deviceId=pair.DeviceId,action=command});
                using var reply=await ReadReplyAsync(port,"tab5_benchmark",token);
                if(reply.RootElement.GetProperty("deviceId").GetString()!=pair.DeviceId)throw new InvalidDataException("测速设备不匹配");
                _wifiPowerDiagnostic=reply.RootElement.TryGetProperty("wifiPower",out var power)?power.GetString()??"invalid":"unsupported";
                _bleOtaProbeSupported=reply.RootElement.TryGetProperty("bleOtaProbe",out var probe)&&probe.ValueKind==JsonValueKind.True;
                _bleFirmwareProbeSupported=reply.RootElement.TryGetProperty("bleFirmwareProbe",out var firmware)&&firmware.ValueKind==JsonValueKind.True;
                _gallerySpeedSupported=reply.RootElement.TryGetProperty("gallerySpeed",out var gallery)&&gallery.ValueKind==JsonValueKind.True;
                _bleOtaIsolationSupported=reply.RootElement.TryGetProperty("bleOtaProbeIsolation",out var isolation)&&isolation.ValueKind==JsonValueKind.True;
                _bleRadioDiagnostic=NumericProbeDiagnostic(reply.RootElement,"bleRadio",16);
                _wifiIsolationDiagnostic=NumericProbeDiagnostic(reply.RootElement,"wifiIsolation",7);
                string result=reply.RootElement.GetProperty("result").GetString()??"invalid";
                if(recovered && command is ("status" or "gallery_status"))
                    _usbHostRecovery=$"{DateTimeOffset.Now:HH:mm:ss} 测速 {action} 恢复后读回 {command}：{result.Split(';',2)[0]}";
                return result;
            }
            return await RunBenchmarkUsbCommandAsync(action,Exchange,Recover,token);
        }catch{CloseUsbPort();throw;}
        finally{_usbGate.Release();}
    }
    internal static async Task<string> RunBenchmarkUsbCommandAsync(string action,Func<string,Task<string>> exchange,
        Func<Exception,Task> recover,CancellationToken token) {
        string status=action.StartsWith("gallery_",StringComparison.Ordinal)?"gallery_status":"status";
        bool start=action is "start" or "gallery_start" or "ble_ota_probe" or "ble_ota_probe_isolated"
            or "ble_firmware_probe" or "ble_firmware_probe_isolated";
        for(int attempt=0;;attempt++) {
            token.ThrowIfCancellationRequested();
            try{return await exchange(action);}
            catch(Exception error) when(!token.IsCancellationRequested &&
                ((error is Tab5UsbHostRequired && attempt==0) ||
                 (start && error is not Tab5UsbHostRequired && error is IOException or TimeoutException))) {
                await recover(error);
                token.ThrowIfCancellationRequested();
                string current=await exchange(status);
                if(action==status)return current;
                bool running=current.StartsWith("running;",StringComparison.Ordinal);
                string state=current.Split(';',2)[0];
                bool stopped=state is "idle" or "complete" or "failed" or "cancelled" or "unavailable" || state.StartsWith("failed:",StringComparison.Ordinal);
                if(start) {
                    if(running)return current;
                    // Only host_required proves rejection before firmware dispatch. A retained
                    // terminal result has no run ID and cannot resolve a lost start reply.
                    if(error is not Tab5UsbHostRequired || !stopped)
                        throw new IOException("未能确认本次测速是否启动，已回读设备状态，未重发启动命令。",error);
                } else if(!running) return current;
                // Retry a definitively rejected start once if stopped, or a stop if still running.
            }
        }
    }
    internal static async Task<string> ReadBenchmarkStatusAsync(Func<CancellationToken,Task<string>> read,CancellationToken token) {
        // Only readback is repeatable. Never resend a start command after a lost ACK.
        for(int attempt=0;;attempt++) {
            token.ThrowIfCancellationRequested();
            try{return await read(token);}
            catch(IOException) when(attempt<3&&!token.IsCancellationRequested) {await Task.Delay(250,token);}
            catch(TimeoutException) when(attempt<3&&!token.IsCancellationRequested) {await Task.Delay(250,token);}
        }
    }
    internal async Task<string> GalleryBenchmarkAsync(Action<string> progress,CancellationToken token) {
        if(Busy||Interlocked.CompareExchange(ref _benchmarkRunning,2,0)!=0)throw new InvalidOperationException("请等待当前操作结束后测速。");
        Volatile.Write(ref _galleryHostProfile,new Tab5GalleryHostProfile());
        bool started=false;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(4));
        try {
            await BenchmarkCommandAsync("gallery_status",deadline.Token);
            if(!_gallerySpeedSupported)throw new NotSupportedException("图库同步测速需要先安装 0.2.182-ui 或更新固件。");
            started=true; // A lost start reply must still trigger cancellation, never a second start.
            string result=await BenchmarkCommandAsync("gallery_start",deadline.Token);
            while(true) {
                _benchmarkDiagnostic=result;progress(result);
                if(!result.StartsWith("running;",StringComparison.Ordinal))return result;
                await Task.Delay(1000,deadline.Token);
                result=await ReadBenchmarkStatusAsync(ct=>BenchmarkCommandAsync("gallery_status",ct),deadline.Token);
            }
        }finally {
            if(started) {
                using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try{_benchmarkDiagnostic=await BenchmarkCommandAsync("gallery_cancel",stop.Token);}
                catch(Exception ex) when(ex is IOException or OperationCanceledException or InvalidOperationException or TimeoutException){_benchmarkDiagnostic="停止请求未确认；设备将在本次测速时限内结束。";}
            }
            Interlocked.Exchange(ref _benchmarkRunning,0);
        }
    }
    internal async Task<string> BenchmarkAsync(Action<string> progress,CancellationToken token,bool bleOtaProbe=false,bool isolateWifi=false,bool compareQueue=false,bool firmwareProbe=false) {
        if(firmwareProbe&&(!bleOtaProbe||compareQueue))throw new InvalidOperationException("完整固件预检必须单独运行。");
        if(compareQueue&&(!bleOtaProbe||!isolateWifi))throw new InvalidOperationException("窗口对照需要勾选「预检时暂停 Wi-Fi」。");
        if(Busy||Interlocked.CompareExchange(ref _benchmarkRunning,1,0)!=0)throw new InvalidOperationException("请等待当前操作结束后测速。");
        if(firmwareProbe)Interlocked.Exchange(ref _firmwareProbeRunning,1);
        try {
            if(!compareQueue)return await BenchmarkPassAsync(progress,token,bleOtaProbe,isolateWifi,firmwareProbe);
            int imageBytes=Volatile.Read(ref _ota)?.Image.Length??0;
            return await _bleQueueComparison.RunAsync(async(_,ct)=> {
                if(Volatile.Read(ref _bleWriteWindowSupported)<64)throw new NotSupportedException("窗口对照需要 0.2.114-ui，并等待蓝牙重新认证连接后再开始。");
                string value=await BenchmarkPassAsync(progress,ct,true,true);
                return new Tab5BleQueueProbe(value,_bleRadioDiagnostic,_wifiIsolationDiagnostic,_bleProbeTrace.Json,imageBytes);
            },token,compareWindow:true);
        }finally {Interlocked.Exchange(ref _firmwareProbeRunning,0);Interlocked.Exchange(ref _benchmarkRunning,0);}
    }
    private async Task<string> BenchmarkPassAsync(Action<string> progress,CancellationToken token,bool bleOtaProbe,bool isolateWifi,bool firmwareProbe=false) {
        bool started=false;
        var image=Volatile.Read(ref _ota);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(firmwareProbe?TimeSpan.FromSeconds(160):bleOtaProbe?TimeSpan.FromSeconds(isolateWifi?40:30):TimeSpan.FromMinutes(16));
        try {
            string action="start";
            if(bleOtaProbe) {
                _bleProbeTrace.Begin(Environment.TickCount64,firmwareProbe?160000:35000);
                _bleOtaProbeDiagnostic="预检中（仅蓝牙下载，不写 Flash）";
                await BenchmarkCommandAsync("status",deadline.Token);
                if(firmwareProbe) {
                    if(image is null)throw new InvalidOperationException("请先在固件升级页选择需要预检的固件。");
                    if(!_bleFirmwareProbeSupported)throw new NotSupportedException("完整固件预检需要先通过 USB 或 Wi-Fi 安装 0.2.116-ui。");
                    action=isolateWifi?"ble_firmware_probe_isolated":"ble_firmware_probe";
                } else action=ProbeAction(_bleOtaProbeSupported,_bleOtaIsolationSupported,isolateWifi);
            }
            string result=await BenchmarkCommandAsync(action,deadline.Token);started=true;
            while(true) {
                _benchmarkDiagnostic=result;progress(result);
                if(!result.StartsWith("running;",StringComparison.Ordinal)) {
                    if(bleOtaProbe)_bleOtaProbeDiagnostic=(isolateWifi?"暂停 Wi-Fi 预检。":"常规预检。")+(firmwareProbe?
                        Tab5FirmwareProbe.Format(result,image!.Sha256,image.Image.Length):Tab5BleOtaEstimate.Format(result,image?.Image.Length??0));
                    return result;
                }
                await Task.Delay(500,deadline.Token);result=await ReadBenchmarkStatusAsync(ct=>BenchmarkCommandAsync("status",ct),deadline.Token);
            }
        }finally {
            if(started&&_benchmarkDiagnostic.StartsWith("running;",StringComparison.Ordinal)) {
                using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try{_benchmarkDiagnostic=await BenchmarkCommandAsync("cancel",stop.Token);}catch(Exception ex) when(ex is IOException or OperationCanceledException or InvalidOperationException or TimeoutException){_benchmarkDiagnostic="停止请求未确认；设备分段超时后会结束，请查看设备连接。";}
            }
            if(bleOtaProbe)_bleProbeTrace.End(Environment.TickCount64);
            if(bleOtaProbe&&_bleOtaProbeDiagnostic.StartsWith("预检中",StringComparison.Ordinal))_bleOtaProbeDiagnostic="预检未完成，不安排蓝牙整包升级。请检查所选通道和连接。";
        }
    }
}
