namespace AIBotBridge;

internal sealed class PetGalleryForm : Form
{
    private readonly TextBox _search = new() { Dock = DockStyle.Fill };
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly PictureBox _preview = new() { BackColor = Color.Black, SizeMode = PictureBoxSizeMode.CenterImage, Dock = DockStyle.Fill };
    private readonly ComboBox _owner = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly UiTextComboBox _motion = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button _apply = UiText.Localize(new Button() { Text = "", Dock = DockStyle.Fill, Enabled = false },"petgallery.apply");
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _selection;
    private GalleryPet[] _pets = [];
    private GalleryPet? _sheetPet;
    private GallerySheet? _sheet;
    private PetAnimation? _animation;
    private readonly Action<string> _selectPage;
    private long _started;
    private int _generation;
    private bool _resourcesDisposed;

    internal PetGalleryForm(Action<string> selectPage, bool load = true)
    {
        SuspendLayout();
        _selectPage = selectPage;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        UiText.SetText(this,"petgallery.animation");
        Font = SettingsWindow.BodyFont();
        ClientSize = new Size(480,540); MinimumSize = new Size(440,480);
        StartPosition = FormStartPosition.CenterScreen;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 6 };
        foreach (var style in new[] { new RowStyle(SizeType.Absolute,34), new RowStyle(SizeType.Percent,100), new RowStyle(SizeType.Absolute,150), new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.AutoSize) }) layout.RowStyles.Add(style);
        layout.Controls.Add(_search,0,0); layout.Controls.Add(_list,0,1); layout.Controls.Add(_preview,0,2);
        var controls = new TableLayoutPanel { AutoSize=true, Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        controls.ColumnStyles.Add(new(SizeType.Percent,30)); controls.ColumnStyles.Add(new(SizeType.Percent,40)); controls.ColumnStyles.Add(new(SizeType.AutoSize));
        SettingsWindow.StyleButton(_apply,true);_apply.Dock=DockStyle.None;_apply.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        controls.Controls.Add(_owner,0,0); controls.Controls.Add(_motion,1,0); controls.Controls.Add(_apply,2,0);
        layout.Controls.Add(controls,0,3); layout.Controls.Add(_status,0,4);
        layout.Controls.Add(UiText.Localize(new Label { Text = "", AutoSize=true, Dock = DockStyle.Fill, ForeColor = SystemColors.GrayText },"petgallery.source"),0,5);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        _status.AutoSize=true;_status.MinimumSize=new Size(0,30);Controls.Add(layout);
        UiText.BindPlaceholder(_search,"petgallery.search");_owner.Items.AddRange(["Claude", "Codex"]); _owner.SelectedIndex = 0;
        _motion.DropDownWidth = 240;
        _motion.Format += (_, e) => { if (e.ListItem is GalleryMotion m) e.Value = UiText.Get("petgallery.motion."+m.Row); };
        _motion.FormattingEnabled = true;UiText.Bind(_motion,t=>t.Relabel(),"options");
        _motion.Items.AddRange(PetGalleryService.Motions.Cast<object>().ToArray()); _motion.SelectedIndex = 7;
        _search.TextChanged += (_,_) => Filter();
        _list.SelectedIndexChanged += async (_,_) => await SelectAsync();
        _owner.SelectedIndexChanged += async (_,_) => await SelectAsync();
        _motion.SelectedIndexChanged += async (_,_) => await SelectAsync();
        _apply.Click += (_,_) => Apply();
        _timer.Tick += (_,_) => PaintFrame(); _timer.Start();
        if (load) Shown += async (_,_) => await LoadAsync();
        SettingsWindow.AddTitleKey(layout,"petgallery.assets");SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }
    private string SelectedOwner => _owner.SelectedIndex == 0 ? "claude" : "codex";
    private async Task LoadAsync()
    {
        UiText.SetText(_status,"petgallery.loading");
        try
        {
            var result = await PetGalleryService.Load(_lifetime.Token);
            if (IsDisposed) return;
            _pets = result.Pets; Filter();
            UiText.SetText(_status,result.Cached?"petgallery.cached_count":"petgallery.count",_pets.Length);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (!IsDisposed && !_lifetime.IsCancellationRequested) UiText.SetText(_status,"petgallery.list_failed",ex.Message); }
    }
    private void Filter()
    {
        _list.BeginUpdate(); _list.Items.Clear();
        _list.Items.AddRange(_pets.Where(p => p.Name.Contains(_search.Text.Trim(), StringComparison.OrdinalIgnoreCase) || p.Slug.Contains(_search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray());
        _list.EndUpdate();
    }
    private async Task SelectAsync()
    {
        int generation = ++_generation;
        _selection?.Cancel(); _selection?.Dispose();
        _selection = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _selection.Token;
        _apply.Enabled = false; _animation = null;
        var previous = _preview.Image; _preview.Image = null; previous?.Dispose();
        if (_list.SelectedItem is not GalleryPet pet || _motion.SelectedItem is not GalleryMotion motion) return;
        var owner = SelectedOwner;
        UiText.SetText(_status,"petgallery.loading_animation");
        try
        {
            var sheet = _sheetPet == pet && _sheet is not null ? _sheet : await PetGalleryService.LoadSheet(pet, token);
            if (IsDisposed || generation != _generation) return;
            _sheet = sheet; _sheetPet = pet;
            _animation = PetGalleryService.Animate(sheet, motion, owner);
            _started = Environment.TickCount64;
            _apply.Enabled = true; PaintFrame();
            UiText.SetText(_status,"petgallery.selection",pet.Name,UiText.Message("petgallery.motion."+motion.Row),owner);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { if (!IsDisposed && generation == _generation && !token.IsCancellationRequested) UiText.SetText(_status,"petgallery.preview_failed",ex.Message); }
    }
    private void PaintFrame()
    {
        if (_animation is null) return;
        var old = _preview.Image; _preview.Image = _animation.BitmapAt(Environment.TickCount64 - _started); old?.Dispose();
    }
    private void Apply()
    {
        if (_animation is null || !_apply.Enabled) return;
        try
        {
            PetAnimationStore.Shared.Select(SelectedOwner, _animation);
            _selectPage(SelectedOwner);
            UiText.SetText(_status,"petgallery.saved_windows",SelectedOwner);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { UiText.SetText(_status,"petgallery.save_failed",ex.Message); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_resourcesDisposed)
        {
            _resourcesDisposed = true;
            _lifetime.Cancel(); _selection?.Cancel(); _selection?.Dispose();
            _lifetime.Dispose(); _timer.Dispose(); _preview.Image?.Dispose(); _preview.Image = null;
        }
        base.Dispose(disposing);
    }
}
