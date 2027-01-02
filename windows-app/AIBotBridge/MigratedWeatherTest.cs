namespace AIBotBridge;

internal static partial class MigratedWeatherTest
{
    internal static void DiagnosePosition(string output)
    {
        using var form=new Form {Text="AI-bot · 定位诊断",ClientSize=new System.Drawing.Size(440,100),StartPosition=FormStartPosition.CenterScreen};
        form.Controls.Add(new Label {Text="正在核对 Windows 定位，请留意位置授权提示。",Dock=DockStyle.Fill,TextAlign=System.Drawing.ContentAlignment.MiddleCenter});
        form.Shown+=async(_,_)=>{
            object report;
            try {
                var p=await MigratedWeather.WindowsLocation.Locate();
                report=new{status="ok",accuracyMeters=Math.Round(p.AccuracyMeters),source=p.Source,
                    ageSeconds=Math.Round((DateTimeOffset.UtcNow-p.Timestamp).TotalSeconds),
                    distanceFromSavedMeters=Math.Round(MigratedWeather.WeatherMonitor.DistanceMeters(
                        MigratedWeather.WeatherMonitor.Latitude,MigratedWeather.WeatherMonitor.Longitude,p.Latitude,p.Longitude))};
            }catch(Exception ex){report=new{status="failed",error=ex.GetType().Name,hresult=ex.HResult};}
            // Local quality metadata only. No coordinates or weather-provider request.
            using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write))
                await System.Text.Json.JsonSerializer.SerializeAsync(stream,report);
            form.Close();
        };
        Application.Run(form);
    }
    internal static async Task FreeAsync()
    {
        AppPaths.BeginPublicSelfTest();
        var monitor=new MigratedWeather.WeatherMonitor();
        // Public reference coordinates, no user location/credential reads or writes.
        var snapshot=await monitor.TestSettings("ignored.qweatherapi.com","unused-fixture","",true,32,119,"open-meteo");
        if(snapshot.Source!="open-meteo"||snapshot.UpdatedUtc<=0||snapshot.Daily.Length!=7||snapshot.Hourly.Length<24||snapshot.AirQualityStandard!="us-epa")
            throw new InvalidOperationException("Free weather route returned incomplete data or incorrect source.");
        var settings=BridgeSettings.Load();
        if(!settings.SaveEditable(new Dictionary<string,string>{["weather_provider"]="open-meteo"},out var error)||MigratedWeather.WeatherMonitor.Provider!="open-meteo")throw new Exception(error);
        Console.WriteLine($"FREE_WEATHER_OK source={snapshot.Source} hours={snapshot.Hourly.Length} days={snapshot.Daily.Length} AQI={snapshot.AirQualityStandard}; selected source saved in isolated profile");
    }
    internal static async Task LocateAsync(string output)
    {
        object result;
        try {
            var position=await MigratedWeather.WindowsLocation.LocateSilently();
            var snapshot=await new MigratedWeather.WeatherMonitor().TestQWeather(
                MigratedWeather.WeatherMonitor.QWeatherApiHost,"",MigratedWeather.WeatherMonitor.City,true,
                position.Latitude,position.Longitude);
            result=new{status="ok",observed=snapshot.UpdatedUtc};
        } catch(Exception ex) {result=new{status="failed",error=ex.GetType().Name,hresult=ex.HResult};}
        // Numeric/status diagnostics only. Never write coordinates, provider host or credentials.
        using var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write);
        await System.Text.Json.JsonSerializer.SerializeAsync(stream,result);
    }
    static readonly string[] ExpectedAttributions=[
        "https://developer.qweather.com/attribution.html","Fixture station · wording  unchanged.",
        "Daily forecast provider","https://example.invalid/hours","Air quality provider"
    ];

    internal static void VerifyQWeatherV1SettingsUi(string? previewDirectory)
    {
        const string host="fixture.qweatherapi.com";
        const string key="fixture-key-not-a-credential";
        using var http=new HttpClient(new QWeatherV1Fixture(host,key));
        using var form=new MigratedWeather.WeatherSettingsForm(new MigratedWeather.WeatherMonitor(http));
        form.UsePreviewData();
        form.StartPosition=FormStartPosition.Manual;
        form.Location=new(-30000,-30000);
        form.ShowInTaskbar=false;
        form.Size=form.MinimumSize;
        form.Show();
        T Find<T>(string name) where T:Control => form.Controls.Find(name,true).OfType<T>().Single();
        Find<TextBox>("weather-host").Text=host;
        Find<TextBox>("weather-api-key").Text=key;
        Find<RadioButton>("weather-manual-location").Checked=true;
        Find<TextBox>("weather-city").Text="朝阳区";
        var button=Find<Button>("weather-test");
        button.PerformClick();
        var deadline=DateTime.UtcNow.AddSeconds(4);
        while(!button.Enabled&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}
        Application.DoEvents();
        var status=Find<Label>("weather-result");
        var attribution=Find<TextBox>("weather-attributions");
        var footer=Find<TableLayoutPanel>("weather-actions");
        if(!button.Enabled||!status.Text.Contains("QWeather",StringComparison.Ordinal)||!attribution.Visible||
            !attribution.ReadOnly||attribution.ScrollBars!=ScrollBars.Vertical||
            !attribution.Text.Split(Environment.NewLine).SequenceEqual(ExpectedAttributions)||
            attribution.Top<status.Bottom||attribution.Bottom>footer.Top||
            attribution.Right>attribution.Parent!.ClientSize.Width||!footer.Visible)
            throw new InvalidOperationException("QWeather attribution is not complete or does not fit the native weather settings view.");
        if(previewDirectory is not null) {
            Directory.CreateDirectory(previewDirectory);
            using var bitmap=new System.Drawing.Bitmap(form.Width,form.Height);
            form.DrawToBitmap(bitmap,new(System.Drawing.Point.Empty,form.Size));
            bitmap.Save(Path.Combine(previewDirectory,"weather-qweather-attribution.png"));
        }
        Find<RadioButton>("weather-source-free").Checked=true;
        if(attribution.Visible||attribution.TextLength!=0)throw new InvalidOperationException("QWeather attribution appeared after changing providers.");
        Console.WriteLine("QWEATHER_ATTRIBUTION_UI_OK real desktop test button min_size no_truncation clear_on_source_change");
    }

    internal static async Task VerifyQWeatherV1Async()
    {
        const string host="fixture.qweatherapi.com";
        const string key="fixture-key-not-a-credential";
        static void Check(bool condition,string context) {
            if(!condition)throw new InvalidOperationException("QWeather v1 fixture: "+context);
        }
        using(var handler=new QWeatherV1Fixture(host,key))
        using(var client=new HttpClient(handler)) {
            var monitor=new MigratedWeather.WeatherMonitor(client);
            var data=await monitor.TestSettings(host,key,"朝阳区",false,0,0,"qweather");
            Check(data.Source=="qweather"&&data.City=="北京 朝阳"&&data.ConfiguredCity=="朝阳区","source, place and existing city label");
            Check(data.Temperature==0&&data.High==9&&data.Low==-3&&data.Humidity==69&&data.Icon==4,"v1 condition, units and daily range");
            Check(data.UpdatedUtc==new DateTimeOffset(2026,12,26,2,15,0,TimeSpan.Zero).ToUnixTimeSeconds()&&
                data.PressureHpa==1001.5&&data.PressureKind=="sea_level"&&data.UtcOffsetS==28800,"observed timestamp and sea-level pressure");
            Check(data.Hourly is [{Temperature:0,RainProbability:0}]&&data.Daily is [{Date:"2026-12-26",RainProbability:45,PrecipitationMm:0}],"forecast units and zero values");
            Check(data.AirQualityIndex==46&&data.AirQualityStandard=="cn-mee"&&data.Pm25==19&&data.Pm25Index==28&&data.Pm25Standard=="cn-mee-1h","v1 AQI standard unchanged");
            Check(data.QWeatherAttributions().SequenceEqual(ExpectedAttributions),"each provider attribution string retained without rewriting");
            Check(handler.Requests.Count==5&&handler.Requests.Contains("/geo/v2/city/lookup"),"actual settings Test route uses all five endpoints");
        }
        using(var handler=new QWeatherV1Fixture(host,key){WithMissingHours=true,WithMissingAir=true})
        using(var client=new HttpClient(handler)) {
            var monitor=new MigratedWeather.WeatherMonitor(client);
            var data=await monitor.TestSettings(host,key,"",true,39.921,116.411,"qweather");
            Check(data.Source=="qweather"&&data.Hourly.Length==0&&data.Daily.Length==1&&data.AirQualityIndex is null,
                "independent hourly/air outages do not discard successful current/daily");
            Check(data.QWeatherAttributions().SequenceEqual(ExpectedAttributions.Take(3)),"missing optional data contributes no stale attribution");
            Check(handler.Requests.Count(p=>p=="/geo/v2/city/lookup")==2,"mainland automatic Geo refinement is unchanged");
        }
        using(var handler=new QWeatherV1Fixture(host,key){WithMissingCurrent=true})
        using(var client=new HttpClient(handler)) {
            var monitor=new MigratedWeather.WeatherMonitor(client);
            var data=await monitor.FetchSelectedProvider("qweather",host,key,"",true,39.921,116.411);
            Check(data.Source=="open-meteo"&&data.City=="当前位置"&&data.Temperature==12&&
                data.AirQualityStandard=="us-epa"&&data.QWeatherAttributions().Length==0,"runtime provider fallback preserves existing source and air semantics");
        }
        Console.WriteLine("QWEATHER_V1_SERVICE_OK settings_test manual_and_mainland_auto current_daily_hourly_units timezone aq_index provider_fallback independent_air_and_hourly");
    }

    private sealed class QWeatherV1Fixture(string host,string key) : HttpMessageHandler
    {
        internal bool WithMissingHours {get;init;}
        internal bool WithMissingAir {get;init;}
        internal bool WithMissingCurrent {get;init;}
        internal readonly System.Collections.Concurrent.ConcurrentBag<string> Requests=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var uri=request.RequestUri!;
            var path=uri.AbsolutePath;
            Requests.Add(path);
            if(request.Method!=HttpMethod.Get||uri.Scheme!="https") throw new InvalidOperationException("fixture unsafe transport");
            if(uri.Host==host) {
                if(!request.Headers.TryGetValues("X-QW-Api-Key",out var values)||values.Single()!=key||
                    uri.Query.Contains(key,StringComparison.Ordinal)) throw new InvalidOperationException("fixture authentication must be header only");
            } else if(request.Headers.Contains("X-QW-Api-Key")) {
                throw new InvalidOperationException("fixture credential crossed weather provider host");
            }
            static Task<HttpResponseMessage> Reply(string json)=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content=new StringContent(json,System.Text.Encoding.UTF8,"application/json"),
            });
            static Task<HttpResponseMessage> Unavailable()=>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            return (uri.Host,path,uri.Query) switch {
                (var q,"/geo/v2/city/lookup",var query) when q==host&&query.Contains("location=")=>Reply("""
                    {"code":"200","location":[{"id":"101010300","name":"朝阳区","adm2":"北京市","country":"中国","lat":"39.921","lon":"116.411","tz":"Asia/Shanghai","utcOffset":"+08:00"}]}
                    """),
                (var q,"/weather/v1/current/39.92/116.41","?lang=zh") when q==host=>WithMissingCurrent?Unavailable():Reply("""
                    {"validTime":"2026-12-26T02:15Z","condition":{"text":"小雨","code":"305"},"temperature":{"value":0,"unit":"°C"},
                     "humidity":0.69,"pressure":{"value":1001.5,"unit":"hPa"},"metadata":{"attributions":["https://developer.qweather.com/attribution.html","Fixture station · wording  unchanged."]}}
                    """),
                (var q,"/weather/v1/daily/39.92/116.41","?days=7&localTime=true&lang=zh") when q==host=>Reply("""
                    {"days":[{"forecastStartTime":"2026-12-26T00:00+08:00","temperatureMax":{"value":9,"unit":"°C"},"temperatureMin":{"value":-3,"unit":"°C"},
                     "daytime":{"condition":{"text":"小雨"},"precipitation":{"probability":0.45,"amount":{"value":0,"unit":"mm"}}},
                     "nighttime":{"precipitation":{"probability":0.08,"amount":{"value":0,"unit":"mm"}}}}],"metadata":{"attributions":["Daily forecast provider","https://developer.qweather.com/attribution.html"]}}
                    """),
                (var q,"/weather/v1/hourly/39.92/116.41","?hours=24&localTime=true&lang=zh") when q==host=>WithMissingHours?Unavailable():Reply("""
                    {"hours":[{"forecastTime":"2026-12-26T10:00+08:00","condition":{"text":"晴"},"temperature":{"value":0,"unit":"°C"},
                     "precipitation":{"probability":0,"amount":{"value":0,"unit":"mm"}}}],"metadata":{"attributions":["https://example.invalid/hours"]}}
                    """),
                (var q,"/airquality/v1/current/39.92/116.41","?lang=zh") when q==host=>WithMissingAir?Unavailable():Reply("""
                    {"indexes":[{"code":"us-epa","aqi":53,"category":"moderate"},{"code":"cn-mee","aqi":46,"category":"优"}],
                    "pollutants":[{"code":"pm2p5","concentration":{"value":19,"unit":"μg/m3"},"subIndexes":[{"code":"cn-mee-1h","aqi":27.2}]}],"metadata":{"attributions":["Air quality provider"]}}
                    """),
                ("api.open-meteo.com","/v1/forecast",_)=>Reply("""
                    {"utc_offset_seconds":28800,"current":{"temperature_2m":12,"relative_humidity_2m":65,"weather_code":0,"pressure_msl":1009},
                     "daily":{"temperature_2m_max":[17],"temperature_2m_min":[8]}}
                    """),
                ("air-quality-api.open-meteo.com","/v1/air-quality",_)=>WithMissingAir?Unavailable():Reply("""
                    {"current":{"us_aqi":41,"pm2_5":12,"us_aqi_pm2_5":40}}
                    """),
                _=>throw new InvalidOperationException("Unexpected weather fixture request"),
            };
        }
    }

    internal static async Task RunAsync()
    {
        WeatherForecastSelfTest.Run();
        var service = new MigratedWeatherService();
        var monitor = service.Monitor;
        // Explicit live read: no HTTP server, USB, credential writes or location prompt.
        var snapshot = await monitor.TestQWeather(MigratedWeather.WeatherMonitor.QWeatherApiHost, "",
            MigratedWeather.WeatherMonitor.City, MigratedWeather.WeatherMonitor.AutoLocation,
            MigratedWeather.WeatherMonitor.Latitude, MigratedWeather.WeatherMonitor.Longitude);
        if (snapshot.Source != "qweather" || snapshot.UpdatedUtc <= 0)
            throw new InvalidOperationException("QWeather data was not retrieved.");
        if(snapshot.Hourly.Length!=24||snapshot.Daily.Length!=7)throw new InvalidOperationException($"Incomplete forecasts: hours={snapshot.Hourly.Length}, days={snapshot.Daily.Length}");
        Console.WriteLine($"MIGRATED_QWEATHER_OK hourly={snapshot.Hourly.Length} daily={snapshot.Daily.Length} hour_temperatures={snapshot.Hourly.Count(h=>h.Temperature is not null)} hour_rain_probabilities={snapshot.Hourly.Count(h=>h.RainProbability is not null)} first_hour={snapshot.Hourly[0].Time} first_day={snapshot.Daily[0].Date} last_day={snapshot.Daily[^1].Date}");
    }
}
