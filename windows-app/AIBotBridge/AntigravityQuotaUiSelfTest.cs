using System.Globalization;
using System.Text.Json;

namespace AIBotBridge;

internal static class AntigravityQuotaUiSelfTest
{
    private const TextFormatFlags Wrapped=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl;
    internal static void Preview(string directory)
    {
        Directory.CreateDirectory(directory);
        int calls=0;
        var clean=AntigravityQuota.Parse(AntigravityQuotaSelfTest.Sample,DateTimeOffset.Parse("2032-01-06T13:00:00Z"));
        var receipts=new List<object>();var failures=new List<string>();
        foreach(var language in new[]{"zh-CN","en"}){
            var sample=clean;bool selected=true;
            UiText.Initialize(language);
            using var form=new AntigravityQuotaForm(()=>sample,()=>{calls++;return Task.CompletedTask;},()=>selected);
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();Settle(form);
            var rows=AntigravityQuotaForm.FormatRows(sample);
            if(rows.Length!=5||rows[0][1]!="37.5%"||rows[1][1]!="0%"||rows[3][1]!="14.25"||rows[4][1]!="—"||!rows[0][0].Contains(UiText.Get("antigravity_quota.five_hour")))throw new InvalidOperationException("Localized quota rows failed");
            Capture(form,directory,language,"normal",receipts,failures);
            form.Size=form.MinimumSize;Settle(form);
            Capture(form,directory,language,"minimum",receipts,failures);
            // Real localized update path, with the longest receipt and all five
            // cached rows preserved. No refresh click or provider invocation.
            sample=clean with {Status="unavailable",Stale=true};UiText.Apply(language);Settle(form);
            Capture(form,directory,language,"minimum-stale",receipts,failures);
            selected=false;UiText.Apply(language);Settle(form);
            if(form.Controls.Find("antigravity-quota-refresh",true).Single().Enabled)throw new InvalidOperationException("Deselected quota refresh still enabled");
            Capture(form,directory,language,"minimum-deselected",receipts,failures);
            form.Hide();
        }
        if(calls!=0)failures.Add("Fixture unexpectedly refreshed CLI");
        File.WriteAllText(Path.Combine(directory,"antigravity-quota-geometry.json"),JsonSerializer.Serialize(new {
            result=failures.Count==0?"pass":"fail",providerCalls=calls,previews=receipts,failures
        },new JsonSerializerOptions{WriteIndented=true}));
        if(failures.Count!=0)throw new InvalidOperationException(string.Join(Environment.NewLine,failures));
        Console.WriteLine("ANTIGRAVITY_QUOTA_UI_SELF_TEST_OK zh-CN/en fixture normal/minimum/minimum-stale: complete five rows, header/text bounds, no scrolling/clipping, no CLI");
    }
    private static void Settle(Form form){Application.DoEvents();form.PerformLayout();Application.DoEvents();}
    private static void Capture(Form form,string directory,string language,string size,List<object> receipts,List<string> errors)
    {
        string label=$"antigravity-quota-{language}-{size}";
        // Capture first so a failing geometry check still leaves visual evidence.
        using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,label+".png"));
        var failures=new List<string>();
        void Check(bool condition,string message){if(!condition){failures.Add(message);errors.Add(label+": "+message);}}
        var viewport=(Panel)form.Controls.Find("antigravity-quota-viewport",true).Single();
        var body=(Panel)form.Controls.Find("antigravity-quota-content",true).Single();
        var grid=(DataGridView)form.Controls.Find("antigravity-quota-rows",true).Single();
        var note=form.Controls.Find("antigravity-quota-selection",true).Single();
        int Scale(int logical)=>Math.Max(1,form.LogicalToDeviceUnits(logical));
        using var graphics=body.CreateGraphics();
        int Required(string text,Font font,int width)=>TextRenderer.MeasureText(graphics,text,font,new Size(Math.Max(1,width),int.MaxValue),Wrapped).Height;
        Check(!viewport.HorizontalScroll.Visible&&!viewport.VerticalScroll.Visible,"Normal/minimum content must fit at this native display resolution");
        Check(body.Top>=0&&body.Bottom<=viewport.ClientSize.Height,"Content extends below the viewport");
        Check(note.Visible&&!body.Controls.OfType<CheckBox>().Any(),"Unified selection note missing or duplicate quota toggle present");
        var controls=body.Controls.Cast<Control>().ToArray();
        foreach(var control in controls){
            Check(control.Visible&&control.Width>0&&control.Height>0&&body.ClientRectangle.Contains(control.Bounds),$"Control hidden/overflowing: {control.Name} {control.Bounds}");
            if(control is Label labelControl)
                Check(Required(labelControl.Text,labelControl.Font,labelControl.ClientSize.Width-labelControl.Padding.Horizontal)<=labelControl.ClientSize.Height-labelControl.Padding.Vertical,$"Wrapped label clipped: {control.Name}");
            if(control is CheckBox check)
                Check(Required(check.Text,check.Font,check.ClientSize.Width-(int)Math.Ceiling(check.Font.GetHeight(graphics))-Scale(18))<=check.ClientSize.Height-Scale(2),"Polling checkbox text clipped");
            if(control is Button button){
                var required=TextRenderer.MeasureText(graphics,button.Text,button.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                Check(required.Width+button.Padding.Horizontal+Scale(4)<=button.ClientSize.Width&&required.Height+button.Padding.Vertical<=button.ClientSize.Height,$"Action text clipped: {control.Name}");
            }
        }
        for(int i=0;i<controls.Length;i++)for(int j=i+1;j<controls.Length;j++)
            Check(!controls[i].Bounds.IntersectsWith(controls[j].Bounds),$"Controls overlap: {controls[i].Name}, {controls[j].Name}");
        int shown=grid.DisplayedRowCount(false);
        Check(grid.Rows.Count==5&&shown==5,$"Expected five full rows, got {shown}/{grid.Rows.Count}");
        Check(grid.ColumnCount==3&&grid.Columns.Cast<DataGridViewColumn>().Sum(c=>c.Width)<=grid.ClientSize.Width,"Grid columns overflow client width");
        for(int i=0;i<grid.Columns.Count;i++){
            var column=grid.Columns[i];var header=grid.GetCellDisplayRectangle(i,-1,true);var headerStyle=grid.ColumnHeadersDefaultCellStyle;
            Check(header.Width>=column.Width-1&&header.Height>0&&Required(column.HeaderText,headerStyle.Font??grid.Font,header.Width-headerStyle.Padding.Horizontal-Scale(2))+headerStyle.Padding.Vertical<=header.Height,$"Grid header clipped: {column.HeaderText}");
            foreach(DataGridViewRow row in grid.Rows){
                var cell=grid.GetCellDisplayRectangle(i,row.Index,true);var style=row.Cells[i].InheritedStyle;
                string value=Convert.ToString(row.Cells[i].FormattedValue,CultureInfo.InvariantCulture)??"";
                Check(cell.Width>0&&cell.Height>=row.Height-1&&Required(value,style.Font??grid.Font,cell.Width-style.Padding.Horizontal-Scale(2))+style.Padding.Vertical<=cell.Height,$"Grid cell clipped: {row.Index},{i} ({value})");
            }
        }
        receipts.Add(new {language,size,dpi=form.DeviceDpi,clientWidth=form.ClientSize.Width,clientHeight=form.ClientSize.Height,contentHeight=body.Height,
            fullRows=shown,totalRows=grid.Rows.Count,scrollHorizontal=viewport.HorizontalScroll.Visible,scrollVertical=viewport.VerticalScroll.Visible,failures});
    }
}
