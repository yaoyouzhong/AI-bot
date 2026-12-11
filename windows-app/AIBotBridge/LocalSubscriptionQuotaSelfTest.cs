namespace AIBotBridge;

internal static class LocalSubscriptionQuotaSelfTest
{
    internal static void Run()
    {
        static void Check(bool success,string message){if(!success)throw new InvalidOperationException(message);}
        var now=DateTimeOffset.Parse("2032-01-06T13:00:00Z");
        var main=new ProviderQuotaSnapshot("codex",null,0,now,34.5,now,null,[],now,false){PrimaryWindowSeconds=18000,WeeklyWindowSeconds=604800};
        Check(LocalSubscriptionQuotaPresentation.MainUsed(main)==("0%","34.5%"),"Used amount/zero was relabeled or changed");
        Check(LocalSubscriptionQuotaPresentation.MainUsed(main with{PrimaryWindowSeconds=3600,WeeklyWindowSeconds=null})==("—","—"),"Unknown windows fabricated");
        Check(LocalSubscriptionQuotaPresentation.MainUsed(main with{PrimaryPercent=null,WeeklyPercent=double.NaN})==("—","—"),"Unknown/invalid used amount fabricated");
        var google=AntigravityQuota.Parse(AntigravityQuotaSelfTest.Sample,now);
        Check(LocalSubscriptionQuotaPresentation.GeminiRemaining(google,"unavailable")==("37.5%","0%"),"Gemini remaining exact percentage/zero");
        Check(LocalSubscriptionQuotaPresentation.GeminiRemaining(google with{Groups=google.Groups.Where(g=>g.Id!="gemini").ToArray()},"unavailable")==("—","—"),"Other model group mistaken for Gemini");
        Check(LocalSubscriptionQuotaPresentation.GeminiRemaining(google with{Stale=true,Status="unavailable"},"unavailable")==("37.5%","0%"),"Cached provider amounts lost");
        Check(LocalSubscriptionQuotaPresentation.GeminiRemaining(null,"unavailable")==("—","—"),"Unknown sample fabricated");
        Check(LocalSubscriptionQuotaPresentation.Amount(null,14.25,false,"unavailable")=="14.25"&&
            LocalSubscriptionQuotaPresentation.Amount(55,null,true,"unavailable")=="unavailable"&&
            LocalSubscriptionQuotaPresentation.Amount(null,null,false,"unavailable")=="—"&&
            LocalSubscriptionQuotaPresentation.Amount(10,20,false,"unavailable")=="—","Count/disabled/unknown were conflated");
        Console.WriteLine("UNIFIED_LOCAL_QUOTA_PRESENTATION_SELF_TEST_OK used/remaining exact periods/zero/unknown/disabled/count/cache/independent model group");
    }
}
