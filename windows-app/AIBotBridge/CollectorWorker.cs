namespace AIBotBridge;

// One owner per demanded source. Wait for the old run (including its finally)
// before retrying, and keep a single cancellation lifetime across attempts.
internal sealed class CollectorWorker
{
    private const long StableMs = 30_000;
    private readonly Func<long> _clock;
    private long _healthyAfter;
    internal CancellationTokenSource Stop { get; }
    internal Task Run { get; }
    internal bool Faulted => Run.IsFaulted || _clock() < Volatile.Read(ref _healthyAfter);

    internal CollectorWorker(string name, Func<CancellationToken, Task> collect, CancellationToken shutdown,
        Func<long>? clock = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Stop = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        _clock = clock ?? (() => Environment.TickCount64);
        Run = Task.Run(() => SuperviseAsync(name, collect, delay ?? Task.Delay, Stop.Token));
    }

    private async Task SuperviseAsync(string name, Func<CancellationToken, Task> collect,
        Func<TimeSpan, CancellationToken, Task> delay, CancellationToken stop)
    {
        int seconds = 2;
        while (!stop.IsCancellationRequested)
        {
            long started = _clock();
            if (seconds > 2) Volatile.Write(ref _healthyAfter, started + StableMs);
            try
            {
                await collect(stop).ConfigureAwait(false);
                if (stop.IsCancellationRequested) return;
                throw new InvalidOperationException("Collector returned before cancellation.");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                if (stop.IsCancellationRequested) return;
                Volatile.Write(ref _healthyAfter, long.MaxValue);
                if (_clock() - started >= StableMs) seconds = 2;
                System.Diagnostics.Trace.TraceWarning("Collector {0}: {1}, retry in {2}s",
                    name, ex.GetType().Name, seconds);
            }
            await delay(TimeSpan.FromSeconds(seconds), stop).ConfigureAwait(false);
            seconds = Math.Min(30, seconds * 2);
        }
    }
}
