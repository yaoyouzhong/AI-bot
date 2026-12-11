namespace AIBotBridge;

// Publication is made only after the normal bridge's successful, identity-checked
// USB pong; missing or disconnected observations never certify an upgrade.
internal sealed record EspFlashUsbHandshake(string Identity, long ObservedAt);
internal enum EspFlashReconnectState { Confirming, Connected, Unconfirmed }

internal sealed record EspFlashReconnectReceipt(string Identity, long WriteStartedAt, long Deadline)
{
    internal const int WaitMilliseconds = 20_000;
    internal static EspFlashReconnectReceipt Begin(string identity, long writeStartedAt, long now) =>
        new(identity, writeStartedAt, now + WaitMilliseconds);

    internal EspFlashReconnectState Observe(EspFlashUsbHandshake? handshake, long now) =>
        handshake is not null &&
        handshake.ObservedAt > WriteStartedAt && handshake.ObservedAt <= now &&
        string.Equals(handshake.Identity, Identity, StringComparison.OrdinalIgnoreCase)
            ? EspFlashReconnectState.Connected
            : now < Deadline ? EspFlashReconnectState.Confirming : EspFlashReconnectState.Unconfirmed;

    internal static string TextKey(EspFlashReconnectState state) => state switch
    {
        EspFlashReconnectState.Connected => "flash.write_connected",
        EspFlashReconnectState.Unconfirmed => "flash.write_unconfirmed",
        _ => "flash.write_confirming"
    };
}
