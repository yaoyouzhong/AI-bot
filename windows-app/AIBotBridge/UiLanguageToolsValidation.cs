using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Actual windows on the normal language-control path, with explicit offline reads.
// No resident service, serial worker, authorization, process runner or installation starts.
internal sealed class UiLanguageToolsValidation : IDisposable
{
    private const string Raw="界面外内容 Raw {0}{1} 🎵";
    private readonly string _directory;
    private readonly Tab5Service _service;
    private readonly Form[] _forms;
    private readonly IntPtr[] _handles;
    private readonly string[] _drafts;
    private readonly Tab5ConnectionForm _connection;
    private readonly UpdateNotesForm _notes;
    private readonly Tab5ScreenPreviewForm _preview;
    private readonly PictureBox _picture;
    private readonly Image _frameImage;
    private readonly MarkdownNotesView _document;
    private readonly Control[] _documentNodes;
    private readonly Point _documentScroll;
    private readonly Tab5ScreenPreview _model=new(()=>1000,()=>2000);
    private readonly string _token,_legacyNote;
    private readonly StatusSnapshot _snapshot;
    private readonly string _canvasDigest;
    private int _actions,_discoveryReads,_networkReads,_mirrorReads;
    private readonly int _initialDiscovery,_initialNetworks,_initialMirror;
    private readonly List<string> _stages=[];
    private readonly List<FirmwareStage> _stageMetadata=[];
    private readonly int _stageCount;
    private static IEnumerable<Control> Children(Control view)=>view.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
    private static void Require(bool value,string why){if(!value)throw new InvalidOperationException("Tools UI: "+why);}
    private static string Draft(Form form)=>JsonSerializer.Serialize(Children(form).Select(c=>c switch {
        TextBox t when !t.ReadOnly=>"text:"+t.Text,
        ComboBox p=>"option:"+p.Name+":"+p.SelectedIndex,
        CheckBox b=>"check:"+b.Checked,
        TabControl tabs=>"tab:"+tabs.Name+":"+tabs.SelectedIndex,
        ListView list=>"selection:"+string.Join(',',list.SelectedIndices.Cast<int>()),
        _=>null}).Where(x=>x is not null));
    internal UiLanguageToolsValidation(string directory) {
        _directory=directory;
        _service=new(new Tab5PairingStore(Path.Combine(directory,"tools-pairing.dat")),new Tab5CodexTasks((_,_,_)=>{_actions++;throw new InvalidOperationException("RPC forbidden");},()=>[]),presentationOnly:true);
        var registry=new DeviceRegistryStore(Path.Combine(directory,"tools-devices.json"));registry.Migrate(null,false,false);
        var add=new AddDeviceForm(registry.Snapshot,preview:true,discover:()=>{_discoveryReads++;return [];});
        var release=new ComponentUpdate("bridge","9.0.0",new Version(9,0,0),"# "+Raw+"\n\n"+string.Join("\n",Enumerable.Range(0,25).Select(i=>Raw+" line "+i)));
        _notes=new(new Dictionary<string,ComponentUpdate>{{"bridge",release}},[new("bridge",Raw,"8.0.0",Raw,true,"bridge",Raw)],"bridge");
        _connection=new(_service,discover:()=>{_discoveryReads++;return [new("COM7",@"USB\VID_303A&PID_1001\OFFLINE","USB · "+Raw)];},watch:false,
            readNetworks:_=>{_networkReads++;return Task.FromResult(new[]{new Tab5Service.SavedWifiNetwork(Raw,"备注 Label {1}",true,true)});});
        var first=new FirstInstallForm(HardwareKind.Tab5,_service,preview:true,returnToAdd:false);
        var restart=new FirstInstallForm(HardwareKind.Tab5,_service,preview:true,returnToAdd:false,previewRestart:true);
        var flash=new FirmwareFlashForm(preview:true);
        // Fixed RGB565 artwork avoids rasterizing the "No Art" placeholder during pixel comparisons.
        var cover=new byte[PetAnimation.FrameBytes];
        for(int i=0;i<cover.Length;i++)cover[i]=(byte)(i%251);
        _snapshot=new(1,"12:34:56",2000,0,new DateTimeOffset(2026,12,8,12,34,56,TimeSpan.Zero),new("working",2),new("idle",4),Music:new(Raw,Raw,Raw,true,25,120,DateTimeOffset.UnixEpoch){CoverRgb565=cover});
        var mirror=new MirrorForm(()=>{_mirrorReads++;return _snapshot;},()=>"music",_=>{_actions++;return false;},_=>{_actions++;return false;},watch:false);
        _preview=new(_service,()=>{_actions++;return false;},watch:false);
        var approval=new ClaudeApprovalForm(new("offline-request","offline-task",Raw,JsonSerializer.SerializeToElement(new { path=Raw,body=Raw })));
        var microphone=new Tab5VoicePermissionForm(Tab5VoicePermission.State.Denied,true,()=>{_actions++;return Tab5VoicePermission.State.Denied;},()=>_actions++,preview:true);
        var authorization=new DomesticQuotaAuthForm(null!,initializeBrowser:false);
        _forms=[add,_notes,_connection,first,restart,flash,mirror,_preview,approval,microphone,authorization];
        foreach(var form in _forms){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();}
        for(int i=0;i<6;i++)Application.DoEvents();
        var saved=(ListView)_connection.Controls.Find("connection-saved-networks",true).Single();Require(saved.Items.Count==1,"Offline networks did not load");saved.Items[0].Selected=true;
        foreach(var field in Children(_connection).OfType<TextBox>().Where(t=>!t.ReadOnly))field.Text=Raw;
        _document=Children(_notes).OfType<MarkdownNotesView>().First();_document.AutoScrollPosition=new Point(0,75);_documentNodes=_document.Controls.Cast<Control>().ToArray();_documentScroll=_document.AutoScrollPosition;
        _token=_model.Start(null);_legacyNote=_model.Snapshot(_token).Note;
        var pixels=Enumerable.Range(0,32*16).SelectMany(i=>BitConverter.GetBytes((ushort)(i%2==0?0xf800:0x07e0))).ToArray();
        _preview.PresentSnapshot(new(new(32,16,pixels,1234),new("live",[32,16,"USB",0]),false));
        _picture=Children(_preview).OfType<PictureBox>().Single();_frameImage=_picture.Image!;
        _canvasDigest=CanvasDigest();
        RunStageContract();_stageCount=_stages.Count;
        _handles=_forms.Select(f=>f.Handle).ToArray();_drafts=_forms.Select(Draft).ToArray();
        _initialDiscovery=_discoveryReads;_initialNetworks=_networkReads;_initialMirror=_mirrorReads;Check();
    }
    private string CanvasDigest(){using var image=MirrorForm.RenderSnapshot(_snapshot,"music");using var stream=new MemoryStream();image.Save(stream,ImageFormat.Png);return Convert.ToHexString(SHA256.HashData(stream.ToArray()));}
    private void RunStageContract() {
        var rates=new List<string>();
        var root=Path.Combine(_directory,"fake-flasher-backup");
        var flasher=new FirmwareFlasher((args,_)=>{
            Require(!args.Contains("write_flash"),"Backup-only simulation attempted a write");
            int baud=Array.IndexOf(args,"--baud");
            Require(baud>=0 && baud+1<args.Length,"Missing read speed");
            rates.Add(args[baud+1]);
            if(args.Contains("flash_id")){
                if(rates.Count==1)throw new EspToolFailure(EspFlashDiagnostics.Reason.stream_stopped,true,"simulated read interruption");
                return Task.FromResult("Detected flash size: 256 KB");
            }
            if(args.Contains("read_flash")){var path=args[^1];Require(Path.GetFullPath(path).StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"Fake runner escaped isolated backup directory");File.WriteAllBytes(path,new byte[256*1024]);return Task.FromResult("raw tool output {0}");}
            throw new InvalidOperationException("Unexpected fake command: "+string.Join(' ',args));
        },_stages.Add,_stageMetadata.Add);
        flasher.ExecuteAsync("COM7","",root,true,()=>{_actions++;throw new InvalidOperationException("Write callback forbidden");},CancellationToken.None).GetAwaiter().GetResult();
        Require(rates.SequenceEqual(new[]{"460800","230400","230400"}),"Unexpected probe or backup speed");
        Require(_stageMetadata.Select(v=>v.Code).SequenceEqual(new[]{"device","retry_rate","backup_size"}) &&
                _stageMetadata[1].Arguments is ["230400", FirmwareStage { Code: "device" }],"Incorrect retry stage or speed");
        Require(_stages.Count==3&&_stages[0]=="正在检查设备…"&&_stages[1]=="正在以 230400 bps 重试，正在检查设备…"&&_stages[2].StartsWith("正在备份（",StringComparison.Ordinal),"Presentation changed legacy diagnostics");

        foreach(var failure in new Exception[]{new IOException("simulated local IO failure"),
                    new EspToolFailure(EspFlashDiagnostics.Reason.unknown,true,"unclassified tool failure"),
                    new InvalidOperationException("unexpected failure")}) {
            int calls=0;
            var stages=new List<FirmwareStage>();
            var rejected=new FirmwareFlasher((args,_)=>{
                Require(++calls==1 && args.Contains("flash_id") && !args.Contains("write_flash"),"Unexpected command after non-retryable failure");
                throw failure;
            },_=>{},stages.Add);
            try {
                rejected.ExecuteAsync("COM7","",root,true,()=>throw new InvalidOperationException("Write callback forbidden"),CancellationToken.None).GetAwaiter().GetResult();
                throw new InvalidOperationException("Non-retryable failure was swallowed");
            } catch(Exception ex) when(ReferenceEquals(ex,failure)) {
                Require(calls==1 && stages is [{ Code: "device" }],"Non-retryable failure retried");
            }
        }
    }
    internal void Check() {
        var summary=_connection.Controls.Find("connection-summary",true).Single();Require(UiText.Language!="en"||!summary.Text.Contains("待连接",StringComparison.Ordinal),"Firmware placeholder did not follow the selected UI language");
        Require(_service.DeviceView.Firmware=="待连接读取","UI changed the legacy missing-version diagnostic");
        var provider=_forms.OfType<DomesticQuotaAuthForm>().Single().Controls.Find("legacy-model-provider",true).Single();Require(provider.Text==UiText.Get("auth.legacy.alibaba"),"Provider picker displays a record or stale caption");
        Require(_actions==0&&_discoveryReads==_initialDiscovery&&_networkReads==_initialNetworks&&_mirrorReads==_initialMirror,"Locale performed an action, rescan, device read or capture");
        Require(_forms.Select((form,i)=>form.Handle==_handles[i]&&Draft(form)==_drafts[i]).All(v=>v),"Locale replaced a real window, draft, choice, tab or network selection");
        Require(ReferenceEquals(_picture.Image,_frameImage)&&_canvasDigest==CanvasDigest(),"Locale changed device preview pixels or the mirror canvas");
        Require(_document.Controls.Cast<Control>().SequenceEqual(_documentNodes)&&_document.AutoScrollPosition==_documentScroll,"Locale rebuilt release-note content");
        Require(_stages.Count==_stageCount&&_model.Snapshot(_token).Note==_legacyNote&&ReferenceEquals(_model.UiSnapshot(_token).Notice,_model.UiSnapshot(_token).Notice),"Locale changed raw diagnostics or model state");
        Require(_forms.OfType<ClaudeApprovalForm>().Single().AcceptButton is Button{DialogResult:DialogResult.No}&&_forms.OfType<ClaudeApprovalForm>().Single().CancelButton is Button{DialogResult:DialogResult.Cancel},"Approval safe defaults changed");
        Require(!File.Exists(Path.Combine(_directory,"tools-pairing.dat")),"Locale wrote a pairing record");
        foreach(var stage in _stageMetadata)Require(UiText.Format(stage.Presentation.Key,stage.Presentation.Arguments)!=stage.Presentation.Key,"A firmware stage lacks a resource");
        var sample="complete;gallery,USB,8,8388608,8000,6000,3000,42,0";
        const string lowMemory="failed;gallery,none,0,0,0,0,0,0,-4";
        var reason=UiText.Get("benchmark.gallery_memory");
        Require(reason.Contains("-4")&&Tab5Service.FormatBenchmarkOverview(lowMemory,true).Contains(reason)&&
            Tab5Service.FormatBenchmark(lowMemory,true).Contains(reason),"Gallery memory failure must be visible in both views");
        Require(Tab5Service.FormatBenchmarkOverview("failed;gallery,USB,2,123,5,4,1,0,-12").Contains("-12")&&
            Tab5Service.FormatBenchmarkOverview("failed;gallery,USB,2,-1,5,4,1,0,-4").Contains("样本数据无效"),"Only the gallery status may be negative");
        Require(Tab5Service.FormatBenchmark(sample).Contains("图库",StringComparison.Ordinal)&&Tab5Service.FormatBenchmarkOverview(sample,true).Contains(UiText.Get("tab5.benchmark.gallery"),StringComparison.Ordinal),"UI formatting changed raw benchmark output or missed the selected language");
    }
    internal void Capture(string prefix) {
        for(int index=0;index<_forms.Length;index++)Capture(_forms[index],Path.Combine(_directory,$"{prefix}-tools-{index}-{_forms[index].GetType().Name}.png"));
        var tabs=(TabControl)_connection.Controls.Find("connection-tabs",true).Single();int selected=tabs.SelectedIndex;
        tabs.SelectedIndex=1;Capture(_connection,Path.Combine(_directory,$"{prefix}-tools-connection-tab-1.png"));
        _connection.SelectTools(true);
        Require(tabs.TabCount==1&&tabs.SelectedTab?.Text==UiText.Get("tab5.connection.upgrade"),"Firmware tool not localized");
        Capture(_connection,Path.Combine(_directory,$"{prefix}-tools-connection-tab-2.png"));
        _connection.SelectTools(false);
        tabs.SelectedIndex=2;Capture(_connection,Path.Combine(_directory,$"{prefix}-tools-connection-tab-3.png"));
        tabs.SelectedIndex=selected;
    }
    private static void Capture(Form form,string path){form.PerformLayout();Application.DoEvents();using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(path,ImageFormat.Png);}
    internal void Complete(){Check();foreach(var form in _forms)form.Close();Console.WriteLine("DESKTOP_UI_TOOLS_OK add notes connection first_install flash approval microphone mirror preview actual_windows stable_drafts_choices_content_pixels zero_actions_no_reread raw_stage_benchmark_compatibility");}
    internal static void ValidateMinimumLayouts(string directory) {
        using var computer=new ComputerControlForm(new(Path.Combine(directory,"minimum-tools-launchers.json")));
        using var updates=new UpdateService(new OfflineCatalog());
        // CheckAsync yields before loading its catalog. This fixture is already on
        // the WinForms STA, so waiting there for a captured UI continuation deadlocks.
        // Prime the offline catalog on the pool before constructing its UI subscribers.
        using var seedTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task.Run(()=>updates.CheckAsync(seedTimeout.Token),seedTimeout.Token)
            .WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
        using var gallery=new GalleryPackForm(updates,_=>throw new InvalidOperationException("Open URL forbidden"),()=>throw new InvalidOperationException("Import forbidden"));
        var forms=new Form[]{computer,gallery};
        foreach(var form in forms) {
            var fonts=new[]{(Control)form}.Concat(Children(form)).Select(c=>(Control:c,Font:c.Font)).ToArray();
            form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(1.75f,1.75f));
            foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*1.75f,font.Style);
            form.Size=form.MinimumSize;form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();
        }
        for(int i=0;i<8;i++)Application.DoEvents();
        var height=gallery.Height;gallery.PerformLayout();for(int i=0;i<8;i++)Application.DoEvents();Require(gallery.Height==height,"Gallery layout overrides the user minimum height");
        var title=computer.Controls.Find("page-title",true).Single();
        int preferred=TextRenderer.MeasureText(title.Text,title.Font,new Size(Math.Max(1,title.Width),int.MaxValue),TextFormatFlags.WordBreak).Height;
        Require(title.Height>=preferred-2,"Computer title is clipped at the minimum width");
        var viewport=(Panel)computer.Controls.Find("launcher-viewport",true).Single();
        foreach(var label in Children(computer).OfType<Label>().Where(c=>c.Name.StartsWith("launcher-number-",StringComparison.Ordinal)))Require(label.Width>=TextRenderer.MeasureText(label.Text,label.Font).Width-2,"Computer shortcut number is clipped");
        for(int i=0;i<4;i++)Reach(viewport,computer.Controls.Find("launcher-remove-"+i,true).Single());
        var galleryContent=(Panel)gallery.Controls.Find("gallery-content",true).Single();
        Require(galleryContent.AutoScroll,"Gallery content must scroll at minimum size");
        foreach(var button in Children(gallery).OfType<Button>().Where(b=>b.Visible))
            Reach(galleryContent.Contains(button) ? (ScrollableControl)galleryContent : gallery,button);
        Capture(computer,Path.Combine(directory,"en-minimum-tools-ComputerControlForm-synthetic-1.75.png"));
        var last=gallery.Controls.Find("gallery-more",true).Single();gallery.ActiveControl=last;Reach(gallery,last);
        Capture(gallery,Path.Combine(directory,"en-minimum-tools-GalleryPackForm-synthetic-1.75.png"));
        computer.Close();gallery.Close();Console.WriteLine("DESKTOP_UI_TOOLS_MINIMUM_OK full_computer_title_shortcut_numbers_four_remove_buttons_reachable gallery_retains_height_scroll_actions synthetic_1.75_not_monitor_dpi");
        ValidateWifiViewport(directory);
        static void Reach(ScrollableControl viewport,Control control){viewport.ScrollControlIntoView(control);for(int i=0;i<5;i++)Application.DoEvents();var rect=viewport.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));Require(rect.Top>=-1&&rect.Bottom<=viewport.ClientSize.Height+1&&rect.Left>=-1&&rect.Right<=viewport.ClientSize.Width+1,"Unreachable action: "+control.Name+" "+rect+" in "+viewport.ClientSize);}
    }
    private static void ValidateWifiViewport(string directory) {
        int actions=0,discoveryReads=0,networkReads=0;
        string pairFile=Path.Combine(directory,"wifi-viewport-pairing.dat");
        using var service=new Tab5Service(new Tab5PairingStore(pairFile),new Tab5CodexTasks((_,_,_)=>{actions++;throw new InvalidOperationException("RPC forbidden");},()=>[]),presentationOnly:true);
        using var form=new Tab5ConnectionForm(service,discover:()=>{discoveryReads++;return [new("COM7",@"USB\VID_303A&PID_1001\OFFLINE","USB · Mock {0}")];},watch:false,
            readNetworks:_=>{networkReads++;return Task.FromResult(new[]{new Tab5Service.SavedWifiNetwork("Mock SSID {0}","Mock label {1}",true,true)});});
        var fonts=new[]{(Control)form}.Concat(Children(form)).Select(c=>(Control:c,Font:c.Font)).ToArray();
        form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(1.75f,1.75f));
        foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*1.75f,font.Style);
        // Replay the Work receipt's actual 175% client pixels; this runner is
        // still 96 DPI, so the result is explicitly not physical-DPI evidence.
        form.MinimumSize=Size.Empty;form.ClientSize=new(942,808);
        form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();Pump();
        // The production Shown handler fits the hosted runner's smaller screen.
        // Restore the reported client pixels after it runs, for offscreen replay.
        form.ClientSize=new(942,808);form.PerformLayout();Pump();
        var viewport=(FlowLayoutPanel)form.Controls.Find("connection-wifi-viewport",true).Single();
        var buttons=new[]{"wifi-save-connect","wifi-save-label"}.Select(n=>(Button)form.Controls.Find(n,true).Single()).ToArray();
        var draft=Draft(form);var handle=form.Handle;int initialDiscovery=discoveryReads,initialNetworks=networkReads;
        var observations=new List<object>();
        foreach(var button in buttons)for(int step=0;step<4;step++) {
            viewport.AutoScrollPosition=Point.Empty;Pump();
            if(step==0)viewport.ScrollControlIntoView(button);
            if(step==1){
                // A wrapped parent row may be taller than the viewport. First
                // reach its section, then scroll the intended child fully into view.
                viewport.ScrollControlIntoView(button.Parent!);
                Pump();
                viewport.ScrollControlIntoView(button);
            }
            if(step==2){
                // At high DPI the two actions can wrap into separate rows.
                // Simulate a user scrolling to the bottom, then returning to
                // the intended action, not forcing both rows into one viewport.
                viewport.AutoScrollPosition=new(0,int.MaxValue);
                Pump();
                Require(viewport.VerticalScroll.Visible&&viewport.AutoScrollPosition.Y<0,
                    "Wi-Fi viewport did not exercise bottom scrolling");
                viewport.ScrollControlIntoView(button);
            }
            if(step==3){
                // Tab/keyboard navigation should reveal the focused action; forcing
                // another bottom scroll afterwards would undo that user action.
                form.ActiveControl=button;
                viewport.ScrollControlIntoView(button);
            }
            Pump();
            var rect=button.RectangleToScreen(button.ClientRectangle);
            var chain=Parents(button).Select(p=>new{kind=p.GetType().Name,p.Name,clip=p.RectangleToScreen(p.ClientRectangle)}).ToArray();
            bool full=chain.All(p=>p.clip.Contains(rect));
            observations.Add(new{button=button.Name,step,full,rect,chain,viewport.ClientSize,viewport.AutoScrollPosition,viewport.AutoScrollMinSize,maximum=viewport.VerticalScroll.Maximum,largeChange=viewport.VerticalScroll.LargeChange,horizontal=viewport.HorizontalScroll.Visible});
            File.WriteAllText(Path.Combine(directory,"wifi-viewport-replay.json"),JsonSerializer.Serialize(new{reportedClient=new Size(942,808),runnerDpi=form.DeviceDpi,syntheticScale=1.75,observations},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine("DESKTOP_UI_WIFI_VIEWPORT_MEASURE "+JsonSerializer.Serialize(observations[^1]));
            Capture(form,Path.Combine(directory,"en-wifi-viewport-"+button.Name+"-step-"+step+"-synthetic-1.75.png"));
            Require(full,"Wi-Fi save action clipped after safe scroll strategy "+step+": "+button.Name+" "+rect);
            Require(!viewport.HorizontalScroll.Visible,"Wi-Fi page has an unnecessary horizontal scrollbar");
        }
        Require(form.ClientSize==new Size(942,808)&&form.Handle==handle&&Draft(form)==draft,"Wi-Fi viewport replay changed size, identity, draft or selection");
        Require(actions==0&&discoveryReads==initialDiscovery&&networkReads==initialNetworks&&!File.Exists(pairFile),"Wi-Fi scrolling performed a business action, extra read or pairing write");
        form.Close();Console.WriteLine("DESKTOP_UI_WIFI_VIEWPORT_OK work_client_942x808 two_save_buttons four_scroll_strategies full_ancestor_bounds no_horizontal_scroll zero_actions_no_extra_reads synthetic_1.75_not_monitor_dpi");
        static void Pump(){for(int i=0;i<12;i++)Application.DoEvents();}
        static IEnumerable<Control> Parents(Control control){for(var p=control.Parent;p is not null;p=p.Parent)yield return p;}
    }
    private sealed class OfflineCatalog:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("[]")});
    }
    public void Dispose(){foreach(var form in _forms)form.Dispose();_service.Dispose();}
}
