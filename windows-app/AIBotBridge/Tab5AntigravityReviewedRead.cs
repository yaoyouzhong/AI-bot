using System.Text.Json;

namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    private readonly AntigravityTab5ReviewedShare _reviewedAntigravity = new();

    private readonly object _reviewedLanGate = new();
    private long _reviewedLanGeneration;
    private Tab5Pairing? _reviewedWifiPair;
    private long _reviewedWifiAt;
    internal Func<long> ReviewedWallClock { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private sealed record ReviewedBinding(Tab5Pairing Pair, string Registration, long StatusGeneration, long LanGeneration)
    {
        internal string Key => $"{Registration.Length}:{Registration}|{StatusGeneration}|{LanGeneration}";
    }
    private sealed record ReviewedRecipient(object Owner, ReviewedBinding Binding);

    // This independent LAN epoch changes only when the actual binding changes;
    // never perturb the general status/telemetry generation or other clients.
    private long ReviewedLanGeneration() { lock (_reviewedLanGate) return _reviewedLanGeneration; }
    private void ReviewedLanBindingChangedLocked()
    {
        _reviewedLanGeneration++;
        _reviewedWifiPair = null; _reviewedWifiAt = 0;
        _reviewedAntigravity.RevokeAll();
    }
    private void ObserveReviewedWifi(Tab5Pairing pair, long generation)
    {
        lock (_reviewedLanGate)
            if (_reviewedLanGeneration == generation && _host is not null && _port > 0 && ReferenceEquals(_store.Current, pair))
            {
                _reviewedWifiPair = pair;
                _reviewedWifiAt = Environment.TickCount64;
            }
    }

    // Called with the independent LAN lock to capture/verify the exact recipient.
    private ReviewedBinding? ReviewedBindingLocked(Tab5Pairing? pair, object? owner = null)
    {
        if (pair is null || !ReferenceEquals(_store.Current, pair) || _host is null || _port <= 0 ||
            !ReferenceEquals(_reviewedWifiPair, pair) || !WifiBridgeReady(Environment.TickCount64, _reviewedWifiAt)) return null;
        var registration = AntigravityRegistration(pair);
        var tick = PublicationClock();
        var status = _antigravityShare.Capture(pair, registration, tick);
        if (registration is null || status.Summary?.State != "connected" ||
            owner is not null && _antigravityShare.ConnectedGeneration(owner, pair, registration, tick) != status.Generation) return null;
        return new(pair, registration, status.Generation, _reviewedLanGeneration);
    }

    internal object? CaptureAntigravityPreviewRecipient(object owner)
    {
        lock (_reviewedLanGate)
            return ReviewedBindingLocked(_store.Current, owner) is { } binding ? new ReviewedRecipient(owner, binding) : null;
    }

    internal bool ShareAntigravityPreview(object owner, AntigravityApprovedPreview preview, object recipient) =>
        ShareAntigravityHistory(owner, new[] { preview }, recipient);

    internal bool ShareAntigravityHistory(object owner, IReadOnlyList<AntigravityApprovedPreview> snapshots, object recipient)
    {
        lock (_reviewedLanGate)
        {
            var binding = ReviewedBindingLocked(_store.Current, owner);
            // This token was captured BEFORE the local confirmation modal. A
            // changed pair/status owner/registration/LAN connection cannot
            // inherit approval intended for a different recipient.
            if (recipient is not ReviewedRecipient selected || !ReferenceEquals(selected.Owner, owner) ||
                binding is null || !ReferenceEquals(binding.Pair, selected.Binding.Pair) || binding.Key != selected.Binding.Key)
                return false;
            long wall = ReviewedWallClock();
            if (wall < 0 || wall > long.MaxValue - 1000) return false;
            // Device issuedAt may have only second-level precision: reject any
            // request timestamp from the same or an earlier second as approval.
            long notBefore = (wall / 1000 + 1) * 1000;
            if (!_reviewedAntigravity.Begin(owner, binding.Pair, binding.Key, connected: true,
                    snapshots, PublicationClock(), notBefore)) return false;
            var confirmed = ReviewedBindingLocked(_store.Current, owner);
            if (confirmed is null || !ReferenceEquals(confirmed.Pair, binding.Pair) || confirmed.Key != binding.Key)
            { _reviewedAntigravity.Revoke(owner); return false; }
            return true;
        }
    }

    internal bool ObserveAntigravityPreview(object owner, bool connected)
    {
        lock (_reviewedLanGate)
        {
            var binding = ReviewedBindingLocked(_store.Current, owner);
            return _reviewedAntigravity.Observe(owner, binding?.Pair, binding?.Key, connected, PublicationClock());
        }
    }

    internal void StopAntigravityPreview(object owner) => _reviewedAntigravity.Revoke(owner);

    private bool ReviewedDeliveryCurrent(Tab5Pairing pair, string share)
    {
        lock (_reviewedLanGate)
        {
            var binding = ReviewedBindingLocked(pair);
            return _reviewedAntigravity.IsCurrent(binding?.Pair, binding?.Key, share, PublicationClock());
        }
    }

    private (int Status, byte[]? Packet) ReadReviewedAntigravity(JsonElement root, Tab5Pairing pair, byte[] key,
        string nonce, string transport, Action<Func<bool>>? deliveryGuard, CancellationToken token)
    {
        // USB/BLE mailbox responses can outlive a revoked lease while queued.
        // No fallback to those transports, public projections or legacy RPCs.
        if (transport != "Wi-Fi" || deliveryGuard is null)
            return Reply(403, new { error = "review_wifi_required" });

        string op = Text(root, "op");
        bool detailLease = op == "lease" && (root.TryGetProperty("id", out _) || root.TryGetProperty("snapshot", out _));
        string[] allowed = op == "list" ? ["kind", "v", "op", "session", "issuedAt"] :
            op == "history" ? ["kind", "v", "op", "session", "issuedAt", "share", "id", "snapshot", "turn", "page"] :
            op == "lease" && detailLease ? ["kind", "v", "op", "session", "issuedAt", "share", "id", "snapshot"] :
            op == "lease" ? ["kind", "v", "op", "session", "issuedAt", "share"] : [];
        var fields = root.EnumerateObject().Select(item => item.Name).ToArray();
        if (allowed.Length == 0 || fields.Length != allowed.Length ||
            !fields.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(allowed.OrderBy(x => x, StringComparer.Ordinal)) ||
            !root.GetProperty("v").TryGetInt32(out int version) || version != AntigravityTab5ReviewedShare.ProtocolVersion)
            return Reply(400, new { error = "invalid_review_read" });

        // In addition to the generic RPC session, time and replay checks,
        // reject queued requests that could disclose a newer local grant.
        long now = ReviewedWallClock();
        if (!root.GetProperty("issuedAt").TryGetInt64(out long issued) || issued < now - 6000 || issued > now + 2000)
            return Reply(409, new { error = "review_request_expired" });

        ReviewedBinding? binding;
        lock (_reviewedLanGate) binding = ReviewedBindingLocked(pair);
        long tick = PublicationClock();
        if (op == "list")
        {
            var catalog = _reviewedAntigravity.ReadCatalog(binding?.Pair, binding?.Key, tick, issued);
            if (catalog is null) return Reply(403, new { error = "review_unavailable" });
            return Reply(200, new { v = 2, share = catalog.Share, sessions = catalog.Sessions }, catalog.Share);
        }

        static bool Alias(string value) => value.Length == 32 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        string share = Text(root, "share");
        string? id = op == "history" || detailLease ? Text(root, "id") : null;
        string? snapshot = op == "history" || detailLease ? Text(root, "snapshot") : null;
        if (!Alias(share) || id is not null && !Alias(id) || snapshot is not null && !Alias(snapshot))
            return Reply(400, new { error = "invalid_review_read" });

        if (op == "lease")
        {
            // Only echoes opaque current grant/selection tokens. This check
            // cannot renew local consent, discover sessions or read history.
            if (!_reviewedAntigravity.CanLease(binding?.Pair, binding?.Key, share, id, snapshot, tick, issued))
                return Reply(403, new { error = "review_unavailable" });
            return id is null ? Reply(200, new { v = 2, share }, share)
                : Reply(200, new { v = 2, share, id, snapshot }, share);
        }

        if (!root.GetProperty("turn").TryGetInt32(out int turn) || turn < 0 || turn >= AntigravityTab5ReviewedShare.MaximumMessages ||
            !root.GetProperty("page").TryGetInt32(out int page) || page < 0 || page >= AntigravityTab5ReviewedShare.MaximumPages)
            return Reply(400, new { error = "invalid_review_read" });
        var history = _reviewedAntigravity.ReadHistory(binding?.Pair, binding?.Key, share, id!, snapshot!, turn, page, tick, issued);
        if (history is null) return Reply(403, new { error = "review_unavailable" });
        return Reply(200, new { v = 2, share = history.Share, id = history.Id, snapshot = history.Snapshot,
            turn = history.Turn, turnCount = history.TurnCount, page = history.Page, pageCount = history.PageCount, entries = history.Entries }, history.Share);

        (int Status, byte[]? Packet) Reply(int code, object body, string? grant = null)
        {
            token.ThrowIfCancellationRequested();
            if (grant is not null && !ReviewedDeliveryCurrent(pair, grant)) return (401, null);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { status = code, body }, JsonDefaults.Options);
            if (bytes.Length > AntigravityTab5ReviewedShare.MaximumResponseBytes)
                return (401, null); // Defensive invariant: never return a partial reviewed excerpt.
            var encrypted = Tab5Protocol.Encrypt(key, nonce, bytes, Tab5Protocol.MaximumFrame);
            if (grant is not null)
            {
                if (!ReviewedDeliveryCurrent(pair, grant)) return (401, null);
                // The direct HTTP writer checks this again just before its one
                // bounded socket write. No response or content is cached.
                deliveryGuard!(() => !token.IsCancellationRequested && ReviewedDeliveryCurrent(pair, grant));
            }
            return (200, encrypted);
        }
    }
}
