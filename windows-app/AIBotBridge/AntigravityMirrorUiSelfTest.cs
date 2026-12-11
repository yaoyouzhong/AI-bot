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
            Check(page.Status=="" && page.Membership==(english?"Unknown":"未知") && !page.Cached,"healthy header and unknown membership");
            Check(page.FiveHour.Value=="94%" && page.Weekly.Value=="98%" && page.FiveHour.Pixels(928)==878 &&
                page.FiveHour.Pixels(186)==176 && page.Weekly.Pixels(186)==183,"independent integers and continuous 5H ring");
            Check(page.FiveHour.Countdown(now.ToUnixTimeSeconds())=="2h 0m" && page.Weekly.Countdown(now.ToUnixTimeSeconds())=="3d 0h" &&
                page.FiveHour.Countdown(now.AddHours(2).ToUnixTimeSeconds())=="0m" && page.Weekly.Countdown(0)=="--","real independent countdown");
            var cached=AntigravityPageRenderer.Present(fresh with {Status="unavailable",Stale=true},english);
            Check(cached.Cached && cached.Status==(english?"Cached":"缓存") && cached.FiveHour==page.FiveHour,"stale data explicitly cached");
            var zero=AntigravityPageRenderer.Present(fixture,english);
            Check(zero.FiveHour.Value=="0%" && zero.FiveHour.Pixels(928)==0 && zero.Weekly.Pixels(186)>0,"zero not missing, no weekly ring fallback");
            var counts=fresh with {Groups=[fresh.Groups[0] with {Windows=[
                new(18000,null,12345,now.AddMinutes(61),false),new(604800,null,null,now.AddDays(3),true)]}]};
            var countPage=AntigravityPageRenderer.Present(counts,english);
            Check(countPage.FiveHour.Value=="12345#" && countPage.FiveHour.Pixels(928)==0 &&
                countPage.FiveHour.Countdown(now.ToUnixTimeSeconds())=="1h 1m" && countPage.Weekly.Value=="Off" &&
                countPage.Weekly.Pixels(186)==0 && countPage.Weekly.Countdown(now.ToUnixTimeSeconds())=="--","count and disabled have no false percent");
            var onlyOtherGroups=AntigravityPageRenderer.Present(fresh with {Groups=fresh.Groups.Skip(1).ToArray()},english);
            var none=AntigravityPageRenderer.Present(null,english);
            Check(onlyOtherGroups.FiveHour==none.FiveHour && onlyOtherGroups.Weekly==none.Weekly &&
                none.FiveHour.Value=="--" && none.FiveHour.Countdown(now.ToUnixTimeSeconds())=="--","no other-group substitution");
            Check(AntigravityPageRenderer.Present(fresh with {Source="other"},english).FiveHour==none.FiveHour &&
                AntigravityPageRenderer.Present(fresh with {Status="unavailable",Stale=false},english).FiveHour==none.FiveHour,"invalid source or uncached error does not fill");
            var invalid=fresh with {Groups=[fresh.Groups[0] with {Windows=[
                new(18000,42,123,now.AddMinutes(5),false),new(604800,double.NaN,null,now.AddDays(3),false)]}]};
            Check(AntigravityPageRenderer.Present(invalid,english).FiveHour==none.FiveHour &&
                AntigravityPageRenderer.Present(invalid,english).Weekly==none.Weekly,"ambiguous and invalid values unknown");
            var duplicate=fresh with {Groups=[fresh.Groups[0],fresh.Groups[0]]};
            Check(AntigravityPageRenderer.Present(duplicate,english).FiveHour==none.FiveHour,"duplicate group not a valid observation");
            var excessive=AntigravityPageRenderer.Present(fresh with {Groups=[..fresh.Groups,fresh.Groups[0]]},english);
            Check(excessive.Status==(english?"Format?":"格式未知") && excessive.FiveHour==none.FiveHour,"excessive groups format error");
            var duplicateWindow=fresh with {Groups=[fresh.Groups[0] with {Windows=[fresh.Groups[0].Windows[0],fresh.Groups[0].Windows[0]]}]};
            Check(AntigravityPageRenderer.Present(duplicateWindow,english).FiveHour==none.FiveHour,"duplicate window not a valid observation");
            foreach(var (key,expectedEn,expectedZh) in new[]{("not_installed","No CLI","未装"),("unsupported_version","CLI old","旧版"),
                ("unavailable","Unavailable","不可用"),("unsupported_format","Format?","格式未知")})
            {
                var missing=AntigravityPageRenderer.Present(AntigravityQuota.Missing(key),english);
                Check(missing.Status==(english?expectedEn:expectedZh) && missing.StatusWarning &&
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
            for(int lang=0;lang<2;lang++)
                for(int variant=0;variant<samples.Length;variant++)
                {
                    var sample=status with {Quotas=new(null,null,samples[variant])};
                    using var page=MirrorForm.RenderSnapshot(sample,"antigravity",lang==0?"zh-CN":"en");
                    var layout=AntigravityPageRenderer.Present(samples[variant],lang==1);
                    var track=Color.FromArgb(33,32,33);var fill=layout.Cached?Color.FromArgb(255,182,0):Color.Lime;
                    Pixel(page,70,9,layout.FiveHour.Pixels(928)>66?fill:track,"5H ring, never weekly");
                    foreach(var (window,y) in new[]{(layout.FiveHour,194),(layout.Weekly,217)}) {
                        int width=window.Pixels(186);
                        Pixel(page,27,y,width>0?fill:track,"row start");
                        if(width>0)Pixel(page,26+width,y,fill,"continuous fill end");
                        if(width<186)Pixel(page,27+width,y,track,"unfilled track");
                    }
                    Pixel(page,120,120,pet.GetPixel(56,56),"shared static mascot");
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
