using System.Text;

namespace AIBotBridge;

// Pure in-memory consent boundary for locally reviewed immutable histories.
// No source discovery, ACP calls, commands, file access, network or persistence.
internal sealed class AntigravityTab5ReviewedShare
{
    internal const int ProtocolVersion = 2;
    internal const int MaximumSessions = 4;
    internal const int MaximumTitleBytes = 96;
    internal const int MaximumProjectTitleBytes=48;
    internal const int MaximumMessages = 512;
    internal const int MaximumMessageBytes = 16 * 1024;
    internal const int MaximumHistoryBytes = 512 * 1024;
    internal const int MaximumShareBytes = 2 * 1024 * 1024;
    internal const int MaximumFragmentBytes = 768;
    internal const int MaximumFragmentsPerPage = 4;
    internal const int MaximumParts = 40;
    internal const int MaximumPages = 2048;
    internal const int MaximumResponseBytes = 4096;
    internal const long FreshMilliseconds = 3000;
    private const int FragmentEscapeLimit = 3000;

    internal sealed record ListEntry(string Id, string Snapshot, string Title, int MessageCount, int TurnCount, int PageCount, bool Filtered, bool Truncated);
    internal sealed record Project(string Id,string Title);
    internal sealed record Catalog(string Share, IReadOnlyList<ListEntry> Sessions,Project? Project);
    internal sealed record Metadata(string Id,string Snapshot,string Title);
    internal sealed record Selection(int Index);
    private Metadata[]? _rows;
    private Selection? _loading;
    private long _revision;
    internal long Revision { get { lock(_gate)return _revision; } }
    internal sealed record HistoryEntry(string Role, string Text, int Message, int Part, int Parts);
    internal sealed record History(string Share, string Id, string Snapshot, int Turn, int TurnCount, int Page, int PageCount, IReadOnlyList<HistoryEntry> Entries);
    private sealed record Frozen(string Title, int MessageCount, bool Filtered, bool Truncated, int PageCount,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<HistoryEntry>>> Turns);
    private sealed record Entry(string Id, string Snapshot, Frozen Preview);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly object _gate = new();
    private object? _owner, _pair;
    private string? _registration, _share;
    private Project? _project;
    private IReadOnlyList<Entry> _entries = Array.Empty<Entry>();
    private long _observedAt, _notBeforeIssuedAt;

    private static bool ValidText(string? value, int maximum, bool title, out int bytes)
    {
        bytes = 0;
        if (string.IsNullOrEmpty(value) || value.Length > maximum || string.IsNullOrWhiteSpace(value)) return false;
        try { bytes = StrictUtf8.GetByteCount(value); if (bytes > maximum) return false; }
        catch (EncoderFallbackException) { return false; }
        // Only exact already-reviewed, sanitized text crosses this boundary.
        // Never reformat, clip, discover, or access the underlying conversation.
        return string.Equals(title ? AntigravityPreviewText.Safe(value, maximum) : AntigravityPreviewText.SafeHistory(value),
            value, StringComparison.Ordinal);
    }

    // Conservative common JSON bound (default .NET escaping, UTF-16 units)
    // with explicit fixed overhead. Exact decoded response length is checked
    // again at the authenticated transport boundary.
    private static int EscapedUnit(int value) =>
        value is >= ' ' and <= '~' && value is not ('"' or '\\' or '<' or '>' or '&' or '\'' or '+' or '`') ? 1 : 6;
    private static int EscapedBytes(string value) => value.Sum(unit => EscapedUnit(unit));

