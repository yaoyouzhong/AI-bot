using System.Text.Json;
using AIBotBridge;

static void Check(bool ok,string scenario){
    if(!ok)throw new InvalidOperationException(scenario);
}
static Tab5VoiceUsbFocus.Proof Gesture(bool paired=true){
    var g=new Tab5VoiceUsbFocus.Proof(10);
    g.Edge(paired,false);g.Hotkey();g.Edge(paired,true);
    return g;
}
static JsonElement Request(object value)=>JsonSerializer.SerializeToElement(value);
var binding=new object();
using var take=new Tab5VoicePreparation(Request(new{op="start",client="claude",taskId=Guid.NewGuid()}),
    default,()=>11,binding);
Check(!JsonSerializer.Serialize(take.Snapshot(),JsonDefaults.Options).Contains("usbFocus"),"legacy");
var token=take.Offer=Gesture();
Check(!token.Complete(11)&&take.Snapshot().UsbFocus==token.Nonce,"pending gesture");
var ack=Request(new{op="poll",client="claude",voiceId=take.VoiceId,usbFocusAck=token.Nonce});
try{take.Handle(ack,new object(),true);throw new Exception("pair changed");}catch(Tab5VoiceRequestException){}
Check(!token.Complete(11),"foreign binding");
take.Handle(ack,binding,true);
Check(token.Complete(11)&&!token.Complete(1660),"authenticated and bounded");
take.Handle(ack,binding,true);
Check(!token.Complete(12),"duplicate proof");
var foreign=Gesture(false);foreign.Ack(foreign.Nonce);
Check(!foreign.Complete(11),"other keyboard");
var wrong=Gesture();wrong.Ack(token.Nonce);
Check(!wrong.Complete(11),"wrong challenge");
var lone=new Tab5VoiceUsbFocus.Proof(10);lone.Hotkey();lone.Ack(lone.Nonce);
Check(!lone.Complete(11),"hotkey is not a device");
Check(take.Handle(ack,binding,false).State=="cancelled"&&take.Snapshot().UsbFocus==null,"transport changed");
Check(!Tab5DoubaoUsbCapture.Supports(Request(new{enableVoiceShortcut=true,enableGlobalVoiceShortcut=true,
    hasShortcutConflict=true,voiceShortcut=new{keyCode=32,modifierFlags=1025}})),"shortcut conflict");
Check(!Tab5DoubaoUsbCapture.Selected(Request(new{selectedMicrophoneId="",devices=new[]{
    new{id="a",isDefault=true},new{id="b",isDefault=true}}}),"a"),"ambiguous microphone");
string[] rows=["────────────────","❯\u00a0中文","────────────────","model | ctx: [░░░░░░░░] 0%","⏵⏵ auto mode on (shift+tab to cycle)"];
bool Prompt()=>ClaudePromptBindings.ModePrompt(i=>rows[i],0,4,1,2,"中文",true);
Check(Prompt(),"mode hint with nonbreaking separator");
rows[3]="❯ menu";Check(!Prompt(),"selected control");
rows[3]="status";rows[4]+=" Enter";Check(!Prompt(),"interactive hint");
Console.WriteLine("USB voice and reviewed terminal guards passed");
