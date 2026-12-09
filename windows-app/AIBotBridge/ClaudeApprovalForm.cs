using System.Text.Json;
namespace AIBotBridge;

// Opened only by an explicit tray action. The request stays on this computer.
internal sealed class ClaudeApprovalForm:Form
{
    internal ClaudeApprovalForm(ClaudeWorkspace.Approval approval){
        SuspendLayout();
        AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        UiText.SetText(this,"approval.title");ClientSize=new(720,440);MinimumSize=new(560,360);StartPosition=FormStartPosition.CenterScreen;Font=SystemFonts.MessageBoxFont;MinimizeBox=false;MaximizeBox=false;
        var title=new Label{Text="",AutoSize=true,Dock=DockStyle.Top,Padding=new(16,12,16,0)};
        UiText.SetText(title,"approval.tool",approval.Tool);
        var info=UiText.Localize(new Label{Text="",AutoSize=true,Dock=DockStyle.Top,Padding=new(16,4,16,0)},"approval.hint");
        var text=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,Dock=DockStyle.Fill,Font=new Font(FontFamily.GenericMonospace,10),Text=JsonSerializer.Serialize(approval.Input,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)})};
        var body=new Panel{Dock=DockStyle.Fill,Padding=new(16,0,16,12)};body.Controls.Add(text);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            Padding=new(16,8,16,16),WrapContents=true,FlowDirection=FlowDirection.RightToLeft};
        var later=UiText.Localize(new Button{Text="",DialogResult=DialogResult.Cancel,AutoSize=true},"approval.later");var allow=UiText.Localize(new Button{Text="",DialogResult=DialogResult.Yes,AutoSize=true},"approval.allow");var deny=UiText.Localize(new Button{Text="",DialogResult=DialogResult.No,AutoSize=true},"approval.deny");actions.Controls.AddRange([later,allow,deny]);
        Controls.Add(body);Controls.Add(info);Controls.Add(title);Controls.Add(actions);AcceptButton=deny;CancelButton=later;
        Shown+=(_,_)=>{text.Select(0,0);ActiveControl=deny;};
        SizeChanged+=(_,_)=>{title.MaximumSize=info.MaximumSize=new(Math.Max(1,ClientSize.Width),0);};title.MaximumSize=info.MaximumSize=new(ClientSize.Width,0);
        ResumeLayout(true);
    }
}
