namespace AIBotBridge;

internal sealed class DeviceActionButton : Button
{
    private string _description;
    internal bool WrapDescription { get; init; }
    internal bool CompactVertical { get; init; }
    private const TextFormatFlags WrappedFlags=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix;
    private const TextFormatFlags TitleFlags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
    private int BadgeSpace=>ShowsUpgradeArrow?(int)Math.Ceiling(26*DeviceDpi/96f):0;
    internal int PreferredTitleWidth {
        get { using var title=new Font(Font,FontStyle.Bold);return TextRenderer.MeasureText(Text,title,Size.Empty,TitleFlags).Width+HorizontalInset*2+BadgeSpace; }
    }
    // Like the native Mac card (14pt title / 12pt detail), the bridge
    // description is slightly smaller than the title. Other device cards retain their font.
    private Font? CreateDetailFont()=>CompactVertical?new Font(Font.FontFamily,Font.Size*12f/14f,FontStyle.Regular,Font.Unit):null;
    internal int DescriptionHeight(int width) {
        using var detail=CreateDetailFont();var font=detail??Font;
        return Math.Max(font.Height,TextRenderer.MeasureText(_description,font,new Size(Math.Max(1,width-HorizontalInset*2),int.MaxValue),WrappedFlags).Height);
    }
    internal bool DescriptionFitsOneLine(int width) {
        using var detail=CreateDetailFont();var font=detail??Font;
        return DescriptionHeight(width)<=Math.Max(font.Height,TextRenderer.MeasureText(_description,font,Size.Empty,TitleFlags).Height);
    }
    private int TitleHeight(int width) {
        if(width>=PreferredTitleWidth)return Font.Height;
        using var title=new Font(Font,FontStyle.Bold);
        return Math.Max(Font.Height,TextRenderer.MeasureText(Text,title,new Size(Math.Max(1,width-HorizontalInset*2-BadgeSpace),int.MaxValue),WrappedFlags).Height);
    }
    private int ContentTop=>CompactVertical?Math.Max(10,Font.Height/2):Math.Max(6,(PreferredCardHeight-Font.Height*2-4)/2);
    internal int PreferredHeightForWidth(int width)=>WrapDescription?ContentTop*2+TitleHeight(width)+4+DescriptionHeight(width):PreferredCardHeight;
    internal bool ContentFits=>WrapDescription?Width>HorizontalInset*2+BadgeSpace&&Height>=PreferredHeightForWidth(Width):Width>=PreferredCardWidth&&Height>=PreferredCardHeight;
    internal bool ShowsUpgradeArrow { get; private set; }
    internal void SetUpgradeAvailable(bool value) {
        if(ShowsUpgradeArrow==value)return;
        ShowsUpgradeArrow=value;
        Invalidate();Parent?.PerformLayout();
    }
    internal int PreferredCardHeight {
        get {
            if(!CompactVertical)return Font.Height*2+Math.Max(20,Font.Height*2/3);
            using var detail=CreateDetailFont();
            return ContentTop*2+Font.Height+4+(detail??Font).Height;
        }
    }
    internal int PreferredCardWidth {
        get {
            using var title=new Font(Font,FontStyle.Bold);using var detail=CreateDetailFont();
            return Math.Max(TextRenderer.MeasureText(Text,title).Width,TextRenderer.MeasureText(_description,detail??Font).Width)+HorizontalInset*2;
        }
    }
    private int HorizontalInset=>Math.Max(10,Font.Height/2);
    internal DeviceActionButton(string title,string description){Text=title;AccessibleName=title;AccessibleDescription=description;_description=description;AutoSize=false;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;Height=PreferredCardHeight;}
    internal void SetDescription(string description) {
        if(_description==description)return;
        _description=description;
        AccessibleDescription=description;
        Invalidate();Parent?.PerformLayout();
    }
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);Height=WrapDescription?PreferredHeightForWidth(Width):PreferredCardHeight;Parent?.PerformLayout();}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Enabled?SettingsWindow.Surface:Color.FromArgb(249,249,249));
        using var border=new Pen(Focused?SettingsWindow.Accent:SettingsWindow.Border);
        e.Graphics.DrawRectangle(border,0,0,Math.Max(0,Width-1),Math.Max(0,Height-1));
        using var title=new Font(Font,FontStyle.Bold);
        int inset=HorizontalInset,width=Math.Max(1,Width-inset*2);
        int titleHeight=WrapDescription?TitleHeight(Width):Font.Height;
        int detailHeight=WrapDescription?DescriptionHeight(Width):Font.Height+2;
        int top=CompactVertical?Math.Max(ContentTop,(Height-titleHeight-4-detailHeight)/2):
            WrapDescription?ContentTop:Math.Max(6,(Height-Font.Height*2-4)/2);
        const TextFormatFlags textFlags=TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
        int titleWidth=width;
        if(ShowsUpgradeArrow) {
            float unit=DeviceDpi/96f,size=14*unit,edge=8*unit;
            var badge=new RectangleF(Width-edge-size,edge,size,size);
            int available=(int)(badge.Left-inset-4*unit);
            if(available>0&&badge.Bottom<Height) {
                float x=badge.Left+size/2,tip=badge.Top+size/2-3*unit;
                using var background=new SolidBrush(Color.FromArgb(33,133,74));
                using var arrow=new Pen(Color.White,1.6f*unit) { StartCap=System.Drawing.Drawing2D.LineCap.Round,EndCap=System.Drawing.Drawing2D.LineCap.Round,LineJoin=System.Drawing.Drawing2D.LineJoin.Round };
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(background,badge);
                e.Graphics.DrawLine(arrow,x,tip,x,tip+6*unit);
                e.Graphics.DrawLines(arrow,new PointF[]{new(x-3*unit,tip+3*unit),new(x,tip),new(x+3*unit,tip+3*unit)});
                titleWidth=Math.Min(width,available);
            }
        }
        TextRenderer.DrawText(e.Graphics,Text,title,new Rectangle(inset,top,titleWidth,titleHeight+2),Enabled?SettingsWindow.Ink:Color.Gray,WrapDescription&&Width<PreferredTitleWidth?WrappedFlags:textFlags|TextFormatFlags.NoPrefix);
        using var detail=CreateDetailFont();
        TextRenderer.DrawText(e.Graphics,_description,detail??Font,new Rectangle(inset,top+titleHeight+4,width,detailHeight),SettingsWindow.Muted,WrapDescription?WrappedFlags:textFlags);
    }
}
