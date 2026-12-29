using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace AIBotBridge;

// Only explicit local initialize/new/list/load requests are emitted. Never resume,
// invoke a model, offer a terminal/filesystem/MCP service, approve, or route remote input.
internal enum AntigravitySessionState
{
    Idle, Connecting, Connected, MissingExecutable, MissingWorkspace,
    LoginRequired, Incompatible, Unavailable, Disconnected
}

// Raw identity stays in this local selection object; ToString never emits it.
internal sealed class AntigravitySessionChoice(string id,string directory,string? title,DateTimeOffset? updatedAt=null)
{
    internal string Id {get;}=id;
    internal string Directory {get;}=directory;
    internal string? Title {get;}=title;
    internal DateTimeOffset? UpdatedAt {get;}=updatedAt;
    public override string ToString()=>Title??UiSafeFallback;
    private const string UiSafeFallback="—";
}
internal sealed record AntigravitySessionList(AntigravitySessionState State,IReadOnlyList<AntigravitySessionChoice> Choices,bool Partial=false);
internal sealed record AntigravityApprovedMessage(string Role,string Text,int Turn=0);
internal sealed record AntigravitySessionReplay(AntigravitySessionState State,string? Title,IReadOnlyList<AntigravityApprovedMessage> Messages,bool Filtered=false,bool Truncated=false)
{
    internal bool Partial=>Filtered||Truncated;
}
internal sealed record AntigravitySessionBatch(AntigravitySessionState State,IReadOnlyList<AntigravitySessionReplay> Replays);
internal sealed class AntigravityApprovedPreview
{
    internal string Title {get;}
    internal IReadOnlyList<AntigravityApprovedMessage> Messages {get;}
    internal bool Filtered {get;}
    internal bool Truncated {get;}
    internal AntigravityApprovedPreview(string title,IEnumerable<AntigravityApprovedMessage> messages,bool filtered=false,bool truncated=false) {
        Title=title;Messages=Array.AsReadOnly(messages.ToArray());Filtered=filtered;Truncated=truncated;
    }
}

