using System.Drawing.Drawing2D;
using System.Globalization;

namespace AIBotBridge;

// Device mirror only: use the same bounded Gemini group and 240px logical
// layout as ESP. The other subscription groups remain in desktop details.
internal static class AntigravityPageRenderer
{
    internal readonly record struct Window(string Value,double? Percent,double? Count,DateTimeOffset? ResetAt,bool Disabled)
    {
        internal bool HasValue => Percent.HasValue || Count.HasValue;
        internal bool IsKnown => HasValue || Disabled;
        internal int Pixels(int width) => Percent is double p ? (int)(p*width/100) : 0;
        internal string Countdown(long epochUtc)
        {
            if(epochUtc<=0 || !HasValue || ResetAt is not {} at || at.ToUnixTimeSeconds()<=0)return "--";
            long minutes=(long)Math.Ceiling(Math.Max(0,at.ToUnixTimeSeconds()-epochUtc)/60.0);
            return minutes>=1440?$"{minutes/1440}d {minutes%1440/60}h":minutes>=60?$"{minutes/60}h {minutes%60}m":$"{minutes}m";
        }
    }
    internal readonly record struct Page(Window FiveHour,Window Weekly,bool Cached,string Membership,string Status,bool StatusWarning);
    private static readonly Window Unknown = new("--",null,null,null,false);
    private static Window ReadWindow(AntigravityQuotaGroup? group,int seconds)
    {
        var matches=group?.Windows.Where(w=>w.DurationSeconds==seconds).Take(2).ToArray();
        if(matches?.Length!=1)return Unknown;
        var w=matches[0];
        if(w.Disabled==true)return new("Off",null,null,null,true);
        if(w.RemainingCount is null && w.RemainingPercent is double p && double.IsFinite(p) && p>=0 && p<=100)
            return new(((int)p).ToString(CultureInfo.InvariantCulture)+"%",p,null,w.ResetAt,false);
        if(w.RemainingPercent is null && w.RemainingCount is double c && double.IsFinite(c) && c>=0)
            return new(CountText(c,10),null,c,w.ResetAt,false);
        return Unknown;
    }
    private static string CountText(double count,int precision) => count.ToString("G"+precision,CultureInfo.InvariantCulture).ToLowerInvariant()+"#";
    internal static Page Present(AntigravityQuotaSnapshot? quota,bool english)
    {
        string L(string zh,string en)=>english?en:zh;
        string status=quota?.Source=="agy_usage" && quota.Status is "ok" or "not_installed" or "unsupported_version" or "unavailable" or "unsupported_format"
            ?quota.Status:"";
        bool mayReadGroups=status!="" && (status=="ok" || quota!.Stale);
        if(mayReadGroups && quota!.Groups.Count>3)status="unsupported_format";
        var groups=mayReadGroups && quota!.Groups.Count<=3
            ?quota.Groups.Where(g=>g.Id=="gemini").Take(2).ToArray():[];
        var group=groups.Length==1 && groups[0].Windows.Count<=2?groups[0]:null;
        var five=ReadWindow(group,18000);var weekly=ReadWindow(group,604800);
        bool hasData=five.IsKnown || weekly.IsKnown;
        bool cached=quota?.Stale==true && hasData;
        string label=cached?L("缓存","Cached"):status switch
        {
            "ok" when hasData && quota?.Stale==false=>"",
            "not_installed"=>L("未装","No CLI"),
            "unsupported_version"=>L("旧版","CLI old"),
            "unavailable"=>L("不可用","Unavailable"),
            "unsupported_format"=>L("格式未知","Format?"),
            _=>L("未知","Unknown")
        };
        // Official usage does not guarantee a membership tier; never infer one.
        return new(five,weekly,cached,L("未知","Unknown"),label,cached || status!="");
    }

