using System.Globalization;
using System.Text.Json;
using AIBotBridge.MigratedWeather;

namespace AIBotBridge;

internal static partial class MigratedWeatherTest
{
    internal static async Task VerifyWeatherReuse()
    {
        if (!AppPaths.IsPublicSelfTest) throw new InvalidOperationException("Expected isolated weather test");
        const string host="fixture.qweatherapi.com", key="fixture-key-not-a-credential";
        var root=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"weather-test");
        var start=DateTimeOffset.Parse("2026-12-26T02:00:00Z");
        var now=start;
        var query=new WeatherRefreshSchedule.Query(true,"fixture-city","qweather",host,0,0);
        double lat=31.99999962,lon=119.00004997;
        bool denied=false;
        double accuracy=35;
        DateTimeOffset? stamp=null;
        using var fixture=new QWeatherV1Fixture(host,key);
        using var handler=new TimelineHandler(fixture,()=>now);
        using var http=new HttpClient(handler);
        WeatherMonitor Create() => new(http,()=>new(query,key),()=>now,root,
            ()=>denied ? Task.FromException<WindowsLocation.Result>(new UnauthorizedAccessException())
                       : Task.FromResult(new WindowsLocation.Result(lat,lon,"fixture",accuracy,"mock",stamp??now))){AutomaticDemand=()=>true};
        var monitor=Create();
        static void Check(bool ok,string what) {
            if(!ok) throw new InvalidOperationException("Weather refresh: "+what);
        }
        async Task Tick(int minute,int expected,string trigger="timer") {
            now=start.AddMinutes(minute);
            int before=handler.Calls;
            await monitor.Refresh(trigger);
            Check(handler.Calls-before==expected,$"minute {minute}, expected {expected}, got {handler.Calls-before}");
        }

