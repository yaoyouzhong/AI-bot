using System.Diagnostics;
using System.Reflection;

namespace AIBotBridge;

internal sealed class AboutForm : Form
{
    private const string RepositoryUrl = "https://github.com/yaoyouzhong/AI-bot";

    internal AboutForm(Action<string>? openLink=null)
    {
        SuspendLayout();
        UiText.SetText(this,"about.title");Font=SettingsWindow.BodyFont();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 280);MinimumSize=new(420,310);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        var version = typeof(AboutForm).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? Application.ProductVersion.Split('+')[0];
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=6};root.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<6;i++)root.RowStyles.Add(new(i==5?SizeType.Percent:SizeType.AutoSize,i==5?100:0));Controls.Add(root);
        root.Controls.Add(UiText.Localize(SettingsWindow.Title(""),"about.title"),0,0);
        root.Controls.Add(UiText.Localize(new Label { AutoSize = true,Margin=new(0,0,0,12) },"about.product"),0,1);
        root.Controls.Add(UiText.Localize(new Label { AutoSize = true,Margin=new(0,0,0,8) },"about.version",version),0,2);
        root.Controls.Add(UiText.Localize(new Label { UseMnemonic = false, AutoSize = true,Margin=new(0,0,0,8) },"about.author"),0,3);
        var link = UiText.Localize(new LinkLabel { AutoSize = true,Margin=Padding.Empty },"about.project");
        link.LinkClicked += (_, _) =>
        {
            try { if(openLink is not null){openLink(RepositoryUrl);return;}Process.Start(new ProcessStartInfo(RepositoryUrl) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { MessageBox.Show(this, UiText.Format("about.browser_failed",RepositoryUrl), "GitHub", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        };
        root.Controls.Add(link,0,4);
        var close = new Button { DialogResult = DialogResult.OK,Anchor=AnchorStyles.Bottom|AnchorStyles.Right,Margin=new(0,12,0,0) };
        UiText.SetText(close,"common.close");
        close.Click+=(_,_)=>Close();
        SettingsWindow.StyleButton(close);root.Controls.Add(close,0,5);
        AcceptButton = close;
        CancelButton = close;
        close.CausesValidation=false;
        close.Click+=(_,_)=>Close();
        SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }
}
