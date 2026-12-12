using System.Security.Cryptography;
using System.Text.Json;
using System.Diagnostics;

namespace AIBotBridge;

internal static class DeviceScreenshotSelfTest
{
    internal static async Task RunAsync(string directory)
    {
        static void Check(bool pass,string name){if(!pass)throw new InvalidOperationException(name);}
        Directory.CreateDirectory(directory);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var model=new Tab5ScreenPreview();
        var context=new Tab5ScreenPreview.Context("fixture","test",["USB"]);
        void Deliver()
        {
            var command=JsonSerializer.SerializeToElement(model.Command);
            var root=new Dictionary<string,object>{{"streamId",command.GetProperty("streamId").GetString()!},
                {"requestId",command.GetProperty("requestId").GetString()!},{"op","begin"}};
            Check(model.Receive(JsonSerializer.SerializeToElement(root),[],context,"fixture","USB").Status==200,"begin");
            var encoded=new List<byte>();
            for(int left=640*360;left>0;left-=32767){
                int run=Math.Min(32767,left)|32768;
                encoded.AddRange([(byte)run,(byte)(run>>8),0xe0,7]);
            }
            byte[] data=encoded.ToArray();
            root["op"]="frame";root["width"]=640;root["height"]=360;root["encoding"]="rgb565-rle1";
            root["size"]=data.Length;root["sha256"]=Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();root["offset"]=0;
            Check(model.Receive(JsonSerializer.SerializeToElement(root),data,context,"fixture","USB").Status==200,"frame");
        }

        var first=DeviceScreenshot.Tab5Async(model,()=>context,limit.Token);
        Deliver();
        using(var image=await first)Check(image.Width==640&&image.Height==360&&image.GetPixel(0,0).G==255,"TAB5 pixels");
        Check(model.Command is null,"one-shot released");
        var viewer=model.Start(context);model.Renew(viewer,context);Deliver();
        var joined=DeviceScreenshot.Tab5Async(model,()=>context,limit.Token);
        Check(!joined.IsCompleted,"old frame not exported");
        await Task.Delay(1100,limit.Token);model.Renew(viewer,context);Deliver();
        using(var image=await joined)Check(model.Snapshot(viewer).Frame is not null,"viewer preserved");
        model.Stop(viewer);
        var changed=DeviceScreenshot.Tab5Async(model,()=>context,limit.Token);
        context=context with {Host="changed"};
        try{using var image=await changed;throw new Exception("wrong host");}catch(InvalidOperationException){}
        Check(model.Command is null,"changed host release");
        try{using var image=await DeviceScreenshot.Tab5Async(model,()=>null,limit.Token);throw new Exception("offline");}catch(InvalidOperationException){}
        using(var cancel=new CancellationTokenSource(80)){
            try{using var image=await DeviceScreenshot.Tab5Async(model,()=>context,cancel.Token);throw new Exception("timeout");}
            catch(OperationCanceledException){}
        }
        Check(model.Command is null,"timeout release");

        var now=DateTimeOffset.Now;
        var status=new StatusSnapshot(1,"12:00",now.ToUnixTimeSeconds(),0,now,new("idle",null),new("idle",null));
        string fixtureId=Guid.NewGuid().ToString("N"),name="fixture-"+fixtureId;
        int call=0;
        var server=DeviceScreenshot.ServeAsync(name,async token=>{
            switch(++call){
                case 1:throw new InvalidOperationException();
                case 2:
                    var next=DeviceScreenshot.Tab5Async(model,()=>context,token);
                    Deliver();return await next;
                default:return DeviceScreenshot.Esp(status,"antigravity","en");
            }
        },limit.Token);
        try
        {
            if(server.IsFaulted)await server;
            try{await DeviceScreenshot.ReadAsync(name,limit.Token);throw new Exception("missing failure");}catch(InvalidOperationException){}
            foreach(string device in new[]{"tab5","esp8266"})
            {
                var path=Path.GetFullPath(Path.Combine(directory,device+"-fixture.png"));
                var info=new ProcessStartInfo(Environment.ProcessPath!){
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
                };
                if(Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                    info.ArgumentList.Add(typeof(Program).Assembly.Location);
                foreach(string arg in new[]{"--self-test-device-screenshot-client",fixtureId,device,path})info.ArgumentList.Add(arg);
                using var child=Process.Start(info)??throw new IOException();
                await child.WaitForExitAsync(limit.Token);
                Check(child.ExitCode==0,"isolated CLI export "+child.StandardError.ReadToEnd());
                var bytes=File.ReadAllBytes(path);
                using var input=new MemoryStream(bytes);
                using var image=new Bitmap(input);
                var receipt=JsonSerializer.Deserialize<JsonElement>(child.StandardOutput.ReadToEnd());
                Check(receipt.GetProperty("source").GetString()==(device=="tab5"?"device-preview":"desktop-mirror")&&
                    receipt.GetProperty("bytes").GetInt32()==bytes.Length,"source and byte count");
                Check(device=="tab5"?image.Size==new Size(640,360)&&image.GetPixel(5,4).G==255:image.Size==new Size(240,240),"PNG "+device);
                using var duplicate=Process.Start(info)??throw new IOException();
                await duplicate.WaitForExitAsync(limit.Token);
                Check(duplicate.ExitCode!=0&&duplicate.StandardError.ReadToEnd().Contains("file_exists")&&
                    File.ReadAllBytes(path).SequenceEqual(bytes),"overwrite blocked");
            }
        }
        finally{limit.Cancel();await server;}
        Console.WriteLine("DEVICE_SCREENSHOT_OK synthetic TAB5 RGB565, fresh frame, viewer preserved, offline, host change, cancellation, named pipe recovery, cross-process CLI, ESP mirror, PNG and no overwrite");
    }
}
