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
    internal void Complete(){Check();foreach(var form in _forms)form.Close();Console.WriteLine("DESKTOP_UI_SUPPORT_OK about appearance service_status cached_snapshot raw_diagnostics stable_options no_actions");}
    public void Dispose(){foreach(var form in _forms)form.Dispose();}
}
