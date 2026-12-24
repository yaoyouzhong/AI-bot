using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Run on the install worker after commit, outside the gallery reader lock.
// Never walk a live profile recursively or follow a user-supplied link.
internal static class GalleryRetention
{
    private static void TryCleanup(Action cleanup)
    {
        try { cleanup(); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or InvalidOperationException or KeyNotFoundException or NullReferenceException or NotSupportedException) {
            System.Diagnostics.Trace.TraceWarning("Gallery cleanup deferred: {0}",e.GetType().Name);
        }
    }

    private static bool Regular(string path) => (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;

    private static string CheckedPath(string root,string relative)
    {
        string path=GalleryHdPack.SafePath(root,relative);
        for(string? p=path;p!=root;p=Path.GetDirectoryName(p)){
            if(p is null||!Regular(p))throw new InvalidDataException("Unsafe gallery entry");
        }
        return path;
    }

    private static bool Matches(string file,string digest)
    {
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,128*1024,FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(input)).Equals(digest,StringComparison.OrdinalIgnoreCase);
    }

    internal static void Standard(string root,string category,string latest,GalleryInstallProgress? progress=null,int start=905,int end=999) => TryCleanup(()=>{
        if(!GalleryPack.Category(category)||!Regular(root)||!Directory.Exists(latest))return;
        string prefix=category+".backup-";
        if(!Regular(latest)||!File.Exists(Path.Combine(latest,"PACK.json")))return;
        foreach(string dir in Directory.EnumerateDirectories(root,prefix+"*")){
            if(!Guid.TryParseExact(Path.GetFileName(dir)[prefix.Length..],"N",out _)||!Regular(dir))continue;
            TryCleanup(()=>{
                string path=CheckedPath(dir,"PACK.json");
                if(new FileInfo(path).Length>2*1024*1024)return;
                var pack=JsonSerializer.Deserialize<GalleryPackManifest>(File.ReadAllBytes(path),JsonDefaults.Options);
                if(pack?.Category!=category||pack.SchemaVersion is not (1 or 2)||pack.Files is null||
                    !pack.Files.ContainsKey("catalog.json")||pack.Files.Count>8192)return;
                // The TAB5 delta reader compares manifests and guide text.
                // Keep just the most recent metadata, never a second image set.
                bool keep=dir.Equals(latest,StringComparison.OrdinalIgnoreCase);
                // Only prune older metadata that this cleaner compacted itself.
                // Other installers may still need a full backup for rollback.
                string stamp=Path.Combine(dir,".aibot-delta");
                string identity=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                if(!keep&&(!File.Exists(stamp)||!Regular(stamp)||new FileInfo(stamp).Length!=64||
                    File.ReadAllText(stamp)!=identity))return;
                int checkedFiles=0;
                foreach(var (name,hash) in pack.Files){
                    if(keep)progress?.Advance("gallery.install_standard",start,end,checkedFiles++,pack.Files.Count,true);
                    if(name!=Path.GetFileName(name)||name.Equals("PACK.json",StringComparison.OrdinalIgnoreCase))return;
                    if(keep&&!name.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase))continue;
                    if(!File.Exists(Path.Combine(dir,name)))continue;
                    string file=CheckedPath(dir,name);
                    if(Matches(file,hash))File.Delete(file);
                }
                if(keep){
                    using var output=new FileStream(stamp,FileMode.CreateNew,FileAccess.Write);
                    output.Write(System.Text.Encoding.ASCII.GetBytes(identity));
                }else if(Directory.EnumerateFileSystemEntries(dir).All(p=>p==path||p==stamp)){
                    File.Delete(stamp);
                    File.Delete(path);Directory.Delete(dir);
                }
            });
        }
    });

    internal static void Hd(string root,string category,string old,GalleryInstallProgress? progress=null) => TryCleanup(()=>{
        if(!GalleryPack.Category(category)||Path.GetDirectoryName(old)!=root||
            !Guid.TryParseExact(Path.GetFileName(old),"N",out _)||!Regular(root)||!Regular(old))return;
        bool InUse()=>new[]{"painting","calligraphy"}.Any(c=>
            string.Equals(GalleryHdPack.Current(c,root),old,StringComparison.OrdinalIgnoreCase));
        if(InUse()||GalleryHdPack.Current(category,root) is not {} active||
            !Directory.Exists(active)||!Regular(active))return;
        string sums=CheckedPath(old,"SHA256SUMS.txt");
        if(new FileInfo(sums).Length>4*1024*1024)return;
        var entries=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string line in File.ReadLines(sums)){
            if(line.Length<67||line[64..66]!="  "||!line[..64].All(Uri.IsHexDigit)||!entries.TryAdd(line[66..],line[..64]))return;
        }
        if(!entries.Remove("standard.zip")||!entries.ContainsKey("catalog.json")||!entries.ContainsKey("desktop-index.relative.json"))return;
        string catalog=CheckedPath(old,"catalog.json");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(catalog));
        if(doc.RootElement.GetProperty("category").GetString()!=category)return;
        var index=JsonSerializer.Deserialize<GalleryDesktopImages.Index>(File.ReadAllBytes(CheckedPath(old,"desktop-index.relative.json")),JsonDefaults.Options);
        if(index?.Schema!=1||index.Sources is null||index.Sources.Count==0)return;
        var mapped=index with {Sources=index.Sources.ToDictionary(x=>x.Key,x=>x.Value with {Path=GalleryHdPack.SafePath(old,x.Value.Path)})};
        string generated=CheckedPath(old,"desktop-originals.json");
        if(!File.ReadAllBytes(generated).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(mapped,JsonDefaults.Options)))return;
        var files=new List<string>();
        foreach(var (relative,digest) in entries){
            progress?.Advance("gallery.install_verify_old",880,970,files.Count,entries.Count,true);
            string file=CheckedPath(old,relative);
            if(!Matches(file,digest))return;
            files.Add(file);
        }
        if(InUse())return;
        int removed=0;
        foreach(string file in files){
            progress?.Advance("gallery.install_remove_old",970,999,removed++,files.Count,true);
            if(CheckedPath(old,Path.GetRelativePath(old,file).Replace(Path.DirectorySeparatorChar,'/'))!=file)return;
            File.Delete(file);
        }
        File.Delete(generated);File.Delete(sums);
        foreach(string dir in files.Select(f=>Path.GetDirectoryName(f)!).Distinct().OrderByDescending(x=>x.Length)){
            if(dir!=old&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
        }
        string empty=Path.Combine(old,"standard");
        if(Directory.Exists(empty)&&Regular(empty)&&!Directory.EnumerateFileSystemEntries(empty).Any())Directory.Delete(empty);
        if(!Directory.EnumerateFileSystemEntries(old).Any())Directory.Delete(old);
    });
}
