using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

internal sealed class DeviceDataForm : Form
{
    internal DeviceDataForm(DeviceRegistryStore store,string id,Func<string,ProviderConfigurationStatus>? configuration=null)
    {
        var device=store.Snapshot.Devices.Single(d=>d.Id==id);
        var legacyGoogle=QuotaProviderSelection.LegacyGoogleChoice(BridgeSettings.Load());
        var choices=QuotaProviderSelection.Overrides(device,legacyGoogle);
        var states=DeviceRegistryStore.ProviderIds.ToDictionary(id=>id,id=>configuration?.Invoke(id)??ProviderConfigurationStatus.Unconfirmed);
        var changed=new HashSet<string>(StringComparer.Ordinal);
        SuspendLayout();
        UiText.SetText(this,"data.window",device.Name);
        Font=SettingsWindow.BodyFont();AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new(650,660);MinimumSize=new(560,480);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.White;MinimizeBox=false;MaximizeBox=false;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(24),Margin=Padding.Empty};
        root.ColumnStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Margin=Padding.Empty};
        root.Controls.Add(body,0,0);
        Label Note(string text)=>new(){Text=text,AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(0,0,0,8)};
        Label Heading(string text)=>new(){Text=text,AutoSize=true,Font=SettingsWindow.SectionFont(),Margin=new Padding(0,6,0,6)};
        body.Controls.Add(UiText.Localize(Heading(UiText.Get("data.collection")),"data.collection"));
        var sourceGrid=new TableLayoutPanel{AutoSize=true,ColumnCount=3,RowCount=2,Margin=new Padding(0,0,0,10)};
        for(int column=0;column<3;column++)sourceGrid.ColumnStyles.Add(new(SizeType.Percent,100F/3));
        for(int row=0;row<2;row++)sourceGrid.RowStyles.Add(new(SizeType.AutoSize));
        var sources=new Dictionary<string,CheckBox>();
        string[] labels=["data.sessions","data.quotas","data.weather","data.stocks","data.music","data.system"];
        for(int i=0;i<DeviceRegistryStore.SourceIds.Length;i++) {
            string key=DeviceRegistryStore.SourceIds[i];
            var check=UiText.Localize(new CheckBox{Text=UiText.Get(labels[i]),Name="source-"+key,AutoSize=true,Checked=device.Sources.Contains(key),Margin=new Padding(0,4,8,4)},labels[i]);
            sources.Add(key,check);sourceGrid.Controls.Add(check,i%3,i/3);
        }
        bool arrangingSources=false;
        void FitSourceColumns() {
            if(arrangingSources||sourceGrid.IsDisposed)return;
            int wanted=sources.Values.Max(check=>check.GetPreferredSize(Size.Empty).Width+check.Margin.Horizontal)+8;
            int columns=Math.Clamp(Math.Max(1,sourceGrid.ClientSize.Width)/Math.Max(1,wanted),1,3);
            if(columns==sourceGrid.ColumnCount)return;
            arrangingSources=true;sourceGrid.SuspendLayout();
            try {
                int rows=(sources.Count+columns-1)/columns;
                sourceGrid.ColumnCount=Math.Max(sourceGrid.ColumnCount,columns);sourceGrid.RowCount=Math.Max(sourceGrid.RowCount,rows);
                for(int i=0;i<DeviceRegistryStore.SourceIds.Length;i++)sourceGrid.SetCellPosition(sources[DeviceRegistryStore.SourceIds[i]],new(i%columns,i/columns));
                sourceGrid.ColumnCount=columns;sourceGrid.RowCount=rows;
                sourceGrid.ColumnStyles.Clear();sourceGrid.RowStyles.Clear();
                for(int column=0;column<columns;column++)sourceGrid.ColumnStyles.Add(new(SizeType.Percent,100F/columns));
                for(int row=0;row<sourceGrid.RowCount;row++)sourceGrid.RowStyles.Add(new(SizeType.AutoSize));
            }finally{sourceGrid.ResumeLayout(true);arrangingSources=false;}
        }
        sourceGrid.SizeChanged+=(_,_)=>FitSourceColumns();
        foreach(var check in sources.Values){check.TextChanged+=(_,_)=>FitSourceColumns();check.FontChanged+=(_,_)=>FitSourceColumns();}
        body.Controls.Add(sourceGrid);body.Controls.Add(UiText.Localize(Heading(UiText.Get("data.providers")),"data.providers"));
        var relation=Note("");relation.Name="quota-relation";body.Controls.Add(relation);
        var models=new TableLayoutPanel{AutoSize=true,ColumnCount=3,RowCount=12,Margin=Padding.Empty,Name="provider-options"};
        models.ColumnStyles.Add(new(SizeType.Percent,36));models.ColumnStyles.Add(new(SizeType.Percent,25));models.ColumnStyles.Add(new(SizeType.Percent,39));
        Label Cell(string text,bool heading=false)=>new(){Text=text,AutoSize=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,
            ForeColor=heading?Color.DimGray:Color.FromArgb(45,55,69),Margin=Padding.Empty,Padding=new Padding(8,5,4,5),
            BackColor=heading?Color.FromArgb(240,244,248):Color.Transparent};
        models.RowStyles.Add(new(SizeType.AutoSize));
        models.Controls.Add(UiText.Localize(Cell(UiText.Get("data.model_platform"),true),"data.model_platform"),0,0);models.Controls.Add(UiText.Localize(Cell(UiText.Get("data.english_name"),true),"data.english_name"),1,0);var configurationHeader=Cell("",true);UiText.Bind(configurationHeader,target=>target.Text=UiText.Get("data.collection")+" / "+UiText.Get("data.configuration_status"));models.Controls.Add(configurationHeader,2,0);
        var providers=new Dictionary<string,CheckBox>();
        (string Id,string Chinese,string English,string Quota)[] entries=[
            ("qwen","通义千问","Qwen","data.package_quota"),
            ("kimi","月之暗面","Kimi","data.package_quota"),
            ("minimax","稀宇科技","MiniMax","data.package_quota"),
            ("deepseek","深度求索","DeepSeek","data.balance"),
            ("zhipu","智谱","GLM","data.balance"),
            ("stepfun","阶跃星辰","StepFun","data.balance"),
            ("baidu","百度千帆","Qianfan","data.package_remaining"),
            ("xiaomi","小米","MiMo","data.package_quota"),
            ("codex","OpenAI","Codex","data.package_quota"),
            ("claude","Anthropic","Claude","data.package_quota"),
            ("antigravity","Google","Gemini / Antigravity","data.package_quota")];
        int index=1;
        foreach(string providerId in ProviderConfigurationPresentation.OrderedIds(entries.Select(e=>e.Id),states)) {
            var entry=entries.Single(e=>e.Id==providerId);
            var state=states[providerId];
            models.RowStyles.Add(new(SizeType.AutoSize));
            var check=new CheckBox{Text=entry.Chinese,Name="provider-"+entry.Id,AccessibleName=entry.Chinese+" "+entry.English,
                Checked=QuotaProviderSelection.Checked(device,entry.Id,legacyGoogle,state),AutoSize=true,Dock=DockStyle.Fill,Margin=new Padding(8,4,4,4)};
            var english=Cell(entry.English);var detail=Cell("");
            detail.Name="configuration-"+entry.Id;
            UiText.Bind(detail,target=>target.Text=UiText.Get(entry.Quota)+"\n"+UiText.Get(ProviderConfigurationPresentation.TextKey(state)));
            detail.ForeColor=state==ProviderConfigurationStatus.ConfiguredUnavailable?Color.FromArgb(120,53,15):ProviderConfigurationPresentation.IsConfigured(state)?Color.FromArgb(20,83,45):Color.DimGray;
            check.CheckedChanged+=(_,_)=>{choices[entry.Id]=check.Checked;changed.Add(entry.Id);};

            providers.Add(entry.Id,check);models.Controls.Add(check,0,index);models.Controls.Add(english,1,index);models.Controls.Add(detail,2,index);
            // English names and descriptions toggle the same checkbox as the Chinese name.
            english.Click+=(_,_)=>{if(check.Enabled)check.Checked=!check.Checked;};detail.Click+=(_,_)=>{if(check.Enabled)check.Checked=!check.Checked;};
            index++;
        }
        bool fittingModels=false;
        void FitModelCells(){
            if(fittingModels||models.IsDisposed||models.ClientSize.Width<=100)return;
            var widths=models.GetColumnWidths();
            if(widths.Length!=3||widths.Any(w=>w<=0))return;
            fittingModels=true;
            try{
                foreach(Control c in models.Controls){
                    int width=Math.Max(1,widths[models.GetColumn(c)]-c.Margin.Horizontal);
                    if(c.MaximumSize.Width!=width)c.MaximumSize=new Size(width,0);
                }
            }finally{fittingModels=false;}
        }
        models.SizeChanged+=(_,_)=>FitModelCells();models.Layout+=(_,_)=>FitModelCells();
        body.Controls.Add(models);
        if(device.Kind==HardwareKind.Esp8266){var note=UiText.Localize(Note(UiText.Get("data.cycle_note")),"data.cycle_note");note.Margin=new Padding(0,8,0,0);body.Controls.Add(note);}
        void UpdateQuotaOptions() {
            models.Enabled=sources["quotas"].Checked;
            UiText.SetText(relation,models.Enabled?"data.quota_selection_note":"data.enable_quota");
        }
        sources["quotas"].CheckedChanged+=(_,_)=>UpdateQuotaOptions();UpdateQuotaOptions();
        var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,Margin=new Padding(0,12,0,0),Name="data-actions"};
        var cancel=DeviceCenterForm.ButtonKey("common.cancel",()=>{DialogResult=DialogResult.Cancel;Close();});cancel.Name="cancel-data";
        var save=DeviceCenterForm.ButtonKey("common.save",()=>{
            try {
                var current=store.Snapshot.Devices.Single(d=>d.Id==id);
                store.Update(current with {Sources=DeviceRegistryStore.SourceIds.Where(key=>sources[key].Checked).ToArray(),
                    QuotaProviderOverrides=changed.Count==0?current.QuotaProviderOverrides:MergeChoices(current,legacyGoogle,choices,changed)});
                DialogResult=DialogResult.OK;Close();
            }catch(Exception ex){MessageBox.Show(this,ex.Message,UiText.Get("data.unsaved"));}
        },true);save.Name="save-data";
        footer.Controls.Add(cancel);footer.Controls.Add(save);root.Controls.Add(footer,0,1);Controls.Add(root);
        SettingsWindow.AddTitle(root,UiText.Get("data.title"));UiText.Bind(root.Controls.OfType<Label>().Single(c=>c.Name=="page-title"),target=>target.Text=UiText.Get("data.title"));AcceptButton=save;CancelButton=cancel;SettingsWindow.FitFlow(body);RepairStaleHorizontalExtent(body);SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,body,()=>body.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom-body.AutoScrollPosition.Y).DefaultIfEmpty(0).Max()+body.Padding.Bottom);ResumeLayout(true);
    }
    // WinForms can retain the previous, wider flow-layout scroll extent after
    // FitFlow has already resized every child. Recalculate only when the real
    // bounds fit: never suppress an actual horizontal overflow or change size.
    private static void RepairStaleHorizontalExtent(FlowLayoutPanel body)
    {
        bool queued=false,repairing=false;
        int repairedWidth=-1;
        void QueueRepair()
        {
            if(queued||repairing||body.IsDisposed||!body.IsHandleCreated)return;
            queued=true;
            body.BeginInvoke((Action)(()=>{
                queued=false;
                if(body.IsDisposed||repairing)return;
                if(!body.HorizontalScroll.Visible){repairedWidth=-1;return;}
                if(repairedWidth==body.Width)return;
                int x=body.AutoScrollPosition.X;
                int available=body.ClientSize.Width-body.Padding.Right;
                if(body.Controls.Cast<Control>().Any(c=>c.Visible&&c.Right+c.Margin.Right-x>available))return;
                int y=Math.Max(0,-body.AutoScrollPosition.Y);
                repairedWidth=body.Width;repairing=true;
                try{
                    // Recompute the native virtual extent before restoring
                    // the prior vertical scroll; retain real vertical scrolling.
                    body.AutoScroll=false;body.PerformLayout();
                    body.AutoScroll=true;body.PerformLayout();
                    body.AutoScrollPosition=new Point(0,y);
                }finally{repairing=false;}
            }));
        }
        body.Layout+=(_,_)=>QueueRepair();
        body.SizeChanged+=(_,_)=>QueueRepair();
        body.HandleCreated+=(_,_)=>QueueRepair();
    }

    internal static Dictionary<string,bool> MergeChoices(RegisteredDevice current,bool? legacyGoogle,IReadOnlyDictionary<string,bool> choices,IEnumerable<string> changed)
    {
        var effective=QuotaProviderSelection.Overrides(current,legacyGoogle);
        foreach(var id in changed)effective[id]=choices[id];
        return effective;
    }
}
