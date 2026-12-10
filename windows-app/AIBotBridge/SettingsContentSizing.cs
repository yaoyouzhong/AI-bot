namespace AIBotBridge;

// The first-open height policy is independent of window toolkit/DPI. Inputs
// are measured in the same device pixels after the actual work-area clamp.
internal static class SettingsContentSizing
{
    internal static int InitialHeight(int current,int available,int viewport,int content)
        => current+Math.Min(Math.Max(0,available-current),Math.Max(0,content-viewport));
}
