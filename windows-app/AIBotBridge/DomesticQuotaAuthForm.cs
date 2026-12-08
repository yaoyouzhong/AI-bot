using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AIBotBridge;

internal sealed class DomesticQuotaAuthForm : Form
{
    private sealed record Provider(string Id, string Label, Uri StartUri, string[] AllowedHosts) {
        internal string Caption=>Id=="alibaba"?UiText.Get("auth.legacy.alibaba"):Label;
        public override string ToString()=>Caption;
    }

    private static readonly Provider[] Providers =
    [
        new("alibaba", "阿里云百炼", new Uri("https://bailian.console.aliyun.com/cn-beijing?tab=plan#/efm/subscription/token-plan"), ["bailian.console.aliyun.com"]),
        new("kimi", "Kimi", new Uri("https://www.kimi.com/code/console"), ["www.kimi.com"]),
        new("minimax", "MiniMax", new Uri("https://platform.minimaxi.com/console/usage"), ["platform.minimaxi.com", "www.minimaxi.com"]),
        new("deepseek", "DeepSeek", new Uri("https://platform.deepseek.com/usage"), ["platform.deepseek.com"])
    ];

    private readonly BridgeRuntime _runtime;
    private readonly UiTextComboBox _provider = new() { Name="legacy-model-provider",FormattingEnabled=true,DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly Label _status = UiText.Localize(new Label() { AutoSize = true, Text = "" },"auth.legacy.loading");
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private CoreWebView2DevToolsProtocolEventReceiver? _responses;

    internal DomesticQuotaAuthForm(BridgeRuntime runtime,bool initializeBrowser=true)
    {
        SuspendLayout();
        _runtime = runtime;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        UiText.SetText(this,"auth.legacy.title");Font=SettingsWindow.BodyFont();
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(960, 660);
        MinimumSize = new Size(760, 560);

        _provider.Items.AddRange(Providers.Cast<object>().ToArray());
        _provider.Format += (_, args) => args.Value = ((Provider)args.ListItem!).Caption;
        _provider.SelectedIndex = 0;
        UiText.Bind(_provider,c=>c.Relabel(),"provider-labels");UiText.FitOptions(_provider,180);
        _provider.SelectedIndexChanged += (_, _) => NavigateSelected();
        var refresh = UiText.Localize(new Button { Text = "", AutoSize = true },"auth.legacy.refresh");
        refresh.Click += (_, _) => NavigateSelected();

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(24),
            WrapContents = true
        };
        var heading=UiText.Localize(SettingsWindow.Title(""),"auth.legacy.heading");top.Controls.Add(heading);top.SetFlowBreak(heading,true);top.Controls.Add(_provider);
        top.Controls.Add(refresh);
        top.Controls.Add(_status);
        Controls.Add(_web);
        Controls.Add(top);
        top.SizeChanged += (_, _) => _status.MaximumSize = new Size(Math.Max(160, top.ClientSize.Width-top.Padding.Horizontal-12),0);
        SettingsWindow.StyleButton(refresh);
        if(initializeBrowser)Shown += async (_, _) => await InitializeAsync();
        SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }

    private async Task InitializeAsync()
    {
        try
        {
            var profile = Path.Combine(AIBotBridge.AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "AI-bot", "quota-auth-profile");
            var environment = await CoreWebView2Environment.CreateAsync(null, profile);
            await _web.EnsureCoreWebView2Async(environment);
            await QuotaWebMedia.ConfigureAsync(_web.CoreWebView2);
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            await _web.CoreWebView2.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            _responses = _web.CoreWebView2.GetDevToolsProtocolEventReceiver("Network.responseReceived");
            _responses.DevToolsProtocolEventReceived += ResponseReceived;
            UiText.SetText(_status,"auth.legacy.signin");
            NavigateSelected();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            UiText.SetText(_status,"auth.legacy.webview");
        }
    }

    private void NavigateSelected()
    {
        if (_web.CoreWebView2 is null || _provider.SelectedItem is not Provider provider) return;
        UiText.SetText(_status,"auth.legacy.opening",provider.Id=="alibaba"?UiText.Message("auth.legacy.alibaba"):provider.Label);
        _web.CoreWebView2.Navigate(provider.StartUri.AbsoluteUri);
    }

    private async void ResponseReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        try
        {
            if (_provider.SelectedItem is not Provider provider || _web.CoreWebView2 is null) return;
            using var envelope = JsonDocument.Parse(args.ParameterObjectAsJson);
            var root = envelope.RootElement;
            var response = root.GetProperty("response");
            var url = new Uri(response.GetProperty("url").GetString() ?? string.Empty);
            if (!provider.AllowedHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase)) return;
            var mimeType = response.GetProperty("mimeType").GetString() ?? string.Empty;
            if (!mimeType.Contains("json", StringComparison.OrdinalIgnoreCase)) return;
            var requestId = root.GetProperty("requestId").GetString();
            if (string.IsNullOrEmpty(requestId)) return;
            var bodyResult = await _web.CoreWebView2.CallDevToolsProtocolMethodAsync(
                "Network.getResponseBody", JsonSerializer.Serialize(new { requestId }));
            using var bodyDocument = JsonDocument.Parse(bodyResult);
            var body = bodyDocument.RootElement.GetProperty("body").GetString() ?? string.Empty;
            if (bodyDocument.RootElement.TryGetProperty("base64Encoded", out var encoded) && encoded.GetBoolean())
                body = Encoding.UTF8.GetString(Convert.FromBase64String(body));
            _runtime.ApplyDomesticResponse(provider.Id, body);
            if (!IsDisposed)
                BeginInvoke(() => UiText.SetText(_status,"auth.legacy.cached",provider.Id=="alibaba"?UiText.Message("auth.legacy.alibaba"):provider.Label));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or UriFormatException or COMException)
        {
            // Most JSON responses are unrelated to quota. Unknown data is ignored and never logged.
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _responses is not null)
            _responses.DevToolsProtocolEventReceived -= ResponseReceived;
        base.Dispose(disposing);
    }
}
