namespace AIBotBridge;

internal static class AntigravityQuotaUiSelfTest
{
    internal static void Preview(string directory)
    {
        Directory.CreateDirectory(directory);
        if(!BridgeSettings.Load().SaveEditable(new Dictionary<string,string>{[AntigravityQuota.Setting]="true"},out var error))throw new InvalidOperationException(error);
        int calls=0;
        var sample=AntigravityQuota.Parse(AntigravityQuotaSelfTest.Sample,DateTimeOffset.Parse("2032-01-06T13:00:00Z"));
        foreach(var language in new[]{"zh-CN","en"}){
            UiText.Initialize(language);
            using var form=new AntigravityQuotaForm(()=>sample,()=>{calls++;return Task.CompletedTask;});
            form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();Application.DoEvents();form.PerformLayout();
            var rows=AntigravityQuotaForm.FormatRows(sample);
            if(rows.Length!=5||rows[0][1]!="37.5%"||rows[1][1]!="0%"||rows[3][1]!="14.25"||rows[4][1]!="—"||!rows[0][0].Contains(UiText.Get("antigravity_quota.five_hour")))throw new InvalidOperationException("Localized quota rows failed");
            for(int size=0;size<2;size++){
                if(size==1){form.Size=form.MinimumSize;Application.DoEvents();form.PerformLayout();}
                using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,$"antigravity-quota-{language}-{(size==0?"normal":"minimum")}.png"));
            }
            form.Hide();
        }
        if(calls!=0)throw new InvalidOperationException("Fixture unexpectedly refreshed CLI");
        Console.WriteLine("ANTIGRAVITY_QUOTA_UI_SELF_TEST_OK zh-CN/en fixture normal/minimum no CLI");
    }
}
