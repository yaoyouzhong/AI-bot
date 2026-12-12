using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace AIBotBridge;

// Separate outbound-only pipes. The elevated tray never accepts filenames,
// commands or image bytes from the caller. No change to the OTA/control ACL.
internal static class DeviceScreenshot
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetNamedPipeClientSessionId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint session);
    private static readonly int Session=System.Diagnostics.Process.GetCurrentProcess().SessionId;
    private const int Limit=8*1024*1024;
    private static string Name(string device)
    {
        using var identity=WindowsIdentity.GetCurrent();
        return $"AIBot.Screenshot.v1.{identity.User!.Value}.{Session}.{device}";
    }

    private static NamedPipeServerStream Create(string name)
    {
        using var identity=WindowsIdentity.GetCurrent();
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.SetOwner(identity.User!);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new(identity.User!,PipeAccessRights.Read|PipeAccessRights.Synchronize,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name,PipeDirection.Out,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,0,65536,acl);
    }

    internal static async Task ServeAsync(string device,Func<CancellationToken,Task<Bitmap>> capture,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe=Create(Name(device));
                await pipe.WaitForConnectionAsync(stop);
                if(!GetNamedPipeClientSessionId(pipe.SafePipeHandle,out uint session)||session!=Session)continue;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(38));
                byte[] bytes;
                int length;
                try
                {
                    using var image=await capture(deadline.Token);
                    bytes=await Task.Run(()=>Encode(image),deadline.Token);
                    length=bytes.Length;
                }
                catch(OperationCanceledException) when(!stop.IsCancellationRequested){bytes=[];length=-2;}
                catch(Exception ex) when(ex is IOException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException)
                {bytes=[];length=-1;}
                using var write=CancellationTokenSource.CreateLinkedTokenSource(stop);
                write.CancelAfter(TimeSpan.FromSeconds(5));
                byte[] header=new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(header,length);
                await pipe.WriteAsync(header,write.Token);
                if(length>0)await pipe.WriteAsync(bytes,write.Token);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                if(stop.IsCancellationRequested)return;
                try{await Task.Delay(500,stop);}catch(OperationCanceledException){return;}
            }
        }
    }

    private static byte[] Encode(Bitmap image)
    {
        using var stream=new MemoryStream();
        image.Save(stream,ImageFormat.Png);
        if(stream.Length>Limit)throw new IOException();
        return stream.ToArray();
    }

    internal static async Task<Bitmap> Tab5Async(Tab5ScreenPreview preview,Func<Tab5ScreenPreview.Context?> current,CancellationToken token)
    {
        var initial=current();
        if(initial is not {Available:true,Transports.Count:>0})throw new InvalidOperationException();
        var (stream,owned,previous)=preview.JoinScreenshot(initial);
        try
        {
            while(true)
            {
                token.ThrowIfCancellationRequested();
                var context=current();
                if(context is not {Available:true,Transports.Count:>0} || context.Device!=initial.Device || context.Host!=initial.Host)
                    throw new InvalidOperationException();
                if(owned)preview.Renew(stream,context);
                var snapshot=preview.UiSnapshot(stream);
                if(snapshot.Notice.Code is "closed" or "stopped" or "changed")throw new InvalidOperationException();
                if(snapshot.Frame is {} frame&&!snapshot.Stale&&!ReferenceEquals(frame,previous))
                    return Tab5ScreenPreviewForm.Render(frame);
                await Task.Delay(100,token);
            }
        }
        finally{if(owned)preview.Stop(stream);}
    }

    internal static Bitmap Esp(StatusSnapshot status,string selected,string? language)
    {
        var live=DisplayModes.ExpireCompletionNotice(status);
        return MirrorForm.RenderSnapshot(live,DisplayModes.Resolve(live,live.DisplayPolicy?.SelectedMode??selected),language);
    }

    internal static async Task<byte[]> ReadAsync(string device,CancellationToken token)
    {
        using var pipe=new NamedPipeClientStream(".",Name(device),PipeDirection.In,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(2500,token);
        byte[] header=new byte[4];
        await pipe.ReadExactlyAsync(header,token);
        int length=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(length==-2)throw new TimeoutException();
        if(length==-1)throw new InvalidOperationException();
        if(length is <24 or >Limit)throw new InvalidDataException();
        byte[] png=new byte[length];
        await pipe.ReadExactlyAsync(png,token);
        if(!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidDataException();
        return png;
    }

    internal static int Export(string[] args,string? fixture=null)
    {
        if(args.Length!=3||args[1] is not ("tab5" or "esp8266")||!args[2].EndsWith(".png",StringComparison.OrdinalIgnoreCase))
            return Fail("usage: --device-screenshot tab5|esp8266 output.png");
        try
        {
            string path=Path.GetFullPath(args[2]);
            if(File.Exists(path))return Fail("file_exists");
            if(!Directory.Exists(Path.GetDirectoryName(path)))return Fail("directory_missing");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(48));
            var png=ReadAsync(fixture??args[1],timeout.Token).GetAwaiter().GetResult();
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(png);
            Console.WriteLine(JsonSerializer.Serialize(new {ok=true,source=args[1]=="tab5"?"device-preview":"desktop-mirror",
                width=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)),height=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)),bytes=png.Length}));
            return 0;
        }
        catch(TimeoutException){return Fail("bridge_or_frame_timeout");}
        catch(OperationCanceledException){return Fail("capture_timeout");}
        catch(InvalidOperationException){return Fail("device_unavailable_or_busy");}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
        {return Fail(ex.GetType().Name);}
        static int Fail(string reason){Console.Error.WriteLine("SCREENSHOT_FAILED "+reason);return 1;}
    }
}
