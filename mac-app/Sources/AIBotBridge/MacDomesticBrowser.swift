import AppKit
import WebKit

// WebKit owns its login store; the bridge never reads cookies, passwords,
// storage or request headers. Only known quota response bodies cross this bridge.
final class MacDomesticBrowser: NSObject, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {
    let provider: String
    let webView: WKWebView
    private let store: MacDataStore
    private let captureEnabled: () -> Bool
    private let separateDeepSeek: () -> Bool
    private let note: (String) -> Void
    private let authorizationObserved: (Bool) -> Void
    private let definition: MacModelAccountProvider
    private let contentMode: String?
    private let contentGeneration: Int
    private var lastPageScan: TimeInterval = 0
    private var lastDOMSignature: String?
    private var captureActive: Bool {
        !stopped && captureEnabled() && (contentMode == nil || store.domesticGeneration(provider) == contentGeneration)
    }
    private(set) var refreshState = MacConsoleRefreshState()
    private var loaded = false
    private var stopped = false
    nonisolated static func endpoint(provider: String, url: URL) -> Bool {
        guard url.scheme == "https", url.port == nil || url.port == 443, url.user == nil, url.password == nil else { return false }
        let host = url.host?.lowercased() ?? "", path = url.path.lowercased()
        switch provider {
        case "qwen": return host == "bailian.console.aliyun.com" && (path == "/data/api.json" || path.contains("quota") || path.contains("subscription") || path.contains("token-plan"))
        case "kimi": return ["www.kimi.com","kimi.com","api.kimi.com"].contains(host) && (path.contains("usage") || path.contains("quota") || path.hasSuffix("billingservice/getusage"))
        case "minimax": return ["platform.minimax.cn","www.minimax.cn","platform.minimaxi.com","www.minimaxi.com"].contains(host) && ["/v1/token_plan/remains","/v1/api/openplatform/coding_plan/remains","/backend/account/token_plan/remains_percent"].contains(URLComponents(url:url,resolvingAgainstBaseURL:false)?.percentEncodedPath ?? "")
        case "zhipu": return host == "bigmodel.cn" && MacDomesticQuotaParser.zhipuPaths.contains(URLComponents(url:url,resolvingAgainstBaseURL:false)?.percentEncodedPath ?? "")
        case "xiaomi": return host == "platform.xiaomimimo.com" && path == "/api/v1/tokenplan/usage"
        case "deepseek": return host == "platform.deepseek.com" && (path.hasSuffix("/get_user_summary") || path.hasSuffix("/balance"))
        default: return false
        }
    }
    init(provider: String, store: MacDataStore, persistent: Bool = true, contentMode: String? = nil,
         captureEnabled: @escaping () -> Bool, separateDeepSeek: @escaping () -> Bool = {false}, authorizationObserved: @escaping (Bool)->Void = {_ in}, note: @escaping (String) -> Void) {
        self.provider = provider; self.store = store; self.captureEnabled = captureEnabled; self.note = note; self.authorizationObserved = authorizationObserved
        self.contentMode = contentMode; contentGeneration = store.domesticGeneration(provider)
        self.separateDeepSeek = separateDeepSeek
        definition = MacModelAccountCatalog.provider(provider)!
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = persistent ? .default():.nonPersistent()
        webView = WKWebView(frame:.zero,configuration:configuration)
        super.init()
        let providerJSON = String(data:try! JSONEncoder().encode(provider),encoding:.utf8)!
        let zhipuPathsJSON = String(data:try! JSONEncoder().encode(MacDomesticQuotaParser.zhipuPaths),encoding:.utf8)!
        let script = """
        (() => {
          const provider=\(providerJSON);
          const allowed = value => { try { const u=new URL(value,location.href), p=u.pathname.toLowerCase(), h=u.hostname;
            if(u.protocol!=='https:' || (u.port && u.port!=='443') || u.username || u.password) return false;
            if(provider==='zhipu') return h==='bigmodel.cn' && \(zhipuPathsJSON).includes(u.pathname);
            if(provider==='xiaomi') return h==='platform.xiaomimimo.com' && p==='/api/v1/tokenplan/usage';
            if(provider==='qwen') return h==='bailian.console.aliyun.com' && (p==='/data/api.json'||p.includes('quota')||p.includes('subscription')||p.includes('token-plan'));
            if(provider==='kimi') return ['www.kimi.com','kimi.com','api.kimi.com'].includes(h) && (p.includes('usage')||p.includes('quota')||p.endsWith('billingservice/getusage'));
            if(provider==='minimax') return ['platform.minimax.cn','www.minimax.cn','platform.minimaxi.com','www.minimaxi.com'].includes(h) && ['/v1/token_plan/remains','/v1/api/openplatform/coding_plan/remains','/backend/account/token_plan/remains_percent'].includes(u.pathname);
            if(provider==='deepseek') return h==='platform.deepseek.com' && (p.endsWith('/get_user_summary')||p.endsWith('/balance'));
            return false;
          } catch {return false;} };
          const originalFetch=window.fetch;
          const emit=(url,status,text)=>{if(allowed(url)&&typeof text==='string'&&text.length<=1048576)window.webkit.messageHandlers.quota.postMessage({url,status,text});};
          // Keep only the financial fields needed by the bridge. The report is
          // requested in this document's authenticated same-origin context.
          let financeSequence=0, pendingLegacy=null;
          const finance=async (url,status,text)=>{
            if(new URL(url).pathname!==\(String(data:try! JSONEncoder().encode(MacDomesticQuotaParser.zhipuOverviewPath),encoding:.utf8)!)) return;
            const sequence=++financeSequence;
            if(status!==200) { emit(url,status,"{}"); return; }
            let overview; try { const x=JSON.parse(text); overview={code:x.code,data:{availableTotalBalance:x.data?.availableTotalBalance}}; } catch { return; }
            if(status===200) { try {
              // The official finance bundle exports its own report request,
              // including its authentication interceptor. Fail closed if this
              // verified module or its API changes; never inspect its headers.
              let request;
              const chunks=window.webpackChunkwd_paas_front;
              if(Array.isArray(chunks)) chunks.push([["aibot-finance-"+Date.now()],{},runtime=>{
                const module=runtime.m?.[74853];
                if(module && String(module).includes("/biz/account/query-customer-account-report")) request=runtime(74853)?.yt;
              }]);
              if(typeof request==='function') {
                pendingLegacy={sequence,data:null};
                const x=await Promise.race([request(),new Promise(resolve=>setTimeout(()=>resolve(null),8000))]);
                await new Promise(resolve=>setTimeout(resolve,100));
                if(x && pendingLegacy?.sequence===sequence && pendingLegacy.data) overview.legacy=pendingLegacy.data;
                if(pendingLegacy?.sequence===sequence) pendingLegacy=null;
              }
            } catch {} }
            if(pendingLegacy?.sequence===sequence) pendingLegacy=null;
            if(sequence===financeSequence) emit(url,status,JSON.stringify(overview));
          };
          const capture=(url,status,text)=>{
            if(provider!=='zhipu') { emit(url,status,text); return; }
            if(new URL(url).pathname===\(String(data:try! JSONEncoder().encode(MacDomesticQuotaParser.zhipuLegacyPath),encoding:.utf8)!)) {
              if(pendingLegacy && status===200) { try { const x=JSON.parse(text); pendingLegacy.data={code:x.code,data:{availableBalance:x.data?.availableBalance,totalSpendAmount:x.data?.totalSpendAmount}}; } catch {} }
            } else finance(url,status,text);
          };
          window.fetch=async function(...args){const response=await originalFetch.apply(this,args);if(allowed(response.url))response.clone().text().then(text=>capture(response.url,response.status,text)).catch(()=>{});return response;};
          const send=XMLHttpRequest.prototype.send;XMLHttpRequest.prototype.send=function(...args){this.addEventListener('load',()=>{if(allowed(this.responseURL)){try{capture(this.responseURL,this.status,this.responseType==='json'?JSON.stringify(this.response):this.responseText);}catch{}}},{once:true});return send.apply(this,args);};
        })();
        """
        webView.configuration.userContentController.addUserScript(.init(source:script,injectionTime:.atDocumentStart,forMainFrameOnly:true))
        webView.configuration.userContentController.add(self,name:"quota")
        webView.navigationDelegate = self; webView.uiDelegate = self
    }
    func loadIfNeeded() { if !loaded { reload() } }
    func reload() {
        loaded = true; lastDOMSignature = nil; refreshState.start(Date().timeIntervalSince1970)
        note(captureActive ? "正在加载官方控制台；等待登录或额度响应…":"官方控制台；额度仍使用已选择的数据来源。")
        webView.load(URLRequest(url:MacModelAccountCatalog.entry(provider,mode:contentMode ?? "console") ?? definition.url))
    }
    func tick(now: Date = Date(), interactive: Bool) {
        guard captureActive else { return }
        let time = now.timeIntervalSince1970
        if let mode = contentMode, MacDomesticPlanPage.supports(provider,mode:mode), (refreshState.awaiting || interactive), time-lastPageScan >= 5 {
            lastPageScan = time
            if let url = webView.url, MacDomesticPlanPage.allows(provider,mode:mode,url:url) {
                webView.evaluateJavaScript(MacDomesticPlanPage.script) { [weak self] result,error in
                    guard let self, error == nil, self.captureActive, self.webView.url == url,
                          let rows = result as? [[String:Any]],
                          let encoded = try? JSONSerialization.data(withJSONObject:rows,options:.sortedKeys),
                          let value = try? MacDomesticPlanPage.parse(provider,mode:mode,rows:rows,now:now) else { return }
                    let signature = MacTab5Protocol.sha256(encoded)
                    guard self.lastDOMSignature != signature else { return }
                    if self.store.updateDomesticContent(value,provider:provider,mode:mode,generation:self.contentGeneration) {
                        self.lastDOMSignature = signature; self.refreshState.success(time); self.note("已读取网页可见套餐进度，实际账号页面待验证。")
                    }
                }
            }
        }
        if refreshState.timeout(time) { markStale(); note("尚未取得新的额度响应；保留上次数据。请检查右侧登录状态，或刷新网页重试。") }
        if refreshState.due(time,interactive:interactive) { reload() }
    }
    func stop() {
        stopped = true; webView.stopLoading(); webView.configuration.userContentController.removeScriptMessageHandler(forName:"quota")
        webView.navigationDelegate = nil; webView.uiDelegate = nil
    }
    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        let origin = message.frameInfo.securityOrigin
        guard captureActive, message.frameInfo.isMainFrame, origin.protocol == "https",
              let originURL = URL(string:"https://"+origin.host),
              MacModelAccountCatalog.navigationAllowed(originURL,provider:provider,mainFrame:true),
              let body = message.body as? [String:Any], let raw = body["url"] as? String,
              let url = URL(string:raw), Self.endpoint(provider:provider,url:url),
              let status = body["status"] as? Int, let text = body["text"] as? String, text.utf8.count <= 1_048_576 else { return }
        receive(status:status,bytes:Data(text.utf8),url:url)
    }
    func receive(status: Int, bytes: Data, now: Date = Date(), url: URL? = nil) {
        guard captureActive, url == nil || Self.endpoint(provider:provider,url:url!) else { return }
        if provider == "zhipu", url?.path == MacDomesticQuotaParser.zhipuLegacyPath { return }
        guard status == 200 else {
            if status == 401 || status == 403 { authorizationObserved(false) }
            refreshState.fail(now.timeIntervalSince1970,login:status == 401 || status == 403)
            markStale()
            note(status == 401 || status == 403 ? "登录已失效或未获授权，请在右侧重新登录；保留上次数据。":status == 429 ? "官方接口限流，5 分钟后重试；保留上次数据。":"官方额度请求失败（HTTP \(status)），保留上次数据。")
            return
        }
        do {
            let value = try provider == "zhipu" && url?.path == MacDomesticQuotaParser.zhipuOverviewPath
                ? MacDomesticQuotaParser.zhipuPair(bytes,now:now)
                : MacDomesticSources.parse(provider,mode:contentMode ?? "console",bytes:bytes,now:now,capturePath:url?.path)
            if provider == "deepseek" { store.updateDeepSeekWeb(value) }
            if let mode = contentMode {
                guard store.updateDomesticContent(value,provider:provider,mode:mode,generation:contentGeneration) else { return }
            } else if provider != "deepseek" || !separateDeepSeek() { store.updateDomestic(value,validatedGLMPair:provider == "zhipu" && url?.path == MacDomesticQuotaParser.zhipuOverviewPath) }
            authorizationObserved(true)
            refreshState.success(now.timeIntervalSince1970)
            note("已取得官方账户数据；关闭此窗口后仍会后台刷新。")
        } catch { /* Unrelated JSON never replaces a successful quota sample. */ }
    }
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction, decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        guard let url = action.request.url, MacModelAccountCatalog.navigationAllowed(url,provider:provider,mainFrame:action.targetFrame?.isMainFrame ?? true) else {
            if action.targetFrame?.isMainFrame ?? true { note("此页面跳转不在已知官方登录地址内；可使用“在浏览器打开”完成查看。") }
            decisionHandler(.cancel); return
        }
        decisionHandler(.allow)
    }
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        if action.targetFrame == nil, let url = action.request.url, MacModelAccountCatalog.navigationAllowed(url,provider:provider,mainFrame:true) { webView.load(action.request) }
        return nil
    }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        if let mode = contentMode, MacDomesticPlanPage.supports(provider,mode:mode) {
            lastDOMSignature = nil
            refreshState.start(Date().timeIntervalSince1970)
        }
    }
    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { failed(error) }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { failed(error) }
    private func failed(_ error: Error) {
        guard (error as NSError).code != NSURLErrorCancelled else { return }
        refreshState.fail(Date().timeIntervalSince1970); if captureActive { markStale() }
        note("官方网页加载失败，请检查网络或稍后刷新；保留上次数据。")
    }
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        refreshState.fail(Date().timeIntervalSince1970); note("网页进程已停止，将在后台重试；也可手动刷新。")
        if captureActive { markStale() }
    }
    private func markStale() {
        if let mode = contentMode {
            store.markDomesticContentStale(provider,mode:mode,generation:contentGeneration)
            return
        }
        if provider == "deepseek" { store.markDeepSeekWebStale() }
        if provider != "deepseek" || !separateDeepSeek() { store.markDomesticStale(provider) }
    }
}
