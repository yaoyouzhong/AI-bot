namespace AIBotBridge.MigratedDomestic;

sealed partial class DomesticQuotaAuthForm
{
    // Native WinForms fixture for the actual Model Accounts window. No profile,
    // credential writes, WebView initialization, HTTP requests, or account login.


    internal static void ProviderConfigurationUiSelfTest(string directory)
    {
        if (!AppPaths.IsPublicSelfTest)
            throw new InvalidOperationException("Model Accounts fixture requires an isolated public profile.");
        Directory.CreateDirectory(directory);
        var service = new DomesticQuotaService();
        var savedLanguage = UiText.Language;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Provider configuration: " + message);
        }

        try
        {
            Check(ProviderConfigurationPresentation.Classify(true, false, false) == ProviderConfigurationStatus.Configured, "configured");
            Check(ProviderConfigurationPresentation.Classify(true, false, true) == ProviderConfigurationStatus.ConfiguredUnavailable, "configured failure remains configured");
            Check(ProviderConfigurationPresentation.Classify(false, true, true) == ProviderConfigurationStatus.NotConfigured, "API selected without configuration");
            Check(ProviderConfigurationPresentation.Classify(false, false, true) == ProviderConfigurationStatus.Unconfirmed, "web login unknown");

            // Actual status path must not promote cached quota readings, nor an
            // unused API mode; public self-test never reads real Credential Manager.
            service.SetQwen(36);
            Check(service.WasAuthorized("qwen"), "legacy cache fixture did not establish WasAuthorized");
            Check(service.LocalConfigurationStatus("qwen") == ProviderConfigurationStatus.Unconfirmed, "cached web amount is not authorization");
            // Simulate only the post-validation callback of a verified browser
            // network response. No actual browser/client/login/credentials.
            service.ObserveWebAuthorization("qwen");
            Check(service.HasWebAuthorizationEvidence("qwen") && ProviderConfigurationPresentation.IsConfigured(service.LocalConfigurationStatus("qwen")), "Independent verified web marker not recognized");
            service.RevokeWebAuthorization("qwen");
            Check(!service.HasWebAuthorizationEvidence("qwen") && service.WasAuthorized("qwen") && service.LocalConfigurationStatus("qwen") == ProviderConfigurationStatus.Unconfirmed, "Revoking web proof erased quota or let cache re-establish configured status");
            service.SelectXiaomiSource(api: true);
            Check(service.LocalConfigurationStatus("xiaomi") == ProviderConfigurationStatus.NotConfigured, "selected API without key");
            service.SelectXiaomiSource(api: false);
            Check(service.LocalConfigurationStatus("xiaomi") == ProviderConfigurationStatus.Unconfirmed, "Web mode unknown");

            var fixture = DomesticProviderCatalog.All.ToDictionary(provider => provider.Id, _ => ProviderConfigurationStatus.Unconfirmed);
            fixture["xiaomi"] = ProviderConfigurationPresentation.Classify(true, true, false);
            fixture["minimax"] = ProviderConfigurationPresentation.Classify(true, false, true);
            fixture["deepseek"] = ProviderConfigurationPresentation.Classify(true, false, false);
            fixture["stepfun"] = ProviderConfigurationPresentation.Classify(false, true, false);

            var readCount = 0;
            using var form = new DomesticQuotaAuthForm(service, hideOnUserClose: false, initialProviderId: "qwen",
                initializeBrowser: false, configurationForPreview: id => { readCount++; return fixture[id]; });
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(20, 20);
            form.Size = new Size(1060, 720);
            form.Show();
            Application.DoEvents();

            void CheckOrder()
            {
                var expected = DomesticProviderCatalog.All.Select(p => p.Id)
                    .Where(id => ProviderConfigurationPresentation.IsConfigured(fixture[id]))
                    .Concat(DomesticProviderCatalog.All.Select(p => p.Id).Where(id => !ProviderConfigurationPresentation.IsConfigured(fixture[id])))
                    .ToArray();
                var actual = form._providerList.Controls.Cast<Control>().Select(c => (string)c.Tag!).ToArray();
                Check(expected.SequenceEqual(actual), "physical provider card order or catalog stability");
                Check(actual.SequenceEqual(actual.OrderBy(id => form._providerCards[id].TabIndex)), "tab order follows visual order");
                Check(actual.All(id => form._providerCards[id].TabStop), "provider card not keyboard accessible");
            }

            CheckOrder();
            Check(form._activeProvider.Id == "qwen", "reorder changed initial selection");
            var selected = (ProviderNavigationCard)form._providerCards["minimax"];
            form._providerList.ScrollControlIntoView(selected);
            form.Activate();
            // Select() follows WinForms' normal managed keyboard-navigation
            // route; Focus() alone can be refused for a nested selectable
            // panel on a dedicated test desktop. Demand native Focused before
            // the real key handler and again after selection/reordering.
            void FocusCard(ProviderNavigationCard card)
            {
                form._providerList.ScrollControlIntoView(card);
                card.Select();
                Application.DoEvents();
                card.Focus();
                Application.DoEvents();
                Check(card.Focused, "provider keyboard focus");
            }
            FocusCard(selected);
            selected.TestKeyDown(Keys.Enter);
            Check(form._activeProvider.Id == "minimax", "Enter did not select by provider ID");
            var previousControl = form._providerCards["minimax"];
            fixture["minimax"] = ProviderConfigurationStatus.Unconfirmed;
            form.UpdateProviderConfiguration("minimax");
            CheckOrder();
            Check(ReferenceEquals(previousControl, form._providerCards["minimax"]) && selected.Focused && form._activeProvider.Id == "minimax",
                "reordering changed selection ID, card identity or focus");
            fixture["minimax"] = ProviderConfigurationStatus.ConfiguredUnavailable;
            form.UpdateProviderConfiguration("minimax");
            CheckOrder();
            var next = (ProviderNavigationCard)form._providerCards["deepseek"];
            FocusCard(next);
            next.TestKeyDown(Keys.Space);
            Check(form._activeProvider.Id == "deepseek" && next.Focused, "Space did not retain provider ID/focus");

            // Select a login-only provider to keep the screenshots free of any
            // key fields; the left navigation still contains every fixture state.
            form.ConfigureProviderDisplay(ProviderById("qwen"));
            var captures = 0;
            foreach (var language in new[] { "zh-CN", "en" })
            {
                var before = readCount;
                UiText.Apply(language);
                Check(readCount == before, "language switching reread account configuration");
                foreach (var (size, layout) in new[] { (new Size(1060, 720), "normal"), (new Size(900, 620), "minimum") })
                {
                    form.Size = size;
                    form._providerList.AutoScrollPosition = Point.Empty;
                    form.PerformLayout();
                    Application.DoEvents();
                    CheckOrder();
                    Check(form._activeProvider.Id == "qwen", "resize/relabel changed selection");
                    foreach (var provider in DomesticProviderCatalog.All)
                    {
                        var badge = form._providerBadges[provider.Id];
                        var card = form._providerCards[provider.Id];
                        var text = UiText.Get(ProviderConfigurationPresentation.TextKey(fixture[provider.Id]));
                        Check(badge.Text == text && card.AccessibleName.Contains(text, StringComparison.Ordinal), "localized state/accessibility text");
                        Check(card.ClientRectangle.Contains(badge.Bounds)
                            && badge.Width >= badge.PreferredSize.Width && badge.Height >= badge.PreferredSize.Height, "state text clipped or wrapped");
                        Check(Contrast(badge.ForeColor, badge.BackColor) >= 4.5, "status text contrast");
                    }
                    using var image = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(Path.Combine(directory, $"model-account-provider-status-{language}-{layout}.png"));
                    captures++;
                }
            }
            Check(captures == 4, "unexpected screenshot count");
            Check(form._web.CoreWebView2 == null, "fixture initialized real browser");
            form.Close();
            Console.WriteLine("MODEL_ACCOUNT_PROVIDER_STATUS_UI_OK stable groups and current mode; cache excluded; bilingual normal/minimum 4 screenshots; keyboard and focus; no live credentials/browser");
        }
        finally
        {
            UiText.Apply(savedLanguage);
            service.DisposeBrowser();
        }
    }

    private static double Contrast(Color foreground, Color background)
    {
        static double Linear(byte value)
        {
            var s = value / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color rgb) => 0.2126 * Linear(rgb.R) + 0.7152 * Linear(rgb.G) + 0.0722 * Linear(rgb.B);
        var a = Luminance(foreground);
        var b = Luminance(background);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
