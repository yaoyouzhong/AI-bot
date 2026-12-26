using System.Diagnostics;
namespace AIBotBridge;
internal sealed class GalleryPackForm : Form
{
    private readonly CancellationTokenSource _stop=new();
    private CancellationTokenSource? _operation;
    private readonly UpdateService _service;
    private readonly bool _ownsService;
    private readonly ContextMenuStrip _moreMenu=new();
    private bool _disposed,_busy;
    internal bool IsInstalling {get;private set;}
    internal Exception? OperationError {get;private set;}
    internal GalleryPackForm(UpdateService? service=null,Action<string>? openUrl=null,Func<string?>? selectPackage=null) {
        _service=service??new UpdateService();_ownsService=service is null;
        openUrl??=url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
        UiText.SetText(this,"window.title",UiText.Message("gallery.manager"));Font=SettingsWindow.BodyFont();AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        BackColor=Color.White;ClientSize=new(840,710);MinimumSize=new(740,440);
        var viewport=new Panel{Name="gallery-content",Dock=DockStyle.Fill,AutoScroll=true};
        var footer=new TableLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new(40,18,40,32),ColumnCount=1,RowCount=3};
        footer.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<3;i++)footer.RowStyles.Add(new(SizeType.AutoSize));
        Controls.Add(viewport);Controls.Add(footer);
        var root=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new(40,32,40,0),ColumnCount=1,RowCount=5};viewport.Controls.Add(root);
        root.ColumnStyles.Add(new(SizeType.Percent,100));for(int i=0;i<5;i++)root.RowStyles.Add(new(SizeType.AutoSize));
        var description=UiText.Localize(new Label{Text="",AutoSize=true,Dock=DockStyle.Fill,Margin=new(0,0,0,16)},"gallery.description");root.Controls.Add(description,0,0);
        var choice=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true,Margin=new(0,0,0,22)};
        var collection=new UiTextComboBox{Name="gallery-collection",DropDownStyle=ComboBoxStyle.DropDownList,Width=120,Margin=new(0,0,20,0)};
        UiText.Options(collection,"gallery.annual","gallery.full");UiText.FitOptions(collection,120);collection.SelectedIndex=GalleryPreferences.Full?1:0;
        var quality=new UiTextComboBox{Name="gallery-quality",DropDownStyle=ComboBoxStyle.DropDownList,Width=120,Margin=Padding.Empty};
        UiText.Options(quality,"gallery.standard_edition","gallery.hd_edition");UiText.FitOptions(quality,120);quality.SelectedIndex=GalleryPreferences.High?1:0;
        choice.Controls.AddRange([UiText.Localize(new Label{Text="",AutoSize=true,Margin=new(0,5,8,0)},"gallery.scope"),collection,UiText.Localize(new Label{Text="",AutoSize=true,Margin=new(0,5,8,0)},"gallery.quality"),quality]);root.Controls.Add(choice,0,1);
        var hdLabels=new Dictionary<string,Label>();
        var currentLabels=new Dictionary<string,Label>();var latestLabels=new Dictionary<string,Label>();var statusLabels=new Dictionary<string,Label>();var updateButtons=new Dictionary<string,Button>();
        foreach(string category in new[]{"painting","calligraphy"}) {
            var card=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,Padding=new(20,16,20,16),Margin=new(0,0,0,16),BackColor=Color.FromArgb(246,248,251)};
            card.ColumnStyles.Add(new(SizeType.Percent,100));card.ColumnStyles.Add(new(SizeType.AutoSize));
            for(int i=0;i<3;i++)card.RowStyles.Add(new(SizeType.AutoSize));
            card.Controls.Add(UiText.Localize(new Label{AutoSize=true,Font=new(Font,FontStyle.Bold),Margin=new(0,0,0,5)},category=="painting"?"gallery.painting":"gallery.calligraphy"),0,0);
            var status=new Label{Name=category+"-status",AutoSize=true,Anchor=AnchorStyles.Right,Margin=new(8,0,0,5)};card.Controls.Add(status,1,0);
            var current=new Label{Name=category+"-installed",AutoSize=true,Dock=DockStyle.Fill,Margin=new(0,0,0,4)};
            var latest=new Label{Name=category+"-latest",AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
            var update=UiText.Localize(new Button{Name=category+"-update",Text="",Enabled=false,Anchor=AnchorStyles.Right,Margin=new(0,10,0,0)},"gallery.download");SettingsWindow.StyleButton(update,true);
            card.Controls.Add(current,0,1);card.Controls.Add(latest,0,2);card.Controls.Add(update,1,2);
            var hd=new Label{Name=category+"-hd",AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Anchor=AnchorStyles.Right,Margin=new(8,0,0,4)};card.Controls.Add(hd,1,1);hdLabels[category]=hd;
            void FitCard(){int width=Math.Max(100,card.ClientSize.Width-card.Padding.Horizontal);current.MaximumSize=new(Math.Max(100,width-Math.Max(update.Width,hd.Width)-24),0);latest.MaximumSize=current.MaximumSize;}
            card.SizeChanged+=(_,_)=>FitCard();update.VisibleChanged+=(_,_)=>FitCard();
            currentLabels[category]=current;latestLabels[category]=latest;statusLabels[category]=status;updateButtons[category]=update;
            root.Controls.Add(card,0,category=="painting"?2:3);
        }
        var editions=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,ColumnCount=2,RowCount=2,Margin=new(0,8,0,2)};
        editions.ColumnStyles.Add(new(SizeType.AutoSize));editions.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<2;i++)editions.RowStyles.Add(new(SizeType.AutoSize));
        var editionDescriptions=new List<Label>();
        foreach(var (name,detail,row) in new[]{("gallery.standard_edition","gallery.standard_description",0),("gallery.hd_edition","gallery.hd_description",1)}){
            editions.Controls.Add(UiText.Localize(new Label{AutoSize=true,Font=new(Font,FontStyle.Bold),ForeColor=SettingsWindow.Ink,Margin=new(0,0,24,10)},name),0,row);
            var detailLabel=UiText.Localize(new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Ink,Margin=new(0,0,0,10)},detail);
            editions.Controls.Add(detailLabel,1,row);editionDescriptions.Add(detailLabel);
        }
        root.Controls.Add(editions,0,4);
        editions.SizeChanged+=(_,_)=>{int width=Math.Max(100,editions.ClientSize.Width);int labelWidth=editions.Controls[0].GetPreferredSize(Size.Empty).Width+24;foreach(var label in editionDescriptions)label.MaximumSize=new(Math.Max(100,width-labelWidth),0);};
        var tools=new FlowLayoutPanel{Name="gallery-actions",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true,Margin=Padding.Empty};
        var check=UiText.Localize(new Button{Name="gallery-check",Margin=new(0,0,12,0)},"updates.check");SettingsWindow.StyleButton(check);
        var import=UiText.Localize(new Button{Name="gallery-import",Text="",Margin=new(0,0,12,0)},"gallery.import");SettingsWindow.StyleButton(import);
        var browse=UiText.Localize(new Button{Name="gallery-browse",Margin=new(0,0,12,0)},"gallery.browser");SettingsWindow.StyleButton(browse,true);
        var more=UiText.Localize(new Button{Name="gallery-more",Text="",Anchor=AnchorStyles.Top|AnchorStyles.Right,Margin=Padding.Empty},"gallery.more");SettingsWindow.StyleButton(more);
        var open=new ToolStripMenuItem(){Name="gallery-open-directory"};
        var site=new ToolStripMenuItem(){Name="gallery-download-center"};
        _moreMenu.Items.AddRange([open,site]);UiText.Bind(open,t=>t.Text=UiText.Get("gallery.directory"));UiText.Bind(site,t=>t.Text=UiText.Get("gallery.instructions"));more.Click+=(_,_)=>_moreMenu.Show(more,new Point(0,more.Height));
        tools.Controls.AddRange([browse,import,check,more]);footer.Controls.Add(tools,0,0);
        var operationRow=new TableLayoutPanel{MinimumSize=new(0,Math.Max(30,Font.Height+15)),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Margin=new(0,18,0,0),ColumnCount=2,RowCount=1};
        operationRow.ColumnStyles.Add(new(SizeType.Percent,100));operationRow.ColumnStyles.Add(new(SizeType.AutoSize));operationRow.RowStyles.Add(new(SizeType.AutoSize));footer.Controls.Add(operationRow,0,1);
        var message=new Label{Name="gallery-state",AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Margin=new(0,5,12,10)};operationRow.Controls.Add(message,0,0);
        var cancel=UiText.Localize(new Button{Name="gallery-cancel",Text="",Visible=false,Anchor=AnchorStyles.Top|AnchorStyles.Right,Margin=Padding.Empty},"gallery.cancel");SettingsWindow.StyleButton(cancel);operationRow.Controls.Add(cancel,1,0);
        void RefreshOperationRow()=>operationRow.Visible=message.Text.Length>0||cancel.Visible;
        message.TextChanged+=(_,_)=>RefreshOperationRow();cancel.VisibleChanged+=(_,_)=>RefreshOperationRow();RefreshOperationRow();
        var progress=new ProgressBar{Name="gallery-progress",Maximum=1000,Dock=DockStyle.Fill,Height=8,Visible=false,Margin=new(0,10,0,0)};footer.Controls.Add(progress,0,2);
        root.SizeChanged+=(_,_)=>{int width=Math.Max(100,root.ClientSize.Width-root.Padding.Horizontal);description.MaximumSize=new(width,0);};
        void FitMessage()=>message.MaximumSize=new(Math.Max(100,operationRow.ClientSize.Width-(cancel.Visible?cancel.Width:0)-message.Margin.Horizontal),0);
        operationRow.SizeChanged+=(_,_)=>FitMessage();
        cancel.VisibleChanged+=(_,_)=>FitMessage();
        static UiText.Value CategoryText(string category)=>UiText.Message(category=="painting"?"gallery.painting":"gallery.calligraphy");
        CancellationTokenSource? query=null;
        void RefreshStatus() {
            import.Enabled=browse.Enabled=collection.Enabled=quality.Enabled=!_busy;check.Enabled=!_busy&&query==null&&!GalleryPreferences.Full;
            foreach(string category in currentLabels.Keys) {
                var hd=GalleryHdPack.Installed(category);var installed=GalleryPack.Installed(category);
                bool missingHd=GalleryPreferences.High&&installed is not null&&hd is null;
                if(missingHd)UiText.SetText(hdLabels[category],"gallery.no_hd");else UiText.SetRawText(hdLabels[category],"");
                hdLabels[category].Visible=missingHd;_service.DisplayArt.TryGetValue(category,out var release);
                int? displayedWorks=installed is null?null:installed.Collection=="full"&&!GalleryPreferences.Full?GalleryPack.AnnualCount(category,installed):installed.Works;
                if(installed is null)UiText.SetText(currentLabels[category],"gallery.not_installed");
                else {
                    var edition=UiText.Message(GalleryPreferences.High&&hd is not null?"gallery.hd_edition":"gallery.standard_edition");
                    var version=GalleryPreferences.High&&hd is not null?hd.Edition:installed.Version;
                    UiText.SetText(currentLabels[category],displayedWorks is int count?UiText.Message("gallery.edition_count",edition,version,count):UiText.Message("gallery.edition_version",edition,version));
                }
                if(installed is not null&&installed.Collection!="full"&&GalleryPreferences.Full){UiText.SetText(currentLabels[category],"gallery.full_missing");UiText.SetRawText(hdLabels[category],"");hdLabels[category].Visible=false;}
                var blocked=GalleryUpdateCatalog.BlockReason(installed,release);
                if(GalleryPreferences.Full&&installed?.Collection!="full")UiText.SetText(latestLabels[category],"gallery.full_required");else UiText.SetRawText(latestLabels[category],"");
                latestLabels[category].Visible=latestLabels[category].Text.Length>0;
                string key=blocked switch{GalleryUpdateBlock.Current=>"gallery.current",GalleryUpdateBlock.LocalNewer=>"gallery.local_newer",GalleryUpdateBlock.NoRelease=>"gallery.unchecked",GalleryUpdateBlock.InvalidRelease=>"gallery.invalid_release",_=>installed is null?"gallery.available":"gallery.update_available"};
                if(GalleryPreferences.Full)key=installed?.Collection=="full"?"gallery.installed":"gallery.pending";
                else if(GalleryPreferences.High&&hd is not null)key="gallery.installed";
                UiText.SetText(statusLabels[category],key);
                statusLabels[category].ForeColor=blocked==GalleryUpdateBlock.None?Color.FromArgb(34,109,215):Color.FromArgb(88,101,119);
                latestLabels[category].ForeColor=Color.FromArgb(88,101,119);
                UiText.SetText(updateButtons[category],installed is null?"gallery.download":"gallery.upgrade");
                updateButtons[category].Visible=!GalleryPreferences.Full&&installed?.Collection!="full"&&blocked is not (GalleryUpdateBlock.Current or GalleryUpdateBlock.LocalNewer);
                updateButtons[category].Enabled=!_busy&&query==null&&_service.Verified&&blocked==GalleryUpdateBlock.None;
            }
        }
        UiText.Value? messageValue=null;
        void Message(UiText.Value value){messageValue=value;UiText.SetText(message,value);}
        void RawMessage(string value){messageValue=null;UiText.SetRawText(message,value);}
        bool updatingChoices=false;
        void ChangeChoice() {
            if(updatingChoices||_busy)return;
            try {
                GalleryPreferences.Set(collection.SelectedIndex==1,quality.SelectedIndex==1);
                if(GalleryPreferences.High&&new[]{"painting","calligraphy"}.Any(c=>GalleryPack.Installed(c) is not null&&GalleryHdPack.Installed(c) is null))Message(UiText.Message("gallery.hd_fallback"));else RawMessage("");
                RefreshStatus();
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
                updatingChoices=true;collection.SelectedIndex=GalleryPreferences.Full?1:0;quality.SelectedIndex=GalleryPreferences.High?1:0;updatingChoices=false;
                Message(UiText.Message("gallery.choice_failed",ex.Message));
            }
        }
        collection.SelectedIndexChanged+=(_,_)=>ChangeChoice();quality.SelectedIndexChanged+=(_,_)=>ChangeChoice();
        void StartOperation(bool installing) {
            query?.Cancel();IsInstalling=installing;
            OperationError=null;
            _busy=true;_operation=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);cancel.Visible=true;cancel.Enabled=true;
            progress.Visible=installing;progress.Value=0;RefreshStatus();
        }
        GalleryInstallProgress InstallProgress(int start=0) {
            var owner=_operation;
            IProgress<GalleryInstallStep> ui=new Progress<GalleryInstallStep>(step=>{
                if(IsDisposed||_operation!=owner||!IsInstalling)return;
                int value=start+(1000-start)*step.Permille/1000;
                // Native forward animation can lag well behind the stage label.
                // A one-unit reverse step positions the bar immediately.
                if(value<progress.Maximum)progress.Value=value+1;
                progress.Value=value;
                if(step.Committed)cancel.Visible=false;
                Message(UiText.Message(step.Stage,value/10));
            });
            return new GalleryInstallProgress(ui.Report);
        }
        void EndOperation() {
            _operation?.Dispose();_operation=null;_busy=false;IsInstalling=false;
            if(!IsDisposed){cancel.Visible=false;progress.Visible=false;RefreshStatus();}
        }
        void ShowCatalogStatus() {
            if(_service.Error is {} error)Message(UiText.Message("gallery.check_failed",error));
            else if(_service.CheckedAt is {} checkedAt)Message(UiText.Message("gallery.checked_time",checkedAt.ToLocalTime().ToString("MM-dd HH:mm")));
        }
        async Task CheckAsync() {
            if(_busy||query!=null||GalleryPreferences.Full)return;
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            query=pending;OperationError=null;cancel.Enabled=cancel.Visible=true;RefreshStatus();
            UiText.SetText(message,"gallery.checking");
            try {
                await _service.CheckAsync(pending.Token);
                if(!IsDisposed&&!_busy)ShowCatalogStatus();
            }catch(OperationCanceledException) when(pending.IsCancellationRequested){
                if(!IsDisposed&&!_busy)UiText.SetText(message,"gallery.cancelled");
            }catch(Exception ex){OperationError=ex;if(!IsDisposed&&!_busy)Message(UiText.Message("gallery.check_failed",ex.Message));}
            finally{query=null;if(!IsDisposed&&!_busy){cancel.Visible=false;RefreshStatus();}}
        }
        void OnCatalog(){if(!IsDisposed&&!_busy&&query==null){RefreshStatus();ShowCatalogStatus();}}
        _service.Changed+=OnCatalog;
        Disposed+=(_,_)=>_service.Changed-=OnCatalog;
        check.Click+=async(_,_)=>await CheckAsync();
        foreach(var (category,button) in updateButtons)button.Click+=async(_,_)=>{
            if(_busy||query!=null||!_service.Verified||!_service.Galleries.TryGetValue(category,out var release)||GalleryUpdateCatalog.Blocked(GalleryPack.Installed(category),release) is not null)return;
            StartOperation(true);var token=_operation!.Token;bool importing=false;int shown=-1;
            Message(UiText.Message("gallery.downloading",CategoryText(category),release.Version));
            PreparedGalleryUpdate? prepared=null;bool installed=false;
            try {
                prepared=await _service.DownloadGalleryAsync(release,new Progress<int>(v=>{if(!IsDisposed&&!importing&&v!=shown){shown=v;progress.Value=Math.Clamp(v*7,0,700);Message(UiText.Message("gallery.download_progress",CategoryText(category),release.Version,progress.Value/10));}}),token);
                token.ThrowIfCancellationRequested();importing=true;progress.Value=700;
                if(GalleryUpdateCatalog.Blocked(GalleryPack.Installed(category),release) is {} reason)throw new InvalidOperationException(reason);
                UiText.SetText(message,"gallery.verifying");
                var updates=InstallProgress(700);
                var result=await Task.Run(()=>{
                    if(!FirmwareFlasher.MatchesHash(prepared.File,prepared.Sha256))throw new InvalidDataException(UiText.Get("gallery.file_changed"));
                    return GalleryPack.Install(prepared.File,progress:updates,cancellation:token,expected:release,expectedCollection:"annual");
                },token);
                installed=true;
                if(!IsDisposed)Message(UiText.Message("gallery.updated",CategoryText(category),result.Version,result.Works,result.SchemaVersion==2?UiText.Message("gallery.guides_updated"):""));
            }catch(OperationCanceledException){if(!IsDisposed)UiText.SetText(message,"gallery.cancelled");}
            catch(Exception ex){OperationError=ex;if(!IsDisposed)Message(UiText.Message("gallery.update_failed",ex.Message));}
            finally {
                if(prepared is not null&&installed) {
                    try{await Task.Run(()=>UpdateService.ClearGalleryDownload(prepared));}
                    catch(Exception ex){if(!IsDisposed)Message(UiText.Message("gallery.cleanup",(object?)messageValue??message.Text,ex.Message));}
                }
                EndOperation();
            }
        };
        cancel.Click+=(_,_)=>{cancel.Enabled=false;(_operation??query)?.Cancel();};
        browse.Click+=(_,_)=>{using var form=new GalleryBrowserForm();form.ShowDialog(this);};
        site.Click+=(_,_)=>{try{openUrl("https://github.com/yaoyouzhong/AI-bot/blob/main/DOWNLOADS.md");}catch(Exception ex){RawMessage(ex.Message);}};
        open.Click+=(_,_)=>{try{Directory.CreateDirectory(GalleryPack.Root);Process.Start(new ProcessStartInfo(GalleryPack.Root){UseShellExecute=true});}catch(Exception ex){RawMessage(ex.Message);}};
        import.Click+=async(_,_)=>{
            if(_busy)return;
            using var select=new OpenFileDialog{Title=UiText.Get("gallery.select_package"),Filter=UiText.Get("gallery.package_filter"),CheckFileExists=true};
            string? selected=selectPackage is null?(select.ShowDialog(this)==DialogResult.OK?select.FileName:null):selectPackage();if(selected is null)return;
            StartOperation(true);UiText.SetText(message,"gallery.check_package");
            try{
                var updates=InstallProgress();
                UiText.Value summary=await Task.Run(()=>{
                    bool standard;using(var zip=System.IO.Compression.ZipFile.OpenRead(selected))standard=zip.GetEntry("PACK.json") is not null;
                    if(standard){var result=GalleryPack.Install(selected,progress:updates,cancellation:_operation!.Token);return UiText.Message("gallery.standard_installed",CategoryText(result.Category),result.Works);}
                    var hd=GalleryHdPack.Install(selected,progress:updates,cancellation:_operation!.Token);return UiText.Message("gallery.hd_installed",CategoryText(hd.Category),hd.Edition);
                },_operation!.Token);
                if(!IsDisposed)Message(summary);
            }catch(OperationCanceledException){if(!IsDisposed)UiText.SetText(message,"gallery.install_cancelled");}
            catch(Exception ex){OperationError=ex;if(!IsDisposed)Message(UiText.Message("gallery.install_failed",ex.Message));}
            finally{EndOperation();}
        };
        tools.Height=operationRow.Height=1;
        SettingsWindow.AddTitleKey(root,"gallery.manager");
        Shown+=async(_,_)=>{
            if(_service.IsCheckDue(UpdateCheckTrigger.Foreground))await CheckAsync();
            else if(!GalleryPreferences.Full)ShowCatalogStatus();
        };
        FormClosing+=(_,_)=>_stop.Cancel();RefreshStatus();SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,viewport,()=>root.Height+LogicalToDeviceUnits(20));
    }
    protected override void Dispose(bool disposing){if(disposing&&!_disposed){_disposed=true;_stop.Cancel();_stop.Dispose();_moreMenu.Dispose();if(_ownsService)_service.Dispose();}base.Dispose(disposing);}
}