    private static List<string> Fragments(string text)
    {
        var output = new List<string>();
        var builder = new StringBuilder();
        int bytes = 0, escaped = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int runeBytes = rune.Utf8SequenceLength;
            int runeEscaped = rune.IsAscii ? EscapedUnit(rune.Value) : 6 * rune.Utf16SequenceLength;
            if (builder.Length > 0 && (bytes + runeBytes > MaximumFragmentBytes || escaped + runeEscaped > FragmentEscapeLimit))
            {
                output.Add(builder.ToString()); builder.Clear(); bytes = escaped = 0;
            }
            builder.Append(rune.ToString()); bytes += runeBytes; escaped += runeEscaped;
        }
        if (builder.Length > 0) output.Add(builder.ToString());
        return output;
    }

    private static bool Build(IReadOnlyList<AntigravityApprovedPreview>? source, out IReadOnlyList<Frozen> frozen,string? projectTitle=null,bool selected=false)
    {
        frozen = Array.Empty<Frozen>();
        if (source is null || source.Count > MaximumSessions || source.Count == 0 && projectTitle is null) return false;
        var copies = new List<Frozen>();
        if(projectTitle is not null && !ValidText(projectTitle,MaximumProjectTitleBytes,true,out _))return false;
        int catalogSize = 512 + (projectTitle is null?0:128+EscapedBytes(projectTitle)), shareBytes = 0;
        foreach (var preview in source)
        {
            if (preview is null || !ValidText(preview.Title, MaximumTitleBytes, true, out _) ||
                preview.Messages is null || preview.Messages.Count > MaximumMessages ||
                !selected && preview.Messages.Count == 0 && !preview.Filtered && !preview.Truncated) return false;
            catalogSize += 256 + EscapedBytes(preview.Title);
            if (catalogSize > MaximumResponseBytes) return false;
            int historyBytes = 0, pageSize = 512, totalPages = 0, currentTurn = -1;
            var turns = new List<IReadOnlyList<IReadOnlyList<HistoryEntry>>>();
            var pages = new List<IReadOnlyList<HistoryEntry>>();
            var page = new List<HistoryEntry>();
            void FlushPage()
            {
                pages.Add(Array.AsReadOnly(page.ToArray()));
                page.Clear(); pageSize = 512; totalPages++;
            }
            void FlushTurn()
            {
                if (page.Count > 0) FlushPage();
                if (pages.Count > 0) turns.Add(Array.AsReadOnly(pages.ToArray()));
                pages.Clear();
            }
            for (int index = 0; index < preview.Messages.Count; index++)
            {
                var message = preview.Messages[index];
                if (message is null || message.Role is not ("user" or "assistant") ||
                    !ValidText(message.Text, MaximumMessageBytes, false, out int bytes) ||
                    message.Turn < 0 || message.Turn >= MaximumMessages ||
                    message.Turn < currentTurn || message.Turn > currentTurn + 1 ||
                    message.Role == "user" && message.Turn == currentTurn) return false;
                // The approved local parser supplies source user boundaries,
                // including omitted/filtered user messages. Never invent them
                // from adjacent retained roles.
                if (message.Turn != currentTurn)
                {
                    FlushTurn(); currentTurn = message.Turn;
                }
                historyBytes += bytes; shareBytes += bytes;
                if (historyBytes > MaximumHistoryBytes || shareBytes > MaximumShareBytes) return false;
                var parts = Fragments(message.Text);
                if (parts.Count is < 1 or > MaximumParts) return false;
                for (int part = 0; part < parts.Count; part++)
                {
                    string text = parts[part];
                    int size = 128 + EscapedBytes(text);
                    if (size + 512 > MaximumResponseBytes) return false;
                    if (page.Count >= MaximumFragmentsPerPage || pageSize + size > MaximumResponseBytes) FlushPage();
                    page.Add(new(message.Role, text, index, part, parts.Count));
                    pageSize += size;
                    if (totalPages >= MaximumPages) return false;
                }
            }
            FlushTurn();
            if (totalPages > MaximumPages || turns.Count > MaximumMessages) return false;
            copies.Add(new(preview.Title, preview.Messages.Count, preview.Filtered, preview.Truncated, totalPages,
                Array.AsReadOnly(turns.ToArray())));
        }
        frozen = Array.AsReadOnly(copies.ToArray());
        return true;
    }

    // Compatibility for isolated validation fixtures. Production retains
    // precomputed immutable pages, not the caller's original objects.
    internal static bool TryFreeze(IReadOnlyList<AntigravityApprovedPreview>? source,
                                   out IReadOnlyList<AntigravityApprovedPreview> frozen)
    {
        frozen = Array.Empty<AntigravityApprovedPreview>();
        if (!Build(source, out _)) return false;
        frozen = Array.AsReadOnly(source!.Select(p => new AntigravityApprovedPreview(p.Title, p.Messages, p.Filtered, p.Truncated)).ToArray());
        return true;
    }

    internal bool Begin(object owner, object? pair, string? registration, bool connected,
                        IReadOnlyList<AntigravityApprovedPreview> reviewed, long now, long notBeforeIssuedAt = 0,string? projectTitle=null)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            if (_owner is not null && !ReferenceEquals(_owner, owner)) return false;
            // Failed explicit replacement cannot keep the previous grant alive.
            ClearLocked();
            if (owner is null || pair is null || string.IsNullOrEmpty(registration) || !connected || now < 0 ||
                notBeforeIssuedAt < 0 || !Build(reviewed, out var snapshots,projectTitle)) return false;
            _owner = owner; _pair = pair; _registration = registration;
            _observedAt = now; _notBeforeIssuedAt = notBeforeIssuedAt; _share = Guid.NewGuid().ToString("N");
            _project=projectTitle is null?null:new(Guid.NewGuid().ToString("N"),projectTitle);
            _entries = Array.AsReadOnly(snapshots.Select(preview => new Entry(Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N"), preview)).ToArray());
            return true;
        }
    }

    internal bool Observe(object owner, object? pair, string? registration, bool connected, long now)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            if (!ReferenceEquals(_owner, owner) || _owner is null) return false;
            if (!connected) { ClearLocked(); return false; }
            _observedAt = now;
            return true;
        }
    }

    // A lazy catalog has no Frozen objects until an authenticated click.
    // Paths and ACP session IDs remain with the owner and never enter the wire rows.
    internal bool AttachMetadata(object owner,string[] titles,bool directory=false)
    {
        lock(_gate)
        {
            if(!ReferenceEquals(_owner,owner)||_project is null||_rows is not null||_entries.Count!=0||
               titles.Length>(directory?96:MaximumSessions)||titles.Any(t=>!ValidText(t,MaximumTitleBytes,true,out _)))return false;
            _rows=titles.Select(t=>new Metadata(Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"),t)).ToArray();
            return true;
        }
    }

    internal Selection? Select(object owner,object pair,string registration,string share,string id,string snapshot,long now,long issued)
    {
        lock(_gate)
        {
            ValidateLocked(pair,registration,now);
            if(!ReferenceEquals(owner,_owner)||_share!=share||_rows is null||_loading is not null||issued<_notBeforeIssuedAt)return null;
            int index=Array.FindIndex(_rows,r=>r.Id==id&&r.Snapshot==snapshot);
            if(index<0)return null;
            // Even previously queued deliveries for the same page must fail.
            _revision++;
            _entries=Array.Empty<Entry>();
            _rows=_rows.Select(r=>r with {Snapshot=Guid.NewGuid().ToString("N")}).ToArray();
            return _loading=new(index);
        }
    }

    internal bool StillSelecting(object owner,object pair,string registration,Selection selection,long now)
    {
        lock(_gate)
        {
            ValidateLocked(pair,registration,now);
            return ReferenceEquals(owner,_owner)&&ReferenceEquals(selection,_loading);
        }
    }

    internal bool CompleteSelection(object owner,object pair,string registration,Selection selection,
                                    AntigravitySessionReplay replay,long now,long notBefore)
    {
        lock(_gate)
        {
            ValidateLocked(pair,registration,now);
            if(!ReferenceEquals(owner,_owner)||_rows is null||!ReferenceEquals(selection,_loading)||
               replay.State!=AntigravitySessionState.Connected||notBefore<_notBeforeIssuedAt)return false;
            var row=_rows[selection.Index];
            var preview=new AntigravityApprovedPreview(row.Title,replay.Messages,replay.Filtered,replay.Truncated);
            if(!Build([preview],out var frozen,selected:true))return false;
            _entries=[new Entry(row.Id,row.Snapshot,frozen[0])];
            _loading=null;
            _notBeforeIssuedAt=notBefore;
            return true;
        }
    }

    internal object[]? ProjectRows(Catalog catalog)
    {
        lock(_gate)
        {
            if(_share!=catalog.Share||_loading is not null)return null;
            if(_rows is null)return catalog.Sessions.Cast<object>().ToArray();
            return _rows.Select(row=>(object?)catalog.Sessions.SingleOrDefault(e=>e.Id==row.Id&&e.Snapshot==row.Snapshot)??row).ToArray();
        }
    }

    internal Catalog? ReadCatalog(object? pair, string? registration, long now, long issuedAt = long.MaxValue)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            if (_share is null || _loading is not null || issuedAt < _notBeforeIssuedAt) return null;
            return new(_share, Array.AsReadOnly(_entries.Select(entry => new ListEntry(entry.Id, entry.Snapshot,
                entry.Preview.Title, entry.Preview.MessageCount, entry.Preview.Turns.Count, entry.Preview.PageCount,
                entry.Preview.Filtered, entry.Preview.Truncated)).ToArray()),_project);
        }
    }

    internal History? ReadHistory(object? pair, string? registration, string share, string id, string snapshot,
                                  int turn, int page, long now, long issuedAt = long.MaxValue)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            if (_share is null || _share != share || issuedAt < _notBeforeIssuedAt) return null;
            var entry = _entries.SingleOrDefault(item => item.Id == id && item.Snapshot == snapshot);
            if (entry is null || turn < 0 || turn >= entry.Preview.Turns.Count) return null;
            var pages = entry.Preview.Turns[turn];
            if (page < 0 || page >= pages.Count) return null;
            return new(_share, entry.Id, entry.Snapshot, turn, entry.Preview.Turns.Count, page, pages.Count, pages[page]);
        }
    }

    // Authorization-only heartbeat. Never returns content, selects a host
    // session, refreshes the local consent heartbeat, or invokes a provider.
    internal bool CanLease(object? pair, string? registration, string share, string? id, string? snapshot,
                           long now, long issuedAt = long.MaxValue)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            if (_share is null || _share != share || issuedAt < _notBeforeIssuedAt) return false;
            if (id is null && snapshot is null) return true; // Visible list pane
            return id is not null && snapshot is not null && _entries.Any(item => item.Id == id && item.Snapshot == snapshot);
        }
    }

    internal bool IsCurrent(object? pair, string? registration, string share, long now)
    {
        lock (_gate)
        {
            ValidateLocked(pair, registration, now);
            return _share is not null && _share == share;
        }
    }

    internal void Revoke(object owner) { lock (_gate) if (ReferenceEquals(_owner, owner)) ClearLocked(); }
    internal void RevokeAll() { lock (_gate) ClearLocked(); }

    private void ValidateLocked(object? pair, string? registration, long now)
    {
        if (_owner is not null && (!ReferenceEquals(_pair, pair) || registration != _registration ||
            string.IsNullOrEmpty(registration) || now < _observedAt || now - _observedAt >= FreshMilliseconds)) ClearLocked();
    }
    private void ClearLocked()
    {
        _owner = _pair = null; _registration = _share = null; _observedAt = _notBeforeIssuedAt = 0;
        _entries = Array.Empty<Entry>();_project=null;_rows=null;_loading=null;_revision++;
    }
}
