namespace AIBotBridge;

internal sealed class UiLanguageControl : FlowLayoutPanel
{
    private sealed record Choice(string Id, string Name);
    internal readonly ComboBox Selector = new() { Name = "ui-language-choice", DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    internal readonly Button SaveButton;
    internal readonly Label Receipt = new() { Name = "ui-language-receipt", AutoSize = true };
    internal UiLanguageControl(Func<string, (bool Saved, string Error)>? save = null, string? initial = null)
    {
        Name = "ui-language"; AutoSize = true; FlowDirection = FlowDirection.TopDown; WrapContents = false;
        Margin = new Padding(0, 12, 0, 16);
        var title = new Label { Text = UiText.Get("language.title"), AutoSize = true, Font = SettingsWindow.SectionFont() };
        var description = new Label { Text = UiText.Get("language.description"), AutoSize = true, ForeColor = SettingsWindow.Muted };
        Controls.Add(title); Controls.Add(description);
        UiText.Bind(title, label => label.Text = UiText.Get("language.title"));
        UiText.Bind(description, label => label.Text = UiText.Get("language.description"));
        Selector.DisplayMember = "Name";
        Selector.Items.AddRange([new Choice("zh-CN", "简体中文"), new Choice("en", "English")]);
        Selector.SelectedIndex = UiText.Normalize(initial ?? BridgeSettings.Load().Get(UiText.SettingKey)) == "en" ? 1 : 0;
        Controls.Add(Selector);
        SaveButton = new Button { Text = UiText.Get("language.save"), Name = "ui-language-save", AutoSize = true };
        SettingsWindow.StyleButton(SaveButton, true); Controls.Add(SaveButton); Controls.Add(Receipt);
        UiText.Bind(SaveButton, button => button.Text = UiText.Get("language.save"));
        SaveButton.Click += (_, _) => {
            var selected = (Choice)Selector.SelectedItem!;
            var result = save is not null ? save(selected.Id) : Persist(selected.Id);
            if (result.Saved) UiText.Apply(selected.Id);
            UiText.Bind(Receipt, label => label.Text = result.Saved ? UiText.Get("language.saved") : UiText.Get("language.save_failed") + (string.IsNullOrEmpty(result.Error) ? "" : " " + result.Error));
            Receipt.ForeColor = result.Saved ? Color.FromArgb(24, 123, 72) : Color.Firebrick;
        };
        SizeChanged += (_, _) => { int width = Math.Max(1, ClientSize.Width - Padding.Horizontal); description.MaximumSize = new(width, 0); Receipt.MaximumSize = new(width, 0); Selector.Width = Math.Min(260, width); };
    }
    internal static (bool Saved, string Error) Persist(string language)
    {
        bool saved = BridgeSettings.Load().SaveEditable(new Dictionary<string, string> { [UiText.SettingKey] = language }, out string error);
        return (saved, error);
    }
}
