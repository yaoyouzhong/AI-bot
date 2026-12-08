namespace AIBotBridge;

// Transient presentation metadata only. Legacy diagnostics and device commands stay unchanged.
internal sealed record FirmwareStage(string Code, params object?[] Arguments)
{
    internal UiText.Value Presentation => UiText.Message("flash.stage." + Code,
        Arguments.Select(value => value is FirmwareStage stage ? (object)stage.Presentation : value).ToArray());
}
