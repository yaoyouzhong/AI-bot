using System.Buffers.Binary;
using System.Text;

namespace AIBotBridge;

// One mailbox RPC, serialized with status traffic on the existing GATT session.
// Every request keeps VoiceAsync's nonce, HMAC, AES-GCM, session and time checks.
internal sealed class Tab5BleVoice(
    Func<CancellationToken,Task<byte[]>> read,
    Func<byte[],CancellationToken,Task> write,
    Func<string,string,byte[],CancellationToken,Task<(int Status,byte[]? Packet)>> handle,
    int mtu, int maximumResponse=12288, int deadlineSeconds=12, int fragmentSize=480, int responseChunk=0,string transportMode="read/ack",int maximumRequest=12288,Func<bool>? bulkPriority=null,Func<long>? clock=null,Action<string>? responseAccepted=null,Func<CancellationToken,Task<byte[]>>? poll=null)
{
    // PumpAsync owns the asynchronous flow. The same lease follows a reply
    // through the USB gate and every GATT batch, including recovery writes.
    private sealed class Delivery { internal Func<bool>? Valid; }
    private static readonly AsyncLocal<Delivery?> CurrentDelivery=new();
    internal static void BindDelivery(Func<bool> valid)
    {
        var delivery=CurrentDelivery.Value??throw new IOException("No mailbox writer");
        delivery.Valid=valid;
    }
    internal static void CheckDelivery()
    {
        if(CurrentDelivery.Value?.Valid?.Invoke()==false)throw new IOException("Mailbox response revoked");
    }
    private uint _completed;
    internal long LastActive {get;private set;}
    internal uint CompletedCount {get;private set;}
    internal string Progress {get;private set;}="idle";
    internal string Timing {get;private set;}="pending";
    internal Tab5BleRpcTiming? LastTiming {get;private set;}
    private int _bulkActive,_interactiveActive;
    private long _interactiveCompletedAt;
    private long _bulkCompletedAt;
    private long Now=>clock?.Invoke()??Environment.TickCount64;
    internal bool ExchangeActive=>Volatile.Read(ref _interactiveActive)!=0;
    internal bool BulkActive=>Volatile.Read(ref _bulkActive)!=0;
    internal bool BulkPriorityActive(long now) {
        long completed=Interlocked.Read(ref _bulkCompletedAt);
        return BulkActive||completed>0&&now>=completed&&now-completed<1000;
    }
    // Short control/credential replies need the same ATT protection as bulk.
    // Only a new completed request renews the 500ms gap, never idle/duplicate polls.
    internal bool InteractivePriorityActive(long now) {
        long completed=Interlocked.Read(ref _interactiveCompletedAt);
        return Volatile.Read(ref _interactiveActive)!=0||BulkPriorityActive(now)||
            completed>0&&now>=completed&&now-completed<500;
    }
    internal async Task<bool> PumpAsync(CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(deadlineSeconds));
        long started=Now;
        Progress="read mailbox";
        byte[] part;
        try {part=await (poll??read)(deadline.Token);}
        catch(OperationCanceledException ex) when(!token.IsCancellationRequested) {
            // No request header was read and no fragment cursor has advanced.
            throw new Tab5BleMailboxPollTimeout(ex);
        }
        token=deadline.Token;
        if(part.Length<8)throw new IOException("BLE voice header truncated");
        uint id=BinaryPrimitives.ReadUInt32LittleEndian(part);
        if(id==0)return false;
        LastActive=Now;
        if(id==_completed)return true;
        int total=BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(6));
        if(total<124||total>maximumRequest)throw new IOException("BLE voice length invalid");
        var request=new byte[total];int offset=0;
        Volatile.Write(ref _bulkActive,total>12288||bulkPriority?.Invoke()==true?1:0);
        Volatile.Write(ref _interactiveActive,1);
        bool succeeded=false;
        try {
        while(true) {
            Progress=$"read request {offset}/{total}";
            if(part.Length<=8||part.Length>fragmentSize+8||BinaryPrimitives.ReadUInt32LittleEndian(part)!=id||
                BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(4))!=offset||
                BinaryPrimitives.ReadUInt16LittleEndian(part.AsSpan(6))!=total||offset+part.Length-8>total)
                throw new IOException("BLE voice fragments out of order");
            part.AsSpan(8).CopyTo(request.AsSpan(offset));offset+=part.Length-8;
            if(offset==total)break;
            var ack=new byte[7];ack[0]=1;BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(1),id);
            BinaryPrimitives.WriteUInt16LittleEndian(ack.AsSpan(5),(ushort)offset);
            await write(ack,token);part=await read(token);
        }
        Progress="handle authenticated request";
        long handling=Now;
        CurrentDelivery.Value=new Delivery();
        var (status,response)=await handle(Encoding.ASCII.GetString(request,0,32),Encoding.ASCII.GetString(request,32,64),request[96..],token);
        long writing=Now;
        if(status!=200||response is null||(response.Length<28||response.Length>maximumResponse))throw new IOException($"RPC response rejected: status={status}, bytes={response?.Length??0}");
        // A small range request can return a large OTA/benchmark response.
        // Keep the first response prioritized as well as subsequent requests.
        if(response.Length>12288||bulkPriority?.Invoke()==true)Volatile.Write(ref _bulkActive,1);
        int chunk=responseChunk>0?responseChunk:Math.Clamp(mtu-3,20,244)-9;
        for(offset=0;offset<response.Length;offset+=chunk) {
            Progress=$"write response {offset}/{response.Length}";
            int count=Math.Min(chunk,response.Length-offset);var packet=new byte[9+count];packet[0]=2;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(1),id);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(5),(ushort)offset);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(7),(ushort)response.Length);
            response.AsSpan(offset,count).CopyTo(packet.AsSpan(9));CheckDelivery();await write(packet,token);
        }
        _completed=id;CompletedCount++;Progress=$"response accepted {response.Length}/{response.Length}";
        responseAccepted?.Invoke(Encoding.ASCII.GetString(request,0,32));
        LastActive=Now;
        LastTiming=new(started,LastActive,handling-started,writing-handling,LastActive-writing,total,response.Length);
        Timing=$"request={handling-started}ms; handler={writing-handling}ms; response={LastActive-writing}ms; requestBytes={total}; bytes={response.Length}; mtu={mtu}; flow={transportMode}";
        succeeded=true;return true;
        } finally {
            CurrentDelivery.Value=null;
            // Keep only successfully completed bulk traffic prioritized across
            // short inter-chunk gaps. Small/duplicate/idle polls never renew it.
            if(succeeded)Interlocked.Exchange(ref _interactiveCompletedAt,Now);
            else Interlocked.Exchange(ref _interactiveCompletedAt,0);
            Volatile.Write(ref _interactiveActive,0);
            if(succeeded&&BulkActive)Interlocked.Exchange(ref _bulkCompletedAt,Now);
            else if(!succeeded)Interlocked.Exchange(ref _bulkCompletedAt,0);
            Volatile.Write(ref _bulkActive,0);
        }
    }
}

internal sealed class Tab5BleMailboxPollTimeout(OperationCanceledException inner)
    : IOException("BLE mailbox poll timed out before receiving a request",inner);
