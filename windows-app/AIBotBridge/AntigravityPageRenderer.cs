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
    internal readonly record struct Page(Window FiveHour,Window Weekly,bool Cached,string? Membership,string Status,bool StatusWarning);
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
        return new(five,weekly,cached,null,label,cached || status!="");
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
        PixelText(g,"Gemini",14,31,1,0x07FF);
        int badgeWidth=english?74:48;
        // Reserve placement for a verified official tier without drawing an empty badge.
        if(page.Membership is {Length:>0} membership)
        {
            DrawPanel(g,new(61,29,badgeWidth,18),5,Color.Black,Gray);
            if(english)Centered(g,membership,61+badgeWidth/2,38,2,0x9492);
            else DrawChinese(g,membership,61+(badgeWidth-membership.Length*18)/2,29,0x9492);
        }
        if(page.Status.Length>0)
        {
            ushort statusColor=page.StatusWarning?(ushort)0xFDA0:(ushort)0x9492;
            if(english)
            {
                int font=DeviceAscii.Width(page.Status,2)<=221-(61+badgeWidth+5)?2:1;
                PixelText(g,page.Status,221-DeviceAscii.Width(page.Status,font),font==2?30:34,font,statusColor);
            }
            else DrawChinese(g,page.Status,221-page.Status.Length*18,29,statusColor);
        }
        // Static original art is decorative, never a claim about agent activity.
        // esp8266/src/DualQuotaLayout.h, in logical 240x240 pixels.
        const int petY=54,weeklyTop=201,panelGap=8;
        g.DrawImageUnscaled(Pet.Value,64,petY);
        DrawRow(g,"5H",page.FiveHour,page.Cached,status.EpochUtc,weeklyTop-PanelHeight-panelGap);
        DrawRow(g,"Weekly",page.Weekly,page.Cached,status.EpochUtc,weeklyTop);
    }
    private static void DrawRing(Graphics g,Window window,bool cached)
    {
        PixelGeometry(g,() =>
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
        });
    }
    private const int PanelHeight=21;
    private static void DrawRow(Graphics g,string label,Window window,bool cached,long epochUtc,int y)
    {
        // GDI+ centers the stroke on the path. Keep the border inside the
        // panel so the antialias fringe never consumes a gap scanline.
        var state=g.Save();
        try {
            g.SetClip(new Rectangle(20,y,200,PanelHeight),CombineMode.Intersect);
            DrawPanel(g,new(20,y,199,PanelHeight-1),6,Panel,Outline);
        }
        finally { g.Restore(state); }
        ushort valueColor=window.HasValue?cached?(ushort)0xFDA0:(ushort)0xFFFF:(ushort)0x9492;
        var reset=window.Countdown(epochUtc);
        int centerY=y+8;
        Centered(g,label,53,centerY,2,0x9492,true);
        string value=window.Value;
        if(window.Count is double c && DeviceAscii.Width(value,1)+1>68)value=CountText(c,3);
        int valueFont=DeviceAscii.Width(value,2)+1<=68?2:1;
        int resetFont=DeviceAscii.Width(reset,2)+1<=64?2:1;
        Centered(g,value,120,centerY,valueFont,valueColor,true);
        Centered(g,reset,187,centerY,resetFont,reset=="--"?(ushort)0x9492:cached?(ushort)0xFDA0:(ushort)0x07FF,true);
        PixelGeometry(g,() =>
        {
            using var track=new SolidBrush(Track);g.FillRectangle(track,27,y+16,186,3);
            using var fill=new SolidBrush(cached?Orange:Green);
            int pixels=window.Pixels(186);if(pixels>0)g.FillRectangle(fill,27,y+16,pixels,3);
        });
    }
    // Match the firmware's TFT MC datum, Font1/Font2, and transparent x+1
    // double pass. DeviceAscii is the already-shipped pinned TFT glyph raster.
    private static void Centered(Graphics g,string text,int x,int y,int font,ushort color,bool bold=false)
    {
        int left=x-DeviceAscii.Width(text,font)/2,top=y-DeviceAscii.Height(font)/2;
        PixelGeometry(g,() =>
        {
            DeviceLanguageMirror.Text(g,text,left,top,font,color);
            if(bold)DeviceLanguageMirror.Text(g,text,left+1,top,font,color);
        });
    }
    private static void PixelText(Graphics g,string text,int x,int y,int font,ushort color) =>
        PixelGeometry(g,()=>DeviceLanguageMirror.Text(g,text,x,y,font,color));
    private static void PixelGeometry(Graphics g,Action draw)
    {
        // The mirror's caller enables antialiasing. On integer device pixels
        // that mixes ring/progress endpoints with the background. Restore
        // the graphics state before returning to curved panels and art.
        var saved=g.Save();
        try
        {
            g.SmoothingMode=SmoothingMode.None;
            g.PixelOffsetMode=PixelOffsetMode.None;
            draw();
        }
        finally { g.Restore(saved); }
    }
    // Same original fixed strokes as AntigravityQuota::zhGlyph and the
    // Mac mirror. These are the existing bounded labels, not a new font.
    private static (int x0,int y0,int x1,int y1)[] ChineseStrokes(char character)=>character switch
    {
        '未'=>[(4,4,12,4),(1,8,15,8),(8,1,8,16),(8,8,1,15),(8,8,15,15)],
        '装'=>[(2,2,4,4),(1,7,4,5),(5,1,5,8),(7,3,15,3),(11,1,11,6),(8,6,14,6),(8,7,10,9),(1,10,15,10),(8,10,2,13),(5,12,5,17),(5,17,9,15),(8,10,10,14),(13,11,10,14),(10,14,15,17)],
        '旧'=>[(2,2,2,16),(6,3,14,3),(6,3,6,16),(14,3,14,16),(6,9,14,9),(6,16,14,16)],
        '版'=>[(1,2,1,8),(5,1,5,7),(1,6,5,6),(1,8,1,15),(1,15,0,17),(1,10,5,10),(5,10,5,16),(8,3,15,1),(8,3,8,11),(8,11,6,16),(8,7,15,7),(15,7,13,13),(13,13,9,17),(9,7,12,13),(12,13,15,17)],
        '不'=>[(1,3,15,3),(9,3,2,12),(8,6,8,17),(10,8,15,13)],
        '可'=>[(1,2,15,2),(13,2,13,16),(13,16,10,16),(3,6,9,6),(3,6,3,12),(9,6,9,12),(3,12,9,12)],
        '用'=>[(3,2,14,2),(3,2,3,11),(3,11,1,17),(14,2,14,16),(14,16,12,16),(3,7,14,7),(3,12,14,12),(8,2,8,16)],
        '格'=>[(1,5,7,5),(4,1,4,17),(4,5,0,12),(4,6,7,9),(11,1,8,5),(10,3,15,3),(15,3,12,7),(9,4,15,9),(12,7,7,9),(8,11,15,11),(8,11,8,16),(15,11,15,16),(8,16,15,16)],
        '式'=>[(1,5,15,5),(10,1,10,8),(10,8,12,14),(12,14,15,16),(15,16,15,13),(13,1,15,3),(1,9,8,9),(5,9,5,15),(1,16,9,13)],
        '知'=>[(3,1,1,6),(3,3,8,3),(5,3,5,9),(1,8,8,8),(5,9,4,13),(4,13,1,16),(5,10,8,14),(10,4,15,4),(10,4,10,15),(15,4,15,15),(10,15,15,15)],
        '缓'=>[(4,1,1,6),(1,6,5,6),(6,3,1,11),(1,11,6,9),(1,15,6,13),(8,3,15,1),(8,4,9,6),(11,3,11,5),(15,3,13,6),(7,7,15,7),(7,10,15,10),(11,7,10,12),(10,12,7,17),(10,12,15,12),(15,12,12,15),(12,15,9,17),(10,12,12,15),(12,15,15,17)],
        '存'=>[(1,4,15,4),(7,1,5,6),(5,6,1,11),(4,8,4,17),(7,8,14,8),(14,8,11,11),(11,11,11,16),(11,16,9,16),(6,12,15,12)],
        _=>[]
    };
    private static void DrawChinese(Graphics g,string text,int x,int y,ushort color)
    {
        PixelGeometry(g,() =>
        {
        using var brush=new SolidBrush(Color.FromArgb(((color>>11)&31)*255/31,((color>>5)&63)*255/63,(color&31)*255/31));
        for(int i=0;i<text.Length;i++)foreach(var (x0,y0,x1,y1) in ChineseStrokes(text[i]))
        {
            int a=x0,b=y0,dx=Math.Abs(x1-a),dy=-Math.Abs(y1-b),sx=a<x1?1:-1,sy=b<y1?1:-1,error=dx+dy;
            while(true)
            {
                g.FillRectangle(brush,x+i*18+a,y+b,1,1);
                if(a==x1 && b==y1)break;
                int twice=2*error;
                if(twice>=dy){error+=dy;a+=sx;}
                if(twice<=dx){error+=dx;b+=sy;}
            }
        }
        });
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
