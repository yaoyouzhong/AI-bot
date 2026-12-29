using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace AIBotBridge;

// A private playback clock: selecting a pose must never advance the live mirror or write a device setting.
internal sealed class PetGuidePreview : Control
{
    internal enum Pose { Idle, Working, Done }
    private static readonly string[] Names=["Codex","Claude","Gemini"];
    private static readonly Color[] Tints=[Color.FromArgb(103,207,255),Color.FromArgb(255,158,112),Color.FromArgb(179,160,255)];
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=60};
    private readonly Stopwatch _clock=new();
    private readonly PetAnimationStore _store;
    private readonly Sprites[] _sprites=[new(),new()];
    private readonly Font _caption=SettingsWindow.SectionFont();
    internal Pose State {get;private set;}
    internal bool Paused {get;private set;}=!SystemInformation.UIEffectsEnabled;
    internal bool Playing=>_timer.Enabled;

    internal PetGuidePreview(PetAnimationStore store)
    {
        _store=store;
        Name="pet-guide";DoubleBuffered=true;ResizeRedraw=true;
        Height=174;Margin=new(0,0,0,10);BackColor=Color.Black;
        AccessibleRole=AccessibleRole.Graphic;
        UiText.Bind(this,p=>p.AccessibleName=UiText.Get("appearance.guide")+" · "+string.Join(", ",Names),"guide");
        _timer.Tick+=(_,_)=>Invalidate();
    }

    internal void SelectPose(Pose state)
    {
        State=state;_clock.Reset();UpdatePlayback();Invalidate();
    }

    internal void TogglePause()
    {
        Paused=!Paused;UpdatePlayback();
    }

    internal void UpdatePlayback()
    {
        if(IsDisposed||Disposing)return;
        if(Visible&&!Paused){_clock.Start();_timer.Start();}
        else {_clock.Stop();_timer.Stop();}
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Draw(e.Graphics,ClientSize,_clock.ElapsedMilliseconds);
    }

    internal void Draw(Graphics g,Size size,long ms)
    {
        g.Clear(Color.Black);
        int labelHeight=_caption.Height+10;
        float cell=size.Width/3f;
        float scale=Math.Min(cell/148f,(size.Height-labelHeight)/144f);
        if(scale<=0)return;
        for(int i=0;i<3;i++){
            var save=g.Save();
            float middle=cell*(i+.5f);
            g.TranslateTransform(middle,(size.Height-labelHeight)/2f);
            g.ScaleTransform(scale,scale);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            bool work=State==Pose.Working,done=State==Pose.Done;
            if(i==2)MirrorForm.DrawOrbit(g,-56,-56,ms,work,done);
            else {
                var pet=_store.Selection(i==0?"codex":"claude");
                // Imported sprites have one motion track. Preview-only poses keep the original pixels and timing.
                int bob=done?-(int)(9*Math.Pow(Math.Max(0,Math.Sin(ms*Math.PI/800)),2)):
                    work?(pet?.Frames.Length==1?(int)(ms/150%2)*3:0):Math.Abs(3-(int)(ms/240%6))-1;
                if(pet is null)ByteSproutRenderer.Draw(g,-29,-49+bob,work,ms);
                else g.DrawImage(_sprites[i].Frame(pet,work?ms:0),-pet.Width/2,-pet.Height/2+bob,pet.Width,pet.Height);
                if(done) {
                    using var sparkle=new SolidBrush(Tints[i]);
                    for(int side=-1;side<=1;side+=2){
                        int r=(ms/300%2==0)==(side==1)?6:3;
                        int x=side*60,y=side==1?-43:-21;
                        g.FillRectangle(sparkle,x-r,y-1,2*r,2);g.FillRectangle(sparkle,x-1,y-r,2,2*r);
                    }
                }
            }
            if(work){
                for(int j=0;j<3;j++){
                    using var dot=new SolidBrush(ms/200%3==j?Tints[i]:Color.FromArgb(60,68,87));
                    g.FillRectangle(dot,-9+7*j,63,4,4);
                }
            }
            g.Restore(save);
            var label=new Rectangle((int)(cell*i),size.Height-labelHeight,(int)cell,labelHeight-4);
            TextRenderer.DrawText(g,Names[i],_caption,label,Tints[i],TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        }
    }

    // Decode each RGB565 frame once per selection. The store replaces the animation object on import.
    private sealed class Sprites : IDisposable
    {
        private PetAnimation? _source;
        private readonly Dictionary<int,Bitmap> _frames=new();
        internal Bitmap Frame(PetAnimation source,long ms)
        {
            if(!ReferenceEquals(_source,source)){Dispose();_source=source;}
            int index=source.FrameAt(ms);
            if(!_frames.TryGetValue(index,out var frame))_frames[index]=frame=source.BitmapAt(ms);
            return frame;
        }
        public void Dispose(){foreach(var image in _frames.Values)image.Dispose();_frames.Clear();}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){_timer.Dispose();_caption.Dispose();foreach(var item in _sprites)item.Dispose();}
        base.Dispose(disposing);
    }
}
