namespace AIBotBridge;
internal static class Tab5TaskPins
{
    private static readonly object Gate=new();
    private static string[]? _cache;
    internal static string? Error {get;private set;}
    internal static string[] Load() {
        lock(Gate){if(_cache is not null)return _cache.ToArray();
            try{var pins=UserPreferenceFile.Read<string[]>("tab5-task-pins.json")??[];Validate(pins);_cache=pins;Error=null;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException){Error="常用任务配置未能读取："+ex.Message;_cache=[];}
            return _cache.ToArray();}
    }
    internal static void Validate(string[] pins){if(pins.Length>32||pins.Any(id=>!Guid.TryParseExact(id,"D",out _))||pins.Distinct(StringComparer.Ordinal).Count()!=pins.Length)throw new InvalidOperationException("常用任务最多 32 项，且任务标识不能重复。");}
    internal static void Save(string[] pins){Validate(pins);lock(Gate){UserPreferenceFile.Write("tab5-task-pins.json",pins);_cache=pins.ToArray();Error=null;}}
    internal static IEnumerable<Tab5CodexTask> Rank(IReadOnlyList<Tab5CodexTask> catalog,string? overview,string? viewed,HashSet<string> ready) {
        var pins=Load().ToHashSet();var essentials=catalog.GroupBy(t=>t.ProjectId).Select(g=>g.First().Id).ToHashSet();
        var recent=catalog.OrderByDescending(t=>t.UpdatedAt).Take(5).Select(t=>t.Id).ToHashSet();
        return catalog.OrderByDescending(t=>t.Id==overview).ThenByDescending(t=>t.Id==viewed)
            .ThenByDescending(t=>recent.Contains(t.Id))
            .ThenByDescending(t=>pins.Contains(t.Id)).ThenByDescending(t=>essentials.Contains(t.Id)).ThenByDescending(t=>ready.Contains(t.Id))
            .Select(t => {
                bool pinned = pins.Contains(t.Id);
                return t.Pinned == pinned ? t : t with { Pinned = pinned };
            });
    }
    internal static Tab5CodexTask[] ForDisplay(Tab5CodexTask[] ranked, int limit) =>
        ranked.Take(limit).OrderByDescending(t => t.Pinned).ToArray();
}
internal sealed class Tab5TaskPinsForm : Form
{
    private readonly DataGridView _list=new();
    internal string EditFingerprint=>string.Join("|",_list.Rows.Cast<DataGridViewRow>().Where(r=>r.Cells[0].Value is true).Select(r=>(string)r.Tag!));
    internal Tab5TaskPinsForm(IReadOnlyList<Tab5CodexTask>? catalog=null) {
        UiText.SetText(this,"pins.window");Font=SettingsWindow.BodyFont();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new(96,96);
        ClientSize=new(680,540);MinimumSize=new(540,440);
        var tasks=catalog??Tab5CodexCatalog.Recent();var pins=Tab5TaskPins.Load().ToHashSet();
        var visible=tasks.Select(t=>t.Id).ToHashSet();var retained=pins.Where(id=>!visible.Contains(id)).ToArray();
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=3};
        layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.AutoSize));layout.ColumnStyles.Add(new(SizeType.Percent,100));Controls.Add(layout);
        var hint=new Label{AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Margin=new(0,0,0,12)};if(Tab5TaskPins.Error is {} error)hint.Text=error;else UiText.SetText(hint,tasks.Count==0?"pins.none_available":"pins.selection_note");layout.Controls.Add(hint,0,0);
        _list.Name="task-pin-list";_list.Dock=DockStyle.Fill;_list.Margin=Padding.Empty;
        _list.AllowUserToAddRows=_list.AllowUserToDeleteRows=_list.AllowUserToResizeRows=false;
        _list.RowHeadersVisible=false;_list.ScrollBars=ScrollBars.Vertical;_list.MultiSelect=false;
        _list.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        _list.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;
        _list.DefaultCellStyle.WrapMode=DataGridViewTriState.True;_list.DefaultCellStyle.Padding=new Padding(6,3,6,3);
        _list.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleLeft;
        _list.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _list.Columns.Add(new DataGridViewCheckBoxColumn{Name="pinned",HeaderText="",Width=36,FlatStyle=FlatStyle.Flat,DefaultCellStyle=new DataGridViewCellStyle{Padding=Padding.Empty,Alignment=DataGridViewContentAlignment.MiddleCenter},AutoSizeMode=DataGridViewAutoSizeColumnMode.None,Resizable=DataGridViewTriState.False});
        _list.Columns.Add(new DataGridViewTextBoxColumn{Name="project",HeaderText="项目",ReadOnly=true,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=25,MinimumWidth=90});
        _list.Columns.Add(new DataGridViewTextBoxColumn{Name="task",HeaderText="任务",ReadOnly=true,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=75,MinimumWidth=160});
        UiText.Bind(_list.Columns[1],target=>target.HeaderText=UiText.Get("common.project"));UiText.Bind(_list.Columns[2],target=>target.HeaderText=UiText.Get("common.task"));
        foreach(DataGridViewColumn column in _list.Columns)column.SortMode=DataGridViewColumnSortMode.NotSortable;
        foreach(var task in tasks){int index=_list.Rows.Add(pins.Contains(task.Id),task.Folder,task.Title);_list.Rows[index].Tag=task.Id;_list.Rows[index].Cells[2].ToolTipText=task.Title;}
        layout.Controls.Add(_list,0,1);
        var footer=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,Margin=new(0,10,0,0)};
        footer.ColumnStyles.Add(new(SizeType.Percent,100));footer.ColumnStyles.Add(new(SizeType.AutoSize));
        var count=new Label{AutoSize=true,Anchor=AnchorStyles.Left,ForeColor=SettingsWindow.Muted,Margin=Padding.Empty};footer.Controls.Add(count,0,0);
        void UpdateCount(){int total=retained.Length+_list.Rows.Cast<DataGridViewRow>().Count(r=>r.Cells[0].Value is true);UiText.SetText(count,"pins.count",total);}
        _list.CurrentCellDirtyStateChanged+=(_,_)=>{if(_list.IsCurrentCellDirty)_list.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        _list.CellValueChanged+=(_,_)=>UpdateCount();UpdateCount();
        var actions=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty};
        var save=UiText.Localize(new Button{Text=UiText.Get("common.save"),Margin=new(0,0,8,0)},"common.save");var cancel=UiText.Localize(new Button{Text=UiText.Get("common.cancel"),DialogResult=DialogResult.Cancel,CausesValidation=false,Margin=Padding.Empty},"common.cancel");
        SettingsWindow.StyleButton(save,true);SettingsWindow.StyleButton(cancel);actions.Controls.AddRange([save,cancel]);footer.Controls.Add(actions,1,0);layout.Controls.Add(footer,0,2);
        cancel.Click+=(_,_)=>Close();CancelButton=cancel;
        save.Click+=(_,_)=>{try{_list.EndEdit();var selected=retained.Concat(_list.Rows.Cast<DataGridViewRow>().Where(r=>r.Cells[0].Value is true).Select(r=>(string)r.Tag!)).ToArray();Tab5TaskPins.Save(selected);DialogResult=DialogResult.OK;Close();}catch(Exception ex){MessageBox.Show(this,ex.Message,UiText.Get("common.save_failed"));}};
        SettingsWindow.AddTitle(layout,UiText.Get("pins.title"));UiText.Bind(layout.Controls.OfType<Label>().Single(c=>c.Name=="page-title"),target=>target.Text=UiText.Get("pins.title"));SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,_list,()=>_list.ColumnHeadersHeight+_list.Rows.GetRowsHeight(DataGridViewElementStates.Visible)+4);UnsavedChanges.Track(this);
    }
}
