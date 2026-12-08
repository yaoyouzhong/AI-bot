using System.Text.Json;
namespace AIBotBridge;

// Only the explicitly configured private device address; redirects are disabled.
internal sealed class DeviceLanguageClient
{
    private readonly SerialPublisher _serial;
    private readonly string? _host,_token;
    internal DeviceLanguageClient(SerialPublisher serial,string? host,string? token){_serial=serial;_host=host;_token=token;}
    internal Task<UsbDeviceInfo> ReadAsync()=>_serial.PortName is not null?Task.Run(_serial.ReadDeviceInfo):ReadLanAsync();
    internal Task<UsbDeviceInfo> SetAsync(string language)=>_serial.PortName is not null?_serial.SetUsbDisplayLanguageAsync(language):
        DeviceDisplayLanguage.ChangeAsync(language,ReadLanAsync,WriteLanAsync,_serial.ObserveDisplayLanguage);
    private HttpRequestMessage Request(HttpMethod method,string path) {
        if(_host is null||!SerialPublisher.IsPrivateIPv4(_host)||_token is not {Length:>=32})throw new IOException("Device LAN address or pairing is unavailable.");
        var request=new HttpRequestMessage(method,new UriBuilder("http",_host,80,path).Uri);request.Headers.Add("X-AIBot-Token",_token);return request;
    }
    private static HttpClient Client()=>new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(3)};
    private async Task<UsbDeviceInfo> ReadLanAsync() {
        using var client=Client();using var request=Request(HttpMethod.Get,"/api/info");using var response=await client.SendAsync(request);
        response.EnsureSuccessStatusCode();var bytes=await response.Content.ReadAsByteArrayAsync();if(bytes.Length>32768)throw new IOException("Device response too large.");
        var info=JsonSerializer.Deserialize<UsbDeviceInfo>(bytes,JsonDefaults.Options);
        if(info is null||info.Device!="AI-bot"||info.Version!=1||info.Ip!=_host||!DisplayModes.IsValid(info.Mode)||info.Brightness is <0 or >100)throw new IOException("Invalid device info.");
        if(_serial.ExpectedEspDeviceId is not null&&!EspUsbRecovery.Matches(_serial.ExpectedEspDeviceId,info.DeviceId))throw new IOException("Configured device identity did not match.");
        _serial.ObserveDisplayLanguage(info);return info;
    }
    private async Task<bool> WriteLanAsync(string language) {
        using var client=Client();using var request=Request(HttpMethod.Post,"/api/display-language");request.Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"language",language}});
        using var response=await client.SendAsync(request);response.EnsureSuccessStatusCode();var bytes=await response.Content.ReadAsByteArrayAsync();if(bytes.Length>32768)throw new IOException("Device response too large.");
        using var body=JsonDocument.Parse(bytes);return body.RootElement.TryGetProperty("ok",out var ok)&&ok.ValueKind==JsonValueKind.True;
    }
}
