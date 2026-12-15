using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// A capability for one reviewed plain-text send. Keep a deny-write/delete
// handle open on Windows from preflight through the last console command.
internal sealed class ClaudePromptBindings : IDisposable
{
    readonly FileStream? file;
    internal string? Stamp {get;}
    internal bool Allowed {get;}
    ClaudePromptBindings(bool allowed,FileStream? stream=null,string? stamp=null){
        Allowed=allowed; file=stream; Stamp=stamp;
    }
    public void Dispose()=>file?.Dispose();

    internal static ClaudePromptBindings Capture(string home,bool reviewed,long started,bool onlyChatCommand=false){
        FileStream? stream=null;
        try {
            if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")))return new(false);
            var path=Path.Combine(home,"keybindings.json");
            if((File.GetAttributes(home)&FileAttributes.ReparsePoint)!=0)return new(false);
            FileAttributes attr;
            try{attr=File.GetAttributes(path);}catch(FileNotFoundException){return new(true);}
            if(!reviewed || (attr&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)return new(false);
            stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            long modified=File.GetLastWriteTimeUtc(stream.SafeFileHandle).ToFileTimeUtc();
            long created=File.GetCreationTimeUtc(stream.SafeFileHandle).ToFileTimeUtc();
            if(modified<=0||created<=0||modified>=started||created>=started||stream.Length is <2 or >16384)return new(false);
            byte[] bytes=new byte[(int)stream.Length];
            try {
                stream.ReadExactly(bytes);
                if(stream.ReadByte()!=-1 || !Unrelated(bytes,onlyChatCommand))return new(false);
                string stamp=created+"-"+modified+"-"+Convert.ToHexString(SHA256.HashData(bytes));
                var held=new ClaudePromptBindings(true,stream,stamp);
                stream=null;
                return held;
            } finally {CryptographicOperations.ZeroMemory(bytes);}
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException or System.Security.SecurityException){return new(false);}
        finally{stream?.Dispose();}
    }

    internal bool Matches(string? expected)=>Allowed && Stamp==expected;
    // Only non-text shortcuts with unambiguous single-stroke names. No aliases,
    // chords, submission actions, unknown blocks or duplicate keys.
    internal static bool Unrelated(byte[] bytes,bool onlyChatCommand=false){
        using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=5});
        static bool Shape(JsonElement value,params string[] names){
            var allowed=new HashSet<string>(names,StringComparer.Ordinal);
            return value.ValueKind==JsonValueKind.Object && value.EnumerateObject().All(p=>allowed.Remove(p.Name));
        }
        var root=doc.RootElement;
        if(!Shape(root,"$schema","$docs","bindings")||
           root.EnumerateObject().Any(p=>p.Name!="bindings"&&p.Value.ValueKind!=JsonValueKind.String)||
           !root.TryGetProperty("bindings",out var groups)||groups.ValueKind!=JsonValueKind.Array||groups.GetArrayLength()!=1)return false;
        var group=groups[0];
        if(!Shape(group,"context","bindings")||!group.TryGetProperty("context",out var name)||name.ValueKind!=JsonValueKind.String||
           !group.TryGetProperty("bindings",out var map)||map.ValueKind!=JsonValueKind.Object)return false;
        // This single modified command cannot be reached by literal input or bare Return.
        // Do not read back, log or invoke the command name.
        if(name.GetString()=="Chat"){
            if(!Shape(map,"ctrl+alt+g")||!map.TryGetProperty("ctrl+alt+g",out var action)||
               action.ValueKind!=JsonValueKind.String)return false;
            var value=action.GetString()!;
            return value.Length is >8 and <=72 && value.StartsWith("command:",StringComparison.Ordinal)&&
                value[8..].All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
        }
        if(onlyChatCommand)return false;
        string[]? actions=name.GetString() switch {
            "Help"=>["help:dismiss"],
            "Settings"=>["settings:search","settings:retry"],
            "Transcript"=>["transcript:toggleShowAll","transcript:exit"],
            "ThemePicker"=>["theme:toggleSyntaxHighlighting"],
            "Tabs"=>["tabs:next","tabs:previous"],
            "Scroll"=>["scroll:pageUp","scroll:pageDown","scroll:top","scroll:bottom","scroll:lineUp","scroll:lineDown"],
            _=>null
        };
        if(actions is null)return false;
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var prop in map.EnumerateObject()){
            string key=prop.Name;
            if(!keys.Add(key)|| !(key is "pageup" or "pagedown" or "ctrl+home" or "ctrl+end" or "wheelup" or "wheeldown"
                || key.Length==6&&key.StartsWith("ctrl+",StringComparison.Ordinal)&&key[5] is >= 'a' and <= 'z' and not ('m' or 'j' or 'h' or 'i' or 'x' or 'c'))
                ||prop.Value.ValueKind!=JsonValueKind.String||!actions.Contains(prop.Value.GetString()))return false;
        }
        return keys.Count>0;
    }

    // An optional status line pushes the mode hint one row lower. Reject
    // abbreviated hints, selected controls, menus and any extra footer rows.
    internal static bool ModePrompt(Func<int,string> row,int top,int bottom,int y,int x,string text,bool suggestion,bool ordinary=false){
        if(y<=top||bottom!=y+3||x<2)return false;
        var status=row(y+2).Trim();
        if(status.Length==0||status.IndexOfAny(['❯','›','⏎','↵'])>=0||
           new[]{"enter","escape","esc ","tab to","shortcuts","confirm","选择","回车","确认"}.Any(s=>status.Contains(s,StringComparison.OrdinalIgnoreCase)))return false;
        var hint=row(y+3).Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(hint,
            @"\A(?![^(]*(?:❯|›|⏎|↵))[\p{So}\p{Sm}\p{Mn}\p{Cf}» ]{0,10}(?:bypass permissions on|accept edits on|plan mode on|auto mode(?: on)?|default mode) +\(shift\+tab to cycle\)\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.IgnoreCase))return false;
        static bool Divider(string line)=>line.TrimEnd(' ').Length>=8&&line.TrimEnd(' ').All(c=>c=='─');
        var line=row(y);
        // Classic console renders the Claude chevron as '>' followed
        // by NBSP. A generic '> ' shell prompt is never sufficient.
        if(!Divider(row(y-1))||!Divider(row(y+1))||line.Length<2||
           !(line[0]=='❯'||ordinary&&line[0]=='>'&&line[1]=='\u00a0')||
           line[1] is not (' ' or '\u00a0')||
           (suggestion?line[2..].TrimEnd():line[2..].TrimEnd(' '))!=text)return false;
        return suggestion?x==2&&text.Length>0:Fits(text,int.MaxValue,out int end)&&x==end;
    }

    // Only a positive, single-line classic prompt with a neutral shortcut hint.
    // Observe the complete footer, not just the composer's lower separator.
    internal static bool Prompt(Func<int,string> row,int top,int bottom,int y,int x,bool visible,string text){
        static bool Divider(string s)=>s.TrimEnd(' ').Length>=8 && s.TrimEnd(' ').All(c=>c=='─');
        if(!visible||y<=top||bottom!=y+2||!Divider(row(y-1))||!Divider(row(y+1))||
            row(y+2).Trim(' ')!="? for shortcuts"||text.EndsWith(' '))return false;
        var line=row(y);
        if(!line.StartsWith("❯ ",StringComparison.Ordinal)||line[2..].TrimEnd(' ')!=text)return false;
        return Fits(text,int.MaxValue,out int end)&&x==end;
    }
    // Refuse unsupported characters or wrapping before typing, not on readback.
    internal static bool Fits(string text,int width,out int end){
        end=2;
        if(text.EndsWith(' '))return false;
        foreach(char c in text){
            if(c is >= ' ' and <= '~')end++;
            else if(c is >= '\u4e00' and <= '\u9fff' or >= '\uff01' and <= '\uff60' or '。' or '、')end+=2;
            else return false;
        }
        return end<width;
    }
}
