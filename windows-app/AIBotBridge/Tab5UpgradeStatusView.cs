using System.Globalization;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed record Tab5UpgradeStatusText(string Title,string State,string Hint,string Transfer,string Progress)
{
    internal UiText.Value? TitleUi {get;init;}
    internal UiText.Value? StateUi {get;init;}
    internal UiText.Value? HintUi {get;init;}
    internal UiText.Value? TransferUi {get;init;}
    internal UiText.Value? ProgressUi {get;init;}
    internal static Tab5UpgradeStatusText Create(string? version,bool online,bool running,bool verified,bool transferring,
        string summary,string remote,string hint,string diagnostic) {
        if(version is null)return new("未选择固件","","选择固件后可查看版本和更新内容。","",""){TitleUi=UiText.Message("upgrade.none"),HintUi=UiText.Message("upgrade.choose_hint")};
        string state=verified&&online?"已核验":running?"设备已运行":transferring?"正在传输":online?"待升级":"等待连接";
        string message=verified&&online?"":running?"设备已回报新版本，请核验启动。":
            transferring?"正在传输，请保持连接和供电。":hint.Length>0?hint:remote.Length>0?remote:summary.Contains("等待设备确认版本")?"已提供固件，等待设备确认版本。":"";
        var stateUi=UiText.Message(verified&&online?"upgrade.state.verified":running?"upgrade.state.running":transferring?"upgrade.state.transferring":online?"upgrade.state.ready":"upgrade.state.offline");
        UiText.Value? hintUi=verified&&online?null:running?UiText.Message("upgrade.hint.running"):transferring?UiText.Message("upgrade.hint.transferring"):hint.Length>0||remote.Length>0?null:summary.Contains("等待设备确认版本")?UiText.Message("upgrade.hint.offered"):null;
        UiText.Value? transferUi=null,progressUi=null;
        string transfer="",progress="";
        var count=Regex.Match(diagnostic,@"(?:实际传输|已提供)：(\d+)/(\d+)");
        if(count.Success&&long.TryParse(count.Groups[1].Value,out long sent)&&long.TryParse(count.Groups[2].Value,out long total)&&total>0) {
            string channel=diagnostic.Split('；')[0];
            bool compressed=channel.EndsWith(" 分块压缩",StringComparison.Ordinal);
            if(compressed)channel=channel[..^5];
            var image=Regex.Match(diagnostic,@"镜像：(\d+)");
            if(image.Success&&long.TryParse(image.Groups[1].Value,out long imageSize)&&imageSize!=total){transfer="固件 "+Size(imageSize);transferUi=UiText.Message("upgrade.firmware_size",Size(imageSize));}
            if(compressed&&transfer.Length>0){transfer+="（分块压缩）";transferUi=UiText.Message("upgrade.compressed",transferUi);}
            progress=sent>=total?$"已通过 {channel} 传输 · {Size(total)}":$"通过 {channel} 传输 · {Size(sent)} / {Size(total)}（{Math.Clamp(sent*100/total,0,100)}%）";
            progressUi=sent>=total?UiText.Message("upgrade.transfer_done",channel,Size(total)):UiText.Message("upgrade.transfer_progress",channel,Size(sent),Size(total),Math.Clamp(sent*100/total,0,100));
            var elapsed=Regex.Match(diagnostic,@"耗时毫秒：(\d+)");
            if(elapsed.Success&&long.TryParse(elapsed.Groups[1].Value,out long milliseconds))
                {progress+="　耗时 "+(milliseconds/1000d).ToString("0.0",CultureInfo.InvariantCulture)+" 秒";progressUi=UiText.Message("upgrade.elapsed",progressUi,(milliseconds/1000d).ToString("0.0",CultureInfo.InvariantCulture));}
        }else if(diagnostic.StartsWith("传输中断",StringComparison.Ordinal)&&!running) {
            state="传输中断";message="请检查连接后重新开始升级。";stateUi=UiText.Message("upgrade.state.interrupted");hintUi=UiText.Message("upgrade.hint.retry");
        }
        return new(version,state,message,transfer,progress){StateUi=stateUi,HintUi=hintUi,TransferUi=transferUi,ProgressUi=progressUi};
    }
    private static string Size(long bytes)=>bytes>=1048576?(bytes/1048576d).ToString("0.00",CultureInfo.InvariantCulture)+" MiB":
        bytes>=1024?(bytes/1024d).ToString("0.0",CultureInfo.InvariantCulture)+" KiB":bytes+" B";
}