// Deliberately conservative ordinary-text preview, not a secret detector.
// Reject suspicious entire messages, preserve eligible plain history exactly,
// and require explicit human review; never auto-share raw ACP content.
internal static partial class AntigravityPreviewText
{
    internal const int TitleBytes=96, MessageBytes=384, RawMessageBytes=8192;
    internal const int MaxSelectedSessions=4, HistoryMessageBytes=16*1024, HistoryMessages=512, HistorySessionBytes=512*1024;
    // Preserve paragraphs precisely; do not clip or flatten reviewed message text.
    internal static string? SafeHistory(string? raw) {
        if(string.IsNullOrWhiteSpace(raw)||Encoding.UTF8.GetByteCount(raw)>HistoryMessageBytes||
           raw.IndexOfAny(['/','\\','@','`','<','>'])>=0||Sensitive.IsMatch(raw)||Opaque.IsMatch(raw))return null;
        foreach(var rune in raw.EnumerateRunes())
            if((Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)&&rune.Value!='\n'&&rune.Value!='\t')return null;
        return raw;
    }
    // Only reduce the App's final, user-visible answer to plain text. The
    // shared preview and frozen-history validators still run on every result.
    internal static string? DesktopAnswer(string raw,bool sourceCut,out bool omitted,out bool shortened)
    {
        omitted=false;shortened=sourceCut;
        const string gap="[…]", end="[… 原文未完整提供]";
        string text=raw.Replace("\r\n","\n");
        if(!sourceCut&&!text.Contains("~~~",StringComparison.Ordinal)&&SafeHistory(text) is {} safe)return safe;
        // Don't emit the unfinished final line of a clipped credential or path.
        if(sourceCut)text=text[..(text.LastIndexOf('\n')+1)];
        var output=new StringBuilder();
        int remaining=HistoryMessageBytes-Encoding.UTF8.GetByteCount("\n"+end);
        bool hidden=false,skipValue=false;
        string? fence=null;
        foreach(var line in text.Split('\n')){
            var trim=line.Trim();
            if(fence!=null){
                if(trim.StartsWith(fence,StringComparison.Ordinal))fence=null;
                continue;
            }
            if(trim.StartsWith("```",StringComparison.Ordinal)||trim.StartsWith("~~~",StringComparison.Ordinal)){
                fence=trim[..3];hidden=omitted=true;continue;
            }
            if(trim.Length==0)continue;
            if(trim.StartsWith("-----BEGIN ",StringComparison.Ordinal)){
                fence="-----END ";hidden=omitted=true;continue;
            }
            if(Sensitive.IsMatch(line)){
                skipValue=trim.EndsWith(':')||trim.EndsWith('：')||trim.EndsWith('=');
                hidden=omitted=true;continue;
            }
            if(skipValue){skipValue=false;hidden=omitted=true;continue;}
            // Keep a link caption or surrounding prose, never the destination.
            string plain=DesktopLink.Replace(line,"$1");
            plain=DesktopCode.Replace(plain,m=>SafeHistory(m.Groups[1].Value)??gap);
            plain=DesktopAddress.Replace(plain,gap);
            if(plain.Contains(gap,StringComparison.Ordinal)||DesktopLink.IsMatch(line))omitted=true;
            if(Encoding.UTF8.GetByteCount(plain)>HistoryMessageBytes){shortened=true;break;}
            if(SafeHistory(plain)==null||!plain.Replace(gap,"").Any(char.IsLetterOrDigit)){
                hidden=omitted=true;continue;
            }
            string segment=(output.Length==0?"":"\n")+(hidden?gap+"\n":"")+plain;
            int bytes=Encoding.UTF8.GetByteCount(segment);
            if(bytes>remaining){shortened=true;break;}
            output.Append(segment);remaining-=bytes;hidden=false;
        }
        if(output.Length==0)return null;
        if(shortened)output.Append('\n').Append(end);
        else if(hidden)output.Append('\n').Append(gap);
        return SafeHistory(output.ToString());
    }
    private static readonly Regex DesktopLink=new(@"\[([^\[\]\r\n]+)\]\([^()\r\n]+\)",RegexOptions.NonBacktracking);
    private static readonly Regex DesktopCode=new(@"`([^`\r\n]+)`",RegexOptions.NonBacktracking);
    private static readonly Regex DesktopAddress=new(@"[^\s，。；、！？（）【】]*[/\\@][^\s，。；、！？（）【】]*",RegexOptions.NonBacktracking);
    private static readonly Regex Sensitive=new(@"password|passphrase|secret|token|api[ _-]*key|credential|authorization|bearer|cookie|private[ _-]*key|密码|口令|密钥|令牌|凭据|授权码",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Opaque=new(@"[A-Za-z0-9_=-]{24,}",RegexOptions.CultureInvariant);
    internal static string? Safe(string? raw,int limit) {
        if(string.IsNullOrWhiteSpace(raw)||Encoding.UTF8.GetByteCount(raw)>RawMessageBytes||
           raw.IndexOfAny(['/','\\','@','`','<','>'])>=0||Sensitive.IsMatch(raw)||Opaque.IsMatch(raw))return null;
        foreach(var rune in raw.EnumerateRunes())
            if(Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format && !Rune.IsWhiteSpace(rune))return null;
        var clean=Regex.Replace(raw,@"\s+"," ").Trim();
        if(clean.Length==0)return null;
        if(Encoding.UTF8.GetByteCount(clean)<=limit)return clean;
        var text=new StringBuilder();int count=0;
        foreach(var rune in clean.EnumerateRunes()){if(count+rune.Utf8SequenceLength>limit-3)break;text.Append(rune.ToString());count+=rune.Utf8SequenceLength;}
        return text.Append('…').ToString();
    }
}

internal static class AntigravityAcp
{
    internal const int MaxFrame = 65536;
    internal const int MaxNotifications = 64;
    internal const int MaxListChoices=96,MaxListPages=4,MaxReplayFrames=8192,MaxReplayBytes=8*1024*1024;
    internal static string InitializeRequest => JsonSerializer.Serialize(new {
        jsonrpc = "2.0", id = 0, method = "initialize",
        @params = new { protocolVersion = 1, clientCapabilities = new { },
            clientInfo = new { name = "ai-bot", title = "AI-bot", version = "1" } }
    });
    internal static string NewRequest(string directory) => JsonSerializer.Serialize(new {
        jsonrpc = "2.0", id = 1, method = "session/new",
        @params = new { cwd = directory, mcpServers = Array.Empty<object>() }
    });

