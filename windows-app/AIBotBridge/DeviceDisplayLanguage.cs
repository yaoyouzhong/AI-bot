namespace AIBotBridge;

// Presentation metadata belongs to one observed device, never to ui_language.
internal sealed record DeviceLanguageObservation(string DeviceId,string Language);
internal static class DeviceDisplayLanguage
{
    internal static bool Supported(string? language) => language is "zh-CN" or "en";
    internal static DeviceLanguageObservation? Observe(UsbDeviceInfo info) =>
        info.DisplayLanguageSupported == true && Supported(info.DisplayLanguage) && EspUsbRecovery.ValidId(info.DeviceId)
            ? new(info.DeviceId!,info.DisplayLanguage!) : null;
    internal static DeviceLanguageObservation? FromPong(string line,string? id) {
        if(!EspUsbRecovery.ValidId(id))return null;
        try {
            using var doc=System.Text.Json.JsonDocument.Parse(line[7..]);var root=doc.RootElement;
            if(root.TryGetProperty("display_language_supported",out var support)&&support.ValueKind==System.Text.Json.JsonValueKind.True&&root.TryGetProperty("display_language",out var value)&&value.ValueKind==System.Text.Json.JsonValueKind.String&&Supported(value.GetString()))return new(id!,value.GetString()!);
        }catch(System.Text.Json.JsonException){}return null;
    }
    internal static bool IncludeResource(int kind,string? language) => language != "en" || kind is not (4 or 7 or 8);

    // Read first, send once, then read back. A timeout is not permission to replay.
    internal static async Task<UsbDeviceInfo> ChangeAsync(string language,Func<Task<UsbDeviceInfo>> read,
        Func<string,Task<bool>> write,Action<UsbDeviceInfo?> observed)
    {
        if(!Supported(language))throw new ArgumentException("Unsupported display language.");
        var before=await read();var identity=Observe(before);
        if(identity is null){observed(null);throw new IOException("Device language is unsupported or unknown.");}
        if(identity.Language==language){observed(before);return before;}
        Exception? failure=null;
        try{if(!await write(language))failure=new IOException("Device did not confirm language persistence.");}
        catch(Exception ex) when(ex is IOException or TimeoutException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException){failure=ex;}
        UsbDeviceInfo after;
        try{after=await read();}
        catch{observed(null);throw;}
        var result=Observe(after);
        if(result is null||result.DeviceId!=identity.DeviceId){observed(null);throw new IOException("Device identity changed during language selection.");}
        observed(after);
        if(failure is not null)throw new IOException("Language request was not confirmed; device state was read back.",failure);
        if(result.Language!=language)throw new IOException("Device language readback did not match.");
        return after;
    }
}
