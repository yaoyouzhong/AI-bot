namespace AIBotBridge;

// Actual mirror rendering, using synthetic account observations in an isolated
// native UI process. No local session sampling, CLI calls, or network traffic.
internal static class AntigravityMirrorUiSelfTest
{
    internal static void Preview(string outputPath)
    {
        var now=new DateTimeOffset(2026,12,10,12,0,0,TimeSpan.Zero);
        var status=new StatusSnapshot(1,"12:00:00",now.ToUnixTimeSeconds(),28800,now,new("idle",0),new("idle",0),
            DisplayPolicy:new("antigravity",false,15,["antigravity"]));
        var fixture=AntigravityTransportSelfTest.Fixture(now);
        using var image=new Bitmap(720,480);
        using(var g=Graphics.FromImage(image))
        {
            var samples=new[]{fixture,AntigravityQuota.Missing("unsupported_version"),fixture with {Status="unavailable",Stale=true}};
            for(int lang=0;lang<2;lang++)
                for(int variant=0;variant<samples.Length;variant++)
                {
                    var sample=status with {Quotas=new(null,null,samples[variant])};
                    using var page=MirrorForm.RenderSnapshot(sample,"antigravity",lang==0?"zh-CN":"en");
                    g.DrawImageUnscaled(page,variant*240,lang*240);
                }
        }
        var path=Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("ANTIGRAVITY_MIRROR_SELF_TEST_OK zh/en success/unsupported/cached");
    }
}
