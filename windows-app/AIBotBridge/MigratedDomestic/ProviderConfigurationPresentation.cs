namespace AIBotBridge.MigratedDomestic;

// This is local configuration, not proof of a working login or subscription.
// A quota response (including a previously successful response) is not authorization evidence.
internal enum ProviderConfigurationStatus
{
    Unconfirmed,
    NotConfigured,
    Configured,
    ConfiguredUnavailable
}

internal static class ProviderConfigurationPresentation
{
    internal static ProviderConfigurationStatus Classify(bool hasConfiguration, bool requiresApiConfiguration, bool refreshFailed) =>
        hasConfiguration
            ? refreshFailed ? ProviderConfigurationStatus.ConfiguredUnavailable : ProviderConfigurationStatus.Configured
            : requiresApiConfiguration ? ProviderConfigurationStatus.NotConfigured : ProviderConfigurationStatus.Unconfirmed;

    internal static bool IsConfigured(ProviderConfigurationStatus status) =>
        status is ProviderConfigurationStatus.Configured or ProviderConfigurationStatus.ConfiguredUnavailable;

    internal static string TextKey(ProviderConfigurationStatus status) => status switch
    {
        ProviderConfigurationStatus.Configured => "accounts.provider_configured",
        ProviderConfigurationStatus.ConfiguredUnavailable => "accounts.provider_configured_unavailable",
        ProviderConfigurationStatus.NotConfigured => "accounts.provider_not_configured",
        _ => "accounts.provider_unconfirmed"
    };

    internal static string StateId(ProviderConfigurationStatus status)=>status switch {
        ProviderConfigurationStatus.Configured=>"configured",ProviderConfigurationStatus.ConfiguredUnavailable=>"configured_unavailable",
        ProviderConfigurationStatus.NotConfigured=>"not_configured",_=>"unconfirmed"
    };
    internal static IEnumerable<string> OrderedIds(IEnumerable<string> ids,IReadOnlyDictionary<string,ProviderConfigurationStatus> states)=>
        ids.OrderBy(id=>!IsConfigured(states.GetValueOrDefault(id,ProviderConfigurationStatus.Unconfirmed)));

    // LINQ OrderBy is stable: the configured and remaining groups each retain catalog order.
    internal static IEnumerable<string> OrderedIds(IReadOnlyDictionary<string, ProviderConfigurationStatus> states) =>
        OrderedIds(DomesticProviderCatalog.All.Select(provider=>provider.Id),states);
}

