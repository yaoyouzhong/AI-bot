namespace AIBotBridge;

// Actual mirror rendering, using synthetic account observations in an isolated
// native UI process. No local session sampling, CLI calls, or network traffic.
internal static class AntigravityMirrorUiSelfTest
{
    internal static void Logic()
    {
        var now=new DateTimeOffset(2026,12,10,12,0,0,TimeSpan.Zero);
        var fixture=AntigravityTransportSelfTest.Fixture(now);
        var fresh=fixture with {Groups=[fixture.Groups[0] with {Windows=[
            new(18000,94.679,null,now.AddHours(2),false),new(604800,98.67,null,now.AddDays(3),false)]},fixture.Groups[1],fixture.Groups[2]]};
        void Check(bool ok,string name){if(!ok)throw new InvalidOperationException("Gemini mirror: "+name);}
        foreach(bool english in new[]{false,true})
        {
            var page=AntigravityPageRenderer.Present(fresh,english);
            Check(page.Status=="" && !page.Cached,"healthy header hides unknown membership");
            Check(page.FiveHour.Value=="95%" && page.Weekly.Value=="99%" && page.RingPixels==12 &&
                page.FiveHour.Pixels(186)==176 && page.Weekly.Pixels(186)==183,"rounded labels and raw Weekly ring");
            Check(page.FiveHour.Countdown(now.ToUnixTimeSeconds())=="2h 0m" && page.Weekly.Countdown(now.ToUnixTimeSeconds())=="3d 0h" &&
                page.FiveHour.Countdown(now.AddHours(2).ToUnixTimeSeconds())=="0m" && page.Weekly.Countdown(0)=="--","real independent countdown");
            var cached=AntigravityPageRenderer.Present(fresh with {Status="unavailable",Stale=true},english);
            Check(cached.Cached && cached.Status==(english?"Cached":"缓存") && cached.FiveHour==page.FiveHour,"stale data explicitly cached");
            var zero=AntigravityPageRenderer.Present(fixture,english);
            Check(zero.FiveHour.Value=="0%" && zero.RingPixels==327 && zero.Weekly.Pixels(186)>0,"zero 5H does not suppress Weekly");
            foreach(var (weekly,span) in new (double?,int)[]{(100,0),(95,46),(5,881),(0,928),(null,0),(92.5,69)})
            {
                var probe=fresh with {Groups=[fresh.Groups[0] with {Windows=[
                    new(18000,92.497,null,null,false),new(604800,weekly,null,null,false)]}]};
                var shown=AntigravityPageRenderer.Present(probe,english);
                Check(shown.RingPixels==span && shown.FiveHour.Value=="92%" &&
                      (weekly!=92.5 || shown.Weekly.Value=="93%"),"weekly-only ring and half-up rounding");
                Check(AntigravityPageRenderer.Present(probe with {Stale=true},english).RingPixels==span,"cached weekly ring");
            }
            var counts=fresh with {Groups=[fresh.Groups[0] with {Windows=[
                new(18000,null,12345,now.AddMinutes(61),false),new(604800,null,null,now.AddDays(3),true)]}]};
            var countPage=AntigravityPageRenderer.Present(counts,english);
            Check(countPage.FiveHour.Value=="12345#" && countPage.RingPixels==0 &&
                countPage.FiveHour.Countdown(now.ToUnixTimeSeconds())=="1h 1m" && countPage.Weekly.Value=="Off" &&
                countPage.Weekly.Pixels(186)==0 && countPage.Weekly.Countdown(now.ToUnixTimeSeconds())=="--","count and disabled have no false percent");
            var onlyOtherGroups=AntigravityPageRenderer.Present(fresh with {Groups=fresh.Groups.Skip(1).ToArray()},english);
            var none=AntigravityPageRenderer.Present(null,english);
            Check(onlyOtherGroups.FiveHour==none.FiveHour && onlyOtherGroups.Weekly==none.Weekly &&
                none.Status=="" && none.FiveHour.Value=="--" && none.FiveHour.Countdown(now.ToUnixTimeSeconds())=="--","no other-group substitution");
            Check(AntigravityPageRenderer.Present(fresh with {Source="other"},english).FiveHour==none.FiveHour &&
                AntigravityPageRenderer.Present(fresh with {Status="unavailable",Stale=false},english).FiveHour==none.FiveHour,"invalid source or uncached error does not fill");
            var invalid=fresh with {Groups=[fresh.Groups[0] with {Windows=[
                new(18000,42,123,now.AddMinutes(5),false),new(604800,double.NaN,null,now.AddDays(3),false)]}]};
            Check(AntigravityPageRenderer.Present(invalid,english).FiveHour==none.FiveHour &&
                AntigravityPageRenderer.Present(invalid,english).Weekly==none.Weekly,"ambiguous and invalid values unknown");
            var duplicate=fresh with {Groups=[fresh.Groups[0],fresh.Groups[0]]};
            Check(AntigravityPageRenderer.Present(duplicate,english).FiveHour==none.FiveHour,"duplicate group not a valid observation");
            var excessive=AntigravityPageRenderer.Present(fresh with {Groups=[..fresh.Groups,fresh.Groups[0]]},english);
            Check(excessive.Status==(english?"Format?":"格式不可用") && excessive.FiveHour==none.FiveHour,"excessive groups format error");
            var duplicateWindow=fresh with {Groups=[fresh.Groups[0] with {Windows=[fresh.Groups[0].Windows[0],fresh.Groups[0].Windows[0]]}]};
            Check(AntigravityPageRenderer.Present(duplicateWindow,english).FiveHour==none.FiveHour,"duplicate window not a valid observation");
            foreach(var (key,expectedEn,expectedZh) in new[]{("not_installed","No CLI","未装"),("unsupported_version","CLI old","旧版"),
                ("unavailable","Unavailable","不可用"),("unsupported_format","Format?","格式不可用")})
            {
                var missing=AntigravityPageRenderer.Present(AntigravityQuota.Missing(key),english);
                Check(missing.Status==(english?expectedEn:expectedZh) &&
                    missing.FiveHour==none.FiveHour && missing.Weekly==none.Weekly,"error label "+key);
            }
        }
        Console.WriteLine("ANTIGRAVITY_MIRROR_LOGIC_SELF_TEST_OK bilingual fresh/cache/zero/count/off/unknown/error/other-groups");
    }
    internal static void Preview(string outputPath)
    {
        Logic();
        var now=new DateTimeOffset(2026,12,10,12,0,0,TimeSpan.Zero);
        var status=new StatusSnapshot(1,"12:00:00",now.ToUnixTimeSeconds(),28800,now,new("idle",0),new("idle",0),
            DisplayPolicy:new("antigravity",false,15,["antigravity"]));
        var fixture=AntigravityTransportSelfTest.Fixture(now);
        var fresh=fixture with {Groups=[fixture.Groups[0] with {Windows=[
            new(18000,94.679,null,now.AddHours(2),false),new(604800,98.67,null,now.AddDays(3),false)]},fixture.Groups[1],fixture.Groups[2]]};
        var count=fresh with {Groups=[fresh.Groups[0] with {Windows=[
            new(18000,null,12345,now.AddMinutes(61),false),new(604800,null,null,null,true)]}]};
        var samples=new[]{fresh,fresh with {Status="unavailable",Stale=true},fixture,count,
            fresh with {Groups=fresh.Groups.Skip(1).ToArray()},AntigravityQuota.Missing("not_installed"),
            AntigravityQuota.Missing("unsupported_version"),AntigravityQuota.Missing("unavailable"),
            AntigravityQuota.Missing("unsupported_format"),AntigravityQuota.Missing("unknown")};
        using var image=new Bitmap(1200,960);
        using(var g=Graphics.FromImage(image))
        using(var petStream=typeof(AntigravityPageRenderer).Assembly.GetManifestResourceStream("AIBotBridge.StarlightPet")!)
        using(var pet=new Bitmap(petStream))
        {
            void Pixel(Bitmap page,int x,int y,Color expected,string name)
            {
                if(page.GetPixel(x,y).ToArgb()!=expected.ToArgb())throw new InvalidOperationException("Gemini mirror pixels: "+name);
            }
            // Exact device font mask and two-pass foreground; no host font
            // substitution or antialias fringe is allowed in these glyphs.
            void Ink(Bitmap page,string value,int left,int top,int font,ushort rgb,bool bold,string name)
            {
                var glyphs=DeviceAscii.Raster(value,font,rgb);
                int width=DeviceAscii.Width(value,font),height=DeviceAscii.Height(font);
                var color=Color.FromArgb(((rgb>>11)&31)*255/31,((rgb>>5)&63)*255/63,(rgb&31)*255/31);
                for(int y=0;y<height;y++)for(int x=0;x<width+(bold?1:0);x++)
                {
                    bool expected=(x<width && glyphs[y*width+x]!=0) ||
                        (bold && x>0 && glyphs[y*width+x-1]!=0);
                    bool actual=page.GetPixel(left+x,top+y).ToArgb()==color.ToArgb();
                    if(actual!=expected)throw new InvalidOperationException("Gemini device glyph mask: "+name);
                }
            }
            void CenterInk(Bitmap page,string value,int x,int y,int font,ushort rgb,bool bold,string name) =>
                Ink(page,value,x-DeviceAscii.Width(value,font)/2,y-DeviceAscii.Height(font)/2,font,rgb,bold,name);
            for(int lang=0;lang<2;lang++)
                for(int variant=0;variant<samples.Length;variant++)
                {
                    var sample=status with {Quotas=new(null,null,samples[variant])};
                    using var page=MirrorForm.RenderSnapshot(sample,"antigravity",lang==0?"zh-CN":"en");
                    var layout=AntigravityPageRenderer.Present(samples[variant],lang==1);
                    var track=Color.FromArgb(33,32,33);var fill=layout.Cached?Color.FromArgb(255,182,0):Color.Lime;
                    for(int x=4;x<236;x++)Pixel(page,x,9,x-4<layout.RingPixels?fill:track,"Weekly used ring");
                    foreach(var (window,y) in new[]{(layout.FiveHour,188),(layout.Weekly,217)}) {
                        int width=window.Pixels(186);
                        Pixel(page,27,y,width>0?fill:track,"row start");
                        if(width>0)Pixel(page,26+width,y,fill,"continuous fill end");
                        if(width<186)Pixel(page,27+width,y,track,"unfilled track");
                    }
                    // The complete former badge rectangle must be black in every observation.
                    for(int y=28;y<49;y++)for(int x=52;x<127;x++)
                        Pixel(page,x,y,Color.Black,"no membership text or border");
                    if(variant==0)
                    {
                        using var logoStream=typeof(AntigravityPageRenderer).Assembly.GetManifestResourceStream("AIBotBridge.GeminiMirrorLogo")!;
                        using var logo=new Bitmap(logoStream);
                        for(int y=0;y<36;y++)for(int x=0;x<36;x++)
                            Pixel(page,16+x,20+y,logo.GetPixel(x,y),"R3 mark without provider text");
                        foreach(var (label,value,reset,y) in new[]{
                            ("5H","95%","2h 0m",172),("Weekly","99%","3d 0h",201)})
                        {
                            CenterInk(page,label,53,y+8,2,0x9492,true,"label "+label);
                            CenterInk(page,value,120,y+8,2,0xFFFF,true,"value "+label);
                            CenterInk(page,reset,187,y+8,2,0x07FF,true,"reset "+label);
                        }
                    }
                    Pixel(page,120,110,pet.GetPixel(56,56),"shared static mascot");
                    for(int y=166;y<172;y++)for(int x=20;x<220;x++)Pixel(page,x,y,Color.Black,"mascot clearance");
                    for(int y=193;y<201;y++)for(int x=20;x<220;x++)Pixel(page,x,y,Color.Black,"eight clear rows");
                    if(layout.Status=="")Pixel(page,200,37,Color.Black,"no redundant healthy status");
                    g.DrawImageUnscaled(page,variant%5*240,(lang*2+variant/5)*240);
                }
        }
        var path=Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("ANTIGRAVITY_MIRROR_SELF_TEST_OK 20 native frames zh/en and ring/row/pet/header pixel assertions");
    }
}
