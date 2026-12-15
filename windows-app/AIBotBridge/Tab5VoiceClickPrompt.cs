using System.Runtime.InteropServices;

namespace AIBotBridge;

// Independent, non-activating confirmation. Never attach to, render, or read
// the editor. Only a matched native down/up on this offer can unlock one try.
internal sealed class Tab5VoiceClickPrompt : Form
{
    private readonly Tab5VoiceStartupFocus.ClickGate _gate;
    private nint _offered;
    [StructLayout(LayoutKind.Sequential)]
    private struct Source { public uint Device,Origin; }
    [DllImport("user32.dll")] private static extern bool GetCurrentInputMessageSource(out Source source);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);

    internal Tab5VoiceClickPrompt(Tab5VoiceStartupFocus.ClickGate gate){
        _gate=gate;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;TopMost=true;DoubleBuffered=true;
        AccessibleRole=AccessibleRole.PushButton;
        AccessibleName=UiText.Language=="en"?"TAB5 · Click to continue voice input":"TAB5 · 点击继续语音输入";
        Font=SettingsWindow.BodyFont();
        BackColor=Color.FromArgb(220,240,255);ForeColor=Color.FromArgb(16,63,112);
        Cursor=Cursors.Hand;
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {
        get{var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80;return cp;} // NOACTIVATE | TOOLWINDOW
    }
    internal nint Present(){
        if(!Tab5DesktopActivation.IsInteractive())throw new OperationCanceledException();
        Arrange(Screen.FromPoint(Cursor.Position).WorkingArea);
        _offered=Handle;
        if(!Tab5DesktopActivation.IsInteractive())throw new OperationCanceledException();
        Show();
        if(!Visible||!IsHandleCreated||Handle!=_offered)throw new OperationCanceledException();
        return _offered;
    }
    internal void Arrange(Rectangle area){
        Location=area.Location;
        _=Handle;
        int unit=Math.Max(16,Font.Height);
        var size=TextRenderer.MeasureText(AccessibleName,Font);
        int w=size.Width+3*unit,h=Math.Max(size.Height+unit,unit*5/2);
        if(w>area.Width||h>area.Height||w<=h)throw new OperationCanceledException();
        Bounds=new Rectangle(area.Right-w-Math.Min(unit,area.Width-w),area.Bottom-h-Math.Min(unit,area.Height-h),w,h);
        using var shape=new System.Drawing.Drawing2D.GraphicsPath();
        shape.AddArc(0,0,h,h,90,180);shape.AddArc(w-h,0,h,h,270,180);shape.CloseFigure();
        Region=new Region(shape);
    }
    protected override void OnPaint(PaintEventArgs e){
        TextRenderer.DrawText(e.Graphics,AccessibleName,Font,ClientRectangle,ForeColor,
            TextFormatFlags.SingleLine|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x0021){m.Result=3;return;} // WM_MOUSEACTIVATE: MA_NOACTIVATE
        if(m.Msg is 0x0201 or 0x0202){
            bool down=m.Msg==0x0201;
            bool valid=GetCurrentInputMessageSource(out var source)&&_offered!=0&&m.HWnd==_offered&&
                Visible&&Enabled&&(down||Capture)&&GetCursorPos(out var pt)&&WindowFromPoint(pt)==_offered&&
                Tab5DesktopActivation.IsInteractive();
            if(down&&valid)Capture=true;
            _gate.Pointer(down,source.Device,source.Origin,valid,Environment.TickCount64);
            if(!down)Capture=false;
            return;
        }
        base.WndProc(ref m);
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        if(!Capture)_gate?.Disarm();
        base.OnMouseCaptureChanged(e);
    }
}
