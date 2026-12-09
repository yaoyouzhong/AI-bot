namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    // Read-only presentation of existing connection facts. Raw detailed diagnostics remain unchanged.
    internal UiText.Value ConnectionPresentation {
        get {
            var view=DeviceView;
            return UiText.Message("tab5.connection.summary",HasPairedDevice ? "TAB5" : UiText.Message("tab5.connection.unpaired"),_firmware.LastObservedVersion(PairedId) is {} version ? version : UiText.Message("tab5.connection.wait_firmware"),
                UiText.Message(view.Usb=="已连接" ? "tab5.connection.online" : "tab5.connection.offline"),
                UiText.Message(WifiBridgeReady(Environment.TickCount64,Interlocked.Read(ref _wifiRequestAt)) ? "tab5.connection.online" : "tab5.connection.offline"),
                UiText.Message(view.Bluetooth=="已连接" ? "tab5.connection.online" : "tab5.connection.offline"));
        }
    }
}
