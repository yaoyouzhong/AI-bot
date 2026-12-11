using System.Drawing.Imaging;

namespace AIBotBridge;

internal static class AntigravityAcpUiSelfTest
{
    internal static void Preview(string output)
    {
        Directory.CreateDirectory(output);
        foreach(var locale in new[]{"zh-CN","en"})
        {
            UiText.Initialize(locale);
            using var form = new AntigravitySessionForm(previewOnly:true);
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);
            form.Show();
            foreach(var state in new[]{AntigravitySessionState.Idle,AntigravitySessionState.Connected,AntigravitySessionState.LoginRequired})
            {
                form.SetPreview(state);form.PerformLayout();Application.DoEvents();
                var active=state==AntigravitySessionState.Connected;
                var status=form.Controls.Find("antigravity-status",true).Single();
                if(status.Text!=UiText.Get("antigravity.session.state."+state.ToString().ToLowerInvariant())||
                    form.Controls.Find("antigravity-start",true).Single().Enabled==active||
                    form.Controls.Find("antigravity-disconnect",true).Single().Enabled!=active||
                    !form.Controls.Find("antigravity-copy",true).Single().Enabled)
                    throw new InvalidOperationException("ACP preview state mismatch");
                foreach(var button in form.Controls.Find("antigravity-start",true).Concat(form.Controls.Find("antigravity-copy",true))) {
                    var rect=form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                    if(!form.ClientRectangle.Contains(rect))throw new InvalidOperationException("ACP preview control outside window");
                }
                using var bitmap=new Bitmap(form.Width,form.Height);
                form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                bitmap.Save(Path.Combine(output,$"antigravity-session-{locale}-{state}.png"),ImageFormat.Png);
            }
            form.Close();
        }
        Console.WriteLine("""{"antigravityAcpUiPreview":"captured","fixture":"synthetic","realAccount":false,"modelInvocations":0}""");
    }
}
