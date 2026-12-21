namespace AIBotBridge;

internal static class CollectorWorkerSelfTest
{
    internal static async Task RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        int attempts = 0, active = 0, otherStarts = 0;
        long now = 0;
        var delays = new List<double>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthy = new CollectorWorker("system", async ct => {
            Interlocked.Increment(ref otherStarts);
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }, token);
        using var healthyStop = healthy.Stop;
        await started.Task.WaitAsync(token);
        var worker = new CollectorWorker("music", async ct => {
            if (Interlocked.Increment(ref active) != 1) throw new InvalidOperationException("Overlapping attempts");
            try {
                switch (++attempts) {
                    case 1: throw new NullReferenceException();
                    case 2: throw new OperationCanceledException(); // unrelated provider cancellation
                    case 3: return; // premature exit
                    case 4: case 5: case 6: throw new IOException();
                    case 7:
                        stable.SetResult();
                        await release.Task.WaitAsync(ct);
                        throw new IOException();
                }
            } finally { Interlocked.Decrement(ref active); }
        }, token, () => Interlocked.Read(ref now), (d, ct) => {
            delays.Add(d.TotalSeconds);
            if (delays.Count < 7) return Task.CompletedTask;
            retry.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        });
        using var stop = worker.Stop;
        await stable.Task.WaitAsync(token);
        if (!worker.Faulted || !delays.SequenceEqual(new double[]{2,4,8,16,30,30}))
            throw new InvalidOperationException("Persistent failures must remain visible with bounded backoff");
        Interlocked.Exchange(ref now, 30000);
        if (worker.Faulted || active != 1 || healthy.Faulted || otherStarts != 1)
            throw new InvalidOperationException("Recovery disrupted a healthy collector");
        release.SetResult();
        await retry.Task.WaitAsync(token);
        if (delays.Last() != 2 || !worker.Faulted) throw new InvalidOperationException("Backoff did not reset");
        stop.Cancel();
        healthyStop.Cancel();
        try { await Task.WhenAll(worker.Run, healthy.Run).WaitAsync(token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        if (attempts != 7 || active != 0 || otherStarts != 1 || !worker.Run.IsCompleted || !healthy.Run.IsCompleted)
            throw new InvalidOperationException("Unexpected restart after cancellation");
    }
}
