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
            var pages=(ListView)form.Controls.Find("tab5-display-pages",true).Single();
            foreach(string size in new[]{"normal","minimum"}){
                if(size=="minimum")form.Size=form.MinimumSize;
                viewport.AutoScrollPosition=Point.Empty;Settle(form);
                var check=new List<string>();
                void Require(bool condition,string reason){if(!condition){check.Add(reason);failures.Add($"{language}/{size}: {reason}");}}
                var hintBounds=viewport.RectangleToClient(hint.RectangleToScreen(hint.ClientRectangle));
                Require(hint.Visible&&hint.Width>0&&hint.Height>0&&viewport.ClientRectangle.Contains(hintBounds),"Local overview guidance is not fully visible at the top of Display Settings");
                Require(hint.Text==UiText.Get("antigravity_quota.tab5_overview_hint")&&hint.Text.Contains(language=="zh-CN"?"总览显示的模型 → Gemini（5 小时及每周剩余）":"Overview models > Gemini (5-hour and weekly remaining)",StringComparison.Ordinal)&&hint.Text.Contains("Google / Antigravity",StringComparison.Ordinal)&&!hint.Text.Contains("Google / Gemini",StringComparison.Ordinal),"Hint does not name the localized real TAB5 picker and provider");
                using var graphics=hint.CreateGraphics();
                var extent=TextRenderer.MeasureText(graphics,hint.Text,hint.Font,new Size(hint.ClientSize.Width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix);
                Require(extent.Height<=hint.ClientSize.Height&&!viewport.HorizontalScroll.Visible,"Overview hint is clipped or creates horizontal scrolling");
                Require(pages.Items.Count==8&&pages.Items.Cast<ListViewItem>().Select(item=>(int)item.Tag!).SequenceEqual(settings.Order)&&pages.Items.Cast<ListViewItem>().All(item=>item.Checked==(settings.Enabled[(int)item.Tag!]==1)),"Existing page order or enable defaults changed");
                string filename=$"tab5-overview-hint-{language}-{size}.png";
                using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,filename));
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
