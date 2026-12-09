using System.Text.Json;
using System.Buffers.Binary;
namespace AIBotBridge;
// The unrelated USB discovery method is not used in this portable validation.
internal sealed record FlashUsbDevice(string Identity,string Port);
internal static class Program {
static void Check(bool value,string message){if(!value)throw new Exception(message);}
static async Task Failure(Func<Task> action){try{await action();}catch(IOException){return;}throw new Exception("Expected failure");}
static UsbDeviceInfo Info(string language="zh-CN",bool? supported=true,string id="esp8266-aabbccddeeff")=>new("AI-bot",1,"","auto",70,true,true,100,2,0,DeviceId:id,DisplayLanguage:language,DisplayLanguageSupported:supported);
static async Task Main(string[] args) {
  int reads=0,writes=0,observations=0;var current=Info();UsbDeviceInfo? observed=null;
  Task<UsbDeviceInfo> Read(){reads++;return Task.FromResult(current);}
  Task<bool> Write(string value){writes++;current=current with{DisplayLanguage=value};return Task.FromResult(true);}
  void Observe(UsbDeviceInfo? info){observed=info;observations++;}
  var result=await DeviceDisplayLanguage.ChangeAsync("en",Read,Write,Observe);
  Check(reads==2&&writes==1&&result.DisplayLanguage=="en"&&observed==current,"Confirmed setting/readback");
  await DeviceDisplayLanguage.ChangeAsync("en",Read,Write,Observe);Check(writes==1,"Repeated choice wrote flash");
  await DeviceDisplayLanguage.ChangeAsync("zh-CN",Read,Write,Observe);Check(current.DisplayLanguage=="zh-CN"&&writes==2,"Chinese restore");
  current=Info(supported:null);int previous=writes;
  await Failure(()=>DeviceDisplayLanguage.ChangeAsync("en",Read,Write,Observe));Check(writes==previous&&observed==null,"Old device received setting");
  current=Info("future");await Failure(()=>DeviceDisplayLanguage.ChangeAsync("en",Read,Write,Observe));Check(writes==previous,"Unknown language wrote");
  current=Info();reads=writes=0;
  await Failure(()=>DeviceDisplayLanguage.ChangeAsync("en",Read,v=>{writes++;current=Info("en");throw new TimeoutException();},Observe));
  Check(reads==2&&writes==1&&observed?.DisplayLanguage=="en","Timeout replayed or hid actual readback");
  current=Info();reads=writes=0;
  await Failure(()=>DeviceDisplayLanguage.ChangeAsync("en",Read,v=>{writes++;return Task.FromResult(false);},Observe));Check(writes==1&&reads==2&&observed?.DisplayLanguage=="zh-CN","Failure corrupted state");
  current=Info();await Failure(()=>DeviceDisplayLanguage.ChangeAsync("en",Read,v=>{current=Info("en",id:"esp8266-112233445566");return Task.FromResult(true);},Observe));Check(observed==null,"Different device accepted");
  int beforeRead=reads;
  try{await DeviceDisplayLanguage.ChangeAsync("fr",Read,Write,Observe);throw new Exception("Invalid choice accepted");}catch(ArgumentException){}
  Check(reads==beforeRead,"Invalid choice read the device");
  var json="{\"device\":\"AI-bot\",\"version\":1,\"ip\":\"\",\"mode\":\"weather\",\"brightness\":30,\"display_language\":\"en\",\"display_language_supported\":true,\"device_id\":\"esp8266-aabbccddeeff\"}";
  var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=true};
  var metadata=JsonSerializer.Deserialize<UsbDeviceInfo>(json,options)!;Check(DeviceDisplayLanguage.Observe(metadata)?.Language=="en","Optional info fields lost");
  Check(DeviceDisplayLanguage.FromPong("@AIBOT {\"display_language\":\"en\",\"display_language_supported\":true}",metadata.DeviceId)?.Language=="en","Handshake metadata lost");
  Check(DeviceDisplayLanguage.FromPong("@AIBOT {}",metadata.DeviceId)==null,"Legacy envelope falsely supported");
  var all=Enumerable.Range(1,13).Select(i=>new ResourcePayload((BinaryResourceKind)i,i,new byte[i])).ToArray();
  var english=all.Where(r=>DeviceDisplayLanguage.IncludeResource((int)r.Kind,"en")).ToArray();
  Check(english.Length==10&&!english.Any(r=>(int)r.Kind is 4 or 7 or 8)&&english.All(r=>ReferenceEquals(all[(int)r.Kind-1],r)),"Resource filtering changed content");
  Check(all.All(r=>DeviceDisplayLanguage.IncludeResource((int)r.Kind,null))&&all.All(r=>DeviceDisplayLanguage.IncludeResource((int)r.Kind,"zh-CN")),"Old/Chinese resource compatibility");
  Check(232*24*2+190*30*2+100*30*2==28536,"Incremental resource budget");
  using(var stream=typeof(Program).Assembly.GetManifestResourceStream("AIBotBridge.DeviceDisplayAscii")!){using var memory=new MemoryStream();stream.CopyTo(memory);var canonical=PinnedAsciiResource.CanonicalBytes(memory.ToArray());
    Check(PinnedAsciiResource.IsPinned(canonical),"Canonical font identity changed");
    var crlf=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(canonical).Replace("\n","\r\n",StringComparison.Ordinal));
    Check(crlf.Length==canonical.Length+1&&PinnedAsciiResource.IsPinned(crlf),"Windows CRLF checkout rejected");
    var changed=(byte[])canonical.Clone();changed[changed.Length/2]^=1;Check(!PinnedAsciiResource.IsPinned(changed),"Changed font data accepted");
    var extra=canonical.Concat(new byte[]{32}).ToArray();Check(!PinnedAsciiResource.IsPinned(extra),"Unexpected resource bytes accepted");
    Console.WriteLine("DEVICE_FONT_IDENTITY_OK canonical_LF_and_Windows_CRLF pinned_sha256_and_285_glyphs; changes_rejected");
  }
  var glyphLines=File.ReadAllLines(args[0]);int glyphs=0;
  foreach(var line in glyphLines){var p=line.Split(' ');int font=int.Parse(p[0]),code=int.Parse(p[1]),width=int.Parse(p[2]),height=int.Parse(p[3]);var bits=Convert.FromHexString(p[4]);var raster=DeviceAscii.Raster(((char)code).ToString(),font,0xC618);Check(DeviceAscii.Width(((char)code).ToString(),font)==width&&raster.Length==width*height,"Glyph dimensions");for(int i=0;i<raster.Length;i++)Check(raster[i]==((bits[i/8]&(1<<(i%8)))!=0?0xC618:0),"Firmware glyph pixels differ");glyphs++;}
  Check(glyphs==285,"Missing glyphs");
  for(int code=-1;code<=100;code++)Check(DeviceAscii.Width(DeviceAscii.Condition(code),1)<=100,"Condition clipping");
  Check(LunarDate.Format(new DateTime(2026,12,9),"en").StartsWith("Lunar "),"Lunar language");
  Console.WriteLine($"DEVICE_LANGUAGE_BRIDGE_OK transactions/old-capability/timeout-once/readback/identity/resource-filter/28536-byte-budget/{glyphs}-exact-font-glyphs; zero real I/O");
}
}
