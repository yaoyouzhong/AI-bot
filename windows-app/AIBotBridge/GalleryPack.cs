using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed record GalleryPackManifest(int SchemaVersion,string Version,string Category,int Works,int Frames,Dictionary<string,string> Files,string? Collection=null);
internal sealed record GalleryAnnualIndex(int Schema,string Category,string[] Ids);
internal readonly record struct GalleryInstallStep(string Stage,int Permille,bool Committed=false);

// Synchronous mapping on the import worker. Only changed values cross to the UI.
internal sealed class GalleryInstallProgress(Action<GalleryInstallStep> publish)
{
    private GalleryInstallStep? last;
    internal void Report(string stage,int value,bool committed=false) {
        var step=new GalleryInstallStep(stage,value,committed);
        if(step==last)return;
        last=step;
        publish(step);
    }
    internal GalleryInstallProgress Slice(int start,int end)=>new(step=>
        Report(step.Stage,start+(end-start)*step.Permille/1000));
    internal void Advance(string stage,int start,int end,long done,long total,bool committed=false)=>
        Report(stage,start+(int)(done*(end-start)/Math.Max(1,total)),committed);
}

internal static class GalleryPack
{
    // Readers see a complete category before or after the atomic directory swap.
    internal static object Gate {get;}=new();
    internal static long Revision {get;private set;}
    internal static void NotifyInstalled(){lock(Gate)Revision++;}
    private static long _revisionsRead=-1;
    private static object _contentRevisions=new{painting="",calligraphy=""};
    // A content digest changes even when an editor reuses an edition label.
    // Read once per successful import; never hash artwork on the state tick.
    internal static object ContentRevisions() {
        lock(Gate) {
            if(_revisionsRead!=Revision) {
                string Digest(string category) {
                    var manifest=Installed(category);
                    return manifest is null?"":GalleryPack.Digest(manifest);
                }
                _contentRevisions=new{painting=Digest("painting"),calligraphy=Digest("calligraphy")};
                _revisionsRead=Revision;
            }
            return _contentRevisions;
        }
    }
    internal static string Root=>Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AI-bot","DailyArt");
    internal static string Digest(GalleryPackManifest manifest) => Digest(manifest,GalleryPreferences.Full);
    internal static string Digest(GalleryPackManifest manifest,bool full) {
        if(full&&manifest.Collection!="full")return "";
        byte[] bytes=manifest.Collection!="full"?JsonSerializer.SerializeToUtf8Bytes(manifest,JsonDefaults.Options):full?
            JsonSerializer.SerializeToUtf8Bytes(new{manifest,range="full",order="annual-first-v1"},JsonDefaults.Options):
            JsonSerializer.SerializeToUtf8Bytes(new{manifest,range="annual"},JsonDefaults.Options);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
    internal static GalleryAnnualIndex ReadAnnual(string directory,string category,Tab5Gallery.Artwork[] works) {
        string path=Path.Combine(directory,"annual-index.json");if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("年度索引过大。");
        var index=JsonSerializer.Deserialize<GalleryAnnualIndex>(File.ReadAllBytes(path),JsonDefaults.Options)??throw new InvalidDataException("年度索引为空。");
        var ids=works.Select(w=>w.Id).ToHashSet(StringComparer.Ordinal);
        if(index.Schema!=1||index.Category!=category||index.Ids is null||index.Ids.Length is <1 or >2000||index.Ids.Distinct(StringComparer.Ordinal).Count()!=index.Ids.Length||index.Ids.Any(id=>!ids.Contains(id)))throw new InvalidDataException("年度索引与全量图库不一致。");
        return index;
    }
    internal static int? AnnualCount(string category,GalleryPackManifest manifest) {
        try {
            string path=Path.Combine(Root,category,"annual-index.json");
            if(manifest.Collection!="full"||!manifest.Files.TryGetValue("annual-index.json",out var expected)||new FileInfo(path).Length>1024*1024)return null;
            byte[] bytes=File.ReadAllBytes(path);
            if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected,StringComparison.OrdinalIgnoreCase))return null;
            var index=JsonSerializer.Deserialize<GalleryAnnualIndex>(bytes,JsonDefaults.Options);
            return index is not null&&index.Schema==1&&index.Category==category&&index.Ids is {Length:>0 and <=2000}&&index.Ids.Distinct(StringComparer.Ordinal).Count()==index.Ids.Length?index.Ids.Length:null;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){return null;}
    }
    internal static bool Category(string value)=>value is "painting" or "calligraphy";
    internal static string CategoryName(string value)=>value=="painting"?"每日名画":"每日书法";
    internal static GalleryPackManifest? Installed(string category,string? root=null) {
        if(!Category(category))throw new ArgumentException("Unknown gallery category");
        string path=Path.Combine(root??Root,category,"PACK.json");
        if(!File.Exists(path))return null;
        try{return JsonSerializer.Deserialize<GalleryPackManifest>(File.ReadAllText(path),JsonDefaults.Options);}
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){return null;}
    }
    internal static GalleryPackManifest Install(string archive,string? root=null,GalleryInstallProgress? progress=null,CancellationToken cancellation=default,GalleryUpdate? expected=null,bool notify=true,string? expectedCollection=null) {
        string destination=Path.GetFullPath(root??Root);Directory.CreateDirectory(destination);
        string stage=Path.Combine(destination,".install-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        try {
            using var zip=ZipFile.OpenRead(archive);
            if(zip.Entries.Count is <5 or >8192)throw new InvalidDataException("图库文件数量异常。");
            if(zip.Entries.Select(x=>x.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=zip.Entries.Count)throw new InvalidDataException("图库含重复路径。");
            foreach(var entry in zip.Entries) {
                if(!Regex.IsMatch(entry.FullName,@"^[A-Za-z0-9][A-Za-z0-9_.-]*$",RegexOptions.CultureInvariant)||entry.FullName.Contains("..")||
                   ((entry.ExternalAttributes>>16)&0xf000)==0xa000||entry.Length<1||entry.Length>16*1024*1024)
                    throw new InvalidDataException("图库含无效路径或文件。");
            }
            if(zip.Entries.Sum(x=>x.Length)>2L*1024*1024*1024)throw new InvalidDataException("图库解压大小超限。");
            var entryManifest=zip.GetEntry("PACK.json")??throw new InvalidDataException("不是 AI-bot 图库包。");
            if(entryManifest.Length>2*1024*1024)throw new InvalidDataException("图库清单过大。");
            GalleryPackManifest manifest;
            using(var input=entryManifest.Open())manifest=JsonSerializer.Deserialize<GalleryPackManifest>(input,JsonDefaults.Options)??throw new InvalidDataException("图库清单为空。");
            if(manifest.Collection is not (null or "annual" or "full")||expectedCollection is not null&&(manifest.Collection??"annual")!=expectedCollection)
                throw new InvalidDataException("图库包的年度版或全量版与当前选择不一致。原图库保持不变。");
            if(root is null&&Category(manifest.Category)&&Installed(manifest.Category)?.Collection=="full"&&manifest.Collection!="full")
                throw new InvalidDataException("已安装全量图库；年度版由索引提供，年度包不会覆盖全量图库。");
            if(expected is not null&&(manifest.Category!=expected.Category||manifest.Version!=expected.Version))
                throw new InvalidDataException("图库内置类别或版本与发布记录不一致，原图库保持不变。");
            if(manifest.SchemaVersion is not (1 or 2)||!Category(manifest.Category)||!Regex.IsMatch(manifest.Version??"",@"^\d{4}\.\d{2}\.\d{2}(?:\.\d+)?$")||
               manifest.Works is <1 or >2000||manifest.Frames is <1 or >8000||manifest.Files is null||
               !manifest.Files.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(zip.Entries.Where(x=>x.FullName!="PACK.json").Select(x=>x.FullName)))
                throw new InvalidDataException("图库清单与内容不一致。");
            foreach(string required in new[]{"catalog.json","provenance.json","selection.json","LICENSE","THIRD_PARTY_NOTICES.md"})
                if(!manifest.Files.ContainsKey(required))throw new InvalidDataException("图库缺少目录或来源声明。");
            if(manifest.SchemaVersion==2&&!manifest.Files.ContainsKey("guides.zh.json"))throw new InvalidDataException("图库缺少导读数据。");
            if(manifest.Collection=="full"&&!manifest.Files.ContainsKey("annual-index.json"))throw new InvalidDataException("全量图库缺少年度索引。");
            int done=0;
            progress?.Report("gallery.install_extract",0);
            foreach(var entry in zip.Entries) {
                cancellation.ThrowIfCancellationRequested();
                string file=Path.Combine(stage,entry.FullName);
                using(var input=entry.Open())using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write)) {
                    byte[] buffer=new byte[65536];long written=0;
                    for(int count;(count=input.Read(buffer))>0;) {
                        cancellation.ThrowIfCancellationRequested();written+=count;
                        if(written>entry.Length)throw new InvalidDataException("图库文件解压长度异常。");
                        output.Write(buffer,0,count);
                    }
                    if(written!=entry.Length)throw new InvalidDataException("图库文件不完整。");
                }
                if(entry.FullName!="PACK.json") {
                    using var input=File.OpenRead(file);string hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
                    if(!string.Equals(hash,manifest.Files[entry.FullName],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("图库校验失败："+entry.FullName);
                }
                progress?.Advance("gallery.install_extract",0,550,++done,zip.Entries.Count);
            }
            progress?.Report("gallery.install_guides",550);
            var works=JsonSerializer.Deserialize<Tab5Gallery.Artwork[]>(File.ReadAllText(Path.Combine(stage,"catalog.json")),JsonDefaults.Options)??[];
            if(works.Length!=manifest.Works||works.Select(w=>w.Id).Distinct().Count()!=works.Length||works.Any(w=>w.Category!=manifest.Category||string.IsNullOrWhiteSpace(w.Id)||string.IsNullOrWhiteSpace(w.Title)||string.IsNullOrWhiteSpace(w.Author)||w.Frames is null||w.Frames.Length is <1 or >64||w.PortraitFrames is null||w.PortraitFrames.Length!=w.Frames.Length))
                throw new InvalidDataException("作品目录无效。");
            if(manifest.Collection=="full")_=ReadAnnual(stage,manifest.Category,works);
            if(manifest.Files.ContainsKey("guides.zh.json")) {
                string guidePath=Path.Combine(stage,"guides.zh.json");
                if(new FileInfo(guidePath).Length>8*1024*1024)throw new InvalidDataException("图库导读过大。");
                using var guideDocument=JsonDocument.Parse(File.ReadAllBytes(guidePath));
                _=Tab5ArtGuides.ReadPack(guideDocument.RootElement,works);
            }
            var images=works.SelectMany(w=>w.Frames.Concat(w.PortraitFrames!)).ToArray();
            if(images.Length!=manifest.Frames||images.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=images.Length||
               !images.ToHashSet(StringComparer.Ordinal).SetEquals(manifest.Files.Keys.Where(x=>x.EndsWith(".jpg",StringComparison.Ordinal))))
                throw new InvalidDataException("作品分页与图片清单不一致。");
            done=0;
            progress?.Report("gallery.install_images",580);
            foreach(string name in images) {
                cancellation.ThrowIfCancellationRequested();
                if(new FileInfo(Path.Combine(stage,name)).Length>1048576)throw new InvalidDataException("图库图片超过设备传输上限。");
                // GDI+ filename APIs can report OutOfMemory for long Windows
                // profile paths. Let .NET open the path, then validate the stream.
                using var input=File.OpenRead(Path.Combine(stage,name));
                using var image=Image.FromStream(input,useEmbeddedColorManagement:false,validateImageData:true);
                if(image.Width!=1280||image.Height!=720||image.RawFormat.Guid!=System.Drawing.Imaging.ImageFormat.Jpeg.Guid)throw new InvalidDataException("图库图片尺寸不兼容。");
                progress?.Advance("gallery.install_images",580,900,++done,images.Length);
            }
            cancellation.ThrowIfCancellationRequested();
            if(notify)progress?.Report("gallery.install_commit",900);
            string target=Path.Combine(destination,manifest.Category),backup=target+".backup-"+Guid.NewGuid().ToString("N");
            lock(Gate) {
                cancellation.ThrowIfCancellationRequested();
                bool previous=Directory.Exists(target);if(previous)Directory.Move(target,backup);
                try{Directory.Move(stage,target);}catch{if(previous)Directory.Move(backup,target);throw;}
                if(notify)Revision++;
            }
            if(notify){
                GalleryRetention.Standard(destination,manifest.Category,backup,progress,905,999);
                progress?.Report("gallery.install_finish",1000,true);
            }return manifest;
        } finally {
            // Only this invocation's fresh staging directory can be removed.
            if(Directory.Exists(stage))Directory.Delete(stage,true);
        }
    }
}
