using System.Drawing.Imaging;

namespace AIBotBridge;

internal sealed class UiLanguageSupportValidation : IDisposable
{
    private readonly Form[] _forms;
    private readonly IntPtr[] _handles;
    private readonly UiTextComboBox _animation;
    private readonly DataGridView _devices;
    private readonly string _directory;
    private int _actions;
    internal UiLanguageSupportValidation(string directory)
    {
        _directory=directory;
        var about=new AboutForm();
        var appearance=new DeviceAppearanceForm("plant",_=>_actions++,_=>_actions++,_=>_actions++,_=>_actions++);
        var snapshot=new BridgeStatusView([
            new("设备 Device {0}","原始状态 {1}","USB","原始版本 {0}","one"),
            new("第二设备 {1}","后端正文 {0}","Wi-Fi","v0.raw","two")
        ],[new("原始来源 {0}","原始诊断 {1}","12:34:56")],0,"原始错误 {0}{1}");
        var status=new BridgeStatusForm(()=>snapshot);
        _forms=[about,appearance,status];
        foreach(var form in _forms){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();}
        Application.DoEvents();
        _animation=Children(appearance).OfType<UiTextComboBox>().Single();
        _animation.SelectedIndexChanged+=(_,_)=>_actions++;
        _devices=Children(status).OfType<DataGridView>().Single(grid=>grid.Name=="status-devices");
        _devices.CurrentCell=_devices[0,1];
        _handles=_forms.Select(f=>f.Handle).ToArray();Check();
    }
    private static IEnumerable<Control> Children(Control view)=>view.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
    internal void Check()
    {
        if(_actions!=0||_animation.SelectedIndex!=2||_devices.CurrentCell?.RowIndex!=1||
            _devices[0,0].Value?.ToString()!="设备 Device {0}"||_devices[1,1].Value?.ToString()!="后端正文 {0}"||
            _forms.Where((form,index)=>form.Handle!=_handles[index]).Any())throw new InvalidOperationException("Support UI switch changed identity/options/raw content/selection or invoked a business action");
    }
    internal void Capture(string prefix)
    {
        foreach(var form in _forms){form.PerformLayout();using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(_directory,prefix+"-support-"+form.GetType().Name+".png"),ImageFormat.Png);}
    }
    internal static void ValidateMinimumLayouts(string directory) {
        using var appearance=new DeviceAppearanceForm("plant",_=>throw new InvalidOperationException("Unexpected selection"),_=>{},_=>{},_=>{});
        var snapshot=new BridgeStatusView([new("设备 Device {0}","Original connection status {1}","Wi-Fi / USB","v0.raw","fixture",Enabled:true)],Enumerable.Range(0,10).Select(index=>new BridgeDataStatus("Source "+index,"Original cached status with enough detail to wrap over multiple lines {0}{1}","12-08 12:34:56")).ToArray(),1,"Raw error {0}");
        int statusActions=0;
        using var status=new BridgeStatusForm(()=>snapshot,_=>{statusActions++;return Task.CompletedTask;},_=>statusActions++);
        foreach(var form in new Form[]{appearance,status}) {
            float scale=1.75f,size=form.Font.Size;form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(scale,scale));form.Font=new Font(form.Font.FontFamily,size*scale,form.Font.Style);form.Size=form.MinimumSize;
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-20000,-20000);form.Show();
        }
        for(int i=0;i<6;i++)Application.DoEvents();
        foreach(var button in Children(appearance).OfType<Button>())if(button.Width<TextRenderer.MeasureText(button.Text,button.Font).Width+button.Padding.Horizontal)throw new InvalidOperationException("Minimum appearance clips "+button.Text);
        var grids=Children(status).OfType<DataGridView>().ToArray();
        foreach(var grid in grids) {
            if(grid.Height<grid.ColumnHeadersHeight+grid.Rows[0].Height)throw new InvalidOperationException("Minimum status grid clips a full first row");
            foreach(DataGridViewColumn column in grid.Columns)if(column.Width<TextRenderer.MeasureText(column.HeaderText,grid.ColumnHeadersDefaultCellStyle.Font??grid.Font).Width+8)throw new InvalidOperationException("Minimum status clips header "+column.HeaderText);
        }
        var devices=grids.Single(grid=>grid.Name=="status-devices");
        devices.CurrentCell=devices[0,0];Application.DoEvents();
        var viewport=(Panel)status.Controls.Find("status-viewport",true).Single();
        var actions=new[]{"status-reconnect","status-export"}.Select(name=>(Button)status.Controls.Find(name,true).Single()).ToArray();
        viewport.AutoScrollPosition=Point.Empty;for(int i=0;i<4;i++)Application.DoEvents();
        var fixedBounds=actions.Select(button=>button.RectangleToScreen(button.ClientRectangle)).ToArray();
        var handles=actions.Select(button=>button.Handle).ToArray();
        void CheckFixedActions(string stage) {
            for(int i=0;i<actions.Length;i++){
                var button=actions[i];var bounds=button.RectangleToScreen(button.ClientRectangle);
                if(viewport.Contains(button)||bounds.Top<viewport.RectangleToScreen(viewport.ClientRectangle).Bottom||
                    !button.Visible||!button.Enabled||!button.CanSelect||button.Handle!=handles[i]||bounds!=fixedBounds[i]||
                    button.ClientSize.Width<TextRenderer.MeasureText(button.Text,button.Font).Width+button.Padding.Horizontal)
                    throw new InvalidOperationException($"Minimum status fixed action is not fully reachable or moved at {stage}: {button.Name}, bounds={bounds}, expected={fixedBounds[i]}");
                for(Control? ancestor=button.Parent;ancestor is not null;ancestor=ancestor.Parent){
                    var clip=ancestor.RectangleToScreen(ancestor.ClientRectangle);
                    if(!clip.Contains(bounds))throw new InvalidOperationException($"Minimum status fixed action clipped at {stage}: {button.Name}, bounds={bounds}, ancestor={clip}");
                }
            }
            if(statusActions!=0)throw new InvalidOperationException("Layout validation invoked a status action");
        }
        CheckFixedActions("top");
        foreach(var grid in grids) {
            viewport.ScrollControlIntoView(grid);for(int i=0;i<4;i++)Application.DoEvents();
            if(grid.Rows.Count>0) {
                var first=grid.RectangleToScreen(grid.GetRowDisplayRectangle(0,false));var clip=viewport.RectangleToScreen(viewport.ClientRectangle);
                if(first.Top<clip.Top-1||first.Bottom>clip.Bottom+1)throw new InvalidOperationException("Minimum status first complete row cannot be reached by scrolling");
            }
            CheckFixedActions("grid "+grid.Name);
        }
        viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);for(int i=0;i<6;i++)Application.DoEvents();
        if(!viewport.VerticalScroll.Visible||viewport.AutoScrollPosition.Y>=0)throw new InvalidOperationException("Minimum status fixture did not exercise outer scrolling");
        CheckFixedActions("bottom");
        viewport.AutoScrollPosition=Point.Empty;for(int i=0;i<6;i++)Application.DoEvents();
        if(viewport.AutoScrollPosition!=Point.Empty)throw new InvalidOperationException("Minimum status viewport did not return to top");
        CheckFixedActions("returned to top");
        foreach(var form in new Form[]{appearance,status}) { using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,"en-minimum-support-"+form.GetType().Name+"-synthetic-1.75.png"),ImageFormat.Png);form.Close(); }
        Console.WriteLine("DESKTOP_UI_SUPPORT_MINIMUM_OK measured_appearance_buttons transport_headers complete_data_row outer_scroll fixed_actions_visible_selectable_stable synthetic_1.75 not_monitor_dpi");
    }
    internal void Complete(){Check();foreach(var form in _forms)form.Close();Console.WriteLine("DESKTOP_UI_SUPPORT_OK about appearance service_status cached_snapshot raw_diagnostics stable_options no_actions");}
    public void Dispose(){foreach(var form in _forms)form.Dispose();}
}