sealed partial class DomesticQuotaService
{
    private const string WebEvidenceSetting="quota_web_authorized_sources";
    private string WebEvidenceKey(string id)=>id+"|"+Product(id);
    internal bool HasWebAuthorizationEvidence(string provider){
        if(provider=="xiaomi"&&XiaomiUsesApi||provider is "stepfun" or "baidu"&&!SelectedIsPlan(provider))return false;
        return BridgeSettings.Load().GetList(WebEvidenceSetting,"").Contains(WebEvidenceKey(provider),StringComparer.Ordinal);
    }
    internal void ObserveWebAuthorization(string provider){
        // Invoked only after a verified live network response on an existing
        // authorized browser capture, never on load of a quota cache/DOM guess.
        if(!DeviceRegistryStore.DomesticProviderIds.Contains(provider)||provider=="xiaomi"&&XiaomiUsesApi)return;
        try {
            var settings=BridgeSettings.Load();var values=settings.GetList(WebEvidenceSetting,"").ToHashSet(StringComparer.Ordinal);
            if(values.Add(WebEvidenceKey(provider))&&values.Count<=64&&settings.SaveEditable(new Dictionary<string,string>{{WebEvidenceSetting,string.Join(',',values.Order())}},out _))Interlocked.Increment(ref _revision);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){/* Quota data remains intact if local metadata cannot be saved. */}
    }
    internal void RevokeWebAuthorization(string provider){
        if(!DeviceRegistryStore.DomesticProviderIds.Contains(provider))return;
        try {
            var settings=BridgeSettings.Load();var values=settings.GetList(WebEvidenceSetting,"").ToHashSet(StringComparer.Ordinal);
            if(values.Remove(WebEvidenceKey(provider))&&settings.SaveEditable(new Dictionary<string,string>{{WebEvidenceSetting,string.Join(',',values.Order())}},out _))Interlocked.Increment(ref _revision);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
    internal ProviderConfigurationStatus LocalConfigurationStatus(string provider)
    {
        // Reuse the existing mode-aware boolean. Do not inspect a key, browser profile,
        // cookie, previous quota response, or WasAuthorized (which is cache-derived).
        var configured = HasOfficialApi(provider)||HasWebAuthorizationEvidence(provider);
        var requiresApiConfiguration = provider == "xiaomi" && XiaomiUsesApi
            || provider is "stepfun" or "baidu" && !SelectedIsPlan(provider);
        return ProviderConfigurationPresentation.Classify(configured, requiresApiConfiguration, RefreshHealth.Failed(provider));
    }
}

sealed partial class DomesticQuotaAuthForm
{
    // Keep the same native cards and selection callback; make the existing click
    // target reachable by Tab and ensure Enter/Space use the very same path.
    private sealed class ProviderNavigationCard : TableLayoutPanel
    {
        internal ProviderNavigationCard()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
        }

        protected override bool IsInputKey(Keys keyData) =>
            (keyData & Keys.KeyCode) is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Modifiers == Keys.None && e.KeyCode is Keys.Enter or Keys.Space)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!Focused) return;
            var bounds = Rectangle.Inflate(ClientRectangle, -3, -3);
            if (bounds.Width > 0 && bounds.Height > 0)
                ControlPaint.DrawFocusRectangle(e.Graphics, bounds, Color.FromArgb(30, 41, 59), BackColor);
        }

        // Fixture exercises the same key handler without a global SendKeys call.
        internal void TestKeyDown(Keys key) => OnKeyDown(new KeyEventArgs(key));
    }

    readonly FlowLayoutPanel _providerList = new()
    {
        Name = "account-provider-list", Dock = DockStyle.Fill, AutoScroll = true,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
        Padding = new Padding(0, 4, 0, 8),
    };
    readonly Dictionary<string, Label> _providerBadges = new();
    readonly Dictionary<string, ProviderConfigurationStatus> _providerConfiguration = new();
    readonly ToolTip _providerConfigurationTip = new();
    readonly Func<string, ProviderConfigurationStatus> _readProviderConfiguration;
    readonly bool _initializeBrowser;
    bool _providerConfigurationInitialized;

    void UpdateProviderConfiguration(string? changedProvider = null)
    {
        // Background polling is deliberately not a new read of local configuration.
        // Refresh only on interactive opening and explicit existing account actions.
        if (_backgroundRefresh || IsDisposed) return;
        if (changedProvider != null && !_providerConfigurationInitialized) return;
        if (changedProvider == null)
        {
            foreach (var provider in DomesticProviderCatalog.All)
                _providerConfiguration[provider.Id] = _readProviderConfiguration(provider.Id);
            _providerConfigurationInitialized = true;
        }
        else
        {
            if (!_providerConfiguration.ContainsKey(changedProvider)) return;
            var status = _readProviderConfiguration(changedProvider);
            if (_providerConfiguration[changedProvider] == status) return;
            _providerConfiguration[changedProvider] = status;
        }
        RelabelProviderConfiguration();

        // The actual controls are never recreated, so selected ID and input focus
        // survive the reorder. Updating order must not call the selection callback.
        var ordered = ProviderConfigurationPresentation.OrderedIds(_providerConfiguration).ToArray();
        var focused = _providerCards.Values.FirstOrDefault(card => card.Focused);
        _providerList.SuspendLayout();
        try
        {
            for (int index = 0; index < ordered.Length; index++)
            {
                var card = _providerCards[ordered[index]];
                int position=index+(_localQuotaNavigation is null?0:1);
                if (_providerList.Controls.GetChildIndex(card) != position)
                    _providerList.Controls.SetChildIndex(card, position);
                card.TabIndex = position;
            }
        }
        finally { _providerList.ResumeLayout(true); }
        if (focused != null && Visible && !focused.Focused && focused.CanFocus)
            focused.Focus();
    }

    void RelabelProviderConfiguration()
    {
        foreach (var provider in DomesticProviderCatalog.All)
        {
            if (!_providerBadges.TryGetValue(provider.Id, out var badge)) continue;
            var status = _providerConfiguration.GetValueOrDefault(provider.Id, ProviderConfigurationStatus.Unconfirmed);
            var configured = ProviderConfigurationPresentation.IsConfigured(status);
            badge.Text = UiText.Get(ProviderConfigurationPresentation.TextKey(status));
            // Explicit text, not colour alone. Dark foregrounds on light badges
            // retain contrast even on the selected card.
            badge.ForeColor = status == ProviderConfigurationStatus.ConfiguredUnavailable ? Color.FromArgb(120, 53, 15)
                : configured ? Color.FromArgb(20, 83, 45) : Color.FromArgb(51, 65, 85);
            badge.BackColor = status == ProviderConfigurationStatus.ConfiguredUnavailable ? Color.FromArgb(254, 243, 199)
                : configured ? Color.FromArgb(220, 252, 231) : Color.FromArgb(241, 245, 249);
            var card = _providerCards[provider.Id];
            card.AccessibleName = provider.Name + " — " + badge.Text;
            var note = configured ? UiText.Get("accounts.provider_configured_note") : "";
            card.AccessibleDescription = note;
            _providerConfigurationTip.SetToolTip(card, note);
            _providerConfigurationTip.SetToolTip(badge, note);
        }
    }
}