internal sealed partial class Tab5Service
{
    internal Tab5UpgradeStatusText UpgradeStatusText {
        get {
            lock(_lifecycle) {
            if(_otaDelivery is {StopRequested:true} stopped)return new(stopped.Image.Version,stopped.Confirmed?"已停止":"正在停止",OtaStopHint,"",""){StateUi=UiText.Message(stopped.Confirmed?"upgrade.state.stopped":"upgrade.state.stopping")};
            // An old image with the same public version does not acknowledge
            // this attempt. Retain its refusal until a new offer or real data.
            if(HasOta&&_otaDelivery is {DataStarted:false,StartFailure.Length:>0} rejected)
                return new(rejected.Image.Version,"升级未开始",rejected.StartFailure,"",""){StateUi=UiText.Message("upgrade.state.not_started")};
            var image=Volatile.Read(ref _ota);var view=DeviceView;
            bool reinstalling=_otaDelivery is {Started:true} d&&d.OriginalVersion==d.Image.Version&&UpgradeBootSummary!="启动核验通过";
            var value=Tab5UpgradeStatusText.Create(image?.Version,view.Online,!reinstalling&&view.Online&&view.Firmware==image?.Version,
                UpgradeBootSummary=="启动核验通过",Volatile.Read(ref _otaTransfers)>0,OtaSummary,RemoteOtaStatus,OtaStartHint,OtaTransferSummary);
            if(_otaDelivery is {Started:true,FinalReleased:true}&&(reinstalling||view.Firmware!=image?.Version))
                value=value with {State="等待校验",Hint="固件已传完，正在等待设备校验和重启，不能停止；请保持供电。",StateUi=UiText.Message("upgrade.state.wait_verify"),HintUi=UiText.Message("upgrade.hint.final")};
            else if(CanStopOta)value=value with {State=RemoteOtaPending?"准备升级":"正在传输",Hint="可点“停止升级”取消本次传输。",StateUi=UiText.Message(RemoteOtaPending?"upgrade.state.preparing":"upgrade.state.transferring"),HintUi=UiText.Message("upgrade.hint.stop")};
            if(_otaDelivery is {} delivery&&AutoBootCurrent(delivery)&&_otaTransfers==0&&!BootMatches(delivery.Image,delivery.Device)) {
                if(delivery.Verifying)value=value with {State="正在核验",Hint="正在读取设备运行镜像和启动状态。",StateUi=UiText.Message("upgrade.state.checking"),HintUi=UiText.Message("upgrade.hint.check")};
                else if(delivery.VerificationFailure.Length>0)value=value with {State="核验未通过",Hint=delivery.VerificationFailure,StateUi=UiText.Message("upgrade.state.failed"),HintUi=null};
                else if(delivery.BootConfirmationPending)value=value with {State="等待核验",Hint="设备正在完成启动自检，请保持供电。",StateUi=UiText.Message("upgrade.state.wait_boot"),HintUi=UiText.Message("upgrade.hint.self_test")};
                else if(!delivery.VerificationFinished)value=value with {State=view.Firmware==delivery.Image.Version?"等待核验":"等待校验",
                    Hint="设备重连后自动核验，请保持供电。",StateUi=UiText.Message(view.Firmware==delivery.Image.Version?"upgrade.state.wait_boot":"upgrade.state.wait_verify"),HintUi=UiText.Message("upgrade.hint.reconnect")};
            }
            return value;
            }
        }
    }
}

// Version/result, guidance, then human-readable transfer details. Raw timings
// remain available through the window's existing diagnostic details link.
internal sealed class Tab5UpgradeStatusView : Panel
{
    private readonly Label _version=new(){Margin=Padding.Empty};
    private readonly Label _state=new(){Margin=Padding.Empty,TextAlign=ContentAlignment.MiddleRight};
    private readonly Label _hint=Line(),_transfer=Line(),_progress=Line();
    private readonly Font _titleFont=SettingsWindow.SectionFont();
    private Tab5UpgradeStatusText? _last;
    private bool _arranging;
    internal Tab5UpgradeStatusView() {
        Name="upgrade-status";AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
        Margin=new Padding(0,0,0,10);
        _version.Font=_titleFont;_version.Name="upgrade-version";_state.Name="upgrade-result";
        _hint.Name="upgrade-hint";_transfer.Name="upgrade-transfer";_progress.Name="upgrade-progress";
        Controls.AddRange([_version,_state,_hint,_transfer,_progress]);
    }
    internal void SetStatus(Tab5UpgradeStatusText value) {
        if(_last==value)return;_last=value;SuspendLayout();
        Present(_version,value.Title,value.TitleUi);Present(_state,value.State,value.StateUi);
        _state.ForeColor=value.State=="已核验"?Color.FromArgb(24,121,78):SettingsWindow.Muted;
        Present(_hint,value.Hint,value.HintUi??(value.Hint.Length>0?UiText.Message("upgrade.raw_diagnostic",value.Hint):null));Present(_transfer,value.Transfer,value.TransferUi);Present(_progress,value.Progress,value.ProgressUi);ResumeLayout(true);
        static void Present(Label label,string raw,UiText.Value? value){if(value is null)UiText.SetRawText(label,raw);else UiText.SetText(label,value);label.Visible=raw.Length>0||value is not null;}
    }
    protected override void OnLayout(LayoutEventArgs e) {
        if(_arranging)return;_arranging=true;
        try {int height=Arrange(Math.Max(1,ClientSize.Width),true);if(Height!=height)Height=height;base.OnLayout(e);}
        finally{_arranging=false;}
    }
    public override Size GetPreferredSize(Size proposedSize) {
        int width=proposedSize.Width>0&&proposedSize.Width<int.MaxValue?proposedSize.Width:Math.Max(1,Width);
        return new(width,Arrange(width,false));
    }
    private int Arrange(int width,bool apply) {
        int gap=LogicalToDeviceUnits(6),stateWidth=Math.Min(width/2,TextRenderer.MeasureText(_state.Text,_state.Font).Width);
        int titleWidth=Math.Max(1,width-stateWidth-(stateWidth>0?gap*2:0));
        int height=Math.Max(Measure(_version,titleWidth),Measure(_state,Math.Max(1,stateWidth)));
        if(apply){_version.SetBounds(0,0,titleWidth,height);_state.SetBounds(width-stateWidth,0,stateWidth,height);}
        foreach(var label in new[]{_hint,_transfer,_progress}) {
            if(label.Text.Length==0)continue;
            int row=Measure(label,width);height+=gap;if(apply)label.SetBounds(0,height,width,row);height+=row;
        }
        return height;
    }
    private static int Measure(Label label,int width)=>TextRenderer.MeasureText(label.Text.Length>0?label.Text:" ",label.Font,
        new Size(width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
    private static Label Line()=>new(){ForeColor=SettingsWindow.Muted,Margin=Padding.Empty};
    protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)_titleFont.Dispose();}
}
