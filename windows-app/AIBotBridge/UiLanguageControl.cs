namespace AIBotBridge;

internal sealed class UiLanguageControl : TableLayoutPanel
{
    private sealed record Choice(string Id, string Name);
    internal readonly ComboBox Selector = new() { Name = "ui-language-choice", DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
    internal readonly Label Receipt = new() { Name = "ui-language-receipt", AutoSize = true, Visible = false, ForeColor = Color.Firebrick, Margin = new Padding(0, 8, 0, 0) };
    private bool _syncing;
    internal UiLanguageControl(Func<string, (bool Saved, string Error)>? save = null, string? initial = null)
    {
        Name = "ui-language"; AutoSize = true; ColumnCount = 2; RowCount = 2;
        Padding = new Padding(16, 6, 16, 6); Margin = new Padding(0, 4, 0, 4); BackColor = Color.FromArgb(247, 249, 252);
        ColumnStyles.Add(new(SizeType.AutoSize)); ColumnStyles.Add(new(SizeType.Percent, 100));
        RowStyles.Add(new(SizeType.AutoSize)); RowStyles.Add(new(SizeType.AutoSize));
        var title = new Label { Text = UiText.Get("language.title"), AutoSize = true, Font = SettingsWindow.SectionFont(), Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 20, 0) };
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
        SizeChanged += (_, _) => { int width = Math.Max(1, ClientSize.Width - Padding.Horizontal); Receipt.MaximumSize = new(width, 0); Selector.Width = Math.Min(220, Math.Max(100, width - title.Width - title.Margin.Horizontal)); };
    }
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
