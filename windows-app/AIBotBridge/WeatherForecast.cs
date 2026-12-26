using System.Globalization;
using System.Text.Json;

namespace AIBotBridge;

internal sealed record WeatherHour(string Time,string Condition,double? Temperature,double? RainProbability);
internal sealed record WeatherDay(string Date,string Condition,double? Low,double? High,double? RainProbability,double? PrecipitationMm,
    string? Sunrise=null,string? Sunset=null,double? DaylightSeconds=null);
internal static class WeatherForecast
{
    internal static double? Number(JsonElement value) {
        double number;
        if(value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out number)||
            value.ValueKind==JsonValueKind.String&&double.TryParse(value.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out number))
            return double.IsFinite(number)?number:null;
        return null;
    }
    private static double? Number(JsonElement value,string key)=>value.TryGetProperty(key,out var item)?Number(item):null;
    private static string Text(JsonElement value,string key)=>value.TryGetProperty(key,out var item)&&item.ValueKind==JsonValueKind.String?item.GetString()??"":"";
    private static double? Percent(double? value)=>value is >=0 and <=100?value:null;
    private static string? SolarTime(string stamp,string date) {
        if(TimeOnly.TryParseExact(stamp,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time))return time.ToString("HH:mm",CultureInfo.InvariantCulture);
        if(DateTime.TryParseExact(stamp,["yyyy-MM-dd'T'HH:mm","yyyy-MM-dd'T'HH:mm:ss"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var at)&&
            at.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)==date)return at.ToString("HH:mm",CultureInfo.InvariantCulture);
        return null;
    }
    internal static JsonElement Child(JsonElement root,string key)=>
        root.ValueKind==JsonValueKind.Object&&root.TryGetProperty(key,out var value)?value:default;
    internal static string QText(JsonElement root,string key)=>Child(root,key) is { ValueKind: JsonValueKind.String } item
        ? item.GetString()??"" : "";
    internal static double? Quantity(JsonElement root,string key,string unit) {
        var quantity=Child(root,key);
        return QText(quantity,"unit")==unit?Number(Child(quantity,"value")):null;
    }
    internal static double? RatioPercent(JsonElement root,string key)=>
        Number(Child(root,key)) is double value&&value is >=0 and <=1?value*100:null;
    internal static DateTimeOffset? QTime(JsonElement root,string key)=>
        DateTimeOffset.TryParseExact(QText(root,key),["yyyy-MM-dd'T'HH:mmK","yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var time)?time:null;
    internal static DateTimeOffset QLocal(DateTimeOffset time,TimeZoneInfo? zone,TimeSpan fallbackOffset)=>
        zone is not null?TimeZoneInfo.ConvertTime(time,zone):time.Offset==TimeSpan.Zero?time.ToOffset(fallbackOffset):time;
    internal static TimeZoneInfo? QTimeZone(string zoneId) {
        if(string.IsNullOrEmpty(zoneId))return null;
        try{return TimeZoneInfo.FindSystemTimeZoneById(zoneId);}
        catch(TimeZoneNotFoundException){return null;}
        catch(InvalidTimeZoneException){return null;}
    }
    internal static WeatherHour[] QHours(JsonElement root,TimeZoneInfo? zone,TimeSpan fallbackOffset) {
        var hours=Child(root,"hours");
        if(hours.ValueKind!=JsonValueKind.Array)return [];
        var result=new List<(DateTimeOffset Time,WeatherHour Value)>();
        foreach(var hour in hours.EnumerateArray()) {
            if(QTime(hour,"forecastTime") is not DateTimeOffset instant)continue;
            var local=QLocal(instant,zone,fallbackOffset);
            result.Add((instant,new(local.ToString("yyyy-MM-dd'T'HH:mmzzz",CultureInfo.InvariantCulture),
                QText(Child(hour,"condition"),"text"),Quantity(hour,"temperature","°C"),
                RatioPercent(Child(hour,"precipitation"),"probability"))));
        }
        return result.OrderBy(x=>x.Time).Select(x=>x.Value).Take(24).ToArray();
    }
    internal static WeatherDay[] QDays(JsonElement root,TimeZoneInfo? zone,TimeSpan fallbackOffset) {
        var days=Child(root,"days");
        if(days.ValueKind!=JsonValueKind.Array)return [];
        var result=new List<WeatherDay>();
        foreach(var day in days.EnumerateArray()) {
            var daytime=Child(day,"daytime");
            if((QTime(day,"forecastStartTime")??QTime(daytime,"forecastStartTime")) is not DateTimeOffset start)continue;
            var date=QLocal(start,zone,fallbackOffset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            var dayPrecip=Child(daytime,"precipitation");
            var nightPrecip=Child(Child(day,"nighttime"),"precipitation");
            var dayProbability=RatioPercent(dayPrecip,"probability");
            var nightProbability=RatioPercent(nightPrecip,"probability");
            var dayAmount=Quantity(dayPrecip,"amount","mm");
            var nightAmount=Quantity(nightPrecip,"amount","mm");
            var astro=Child(day,"astro");
            if(dayAmount is <0)dayAmount=null;
            if(nightAmount is <0)nightAmount=null;
            var sunrise=QLocalSolar(astro,"sunrise",date,zone,fallbackOffset);
            var sunset=QLocalSolar(astro,"sunset",date,zone,fallbackOffset);
            double? daylight=sunrise is DateTimeOffset rise&&sunset is DateTimeOffset set&&
                (set-rise).TotalSeconds is >=0 and <=86400?(set-rise).TotalSeconds:null;
            result.Add(new(date,QText(Child(daytime,"condition"),"text"),
                Quantity(day,"temperatureMin","°C"),Quantity(day,"temperatureMax","°C"),
                dayProbability is double dp&&nightProbability is double np?Math.Max(dp,np):null,
                dayAmount+nightAmount,sunrise?.ToString("HH:mm",CultureInfo.InvariantCulture),
                sunset?.ToString("HH:mm",CultureInfo.InvariantCulture),daylight));
        }
        return result.OrderBy(d=>d.Date,StringComparer.Ordinal).Take(7).ToArray();
    }
    private static DateTimeOffset? QLocalSolar(JsonElement astro,string field,string date,TimeZoneInfo? zone,TimeSpan fallbackOffset) {
        if(QTime(astro,field) is not DateTimeOffset time)return null;
        var local=QLocal(time,zone,fallbackOffset);
        return local.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)==date?local:null;
    }
    private static double? At(JsonElement array,string key,int i)=>array.TryGetProperty(key,out var values)&&values.ValueKind==JsonValueKind.Array&&i<values.GetArrayLength()?Number(values[i]):null;
    private static string TextAt(JsonElement array,string key,int i)=>array.TryGetProperty(key,out var values)&&values.ValueKind==JsonValueKind.Array&&i<values.GetArrayLength()&&values[i].ValueKind==JsonValueKind.String?values[i].GetString()??"":"";
    internal static WeatherHour[] MeteoHours(JsonElement root,DateTime localNow,Func<int,string> condition) {
        if(!root.TryGetProperty("hourly",out var hours)||!hours.TryGetProperty("time",out var times))return [];
        var result=new List<WeatherHour>();int i=0;
        foreach(var time in times.EnumerateArray()) {
            string stamp=time.GetString()??"";
            if(DateTime.TryParse(stamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out var at)&&at>=localNow.AddHours(-1)&&result.Count<24) {
                var code=At(hours,"weather_code",i);
                result.Add(new(stamp,code is double c?condition((int)c):"--",At(hours,"temperature_2m",i),Percent(At(hours,"precipitation_probability",i))));
            }
            i++;
        }
        return result.ToArray();
    }
    internal static WeatherDay[] MeteoDays(JsonElement root,Func<int,string> condition) {
        if(!root.TryGetProperty("daily",out var days)||!days.TryGetProperty("time",out var times))return [];
        var result=new List<WeatherDay>();int i=0;
        foreach(var time in times.EnumerateArray()) {
            string date=time.GetString()??"";var code=At(days,"weather_code",i);
            if(DateOnly.TryParseExact(date,"yyyy-MM-dd",out _)&&result.Count<7)
                result.Add(new(date,code is double c?condition((int)c):"--",At(days,"temperature_2m_min",i),At(days,"temperature_2m_max",i),Percent(At(days,"precipitation_probability_max",i)),At(days,"precipitation_sum",i),
                    SolarTime(TextAt(days,"sunrise",i),date),SolarTime(TextAt(days,"sunset",i),date),At(days,"daylight_duration",i) is >=0 and <=86400?At(days,"daylight_duration",i):null));
            i++;
        }
        return result.ToArray();
    }
}
