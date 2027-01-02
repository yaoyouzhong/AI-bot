using System.Text.Json;

namespace AIBotBridge;

internal static class WeatherForecastSelfTest
{
    internal static void Run() {
        static void Check(bool value){if(!value)throw new InvalidOperationException("Weather forecast regression");}
        using var q=JsonDocument.Parse("""
            {"hours":[
              {"forecastTime":"2026-09-28T16:00Z","condition":{"text":"阴"},"temperature":{"value":5,"unit":"°F"},"precipitation":{"probability":1.01}},
              {"forecastTime":"2026-09-28T23:00+08:00","condition":{"text":"小雨"},"temperature":{"value":0,"unit":"°C"},"precipitation":{"probability":0}},
              {"forecastTime":"bad"}],
             "days":[{"forecastStartTime":"2026-09-27T16:00Z","daytime":{"condition":{"text":"阴"},"precipitation":{"probability":0.35,"amount":{"value":0,"unit":"mm"}}},
                "nighttime":{"precipitation":{"probability":0,"amount":{"value":0,"unit":"mm"}}},
                "temperatureMin":{"value":-3,"unit":"°C"},"temperatureMax":{"value":9,"unit":"°C"},
                "astro":{"sunrise":"2026-09-27T21:43Z","sunset":"2026-09-28T10:16Z"}}]}
            """);
        var zone=WeatherForecast.QTimeZone("Asia/Shanghai");
        var offset=TimeSpan.FromHours(8);
        var hours=WeatherForecast.QHours(q.RootElement,zone,offset);
        var days=WeatherForecast.QDays(q.RootElement,zone,offset);
        Check(hours.Length==2&&hours[0].Temperature==0&&hours[0].RainProbability==0&&hours[0].Time=="2026-09-28T23:00+08:00");
        Check(hours[1].Temperature is null&&hours[1].RainProbability is null&&hours[1].Time=="2026-09-29T00:00+08:00");
        Check(days.Length==1&&days[0].Date=="2026-09-28"&&days[0].Low==-3&&days[0].High==9&&
            days[0].RainProbability==35&&days[0].PrecipitationMm==0);
        Check(days[0].Sunrise=="05:43"&&days[0].Sunset=="18:16"&&days[0].DaylightSeconds==45180);
        Check(WeatherForecast.QTimeZone("America/New_York") is {} dst&&
            WeatherForecast.QLocal(new DateTimeOffset(2026,11,1,5,30,0,TimeSpan.Zero),dst,TimeSpan.Zero).Offset==TimeSpan.FromHours(-4)&&
            WeatherForecast.QLocal(new DateTimeOffset(2026,11,1,6,30,0,TimeSpan.Zero),dst,TimeSpan.Zero).Offset==TimeSpan.FromHours(-5));
        using var meteo=JsonDocument.Parse("""
            {"hourly":{"time":["2026-09-28T01:00","2026-09-28T22:00","2026-09-28T23:00","2026-09-29T00:00"],"temperature_2m":[10,null,12,13],"weather_code":[1,3,61,2],"precipitation_probability":[0,null,80,0]},"daily":{"time":["2026-09-28","2026-09-29"],"temperature_2m_min":[9,null],"temperature_2m_max":[20],"weather_code":[1,2]}}
            """);
        hours=WeatherForecast.MeteoHours(meteo.RootElement,new DateTime(2026,9,28,22,30,0),_=>"多云");
        days=WeatherForecast.MeteoDays(meteo.RootElement,_=>"多云");
        Check(hours.Length==3&&hours[0].Temperature is null&&hours[1].RainProbability==80&&hours[2].Time.StartsWith("2026-09-29"));
        Check(days.Length==2&&days[1].Low is null&&days[1].High is null);
        Check(days[0].Sunrise is null&&days[0].Sunset is null&&days[0].DaylightSeconds is null);
        using var solar=JsonDocument.Parse("""
            {"daily":{"time":["2026-10-11","2026-10-12","2026-10-13","2026-10-14"],
            "sunrise":["2026-10-11T06:12","2026-10-11T06:13",null,"invalid"],
            "sunset":["2026-10-11T17:43:00","2026-10-12T25:00",null],"daylight_duration":[41460,-1,0,86400]}}
            """);
        days=WeatherForecast.MeteoDays(solar.RootElement,_=>"--");
        Check(days[0].Sunrise=="06:12"&&days[0].Sunset=="17:43"&&days[0].DaylightSeconds==41460);
        Check(days[1].Sunrise is null&&days[1].Sunset is null&&days[1].DaylightSeconds is null);
        Check(days[2].Sunrise is null&&days[2].DaylightSeconds==0&&days[3].DaylightSeconds==86400);
        using var old=JsonDocument.Parse("""{"date":"2026-10-11","condition":"晴","low":10,"high":20,"rainProbability":0,"precipitationMm":0}""");
        var restored=JsonSerializer.Deserialize<WeatherDay>(old.RootElement,JsonDefaults.Options);
        Check(restored?.Sunrise is null&&restored?.Sunset is null&&restored?.Date=="2026-10-11");
        var now=DateTimeOffset.UtcNow;
        var snapshot=new StatusSnapshot(1,now.ToString("HH:mm:ss"),now.ToUnixTimeSeconds(),28800,now,new("idle",null),new("idle",null)) {
            Weather=new("测试城市","晴",20,25,15,50,0,19,42,"qweather",now,false,UtcOffsetSeconds:28800){Daily=days,
                Pm25Index=28,Pm25Standard="cn-mee-1h",PressureChange3hHpa=-1.2,WeatherAttributions=["示例数据来源","https://example.invalid/provider"]}};
        var bytes=Tab5Protocol.Snapshot(snapshot,"0123456789ab","weather-solar",1);using var frame=JsonDocument.Parse(bytes);
        var weather=frame.RootElement.GetProperty("data").GetProperty("weather");var solarDay=weather.GetProperty("daily")[0];
        Check(solarDay.GetProperty("sunrise").GetString()=="06:12"&&solarDay.GetProperty("sunset").GetString()=="17:43"&&
            weather.GetProperty("utcOffsetSeconds").GetInt32()==28800&&weather.GetProperty("daily")[2].GetProperty("daylightSeconds").GetDouble()==0&&
            weather.GetProperty("daily")[3].GetProperty("daylightSeconds").GetDouble()==86400&&bytes.Length+28<Tab5Protocol.MaximumFrame);
        // The legacy USB heartbeat continues to omit TAB5-only forecast series.
        var legacy=DeviceStatusFrame.Create(snapshot);Check(legacy["data"]?["weather"]?["daily"] is null);
        Check(weather.GetProperty("attributions").EnumerateArray().Select(x=>x.GetString()).SequenceEqual(snapshot.Weather!.WeatherAttributions));
        Check(legacy["data"]?["weather"]?["attributions"] is null&&DeviceStatusFrame.CreateLan(snapshot)["weather"]?["attributions"] is null);
        var large=snapshot with { Weather=snapshot.Weather with { WeatherAttributions = ["keep no partial credit",new string('x',4096)] } };
        using var bounded=JsonDocument.Parse(Tab5Protocol.Snapshot(large,"0123456789ab","weather-credit-limit",2));
        Check(!bounded.RootElement.GetProperty("data").GetProperty("weather").TryGetProperty("attributions",out _));
        Check(weather.GetProperty("pm25Index").GetInt32()==28&&weather.GetProperty("pm25Standard").GetString()=="cn-mee-1h"&&
              weather.GetProperty("pressureChange3hHpa").GetDouble()==-1.2);
        using var particles=JsonDocument.Parse("""
            {"pollutants":[{"code":"pm2p5","concentration":{"value":19,"unit":"μg/m3"},
             "subIndexes":[{"code":"us-epa","aqi":75},{"code":"cn-mee-1h","aqi":27.2}]}]}
            """);
        Check(MigratedWeather.WeatherMonitor.QPm25(particles.RootElement,"cn-mee")== (19.0,28,"cn-mee-1h"));
        Check(MigratedWeather.WeatherMonitor.QPm25(particles.RootElement,"qaqi").Index is null);
        var pressure=new WeatherPressureHistory();long t=now.ToUnixTimeSeconds();
        Check(pressure.Observe("qweather|station|a",t,1013.2,t) is null);
        Check(pressure.Observe("qweather|station|a",t+2*3600,1012.4,t+2*3600) is null);
        Check(pressure.Observe("qweather|station|a",t+3*3600,1012,t+3*3600) is double delta&&Math.Abs(delta+1.2)<0.001);
        Check(pressure.Observe("qweather|sea_level|a",t+3*3600,1012,t+3*3600) is null);
        Check(pressure.Observe("qweather|sea_level|b",t+3*3600,1014,t+3*3600) is null);
        if (AppPaths.IsPublicSelfTest) MigratedWeatherTest.VerifyWeatherReuse().GetAwaiter().GetResult();
        MigratedWeatherTest.VerifyQWeatherV1Async().GetAwaiter().GetResult();
        Console.WriteLine("WEATHER_LIVE_FACTS_OK matching_pm25_subindex valid_pressure_history isolated_station optional_wire_fields");
        Console.WriteLine("WEATHER_SOLAR_WIRE_OK shared_TAB5_USB_WiFi_BLE fields timezone polar_values bounded_frame legacy_unchanged");
        Console.WriteLine("WEATHER_SOLAR_PARSE_OK qweather_local meteo_dated_minutes cross_date_invalid_rejected polar_day_night old_cache");
        Console.WriteLine("WEATHER_FORECAST_PARSE_OK local midnight, missing arrays/numbers, zero values, probability vs amount");
    }
}