    internal static string ListRequest(string directory,int id=1,string? cursor=null) => JsonSerializer.Serialize(new {
        jsonrpc="2.0",id,method="session/list",@params=cursor is null?(object)new {cwd=directory}:new {cwd=directory,cursor}
    });
    internal static string LoadRequest(string directory,string id,int requestId=1) => JsonSerializer.Serialize(new {
        jsonrpc="2.0",id=requestId,method="session/load",@params=new {cwd=directory,sessionId=id,mcpServers=Array.Empty<object>()}
    });
    // Windows ACP may return a slash-prefixed drive path. Normalize only
    // explicit local-drive absolute paths and the two documented-shaped aliases
    // observed in compatibility fixtures. Never resolve relative paths, devices,
    // UNC shares, traversal or alternative streams into the selected workspace.
    internal static bool TryWindowsWorkspace(string path,bool allowAcpAlias,out string canonical)
    {
        canonical="";
        int start;
        char drive;
        if(path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&(path[2]=='\\'||path[2]=='/')){
            drive=path[0];start=3;
        }else if(allowAcpAlias&&path.Length>=4&&path[0]=='/'&&char.IsAsciiLetter(path[1])&&path[2]==':'&&path[3]=='/'&&!path.Contains('\\')){
            drive=path[1];start=4;
        }else if(allowAcpAlias&&path.Length>=3&&path[0]=='/'&&char.IsAsciiLetter(path[1])&&path[2]=='/'&&!path.Contains('\\')){
            drive=path[1];start=3;
        }else return false;
        var rest=path[start..].Replace('\\','/');
        if(rest.EndsWith('/'))rest=rest[..^1];
        if(rest.Length==0&&path.Length!=start)return false; // reject an extra root separator
        if(rest.Length>0){
            foreach(var component in rest.Split('/')){
                if(component.Length==0||component=="."||component==".."||
                   component.EndsWith(' ')||component.EndsWith('.')||
                   component.IndexOfAny([':', '*', '?', '"', '<', '>', '|'])>=0||component.Any(char.IsControl))return false;
                // DOS device names can masquerade as ordinary names even
                // with extensions; they are never eligible workspace roots.
                string stem=component.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
                if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
                   stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
                       ("123456789¹²³".Contains(stem[3])))return false;
            }
        }
        canonical=char.ToUpperInvariant(drive)+":/"+rest;
        return true;
    }
    internal static bool SameDirectory(string selected,string returned)
    {
        if(TryWindowsWorkspace(selected,false,out var canonical))
            return TryWindowsWorkspace(returned,true,out var other)&&string.Equals(canonical,other,StringComparison.OrdinalIgnoreCase);
        // The portable fixture on POSIX retains its case-sensitive semantics.
        // On Windows the selected folder must be a legitimate drive-absolute path.
        return !OperatingSystem.IsWindows()&&ValidPosixFixtureDirectory(selected)&&ValidPosixFixtureDirectory(returned)&&
            string.Equals(selected.TrimEnd('/'),returned.TrimEnd('/'),StringComparison.Ordinal);
    }
    private static bool ValidPosixFixtureDirectory(string path)=>path.StartsWith('/')&&!path.StartsWith("//",StringComparison.Ordinal)&&
        !path.Contains('\\')&&!path.Any(char.IsControl)&&!path.Split('/').Any(part=>part=="."||part=="..");
    internal static IReadOnlyList<string> ScopedListDirectories(string directory)
    {
        if(TryWindowsWorkspace(directory,false,out var canonical)){
            // Try the user's exact spelling first; following forms never
            // broaden the requested scope and are used only after -32603.
            return [directory,"/"+canonical,"/"+char.ToLowerInvariant(canonical[0])+canonical[2..]];
        }
        return !OperatingSystem.IsWindows()&&ValidPosixFixtureDirectory(directory)?[directory]:[];
    }
    private static string? StringValue(JsonElement value,string name)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(name,out var item)&&item.ValueKind==JsonValueKind.String?item.GetString():null;
    private static bool BoundedId(string? id)=>!string.IsNullOrWhiteSpace(id)&&Encoding.UTF8.GetByteCount(id)<=1024&&!id.Any(char.IsControl);
    private static DateTimeOffset? ActivityTime(string? value) {
        if(value is null || value.Length>64 ||
           !Regex.IsMatch(value,@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,9})?(?:Z|[+-]\d{2}:\d{2})$",RegexOptions.CultureInvariant))return null;
        return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date:null;
    }

    private static bool Text(JsonElement value, string name, string expected) =>
        value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String &&
        item.GetString() == expected;
    private static bool Integer(JsonElement value, string name, int expected) =>
        value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt32(out int result) && result == expected;
    private static bool Object(JsonElement value, string name, out JsonElement item) =>
        value.TryGetProperty(name, out item) && item.ValueKind == JsonValueKind.Object;

