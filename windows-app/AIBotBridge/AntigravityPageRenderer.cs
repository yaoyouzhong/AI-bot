using System.Globalization;

namespace AIBotBridge;

// Device mirror only: no process calls, account data or credentials. Values are
// remaining quota, never the consumed percentages used by older provider pages.
internal static class AntigravityPageRenderer
{
    internal static void Draw(Graphics g, StatusSnapshot status, bool english)
    {
        string L(string zh,string en)=>english?en:zh;
        void Text(string text,int x,int y,int width,int height,float size,Color color,bool bold=false)
        {
            using var font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush=new SolidBrush(color);
            using var format=new StringFormat{FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
            g.DrawString(text,font,brush,new RectangleF(x,y,width,height),format);
        }
        var quota=status.Quotas?.Antigravity;
        Text("Google / Antigravity",12,8,216,27,18,Color.Cyan,true);
        Text(L("订阅额度 · 剩余","Subscription · remaining"),12,36,216,20,13,Color.LightGray);
        string Label(string id)=>id switch {"gemini"=>"Gemini", "claude_gpt"=>"Claude / GPT", "gemini_argon"=>"Gemini Argon",_=>""};
        string Value(AntigravityQuotaWindow? w) => w?.Disabled==true?L("禁用","Disabled"):
            w?.RemainingPercent is double p && double.IsFinite(p) && p>=0 && p<=100 ? (p is >0 and <0.1?"<0.1":p.ToString("0.#",CultureInfo.InvariantCulture))+"%":
            w?.RemainingCount is double c && double.IsFinite(c) && c>=0 ? c.ToString("G5",CultureInfo.InvariantCulture)+L(" 次"," #"):"--";
        string Reset(AntigravityQuotaWindow? w)
        {
            if(w?.Disabled==true || w?.ResetAt is not {} at) return "--";
            if(at<=status.CapturedAt) return L("已到重置时间","Reset due");
            long minutes=(long)Math.Ceiling((at-status.CapturedAt).TotalMinutes);
            return minutes>=1440?$"{minutes/1440}d {minutes%1440/60}h":minutes>=60?$"{minutes/60}h {minutes%60}m":$"{minutes}m";
        }
        int y=60;
        foreach(var group in quota?.Groups.Where(x=>Label(x.Id).Length>0).Take(3) ?? [])
        {
            Text(Label(group.Id),12,y,216,18,13,Color.Cyan,true);
            var shortWindow=group.Windows.FirstOrDefault(w=>w.DurationSeconds==18000);
            var week=group.Windows.FirstOrDefault(w=>w.DurationSeconds==604800);
            Text("5H  "+Value(shortWindow),12,y+18,108,19,13,Color.White);
            Text("WK  "+Value(week),122,y+18,106,19,13,Color.White);
            Text(Reset(shortWindow),12,y+36,106,14,10,Color.Gray);
            Text(Reset(week),122,y+36,106,14,10,Color.Gray);
            y+=51;
        }
        if(y==60) Text(L("尚无订阅额度数据","No subscription quota data"),12,104,216,24,14,Color.Gray);
        string state=quota?.Status switch {
            "ok"=>L("已获取","Available"),"not_installed"=>L("未检测到 CLI","CLI not found"),
            "unsupported_version"=>L("需要 CLI 1.5.22+","CLI 1.5.22+ required"),
            "unsupported_format"=>L("未知响应格式","Unknown response format"),
            "unavailable"=>L("未登录或暂不可用","Sign-in / unavailable"),_=>L("未获取","Not acquired")};
        if(quota?.Stale==true && quota.Groups.Count>0)state=L("缓存 · ","Cached · ")+state;
        Text(state,12,218,216,19,11,quota?.Stale==true?Color.Orange:Color.Gray);
    }
}
