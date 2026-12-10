namespace AIBotBridge;

internal sealed class UiLanguageControl : TableLayoutPanel
{
    private sealed record Choice(string Id, string Name);
    internal readonly ComboBox Selector = new() { Name = "ui-language-choice", DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
    internal readonly Label Receipt = new() { Name = "ui-language-receipt", AutoSize = true, Visible = false, ForeColor = Color.Firebrick, Margin = new Padding(0, 8, 0, 0) };
    private readonly Label _title;
    private bool _syncing;
    internal UiLanguageControl(Func<string, (bool Saved, string Error)>? save = null, string? initial = null)
    {
        Name = "ui-language"; AutoSize = true; ColumnCount = 2; RowCount = 2;
        Padding = new Padding(16, 6, 16, 6); Margin = new Padding(0, 4, 0, 4); BackColor = Color.FromArgb(247, 249, 252);
        ColumnStyles.Add(new(SizeType.Absolute)); ColumnStyles.Add(new(SizeType.Percent, 100));
        RowStyles.Add(new(SizeType.AutoSize)); RowStyles.Add(new(SizeType.AutoSize));
        var title = _title = new BridgeEdgeLabel { Name = "ui-language-title", Text = UiText.Get("language.title"), AutoSize = true, Font = SettingsWindow.SectionFont(), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        Controls.Add(title, 0, 0);
        UiText.Bind(title, label => label.Text = UiText.Get("language.title"));
        Selector.DisplayMember = "Name";
        Selector.Items.AddRange([new Choice("zh-CN", "简体中文"), new Choice("en", "English")]);
        SyncSelection(initial ?? BridgeSettings.Load().Get(UiText.SettingKey));
        Controls.Add(Selector, 1, 0); Controls.Add(Receipt, 0, 1); SetColumnSpan(Receipt, 2);
        Selector.SelectedIndexChanged += (_, _) => {
            if (_syncing || Selector.SelectedItem is not Choice selected) return;
            if (selected.Id == UiText.Language) { Receipt.Visible = false; return; }
            var result = save is not null ? save(selected.Id) : Persist(selected.Id);
            if (result.Saved) { Receipt.Visible = false; UiText.Apply(selected.Id); }
            else {
                SyncSelection(UiText.Language);
                UiText.Bind(Receipt, label => label.Text = UiText.Get("language.save_failed") + (string.IsNullOrEmpty(result.Error) ? "" : " " + result.Error));
                Receipt.Visible = true;
            }
        };
        UiText.Bind(this, control => { control.Selector.AccessibleName = UiText.Get("language.title"); control.SyncSelection(UiText.Language); });
        bool arranging = false;
        void Fit() {
            if (arranging || ClientSize.Width <= Padding.Horizontal) return;
            arranging = true; SuspendLayout();
            try {
                int width = ClientSize.Width - Padding.Horizontal;
                int preferredTitle = TextRenderer.MeasureText(title.Text,title.Font).Width+Math.Max(8,title.Font.Height/2);
                if (ColumnStyles[0].Width != preferredTitle) ColumnStyles[0].Width = preferredTitle;
                if (Receipt.MaximumSize.Width != width) Receipt.MaximumSize = new(width, 0);
                int preferredSelector = Math.Min(Math.Max(100, Selector.Font.Height * 8), Math.Max(1, width - preferredTitle));
                if (Selector.Width != preferredSelector) Selector.Width = preferredSelector;
            } finally { ResumeLayout(true); arranging = false; }
        }
        SizeChanged += (_, _) => Fit();
        FontChanged += (_, _) => Fit(); title.FontChanged += (_, _) => Fit(); title.TextChanged += (_, _) => Fit();
        Fit();
    }
    internal int PreferredInlineWidth=>TextRenderer.MeasureText(_title.Text,_title.Font).Width+
        Math.Max(8,_title.Font.Height/2)+Math.Max(100,Selector.Font.Height*8)+Padding.Horizontal;

    private void SyncSelection(string? language)
    {
        _syncing = true;
        try { Selector.SelectedIndex = UiText.Normalize(language) == "en" ? 1 : 0; }
        finally { _syncing = false; }
    }
    internal static (bool Saved, string Error) Persist(string language)
    {
        bool saved = BridgeSettings.Load().SaveEditable(new Dictionary<string, string> { [UiText.SettingKey] = language }, out string error);
        return (saved, error);
    }
}


// A native Label's default GDI text padding makes its visible ink begin
// several pixels to the right of the aligned checkbox and card boundary.
// Keep the native label's measured size and accessibility, but draw flush.
internal sealed class BridgeEdgeLabel : Label
{
    protected override void OnPaint(PaintEventArgs e) {
        TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,
            Enabled?ForeColor:SystemColors.GrayText,
            TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
    }
}

/// Global program preferences: language is anchored at the left, the
/// self-contained startup checkbox at the far right. Small widths or a long
/// startup receipt fall back to two full-width rows without clipping.
internal sealed class BridgePreferencesRow : TableLayoutPanel
{
    internal bool SideBySide { get; private set; }
    private bool _arranging;
    internal BridgePreferencesRow(UiLanguageControl language,StartupSettingControl startup) {
        Name="bridge-preferences";AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
        ColumnCount=2;RowCount=2;Margin=Padding.Empty;BackColor=Color.White;
        ColumnStyles.Add(new(SizeType.Percent,100));ColumnStyles.Add(new(SizeType.Absolute,0));
        RowStyles.Add(new(SizeType.AutoSize));RowStyles.Add(new(SizeType.AutoSize));
        language.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        startup.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        language.Margin=Padding.Empty;startup.Margin=Padding.Empty;
        Controls.Add(language,0,0);SetColumnSpan(language,2);
        Controls.Add(startup,0,1);SetColumnSpan(startup,2);
        void Fit() {
            if(_arranging||IsDisposed||ClientSize.Width<=0)return;
            int gap=Math.Max(16,Font.Height);
            int width=ClientSize.Width;
            int preferred=language.PreferredInlineWidth;
            bool inline=!startup.HasVisibleFeedback&&!language.Receipt.Visible&&width>=preferred+startup.PreferredInlineWidth+gap;
            int right=inline?Math.Min(width-preferred,Math.Max(startup.PreferredInlineWidth+gap,width*2/5)):0;
            var margin=inline?new Padding(gap,0,0,0):new Padding(0,Math.Max(8,Font.Height/2),0,0);
            if(inline==SideBySide&&ColumnStyles[1].Width==right&&startup.Margin==margin)return;
            _arranging=true;SuspendLayout();
            try {
                if(inline!=SideBySide) {
                    if(inline){SetColumnSpan(language,1);SetColumnSpan(startup,1);SetCellPosition(startup,new(1,0));}
                    else {SetCellPosition(startup,new(0,1));SetColumnSpan(startup,2);SetColumnSpan(language,2);}
                    SideBySide=inline;
                }
                ColumnStyles[1].Width=right;
                startup.Margin=margin;
            }finally{ResumeLayout(true);_arranging=false;}
        }
        SizeChanged+=(_,_)=>Fit();Layout+=(_,_)=>Fit();HandleCreated+=(_,_)=>Fit();VisibleChanged+=(_,_)=>Fit();
        Fit();
    }
}
