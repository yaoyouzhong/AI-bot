namespace AIBotBridge;

// Only display consumers share this sample. Operations still query the catalog directly.
internal sealed class BackgroundCodexCatalog(Func<IReadOnlyList<Tab5CodexTask>?> read, Func<long[]> stamps)
{
    private const int CheckIntervalMs = 2000;
    private const int MaxSampleAgeMs = 6000;
    private const int FullReadIntervalMs = 12000;
    private readonly object _gate = new();
    private IReadOnlyList<Tab5CodexTask>? _items;
    private long[]? _stamps;
    private long _checkedAt, _readAt, _revision;
    private bool _running;

    internal IReadOnlyList<Tab5CodexTask>? Get()
    {
        lock (_gate)
        {
            long age = Environment.TickCount64 - _checkedAt;
            if (!_running && (_checkedAt == 0 || age >= CheckIntervalMs))
            {
                _running = true;
                long revision = _revision;
                _ = Task.Run(() => Refresh(revision));
            }
            return age < MaxSampleAgeMs ? _items : null;
        }
    }

    internal void Invalidate()
    {
        lock (_gate)
        {
            _revision++;
            _checkedAt = 0;
            _items = null;
        }
    }

    private void Refresh(long revision)
    {
        try
        {
            var current = stamps();
            lock (_gate)
            {
                // Also revisit Git worktree membership and file replacements with identical stamps.
                if (_items != null && _stamps != null && current.AsSpan().SequenceEqual(_stamps)
                    && Environment.TickCount64 - _readAt < FullReadIntervalMs)
                {
                    if (_revision == revision) _checkedAt = Environment.TickCount64;
                    return;
                }
            }
            var items = read();
            lock (_gate)
            {
                if (_revision != revision) return;
                _items = items;
                _stamps = current;
                _checkedAt = _readAt = Environment.TickCount64;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate)
            {
                if (_revision == revision) { _items = null; _checkedAt = Environment.TickCount64; }
            }
        }
        finally
        {
            lock (_gate) _running = false;
        }
    }
}
