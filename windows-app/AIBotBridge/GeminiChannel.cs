using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace AIBotBridge;

internal static class GeminiChannel
{
    internal static string Name => "AIBot.Gemini.v1."+WindowsIdentity.GetCurrent().User!.Value;
    internal const byte Hello=71, Accepted=1, Uncertain=2;
    internal const int MaxBytes=2000;
    internal static readonly UTF8Encoding Utf8=new(false,true);
    internal static bool Valid(string text)=>!string.IsNullOrWhiteSpace(text)&&
        text.Length<=MaxBytes && !text.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')) &&
        Utf8.GetByteCount(text)<=MaxBytes;

    // A probe closes after the greeting. Sending uses one connection, one request, no retry.
    internal static async Task<string> Exchange(Guid id=default,string? text=null,Func<bool>? current=null)
    {
        bool submitted=false;
        try {
            using var pipe=new NamedPipeClientStream(".",Name,PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
            using var timeout=new CancellationTokenSource(1200);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            byte[] response=new byte[1];
            await pipe.ReadExactlyAsync(response,timeout.Token).ConfigureAwait(false);
            if(response[0]!=Hello)return "offline";
            if(text is null)return "ready";
            if(id==Guid.Empty||!Valid(text))return "failed";
            byte[] payload=new byte[18+Utf8.GetByteCount(text)];
            id.TryWriteBytes(payload);
            BitConverter.TryWriteBytes(payload.AsSpan(16),(ushort)(payload.Length-18));
            Utf8.GetBytes(text,payload.AsSpan(18));
            if(current?.Invoke()!=true)return "failed";
            timeout.CancelAfter(16000);
            submitted=true;
            await pipe.WriteAsync(payload,timeout.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(response,timeout.Token).ConfigureAwait(false);
            return response[0] switch {Accepted=>"sent",0=>"failed",_=>"unknown"};
        } catch(Exception e) when(e is IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) {
            return submitted?"unknown":"offline";
        }
    }
}