    internal static async Task<string> ReadFrameAsync(TextReader input, CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new char[1];
        while (await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (buffer[0] == '\n')
            {
                var frame = text.ToString();
                if (Encoding.UTF8.GetByteCount(frame) > MaxFrame) throw new InvalidDataException();
                return frame;
            }
            if (text.Length == MaxFrame) throw new InvalidDataException();
            text.Append(buffer[0]);
        }
        throw new EndOfStreamException();
    }

    private static async Task<(AntigravitySessionState State, JsonElement Result,int? ErrorCode)> ReplyAsync(
        TextReader input, int id, CancellationToken token,Func<JsonElement,bool>? replay=null)
    {
        int total=0;
        for (int i = 0; i < (replay is null?MaxNotifications:MaxReplayFrames); i++)
        {
            string frame=await ReadFrameAsync(input, token).ConfigureAwait(false);
            if(replay is not null&&(total+=Encoding.UTF8.GetByteCount(frame))>MaxReplayBytes)return (AntigravitySessionState.Unavailable,default,null);
            using var doc = JsonDocument.Parse(frame);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !Text(root, "jsonrpc", "2.0"))
                return (AntigravitySessionState.Incompatible, default,null);
            // Notifications are ignored; a server request is not accepted or answered.
            if (root.TryGetProperty("method", out var method))
            {
                if (method.ValueKind != JsonValueKind.String || root.TryGetProperty("id", out _) ||
                    replay is not null&&!replay(root))
                    return (AntigravitySessionState.Incompatible, default,null);
                continue;
            }
            if (!Integer(root, "id", id))
                return (AntigravitySessionState.Incompatible, default,null);
            if (Object(root, "error", out var error)){
                if(root.TryGetProperty("result",out _))return (AntigravitySessionState.Incompatible,default,null);
                int? code=error.TryGetProperty("code",out var rawCode)&&rawCode.ValueKind==JsonValueKind.Number&&rawCode.TryGetInt32(out var parsed)?parsed:null;
                return (code==-32000 ? AntigravitySessionState.LoginRequired :
                    code==-32601 ? AntigravitySessionState.Incompatible : AntigravitySessionState.Unavailable, default,code);
            }
            return Object(root, "result", out var result) ?
                (AntigravitySessionState.Connected, result.Clone(),null) :
                (AntigravitySessionState.Incompatible, default,null);
        }
        return (AntigravitySessionState.Incompatible, default,null);
    }

    private static async Task<(AntigravitySessionState State,bool List,bool Load)> InitializeAsync(TextReader input,TextWriter output,CancellationToken token)
    {
        await output.WriteLineAsync(InitializeRequest.AsMemory(),token).ConfigureAwait(false);
        await output.FlushAsync(token).ConfigureAwait(false);
        var init=await ReplyAsync(input,0,token).ConfigureAwait(false);
        if(init.State!=AntigravitySessionState.Connected)return(init.State,false,false);
        if(!Integer(init.Result,"protocolVersion",1)||!Object(init.Result,"agentInfo",out var agent)||
           !(Text(agent,"title","Antigravity ACP Server")||Text(agent,"name","Antigravity ACP Server")||Text(agent,"name","antigravity-acp-server")))
            return(AntigravitySessionState.Incompatible,false,false);
        bool list=false,load=false;
        if(Object(init.Result,"agentCapabilities",out var capabilities)){
            load=capabilities.TryGetProperty("loadSession",out var allowed)&&allowed.ValueKind==JsonValueKind.True;
            list=Object(capabilities,"sessionCapabilities",out var sessionCaps)&&Object(sessionCaps,"list",out _);
        }
        return(AntigravitySessionState.Connected,list,load);
    }
    private static async Task SendAsync(TextWriter output,string request,CancellationToken token)
    {
        await output.WriteLineAsync(request.AsMemory(),token).ConfigureAwait(false);
        await output.FlushAsync(token).ConfigureAwait(false);
    }
    internal static async Task<AntigravitySessionState> ConnectAsync(TextReader input,TextWriter output,string directory,CancellationToken token)
    {
        try {
            var init=await InitializeAsync(input,output,token).ConfigureAwait(false);
            if(init.State!=AntigravitySessionState.Connected)return init.State;
            await SendAsync(output,NewRequest(directory),token).ConfigureAwait(false);
            var session=await ReplyAsync(input,1,token).ConfigureAwait(false);
            if(session.State!=AntigravitySessionState.Connected)return session.State;
            return BoundedId(StringValue(session.Result,"sessionId"))?AntigravitySessionState.Connected:AntigravitySessionState.Incompatible;
        }
        catch(JsonException){return AntigravitySessionState.Incompatible;}
        catch(InvalidDataException){return AntigravitySessionState.Incompatible;}
        catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException or DecoderFallbackException){return AntigravitySessionState.Unavailable;}
    }
    internal static async Task<AntigravitySessionList> ListAsync(TextReader input,TextWriter output,string directory,CancellationToken token,int maxPages=MaxListPages,bool pairedCatalog=false)
    {
        try {
            var variants=ScopedListDirectories(directory);
            if(variants.Count==0||maxPages<1||maxPages>MaxListPages)return new(AntigravitySessionState.Incompatible,[]);
            var init=await InitializeAsync(input,output,token).ConfigureAwait(false);
            if(init.State!=AntigravitySessionState.Connected)return new(init.State,[]);
            if(!init.List||!init.Load)return new(AntigravitySessionState.Incompatible,[]);
            var choices=new List<AntigravitySessionChoice>();var ids=new HashSet<string>(StringComparer.Ordinal);
            var cursors=new HashSet<string>(StringComparer.Ordinal);
            string? cursor=null;bool partial=false;
            int requestId=0,variant=0;
            // Cursor requests are part of a single explicit user-selected browse
            // action. Only paired device browsing omits the workspace filter.
            for(int page=1;page<=maxPages;page++){
                var request=pairedCatalog
                    ?JsonSerializer.Serialize(new {jsonrpc="2.0",id=++requestId,method="session/list",
                        @params=cursor is null?(object)new {}:new {cursor}})
                    :ListRequest(variants[variant],++requestId,cursor);
                await SendAsync(output,request,token).ConfigureAwait(false);
                var reply=await ReplyAsync(input,requestId,token).ConfigureAwait(false);
                while(!pairedCatalog&&page==1&&cursor is null&&reply.ErrorCode==-32603&&variant+1<variants.Count){
                    variant++;
                    await SendAsync(output,ListRequest(variants[variant],++requestId),token).ConfigureAwait(false);
                    reply=await ReplyAsync(input,requestId,token).ConfigureAwait(false);
                }
                if(reply.State!=AntigravitySessionState.Connected)return new(reply.State,[]);
                if(!reply.Result.TryGetProperty("sessions",out var sessions)||sessions.ValueKind!=JsonValueKind.Array)return new(AntigravitySessionState.Incompatible,[]);
                foreach(var session in sessions.EnumerateArray()){
                    var id=StringValue(session,"sessionId");var cwd=StringValue(session,"cwd");
                    if(!BoundedId(id)||string.IsNullOrWhiteSpace(cwd)||(pairedCatalog?!TryWindowsWorkspace(cwd,true,out _):!SameDirectory(directory,cwd))||!ids.Add(id!)){partial=true;continue;}
                    if(session.TryGetProperty("additionalDirectories",out var extra)&&!(extra.ValueKind==JsonValueKind.Array&&extra.GetArrayLength()==0)&&extra.ValueKind!=JsonValueKind.Null){partial=true;continue;}
                    if(choices.Count>=MaxListChoices){partial=true;break;}
                    choices.Add(new(id!,cwd!,AntigravityPreviewText.Safe(StringValue(session,"title"),AntigravityPreviewText.TitleBytes),
                        ActivityTime(StringValue(session,"updatedAt"))));
                }
                cursor=null;
                if(reply.Result.TryGetProperty("nextCursor",out var next)&&next.ValueKind!=JsonValueKind.Null){
                    if(next.ValueKind!=JsonValueKind.String)return new(AntigravitySessionState.Incompatible,[]);
                    cursor=next.GetString();
                    if(string.IsNullOrEmpty(cursor))cursor=null;
                    else if(Encoding.UTF8.GetByteCount(cursor)>2048||cursor.Any(char.IsControl)||!cursors.Add(cursor))return new(AntigravitySessionState.Incompatible,[]);
                }
                if(cursor is null)break;
                if(page==maxPages||choices.Count>=MaxListChoices){partial=true;break;}
            }
            // Same ordering as macOS: known timestamps descend, ties and
            // unknown slots retain directory order; local chooser metadata only.
            var known=choices.Where(c=>c.UpdatedAt.HasValue).OrderByDescending(c=>c.UpdatedAt).ToArray();
            int nextKnown=0;
            for(int i=0;i<choices.Count;i++)if(choices[i].UpdatedAt.HasValue)choices[i]=known[nextKnown++];
            return new(AntigravitySessionState.Connected,choices.AsReadOnly(),partial);
        }
        catch(JsonException){return new(AntigravitySessionState.Incompatible,[]);}
        catch(InvalidDataException){return new(AntigravitySessionState.Incompatible,[]);}
        catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException or DecoderFallbackException){return new(AntigravitySessionState.Unavailable,[]);}
    }

    private sealed class ReplayCollector(string expected)
    {
        private readonly List<AntigravityApprovedMessage> messages=[];
        private string? role,messageId;
        private readonly HashSet<string> finishedIds=new(StringComparer.Ordinal);
        private readonly StringBuilder pending=new();
        private int bytes,retainedBytes,sourceTurn=-1,lastRetainedTurn=-1,visibleTurn=-1;
        private bool dropped,limitDropped,historyFull;
        internal bool Filtered {get;private set;}
        internal bool Truncated {get;private set;}
        private void Flush(){
            if(role is not null){
                if(messageId is not null)finishedIds.Add(messageId);
                var text=dropped?null:AntigravityPreviewText.SafeHistory(pending.ToString());
                if(text is not null){
                    if(historyFull||messages.Count>=AntigravityPreviewText.HistoryMessages||
                       retainedBytes+bytes>AntigravityPreviewText.HistorySessionBytes)Truncated=historyFull=true;
                    else {
                        if(sourceTurn!=lastRetainedTurn){visibleTurn++;lastRetainedTurn=sourceTurn;}
                        messages.Add(new(role,text,visibleTurn));retainedBytes+=bytes;
                    }
                }else if(limitDropped)Truncated=true;
                else if(pending.Length>0||dropped)Filtered=true;
            }
            role=messageId=null;pending.Clear();bytes=0;dropped=limitDropped=false;
        }
        internal bool Notification(JsonElement frame){
            if(!Text(frame,"method","session/update"))return true;
            if(!Object(frame,"params",out var p)||!Text(p,"sessionId",expected)||!Object(p,"update",out var u))return false;
            var kind=StringValue(u,"sessionUpdate");
            string? nextRole=kind switch{"user_message_chunk"=>"user","agent_message_chunk"=>"assistant",_=>null};
            // Never inspect or forward tool/thought/compaction/attachment data.
            if(nextRole is null){
                // History includes nonordinary tool/thought/attachment updates;
                // omit them, do not inspect content, indicate filtering.
                if(kind is "tool_call" or "tool_call_update" or "agent_thought_chunk" or "compaction_update" or "compaction_summary_chunk" or "subagent_update")Filtered=true;
                return true;
            }
            var id=StringValue(u,"messageId");
            if(u.TryGetProperty("messageId",out _)&&!BoundedId(id))return false;
            if(role!=nextRole||id!=messageId){
                Flush();if(id is not null&&finishedIds.Contains(id))return false;
                if(nextRole=="user"||sourceTurn<0)sourceTurn++;
                role=nextRole;messageId=id;
            }
            if(!Object(u,"content",out var content)||!Text(content,"type","text")||StringValue(content,"text") is not {} text){
                dropped=true;pending.Clear();return true;
            }
            if(dropped)return true;
            bytes+=Encoding.UTF8.GetByteCount(text);
            if(bytes>AntigravityPreviewText.HistoryMessageBytes){dropped=limitDropped=true;pending.Clear();return true;}
            pending.Append(text);return true;
        }
        internal IReadOnlyList<AntigravityApprovedMessage> Finish(){Flush();return messages.AsReadOnly();}
    }
    internal static async Task<AntigravitySessionReplay> LoadAsync(TextReader input,TextWriter output,string directory,AntigravitySessionChoice choice,CancellationToken token)
    {
        var batch=await LoadBatchAsync(input,output,directory,[choice],token).ConfigureAwait(false);
        return batch.State==AntigravitySessionState.Connected?batch.Replays[0]:new(batch.State,null,[]);
    }
    internal static async Task<AntigravitySessionBatch> LoadBatchAsync(TextReader input,TextWriter output,string directory,IReadOnlyList<AntigravitySessionChoice> choices,CancellationToken token,Func<bool>? current=null)
    {
        try {
            if(choices.Count is <1 or >AntigravityPreviewText.MaxSelectedSessions||
                choices.Any(c=>!SameDirectory(directory,c.Directory)||!BoundedId(c.Id))||
                choices.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=choices.Count)return new(AntigravitySessionState.Incompatible,[]);
            var init=await InitializeAsync(input,output,token).ConfigureAwait(false);
            if(init.State!=AntigravitySessionState.Connected)return new(init.State,[]);
            if(!init.Load)return new(AntigravitySessionState.Incompatible,[]);
            var replays=new List<AntigravitySessionReplay>();
            for(int i=0;i<choices.Count;i++){
                var choice=choices[i];int requestId=i+1;
                if(current is not null&&!current())return new(AntigravitySessionState.Unavailable,[]);
                await SendAsync(output,LoadRequest(choice.Directory,choice.Id,requestId),token).ConfigureAwait(false);
                var collector=new ReplayCollector(choice.Id);
                var reply=await ReplyAsync(input,requestId,token,collector.Notification).ConfigureAwait(false);
                if(reply.State!=AntigravitySessionState.Connected)return new(reply.State,[]);
                replays.Add(new(AntigravitySessionState.Connected,choice.Title,collector.Finish(),collector.Filtered,collector.Truncated));
            }
            return new(AntigravitySessionState.Connected,replays.AsReadOnly());
        }
        catch(JsonException){return new(AntigravitySessionState.Incompatible,[]);}
        catch(InvalidDataException){return new(AntigravitySessionState.Incompatible,[]);}
        catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException or DecoderFallbackException){return new(AntigravitySessionState.Unavailable,[]);}
    }

    internal static async Task ObserveAsync(TextReader input, CancellationToken token)
    {
        // Do not expose any unsolicited output. Stop if the agent requests client capabilities.
        while (!token.IsCancellationRequested)
        {
            using var doc = JsonDocument.Parse(await ReadFrameAsync(input, token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !Text(root, "jsonrpc", "2.0") ||
                !root.TryGetProperty("method", out var m) || m.ValueKind != JsonValueKind.String ||
                root.TryGetProperty("id", out _)) return;
        }
    }
}

