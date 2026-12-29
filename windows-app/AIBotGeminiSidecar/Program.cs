using System.Diagnostics;
using System.IO.Pipes;
using AIBotBridge;

string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Programs","antigravity","resources","bin","language_server.exe");
if(!File.Exists(exe)||!string.Equals(exe,Environment.GetEnvironmentVariable("ANTIGRAVITY_AGENTAPI_EXE"),
    StringComparison.OrdinalIgnoreCase))return 2;

// Only the App supplies the agentapi environment. No socket, token copy, shell or chat log.
while(true)
{
    using var pipe=new NamedPipeServerStream(GeminiChannel.Name,PipeDirection.InOut,1,
        PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    await pipe.WaitForConnectionAsync();
    using var deadline=new CancellationTokenSource(2500);
    try {
        await pipe.WriteAsync(new byte[]{GeminiChannel.Hello},deadline.Token);
        var header=new byte[18];
        await pipe.ReadExactlyAsync(header,deadline.Token);
        int length=BitConverter.ToUInt16(header,16);
        var id=new Guid(header.AsSpan(0,16));
        if(length is <1 or >GeminiChannel.MaxBytes||id==Guid.Empty)continue;
        var data=new byte[length];
        await pipe.ReadExactlyAsync(data,deadline.Token);
        var text=GeminiChannel.Utf8.GetString(data);
        byte result=GeminiChannel.Valid(text)?await Submit(id.ToString("D"),text):(byte)0;
        deadline.CancelAfter(1000);
        await pipe.WriteAsync(new byte[]{result},deadline.Token);
        // Let the client consume the result and close before disconnecting the server.
        await pipe.ReadAsync(header.AsMemory(0,1),deadline.Token);
    } catch(Exception e) when(e is IOException or OperationCanceledException or ArgumentException or InvalidOperationException) {
        // Probe, cancellation or malformed payload. Never echo any request data.
    }
}

async Task<byte> Submit(string id,string text)
{
    var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,
        RedirectStandardOutput=true,RedirectStandardError=true,
        ArgumentList={"agentapi","send-message","--as-user","--",id,text}};
    using var process=new Process{StartInfo=start};
    try { if(!process.Start())return 0; }
    catch(System.ComponentModel.Win32Exception){return 0;}
    using var limit=new CancellationTokenSource(12000);
    try {
        var output=process.StandardOutput.ReadToEndAsync(limit.Token);
        var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null,limit.Token);
        await Task.WhenAll(output,errors,process.WaitForExitAsync(limit.Token)).WaitAsync(limit.Token);
        if(process.ExitCode==0 && (await output).Contains(id,StringComparison.OrdinalIgnoreCase))return GeminiChannel.Accepted;
    } catch(OperationCanceledException) {
        try { if(!process.HasExited)process.Kill(); } catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {}
    }
    return GeminiChannel.Uncertain;
}
