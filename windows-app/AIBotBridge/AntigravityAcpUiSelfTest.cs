using System.Drawing.Imaging;
using System.Text.Json;

namespace AIBotBridge;

internal static class AntigravityAcpUiSelfTest
{
    internal static void Preview(string output)
    {
        Directory.CreateDirectory(output);
        var failures=new List<string>();
        var receipts=new List<object>();
        foreach(var locale in new[]{"zh-CN","en"})
        {
            UiText.Initialize(locale);
            using var form = new AntigravitySessionForm(previewOnly:true);
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);
            form.Show();Application.DoEvents();
            var normalSize=form.Size;
            var grid=(TableLayoutPanel)form.Controls.Find("antigravity-layout",true).Single();
            var draft=form.Controls.Find("antigravity-local-draft",true).Single();
            var statuses=new[]{"antigravity-scope","antigravity-executable-label","antigravity-workspace-label","antigravity-status","antigravity-share-tab5-note","antigravity-draft-help"};
            var labels=statuses.Select(name=>(Label)form.Controls.Find(name,true).Single()).ToArray();
            var buttons=Descendants(form).OfType<Button>().ToArray();
            var share=(CheckBox)form.Controls.Find("antigravity-share-tab5",true).Single();
            foreach(bool minimum in new[]{false,true})
            foreach(var state in Enum.GetValues<AntigravitySessionState>())
            {
                form.SetPreview(state);
                form.Size=minimum?form.MinimumSize:normalSize;
                form.PerformLayout();Application.DoEvents();
                // Complete any DPI/font/layout pass before measuring. The
                // minimum is computed from real native text metrics.
                form.PerformLayout();Application.DoEvents();
                var name=$"antigravity-session-{locale}-{state}" + (minimum?"-minimum":"");
                var errors=new List<string>();
                void Check(bool ok,string reason){if(!ok)errors.Add(reason);}
                Rectangle Bounds(Control control)=>form.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
                var active=state is AntigravitySessionState.Connecting or AntigravitySessionState.Connected;
                var status=labels.Single(label=>label.Name=="antigravity-status");
                Check(status.Text==UiText.Get("antigravity.session.state."+state.ToString().ToLowerInvariant()),"state text");
                Check(form.Controls.Find("antigravity-start",true).Single().Enabled!=active,"start button state");
                Check(form.Controls.Find("antigravity-disconnect",true).Single().Enabled==active,"disconnect button state");
                Check(form.Controls.Find("antigravity-copy",true).Single().Enabled,"local draft copy state");
                Check(draft.Text=="合成草稿 / Synthetic draft","draft text");
                Check(!share.Checked&&share.Enabled==(state!=AntigravitySessionState.Idle),"share default-off/owned connection availability");
                Check(share.Text==UiText.Get("antigravity.session.share_tab5_status")&&form.ClientRectangle.Contains(Bounds(share)),"localized share checkbox/visibility");
                int shareTextWidth=share.ClientSize.Width-share.Font.Height-(int)Math.Ceiling(18*form.DeviceDpi/96.0);
                int shareRequired=TextRenderer.MeasureText(share.Text,share.Font,new Size(Math.Max(1,shareTextWidth),int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                Check(shareRequired<=share.ClientSize.Height,"share checkbox text clipped");
                Check(labels.Single(l=>l.Name=="antigravity-share-tab5-note").Text==UiText.Get("antigravity.session.share_tab5_status_note"),"localized read-only share note");
                Check(!form.AutoScroll&&!grid.HorizontalScroll.Visible&&!grid.VerticalScroll.Visible,"unexpected whole-window scrolling");
                if(minimum)Check(form.Size==form.MinimumSize,"minimum size changed");
                var measured=labels.Select(label=>{
                    var size=TextRenderer.MeasureText(label.Text,label.Font,
                        new Size(Math.Max(1,label.ClientSize.Width-label.Padding.Horizontal),int.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix);
                    int required=size.Height+label.Padding.Vertical;
                    Check(!label.AutoEllipsis&&label.ClientSize.Height>=required,$"{label.Name} text clipped: {label.ClientSize.Height} < {required}");
                    Check(label.ClientSize.Width>=grid.ClientSize.Width-grid.Padding.Horizontal-label.Margin.Horizontal-1,$"{label.Name} not full width");
                    Check(form.ClientRectangle.Contains(Bounds(label)),label.Name+" outside window");
                    return new{label.Name, label.Text, bounds=Bounds(label), requiredHeight=required, font=label.Font.SizeInPoints};
                }).ToArray();
                // Every button must be reachable and fully sized. Scope, status,
                // explanatory note and editor occupy distinct vertical rows.
                foreach(var button in buttons)
                {
                    var preferred=button.GetPreferredSize(Size.Empty);
                    Check(button.Width>=preferred.Width-1&&button.Height>=preferred.Height-1,"button text clipped: "+button.Text);
                    Check(form.ClientRectangle.Contains(Bounds(button)),"button outside window: "+button.Text);
                }
                var rowBounds=grid.Controls.Cast<Control>().OrderBy(control=>grid.GetRow(control)).Select(control=>Bounds(control)).ToArray();
                Check(rowBounds.All(rect=>form.ClientRectangle.Contains(rect)),"row outside window");
                for(int i=1;i<rowBounds.Length;i++)Check(rowBounds[i-1].Bottom<=rowBounds[i].Top,"overlapping rows "+i);
                Check(draft.Height>=(int)Math.Ceiling(90*form.DeviceDpi/96.0),"draft editor too short");
                // Capture the three user-visible representative states at both
                // sizes, even if a geometry check fails, for native visual review.
                if(state is AntigravitySessionState.Idle or AntigravitySessionState.Connected or AntigravitySessionState.LoginRequired)
                {
                    using var bitmap=new Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                    bitmap.Save(Path.Combine(output,name+".png"),ImageFormat.Png);
                }
                receipts.Add(new{locale,state=state.ToString(),minimum,client=form.ClientSize,form.MinimumSize,form.DeviceDpi,draft=Bounds(draft),share=Bounds(share),shareChecked=share.Checked,shareEnabled=share.Enabled,measured,errors});
                failures.AddRange(errors.Select(error=>name+": "+error));
            }
            form.Close();
        }
        File.WriteAllText(Path.Combine(output,"antigravity-session-geometry.json"),JsonSerializer.Serialize(receipts,new JsonSerializerOptions{WriteIndented=true}));
        if(failures.Count!=0)throw new InvalidOperationException("ACP preview geometry failed: "+string.Join("; ",failures));
        Console.WriteLine("""{"antigravityAcpUiPreview":"captured","geometry":"passed","visualReview":"pending","fixture":"synthetic","realAccount":false,"modelInvocations":0}""");
    }
    private static IEnumerable<Control> Descendants(Control control)=>control.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Descendants(c)));
}
