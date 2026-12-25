using System.Diagnostics;
namespace AIBotBridge;
internal sealed record UpdateDevice(string Id,string Name,string Version,string Status,bool Enabled,string Action,string Requirement,bool Online=false,bool FreshVersion=true)
{
    internal string Component=>Action=="bridge"?"bridge":Action=="upgrade-tab5"?"tab5":"esp8266";
    internal bool HasReport => Component == "esp8266" ? EspFirmwareVersion.ReportedBase(Version) is not null :
        ComponentUpdateCatalog.TryNumber(Version, Component == "tab5", out _);
    internal static UpdateDevice From(RegisteredDevice device,DeviceView view)=>new(device.Id,device.Name,device.Kind==HardwareKind.Tab5?view.UpdateFirmware??view.Firmware:view.Firmware,view.Status,device.Enabled,
        device.Kind==HardwareKind.Tab5?"upgrade-tab5":"flash",device.Kind==HardwareKind.Tab5?"在 TAB5 上确认安装":UiText.Get("updates.esp_usb_requirement"),view.Online,device.Kind!=HardwareKind.Tab5||view.UpdateFirmware is not null);
}
internal sealed record UpdatePreferences(bool Automatic=true,string[]? Notified=null);
internal sealed class UpdateCenterForm : Form
{
    internal const string GalleryId="gallery";
    private sealed record Row(string Id,string Name,string Current,string Latest,string Status,UpdateDevice? Device=null);

