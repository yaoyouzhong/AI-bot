using System.Text.Json;
using System.Text.Json.Serialization;
namespace AIBotBridge;

internal sealed record UsbDeviceInfo(
    string Device, int Version, string Ip, string Mode, int Brightness,
    [property: JsonPropertyName("usb_active")] bool UsbActive,
    [property: JsonPropertyName("bridge_online")] bool BridgeOnline,
    [property: JsonPropertyName("uptime_ms")] uint UptimeMs,
    [property: JsonPropertyName("usb_status_count")] uint UsbStatusCount,
    [property: JsonPropertyName("lan_status_count")] uint LanStatusCount,
    [property: JsonPropertyName("page_data")] JsonElement? PageData = null,
    string? Firmware = null,
    [property: JsonPropertyName("device_id")] string? DeviceId = null,
    [property: JsonPropertyName("display_language")] string? DisplayLanguage = null,
    [property: JsonPropertyName("display_language_supported")] bool? DisplayLanguageSupported = null);
