using System.Text.Json;
namespace AIBotBridge;

// Exact glyphs from the firmware's pinned TFT_eSPI fonts; no host-font substitution.
internal static class DeviceAscii
{
    private sealed record Glyph(int Width,byte[] Bits);
    private sealed record Face(int Height,Glyph[] Glyphs);
    private static readonly Dictionary<int,Face> Faces=Load();
    private static Dictionary<int,Face> Load() {
        using var stream=typeof(DeviceAscii).Assembly.GetManifestResourceStream("AIBotBridge.DeviceDisplayAscii")??throw new InvalidDataException("Device ASCII font missing.");
        using var doc=JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("fonts").EnumerateObject().ToDictionary(p=>int.Parse(p.Name),p=>new Face(p.Value.GetProperty("height").GetInt32(),p.Value.GetProperty("glyphs").EnumerateArray().Select(g=>new Glyph(g.GetProperty("w").GetInt32(),Convert.FromHexString(g.GetProperty("bits").GetString()!))).ToArray()));
    }
    internal static int Width(string text,int font)=>text.Sum(c=>Faces[font].Glyphs[(c is >= ' ' and <= '~'?c:'?')-32].Width);
    internal static int Height(int font)=>Faces[font].Height;
    internal static ushort[] Raster(string text,int font,ushort color) {
        var face=Faces[font];int width=Width(text,font),left=0;var result=new ushort[width*face.Height];
        foreach(char character in text) {
            var glyph=face.Glyphs[(character is >= ' ' and <= '~'?character:'?')-32];
            for(int y=0;y<face.Height;y++)for(int x=0;x<glyph.Width;x++){int bit=y*glyph.Width+x;if((glyph.Bits[bit/8]&(1<<(bit%8)))!=0)result[y*width+left+x]=color;}
            left+=glyph.Width;
        }
        return result;
    }
    internal static string Condition(int code)=>code switch {
        0=>"Clear",1=>"Mostly clear",2=>"Partly cloudy",3=>"Overcast",45 or 48=>"Fog",51 or 53 or 55=>"Drizzle",56 or 57=>"Freezing drizzle",61 or 63 or 65=>"Rain",66 or 67=>"Freezing rain",71 or 73 or 75 or 77=>"Snow",80 or 81 or 82=>"Rain showers",85 or 86=>"Snow showers",95 or 96 or 99=>"Thunderstorm",_=>"Unknown"};
    internal static string Weekday(DayOfWeek day)=>new[]{"Sun","Mon","Tue","Wed","Thu","Fri","Sat"}[(int)day];
}
