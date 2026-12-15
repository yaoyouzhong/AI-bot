using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

// Short-lived worker; never attach the resident GUI process to a user's
// console. Do not change modes/codepages, flush input or signal process groups.
internal static class ClaudeNativeConsole
{
    internal static void Run() {
        using var output=Console.OpenStandardOutput();
        using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
        (Guid Session,string Scope)? binding=null;
        (string Target,string Stamp,string Text)? typed=null;
        // One bounded worker per send. Every command still attaches afresh and
        // verifies identity, console ownership, raw mode and the exact snapshot.
        for(int i=0;i<64;i++){
            string? raw;
            try{raw=input.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();}
            catch(TimeoutException){return;}
            if(raw is null)return;
            RunCommand(raw,output,ref binding,ref typed);
            output.Flush();
            if(Environment.ExitCode!=0)return; // Never continue after uncertain input.
        }
    }
    private static void RunCommand(string raw,Stream output,ref (Guid Session,string Scope)? binding,ref (string Target,string Stamp,string Text)? typed) {
        string stage="profile";
        try {
            AppProfileGuard.EnsureDesktopProfile();
            if(raw.Length>16000)throw new IOException("Invalid native request");
            var ticket=JsonSerializer.Deserialize<ClaudeNativeTerminal.Ticket>(raw)??throw new IOException("Invalid native request");
            stage="identity";
            if(binding is {} original&&(original.Session!=ticket.Session||original.Scope!=ticket.Scope))throw new IOException("Native terminal changed");
            binding??=(ticket.Session,ticket.Scope);
            var native=ClaudeNativeTerminal.Find(ticket.Session)??throw new IOException("Native terminal unavailable");
            void Identity(){if(native.Scope()!=ticket.Scope||native.State is not ("idle" or "busy" or "working"))throw new IOException("Native terminal changed");}
            Identity();stage="integrity";
            using(var target=Process.GetProcessById(native.Pid))using(var self=Process.GetCurrentProcess()){
                if(!ClaudeConsoleOwners.CanAccess(Integrity((uint)self.Id),Integrity((uint)target.Id))||
                    target.SessionId!=self.SessionId||BridgeElevation.ProcessSid(target)!=BridgeElevation.Owner)
                    throw new IOException("Native terminal identity or integrity differs");
            }
            stage="probe_lock";
            using var consoleLease=ClaudeConsoleLease.Acquire(ticket.Scope);
            stage="attach";
            FreeConsole();if(!AttachConsole((uint)native.Pid))throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                using var input=CreateFileW("CONIN$",ticket.Action is "exclusive" or "read"?0x80000000u:0xC0000000u,3,0,3,0,0);using var screen=CreateFileW("CONOUT$",0x80000000,3,0,3,0,0);
                if(input.IsInvalid||screen.IsInvalid)throw new IOException("Native console unavailable");
                uint[] pids=new uint[128];uint count=GetConsoleProcessList(pids,128);
                if(count==0||count>128||!pids.Take((int)count).Contains((uint)native.Pid))throw new IOException("Native console identity changed");
                foreach(uint pid in pids.Take((int)count).Where(p=>p!=native.Pid&&p!=Environment.ProcessId)) {
                    using var p=Process.GetProcessById((int)pid);if(p.ProcessName=="claude")throw new IOException("Ambiguous native console");
                }
                bool exclusive=ticket.Action is "exclusive" or "foreground-type" or "foreground-send" or "foreground-interrupt" or "foreground-verify";
                void Ready(){
                    Identity();
                    if(!GetConsoleMode(input,out uint mode)||(mode&7)!=0)throw new IOException("Native raw input unavailable");
                    if(exclusive){
                        uint owners=GetConsoleProcessList(pids,128);
                        if(owners>128||!ClaudeConsoleOwners.Matches(pids.Take((int)owners).ToArray(),native.Pid)||
                            ticket.RequiredShell is {} expected&&(!pids.Take((int)owners).Contains((uint)expected.Pid)||
                                ClaudeNativeTerminal.ShellFor(native.Pid)!=expected||WindowsSessionLock.Read()!=false||
                                !Tab5DesktopActivation.IsInteractive()))
                            throw new IOException("Native console is shared");
                    }
                }
                void BeforeWrite(){
                    Ready();
                    if(ticket.ParentUser is {} user&&!native.RunningTurn(user))throw new IOException("Native turn changed");
                    if(Environment.TickCount64>=ticket.WriteDeadline)throw new IOException("Native write expired");
                }
                if(ticket.BindingStamp!=null&&ticket.RequiredShell==null)throw new IOException("Native terminal changed");
                stage="raw_mode";Ready();stage="composer";var before=Snapshot(screen,ticket.BindingStamp is not null);
                // Reject an unsupported draft before the parent marks a dispatch.
                if(ticket.Action=="exclusive"&&ticket.BindingStamp!=null&&ticket.Text.Length>0&&
                    (!GetConsoleScreenBufferInfo(screen,out var preflight)||
                     !ClaudePromptBindings.Fits(ticket.Text,preflight.Size.X,out _)))
                    throw new IOException("Native console layout unavailable");
                var value=before;
                if(ticket.Action is not ("read" or "exclusive")) {
                    stage="input";
                    bool plain=ticket.Action is ("foreground-type" or "foreground-send") && ticket.ParentUser is null &&
                        ticket.RequiredShell!=null && ClaudeSendReview.Plain("send",ticket.Text,0);
                    var bound=ticket.RequiredShell is {} shellIdentity?native.BoundTo(shellIdentity):native;
                    using var keys=bound.CaptureBindings(plain);
                    if(!keys.Matches(ticket.BindingStamp))throw new IOException("Native keybindings changed");
                    if(keys.Stamp!=null&&ticket.Action=="foreground-send"&&
                       typed!=(before.Target,keys.Stamp,ticket.Text))throw new IOException("Native snapshot changed");
                    void GuardPrompt(bool afterProbe=false){
                        if(keys.Stamp is null)return;
                        using var current=bound.CaptureBindings(plain);
                        if(!current.Matches(keys.Stamp))throw new IOException("Native keybindings changed");
                        BeforeWrite();
                        if(!GetConsoleScreenBufferInfo(screen,out var layout)||
                           !ClaudePromptBindings.Fits(ticket.Text,layout.Size.X,out _)||
                           !GetNumberOfConsoleInputEvents(input,out uint pending)||pending!=0||
                           native.State!="idle"||before.Images!=0)throw new IOException("Native prompt unavailable");
                        var live=Snapshot(screen,true);
                        if(live.Target!=before.Target||live.Images!=0||
                           (ticket.Action=="foreground-type"
                              ?!(live==before&&(before.Empty||before.SuggestionCandidate)||afterProbe&&live.Empty)
                              :live!=before||before.SuggestionCandidate||before.Text!=ticket.Text))
                            throw new IOException("Native prompt unavailable");
                        if(new[]{0x10,0x11,0x12,0x5B,0x5C}.Any(k=>(GetAsyncKeyState(k)&0x8000)!=0))
                            throw new IOException("Native modifier active");
                    }
                    GuardPrompt();
                    if(ticket.Expected!=before)throw new IOException("Native snapshot changed");
                    if(new[]{0x10,0x11,0x12,0x5B,0x5C}.Any(k=>(GetAsyncKeyState(k)&0x8000)!=0))throw new IOException("Native modifier active");
                    BeforeWrite();
                    if(ticket.Action=="foreground-type"){
                        if(ticket.ParentUser is null&&native.State!="idle"||ticket.Text.Length is 0 or >8192||ticket.Text.Any(char.IsControl)||
                            before.Images!=0||!(before.Empty||before.SuggestionCandidate))throw new IOException("Native input changed");
                        if(keys.Stamp!=null&&typed!=null)throw new IOException("Native input changed");
                        if(before.SuggestionCandidate)CheckPlaceholder(input,screen,before,BeforeWrite,keys.Stamp!=null);
                        BeforeWrite();
                        var current=Snapshot(screen,keys.Stamp!=null);
                        if(current.Target!=before.Target||!current.Empty&&current!=before)throw new IOException("Native input changed");
                        GuardPrompt(afterProbe:true);
                        Write(input,ticket.Text.SelectMany(c=>new[]{Key(c,0,0,true),Key(c,0,0,false)}).ToArray());
                        if(keys.Stamp!=null)typed=(before.Target,keys.Stamp,ticket.Text);
                    }else if(ticket.Action is "foreground-send" or "foreground-verify"){
                        if(ticket.ParentUser is null&&native.State!="idle"||before.Empty||before.SuggestionCandidate||before.Images!=0)throw new IOException("Native input changed");
                        if(before.Text!=ticket.Text){
                            if(!before.HasHiddenSpace(ticket.Text))throw new IOException("Native input changed");
                            VerifyWrappedSpace(input,screen,before,ticket.Text,BeforeWrite);
                        }
                        BeforeWrite();
                        if(Snapshot(screen,keys.Stamp!=null)!=before)throw new IOException("Native input changed");
                        GuardPrompt();
                        typed=null;
                        if(ticket.Action=="foreground-send")Write(input,[Key('\r',0x0D,0,true),Key('\r',0x0D,0,false)]);
                    }else if(ticket.Action=="foreground-interrupt"){
                        if(ticket.ParentUser is null||!before.Empty&&!before.SuggestionCandidate||before.Images!=0)throw new IOException("Native input changed");
                        if(before.SuggestionCandidate)CheckPlaceholder(input,screen,before,BeforeWrite);
                        BeforeWrite();
                        var current=Snapshot(screen);
                        if(current!=before&&(!current.Empty||current.Target!=before.Target))throw new IOException("Native input changed");
                        Write(input,[Key((char)27,0x1B,0,true),Key((char)27,0x1B,0,false)]);
                    }else if(ticket.Action=="type") {
                        if(ticket.Text.Any(char.IsControl)||ticket.Text.Length>2000||before.Text.Length!=0)throw new IOException("Native input unsupported");
                        var events=ticket.Text.SelectMany(c=>new[]{Key(c,0,0,true),Key(c,0,0,false)}).ToArray();Write(input,events);
                    } else if(ticket.Action=="image") {
                        stage="image_verify";
                        if(ticket.Path is null||ticket.Digest is null||before.Images>=3||ClaudeNativeContent.FileDigest(ticket.Path)!=ticket.Digest)throw new IOException("Native image changed");
                        stage="clipboard_prepare";
                        using var lease=new ClipboardImage(ticket.Path);
                        BeforeWrite();lease.CheckOwnership();stage="paste_key";
                        Write(input,[Key('v',0x56,2,true),Key('v',0x56,2,false)]);
                        stage="paste_observe";
                        value=WaitForPaste(before,()=>Snapshot(screen),()=>{Ready();lease.CheckOwnership();},
                            ()=>Environment.TickCount64,Thread.Sleep);
                        stage="clipboard_restore";
                    } else if(ticket.Action is "send" or "queue") {
                        if(ticket.Action=="send"&&native.State!="idle"||ticket.Action=="queue"&&native.State is not ("busy" or "working"))throw new IOException("Native turn changed");
                        // The full draft has already been read back from the
                        // original raw-mode Claude console before this chord.
                        Write(input,ticket.Action=="send"?[Key((char)24,0x58,8,true),Key((char)24,0x58,8,false),Key((char)19,0x53,8,true),Key((char)19,0x53,8,false)]:
                            [Key((char)24,0x58,8,true),Key((char)24,0x58,8,false),Key('\r',0x0D,0,true),Key('\r',0x0D,0,false)]);
                    } else if(ticket.Action=="stop") {
                        if(native.State is not ("busy" or "working"))throw new IOException("Native turn changed");
                        Write(input,[Key((char)3,0x43,8,true),Key((char)3,0x43,8,false)]);
                    } else throw new IOException("Native action unsupported");
                }
                // A read-only context check does not need the terminal's contents.
                if(ticket.Action=="exclusive"&&ticket.BindingStamp!=null&&ticket.Text.Length==0)
                    value=value with {Text="",WrappedText=""};
                // Mutation acknowledgement is not delivery; the parent always
                // confirms via the original native transcript / settled state.
                output.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)+"\n"));
            }finally{FreeConsole();}
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or Win32Exception or ExternalException){
            string reason=e.Message switch{
                "Native composer boundary unavailable"=>"composer_boundary",
                "Native multiline draft unavailable"=>"multiline_draft",
                "Native prompt unavailable"=>"prompt",
                "Native caret unavailable"=>"caret",
                "Native chat context unavailable"=>"chat_context",
                "Native console layout unavailable"=>"layout",
                "Clipboard ownership changed"=>"clipboard_changed",
                "Clipboard format cannot be preserved"=>"clipboard_format",
                "Native write expired"=>"expired",
                "Native paste target changed"=>"paste_target",
                "Native paste text changed"=>"paste_draft",
                "Native paste acknowledgement timed out"=>"paste_timeout",
                "Native keybindings changed"=>"keybindings",
                "Native snapshot changed"=>"snapshot",
                "Native modifier active"=>"modifier",
                "Native turn changed"=>"turn",
                "Native console is shared"=>"owners",
                "Native console owners changed"=>"owners",
                "Native console probe busy"=>"probe_busy",
                "Native suggestion changed before probe"=>"suggestion_before",
                "Native suggestion target changed"=>"suggestion_target",
                "Native suggestion cursor unconfirmed"=>"suggestion_cursor",
                "Native suggestion insertion unconfirmed"=>"suggestion_insert",
                "Native suggestion changed before undo"=>"suggestion_undo",
                "Native suggestion restore unconfirmed"=>"suggestion_restore",
                "Native suggestion snapshot unconfirmed"=>"suggestion_snapshot",
                _=>stage
            };
            string failure=e.Message=="Native draft preserved"?"native_console_draft_preserved":"native_console_"+reason+"_unconfirmed";
            output.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{error=failure})+"\n"));Environment.ExitCode=1;
        }
    }
    private static void VerifyWrappedSpace(SafeFileHandle input,SafeFileHandle screen,ClaudeNativeTerminal.View before,string expected,Action ready){
        if(!GetConsoleScreenBufferInfo(screen,out var info))throw new IOException("Native console layout unavailable");
        var end=info.Cursor;
        if(end.X!=before.CursorColumn||Snapshot(screen)!=before)throw new IOException("Native input changed");
        int boundary=before.WrappedText.IndexOf('\n');
        if(boundary<=1)throw new IOException("Native input changed");
        static int Width(ReadOnlySpan<char> text){int width=0;foreach(char c in text)width+=c>='\u3000'?2:1;return width;}
        (int X,int Y) Position(int index)=>index<=boundary?(2+Width(expected.AsSpan(0,index)),end.Y-1):
            (2+Width(expected.AsSpan(boundary+1,index-boundary-1)),end.Y);
        bool At(int x,int y){
            for(int i=0;i<200;i++){
                if(!GetConsoleScreenBufferInfo(screen,out var current))break;
                if(current.Cursor.X==x&&current.Cursor.Y==y)return true;
                Thread.Sleep(5);
            }
            return false;
        }
        // In this two-row projection every glyph except the boundary space
        // matches. From the end, N-1 Lefts must leave the caret immediately
        // after the first ASCII glyph. A missing space takes it to column 2.
        if(Position(expected.Length)!=(end.X,end.Y))throw new IOException("Native input changed");
        int position=expected.Length;
        bool Move(int destination,ushort key){
            int direction=Math.Sign(destination-position);
            while(position!=destination){
                int next=position+direction*Math.Min(8,Math.Abs(destination-position));
                // The hidden separator itself has no unambiguous visual caret.
                while(next==boundary||next==boundary+1)next+=direction;
                ready();
                int count=Math.Abs(next-position);
                Write(input,Enumerable.Range(0,count).SelectMany(_=>new[]{Key('\0',key,0x100,true),Key('\0',key,0x100,false)}).ToArray());
                var target=Position(next);
                // Small bursts, each fully consumed before the next burst.
                // This also proves the movement count without hundreds of
                // per-character screen refreshes.
                if(!At(target.X,target.Y))return false;
                position=next;
            }
            return true;
        }
        bool lengthMatches=Move(1,0x25)&&At(3,end.Y-1);
        bool restored=lengthMatches&&Move(expected.Length,0x27);
        if(!restored||!At(end.X,end.Y)||Snapshot(screen)!=before)throw new IOException("Native input changed");
    }
    private static void CheckPlaceholder(SafeFileHandle input,SafeFileHandle screen,ClaudeNativeTerminal.View original,Action ready,bool strict=false)=>
        CheckPlaceholder(original,ready,()=>Snapshot(screen,strict,original.Text),c=>Write(input,[Key(c,c=='\b'?(ushort)0x08:(ushort)0x5A,0,true),Key(c,c=='\b'?(ushort)0x08:(ushort)0x5A,0,false)]),()=>Environment.TickCount64,Thread.Sleep);
    internal static void CheckPlaceholder(ClaudeNativeTerminal.View original,Action ready,Func<ClaudeNativeTerminal.View> observe,
        Action<char> type,Func<long> clock,Action<int> wait){
        // Determine whether the faint suffix is a suggestion or actual text at
        // the start of a draft. Undo only our one proven insertion.
        ClaudeNativeTerminal.View Stable(long until){
            ClaudeNativeTerminal.View? previous=null;
            do{
                try{var current=observe();if(current==previous)return current;previous=current;}
                catch(IOException e) when(e.Message is "Native prompt unavailable" or "Native composer boundary unavailable") {previous=null;}
                wait(25);
            }while(clock()<until);
            throw new IOException("Native suggestion snapshot unconfirmed");
        }
        // A terminal paints glyphs and the caret separately. Observe a stable
        // frame before deciding whether our insertion is safe to undo. Never
        // repeat the insertion or erase an unrecognized intervening edit.
        ready();if(Stable(clock()+900)!=original)throw new IOException("Native suggestion changed before probe");
        type('z');
        var deadline=clock()+900;ClaudeNativeTerminal.View changed;
        do{changed=Stable(deadline);if(changed!=original)break;wait(25);}while(clock()<deadline);
        if(changed.Target!=original.Target||changed.Images!=0)throw new IOException("Native suggestion target changed");
        if(changed.CursorColumn!=3)throw new IOException("Native suggestion cursor unconfirmed");
        if(changed.Text!="z"&&changed.Text!="z"+original.Text)throw new IOException("Native suggestion insertion unconfirmed");
        ready();if(Stable(clock()+900)!=changed)throw new IOException("Native suggestion changed before undo");
        type('\b');
        deadline=clock()+900;
        do{
            var restored=Stable(deadline);
            if(restored==original||restored.Target==original.Target&&restored.Empty){
                if(changed.Text=="z")return;
                if(restored==original)throw new IOException("Native draft preserved");
                break;
            }
            wait(25);
        }while(clock()<deadline);
        throw new IOException("Native suggestion restore unconfirmed");
    }
    internal static ClaudeNativeTerminal.View WaitForPaste(ClaudeNativeTerminal.View before,
        Func<ClaudeNativeTerminal.View> observe,Action verify,Func<long> clock,Action<int> wait){
        // Windows Claude Code can start two PowerShell processes in sequence to
        // check and read the image. Hold the lease until the chip appears, even
        // if a screen refresh temporarily hides the prompt or its lower border.
        long deadline=clock()+20000;
        while(clock()<deadline){
            verify();
            ClaudeNativeTerminal.View current;
            try{current=observe();}
            catch(IOException ex) when(ex.Message is "Native prompt unavailable" or "Native composer boundary unavailable"){
                wait(80);continue;
            }
            if(current.Target!=before.Target)throw new IOException("Native paste target changed");
            if(current.Text!=before.Text||current.Images<before.Images||current.Images>before.Images+1)
                throw new IOException("Native paste text changed");
            if(current.Images==before.Images+1){verify();return current;}
            wait(80);
        }
        throw new IOException("Native paste acknowledgement timed out");
    }
    private static ClaudeNativeTerminal.View Snapshot(SafeFileHandle handle,bool strict=false,string? probedDraft=null) {
        if(!GetConsoleScreenBufferInfo(handle,out var info)||info.Size.X is <20 or >600)throw new IOException("Native console layout unavailable");
        int width=info.Size.X;short top=(short)Math.Max(info.Window.Top,info.Cursor.Y-24),bottom=(short)Math.Min(info.Window.Bottom,info.Cursor.Y+(strict?3:2));int height=bottom-top+1;
        var cells=new Cell[width*height];var rect=new Rect{Left=0,Top=top,Right=(short)(width-1),Bottom=bottom};
        if(!ReadConsoleOutputW(handle,cells,new(){X=(short)width,Y=(short)height},new(),ref rect))throw new IOException("Native console read unavailable");
        string Row(int y){var text=new StringBuilder();for(int x=0;x<width;x++){var c=cells[(y-top)*width+x];if((c.Attributes&0x200)==0)text.Append(c.Character=='\0'?' ':c.Character);}return text.ToString();}
        // Color attributes belong to display cells, not UTF-16 characters.
        // Inspect the whole suffix so wide Chinese glyphs cannot hide a
        // normally colored tail beyond the text's shorter character count.
        bool Dim(int y,int _)=>DimSuffix(Enumerable.Range(2,width-2).Select(x=>{
            var cell=cells[(y-top)*width+x];return(cell.Character,cell.Attributes);
        }));
        var view=ParseRows(Row,Dim,top,bottom,info.Cursor.Y,info.Cursor.X,GetConsoleWindow()+":"+width);
        if(strict){
            if(info.Window.Left!=0||info.Window.Right!=width-1||rect.Top!=top||rect.Bottom!=bottom||
               rect.Left!=0||rect.Right!=width-1)throw new IOException("Native console layout unavailable");
            bool read=GetConsoleCursorInfo(handle,out var cursor);
            int error=Marshal.GetLastWin32Error();
            if(read&&cursor.Visible==0||!read&&error!=5)throw new IOException("Native caret unavailable");
            if(!ClaudePromptBindings.Prompt(Row,top,info.Window.Bottom,info.Cursor.Y,info.Cursor.X,read,view.Text)){
                // Some Windows console hosts deny the cursor visibility query
                // while serving buffer position and cell reads. This layout
                // additionally requires marker verification and typed readback.
                // Only the placeholder undo can inspect an insertion before a real draft.
                bool undo=probedDraft!=null&&info.Cursor.X==3&&view.Text=="z"+probedDraft;
                if(!ClaudePromptBindings.ModePrompt(Row,top,info.Window.Bottom,info.Cursor.Y,undo?2:info.Cursor.X,view.Text,undo||view.SuggestionCandidate,!BridgeElevation.IsAdministrator)||
                   cells.Skip((info.Cursor.Y+2-top)*width).Any(c=>(c.Attributes&0x4000)!=0))
                    throw new IOException("Native chat context unavailable");
                // Custom status metrics refresh independently. Revalidate the row above, bind the mode.
                string footer=Row(info.Cursor.Y)[..2]+Row(info.Cursor.Y+3);
                view=view with {Target=view.Target+":"+ClaudeNativeContent.Hash(Encoding.UTF8.GetBytes(footer))};
            }
            if(!GetConsoleScreenBufferInfo(handle,out var now)||!now.Equals(info))throw new IOException("Native snapshot changed");
        }
        return view;
    }
    internal static bool DimSuffix(IEnumerable<(char Character,ushort Attributes)> cells)=>cells.All(cell=>
        cell.Character=='\0'||char.IsWhiteSpace(cell.Character)||(cell.Attributes&0x200)!=0||(cell.Attributes&15)==8);
    internal static ClaudeNativeTerminal.View ParseRows(Func<int,string> Row,Func<int,int,bool> gray,int top,int bottom,int cursorY,int cursorX,string target){
        static bool Divider(string row){string v=row.TrimEnd();return v.Length>=8&&v.All(c=>c is '─' or '━' or ' ');}
        int first=cursorY;
        while(first>=top){string row=Row(first);if(row.Length>=2&&row[0] is '>' or '❯'&&char.IsWhiteSpace(row[1]))break;first--;}
        if(first<=top)throw new IOException("Native prompt unavailable");
        string borderAbove=Row(first-1).TrimEnd();
        bool statusInBorder=borderAbove.StartsWith(new string('─',24),StringComparison.Ordinal)&&borderAbove.EndsWith('─')&&borderAbove.Count(c=>c=='─')>borderAbove.Length*0.6;
        if(!Divider(borderAbove)&&!statusInBorder)throw new IOException("Native prompt unavailable");
        var rows=new List<string>();for(int y=first;y<=cursorY;y++){string row=Row(y);rows.Add(row.Length>=2?row[2..].TrimEnd():"");}
        string value=string.Concat(rows);
        // A suggestion and a user's draft can have identical text. Never infer
        // an empty composer merely from the English "Try" prefix.
        // A caret at the start of a draft is not proof that subsequent rows
        // are empty. Only the bounded, fully observed composer is supported.
        bool border=false;
        for(int y=cursorY+1;y<=bottom;y++){
            string following=Row(y).TrimEnd();
            if(Divider(following)){border=true;break;}
            if(following.Length>0)throw new IOException("Native multiline draft unavailable");
        }
        if(!border)throw new IOException("Native composer boundary unavailable");
        int images=Regex.Matches(value,@"\[Image #\d+\]").Count;
        string text=images>0?Regex.Replace(value,@"\[Image #\d+\] ?",""):value;
        bool dim=first==cursorY&&text.Length>0&&gray(first,value.Length);
        // Generated suggestions can use any language. ConPTY's legacy cell
        // attributes also lose SGR 2 faint styling, so neither color nor an
        // English prefix identifies editable input. This remains a candidate,
        // never Empty: CheckPlaceholder proves and undoes its single insertion
        // before staging the message, or reports a fully restored real draft.
        bool candidate=first==cursorY&&cursorX==2&&images==0&&text.Length>0;
        return new(text,images,target,text.Length==0&&images==0&&first==cursorY&&cursorX==2,cursorX,candidate&&dim,candidate,string.Join('\n',rows));
    }
    private sealed class ClipboardImage:IDisposable {
        private readonly DataObject _previous=new();
        private readonly List<IDisposable> _owned=[];
        private uint _sequence;
        private bool _set;

        internal ClipboardImage(string path) {
            uint originalSequence=GetClipboardSequenceNumber();
            try{
                var previous=Clipboard.GetDataObject();
                var formats=previous?.GetFormats(false)??[];
                if(formats.Length>64)throw new IOException("Clipboard unavailable");
                foreach(string format in formats){
                    var copy=previous!.GetData(format,false) switch{
                        byte[] bytes when bytes.Length<=20_000_000=>(object)bytes.ToArray(),
                        MemoryStream stream when stream.Length<=20_000_000=>new MemoryStream(stream.ToArray()),
                        Image image=>new Bitmap(image),
                        string text when text.Length<=2_000_000=>text,
                        string[] files=>files.ToArray(),
                        System.Collections.Specialized.StringCollection list=>list.Cast<string>().ToArray(),
                        int number=>number,
                        bool flag=>flag,
                        _=>throw new IOException("Clipboard format cannot be preserved")
                    };
                    if(copy is IDisposable owned)_owned.Add(owned);
                    _previous.SetData(format,false,copy);
                }
                using var source=Image.FromFile(path);
                using var bitmap=new Bitmap(source);
                if(originalSequence!=GetClipboardSequenceNumber())throw new IOException("Clipboard ownership changed");
                Clipboard.SetImage(bitmap);
                _sequence=GetClipboardSequenceNumber();
                _set=true;
            }catch{
                foreach(var owned in _owned)owned.Dispose();
                throw;
            }
        }
        internal void CheckOwnership(){if(!_set||GetClipboardSequenceNumber()!=_sequence)throw new IOException("Clipboard ownership changed");}
        public void Dispose(){
            try{
                if(_set&&GetClipboardSequenceNumber()==_sequence)Clipboard.SetDataObject(_previous,true);
            }finally{
                foreach(var owned in _owned)owned.Dispose();
            }
        }
    }
    private static void Write(SafeFileHandle input,InputRecord[] keys){if(keys.Length>0&&(!WriteConsoleInputW(input,keys,(uint)keys.Length,out uint written)||written!=keys.Length))throw new IOException("Native input uncertain");}
    private static InputRecord Key(char character,ushort vk,uint flags,bool down)=>new(){Type=1,Down=down?1:0,Repeat=1,Vk=vk,Character=character,Flags=flags};
    internal static int Integrity(uint pid){
        nint p=OpenProcess(0x1000,false,pid);if(p==0)throw new IOException("Native process unavailable");
        try{if(!OpenProcessToken(p,8,out var token))throw new IOException("Native token unavailable");try{GetTokenInformation(token,25,0,0,out uint size);nint b=Marshal.AllocHGlobal((int)size);try{if(!GetTokenInformation(token,25,b,size,out _))throw new IOException("Native token unavailable");nint sid=Marshal.ReadIntPtr(b);return Marshal.ReadInt32(GetSidSubAuthority(sid,(uint)(Marshal.ReadByte(GetSidSubAuthorityCount(sid))-1)));}finally{Marshal.FreeHGlobal(b);}}finally{CloseHandle(token);}}finally{CloseHandle(p);}
    }
    [StructLayout(LayoutKind.Sequential)]private struct Coord{public short X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct Rect{public short Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct Info{public Coord Size,Cursor;public ushort Attributes;public Rect Window;public Coord Maximum;}
    [StructLayout(LayoutKind.Explicit,CharSet=CharSet.Unicode)]private struct Cell{[FieldOffset(0)]public char Character;[FieldOffset(2)]public ushort Attributes;}
    [StructLayout(LayoutKind.Explicit,Size=20,CharSet=CharSet.Unicode)]private struct InputRecord{[FieldOffset(0)]public ushort Type;[FieldOffset(4)]public int Down;[FieldOffset(8)]public ushort Repeat;[FieldOffset(10)]public ushort Vk;[FieldOffset(12)]public ushort Scan;[FieldOffset(14)]public char Character;[FieldOffset(16)]public uint Flags;}
    [DllImport("kernel32.dll")]private static extern bool FreeConsole();
    [DllImport("kernel32.dll",SetLastError=true)]private static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint creation,uint flags,nint template);
    [StructLayout(LayoutKind.Sequential)]private struct CursorInfo {public uint Size;public int Visible;}
    [DllImport("kernel32.dll",SetLastError=true)]private static extern bool GetConsoleCursorInfo(SafeFileHandle h,out CursorInfo cursor);
    [DllImport("kernel32.dll")]private static extern bool GetNumberOfConsoleInputEvents(SafeFileHandle input,out uint count);
    [DllImport("kernel32.dll")]private static extern bool GetConsoleMode(SafeFileHandle h,out uint mode);
    [DllImport("kernel32.dll")]private static extern bool GetConsoleScreenBufferInfo(SafeFileHandle h,out Info info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern bool ReadConsoleOutputW(SafeFileHandle h,[Out] Cell[] cells,Coord size,Coord start,ref Rect area);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern bool WriteConsoleInputW(SafeFileHandle h,InputRecord[] records,uint count,out uint written);
    [DllImport("kernel32.dll")]private static extern uint GetConsoleProcessList(uint[] pids,uint count);
    [DllImport("kernel32.dll")]private static extern nint GetConsoleWindow();
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]private static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll")]private static extern nint OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")]private static extern bool CloseHandle(nint h);
    [DllImport("advapi32.dll")]private static extern bool OpenProcessToken(nint p,uint access,out nint token);
    [DllImport("advapi32.dll")]private static extern bool GetTokenInformation(nint token,int kind,nint info,uint length,out uint needed);
    [DllImport("advapi32.dll")]private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")]private static extern nint GetSidSubAuthority(nint sid,uint index);
}
