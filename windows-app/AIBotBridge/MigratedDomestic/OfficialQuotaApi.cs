using CredentialStore = AIBotBridge.MigratedWeather.CredentialStore;
using Settings = AIBotBridge.MigratedWeather.Settings;

namespace AIBotBridge.MigratedDomestic;

sealed partial class DomesticQuotaService
{
    internal readonly QuotaRefreshHealth RefreshHealth = new();
    private readonly HashSet<string> _apiBusy = new();
    internal static bool SupportsOfficialApi(string provider) => provider is "deepseek" or "minimax" or "kimi" or "stepfun" or "baidu" or "zhipu" or "xiaomi";
    private static string Target(string provider) => provider switch {
        "deepseek" => "AI-bot/DeepSeekApiKey", "kimi" => "AI-bot/KimiLocalUsageToken",
        "stepfun" => "AI-bot/StepFunApiKey", "baidu" => "AI-bot/BaiduModelPackage",
        "zhipu" => "AI-bot/ZhipuCodingPlanKey",
        "xiaomi" => "AI-bot/MiMoPersonalTokenPlanKey",
        "minimax" => MiniMaxCredentialTarget, _ => throw new ArgumentOutOfRangeException(nameof(provider)) };
    private string ApiKey(string provider) => provider switch
    {
        "minimax" => MiniMaxApiKey(),
        "xiaomi" when _xiaomiTestKey != null => _xiaomiTestKey(),
        _ => CredentialStore.Read(Target(provider)).Trim()
    };
    internal bool HasOfficialApi(string provider) => SupportsSelectedApi(provider)
        && (provider == "xiaomi" ? XiaomiPlanApi.IsPersonalKey(ApiKey(provider)) : ApiKey(provider).Length > 0);
    internal bool UsesOnlyOfficialApi(string provider) => provider == "xiaomi" ? XiaomiUsesApi : provider != "deepseek" && HasOfficialApi(provider);
    private string DeepSeekKeyScope() {
        var key=ApiKey("deepseek");
        return key.Length==0?"web":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
    }
    internal void SaveOfficialApiKey(string provider, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        key = key.Trim();
        if (provider == "xiaomi" && !XiaomiPlanApi.IsPersonalKey(key)) throw new FormatException("Invalid MiMo personal plan key.");
        lock (_lock)
        {
            CredentialStore.Write(Target(provider), key);
            Interlocked.Increment(ref _revision);
            _backoffUntil.Remove(provider);
            if (provider == "xiaomi") RefreshHealth.Recover(provider);
        }
    }
    internal static int KimiPort => int.TryParse(Settings.Get("kimi_usage_port"), out var port) && port is >=1024 and <=65535 ? port : 58627;
    internal async Task<(bool Success, string Message)> RefreshOfficialApi(string provider,CancellationToken cancellationToken=default)
    {
        if(cancellationToken.IsCancellationRequested)return (false,"已停止自动采集。");
        lock (_lock) {
            if (_backoffUntil.TryGetValue(provider,out var until) && until > DateTime.UtcNow) return (false,"接口限流退避中，请稍后重试。");
            if (!_apiBusy.Add(provider)) return (false,"正在查询，请稍候。");
        }
        string? xiaomiKey = null;
        try
        {
            if (!SupportsSelectedApi(provider)) return (false,"当前统计内容使用网页登录查询。");
            var selectedProduct = Product(provider);
            var key = ApiKey(provider);
            if (key.Length == 0) return (false,"尚未配置接口凭据，请在桥接 App 中保存并测试。");
            (bool Success, string Message) result;
            if (provider == "deepseek")
            {
                var response = await DeepSeekBalanceApi.FetchAsync(key, Snapshot.DeepSeekCurrency == "USD" ? "USD" : "CNY",cancellationToken:cancellationToken);
                if (response.RateLimited) BackOff(provider);
                if (key != ApiKey(provider) || Product(provider) != selectedProduct) return (false,"配置已更换，请重新查询。");
                if (response.Success) SetDeepSeek(response.Balance!.Value, response.Currency, fromApi:true);
                result = (response.Success, response.Success ? $"DeepSeek 官方 API 已更新：{response.Currency} {response.Balance:0.00}。" : response.Error);
            }
            else if (provider == "kimi")
            {
                var value = await KimiUsageApi.FetchAsync(key, KimiPort,cancellationToken:cancellationToken);
                if (key != ApiKey(provider) || Product(provider) != selectedProduct) return (false,"配置已更换，请重新查询。");
                SetKimi(value);
                result = (true,"Kimi Code 官方本地服务已更新账户提供的额度窗口。");
            }
            else if (provider == "zhipu") {
                var value = await QuotaSourceApi.FetchAsync(provider, key,cancellationToken:cancellationToken);
                if (key != ApiKey(provider) || Product(provider) != "coding") return (false,"配置已更换，请重新查询。");
                SetPlan(provider, "coding", value);
                result = (true,"智谱 Coding Plan 额度已更新（个人版）。");
            }
            else if (provider == "xiaomi")
            {
                xiaomiKey = key;
                if (!XiaomiPlanApi.IsPersonalKey(key)) return (false, "请输入个人 Token Plan 的 tp- Key。");
                var value = await QuotaSourceApi.FetchAsync(provider, key, _xiaomiTestClient,cancellationToken);
                lock (_lock)
                {
                    if (!XiaomiRequestCurrent(key)) return (false, "额度来源或凭据已更换，请重新查询。");
                    _snapshot.XiaomiApiQuota = value;
                    _snapshot.XiaomiApiKeyScope = XiaomiKeyScope(key);
                    Save();
                    RefreshHealth.Recover(provider);
                }
                return (true, "小米 Token Plan 额度已更新。");
            }
            else if (provider is "stepfun" or "baidu") {
                var value = await AdditionalQuotaApi.FetchAsync(provider, key,cancellationToken:cancellationToken);
                if (key != ApiKey(provider) || Product(provider) != selectedProduct) return (false,"配置已更换，请重新查询。");
                SetAdditional(value);
                result = (true, provider == "stepfun" ? $"阶跃星辰开放平台余额：CNY {value.Balance:0.00}（不是 Step Plan 额度）" : $"千帆模型资源包 {value.Plan}：已用 {value.PlanPercent:0.##}%；不包含云余额。");
            }
            else result = await RefreshMiniMaxCore(cancellationToken);
            if (result.Success) RefreshHealth.Recover(provider);
            else RefreshHealth.Fail(provider,result.Message);
            return result;
        }
        catch(OperationCanceledException) when(cancellationToken.IsCancellationRequested){return (false,"已停止自动采集。");}
        catch (Exception) when (xiaomiKey != null && !XiaomiRequestCurrent(xiaomiKey))
        {
            return (false, "额度来源或凭据已更换，请重新查询。");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests) {
            BackOff(provider);
            var message="供应商接口限流，5 分钟后自动重试；已保留上次结果。";
            RefreshHealth.Fail(provider,message); return (false,message);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) {
            var message="接口凭据无效或权限不足，请检查 API Key 或 AK/SK 的查询权限；已保留上次结果。";
            RefreshHealth.Fail(provider,message); return (false,message);
        }
        catch (Exception)
        {
            var message = provider == "kimi" ? "Kimi 官方本地接口暂不可用，请检查 kimi web 服务、端口、访问令牌及登录状态；已保留上次结果。"
                : "额度 API 查询失败，请检查网络和接口凭据；已保留上次结果。";
            RefreshHealth.Fail(provider,message);
            return (false,message);
        }
        finally { lock (_lock) _apiBusy.Remove(provider); }
    }
    internal bool WasAuthorized(string provider)
    {
        if (provider == "xiaomi" && XiaomiUsesApi) return HasOfficialApi(provider);
        if (SelectedIsPlan(provider) && provider is not ("minimax" or "kimi" or "xiaomi") && !(provider == "qwen" && Product(provider) == "token"))
            return Plan(provider) != null;
        var s = Snapshot;
        return provider switch { "qwen"=>s.QwenFetchedAt.HasValue, "kimi"=>s.KimiFetchedAt.HasValue,
            "minimax"=>s.MiniMaxFetchedAt.HasValue, "deepseek"=>s.DeepSeekFetchedAt.HasValue,
            "zhipu"=>s.Zhipu != null, "xiaomi"=>s.XiaomiFetchedAt.HasValue, "stepfun"=>s.StepFun != null, "baidu"=>s.Baidu != null, _=>false };
    }
    internal void ReportWebFailure(string provider, string message, bool explicitlyRequested = false)
    {
        if(provider=="deepseek") {
            RefreshHealth.Fail("deepseek-web",message);
            if(HasOfficialApi(provider))return;
        }
        if (DomesticProviderCatalog.All.FirstOrDefault(x=>x.Id==provider)?.CaptureSupported!=true
            || HasOfficialApi(provider) || provider == "xiaomi" && XiaomiUsesApi) return;
        var s = Snapshot;
        bool configured = WasAuthorized(provider) || provider switch { "qwen" => s.QwenFetchedAt.HasValue, "kimi" => s.KimiFetchedAt.HasValue,
            "minimax" => s.MiniMaxFetchedAt.HasValue, "deepseek" => s.DeepSeekFetchedAt.HasValue, "zhipu" => s.Zhipu != null, "xiaomi" => s.XiaomiFetchedAt.HasValue, _ => false };
        if (configured || explicitlyRequested) RefreshHealth.Fail(provider,message);
    }
}