    private readonly CancellationTokenSource _stop=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=2000};
    private CancellationTokenSource? _operation;
    private readonly Action _refreshRows;
    private readonly Func<UpdateCheckTrigger,Task> _checkCatalog;
    private bool _disposed,_busy;
    private bool _prioritizeUpdates,_focusPending;
    private string? _focusId;
    private GalleryPackForm? _galleryManager;

    internal bool ShowActiveGalleryInstall() {
        if(_galleryManager is not { IsInstalling:true, IsDisposed:false, Disposing:false, Visible:true } manager)return false;
        SettingsWindow.Present(manager);
        return true;
    }

    internal void FocusUpdate(string? deviceId) {
        _prioritizeUpdates=true;
        _focusPending=true;
        _focusId=deviceId;
        _refreshRows();
        if(Visible)_=_checkCatalog(UpdateCheckTrigger.Foreground);
    }
    internal UpdateCenterForm(Func<UpdateDevice[]> capture,Func<UpdateDevice,PreparedUpdate,Task<bool>> install,UpdateService service)
        : this(capture,(target,prepared,_)=>install(target,prepared),service) {}

    internal UpdateCenterForm(Func<UpdateDevice[]> capture,Func<UpdateDevice,PreparedUpdate,bool,Task<bool>> install,UpdateService service) {
        SuspendLayout();
        var ink=Color.FromArgb(32,43,59);var muted=Color.FromArgb(88,101,119);var blue=Color.FromArgb(34,109,215);
        UiText.SetText(this,"updates.window");Font=SettingsWindow.BodyFont();ForeColor=ink;BackColor=Color.White;AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new(850,550);MinimumSize=new(760,0);AutoScroll=true;
        var root=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,Padding=new(24),ColumnCount=1,RowCount=7};Controls.Add(root);
        root.ColumnStyles.Add(new(SizeType.Percent,100));for(int i=0;i<7;i++)root.RowStyles.Add(new(SizeType.AutoSize));
        var heading=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Margin=new(0,0,0,18)};
        heading.ColumnStyles.Add(new(SizeType.Percent,100));
        heading.Controls.Add(UiText.Localize(new Label{Text="软件固件",Font=new(Font.FontFamily,17,FontStyle.Bold),AutoSize=true,Margin=new(0,0,0,6)},"updates.title"),0,0);
        var subtitle=UiText.Localize(new Label{Text="查看电脑软件、设备固件和屏保图库更新。",ForeColor=muted,AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty},"updates.subtitle");heading.Controls.Add(subtitle,0,1);root.Controls.Add(heading,0,0);
        var tools=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,Margin=new(0,0,0,14)};var check=UiText.Localize(new Button{Text="检查更新",Name="check",Margin=new(0,0,16,0)},"updates.check");SettingsWindow.StyleButton(check);
        var automatic=UiText.Localize(new CheckBox{Text="自动检查并提醒",AutoSize=true,Checked=UpdateReminder.Read().Automatic,Margin=new(0,7,0,0)},"updates.automatic");
        var last=new Label{Name="last-check",AutoSize=true,ForeColor=muted,Margin=new(8,9,0,0)};
        tools.Controls.AddRange([check,automatic,last]);root.Controls.Add(tools,0,1);
        var grid=new DataGridView{Name="updates",Dock=DockStyle.Top,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AllowUserToResizeColumns=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,BackgroundColor=Color.White,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,EnableHeadersVisualStyles=false,ColumnHeadersHeight=38,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,GridColor=Color.FromArgb(231,236,242),Margin=Padding.Empty};
        grid.RowTemplate.Height=50;
        grid.DefaultCellStyle=new(){ForeColor=ink,BackColor=Color.White,SelectionBackColor=Color.FromArgb(233,242,255),SelectionForeColor=ink,Padding=new(12,0,8,0),WrapMode=DataGridViewTriState.False};
        grid.ColumnHeadersDefaultCellStyle=new(){ForeColor=muted,BackColor=Color.FromArgb(246,248,251),SelectionBackColor=Color.FromArgb(246,248,251),Padding=new(12,0,8,0),WrapMode=DataGridViewTriState.False};
        foreach(string key in new[]{"updates.item","updates.current","updates.latest","updates.state"}) { var column=grid.Columns[grid.Columns.Add(key,UiText.Get(key))];UiText.Column(column,key); }
        float[] weights=[33,20,20,27];for(int i=0;i<grid.Columns.Count;i++){grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;grid.Columns[i].FillWeight=weights[i];}
        grid.Columns[0].DefaultCellStyle.Font=new(Font,FontStyle.Bold);root.Controls.Add(grid,0,2);
        var detail=new TableLayoutPanel{Name="update-actions",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,ColumnCount=1,Padding=new(16),Margin=new(0,14,0,0),BackColor=Color.FromArgb(246,248,251)};detail.ColumnStyles.Add(new(SizeType.Percent,100));
        var notesTitle=UiText.Localize(new Label{Text="所选更新说明",AutoSize=true,Font=new(Font,FontStyle.Bold),Margin=new(0,0,0,6)},"updates.selected_notes");
        var preview=new MarkdownNotesView{Name="selected-update-notes",Dock=DockStyle.Top,Height=160,Margin=new(0,0,0,12)};
        detail.Controls.Add(notesTitle,0,0);detail.Controls.Add(preview,0,1);
        var requirement=new Label{Name="requirement",AutoSize=true,Dock=DockStyle.Fill,ForeColor=muted,Margin=Padding.Empty};detail.Controls.Add(requirement,0,2);
        var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=new(0,12,0,0)};
        var download=UiText.Localize(new Button{Name="download",Text="下载并升级",Margin=new(0,0,12,0)},"updates.download");SettingsWindow.StyleButton(download,true);
        var notes=UiText.Localize(new LinkLabel{Name="release-notes",Text="查看更新说明",AutoSize=true,LinkColor=blue,Margin=new(0,8,16,0)},"updates.notes");
        var cancel=UiText.Localize(new Button{Name="update-cancel",Text="取消下载",Enabled=false,Visible=false,Margin=Padding.Empty},"updates.cancel");SettingsWindow.StyleButton(cancel);
        var backupBefore=UiText.Localize(new CheckBox{Name="update-esp-backup-before",AutoSize=true,Visible=false,Margin=new(0,7,16,0)},"flash.backup_before");
        actions.Controls.AddRange([download,backupBefore,notes,cancel]);detail.Controls.Add(actions,0,3);root.Controls.Add(detail,0,3);
        var state=new Label{Name="state",AutoSize=true,Dock=DockStyle.Fill,ForeColor=muted,Margin=new(0,12,0,8)};root.Controls.Add(state,0,4);
        var progress=new ProgressBar{Dock=DockStyle.Fill,Visible=false,Height=8,Margin=new(0,0,0,10)};root.Controls.Add(progress,0,5);
        var footer=new TableLayoutPanel{Name="update-footer",AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Margin=Padding.Empty};
        footer.ColumnStyles.Add(new(SizeType.Percent,100));
        var site=UiText.Localize(new LinkLabel{Text="完整下载与安装说明",AutoSize=true,LinkColor=blue,Anchor=AnchorStyles.Top|AnchorStyles.Right,Margin=Padding.Empty},"updates.downloads");
        footer.Controls.Add(site,0,0);root.Controls.Add(footer,0,6);
        bool fitting=false,fitPending=false;
        void FitContentHeight(){
            if(fitting||IsDisposed||!Visible)return;fitting=true;
            try {
                int wanted=footer.Bottom+root.Padding.Bottom+Height-ClientSize.Height;
                int target=Math.Min(wanted,Screen.FromControl(this).WorkingArea.Height-32);
                if(MinimumSize.Height!=target)MinimumSize=new(MinimumSize.Width,target);
                if(Height!=target)Height=target;
            }finally{fitting=false;}
        }
        root.Layout+=(_,_)=>{if(fitPending||fitting||!IsHandleCreated||IsDisposed)return;fitPending=true;BeginInvoke((Action)(()=>{fitPending=false;FitContentHeight();}));};
        // Auto-sized text follows the viewport, including long device names and errors.
        void FitText(){subtitle.MaximumSize=new(Math.Max(100,heading.ClientSize.Width),0);requirement.MaximumSize=new(Math.Max(100,detail.ClientSize.Width-detail.Padding.Horizontal),0);state.MaximumSize=new(Math.Max(100,root.ClientSize.Width-root.Padding.Horizontal),0);}
        root.SizeChanged+=(_,_)=>FitText();detail.SizeChanged+=(_,_)=>FitText();
        CancellationTokenSource? query=null;
        Row[] rows=[];bool refreshing=false;
        GalleryUpdateOverview gallery=new(0,0,"");
        IReadOnlyDictionary<string,GalleryUpdate>? galleryCatalog=null;
        long galleryRevision=-1;
        Row? Selected()=>grid.CurrentCell is {} c&&c.RowIndex<rows.Length?rows[c.RowIndex]:null;
        ComponentUpdate? Release(UpdateDevice? d)=>d is not null&&service.DisplayDevices.TryGetValue(d.Component,out var u)?u:null;
        ComponentUpdate? shownRelease=null;bool notesInitialized=false;string notesLanguage="";
        string? backupTarget=null;
        void Buttons(){
            if(Selected()?.Id==GalleryId){
                backupTarget=null;backupBefore.Checked=false;backupBefore.Visible=false;
                download.Text=UiText.Get("updates.manage_gallery");download.Visible=true;download.Enabled=!_busy;
                notes.Visible=false;notesTitle.Visible=preview.Visible=false;requirement.Visible=true;actions.Margin=new(0,12,0,0);
                requirement.Text=gallery.Available>0?gallery.Details:UiText.Get("updates.gallery_note");
                return;
            }
            notes.Visible=notesTitle.Visible=preview.Visible=true;
            var d=Selected()?.Device;var u=Release(d);var blocked=d is null?null:UpdateService.PreparationReason(d,u);
            if(!notesInitialized||!ReferenceEquals(u,shownRelease)||notesLanguage!=UiText.Language) {
                notesInitialized=true;shownRelease=u;notesLanguage=UiText.Language;
                preview.SetNotes(u is null?UiText.Get("updates.no_notes"):UpdateNotesForm.Selected(u.Notes,u.Component,u.Version));
            }
            bool retained=blocked is UpdateBlock.Current or UpdateBlock.Newer;
            string? nextBackupTarget=d?.Component=="esp8266"?d.Id:null;
            if(backupTarget!=nextBackupTarget){backupTarget=nextBackupTarget;backupBefore.Checked=false;}
            backupBefore.Visible=nextBackupTarget is not null&&!retained;
            backupBefore.Enabled=!_busy&&blocked is null&&u is not null;
            download.Visible=u is not null&&!retained;
            download.Enabled=!_busy&&query==null&&service.Verified&&d is not null&&blocked is null;download.Text=d is not null&&UpdateService.IsLegacyEsp(d)?UiText.Get("updates.legacy_prepare"):UiText.Get("updates.upgrade");
            notes.Text=UiText.Get("updates.all_notes");notes.Enabled=true;
            requirement.Visible=!retained;
            actions.Margin=new(0,retained?0:12,0,0);
            requirement.Text=d is null?UiText.Get("updates.select"):blocked is not null?UiText.Get(UpdateService.BlockKey(blocked.Value)):
                UpdateService.IsLegacyEsp(d)?UiText.Get("updates.legacy_note"):d.Component switch {
                    "bridge"=>UiText.Get("updates.bridge_note"),
                    "tab5"=>UiText.Get("updates.tab5_note"),
                    _=>UiText.Get("updates.esp_note")};
        }
        string Summary(UpdateDevice d,ComponentUpdate? u,UpdateBlock? blocked)=>blocked switch {
            null=>UpdateService.IsLegacyEsp(d)?"updates.manual_available":"updates.available_status",
            UpdateBlock.Current=>"updates.current_status",
            UpdateBlock.Newer=>"updates.newer_status",
            UpdateBlock.Disabled=>"updates.disabled_status",
            UpdateBlock.UnknownVersion=>"updates.unknown_status",
            UpdateBlock.Offline or UpdateBlock.OfflineLegacy=>"updates.offline_status",
            _=>u is null?(service.DisplayTime is null?"updates.unchecked":"updates.no_info"):"updates.unavailable"};
        void RefreshRows(){
            if(refreshing)return;
            last.Text=service.DisplayTime is {} at?UiText.Format("updates.checked",at.ToLocalTime().ToString("MM-dd HH:mm")):"";
            refreshing=true;
            try {
                string? id=Selected()?.Id;
                long revision=GalleryPack.Revision;
                if(!ReferenceEquals(galleryCatalog,service.DisplayArt)||galleryRevision!=revision){
                    gallery=GalleryUpdateCatalog.Overview(service.DisplayArt);
                    galleryCatalog=service.DisplayArt;galleryRevision=revision;
                }
                var next=capture().Select(d=>{
                    var release=Release(d);
                    string version=d.Version==EspFirmwareVersion.Legacy?UiText.Get("updates.not_reported"):d.Version==EspFirmwareVersion.Invalid?UiText.Get("updates.invalid_report"):d.Version;
                    if(d.Component!="bridge"&&(!d.Online||!d.FreshVersion))
                        version=d.HasReport?UiText.Format("updates.last_report",d.Version):UiText.Get(d.Online?"updates.unknown_status":"updates.connect_version");
                    return new Row(d.Id,d.Name,version,release?.Version??UiText.Get("updates.query"),Summary(d,release,UpdateService.PreparationReason(d,release)),d);
                }).Append(new Row(GalleryId,UiText.Get("updates.gallery"),gallery.Installed>0?UiText.Format("updates.installed",gallery.Installed):UiText.Get("updates.not_installed"),
                    gallery.Available>0?UiText.Format("updates.new_packs",gallery.Available):service.DisplayTime is null?UiText.Get("updates.query"):"—",
                    gallery.Available>0?"updates.available_status":service.DisplayTime is null?"updates.unchecked":"updates.manageable")).ToArray();
                if(_prioritizeUpdates)next=next.OrderByDescending(row=>row.Status=="updates.available_status").ToArray();
                bool focus=_focusPending&&!_busy&&(_focusId is not null||service.CheckedAt is not null);
                if(focus)id=next.Any(row=>row.Id==_focusId)?_focusId:next.FirstOrDefault(row=>row.Status=="updates.available_status")?.Id??id;
                // Keep the selected cell stable during periodic status refreshes.
                // Updating an auto-sized action button while rebuilding rows can re-enter grid layout.
                if(!rows.Select(d=>d.Id).SequenceEqual(next.Select(d=>d.Id))){
                    grid.Rows.Clear();rows=next;
                    foreach(var row in rows)grid.Rows.Add(row.Name,row.Current,row.Latest,UiText.Get(row.Status));
                    int retained=Array.FindIndex(rows,d=>d.Id==id);if(retained>=0)grid.CurrentCell=grid[0,retained];
                }else rows=next;
                if(focus){
                    _focusPending=false;
                    int index=Array.FindIndex(rows,d=>d.Id==id);
                    if(index>=0)grid.CurrentCell=grid[0,index];
                }
                grid.Height=grid.ColumnHeadersHeight+1+Math.Min(5,rows.Length)*grid.RowTemplate.Height;
                for(int i=0;i<rows.Length;i++){
                    var row=rows[i];object[] values=[row.Name,row.Current,row.Latest,UiText.Get(row.Status)];
                    for(int j=0;j<values.Length;j++)if(!Equals(grid[j,i].Value,values[j]))grid[j,i].Value=values[j];
                    grid[0,i].ToolTipText=row.Name;grid[1,i].ToolTipText=row.Current;
                    var color=row.Status=="updates.current_status"?Color.FromArgb(29,120,79):row.Status is "updates.available_status" or "updates.manual_available"?blue:muted;
                    grid[3,i].Style.ForeColor=color;grid[3,i].Style.SelectionForeColor=color;
                }
            }finally{refreshing=false;}
            Buttons();
        }
        _refreshRows=RefreshRows;
        UiText.Bind(this,target=>target._refreshRows(),"rows");
        void CatalogChanged(){if(_disposed||IsDisposed)return;RefreshRows();if(!_busy&&query==null)UiText.SetText(state,service.Error is {} error?UiText.Message("updates.check_incomplete",error):service.DisplayTime is {} time?UiText.Message("updates.checked",time.ToLocalTime().ToString("MM-dd HH:mm")):UiText.Message("updates.never_checked"));}
        service.Changed+=CatalogChanged;FormClosed+=(_,_)=>service.Changed-=CatalogChanged;
        automatic.CheckedChanged+=(_,_)=>{try{UserPreferenceFile.Write("updates.json",UpdateReminder.Read() with {Automatic=automatic.Checked});}catch(Exception ex){UiText.SetText(state,UiText.Message("updates.reminder_failed",ex.Message));}};
        grid.CurrentCellChanged+=(_,_)=>{if(!refreshing&&IsHandleCreated)BeginInvoke((Action)(()=>{if(!IsDisposed)Buttons();}));};
        async Task CheckCatalogAsync(UpdateCheckTrigger trigger) {
            if(_busy||query!=null||_disposed||!service.IsCheckDue(trigger))return;
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            query=pending;
            UiText.SetText(cancel,"updates.cancel_check");cancel.Enabled=cancel.Visible=true;
            Buttons();UiText.SetText(state,UiText.Message("updates.checking"));
            try{await service.CheckAsync(pending.Token,trigger);}
            catch(OperationCanceledException) when(pending.IsCancellationRequested){}
            catch(Exception ex){if(!IsDisposed)UiText.SetText(state,UiText.Message("updates.check_failed",ex.Message));}
            finally{query=null;if(!IsDisposed){cancel.Enabled=cancel.Visible=false;UiText.SetText(cancel,"updates.cancel");CatalogChanged();}}
        }
        _checkCatalog=CheckCatalogAsync;
        check.Click+=async(_,_)=>await CheckCatalogAsync(UpdateCheckTrigger.Manual);
        async Task<IReadOnlyDictionary<string,ComponentUpdate>?> ReadPublishedNotes() {
            var token=_stop.Token;
            try {
                await service.CheckAsync(token);
                return service.Available;
            }catch(Exception) when(service.Error is not null||token.IsCancellationRequested){return null;}
        }
        notes.Click+=(_,_)=>{
            using var dialog=new UpdateNotesForm(null,capture(),Selected()?.Device?.Component??"bridge",ReadPublishedNotes);
            dialog.ShowDialog(this);
        };
        cancel.Click+=(_,_)=> (query??_operation)?.Cancel();
        download.Click+=async(_,_)=>{
            if(_busy)return;
            if(Selected()?.Id==GalleryId){
                using var manager=new GalleryPackForm(service);
                _galleryManager=manager;
                try{manager.ShowDialog(this);}
                finally{_galleryManager=null;}
                if(!IsDisposed)RefreshRows();
                return;
            }
            if(query!=null||!service.Verified)return;
            var target=Selected()?.Device;var release=Release(target);
            if(target is null||release is null||UpdateService.PreparationBlocked(target,release) is not null)return;
            bool selectedBackup=target.Component=="esp8266"&&backupTarget==target.Id&&backupBefore.Checked;
            backupBefore.Checked=false;
            bool handedOff=false;_operation=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);_busy=true;check.Enabled=false;cancel.Enabled=true;cancel.Visible=true;progress.Value=0;progress.Visible=true;Buttons();UiText.SetText(state,UiText.Message("updates.downloading",target.Name));
            try {
                var prepared=await service.DownloadAsync(release,Application.ProductVersion.Split('+')[0],new Progress<int>(value=>{if(!IsDisposed)progress.Value=Math.Clamp(value,0,100);}),_operation.Token);
                _operation.Token.ThrowIfCancellationRequested();
                var current=capture().SingleOrDefault(d=>d.Id==target.Id);
                if(!UpdateService.SameTarget(target,current,release))throw new InvalidOperationException(UiText.Get("updates.changed"));
                cancel.Enabled=false;
                if (target.Component == "bridge") {
                    UiText.SetText(state,UiText.Message("updates.verified"));
                    using var confirmation=new DesktopUpgradeConfirmation(current.Version,release.Version);
                    if (confirmation.ShowDialog(this)!=DialogResult.OK) {
                        if(!IsDisposed)UiText.SetText(state,UiText.Message("updates.retained"));
                        return;
                    }
                    _operation.Token.ThrowIfCancellationRequested();
                }
                UiText.SetText(state,target.Component switch {
                    "bridge"=>UiText.Message("updates.installing"),
                    "tab5"=>UiText.Message("updates.tab5_preparing"),
                    _=>UiText.Message("updates.esp_preparing")
                });
                handedOff=true;
                bool opened=await install(current,prepared,selectedBackup);
                if(!IsDisposed)UiText.SetText(state,!opened?UiText.Message("updates.downloaded"):
                    target.Component=="bridge"?UiText.Message("updates.installing"):
                    target.Component=="tab5"?(Tab5Service.SupportsRemoteOta(target.Version)?
                        UiText.Message("updates.tab5_requested"):UiText.Message("updates.tab5_provided")):
                    UiText.Message("updates.handed_off"));
            }catch(OperationCanceledException){if(!IsDisposed)UiText.SetText(state,handedOff?UiText.Message("updates.operation_cancelled"):UiText.Message("updates.download_cancelled"));}
            catch(Exception ex){if(!IsDisposed)UiText.SetText(state,UiText.Message("updates.failed",ex.Message));}
            finally{_operation?.Dispose();_operation=null;_busy=false;if(!IsDisposed){cancel.Enabled=false;cancel.Visible=false;check.Enabled=true;progress.Visible=false;RefreshRows();}}
        };
        site.LinkClicked+=(_,_)=>{try{Process.Start(new ProcessStartInfo("https://github.com/yaoyouzhong/AI-bot/blob/main/DOWNLOADS.md"){UseShellExecute=true});}catch(Exception ex){UiText.SetRawText(state,ex.Message);}};
        Shown+=async(_,_)=>{CatalogChanged();_timer.Start();await CheckCatalogAsync(UpdateCheckTrigger.Foreground);};_timer.Tick+=(_,_)=>RefreshRows();
        FormClosing+=(_,_)=>{_operation?.Cancel();_stop.Cancel();};SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }
    protected override void Dispose(bool disposing){if(disposing&&!_disposed){_disposed=true;_timer.Dispose();_operation?.Cancel();_stop.Cancel();_stop.Dispose();}base.Dispose(disposing);}
}
