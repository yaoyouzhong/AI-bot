using System.Text.Json;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge
{
    internal static class AntigravityQuotaUiSelfTest
    {
        internal static void Preview(string directory)=>MigratedDomestic.DomesticQuotaAuthForm.UnifiedLocalQuotaPreview(directory);
    }
}

// Native actual account window: verify the removed Gemini-specific entry is
// absent, with synthetic snapshots only; no credentials, browser, local CLI
// invocation, account or model refresh.
namespace AIBotBridge.MigratedDomestic
{
    sealed partial class DomesticQuotaAuthForm
    {
        internal static void UnifiedLocalQuotaPreview(string directory)
        {
            if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Unified quota fixture requires isolated profile");
            Directory.CreateDirectory(directory);
            var now=DateTimeOffset.Parse("2032-01-06T13:00:00Z");
            var clean=AntigravityQuota.Parse(AntigravityQuotaSelfTest.Sample,now);
            var codex=new ProviderQuotaSnapshot("codex",null,12,now,34,now,null,[],now,false){PrimaryWindowSeconds=18000,WeeklyWindowSeconds=604800};
            var claude=codex with{Provider="claude",PrimaryPercent=0,WeeklyPercent=44,WeeklyWindowSeconds=172800,Stale=true};
            var states=new Dictionary<string,ProviderConfigurationStatus>{
                ["codex"]=ProviderConfigurationStatus.Configured,["claude"]=ProviderConfigurationStatus.ConfiguredUnavailable,["antigravity"]=ProviderConfigurationStatus.Configured
            };
            var results=new List<object>();var errors=new List<string>();int calls=0;
            foreach(var language in new[]{"zh-CN","en"}){
                int startCalls=calls;
                var sample=clean;bool selected=true;AntigravityQuotaDiagnostic? diagnostic=null;
                var configReads=new List<string>();
                var service=new DomesticQuotaService{
                    LocalSubscriptionQuotas=new(()=>new QuotaSnapshot(claude,codex,sample),()=>states,id=>{configReads.Add(id);return states.GetValueOrDefault(id);},
                        ()=>selected,()=>{calls++;return Task.CompletedTask;},()=>diagnostic)
                };
                UiText.Initialize(language);
                using var form=new DomesticQuotaAuthForm(service,hideOnUserClose:false,initializeBrowser:false,configurationForPreview:_=>ProviderConfigurationStatus.Unconfirmed){
                    ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new Size(1060,720)
                };
                void Check(bool ok,string reason){if(!ok)errors.Add(language+": "+reason);}
                void Settle(){for(int i=0;i<6;i++){Application.DoEvents();form.PerformLayout();}}
                IEnumerable<Control> Controls(Control root){
                    yield return root;
                    foreach(Control child in root.Controls)foreach(var nested in Controls(child))yield return nested;
                }
                bool SpecificName(string? value)=>value?.Contains("antigravity",StringComparison.OrdinalIgnoreCase)==true||value?.Contains("gemini",StringComparison.OrdinalIgnoreCase)==true;
                void AccountLayout(string name){
                    var controls=Controls(form).ToArray();
                    Check(form._localQuotaRows.Keys.Order().SequenceEqual(new[]{"claude","codex"})&&form._providerCards.Count==DomesticProviderCatalog.All.Length,"Original Codex/Claude summaries or domestic accounts missing");
                    Check(form._providerCards.Keys.All(id=>!SpecificName(id))&&controls.All(c=>!SpecificName(c.Name)&&!SpecificName(c.Text)),"Gemini-specific account item/control/text reintroduced");
                    Check(!controls.Any(c=>c is AntigravityQuotaPanel),"Provider-specific quota detail panel still exists in the account window");
                    Check(!form._providerList.HorizontalScroll.Visible,"Provider sidebar horizontally clipped");
                    Check(configReads.All(id=>id is "codex" or "claude"),"Account window probed the removed provider");
                    Check(calls==startCalls,"Account window invoked Gemini quota refresh");
                    using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"unified-local-quota-"+language+"-"+name+".png"));
                    results.Add(new{language,size=name,dpi=form.DeviceDpi,width=form.Width,height=form.Height,accountControls=controls.Length,providerCount=form._providerCards.Count,horizontalScroll=form._providerList.HorizontalScroll.Visible});
                }
                form.Show();Settle();form.PresentLocalQuotaSummary();
                var codexText=form._localQuotaRows["codex"].Values.Text;
                var claudeText=form._localQuotaRows["claude"].Values.Text;
                Check(codexText.Contains(UiText.Get("history.used"))&&codexText.Contains("12%")&&codexText.Contains("34%"),"Codex used percentages were changed");
                Check(claudeText.Contains("0%")&&claudeText.Contains("—")&&!claudeText.Contains("44%")&&claudeText.Contains(UiText.Get("accounts.stale")),"Claude true zero/unknown cycle/cache semantics changed");
                AccountLayout("overview");
                form.Size=new Size(form.LogicalToDeviceUnits(900),form.LogicalToDeviceUnits(620));Settle();
                AccountLayout("minimum");
                var openCount=Application.OpenForms.Count;
                sample=clean with{Status="unavailable",Stale=true};selected=false;
                diagnostic=new(AntigravityQuotaOutcome.Timeout,"unavailable",[new(AntigravityQuotaPhase.Usage,AntigravityQuotaOutcome.Timeout,30000,null)]);
                states["antigravity"]=ProviderConfigurationStatus.ConfiguredUnavailable;
                form.PresentLocalQuotaSummary();Settle();
                Check(form._localQuotaRows["codex"].Values.Text==codexText&&form._localQuotaRows["claude"].Values.Text==claudeText,"Gemini state changed original local account summaries");
                ((ProviderNavigationCard)form._providerCards["qwen"]).TestKeyDown(Keys.Enter);Settle();
                Check(Application.OpenForms.Count==openCount&&form._activeProvider.Id=="qwen","Existing domestic account route changed");
                AccountLayout("domestic-selection");
                states["antigravity"]=ProviderConfigurationStatus.Configured;
                form.Hide();
            }
            File.WriteAllText(Path.Combine(directory,"unified-local-quota-geometry.json"),JsonSerializer.Serialize(new {
                result=errors.Count==0?"pass":"fail",syntheticRefreshes=calls,previews=results,failures=errors
            },new JsonSerializerOptions{WriteIndented=true}));
            if(errors.Count!=0)throw new InvalidOperationException(string.Join(Environment.NewLine,errors));
            Console.WriteLine("UNIFIED_LOCAL_QUOTA_UI_SELF_TEST_OK zh-CN/en normal/minimum, no provider-specific entry or refresh, original local summaries and domestic navigation; synthetic only");
        }
    }
}