        var tab=DeviceRegistryStore.Create(HardwareKind.Tab5,"T","001122334455") with {Sources=["weather"]};
        var esp=DeviceRegistryStore.Create(HardwareKind.Esp8266,"E",null) with {Sources=["weather"]};
        var registry=new DeviceRegistry(1,true,false,false,[]);
        long tick=1,usb=0,wifi=0,ble=0,lan=0;
        bool auth=false,serial=false;
        int fixes=0;
        bool Demand()=>DeviceDataDemand.NeedsWeather(registry,d=>d.Kind==HardwareKind.Tab5
            ? DeviceDataDemand.TabWeather(tick,usb,wifi,ble,auth)
            : DeviceDataDemand.EspWeather(d.ConnectionMode,serial,tick,lan));
        var gated=new WeatherMonitor(http,()=>new(query,key),()=>now,Path.Combine(root,"online"),
            ()=>{fixes++;return Task.FromResult(new WindowsLocation.Result(lat,lon,"fixture"));}){AutomaticDemand=Demand};
        var service=new MigratedWeatherService(gated);
        async Task Poll(int minutes,int calls) {
            now=start.AddMinutes(minutes);
            int before=handler.Calls;
            await service.PollAsync(tick);
            Check(handler.Calls-before==calls,"demand minute "+minutes+" got "+(handler.Calls-before));
        }
        await Poll(0,0);
        registry=registry with {Devices=[tab,esp]};
        await Poll(1,0);
        usb=tick;
        await Poll(2,0);
        registry=registry with {Devices=[tab with {Enabled=false},esp with {Sources=["stocks"]}]};
        auth=serial=true;
        await Poll(3,0);
        registry=registry with {Devices=[tab with {Sources=[]},esp]};
        serial=false;
        query=query with {Provider="open-meteo"};
        await gated.Refresh("general");
        await gated.Refresh();
        Check(fixes==0 && handler.Total==0,"offline before location, both providers and forced refresh");
        query=query with {Provider="qweather"};
        await gated.TestSettings(host,key,"fixture",true,lat,lon,"qweather");
        Check(handler.Calls==6 && fixes==0,"manual preview offline");
        registry=registry with {Devices=[tab,esp]};
        await Poll(4,6);
        serial=true;wifi=ble=tick;
        await Poll(4,0);
        serial=auth=false;
        Check(Demand(),"wifi or BLE");
        tick+=8000;
        Check(Demand(),"BLE still active");
        tick+=7000;
        await Poll(8,0);
        Check(!Demand(),"all expired");
        lan=tick; await Poll(9,0);
        tick+=15000;await Poll(35,0);
        serial=true; await Poll(36,3);
        serial=false; await Poll(37,0);
        wifi=tick; await Poll(70,6);
        tick+=8000;await Poll(71,0);
        handler.Offline=true;
        serial=true; await Poll(90,1);
        serial=false; await Poll(91,0);
        handler.Offline=false;
        serial=true; await Poll(92,0);
        serial=false; await Poll(94,0);
        auth=true;usb=tick;await Poll(95,3);
        Check(gated.Current.Source=="qweather","recovered");
        tick+=15000;await Poll(96,0);
        handler.Block=new(TaskCreationOptions.RunContinuationsAsynchronously);
        wifi=tick;now=start.AddMinutes(115);
        var flight=service.PollAsync(tick);
        await handler.Block.Task.WaitAsync(TimeSpan.FromSeconds(4));
        tick+=8000;
        await service.PollAsync(tick);
        await flight.WaitAsync(TimeSpan.FromSeconds(3));
        handler.Block=null;
        serial=true;await Poll(115,3);
        Check(!gated.Current.Stale,"disconnect during lookup");
        Console.WriteLine("WEATHER_DEMAND_OK no screen, disabled, unrelated, USB/WiFi/BLE, expiry, ESP, retry, cancellation, preview");
        handler.Geo.Clear();
        now=start;
        Directory.CreateDirectory(root);
        var legacy=Path.Combine(root,"weather-provider-cache.json");
        File.WriteAllText(legacy,JsonSerializer.Serialize(new WeatherMonitor.Snapshot {
            QueryScope=query,Source="open-meteo",City="ForbiddenGeoName",UpdatedUtc=123 }));
        File.WriteAllText(Path.Combine(root,"qweather-parts-v1.json"),"{\"Station\":\"ForbiddenGeoName\"}");
        monitor.LoadCache();
        Check(monitor.Current.UpdatedUtc==0,"ignore old snapshot");
        await Tick(0,6,"startup");
        Check(handler.Geo.SequenceEqual(new[]{"119.0001,32.0000",Corrected()}),"mainland WGS then corrected longitude first");
        string Corrected() {
            var p=QWeatherCoordinates.FromWgs84(32,119.00005);
            return FormattableString.Invariant($"{p.Longitude:F4},{p.Latitude:F4}");
        }
        void CheckPrivacy() {
            var values=Directory.GetFiles(root,"*.json").Where(f=>f!=legacy && !f.EndsWith("-v1.json"))
                .Select(File.ReadAllText).Append(JsonSerializer.Serialize(monitor.Current));
            Check(!values.Any(v=>new[]{"ForbiddenGeoName","101010300","39.921","116.411","Asia/Shanghai","39.92/116.41","Station\":","geo\":","GeoCitySentinel"}.Any(v.Contains)),"no persisted Geo result");
        }
        CheckPrivacy();
        Check(monitor.Current.Source=="qweather" && monitor.Current.Hourly.Length==2,"cold start");
        var disk=Path.Combine(root,"weather-provider-cache-v2.json");
        File.SetLastWriteTimeUtc(disk,start.UtcDateTime);
        query=query with { Latitude=32, Longitude=119.000050 };
        await Tick(1,0);
        lat=32.0001101;lon=119.00005006;
        await Tick(2,0,"general");
        denied=true; await Tick(3,0);
        denied=false; await Tick(4,0);
        denied=true; await Tick(5,0);
        denied=false; await Tick(6,0);
        Check(File.GetLastWriteTimeUtc(disk)==start.UtcDateTime,"stable cache during repeated recovery");
        monitor=Create(); monitor.LoadCache();
        handler.Offline=true;
        await Tick(7,0,"startup");
        handler.Offline=false;
        CheckPrivacy();
        Check(monitor.Current.Source=="qweather" && !monitor.Current.Stale,"persistent cache");
        int old=handler.Calls;
        now=start.AddMinutes(15);
        await Task.WhenAll(Enumerable.Range(0,8).Select(_=>monitor.Refresh("general")));
        Check(handler.Calls-old==3,"concurrent merge");
        await Tick(30,3);
        await Tick(45,3);
        await Tick(60,6);
        Check(monitor.Current is { PressureHpa:1001.5, Hourly.Length:2 } &&
            monitor.Current.QWeatherAttributions().SequenceEqual(ExpectedAttributions),"credits and pressure");
        var usagePath=Path.Combine(root,"qweather-usage.json");
        List<WeatherUsage.Count> Counts() => JsonSerializer.Deserialize<List<WeatherUsage.Count>>(File.ReadAllText(usagePath))!;
        Check(Counts().Sum(r=>r.Started)==21 && Counts().Sum(r=>r.Succeeded)==21,"restart counters");
        await monitor.TestSettings(host,key,"fixture-city",true,lat,lon,"qweather");
        Check(Counts().Where(r=>r.Trigger=="test").Sum(r=>r.Started)==6,"explicit Test bypass");
        await Tick(61,0);
        lat+=0.2;
        await Tick(61,0);
        now=start.AddMinutes(61).AddSeconds(30);
        int beforeMove=handler.Calls;
        await monitor.Refresh("general");
        Check(handler.Calls==beforeMove,"two fixes are insufficient");
        await Tick(62,6);
        query=query with { Latitude=Math.Round(lat,6),Longitude=Math.Round(lon,6) };
        Check(Counts().Where(r=>r.Trigger=="movement").Sum(r=>r.Started)==6,"movement attribution");
        query=query with { Host="next.qweatherapi.com" };
        await Tick(63,6);
        query=query with { Provider="open-meteo" };
        await Tick(64,0);
        Check(monitor.Current.Source=="open-meteo","source switch");
        query=query with { Provider="qweather" };
        await Tick(65,6);
        handler.Bad="hourly";
        await Tick(125,6);
        Check(monitor.Current.HourlyStale && monitor.Current.Hourly.Length==1 &&
            monitor.Current.Source=="qweather","only still usable stale forecast");
        await Tick(126,0);
        monitor=Create(); await Tick(127,0,"startup");
        handler.Bad="";
        await Tick(130,3);
        Check(!monitor.Current.HourlyStale,"partial recovery");
        handler.Bad="current";
        await Tick(140,3);
        Check(monitor.Current.Source=="open-meteo","invalid observation fallback");
        await Tick(141,0,"general");
        handler.Bad=""; await Tick(145,3);
        Check(monitor.Current.Source=="qweather","backoff recovery");
        handler.Bad="daily";
        await Tick(185,5);
        Check(monitor.Current.DailyStale && monitor.Current.High==9,"old good daily");
        handler.Bad="";await Tick(190,4);
        await Tick(835,6);
        await Tick(840,3);
        Check(monitor.Current.Daily[0].Date=="2026-12-27","local midnight");
        query=query with { Automatic=false, City="city-one" };
        await Tick(841,5);
        await Tick(842,0,"general");
        query=query with { City="city-two" };
        await Tick(843,5);
        var log=File.ReadAllText(usagePath);
        Check(!new[]{key,host,"fixture-city","119.","https://","/geo/"}.Any(log.Contains),"statistics privacy");
        Check(Counts().Sum(r=>r.Started-r.Succeeded)==3,"failed attempts");
        await Tick(60*24*32,5);
        Check(Counts().Select(r=>r.Day).Distinct().Count()==1,"bounded history");
        Check(monitor.Current.City=="city-two","manual label");
        CheckPrivacy();
        query=query with { City="116.411,39.921" };
        await Tick(46081,4);
        Check(monitor.Current.Source=="qweather","manual coordinates latitude first in path");
        query=query with { Automatic=true, City="" };
        query=query with {Latitude=0,Longitude=0};
        handler.Region="香港"; lat=22.3; lon=114.2;
        await Tick(46082,5);
        Check(handler.Geo.Last()=="114.2000,22.3000","boundary WGS");
        handler.Region="Japan";lat=35.4;lon=139.1;
        await Tick(46083,5);
        Check(handler.Geo.Last()=="139.1000,35.4000","overseas WGS");
        handler.Region="";lat=32;lon=119;
        query=query with {Latitude=32,Longitude=119};
        int first=handler.Calls;
        for(int i=0;i<1440;i++) await Tick(47520+i,i%60==0?6:i%15==0?3:0);
        Check(handler.Calls-first==360,"24h");
        handler.Offline=true;
        await Tick(48960,1);
        Check(monitor.Current.Stale,"offline stale");
        await Tick(48961,0);
        handler.Offline=false;
        await Tick(48965,6);
        CheckPrivacy();
        for(int i=1;i<=180;i++) {
            lat=32+(i%2==0?.004:-.004);
            await Tick(48965+i,i%60==0?6:i%15==0?3:0);
            Check(WeatherParts.Load(root).Scope?.Latitude==32,"oscillation retained origin");
        }
        lat=32.1;
        stamp=start.AddMinutes(49146);
        await Tick(49146,0); await Tick(49147,0); await Tick(49148,0);
        stamp=null;
        accuracy=2000;
        await Tick(49149,0); await Tick(49150,0); await Tick(49151,0);
        accuracy=20;
        await Tick(49152,0); await Tick(49153,0);
        monitor.PauseAutomatic();
        await Tick(49154,0,"reconnect");
        denied=true; await Tick(49155,0); denied=false;
        lat=32; await Tick(49156,0);
        lat=32.1; await Tick(49157,0); await Tick(49158,0); await Tick(49159,6);
        Check(WeatherParts.Load(root).Scope?.Latitude==32.1,"confirmed move");
        query=query with {Latitude=32.1};
        await Tick(49160,0);
        Console.WriteLine("WEATHER_MOVEMENT_OK 180 jitter ticks, duplicate, coarse, pause, recovery, stable move");
        Console.WriteLine("WEATHER_GEO_OK no persistence, WGS/GCJ, daily=360, offline restart");
        Console.WriteLine("WEATHER_REUSE_OK 6/3/3/3/6 restart jitter recovery concurrent manual switch partial midnight counters");
    }

    private sealed class TimelineHandler(QWeatherV1Fixture fixture,Func<DateTimeOffset> clock) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner=new(fixture,false);
        internal string Bad="";
        internal int Calls,Total;
        internal TaskCompletionSource<bool>? Block;
        internal bool Offline;
        internal string Region="";
        internal readonly List<string> Geo=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Interlocked.Increment(ref Total);
            if(Block is {} signal){signal.TrySetResult(true);await Task.Delay(Timeout.Infinite,token);}
            var uri=request.RequestUri!;
            if (Offline) {
                if (uri.Host.EndsWith(".qweatherapi.com",StringComparison.Ordinal)) Interlocked.Increment(ref Calls);
                throw new HttpRequestException("simulated offline");
            }
            if (uri.AbsolutePath.StartsWith("/geo/")) {
                if(request.Headers.CacheControl is not {NoStore:true,NoCache:true}) throw new InvalidOperationException("Geo caching enabled");
                Geo.Add(Uri.UnescapeDataString(uri.Query.Split("location=")[1]));
            }
            if (!uri.Host.EndsWith(".qweatherapi.com",StringComparison.Ordinal)) return await _inner.SendAsync(request,token);
            Interlocked.Increment(ref Calls);
            await Task.Delay(5,token);
            if(uri.AbsolutePath.Contains("/"+Bad+"/") && Bad!="") return new(System.Net.HttpStatusCode.OK){Content=new StringContent("{}")};
            request.RequestUri=new UriBuilder(uri){Host="fixture.qweatherapi.com"}.Uri;
            var response=await _inner.SendAsync(request,token);
            string data=await response.Content.ReadAsStringAsync(token);
            if(uri.AbsolutePath.StartsWith("/geo/"))
                data=data.Replace("朝阳区","ForbiddenGeoName").Replace("北京市","GeoCitySentinel")
                    .Replace("\"country\":\"中国\"",$"\"country\":\"{(Region=="Japan"?"Japan":"中国")}\",\"adm1\":\"{Region}\"");
            var local=clock().ToOffset(TimeSpan.FromHours(8));
            string Format(DateTimeOffset when)=>when.ToString("yyyy-MM-dd'T'HH:mmzzz",CultureInfo.InvariantCulture);
            data=data.Replace("2026-12-26T02:15Z",Format(local))
                     .Replace("2026-12-26T00:00+08:00",Format(local));
            if (uri.AbsolutePath.Contains("/hourly/")) {
                var first=local.AddMinutes(-local.Minute);
                var json=System.Text.Json.Nodes.JsonNode.Parse(data)!;
                var hours=json["hours"]!.AsArray();
                hours[0]!["forecastTime"]=Format(first);
                hours.Add(hours[0]!.DeepClone());
                hours[1]!["forecastTime"]=Format(first.AddHours(1));
                data=json.ToJsonString();
            }
            response.Content=new StringContent(data);
            return response;
        }
        protected override void Dispose(bool disposing) { if(disposing)_inner.Dispose();base.Dispose(disposing); }
    }
}
