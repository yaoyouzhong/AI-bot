namespace AIBotBridge.MigratedDomestic;

sealed partial class DomesticQuotaAuthForm
{
    internal static Form CreateLanguageValidation()
    {
        if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Language fixture requires an isolated public profile");
        var service = new DomesticQuotaService();
        service.SelectProduct("baidu","package");
        var form = new DomesticQuotaAuthForm(service, hideOnUserClose: false, initialProviderId: "baidu", initializeBrowser: false);
        form._miniMaxApiKey.Name = "account-api-key";
        form._baiduSecret.Name = "account-secret";
        form._baiduPackage.Name = "account-package";
        form.Disposed += (_, _) => service.DisposeBrowser();
        return form;
    }
}
