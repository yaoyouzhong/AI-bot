using System.Globalization;
using System.Text.Json;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge
{
    internal static class AntigravityQuotaUiSelfTest
    {
        internal static void Preview(string directory)=>MigratedDomestic.DomesticQuotaAuthForm.UnifiedLocalQuotaPreview(directory);
    }
}

// Native actual unified account window: synthetic snapshots only, no WebView,
// credentials, local CLI invocation, account or real model refresh.
namespace AIBotBridge.MigratedDomestic
{
    sealed partial class DomesticQuotaAuthForm
    {
        private const TextFormatFlags QuotaWrap=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl;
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
                var service=new DomesticQuotaService{
                    LocalSubscriptionQuotas=new(()=>new QuotaSnapshot(claude,codex,sample),()=>states,id=>states.GetValueOrDefault(id),
                        ()=>selected,()=>{calls++;return Task.CompletedTask;},()=>diagnostic)
                };
                UiText.Initialize(language);
                using var form=new DomesticQuotaAuthForm(service,hideOnUserClose:false,initializeBrowser:false,configurationForPreview:_=>ProviderConfigurationStatus.Unconfirmed){
                    ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new Size(1060,720)
                };
                void Check(bool ok,string reason){if(!ok)errors.Add(language+": "+reason);}
                void Settle(){for(int i=0;i<6;i++){Application.DoEvents();form.PerformLayout();}}
                void Screenshot(string name){using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"unified-local-quota-"+language+"-"+name+".png"));}
                form.Show();Settle();form.PresentLocalQuotaSummary();
                Check(form._localQuotaRows.Count==3&&form._providerCards.Count==DomesticProviderCatalog.All.Length,"Unified local summaries or existing domestic providers missing");
                var codexText=form._localQuotaRows["codex"].Values.Text;
                var claudeText=form._localQuotaRows["claude"].Values.Text;
                var geminiText=form._localQuotaRows["antigravity"].Values.Text;
                Check(codexText.Contains(UiText.Get("history.used"))&&codexText.Contains("12%")&&codexText.Contains("34%"),"Codex used percentages were changed");
                Check(claudeText.Contains("0%")&&claudeText.Contains("—")&&!claudeText.Contains("44%")&&claudeText.Contains(UiText.Get("accounts.stale")),"Claude true zero/unknown cycle/cache semantics changed");
                Check(geminiText.Contains(UiText.Get("antigravity_quota.remaining"))&&geminiText.Contains("37.5%")&&geminiText.Contains("0%"),"Gemini actual remaining values missing");
                Check(!form._providerList.HorizontalScroll.Visible,"Unified provider sidebar horizontally clipped");
                Screenshot("overview");
                int openCount=Application.OpenForms.Count;
                form._googleDetailsButton!.PerformClick();Settle();
                Check(Application.OpenForms.Count==openCount&&form._googleDetailsOpen&&form._googleDetails!.Visible&&!form._domesticQuotaContent!.Visible,"Gemini opened another window or failed to switch detail");
                Check(calls==startCalls,"Opening quota detail invoked a provider");
                CaptureDetail(form,directory,language,"normal",results,errors);
                var details=form._googleDetails!;
                var refresh=(Button)details.Controls.Find("antigravity-quota-refresh",true).Single();
                refresh.PerformClick();Settle();Check(calls==startCalls+1,"Explicit refresh did not invoke exactly one fixture callback");
                form.Size=new Size(form.LogicalToDeviceUnits(900),form.LogicalToDeviceUnits(620));Settle();
                CaptureDetail(form,directory,language,"minimum",results,errors);
                var viewport=(Panel)details.Controls.Find("antigravity-quota-viewport",true).Single();
                viewport.ScrollControlIntoView(refresh);Settle();Screenshot("minimum-actions");
                sample=clean with{Status="unavailable",Stale=true};
                diagnostic=new(AntigravityQuotaOutcome.Timeout,"unavailable",[new(AntigravityQuotaPhase.Usage,AntigravityQuotaOutcome.Timeout,30000,null)]);
                states["antigravity"]=ProviderConfigurationStatus.ConfiguredUnavailable;
                details.Present(force:true);form.PresentLocalQuotaSummary();Settle();
                Check(form._localQuotaRows["antigravity"].Values.Text.Contains(UiText.Get("accounts.stale")),"Cached/unavailable Gemini state missing");
                var status=details.Controls.Find("antigravity-quota-status",true).Single();
                Check(status.Text.Contains(UiText.Format("antigravity_quota.diagnostic_note","usage","timeout","30000","—")),"Fixed diagnostic receipt missing from failed status");
                CaptureDetail(form,directory,language,"minimum-stale",results,errors);
                sample=clean;selected=false;details.Present(force:true);form.PresentLocalQuotaSummary();Settle();
                Check(!refresh.Enabled&&form._localQuotaRows["antigravity"].Values.Text.Contains(UiText.Get("service_status.data_disabled"))&&form._localQuotaRows["antigravity"].Values.Text.Contains(UiText.Get("accounts.stale")),"Deselected provider implies an enabled refresh");
                Check(!status.Text.Contains("timeout"),"Deselected cache reintroduced an old diagnostic");
                refresh.PerformClick();Check(calls==startCalls+1,"Deselected provider refreshed");
                Screenshot("minimum-deselected");
                ((ProviderNavigationCard)form._providerCards["qwen"]).TestKeyDown(Keys.Enter);Settle();
                Check(!form._googleDetailsOpen&&form._domesticQuotaContent!.Visible&&!details.Visible&&form._activeProvider.Id=="qwen","Existing domestic account route did not return from Gemini detail");
                Screenshot("domestic-return");
                states["antigravity"]=ProviderConfigurationStatus.Configured;
                form.Hide();
            }
            File.WriteAllText(Path.Combine(directory,"unified-local-quota-geometry.json"),JsonSerializer.Serialize(new {
                result=errors.Count==0?"pass":"fail",syntheticRefreshes=calls,previews=results,failures=errors
            },new JsonSerializerOptions{WriteIndented=true}));
            if(errors.Count!=0)throw new InvalidOperationException(string.Join(Environment.NewLine,errors));
            Console.WriteLine("UNIFIED_LOCAL_QUOTA_UI_SELF_TEST_OK zh-CN/en same window, used vs remaining, unknown/zero/stale, guarded explicit refresh, domestic return; synthetic only");
        }
        private static void CaptureDetail(Form form,string directory,string language,string size,List<object> receipts,List<string> errors)
        {
            string label=$"unified-local-quota-{language}-{size}";
            using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,label+".png"));}
            var detail=form.Controls.Find("antigravity-quota-panel",true).Single();
            var viewport=(Panel)detail.Controls.Find("antigravity-quota-viewport",true).Single();
            var body=(Panel)detail.Controls.Find("antigravity-quota-content",true).Single();
            var grid=(DataGridView)detail.Controls.Find("antigravity-quota-rows",true).Single();
            var failures=new List<string>();
            void Check(bool ok,string reason){if(!ok){failures.Add(reason);errors.Add(label+": "+reason);}}
            using var graphics=body.CreateGraphics();
            int Required(string value,Font font,int width)=>TextRenderer.MeasureText(graphics,value,font,new Size(Math.Max(1,width),int.MaxValue),QuotaWrap).Height;
            int D(int logical)=>Math.Max(1,form.LogicalToDeviceUnits(logical));
            Check(!viewport.HorizontalScroll.Visible,"Embedded detail unexpectedly needs horizontal scrolling");
            Check(body.Controls.OfType<CheckBox>().Count()==0,"Duplicate quota toggle reintroduced");
            foreach(Control control in body.Controls){
                Check(control.Visible&&control.Width>0&&control.Height>0&&body.ClientRectangle.Contains(control.Bounds),"Detail content overflow: "+control.Name);
                if(control is Label l)Check(Required(l.Text,l.Font,l.Width-l.Padding.Horizontal)<=l.Height-l.Padding.Vertical,"Detail label clipped: "+l.Name);
            }
            Check(grid.Rows.Count==5&&grid.DisplayedRowCount(false)==5,"Grid did not measure all five fixture rows");
            Check(grid.Columns.Cast<DataGridViewColumn>().Sum(c=>c.Width)<=grid.ClientSize.Width,"Grid columns overflow");
            for(int i=0;i<grid.Columns.Count;i++){
                var column=grid.Columns[i];var header=grid.GetCellDisplayRectangle(i,-1,true);var style=grid.ColumnHeadersDefaultCellStyle;
                Check(Required(column.HeaderText,style.Font??grid.Font,header.Width-style.Padding.Horizontal-D(2))+style.Padding.Vertical<=header.Height,"Grid header clipped: "+column.HeaderText);
                foreach(DataGridViewRow row in grid.Rows){
                    var cell=grid.GetCellDisplayRectangle(i,row.Index,true);var cellStyle=row.Cells[i].InheritedStyle;
                    string value=Convert.ToString(row.Cells[i].FormattedValue,CultureInfo.InvariantCulture)??"";
                    Check(cell.Width>0&&cell.Height>=row.Height-1&&Required(value,cellStyle.Font??grid.Font,cell.Width-cellStyle.Padding.Horizontal-D(2))+cellStyle.Padding.Vertical<=cell.Height,"Grid cell clipped: "+value);
                }
            }
            receipts.Add(new {language,size,dpi=form.DeviceDpi,detailWidth=detail.Width,detailHeight=detail.Height,
                rows=grid.Rows.Count,verticalScroll=viewport.VerticalScroll.Visible,failures});
        }
    }
}
