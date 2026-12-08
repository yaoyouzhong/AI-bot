namespace AIBotBridge;

internal sealed class DesktopUpgradeConfirmation(string currentVersion, string newVersion) : BridgeConfirmationDialog(
    UiText.Get("install.caption"), UiText.Get("install.heading"), $"{currentVersion}  ➜  {newVersion}",
    UiText.Get("install.message"), UiText.Get("install.now"), UiText.Get("install.later"),
    UiText.Format("install.versions",currentVersion,newVersion), captionKey:"install.caption",headingKey:"install.heading",messageKey:"install.message",primaryKey:"install.now",cancelKey:"install.later",
    accessibleKey:"install.versions",accessibleArguments:[currentVersion,newVersion]) { }

internal class BridgeConfirmationDialog : Form
{
    private readonly Icon _appIcon = AppIcon.Load();

    internal BridgeConfirmationDialog(string caption, string heading, string detail, string message,
        string primaryText, string cancelText, string accessibleDetail = "", string? settingsText = null,
        string? captionKey=null,string? headingKey=null,string? messageKey=null,string? primaryKey=null,string? cancelKey=null,
        string? accessibleKey=null,object?[]? accessibleArguments=null)
    {
        SuspendLayout();
        Text = caption;
        if(captionKey is not null)UiText.SetText(this,captionKey);
        Icon = _appIcon;
        Font = SettingsWindow.BodyFont();
        BackColor = Color.White;
        ForeColor = SettingsWindow.Ink;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        var layout = new TableLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            ColumnCount = 1, MinimumSize = new(340, 0), Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new(SizeType.AutoSize));
        var body = new TableLayoutPanel {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, ColumnCount = 1,
            Padding = new(22, 20, 22, 20), Margin = Padding.Empty
        };
        var title = new Label {
            Text = heading, AutoSize = true,
            Font = new Font(Font.FontFamily, 13, FontStyle.Bold), Margin = Padding.Empty
        };
        var version = new Label {
            Text = detail, AutoSize = true,
            ForeColor = SettingsWindow.Muted, Margin = new(0, 4, 0, 0),
            MaximumSize = new(316, 0),
            AccessibleName = accessibleDetail.Length == 0 ? detail : accessibleDetail
        };
        body.Controls.Add(title, 0, 0);
        body.Controls.Add(version, 0, 1);
        if(headingKey is not null)UiText.SetText(title,headingKey);
        if(accessibleKey is not null)UiText.Bind(version,target=>target.AccessibleName=UiText.Format(accessibleKey,accessibleArguments??[]),"accessibility");
        var description = new Label {
            Text = message, MaximumSize = new(316, 0),
            AutoSize = true, ForeColor = SettingsWindow.Ink, Margin = new(0, 14, 0, 0)
        };
        body.Controls.Add(description, 0, 2);
        if(messageKey is not null)UiText.SetText(description,messageKey);
        layout.Controls.Add(body, 0, 0);

        var footer = new TableLayoutPanel {
            AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, BackColor = SettingsWindow.Surface,
            Padding = new(22, 16, 22, 22), Margin = Padding.Empty
        };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new(SizeType.AutoSize));
        footer.ColumnStyles.Add(new(SizeType.AutoSize));
        var later = new Button { Text = cancelText, DialogResult = DialogResult.Cancel, Margin = new(0, 0, 8, 0) };
        var install = new Button { Text = primaryText, DialogResult = DialogResult.OK, Margin = Padding.Empty };
        if(primaryKey is not null)UiText.SetText(install,primaryKey);
        if(cancelKey is not null)UiText.SetText(later,cancelKey);
        SettingsWindow.StyleButton(later);
        SettingsWindow.StyleButton(install, true);
        later.Dock = install.Dock = DockStyle.Fill;
        later.MinimumSize = new(74, 32);
        install.MinimumSize = new(100, 32);
        if (settingsText is not null) {
            var settings = new Button { Name = "permission-settings", Text = settingsText, DialogResult = DialogResult.Retry,
                Anchor = AnchorStyles.Left, Margin = new(0, 0, 16, 0) };
            SettingsWindow.StyleButton(settings);
            footer.Controls.Add(settings, 0, 0);
        }
        footer.Controls.Add(later, 1, 0);
        footer.Controls.Add(install, 2, 0);
        layout.Controls.Add(footer, 0, 1);
        Controls.Add(layout);

        AcceptButton = install;
        CancelButton = later;
        ActiveControl = later;
        ResumeLayout(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _appIcon.Dispose();
        base.Dispose(disposing);
    }
}
