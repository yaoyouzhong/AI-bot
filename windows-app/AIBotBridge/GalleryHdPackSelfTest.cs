using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace AIBotBridge;
internal static class GalleryHdPackSelfTest
{
    internal static void RunUi(string output,string zip){
        Directory.CreateDirectory(output);
        var handler=new UpdateSelfTest.Handler{Reply=(_,_)=>Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("[]")})};
        using var service=new UpdateService(handler);using var form=new GalleryPackForm(service,_=>{},()=>zip);
        form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.ShowInTaskbar=false;Exception? failure=null;
        form.Shown+=async(_,_)=>{try{
            var button=(Button)form.Controls.Find("gallery-import",true).Single();var status=(Label)form.Controls.Find("gallery-state",true).Single();
            async Task Wait(Func<bool> predicate){var end=DateTime.UtcNow.AddMinutes(5);while(!predicate()){if(DateTime.UtcNow>end)throw new TimeoutException(status.Text);await Task.Delay(10);}}
            var bar=(ProgressBar)form.Controls.Find("gallery-progress",true).Single();
            // A manual offscreen form skips the production initial height adjustment.
            var body=(Panel)form.Controls.Find("gallery-content",true).Single();
            form.Height+=Math.Max(0,body.DisplayRectangle.Height-body.ClientSize.Height)+bar.Height+bar.Margin.Vertical;
            var stages=new HashSet<string>();
            status.TextChanged+=(_,_)=>{
                if(!bar.Visible||!status.Text.Contains('%'))return;
                // Keep the native bar granular, but never round a partial step up to 100%.
                var percent=System.Text.RegularExpressions.Regex.Match(status.Text,@"(?<![\d.,])(\d{1,3})%");
                if(!percent.Success||int.Parse(percent.Groups[1].Value)!=bar.Value/10)
                    failure=new Exception($"Unexpected install percentage at {bar.Value}: {status.Text}");
                string? phase=status.Text.Contains("检查图片尺寸")?"check":status.Text.Contains("清理旧版高清图")?"cleanup":null;
                if(phase is null||!stages.Add(phase))return;
                var client=form.RectangleToScreen(form.ClientRectangle);
                foreach(var item in new Control[]{bar,status,button}) {
                    var bounds=item.RectangleToScreen(item.ClientRectangle);
                    if(!client.Contains(bounds)||client.Bottom-bounds.Bottom<16)throw new Exception("Gallery footer clipped or too close to the edge: "+item.Name);
                }
                using var preview=new Bitmap(form.Width,form.Height);form.DrawToBitmap(preview,new(Point.Empty,form.Size));
                preview.Save(Path.Combine(output,"hd-import-"+phase+".png"));
            };
            await Wait(()=>button.Enabled);button.PerformClick();await Wait(()=>button.Enabled&&status.Text.Contains("高清版"));
            if(form.OperationError is not null||GalleryHdPack.Installed("painting") is null||form.Controls.Find("painting-status",true).Single().Text!="已安装"||form.Controls.Find("painting-hd",true).Single().Visible)throw new Exception("HD import UI readback failed");
            button.PerformClick();await Wait(()=>button.Enabled);
            if(form.OperationError is not null||stages.Count!=2)throw new Exception("Upgrade progress missing");
            using var capture=new Bitmap(form.Width,form.Height);form.DrawToBitmap(capture,new(Point.Empty,form.Size));capture.Save(Path.Combine(output,"hd-import-complete.png"));
        }catch(Exception ex){failure=ex;}finally{form.Close();}};
        Application.Run(form);if(failure is not null)throw failure;Console.WriteLine("HD_IMPORT_UI_OK button -> install -> active status");
    }
    internal static async Task Run(string output,string delivery){
        Directory.CreateDirectory(output);string root=Path.Combine(output,"installed");
        void Check(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
        byte[] jpeg;using(var image=new Bitmap(32,32)){using var g=Graphics.FromImage(image);g.Clear(Color.Blue);using var m=new MemoryStream();image.Save(m,System.Drawing.Imaging.ImageFormat.Jpeg);jpeg=m.ToArray();}
        byte[] standard=GalleryUpdateSelfTest.Package("painting","2026.10.16","高清测试作品");
        byte[] preview;using(var a=new ZipArchive(new MemoryStream(standard)))using(var stream=a.GetEntry("work.jpg")!.Open()){using var m=new MemoryStream();stream.CopyTo(m);preview=m.ToArray();}
        string previewHash=Convert.ToHexString(SHA256.HashData(preview));
        string hash=Convert.ToHexString(SHA256.HashData(jpeg));
        var index=new GalleryDesktopImages.Index(1,new(){{"source",new("作品/a.jpg",hash,32,32)}},[new("painting","fixture","one","work.jpg",previewHash,32,32,[new("source",[0,0,32,32],[0,0,32,32],0)])]);
        string Package(string file,string? extra=null,bool corrupt=false,bool mismatch=false){
            var files=new Dictionary<string,byte[]>{{"standard.zip",mismatch?GalleryUpdateSelfTest.Package("calligraphy","2026.10.16","不匹配"):standard},{"catalog.json",Encoding.UTF8.GetBytes("{\"schema\":1,\"category\":\"painting\",\"edition\":\"test\",\"works\":[{}]}")},{"desktop-index.relative.json",JsonSerializer.SerializeToUtf8Bytes(index,JsonDefaults.Options)},{"作品/a.jpg",jpeg}};
            if(extra is not null)files[extra]=jpeg;
            string sums=string.Join("\n",files.Select(p=>Convert.ToHexString(SHA256.HashData(p.Value))+"  "+p.Key));
            if(corrupt)files["作品/a.jpg"]=[1,2,3];
            using var a=ZipFile.Open(file,ZipArchiveMode.Create);foreach(var p in files){using var st=a.CreateEntry("pack/"+p.Key).Open();st.Write(p.Value);}using(var st=a.CreateEntry("pack/SHA256SUMS.txt").Open())st.Write(Encoding.UTF8.GetBytes(sums));return file;
        }
        var good=Package(Path.Combine(output,"good.zip"));var installed=GalleryHdPack.Install(good,root);string old=GalleryHdPack.Current("painting",root)!;
        Check(!File.Exists(Path.Combine(old,"standard.zip")),"Installed HD materials retained an unnecessary second copy of the standard archive");
        var work=new Tab5Gallery.Artwork("fixture","painting","test","a","test","test",["work.jpg"],"one");var page=new Tab5Gallery.BrowserPage(work,null,preview);
        using(var image=(await new GalleryDesktopImages(Path.Combine(old,"desktop-originals.json")).LoadAsync(page,0,default))?.Image)Check(image is not null,"Imported relative source not decoded");
        int n=0;foreach(string bad in new[]{"../escape.jpg","C:/escape.jpg","作品/A.jpg","aux.jpg","作品/a.jpg:stream"}){
            try{GalleryHdPack.Install(Package(Path.Combine(output,$"bad{n++}.zip"),bad),root);throw new Exception("Unsafe archive accepted: "+bad);}catch(InvalidDataException){}
            Check(GalleryHdPack.Current("painting",root)==old,"Bad input replaced good import");
        }
        try{GalleryHdPack.Install(Package(Path.Combine(output,"corrupt.zip"),corrupt:true),root);throw new Exception("Bad hash accepted");}catch(InvalidDataException){}
        using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{GalleryHdPack.Install(good,root,cancellation:cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}}
        Check(GalleryHdPack.Current("painting",root)==old&&Directory.GetDirectories(root).Length==2,"Failure leaked staged material or changed current");
        try{GalleryHdPack.Install(Package(Path.Combine(output,"mismatch.zip"),mismatch:true),root);throw new Exception("Mismatched embedded gallery accepted");}catch(InvalidDataException){}
        using(var cancel=new CancellationTokenSource()){
            try{GalleryHdPack.Install(good,root,new GalleryInstallProgress(v=>{if(v.Stage=="gallery.install_commit"&&!v.Committed)cancel.Cancel();}),cancel.Token);throw new Exception("Late cancel ignored");}catch(OperationCanceledException){}
        }
        string pointer=Path.Combine(root,"painting.current");File.SetAttributes(pointer,FileAttributes.ReadOnly);
        try{try{GalleryHdPack.Install(good,root);throw new Exception("Expected pointer failure");}catch(UnauthorizedAccessException){}}
        finally{File.SetAttributes(pointer,FileAttributes.Normal);}
        Check(GalleryHdPack.Current("painting",root)==old&&GalleryPack.Installed("painting",Path.Combine(root,"standard-gallery"))?.Version=="2026.10.16","Rollback changed installed gallery");
        Check(File.Exists(Path.Combine(old,"作品","a.jpg")),"Rollback removed old source");
        var steps=new List<GalleryInstallStep>();
        var fresh=GalleryHdPack.Install(good,root,new GalleryInstallProgress(steps.Add));
        Check(steps.First().Permille==0&&steps.Last().Permille==1000&&steps.Take(steps.Count-1).All(s=>s.Permille<1000)
            &&steps.Zip(steps.Skip(1)).All(p=>p.First.Permille<=p.Second.Permille),"Install progress regressed or completed early");
        foreach(string stage in new[]{"hd","index","extract","guides","images","pages","commit","standard","verify_old","remove_old","finish"})
            Check(steps.Any(s=>s.Stage=="gallery.install_"+stage),"Missing gallery phase: "+stage);
        Check(steps.Where(s=>s.Stage is "gallery.install_standard" or "gallery.install_verify_old" or "gallery.install_remove_old").All(s=>s.Committed),"Cleanup before commit");
        Console.WriteLine("GALLERY_PROGRESS_OK "+string.Join(",",steps.GroupBy(s=>s.Stage).Select(g=>g.Key+"="+g.First().Permille+".."+g.Last().Permille)));
        Check(!Directory.Exists(old)&&File.Exists(Path.Combine(fresh.Directory,"作品","a.jpg")),"HD replacement left an obsolete original or removed the new one");
        string normal=Path.Combine(root,"standard-gallery");
        string previous=Directory.GetDirectories(normal,"painting.backup-*").Single();
        Check(!Directory.EnumerateFiles(previous,"*.jpg").Any()&&File.Exists(Path.Combine(previous,"guides.zh.json")),"Device delta backup must retain text only");
        GalleryRetention.Hd(root,"painting",fresh.Directory);
        Check(File.Exists(Path.Combine(fresh.Directory,"作品","a.jpg")),"Cleanup removed current HD source");
        string extra=Path.Combine(fresh.Directory,"personal.jpg");
        File.WriteAllText(extra,"preserve");
        var third=GalleryHdPack.Install(good,root);
        Check(File.ReadAllText(extra)=="preserve"&&!File.Exists(Path.Combine(fresh.Directory,"作品","a.jpg")),"User file removed or old HD retained");
        Check(!Directory.Exists(previous)&&Directory.GetDirectories(normal,"painting.backup-*").Length==1,"Delta backups accumulated");
        string changed=Path.Combine(third.Directory,"作品","a.jpg");
        File.WriteAllText(changed,"edited");
        GalleryHdPack.Install(good,root);
        Check(File.ReadAllText(changed)=="edited","Modified artwork removed");
        Console.WriteLine("GALLERY_RETENTION_OK rollback, protected current, bounded standard metadata, verified HD cleanup, extra and edited files");
        // Exercise default loader hot activation, replacement, and fallback within the isolated public self-test profile.
        var live=new GalleryDesktopImages();GalleryHdPack.Install(good);
        using(var image=(await live.LoadAsync(page,0,default))?.Image)Check(image is not null,"Default loader did not activate imported content");
        var replacement=GalleryHdPack.Install(good);File.Delete(Path.Combine(replacement.Directory,"作品","a.jpg"));
        Check(await live.LoadAsync(page,0,default) is null,"Replacement/missing source did not fall back");
        Console.WriteLine("HD_IMPORT_FIXTURES_OK relative paths, hashes, traversal, collisions, cancellation, replacement, fallback");
        if(delivery.EndsWith("fixture-only",StringComparison.Ordinal))return;
        foreach(string category in new[]{"Painting","Calligraphy"}){
            var result=GalleryHdPack.Install(Path.Combine(delivery,$"AI-bot-Gallery-HD-{category}-2026.10.16.zip"),root);
            Check(result.Works==366,"Actual work inventory differs");
            Check(GalleryPack.Installed(result.Category,Path.Combine(root,"standard-gallery"))?.Works==366,"Full HD package failed to install standard catalogue");
            var mapped=JsonSerializer.Deserialize<GalleryDesktopImages.Index>(File.ReadAllBytes(Path.Combine(result.Directory,"desktop-originals.json")),JsonDefaults.Options)!;
            Check(mapped.Sources.Values.All(s=>File.Exists(s.Path)&&s.Path.StartsWith(result.Directory)),"Portable paths unresolved");
            Console.WriteLine($"HD_IMPORT_ACTUAL_OK {category} works={result.Works} sources={mapped.Sources.Count} pages={mapped.Pages.Length}");
        }
        Check(GalleryHdPack.Installed("painting",root)?.Works==366&&GalleryHdPack.Installed("calligraphy",root)?.Works==366,"Categories overwrote each other");
    }
}
