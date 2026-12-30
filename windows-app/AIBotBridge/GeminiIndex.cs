using System.Runtime.InteropServices;
using System.Text.Json;

namespace AIBotBridge;

// Read-only App metadata. No preview, raw summary or search content is returned.
internal static class GeminiIndex
{
    internal sealed record Entry(string Title,string Workspace,string State,bool Busy,bool Killed);
    internal static string Workspace(string? uri)
    {
        if(Uri.TryCreate(uri,UriKind.Absolute,out var u)&&u.IsFile&&!u.IsUnc&&string.IsNullOrEmpty(u.Host)&&
            u.Query.Length==0&&u.Fragment.Length==0&&AntigravityAcp.TryWindowsWorkspace(u.LocalPath,true,out var local))
            return local;
        return "";
    }
    internal static Dictionary<string,Entry>? Read(string path,bool names,string? activeId=null)
    {
        nint db=0,statement=0;
        try{
            if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||
               sqlite3_open_v2(path,out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,60);
            var sql="SELECT conversation_id,status,not_fully_idle,killed,"+
                (names?"substr(title,1,512),substr(workspace_uris,1,8192)":"'', ''")+
                " FROM conversation_summaries WHERE nesting_depth=0 AND coalesce(parent_conversation_id,'')=''"+
                " AND conversation_id NOT IN (SELECT conversation_id FROM conversations_fts WHERE archived=1)"+
                " ORDER BY last_modified_time DESC LIMIT 96";
            if(sqlite3_prepare_v2(db,sql,-1,out statement,0)!=0)return null;
            var result=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
            int step;
            while((step=sqlite3_step(statement))==100){
                var id=Column(statement,0);
                if(!Guid.TryParseExact(id,"D",out _))continue;
                if(activeId!=null&&!string.Equals(id,activeId,StringComparison.OrdinalIgnoreCase))continue;
                var workspace="";
                if(names)try{
                    var uri=JsonSerializer.Deserialize<string[]>(Column(statement,5))?.FirstOrDefault();
                    workspace=Workspace(uri);
                }catch(JsonException){ /* Missing or unavailable workspace. */ }
                result[id]=new(Column(statement,4),workspace,Column(statement,1),sqlite3_column_double(statement,2)!=0,
                    sqlite3_column_double(statement,3)!=0);
            }
            return step==101?result:null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException){return null;}
        finally{if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
    }
    private static string Column(nint statement, int index)
    {
        int length = sqlite3_column_bytes(statement, index);
        return length is > 0 and <= 65536 ? Marshal.PtrToStringUTF8(sqlite3_column_text(statement, index), length) ?? "" : "";
    }
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(nint statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern nint sqlite3_column_text(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern double sqlite3_column_double(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(nint statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(nint db);
}
