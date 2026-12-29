using System.Text.Json;

namespace AIBotBridge;

// Exercise the actual desktop display settings window with a synthetic read.
// This is not a simulated TAB5 picker nor a device-setting write.
internal static class Tab5OverviewHintUiSelfTest
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var previews=new List<object>();var failures=new List<string>();
        var settings=new Tab5DisplaySettings("01234567",72,30,false,-1,true,15,5,true,[1,1,0,1,1,1,1,0],[1,0,2,3,4,5,6,7]);
        int reads=0,writes=0;
        foreach(var language in new[]{"zh-CN","en"}){
            UiText.Initialize(language);
            using var form=new Tab5DisplaySettingsForm((desired,_)=>{
                if(desired is not null){writes++;throw new InvalidOperationException("No device write allowed in overview fixture");}
                reads++;return Task.FromResult(settings);
            });
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();Settle(form);
            var viewport=(Panel)form.Controls.Find("tab5-display-scroll",true).Single();
            var hint=(Label)form.Controls.Find("tab5-overview-hint",true).Single();
            var help=(LinkLabel)form.Controls.Find("tab5-gemini-help",true).Single();
            var up=(Button)form.Controls.Find("tab5-page-up",true).Single();
            var down=(Button)form.Controls.Find("tab5-page-down",true).Single();
            var pages=(ListView)form.Controls.Find("tab5-display-pages",true).Single();
            foreach(string size in new[]{"normal","minimum"}){
                if(size=="minimum")form.Size=form.MinimumSize;
                viewport.AutoScrollPosition=Point.Empty;Settle(form);
                var check=new List<string>();
                void Require(bool condition,string reason){if(!condition){check.Add(reason);failures.Add($"{language}/{size}: {reason}");}}
                Require(help.Visible&&!hint.Visible&&help.Text==UiText.Get("display.gemini_help"),"Help must be accessible and collapsed initially");
                string filename=$"tab5-overview-hint-{language}-{size}.png";
                void Snapshot(string name){
                    using var image=new Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));
                    image.Save(Path.Combine(directory,name));
                }
                foreach(var option in form.Controls.Find("tab5-display-fields",true).Single().Controls.OfType<CheckBox>()
                    .Append((CheckBox)form.Controls.Find("tab5-rotation",true).Single()))
                    Require(option.Width>=option.GetPreferredSize(Size.Empty).Width,$"Clipped check box {option.Text}");
                if(size=="normal")Require(!viewport.VerticalScroll.Visible,"Default window should show all eight pages");
                Snapshot(filename);
                ((IButtonControl)help).PerformClick();Settle(form);
                var hintBounds=viewport.RectangleToClient(hint.RectangleToScreen(hint.ClientRectangle));
                Require(hint.Visible&&hint.Width>0&&hint.Height>0&&viewport.ClientRectangle.Contains(hintBounds),"Local overview guidance is not fully visible at the top of Display Settings");
                Require(hint.Text==UiText.Get("display.gemini_steps")&&hint.Text.Contains(language=="zh-CN"?"总览显示的模型 → Gemini":"Overview models > Gemini",StringComparison.Ordinal)
                    &&hint.Text.Contains(language=="zh-CN"?"5 小时、每周":"5-hour and weekly",StringComparison.Ordinal)&&hint.Text.Contains("Google / Antigravity",StringComparison.Ordinal)&&!hint.Text.Contains("Google / Gemini",StringComparison.Ordinal),"Hint does not name the localized real TAB5 picker and provider");
                using var graphics=hint.CreateGraphics();
                var extent=TextRenderer.MeasureText(graphics,hint.Text,hint.Font,new Size(hint.ClientSize.Width-hint.Padding.Horizontal,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix);
                Require(extent.Height+hint.Padding.Vertical<=hint.ClientSize.Height&&!viewport.HorizontalScroll.Visible,"Overview hint is clipped or creates horizontal scrolling");
                Require(pages.Items.Count==8&&pages.Items.Cast<ListViewItem>().Select(item=>(int)item.Tag!).SequenceEqual(settings.Order)&&pages.Items.Cast<ListViewItem>().All(item=>item.Checked==(settings.Enabled[(int)item.Tag!]==1)),"Existing page order or enable defaults changed");
                Snapshot($"tab5-help-open-{language}-{size}.png");
                ((IButtonControl)help).PerformClick();Settle(form);
                Require(!hint.Visible&&help.Visible,"Help did not collapse");
                pages.Items[0].Selected=true;Settle(form);
                Require(!up.Enabled&&down.Enabled,"Invalid first-row actions");
                down.PerformClick();Settle(form);
                Require(pages.SelectedIndices.Count==1&&pages.SelectedIndices[0]==1&&up.Enabled&&(int)pages.Items[1].Tag! ==settings.Order[0],"Move lost the selected page");
                up.PerformClick();Settle(form);
                Require(pages.Items.Cast<ListViewItem>().Select(item=>(int)item.Tag!).SequenceEqual(settings.Order),"Order did not round-trip");
                pages.SelectedIndices.Clear();Settle(form);
                previews.Add(new {language,size,dpi=form.DeviceDpi,clientWidth=form.ClientSize.Width,clientHeight=form.ClientSize.Height,hintText=hint.Text,
                    hintHeight=hint.Height,hintMeasuredHeight=extent.Height,viewportHorizontalScroll=viewport.HorizontalScroll.Visible,failures=check,filename});
            }
            form.Hide();
        }
        if(reads!=2||writes!=0)failures.Add($"Expected two isolated reads, no writes; got {reads} reads and {writes} writes");
        File.WriteAllText(Path.Combine(directory,"tab5-overview-hint-geometry.json"),JsonSerializer.Serialize(new {result=failures.Count==0?"pass":"fail",reads,writes,previews,failures},new JsonSerializerOptions{WriteIndented=true}));
        if(failures.Count>0)throw new InvalidOperationException(string.Join(Environment.NewLine,failures));
        Console.WriteLine("TAB5_OVERVIEW_HINT_UI_OK actual Windows Display Settings, zh-CN/en normal/minimum, localized local picker path, preserved page order/default, no writes or provider calls");
    }
    private static void Settle(Form form){for(int i=0;i<3;i++){Application.DoEvents();form.PerformLayout();Application.DoEvents();}}
}