internal sealed class AntigravityAcpConnection : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private Process? process;
    private volatile AntigravitySessionState state = AntigravitySessionState.Idle;
    private volatile IReadOnlyList<AntigravitySessionReplay>? replays;
    internal IReadOnlyList<AntigravitySessionReplay>? Replays=>State==AntigravitySessionState.Connected?replays:null;
    internal AntigravitySessionReplay? Replay=>Replays?.FirstOrDefault();
    private bool disposed;
    internal AntigravitySessionState State
    {
        get
        {
            if (state == AntigravitySessionState.Connected)
            {
                try { if (process?.HasExited != false) return AntigravitySessionState.Disconnected; }
                catch (InvalidOperationException) { return AntigravitySessionState.Disconnected; }
            }
            return state;
        }
    }

    internal static bool ValidExecutable(string executable) =>
        Path.IsPathFullyQualified(executable) && !executable.StartsWith("\\\\", StringComparison.Ordinal) &&
        Path.GetFileName(executable).Equals("agy.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(executable);

    internal static bool ValidWorkspace(string directory)=>
        AntigravityAcp.ScopedListDirectories(directory).Count>0&&Path.IsPathFullyQualified(directory)&&Directory.Exists(directory);

    // Google 1.5.28 fixes ACP startup resuming unrelated old conversations.
    // Fail closed for every ACP launch below that version or on unknown output.
    internal static bool SupportedVersion(string value) {
        var match=Regex.Match(value.Trim(),@"^(?:(?:agy|Antigravity CLI)\s+(?:version\s+)?)?v?(\d+\.\d+\.\d+)(?:\s*\([^\r\n]*\))?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        return match.Success&&Version.TryParse(match.Groups[1].Value,out var version)&&version>=new Version(1,5,28);
    }
    private static Process Launch(string executable,string directory,string argument="acp") {
        var start = new ProcessStartInfo(executable) {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=directory,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false,true)
        };
        start.ArgumentList.Add(argument);start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]="true";
        return Process.Start(start)??throw new IOException();
    }
    private static async Task<bool> VerifyVersionAsync(string executable,string directory,CancellationToken cancellation) {
        Process? child=null;
        try{
            cancellation.ThrowIfCancellationRequested();child=Launch(executable,directory,"--version");child.StandardInput.Close();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(3));
            _=DiscardAsync(child.StandardError.BaseStream,timeout.Token);
            var text=new StringBuilder();var chunk=new char[128];
            for(int n;(n=await child.StandardOutput.ReadAsync(chunk.AsMemory(),timeout.Token).ConfigureAwait(false))>0;){
                if(text.Length+n>2048)return false;text.Append(chunk,0,n);
            }
            await child.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return child.ExitCode==0&&SupportedVersion(text.ToString());
        }catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or ArgumentException or OperationCanceledException or DecoderFallbackException){return false;}
        finally{StopChild(child);}
    }
    internal static async Task<AntigravitySessionList> BrowseAsync(string executable,string directory,CancellationToken cancellation,bool pairedCatalog=false) {
        if(!ValidExecutable(executable))return new(AntigravitySessionState.MissingExecutable,[]);
        if(!AntigravityAcpConnection.ValidWorkspace(directory))return new(AntigravitySessionState.MissingWorkspace,[]);
        Process? child=null;
        try{
            if(!await VerifyVersionAsync(executable,directory,cancellation).ConfigureAwait(false))return new(AntigravitySessionState.Incompatible,[]);
            cancellation.ThrowIfCancellationRequested();child=Launch(executable,directory);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromSeconds(12));
            _=DiscardAsync(child.StandardError.BaseStream,deadline.Token);
            return await AntigravityAcp.ListAsync(child.StandardOutput,child.StandardInput,directory,deadline.Token,pairedCatalog:pairedCatalog).ConfigureAwait(false);
        }catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or ArgumentException or OperationCanceledException){return new(AntigravitySessionState.Unavailable,[]);}
        finally{StopChild(child);}
    }
    internal Task OpenAsync(string executable,string directory)=>OpenCoreAsync(executable,directory,null);
    internal Task OpenSelectedAsync(string executable,string directory,AntigravitySessionChoice choice)=>OpenCoreAsync(executable,directory,[choice]);
    internal Task OpenSelectedAsync(string executable,string directory,IReadOnlyList<AntigravitySessionChoice> choices)=>OpenCoreAsync(executable,directory,choices.ToArray());
    internal Task OpenVerifiedAsync(string executable,string directory,AntigravitySessionChoice choice,Func<bool> current)=>
        OpenCoreAsync(executable,directory,[choice],current);
    private async Task OpenCoreAsync(string executable,string directory,IReadOnlyList<AntigravitySessionChoice>? choices,Func<bool>? current=null)
    {
        if (state != AntigravitySessionState.Idle || disposed) return;
        if (!ValidExecutable(executable)) { state = AntigravitySessionState.MissingExecutable; return; }
        if (!ValidWorkspace(directory))
        { state = AntigravitySessionState.MissingWorkspace; return; }
        state = AntigravitySessionState.Connecting;
        try
        {
            if(!await VerifyVersionAsync(executable,directory,lifetime.Token).ConfigureAwait(false)){
                if(!disposed)state=AntigravitySessionState.Incompatible;return;
            }
            lifetime.Token.ThrowIfCancellationRequested();var child=Launch(executable,directory);
            process = child;
            // Discard diagnostics without reading or logging text.
            _ = DiscardAsync(child.StandardError.BaseStream, lifetime.Token);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(choices is null?12:Math.Max(12,choices.Count*15)));
            IReadOnlyList<AntigravitySessionReplay>? selected=null;
            AntigravitySessionState result;
            if(choices is null)result=await AntigravityAcp.ConnectAsync(child.StandardOutput,child.StandardInput,directory,deadline.Token).ConfigureAwait(false);
            else {var batch=await AntigravityAcp.LoadBatchAsync(child.StandardOutput,child.StandardInput,directory,choices,deadline.Token,current).ConfigureAwait(false);result=batch.State;selected=batch.Replays;}
            if (disposed) return;
            replays=result==AntigravitySessionState.Connected?selected:null;
            state = result;
            if (result == AntigravitySessionState.Connected)
                _ = ObserveChildAsync(child);
            else Stop();
        }
        catch (Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or
            UnauthorizedAccessException or ArgumentException or DecoderFallbackException or OperationCanceledException)
        { if(!disposed)state = AntigravitySessionState.Unavailable; Stop(); }
    }
    private static async Task DiscardAsync(Stream stream, CancellationToken token)
    {
        try { await stream.CopyToAsync(Stream.Null, token).ConfigureAwait(false); }
        catch (Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException) { }
    }
    private async Task ObserveChildAsync(Process child)
    {
        try { await AntigravityAcp.ObserveAsync(child.StandardOutput, lifetime.Token).ConfigureAwait(false); }
        catch (Exception ex) when(ex is IOException or JsonException or OperationCanceledException or ObjectDisposedException or DecoderFallbackException) {}
        if (!disposed)
        {
            state = AntigravitySessionState.Disconnected;
            Stop();
        }
    }
    private void Stop()
    {
        replays=null;
        StopChild(Interlocked.Exchange(ref process,null));
    }
    private static void StopChild(Process? child) {
        if (child is null) return;
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) {}
        child.Dispose();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        Stop();
        // Async observers may still be reading this token; no subprocess survives this panel.
        state = AntigravitySessionState.Disconnected;
    }
}
