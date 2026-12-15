using System.Diagnostics;
using System.Globalization;

namespace AIBotBridge;

// The Windows updater can rename a still-running CLI in place. Validate the
// image reported by the live process handle only. Never search for a backup,
// execute it, or redirect to the new binary.
internal static class ClaudeUpdatedImage
{
    internal static bool MatchesName(string image,string expected,int pid,long created,long now){
        if(pid<=0||created<=0||!Path.GetFileName(expected).Equals("claude.exe",StringComparison.OrdinalIgnoreCase))return false;
        string prefix=expected+".old.";
        if(!image.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
        var suffix=image.AsSpan(prefix.Length);
        if(suffix.Length<15||suffix[13]!='.'||!suffix[14..].SequenceEqual(pid.ToString(CultureInfo.InvariantCulture))||
           !long.TryParse(suffix[..13],NumberStyles.None,CultureInfo.InvariantCulture,out long stamp))return false;
        return stamp<=now&&DateTimeOffset.FromUnixTimeMilliseconds(stamp).ToFileTime()>created;
    }

    // A running process cannot switch executable. Recheck the process handle,
    // exact path and generation on every call. Never cache a permission or grant.
    private static readonly object Gate=new();
    private static readonly Dictionary<int,(long Created,string Image)> Verified=[];
    internal static bool Matches(string image,string expected,int pid,long created){
        if(!MatchesName(image,expected,pid,created,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))return false;
        lock(Gate){
            if(Verified.TryGetValue(pid,out var hit)&&hit==(created,image))return true;
            try{
                using var file=File.Open(image,FileMode.Open,FileAccess.Read,FileShare.Read);
                if((File.GetAttributes(image)&FileAttributes.ReparsePoint)!=0||
                   FileVersionInfo.GetVersionInfo(image).ProductName!="Claude Code"||
                   !WindowsPublisher.VerifyPublisher(image,"Anthropic, PBC"))return false;
                if(Verified.Count>=64)Verified.Clear();
                Verified[pid]=(created,image);
                return true;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or
                      System.ComponentModel.Win32Exception or ArgumentException){return false;}
        }
    }
}
