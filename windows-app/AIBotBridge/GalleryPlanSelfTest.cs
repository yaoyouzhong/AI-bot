using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class GalleryPlanSelfTest
{
    internal static void Run(string root, string category, string output)
    {
        GalleryPreferences.Set(true,true);
        var gallery=new Tab5Gallery(Path.Combine(root,"no-fallback"),root);
        var pack=GalleryPack.Installed(category,root) ?? throw new InvalidDataException();
        var works=gallery.Browse(category).Works;
        int start=Math.Max(0,works.Length-70);
        Directory.CreateDirectory(output);
        void Check(bool ok) { if(!ok) throw new InvalidDataException("Invalid work plan"); }
        JsonElement Call(object req,ReadOnlyMemory<byte> upload=default,int expected=200)
        {
            var reply=gallery.Handle(JsonSerializer.SerializeToElement(req),true,true,false,upload);
            if(reply.Status!=expected)throw new InvalidDataException(JsonSerializer.Serialize(reply.Body));
            return JsonSerializer.SerializeToElement(reply.Body,JsonDefaults.Options);
        }
        var scratch=Directory.CreateTempSubdirectory("work-sizes-");
        try{
            var dir=scratch.FullName;
            void Create(string name,int size){using var f=File.Create(Path.Combine(dir,name));f.SetLength(size);}
            Create("one.jpg",16);Create("two.jpg",1048576);
            int[]? Sizes(string second)=>Tab5Gallery.WorkSizes(dir,["one.jpg","two.jpg"],["two.jpg",second]);
            Check(Sizes("one.jpg") is [16,1048576,1048576,16]);
            foreach(var file in new[]{"absent.jpg","../one.jpg","one.jpg:stream.jpg","two.png"})Check(Sizes(file)==null);
            foreach(int size in new[]{0,15,1048577}){Create("bad.jpg",size);Check(Sizes("bad.jpg")==null);}
        }finally{scratch.Delete(true);}
        var catalog=Call(new{op="catalog",category,annualPrefix="1",guideBatch="1",workPlan="1"});
        Check(catalog.GetProperty("workPlan").GetInt32()==1);
        var revision=catalog.GetProperty("revision").GetString();
        var imageRevision=catalog.GetProperty("imageRevision").GetString();
        byte[] rows=new byte[works.Length*64];
        using var source=new StreamWriter(Path.Combine(output,"source.txt"),false,new UTF8Encoding(false));
        for(int i=start;i<works.Length;i++)
        {
            int pos=works.Length-1-i+start;
            var work=works[i];
            using var bytes=new MemoryStream();
            bytes.Write(Encoding.UTF8.GetBytes(work.WorkId!+"\0"));
            source.WriteLine($"{pos} {work.WorkId} {work.Frames.Length}");
            for(int j=0;j<work.Frames.Length;j++)
                foreach(var file in new[]{work.Frames[j],work.PortraitFrames![j]}){
                    bytes.Write(Convert.FromHexString(pack.Files[file]));
                    source.WriteLine(Path.Combine(root,category,file));
                }
            SHA256.HashData(bytes.ToArray(),rows.AsSpan(pos*64,32));
        }
        bool gap=Path.GetFileName(output)=="gap";
        if(gap)Array.Clear(rows,(works.Length-1)*64,64);
        string from=Convert.ToHexString(SHA256.HashData(rows)).ToLowerInvariant();
        object Summary(int offset)=>new{op="workSummary",category,revision,imageRevision,from,sha256=from,offset};
        object Plan(int n)=>new{op="workPlan",category,revision,imageRevision,from,summarySha=from,start=n};
        Call(Summary(1),rows.AsMemory(1,64),409);
        for(int offset=0;offset<rows.Length;offset+=8192){
            var chunk=rows.AsMemory(offset,Math.Min(8192,rows.Length-offset));
            Call(Summary(offset),chunk);
            if(offset==0){Call(Summary(offset),chunk);if(chunk.Length<rows.Length)Call(Plan(start),default,409);}
        }
        File.WriteAllBytes(Path.Combine(output,"rows.bin"),rows);
        File.WriteAllText(Path.Combine(output,"revision.txt"),revision);
        int batches=0;
        for(int i=start;i<works.Length;){
            var plan=Call(Plan(i));
            Check(plan.GetProperty("matched").GetInt32()==works.Length-start-(gap?1:0));
            int end=plan.GetProperty("end").GetInt32();
            int count=plan.GetProperty("bytes").GetInt32();
            var sha256=plan.GetProperty("sha").GetString();
            var reply=gallery.Handle(JsonSerializer.SerializeToElement(new{op="guideBatchRead",category,revision,from,sha256,offset=0,count}),true,true,true);
            var data=((Tab5RpcDataBody)reply.Body).Data.ToArray();
            Check(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()==sha256);
            var lines=Encoding.UTF8.GetString(data).Split('\n',StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Length==end-i && end>i && end-i<=32 && data.Length<=256*1024);
            Check(data[^1]==10 && lines.All(line=>Encoding.UTF8.GetByteCount(line)<=96*1024));
            for(int j=i;j<end;j++){
                using var doc=JsonDocument.Parse(lines[j-i]);
                var w=works[j];
                var sizes=doc.RootElement.GetProperty("sizes");
                if(sizes.ValueKind!=JsonValueKind.Array)throw new InvalidDataException($"Missing fallback sizes at index {j}");
                Check(sizes.GetArrayLength()==2*w.Frames.Length);
                for(int n=0;n<sizes.GetArrayLength();n++){
                    var file=n%2==0?w.Frames[n/2]:w.PortraitFrames![n/2];
                    var bytes=sizes[n].GetInt32();
                    Check(bytes is >=16 and <=1048576 && bytes==new FileInfo(Path.Combine(root,category,file)).Length);
                    Check(doc.RootElement.GetProperty("hashes").GetString()!.Substring(64*n,64)==pack.Files[file].ToLowerInvariant());
                }
                if(gap&&j==start){
                    Check(doc.RootElement.GetProperty("origin").GetInt32()==-1);
                    Check(doc.RootElement.GetProperty("sizes").GetArrayLength()==works[j].Frames.Length*2);
                }else Check(doc.RootElement.GetProperty("origin").GetInt32()==works.Length-1-j+start);
            }
            File.WriteAllBytes(Path.Combine(output,$"batch-{i}.bin"),data);
            File.WriteAllText(Path.Combine(output,$"batch-{i}.json"),plan.GetRawText());
            batches++;i=end;
        }
        GalleryPreferences.Set(false,true);
        Call(Plan(start),default,409);
        Console.WriteLine($"WORK_PLAN_OK {category} {start}->{works.Length} {batches} batches");
    }
}