    // RGB565 device colors, expanded to native desktop RGB.
    private static readonly Color Gray=Color.FromArgb(148,146,148),Track=Color.FromArgb(33,32,33),
        Green=Color.Lime,Orange=Color.FromArgb(255,182,0),Panel=Color.FromArgb(16,16,16),Outline=Color.FromArgb(41,52,41);
    private static readonly Lazy<Bitmap> Pet=new(()=>
    {
        using var stream=typeof(AntigravityPageRenderer).Assembly.GetManifestResourceStream("AIBotBridge.StarlightPet")
            ??throw new InvalidOperationException("Missing original Starlight mascot.");
        using var decoded=new Bitmap(stream);
        if(decoded.Width!=112 || decoded.Height!=112)throw new InvalidOperationException("Invalid Starlight mascot size.");
        return new Bitmap(decoded);
    });
    internal static void Draw(Graphics g,StatusSnapshot status,bool english)
    {
        var page=Present(status.Quotas?.Antigravity,english);
        g.Clear(Color.Black);
        DrawRing(g,page.FiveHour,page.Cached);
        DrawText(g,"Gemini",new(14,29,45,18),10,Color.Cyan,StringAlignment.Near);
        int badgeWidth=english?74:48;
        DrawPanel(g,new(61,29,badgeWidth,18),5,Color.Black,Gray);
        DrawText(g,page.Membership,new(61,29,badgeWidth,18),14,Gray);
        if(page.Status.Length>0)
            DrawText(g,page.Status,new(61+badgeWidth+5,29,221-(61+badgeWidth+5),18),14,page.StatusWarning?Orange:Gray,StringAlignment.Far);
        // Static original art is decorative, never a claim about agent activity.
        g.DrawImageUnscaled(Pet.Value,64,64);
        DrawRow(g,"5H",page.FiveHour,page.Cached,status.EpochUtc,178);
        DrawRow(g,"Weekly",page.Weekly,page.Cached,status.EpochUtc,201);
    }
    private static void DrawRing(Graphics g,Window window,bool cached)
    {
        Rectangle[] sides=[new(4,4,232,10),new(226,4,10,232),new(4,226,232,10),new(4,4,10,232)];
        using var track=new SolidBrush(Track);using var fill=new SolidBrush(cached?Orange:Green);
        foreach(var side in sides)g.FillRectangle(track,side);
        int remaining=window.Pixels(928);
        foreach(var side in sides)
        {
            int n=Math.Clamp(remaining,0,232);remaining-=232;
            if(n==0)continue;
            var rect=side;
            if(rect.Width>rect.Height){rect.Width=n;if(side.Y==226)rect.X=236-n;}
            else{rect.Height=n;if(side.X==4)rect.Y=236-n;}
            g.FillRectangle(fill,rect);
        }
    }
    private static void DrawRow(Graphics g,string label,Window window,bool cached,long epochUtc,int y)
    {
        DrawPanel(g,new(20,y,200,21),6,Panel,Outline);
        var valueColor=window.HasValue?cached?Orange:Color.White:Gray;
        var reset=window.Countdown(epochUtc);
        DrawText(g,label,new(20,y,66,16),14,Gray);
        string value=window.Value;
        if(window.Count is double c && TextWidth(g,value,10)>68)value=CountText(c,3);
        DrawText(g,value,new(86,y,68,16),14,valueColor);
        DrawText(g,reset,new(155,y,64,16),14,reset=="--"?Gray:cached?Orange:Color.Cyan);
        using var track=new SolidBrush(Track);g.FillRectangle(track,27,y+16,186,3);
        using var fill=new SolidBrush(cached?Orange:Green);
        int pixels=window.Pixels(186);if(pixels>0)g.FillRectangle(fill,27,y+16,pixels,3);
    }
    private static Font FontFor(string text,float size) => new(text.Any(c=>c>127)?"Microsoft YaHei UI":"Consolas",size,FontStyle.Regular,GraphicsUnit.Pixel);
    private static float TextWidth(Graphics g,string text,int size)
    {
        using var font=FontFor(text,size);
        return g.MeasureString(text,font,PointF.Empty,StringFormat.GenericTypographic).Width;
    }
    private static void DrawText(Graphics g,string text,Rectangle bounds,int size,Color color,StringAlignment align=StringAlignment.Center)
    {
        while(size>8 && TextWidth(g,text,size)>bounds.Width-2)size--;
        using var font=FontFor(text,size);using var brush=new SolidBrush(color);
        using var format=new StringFormat(StringFormat.GenericTypographic){Alignment=align,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap};
        g.DrawString(text,font,brush,bounds,format);
    }
    private static void DrawPanel(Graphics g,Rectangle bounds,int radius,Color background,Color border)
    {
        using var path=new GraphicsPath();int d=radius*2;
        foreach(var arc in new[]{(bounds.Left,bounds.Top,180),(bounds.Right-d,bounds.Top,270),(bounds.Right-d,bounds.Bottom-d,0),(bounds.Left,bounds.Bottom-d,90)})
            path.AddArc(arc.Item1,arc.Item2,d,d,arc.Item3,90);
        path.CloseFigure();using var fill=new SolidBrush(background);using var pen=new Pen(border);
        g.FillPath(fill,path);g.DrawPath(pen,path);
    }
}
