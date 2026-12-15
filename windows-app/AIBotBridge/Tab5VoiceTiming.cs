namespace AIBotBridge;

internal static class Tab5VoiceTiming
{
    // Preparation only. A local ordinal is unrelated to any device/session ID.
    private static readonly AsyncLocal<Attempt?> Current=new();
    private static long _next;
    internal sealed class Attempt:IDisposable
    {
        private readonly Attempt? _previous=Current.Value;
        private readonly long _ordinal=Interlocked.Increment(ref _next),_start=Environment.TickCount64;
        private int _closed;
        internal Attempt(){Current.Value=this;Log("prepare-begin",_start);}
        internal string Stamp=>Volatile.Read(ref _closed)==0?$" take={_ordinal} elapsedMs={Environment.TickCount64-_start}":"";
        public void Dispose(){Interlocked.Exchange(ref _closed,1);Current.Value=_previous;}
    }
    internal static string Stamp=>Current.Value?.Stamp??"";
    internal static void Log(string stage,long started) {
        Tab5LocalDiagnostics.Write($"VOICE_START stage={stage} ms={Environment.TickCount64-started}{Stamp}");
    }
}
