using System.Drawing;

namespace AIBotBridge;

// Non-activating explanation, never a substitute for the Windows consent
// prompt. Only the subsequent system dialog can grant permission.
internal sealed class ClaudeElevationNotice : Form
{
    private const int Seconds=6;
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=150};
    private readonly Label _footer;
    private readonly string _language;
    private long _shown;
    private bool _elapsed;
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {
        get {var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;} // NOACTIVATE | TOOLWINDOW
    }
    internal ClaudeElevationNotice(bool voice,string language,CancellationToken token)
    {
        _language=language;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        ControlBox=MaximizeBox=MinimizeBox=ShowInTaskbar=false;
        TopMost=true;StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.White;
        Font=new Font("Microsoft YaHei UI",10);
        string Copy(string part)=>UiText.Get("claude.elevation."+part,language);
        string mode=voice?"voice.":"send.";
        int U(int px)=>(int)Math.Ceiling(px*Math.Max(1,Font.Height/20f));
        int width=U(464),side=U(24),y=U(18);
        var ink=Color.FromArgb(36,51,72);
        var muted=Color.FromArgb(83,100,121);
        var blue=Color.FromArgb(24,93,151);
        Label Row(string text,Font font,Color color,int gap){
            int available=width-2*side;
            int height=TextRenderer.MeasureText(text,font,new Size(available,0),
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+U(4);
            var label=new Label{Text=text,Font=font,ForeColor=color,UseMnemonic=false,AutoSize=false,
                TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(side,y,available,height)};
            Controls.Add(label);y+=height+U(gap);
            return label;
        }
        Row(Copy("title"),new Font(Font.FontFamily,14,FontStyle.Bold),ink,10);
        Row(Copy(mode+"next"),Font,blue,10);
        Row(Copy("scope"),new Font(Font.FontFamily,9),muted,16);
        _footer=new Label{ForeColor=blue,BackColor=Color.FromArgb(237,245,252),UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(side,0,0,0),
            Bounds=new Rectangle(0,y,width,U(42))};
        Controls.Add(_footer);ClientSize=new Size(width,_footer.Bottom);
        Countdown(Seconds);
        Shown+=(_,_)=>{_shown=Environment.TickCount64;_timer.Start();};
        _timer.Tick+=(_,_)=>{
            long elapsed=Environment.TickCount64-_shown;
            if(token.IsCancellationRequested||elapsed>=Seconds*1000){
                _elapsed=!token.IsCancellationRequested;_timer.Stop();Close();
            }else Countdown(Seconds-(int)(elapsed/1000));
        };
    }
    private void Countdown(int left)=>_footer.Text=UiText.FormatFor(_language,"claude.elevation.countdown",left);
    protected override void Dispose(bool disposing){if(disposing)_timer.Dispose();base.Dispose(disposing);}

    internal static Task ExplainAsync(bool voice,string language,CancellationToken token){
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            try{
                token.ThrowIfCancellationRequested();
                using var form=new ClaudeElevationNotice(voice,language,token);
                Application.Run(form);
                if(form._elapsed&&!token.IsCancellationRequested)done.TrySetResult();
                else done.TrySetCanceled();
            }catch(Exception ex){done.TrySetException(ex);}
        }){IsBackground=true,Name="Claude permission notice"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
