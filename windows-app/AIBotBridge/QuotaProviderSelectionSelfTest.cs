using AIBotBridge.MigratedDomestic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIBotBridge;

internal static class QuotaProviderSelectionSelfTest
{
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    internal static void Run()
    {
        var tab=new RegisteredDevice(Guid.NewGuid().ToString("N"),HardwareKind.Tab5,"TAB5",true,"001122334455",["quotas"],["qwen","deepseek"]);
        var esp=new RegisteredDevice(Guid.NewGuid().ToString("N"),HardwareKind.Esp8266,"ESP",true,null,["quotas"],[]){QuotaProviderOverrides=new()};
        var empty=new DeviceRegistry(1,true,false,false,[]);
        var configured=new Dictionary<string,ProviderConfigurationStatus>{{"qwen",ProviderConfigurationStatus.Configured},{"claude",ProviderConfigurationStatus.ConfiguredUnavailable},{"antigravity",ProviderConfigurationStatus.Configured},{"stepfun",ProviderConfigurationStatus.NotConfigured},{"codex",ProviderConfigurationStatus.Unconfirmed}};
        Check(QuotaProviderSelection.SelectedForDevice(tab,null,configured).SetEquals(["qwen","deepseek","claude","antigravity"]),"Legacy explicitly selected domestic choices or auto main default lost");
        Check(QuotaProviderSelection.SelectedForDevice(tab,false,configured).SetEquals(["qwen","deepseek","claude"]),"Legacy explicit Google false ignored");
        Check(QuotaProviderSelection.Checked(tab,"antigravity",true,ProviderConfigurationStatus.Unconfirmed),"Legacy explicit Google true ignored");
        Check(QuotaProviderSelection.SelectedForDevice(esp,null,configured).SetEquals(["qwen","claude","antigravity"]),"New auto selection treated unknown/not configured as configured");
        Check(QuotaProviderSelection.Candidates(empty,null).Count==11&&QuotaProviderSelection.Candidates(empty,false).Count==10,"Zero devices must preserve configured defaults/old explicit false");
        var off=DeviceRegistryStore.ProviderIds.ToDictionary(id=>id,_=>false);
        var tabOff=tab with {QuotaProviderOverrides=new(off)};var espOff=esp with {QuotaProviderOverrides=new(off)};
        Check(QuotaProviderSelection.Candidates(empty with {Devices=[tabOff,espOff]},null).Count==0,"All clear still acquired");
        Check(QuotaProviderSelection.Candidates(empty with {Devices=[tab with {Enabled=false},esp with {Sources=[]}]},null).Count==0,"Disabled devices/source still acquired");
        tabOff.QuotaProviderOverrides!["codex"]=true;espOff.QuotaProviderOverrides!["claude"]=true;
        var both=empty with {Devices=[tabOff,espOff]};
        Check(QuotaProviderSelection.Candidates(both,null).SetEquals(["codex","claude"]),"Global acquisition is not the enabled device union");
        Check(QuotaProviderSelection.LegacyWebCandidates(both,null).Count==0,"Deselected old web source still authorized by cache");
        Check(QuotaProviderSelection.LegacyWebCandidates(empty with {Devices=[tab]},null).SetEquals(["qwen","deepseek"]),"Original explicit legacy web selection lost");
        using(var g=new QuotaCollectionGate()){
            g.Set(["codex"]);using var inFlight=g.Lease("codex")!;g.Set([]);
            Check(inFlight.IsCancellationRequested&&g.Lease("codex") is null,"Deselection did not stop acquisition");
            g.Set(["codex"]);using var fresh=g.Lease("codex")!;
            Check(inFlight.IsCancellationRequested&&!fresh.IsCancellationRequested,"Fast reselect revived canceled work");
        }
        var json=JsonSerializer.Serialize(tabOff);
        Check(json.Contains("quotaProviderOverrides")&&JsonSerializer.Deserialize<RegisteredDevice>(json)?.QuotaProviderOverrides?.GetValueOrDefault("codex")==true&&JsonSerializer.Deserialize<RegisteredDevice>(JsonSerializer.Serialize(tab))?.QuotaProviderOverrides is null,"Override schema round trip changed");
        var now=DateTimeOffset.UtcNow;
        var main=new ProviderQuotaSnapshot("codex",null,12,now,34,now,null,[],now,false);
        var domestic=new DomesticProviderQuotaSnapshot("qwen",null,1,now,2,now,10,null,"CNY",now,false);
        var google=AntigravityQuota.Parse(AntigravityQuotaSelfTest.Sample,now);
        var s=new StatusSnapshot(1,"12:00",0,0,now,new("idle",null),new("idle",null),Quotas:new(main,main,google),DomesticQuotas:new(domestic,domestic,domestic,domestic,domestic,domestic,domestic,domestic));
        JsonNode Tab(StatusSnapshot snapshot)=>JsonNode.Parse(Tab5Protocol.Snapshot(snapshot,"001122334455","fixture",1,inputClock:()=>0))!["data"]!;
        var flags=QuotaProviderSelection.Tab5Flags(tab,null,configured);
        var projected=QuotaProviderSelection.Project(s,QuotaProviderSelection.SelectedForDevice(tab,null,configured)) with {Tab5Configuration=flags};
        var packet=Tab(projected);var rows=packet["quotaDetails"]!;
        Check(rows[0]!["configured"]!.GetValue<bool>()&&rows[1]!["configured"] is null&&rows[2]!["id"]!.GetValue<string>()=="alibaba"&&rows[2]!["configured"]!.GetValue<bool>()&&!rows[7]!["configured"]!.GetValue<bool>(),"TAB5 configuration mapping");
        Check(packet["quotas"]!["antigravity"]!["configured"]!.GetValue<bool>()&&Tab(s)["quotaDetails"]![0]!["configured"] is null,"TAB5 Google or legacy flags");
        var missing=Tab(projected with {Quotas=null});
        Check(missing["quotas"] is null&&missing["antigravityConfiguration"]!["configured"]!.GetValue<bool>(),"Absent Google must not fabricate a sample");
        var disabled=Tab(QuotaProviderSelection.Project(s,new HashSet<string>()) with {Tab5Configuration=QuotaProviderSelection.Tab5Flags(tabOff,null,configured)});
        Check(disabled["quotas"]?["antigravity"] is null&&!disabled["antigravityConfiguration"]!["configured"]!.GetValue<bool>(),"Disabled Google leaked cache");
        var selected=QuotaProviderSelection.Project(s,new HashSet<string>{"codex","qwen"});
        Check(selected.Quotas?.Claude is null&&selected.Quotas?.Antigravity is null&&selected.Quotas?.Codex==main&&selected.DomesticQuotas?.Alibaba==domestic&&selected.DomesticQuotas?.Kimi is null&&selected.DomesticQuotas?.MiniMax is null&&selected.DomesticQuotas?.DeepSeek is null&&selected.DomesticQuotas?.Zhipu is null&&selected.DomesticQuotas?.StepFun is null&&selected.DomesticQuotas?.Baidu is null&&selected.DomesticQuotas?.Xiaomi is null,"Device quota suppression failed");
        Check(s.Quotas?.Antigravity==google&&s.Quotas?.Claude==main&&s.DomesticQuotas?.Kimi==domestic,"Projection mutated local cache");
        var espSelected=QuotaProviderSelection.Project(s,new HashSet<string>{"antigravity"});
        foreach(var wire in new[]{DeviceStatusFrame.Create(espSelected)["data"]!,DeviceStatusFrame.CreateLan(espSelected)}){
            var gemini=wire["quotas"]!["antigravity"]!["groups"]![0]!["windows"]!;
            Check(gemini[0]!["durationSeconds"]!.GetValue<int>()==18000&&gemini[0]!["remainingPercent"]!.GetValue<double>()==37.5&&gemini[1]!["durationSeconds"]!.GetValue<int>()==604800&&gemini[1]!["remainingPercent"]!.GetValue<double>()==0,"Selected ESP quota changed 5h/weekly identity or true zero");
            Check(wire["quotas"]!["codex"] is null&&wire["quotas"]!["claude"] is null,"ESP selection leaked other quotas");
        }
        foreach(var omitted in new[]{QuotaProviderSelection.Project(s,new HashSet<string>()),s with{Quotas=new(main,main)}})
            foreach(var wire in new[]{DeviceStatusFrame.Create(omitted)["data"]!,DeviceStatusFrame.CreateLan(omitted)})
                Check(wire["quotas"]?["antigravity"] is null,"Deselected or legacy ESP wire retained an Antigravity quota");
        Console.WriteLine("QUOTA_PROVIDER_SELECTION_SELF_TEST_OK tri-state/migration/union/no-device/disabled/cancel/device-projection/cache-retention/ESP-wire-zero-unknown");
    }
    internal static void Preview(string directory){
        Run();Directory.CreateDirectory(directory);
        foreach(var lang in new[]{"zh-CN","en"}){
            UiText.Initialize(lang);
            var path=Path.Combine(directory,"selection-"+lang+".json");var store=new DeviceRegistryStore(path);
            var tab=new RegisteredDevice(Guid.NewGuid().ToString("N"),HardwareKind.Tab5,"TAB5",true,"001122334455",DeviceRegistryStore.SourceIds,[]){QuotaProviderOverrides=new()};
            store.Add(tab);
            ProviderConfigurationStatus State(string id)=>id is "codex" or "antigravity"?ProviderConfigurationStatus.Configured:id=="kimi"?ProviderConfigurationStatus.ConfiguredUnavailable:id=="stepfun"?ProviderConfigurationStatus.NotConfigured:ProviderConfigurationStatus.Unconfirmed;
            using var form=new DeviceDataForm(store,tab.Id,State){ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000)};
            form.Show();Application.DoEvents();form.PerformLayout();Application.DoEvents();
            var models=(TableLayoutPanel)form.Controls.Find("provider-options",true).Single();
            Check(models.Controls.OfType<CheckBox>().Count()==11&&models.GetRow(models.Controls.Find("provider-kimi",false).Single())==1&&models.GetRow(models.Controls.Find("provider-codex",false).Single())==2&&models.GetRow(models.Controls.Find("provider-antigravity",false).Single())==3,"Configured-first order or unified choices missing");
            Check(models.Controls.Find("provider-codex",false).OfType<CheckBox>().Single().Checked&&models.Controls.Find("provider-antigravity",false).OfType<CheckBox>().Single().Checked&&!models.Controls.Find("provider-stepfun",false).OfType<CheckBox>().Single().Checked,"Default selection failed");
            void settle(){for(int i=0;i<5;i++)Application.DoEvents();form.PerformLayout();}
            void capture(string suffix){using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,"quota-selection-"+lang+suffix+".png"));}
            capture("");
            form.Size=form.MinimumSize;settle();capture("-minimum");
            var body=(FlowLayoutPanel)models.Parent!;
            Check(body.Controls.Cast<Control>().All(c=>!c.Visible||c.Right+c.Margin.Right-body.AutoScrollPosition.X<=body.ClientSize.Width-body.Padding.Right),"Provider content exceeds real viewport width");
            Check(!body.HorizontalScroll.Visible,"Provider list requires horizontal scrolling at minimum width");
            body.ScrollControlIntoView(models);body.AutoScrollPosition=new Point(0,Math.Max(0,body.DisplayRectangle.Height-body.ClientSize.Height));settle();capture("-minimum-bottom");
            foreach(var label in models.Controls.OfType<Label>()){
                var available=Math.Max(1,label.Width-label.Padding.Horizontal);
                var measured=TextRenderer.MeasureText(label.Text,label.Font,new Size(available,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl);
                Check(measured.Height<=label.Height-label.Padding.Vertical+2,$"Provider text clipped: {label.Name} ({label.Text})");
            }

            ((CheckBox)models.Controls.Find("provider-antigravity",false).Single()).Checked=false;
            ((Button)form.Controls.Find("save-data",true).Single()).PerformClick();Application.DoEvents();
            Check(store.Snapshot.Devices.Single().QuotaProviderOverrides is {Count:1} saved&&saved.GetValueOrDefault("antigravity",true)==false,"Saving one choice froze untouched automatic defaults");
        }
        Console.WriteLine("QUOTA_PROVIDER_SELECTION_UI_SELF_TEST_OK bilingual order, auto default, explicit choice save, no provider calls");
    }
}
