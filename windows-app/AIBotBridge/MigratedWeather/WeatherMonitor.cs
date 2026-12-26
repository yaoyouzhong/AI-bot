#nullable disable
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace AIBotBridge.MigratedWeather;

// Weather is fetched by the Windows bridge, never by the clock itself. This
// preserves the USB-first design and makes the last good snapshot available
// when the provider or network is temporarily unreachable.
sealed class WeatherMonitor
{
    public const int HeaderW = 122, HeaderH = 26;
    public const int DateW = 190, DateH = 30;
    public const int AirW = 100, AirH = 30;
    const string CityKey = "weather_city";
    const string AnimationKey = "weather_animation";
    const string ApiHostKey = "qweather_api_host";
    const string AutoLocationKey = "weather_auto_location";
    const string LatitudeKey = "weather_latitude";
    const string LongitudeKey = "weather_longitude";
    const string ProviderKey = "weather_provider";
    const double LocationUpdateThresholdMeters = 100;
    const string CredentialTarget = "AI-bot/QWeatherApiKey";
    static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip
                               | DecompressionMethods.Deflate
                               | DecompressionMethods.Brotli,
    }) { Timeout = TimeSpan.FromSeconds(15) };
    static readonly string CachePath = Path.Combine(AIBotBridge.AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AI-bot", "weather-provider-cache.json");

    public sealed class Snapshot
    {
        public string City { get; set; } = "";
        public string ConfiguredCity { get; set; } = "";
        public string Condition { get; set; } = "";
        public string AirQuality { get; set; } = "";
        public double Temperature { get; set; }
        public double High { get; set; }
        public double Low { get; set; }
        public double Pm25 { get; set; }
        public int? Pm25Index { get; set; }
        public string Pm25Standard { get; set; }
        public int Humidity { get; set; }
        public double? AirQualityIndex { get; set; }
        public string AirQualityStandard { get; set; } = "";
        public double? PressureHpa { get; set; }
        public string PressureKind { get; set; } = "";
        public double? PressureChange3hHpa { get; set; }
        internal long PressureObservedUtc { get; set; }
        internal string PressureLocation { get; set; }="";
        public int Icon { get; set; }
        public long EpochUtc { get; set; }
        public int UtcOffsetS { get; set; }
        public long UpdatedUtc { get; set; }
        public bool Stale { get; set; }
        public string Source { get; set; } = "";
        // Desktop and on-disk cache only; not part of the firmware transport DTO.
        public string[] QWeatherCurrentAttributions { get; set; }=[];
        public string[] QWeatherDailyAttributions { get; set; }=[];
        public string[] QWeatherHourlyAttributions { get; set; }=[];
        public string[] QWeatherAirAttributions { get; set; }=[];
        internal string[] QWeatherAttributions() =>
            (QWeatherCurrentAttributions??[]).Concat(QWeatherDailyAttributions??[]).Concat(QWeatherHourlyAttributions??[])
                .Concat(QWeatherAirAttributions??[]).Distinct(StringComparer.Ordinal).ToArray();
        public WeatherHour[] Hourly { get; set; }=[];
        public WeatherDay[] Daily { get; set; }=[];
        public bool HourlyStale { get; set; }
        public bool DailyStale { get; set; }
        public string ForecastLocation { get; set; }="";
    }

    readonly HttpClient _weatherHttp;
    public WeatherMonitor() : this(Http) { }
    internal WeatherMonitor(HttpClient weatherHttp) => _weatherHttp = weatherHttp;

    readonly object _lock = new();
    readonly WeatherPressureHistory _pressureHistory = new();
    Snapshot _snapshot = new();
    byte[] _headerBitmap = new byte[HeaderW * HeaderH * 2];
    byte[] _dateBitmap = new byte[DateW * DateH * 2];
    byte[] _airBitmap = new byte[AirW * AirH * 2];
    int _dateCenterX = DateW / 2;
    int _headerCenterX = HeaderW / 2;
    int _rangeY = 34;
    int _textRev;
    string _lastText = "";
    System.Threading.Timer _timer;
    readonly WeatherRefreshSchedule _refreshSchedule = new();
    bool _locationAvailable;
    public bool LocationNeedsPermission { get; private set; }
    public string LocationStatus { get; private set; } = "";

    public static string City { get => Settings.Get(CityKey); set => Settings.Set(CityKey, value.Trim()); }
    public static string QWeatherApiHost { get => Settings.Get(ApiHostKey); set => Settings.Set(ApiHostKey, NormalizeHost(value)); }
    public static bool AutoLocation { get => Settings.Get(AutoLocationKey) == "1"; set => Settings.Set(AutoLocationKey, value ? "1" : "0"); }
    public static double Latitude => ParseDouble(Settings.Get(LatitudeKey));
    public static double Longitude => ParseDouble(Settings.Get(LongitudeKey));
    public static bool HasQWeatherApiKey => CredentialStore.Read(CredentialTarget).Length > 0;
    public static string Provider => Settings.Get(ProviderKey) is "open-meteo" or "qweather" ? Settings.Get(ProviderKey)
        : HasQWeatherApiKey && QWeatherApiHost.Length>0 ? "qweather" : "open-meteo";
    public static string Animation
    {
        get
        {
            var value = Settings.Get(AnimationKey);
            return value is "house" or "plant" or "pet" or "off" ? value : "robot";
        }
        set => Settings.Set(AnimationKey, value is "house" or "plant" or "pet" or "off" ? value : "robot");
    }
    public Snapshot Current { get { lock (_lock) return Clone(_snapshot); } }
    public byte[] HeaderBitmap { get { lock (_lock) return _headerBitmap.ToArray(); } }
    public byte[] DateBitmap { get { lock (_lock) return _dateBitmap.ToArray(); } }
    public byte[] AirBitmap { get { lock (_lock) return _airBitmap.ToArray(); } }
    public int DateCenterX { get { lock (_lock) return _dateCenterX; } }
    public int HeaderCenterX { get { lock (_lock) return _headerCenterX; } }
    public int RangeY { get { lock (_lock) return _rangeY; } }
    public int TextRev { get { lock (_lock) return _textRev; } }

    public void Start()
    {
        LoadCache();
        _ = Refresh();
        // Check movement each minute; stationary weather retains its 15-minute cadence.
        _timer = new System.Threading.Timer(_ => _ = Refresh(false), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    public void SetCity(string city)
    {
        City = city;
        _ = Refresh();
    }

    public void ApplySettings(string host, string city, bool autoLocation,
                              double latitude, double longitude, string apiKey, string provider=null)
    {
        host = NormalizeHost(host);
        provider ??= string.IsNullOrWhiteSpace(apiKey)&&!HasQWeatherApiKey ? "open-meteo" : "qweather";
        ValidateSettingsSource(host,apiKey,provider);
        // Choosing the free source keeps the previously configured QWeather credentials.
        if(provider=="qweather") {
            if (!string.IsNullOrWhiteSpace(apiKey)) CredentialStore.Write(CredentialTarget, apiKey.Trim());
            QWeatherApiHost = host;
        }
        City = city;
        AutoLocation = autoLocation;
        if (autoLocation && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)
        {
            SaveCoordinates(latitude, longitude);
        }
        Settings.Set(ProviderKey,provider);
        _ = Refresh();
    }

    public byte[] ToJson()
    {
        var value = Current;
        // EpochUtc drives the clock on the device. It must be the bridge's
        // current UTC, not the timestamp of the last successful weather fetch.
        // UpdatedUtc intentionally remains unchanged so stale weather can still
        // be identified while its clock keeps running accurately.
        value.EpochUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        RenderText(value);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            city = value.City, condition = value.Condition, air = value.AirQuality,
            temp = value.Temperature, high = value.High, low = value.Low, pm25 = value.Pm25, humidity = value.Humidity,
            icon = value.Icon, epoch_utc = value.EpochUtc, utc_offset_s = value.UtcOffsetS,
            updated_utc = value.UpdatedUtc, stale = value.Stale, text_rev = TextRev,
            date_center_x = DateCenterX,
            header_center_x = HeaderCenterX,
            range_y = RangeY,
            animation = Animation,
            source = value.Source,
        });
    }

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    public async Task Refresh(bool force=true)
    {
        if(!force) {if(!await _refreshGate.WaitAsync(0))return;}
        else await _refreshGate.WaitAsync();
        try { await RefreshCore(force); }
        finally { _refreshGate.Release(); }
    }

    private async Task RefreshCore(bool force)
    {
        var city = City;
        var autoLocation = AutoLocation;
        if(!autoLocation){LocationStatus="手动地区";LocationNeedsPermission=false;_locationAvailable=false;}
        if (city.Length == 0 && !autoLocation) return;
        try
        {
            var latitude = Latitude;
            var longitude = Longitude;
            if (autoLocation)
                (latitude, longitude) = await RefreshAutomaticLocation(latitude, longitude);
            var host = QWeatherApiHost;
            var provider = Provider;
            var query = new WeatherRefreshSchedule.Query(autoLocation,city,provider,host,latitude,longitude);
            if(!_refreshSchedule.ShouldFetch(query,_locationAvailable,force,DateTimeOffset.UtcNow))return;
            if (autoLocation && latitude == 0 && longitude == 0)
                throw new InvalidOperationException("尚未取得 Windows 定位坐标。 ");

            var apiKey = CredentialStore.Read(CredentialTarget);
            var snapshot = await FetchSelectedProvider(provider, host, apiKey, city, autoLocation, latitude, longitude);
            SetSnapshot(snapshot);
            SaveCache(snapshot);
            _refreshSchedule.Succeeded(query,_locationAvailable,DateTimeOffset.UtcNow);
        }
        catch
        {
            _refreshSchedule.Failed();
            lock (_lock) if (_snapshot.UpdatedUtc > 0) _snapshot.Stale = true;
        }
    }

    async Task<(double Latitude, double Longitude)> RefreshAutomaticLocation(
        double savedLatitude, double savedLongitude)
    {
        try
        {
            var current = await WindowsLocation.LocateSilently();
            bool recovered = !_locationAvailable;
            _locationAvailable=true;
            LocationNeedsPermission=false;
            LocationStatus=current.AccuracyMeters>1000
                ? $"Windows 定位精度约 {current.AccuracyMeters/1000:F1} 公里，区县可能有偏差"
                : "Windows 自动定位";
            if (savedLatitude != 0 || savedLongitude != 0)
            {
                var distance = DistanceMeters(savedLatitude, savedLongitude,
                    current.Latitude, current.Longitude);
                if (!recovered && distance < LocationUpdateThresholdMeters)
                    return (savedLatitude, savedLongitude);
            }

            SaveCoordinates(current.Latitude,current.Longitude);
            return (current.Latitude, current.Longitude);
        }
        catch(Exception ex)
        {
            _locationAvailable=false;
            LocationNeedsPermission=ex is UnauthorizedAccessException;
            LocationStatus=LocationNeedsPermission
                ? "定位未授权，暂用上次位置；请在天气设置中重新授权定位"
                : "定位暂不可用，使用上次位置";
            // Location services may be temporarily unavailable. Weather still
            // refreshes from the last known coordinates instead of going blank.
            return (savedLatitude, savedLongitude);
        }
    }

    static void SaveCoordinates(double latitude,double longitude) => Settings.SetMany(new()
    {
        [LatitudeKey]=latitude.ToString("F6",CultureInfo.InvariantCulture),
        [LongitudeKey]=longitude.ToString("F6",CultureInfo.InvariantCulture)
    });

    internal static double DistanceMeters(double latitude1, double longitude1,
                                 double latitude2, double longitude2)
    {
        const double earthRadiusMeters = 6371000;
        var lat1 = latitude1 * Math.PI / 180;
        var lat2 = latitude2 * Math.PI / 180;
        var deltaLat = (latitude2 - latitude1) * Math.PI / 180;
        var deltaLon = (longitude2 - longitude1) * Math.PI / 180;
        var sinLat = Math.Sin(deltaLat / 2);
        var sinLon = Math.Sin(deltaLon / 2);
        var a = sinLat * sinLat + Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon;
        a = Math.Clamp(a, 0, 1);
        return earthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    internal static void ValidateSettingsSource(string host,string apiKey,string provider=null)
    {
        provider ??= string.IsNullOrWhiteSpace(apiKey)&&!HasQWeatherApiKey ? "open-meteo" : "qweather";
        if(provider=="open-meteo")return;
        if(provider!="qweather")throw new InvalidOperationException("请选择天气数据源。");
        host=NormalizeHost(host);
        if(host.Length==0)throw new InvalidOperationException("请填写和风 Host。");
        ValidateQWeatherHost(host);
        if(string.IsNullOrWhiteSpace(apiKey)&&!HasQWeatherApiKey)throw new InvalidOperationException("请填写和风 API Key，或选择免费天气。");
    }

    public async Task<Snapshot> TestSettings(string host, string apiKey, string city,
                                             bool autoLocation, double latitude, double longitude,string provider=null)
    {
        if(!autoLocation&&string.IsNullOrWhiteSpace(city))throw new InvalidOperationException("请输入城市或区县。");
        if(autoLocation&&(latitude==0&&longitude==0||latitude is < -90 or > 90||longitude is < -180 or > 180))throw new InvalidOperationException("请先获取当前位置。");
        provider ??= string.IsNullOrWhiteSpace(apiKey)&&!HasQWeatherApiKey ? "open-meteo" : "qweather";
        ValidateSettingsSource(host,apiKey,provider);
        if(provider=="open-meteo")return await FetchOpenMeteo(city.Trim(),autoLocation,latitude,longitude);
        var key = string.IsNullOrWhiteSpace(apiKey) ? CredentialStore.Read(CredentialTarget) : apiKey.Trim();
        return await TestQWeather(host,key,city,autoLocation,latitude,longitude);
    }

    public async Task<Snapshot> TestQWeather(string host,string apiKey,string city,bool autoLocation,double latitude,double longitude)
    {
        var key=string.IsNullOrWhiteSpace(apiKey)?CredentialStore.Read(CredentialTarget):apiKey.Trim();
        if(key.Length==0)throw new InvalidOperationException("请输入和风天气 API Key。");
        host = NormalizeHost(host);
        ValidateQWeatherHost(host);
        return await FetchQWeather(host, key, city.Trim(), autoLocation, latitude, longitude);
    }

    internal async Task<Snapshot> FetchSelectedProvider(string provider,string host,string apiKey,string city,
                                                         bool autoLocation,double latitude,double longitude)
    {
        if (provider=="qweather"&&host.Length>0&&apiKey.Length>0) {
            try {return await FetchQWeather(host,apiKey,city,autoLocation,latitude,longitude);}
            catch { /* provider fallback below */ }
        }
        return await FetchOpenMeteo(city,autoLocation,latitude,longitude);
    }

    async Task<Snapshot> FetchQWeather(string host, string apiKey, string city,
                                               bool autoLocation, double latitude, double longitude)
    {
        if (host.Length == 0) throw new InvalidOperationException("请输入 API Host。 ");
        var locationQuery = autoLocation
            ? $"{longitude.ToString("F4", CultureInfo.InvariantCulture)},{latitude.ToString("F4", CultureInfo.InvariantCulture)}"
            : city;
        if (locationQuery.Length == 0) throw new InvalidOperationException("请输入地区或使用自动定位。 ");

        using var geo = await QWeatherJson(host, apiKey,
            "/geo/v2/city/lookup?number=1&lang=zh&location=" + Uri.EscapeDataString(locationQuery));
        if (!geo.RootElement.TryGetProperty("code", out var geoCode) || geoCode.GetString() != "200"
            || !geo.RootElement.TryGetProperty("location", out var locations) || locations.GetArrayLength() == 0)
            throw new InvalidOperationException("和风天气没有找到该地区。 ");
        var location = locations[0].Clone();
        if(autoLocation&&QWeatherCoordinates.IsMainland(location)) {
            var corrected=QWeatherCoordinates.FromWgs84(latitude,longitude);
            using var correctedGeo=await QWeatherJson(host,apiKey,
                "/geo/v2/city/lookup?number=1&lang=zh&location="+Uri.EscapeDataString(
                    FormattableString.Invariant($"{corrected.Longitude:F4},{corrected.Latitude:F4}")));
            RequireCode(correctedGeo.RootElement,"定位地区");
            if(!correctedGeo.RootElement.TryGetProperty("location",out var correctedLocations)||correctedLocations.GetArrayLength()==0)
                throw new InvalidOperationException("和风天气没有找到当前位置。");
            location=correctedLocations[0].Clone();
        }
        var id = location.GetProperty("id").GetString() ?? throw new InvalidOperationException("地区缺少 LocationID。 ");
        if (OptionalNumber(location,"lat") is not double resolvedLat||resolvedLat is <-90 or >90||
            OptionalNumber(location,"lon") is not double resolvedLon||resolvedLon is <-180 or >180)
            throw new InvalidOperationException("和风天气地区缺少有效坐标。");
        var displayCity = QWeatherDisplayCity(location, city);
        var offsetSeconds=ParseUtcOffset(WeatherForecast.QText(location,"utcOffset"));
        var fallbackOffset=TimeSpan.FromSeconds(offsetSeconds);
        var zone=WeatherForecast.QTimeZone(WeatherForecast.QText(location,"tz"));
        var coordinate=FormattableString.Invariant($"{resolvedLat:F2}/{resolvedLon:F2}");

        async Task<(WeatherHour[] Data,string[] Attributions)> Hours() {
            try {
                using var doc=await QWeatherJson(host,apiKey,$"/weather/v1/hourly/{coordinate}?hours=24&localTime=true&lang=zh");
                var hours=WeatherForecast.QHours(doc.RootElement,zone,fallbackOffset);
                return (hours,hours.Length==0?[]:ReadAttributions(doc.RootElement));
            }
            catch {return ([],[]);}
        }
        async Task<(T Data,string[] Attributions)> Read<T>(string path,Func<JsonElement,T> parse) {
            using var doc=await QWeatherJson(host,apiKey,path);
            return (parse(doc.RootElement),ReadAttributions(doc.RootElement));
        }
        var currentTask = Read($"/weather/v1/current/{coordinate}?lang=zh", root => {
            var observed=WeatherForecast.QTime(root,"validTime")
                ??throw new InvalidOperationException("和风实时天气缺少有效观测时刻。");
            var temperature=WeatherForecast.Quantity(root,"temperature","°C")
                ??throw new InvalidOperationException("和风实时天气缺少摄氏温度。");
            var humidity=WeatherForecast.RatioPercent(root,"humidity") is double rh
                ?(int)Math.Round(rh,MidpointRounding.AwayFromZero):throw new InvalidOperationException("和风实时天气缺少有效湿度。");
            var condition=WeatherForecast.Child(root,"condition");
            return (Observed:observed,Temperature:temperature,Humidity:humidity,
                Condition:WeatherForecast.QText(condition,"text"),Icon:WeatherForecast.QText(condition,"code"),
                Pressure:WeatherForecast.Quantity(root,"pressure","hPa"));
        });
        var dailyTask=Read($"/weather/v1/daily/{coordinate}?days=7&localTime=true&lang=zh",
            root=>WeatherForecast.QDays(root,zone,fallbackOffset));
        var hoursTask=Hours();
        await Task.WhenAll(currentTask,dailyTask,hoursTask);
        var (now,currentAttributions)=await currentTask;
        var (daily,dailyAttributions)=await dailyTask;
        var (hours,hourlyAttributions)=await hoursTask;
        var date=WeatherForecast.QLocal(DateTimeOffset.UtcNow,zone,fallbackOffset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var today=daily.FirstOrDefault(day=>day.Date==date)??daily.FirstOrDefault();
        if(today?.High is not double high||today.Low is not double low)
            throw new InvalidOperationException("和风每日预报缺少当地日期的最高或最低温度。");

        string[] airAttributions=[];
        var aqi = (Value: double.NaN, Category: "", Code: "");
        var pm = (Concentration:-1.0,Index:(int?)null,Standard:(string)null);
        try
        {
            using var airDoc = await QWeatherJson(host, apiKey,$"/airquality/v1/current/{coordinate}?lang=zh");
            aqi = AirIndex(airDoc.RootElement);
            pm = QPm25(airDoc.RootElement,aqi.Code);
            if(double.IsFinite(aqi.Value)||pm.Concentration>=0)airAttributions=ReadAttributions(airDoc.RootElement);
        }
        catch
        {
            try {
                var fallbackAir = await FetchOpenMeteoAir(resolvedLat, resolvedLon);
                aqi = (fallbackAir.Aqi, "", "us-epa");
                pm = (fallbackAir.Pm25,fallbackAir.Pm25Index,fallbackAir.Pm25Index.HasValue?"us-epa":null);
            } catch { /* An air-quality outage does not discard successful weather. */ }
        }
        var updated = now.Observed.ToUnixTimeSeconds();
        return new Snapshot
        {
            City = displayCity, ConfiguredCity = city,
            Condition = CompactCondition(now.Condition.Length==0?"--":now.Condition),
            AirQuality = CompactAirCategory(aqi.Category, aqi.Value),
            AirQualityIndex = double.IsFinite(aqi.Value)?aqi.Value:null, AirQualityStandard=aqi.Code,
            PressureHpa = now.Pressure, PressureKind="sea_level",
            PressureObservedUtc=updated,PressureLocation=id,
            Temperature = now.Temperature, High = high, Low = low,
            Pm25=pm.Concentration,Pm25Index=pm.Index,Pm25Standard=pm.Standard,Humidity=now.Humidity,
            Icon = QWeatherIcon(now.Icon),
            EpochUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UtcOffsetS = zone is null?offsetSeconds:(int)zone.GetUtcOffset(DateTimeOffset.UtcNow).TotalSeconds,
            UpdatedUtc = updated, Source = "qweather",
            Hourly=hours,Daily=daily,ForecastLocation=id,
            QWeatherCurrentAttributions=currentAttributions,QWeatherDailyAttributions=dailyAttributions,
            QWeatherHourlyAttributions=hourlyAttributions,QWeatherAirAttributions=airAttributions,
        };
    }

    static string[] ReadAttributions(JsonElement root)
    {
        var metadata=WeatherForecast.Child(root,"metadata");
        if(metadata.ValueKind!=JsonValueKind.Object||!metadata.TryGetProperty("attributions",out var values)||
            values.ValueKind!=JsonValueKind.Array)return [];
        // Each legal statement belongs to its data unchanged; skip only non-string/empty entries.
        return values.EnumerateArray().Where(value=>value.ValueKind==JsonValueKind.String)
            .Select(value=>value.GetString()).Where(value=>!string.IsNullOrWhiteSpace(value)).ToArray();
    }

    static string QWeatherDisplayCity(JsonElement location, string fallback)
    {
        var name = location.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "" : "";
        var city = location.TryGetProperty("adm2", out var cityValue) ? cityValue.GetString() ?? "" : "";
        name = CompactPlaceName(name);
        city = CompactPlaceName(city);
        if (name.Length == 0) return CompactPlaceName(fallback);
        if (city.Length == 0 || string.Equals(city, name, StringComparison.OrdinalIgnoreCase)) return name;
        return city + " " + name;
    }

    static string CompactPlaceName(string value)
    {
        value = value.Trim();
        foreach (var suffix in new[] { "特别行政区", "自治州", "地区", "新区", "市", "区", "县" })
            if (value.EndsWith(suffix, StringComparison.Ordinal) && value.Length > suffix.Length)
                return value[..^suffix.Length];
        return value;
    }

    async Task<Snapshot> FetchOpenMeteo(string city, bool autoLocation, double latitude, double longitude)
    {
        double lat = latitude, lon = longitude;
        // Auto-location coordinates need not match the manually configured city.
        // Open-Meteo has no reverse lookup here; never label new coordinates with an old district.
        var canonicalCity = autoLocation ? "当前位置" : city;
        if (!autoLocation)
        {
            var geoUrl = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&name=" + Uri.EscapeDataString(city);
            using var geoDoc = JsonDocument.Parse(await _weatherHttp.GetStringAsync(geoUrl));
            if (!geoDoc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                throw new InvalidOperationException("Open-Meteo 没有找到该地区。 ");
            var result = results[0];
            lat = result.GetProperty("latitude").GetDouble();
            lon = result.GetProperty("longitude").GetDouble();
            canonicalCity = result.TryGetProperty("name", out var name) ? name.GetString() ?? city : city;
        }
        var query = $"latitude={lat.ToString(CultureInfo.InvariantCulture)}&longitude={lon.ToString(CultureInfo.InvariantCulture)}";
        var weatherTask = _weatherHttp.GetStringAsync("https://api.open-meteo.com/v1/forecast?" + query
            + "&current=temperature_2m,relative_humidity_2m,weather_code,pressure_msl&hourly=temperature_2m,weather_code,precipitation_probability&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_probability_max,precipitation_sum,sunrise,sunset,daylight_duration&forecast_days=7&timezone=auto");
        var airTask = _weatherHttp.GetStringAsync("https://air-quality-api.open-meteo.com/v1/air-quality?" + query + "&current=us_aqi,pm2_5,us_aqi_pm2_5");
        await Task.WhenAll(weatherTask, airTask);
        using var weatherDoc = JsonDocument.Parse(await weatherTask);
        using var airDoc = JsonDocument.Parse(await airTask);
        var weatherRoot=weatherDoc.RootElement;
        var current = weatherRoot.GetProperty("current");
        var code = current.GetProperty("weather_code").GetInt32();
        airDoc.RootElement.TryGetProperty("current",out var air);
        var aqi = air.ValueKind==JsonValueKind.Object?OptionalNumber(air,"us_aqi")??double.NaN:double.NaN;
        var pm25 = air.ValueKind==JsonValueKind.Object?OptionalNumber(air,"pm2_5")??-1:-1;
        int? pm25Index=double.IsFinite(pm25)&&pm25>=0?PollutantIndex(air,"us_aqi_pm2_5"):null;
        int? offsetSeconds=weatherRoot.TryGetProperty("utc_offset_seconds",out var offset)&&offset.TryGetInt32(out var seconds)?seconds:null;
        long observedUtc=0;
        if(offsetSeconds is >=-43200 and <=50400&&offsetSeconds.Value%60==0&&current.TryGetProperty("time",out var time)&&time.ValueKind==JsonValueKind.String&&
           DateTime.TryParseExact(time.GetString(),"yyyy-MM-dd'T'HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var local))
            observedUtc=new DateTimeOffset(local,TimeSpan.FromSeconds(offsetSeconds.Value)).ToUnixTimeSeconds();
        var gridLat=OptionalNumber(weatherRoot,"latitude");var gridLon=OptionalNumber(weatherRoot,"longitude");
        string pressureLocation=gridLat.HasValue&&gridLon.HasValue?FormattableString.Invariant($"{gridLat:F5},{gridLon:F5}"):"";
        return new Snapshot
        {
            City = canonicalCity, ConfiguredCity = city,
            Condition = ConditionFor(code), AirQuality = AirFor(aqi), Icon = IconFor(code),
            AirQualityIndex=double.IsFinite(aqi)?aqi:null,AirQualityStandard="us-epa",
            PressureHpa=OptionalNumber(current,"pressure_msl"),PressureKind="sea_level",
            PressureObservedUtc=observedUtc,PressureLocation=pressureLocation,
            Temperature = current.GetProperty("temperature_2m").GetDouble(),
            Pm25 = double.IsFinite(pm25) ? pm25 : -1,Pm25Index=pm25Index,Pm25Standard=pm25Index.HasValue?"us-epa":null,
            Humidity = current.GetProperty("relative_humidity_2m").GetInt32(),
            High = weatherDoc.RootElement.GetProperty("daily").GetProperty("temperature_2m_max")[0].GetDouble(),
            Low = weatherDoc.RootElement.GetProperty("daily").GetProperty("temperature_2m_min")[0].GetDouble(),
            EpochUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UtcOffsetS = offsetSeconds??0,
            UpdatedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Source = "open-meteo",
            Hourly=WeatherForecast.MeteoHours(weatherDoc.RootElement,DateTime.UtcNow.AddSeconds(weatherDoc.RootElement.TryGetProperty("utc_offset_seconds",out var utcOffset)?utcOffset.GetInt32():0),ConditionFor),
            Daily=WeatherForecast.MeteoDays(weatherDoc.RootElement,ConditionFor),ForecastLocation=$"{lat:F4},{lon:F4}",
        };
    }

    async Task<(double Aqi, double Pm25,int? Pm25Index)> FetchOpenMeteoAir(double latitude, double longitude)
    {
        var query = $"latitude={latitude.ToString(CultureInfo.InvariantCulture)}&longitude={longitude.ToString(CultureInfo.InvariantCulture)}";
        using var document = JsonDocument.Parse(await _weatherHttp.GetStringAsync(
            "https://air-quality-api.open-meteo.com/v1/air-quality?" + query + "&current=us_aqi,pm2_5,us_aqi_pm2_5"));
        if (!document.RootElement.TryGetProperty("current", out var current)) return (double.NaN, -1,null);
        if(current.ValueKind!=JsonValueKind.Object)return(double.NaN,-1,null);
        var aqi = OptionalNumber(current,"us_aqi")??double.NaN;
        var pm25 = OptionalNumber(current,"pm2_5")??-1;
        return (aqi,pm25,double.IsFinite(pm25)&&pm25>=0?PollutantIndex(current,"us_aqi_pm2_5"):null);
    }

    void SetSnapshot(Snapshot snapshot)
    {
        snapshot.Stale = false;
        lock (_lock) {
            string pressureKey=snapshot.PressureLocation.Length==0?"":$"{snapshot.Source}|{snapshot.PressureKind}|{snapshot.PressureLocation}";
            snapshot.PressureChange3hHpa=_pressureHistory.Observe(pressureKey,snapshot.PressureObservedUtc,snapshot.PressureHpa,
                                                                 DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            bool samePlace=snapshot.Source==_snapshot.Source&&snapshot.ForecastLocation.Length>0&&snapshot.ForecastLocation==_snapshot.ForecastLocation;
            snapshot.HourlyStale=snapshot.Hourly.Length==0;
            snapshot.DailyStale=snapshot.Daily.Length==0;
            if(samePlace&&snapshot.HourlyStale) {
                snapshot.Hourly=_snapshot.Hourly;
                snapshot.QWeatherHourlyAttributions=_snapshot.QWeatherHourlyAttributions;
            }
            if(samePlace&&snapshot.DailyStale) {
                snapshot.Daily=_snapshot.Daily;
                snapshot.QWeatherDailyAttributions=_snapshot.QWeatherDailyAttributions;
            }
            _snapshot = snapshot;
        }
        RenderText(snapshot);
    }

    void RenderText(Snapshot snapshot)
    {
        var local = DateTimeOffset.FromUnixTimeSeconds(snapshot.EpochUtc).ToOffset(TimeSpan.FromSeconds(snapshot.UtcOffsetS));
        var header = snapshot.City;
        var date = $"{local.Month}月{local.Day}日 周{Weekday(local.DayOfWeek)}";
        var key = header + "\n" + snapshot.Condition + "\n" + date + "\n" + snapshot.AirQuality;
        lock (_lock) if (key == _lastText) return;
        using var headerBmp = new Bitmap(HeaderW, HeaderH);
        using var dateBmp = new Bitmap(DateW, DateH);
        using var airBmp = new Bitmap(AirW, AirH);
        var cityCenterX = DrawWeatherHeader(headerBmp, snapshot.City);
        DrawChineseText(dateBmp, date, 11f, Color.White, centered: false);
        DrawAirStatus(airBmp, snapshot.AirQuality, snapshot.Condition);
        var dateCenterX = VisibleTextCenterX(dateBmp);
        var rangeY = Math.Clamp(34 + (VisibleTextBottomY(headerBmp) - 24) / 2, 32, 35);
        lock (_lock)
        {
            _lastText = key;
            _headerBitmap = PetAssetImporter.EncodeRgb565(headerBmp);
            _dateBitmap = PetAssetImporter.EncodeRgb565(dateBmp);
            _airBitmap = PetAssetImporter.EncodeRgb565(airBmp);
            _dateCenterX = dateCenterX;
            _headerCenterX = cityCenterX;
            _rangeY = rangeY;
            _textRev++;
        }
    }

    static int VisibleTextBottomY(Bitmap bitmap)
    {
        var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.R != 0 || pixel.G != 0 || pixel.B != 0) bottom = Math.Max(bottom, y);
        }
        return bottom >= 0 ? bottom : 24;
    }

    static int VisibleTextCenterX(Bitmap bitmap)
    {
        var left = bitmap.Width;
        var right = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.R == 0 && pixel.G == 0 && pixel.B == 0) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        return right >= left ? (left + right + 1) / 2 : bitmap.Width / 2;
    }

    static int DrawWeatherHeader(Bitmap bitmap, string city)
    {
        const float maxCityFontSize = 20f;
        const float minCityFontSize = 10f;
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Black);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap;
        var cityFontSize = maxCityFontSize;
        Font cityFont = null;
        SizeF citySize = SizeF.Empty;
        for (; cityFontSize >= minCityFontSize; cityFontSize -= 1f)
        {
            cityFont?.Dispose();
            cityFont = new Font("Microsoft YaHei UI", cityFontSize,
                FontStyle.Bold, GraphicsUnit.Pixel);
            citySize = graphics.MeasureString(city, cityFont, int.MaxValue, format);
            if (Math.Ceiling(citySize.Width) <= HeaderW - 2) break;
        }
        using (cityFont)
        {
            var cityY = Math.Max(0, (HeaderH - citySize.Height) / 2f);
            graphics.DrawString(city, cityFont, Brushes.White, 0, cityY, format);
            return VisibleTextCenterX(bitmap);
        }
    }

    static void DrawChineseText(Bitmap bitmap, string text, float fontSize, Color color,
                                bool centered, int maxWidth = 0)
    {
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Black);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Microsoft YaHei UI", fontSize, FontStyle.Bold);
        var horizontal = centered ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
        var width = maxWidth > 0 ? Math.Min(maxWidth, bitmap.Width) : bitmap.Width;
        TextRenderer.DrawText(graphics, text, font, new Rectangle(0, 0, width, bitmap.Height),
            color, Color.Black, horizontal | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    static void DrawAirStatus(Bitmap bitmap, string air, string condition)
    {
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Black);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        if (!string.IsNullOrWhiteSpace(air) && air != "--")
        {
            var airColor = AirQualityColor(air);
            var badgeRect = air.Length > 1
                ? new RectangleF(1.5f, 3f, 39f, 24f)
                : new RectangleF(8.5f, 2.5f, 25f, 25f);
            using var badgePath = RoundedRect(badgeRect, air.Length > 1 ? 8f : 12.5f);
            using var badgeFill = new SolidBrush(BadgeBackground(airColor));
            using var badgeBorder = new Pen(airColor, 1.4f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.FillPath(badgeFill, badgePath);
            graphics.DrawPath(badgeBorder, badgePath);
            using var airFont = new Font("Microsoft YaHei UI", air.Length > 1 ? 12f : 18f,
                                         FontStyle.Bold, GraphicsUnit.Pixel);
            using var airBrush = new SolidBrush(airColor);
            using var airFormat = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            graphics.DrawString(air, airFont, airBrush, new RectangleF(0, 0, 42, AirH), airFormat);
        }
        if (string.IsNullOrWhiteSpace(condition)) return;
        using var conditionFont = new Font("Microsoft YaHei UI", condition.Length > 1 ? 19f : 22f,
                                           FontStyle.Bold, GraphicsUnit.Pixel);
        using var conditionBrush = new SolidBrush(ConditionColor(condition));
        using var conditionFormat = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        graphics.DrawString(condition, conditionFont, conditionBrush,
            new RectangleF(48, 0, 52, AirH), conditionFormat);
    }

    static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static Color AirQualityColor(string air) => air switch
    {
        "优" => Color.FromArgb(45, 227, 123),
        "良" => Color.FromArgb(255, 200, 61),
        "轻度" => Color.FromArgb(255, 154, 61),
        "中度" => Color.FromArgb(255, 91, 71),
        _ => Color.FromArgb(255, 72, 92),
    };

    internal static Color BadgeBackground(Color color) =>
        Color.FromArgb(Math.Max(3, color.R / 9), Math.Max(3, color.G / 9), Math.Max(3, color.B / 9));

    internal static Color ConditionColor(string condition)
    {
        if (condition.Contains('晴')) return Color.Gold;
        if (condition.Contains('雨') || condition.Contains('雷')) return Color.DeepSkyBlue;
        if (condition.Contains('雪')) return Color.LightCyan;
        if (condition.Contains('沙') || condition.Contains('尘')) return Color.Orange;
        if (condition.Contains('雾') || condition.Contains('霾')) return Color.LightGray;
        return Color.Gainsboro;
    }

    static string Weekday(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "日", DayOfWeek.Monday => "一", DayOfWeek.Tuesday => "二",
        DayOfWeek.Wednesday => "三", DayOfWeek.Thursday => "四", DayOfWeek.Friday => "五", _ => "六",
    };

    internal void LoadCache()
    {
        try
        {
            var cached = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(File.Exists(CachePath) ? CachePath : Path.Combine(AIBotBridge.AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIClockBridge", "weather-cache.json")));
            var configuredCity = City;
            if (configuredCity.Length > 0 && cached?.UpdatedUtc > 0
                && (string.Equals(cached.ConfiguredCity, configuredCity, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cached.City, configuredCity, StringComparison.OrdinalIgnoreCase)))
            {
                if (cached.Condition == "毛毛雨") cached.Condition = "细雨";
                if (string.IsNullOrEmpty(cached.Source)) cached.Source = "open-meteo";
                cached.Stale = true;
                lock (_lock) _snapshot = cached;
                RenderText(cached);
            }
        }
        catch { }
    }

    static void SaveCache(Snapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(snapshot));
        }
        catch { }
    }

    static Snapshot Clone(Snapshot value) => new()
    {
        City = value.City, ConfiguredCity = value.ConfiguredCity, Condition = value.Condition, AirQuality = value.AirQuality,
        Temperature = value.Temperature, High = value.High, Low = value.Low, Pm25 = value.Pm25, Humidity = value.Humidity,
        AirQualityIndex=value.AirQualityIndex,AirQualityStandard=value.AirQualityStandard,
        PressureHpa=value.PressureHpa,PressureKind=value.PressureKind,PressureChange3hHpa=value.PressureChange3hHpa,
        Pm25Index=value.Pm25Index,Pm25Standard=value.Pm25Standard,
        Icon = value.Icon, EpochUtc = value.EpochUtc, UtcOffsetS = value.UtcOffsetS,
        UpdatedUtc = value.UpdatedUtc, Stale = value.Stale, Source = value.Source,
        Hourly=value.Hourly?.ToArray()??[],Daily=value.Daily?.ToArray()??[],HourlyStale=value.HourlyStale,DailyStale=value.DailyStale,ForecastLocation=value.ForecastLocation,
        QWeatherCurrentAttributions=value.QWeatherCurrentAttributions?.ToArray()??[],
        QWeatherDailyAttributions=value.QWeatherDailyAttributions?.ToArray()??[],
        QWeatherHourlyAttributions=value.QWeatherHourlyAttributions?.ToArray()??[],
        QWeatherAirAttributions=value.QWeatherAirAttributions?.ToArray()??[],
    };

    async Task<JsonDocument> QWeatherJson(string host, string apiKey, string path)
    {
        ValidateQWeatherHost(host);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{host}{path}");
        request.Headers.Add("X-QW-Api-Key", apiKey);
        using var response = await _weatherHttp.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"和风天气请求失败（HTTP {(int)response.StatusCode}）。");
        return JsonDocument.Parse(body);
    }

    static void RequireCode(JsonElement root, string endpoint)
    {
        if (!root.TryGetProperty("code", out var code) || code.GetString() != "200")
            throw new InvalidOperationException($"和风天气{endpoint}返回状态 {code.GetString() ?? "未知"}。 ");
    }

    internal static double? OptionalNumber(JsonElement root,string key)
    {
        if(!root.TryGetProperty(key,out var value)) return null;
        double result;
        if(value.ValueKind==JsonValueKind.Number && value.TryGetDouble(out result) && double.IsFinite(result)) return result;
        if(value.ValueKind==JsonValueKind.String && double.TryParse(value.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out result) && double.IsFinite(result)) return result;
        return null;
    }
    static (double Value, string Category, string Code) AirIndex(JsonElement root)
    {
        if (!root.TryGetProperty("indexes", out var indexes) || indexes.GetArrayLength() == 0)
            return (double.NaN, "", "");
        string[] preferred=["cn-mee","cn-mee-1h","us-epa","us-epa-nc","qaqi"];
        var selected=preferred.Select(code=>indexes.EnumerateArray().FirstOrDefault(item=>
            item.ValueKind==JsonValueKind.Object&&item.TryGetProperty("code",out var value)&&value.GetString()==code))
            .FirstOrDefault(item=>item.ValueKind==JsonValueKind.Object);
        if(selected.ValueKind!=JsonValueKind.Object)selected=indexes[0];
        var aqi = selected.TryGetProperty("aqi", out var number) && number.TryGetDouble(out var parsed)
            ? parsed : double.NaN;
        var category = selected.TryGetProperty("category", out var text) ? text.GetString() ?? "" : "";
        return (aqi, category, selected.TryGetProperty("code",out var selectedCode)?selectedCode.GetString()??"":"");
    }

    static int? PollutantIndex(JsonElement root,string key) => root.ValueKind==JsonValueKind.Object&&root.TryGetProperty(key,out var index)&&
        index.ValueKind==JsonValueKind.Number&&index.TryGetDouble(out var value)&&value is >=0 and <=10000?(int)Math.Ceiling(value):null;

    internal static (double Concentration,int? Index,string Standard) QPm25(JsonElement root,string overallStandard)
    {
        if (!root.TryGetProperty("pollutants",out var pollutants)||pollutants.ValueKind!=JsonValueKind.Array)return(-1,null,null);
        foreach (var item in pollutants.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object||!item.TryGetProperty("code",out var itemCode)||itemCode.GetString()!="pm2p5")continue;
            if(!item.TryGetProperty("concentration",out var concentration)||concentration.ValueKind!=JsonValueKind.Object||
                !concentration.TryGetProperty("unit",out var unit)||unit.ValueKind!=JsonValueKind.String||
                unit.GetString() is not ("μg/m3" or "µg/m3" or "μg/m³" or "µg/m³")||
                OptionalNumber(concentration,"value") is not double parsed||parsed is not (>=0 and <=100000))
                return(-1,null,null);
            if(item.TryGetProperty("subIndexes",out var subIndexes)&&subIndexes.ValueKind==JsonValueKind.Array) {
                string[] standards=overallStandard is "cn-mee" or "cn-mee-1h"?["cn-mee-1h","cn-mee"]:
                    overallStandard is "us-epa" or "us-epa-nc"?[overallStandard]:[];
                foreach(string standard in standards)foreach(var sub in subIndexes.EnumerateArray())
                    if(sub.ValueKind==JsonValueKind.Object&&sub.TryGetProperty("code",out var code)&&code.GetString()==standard&&PollutantIndex(sub,"aqi") is int index)
                        return(parsed,index,standard);
            }
            return(parsed,null,null);
        }
        return(-1,null,null);
    }

    static string CompactAirCategory(string category, double aqi)
    {
        if (category.Contains("优", StringComparison.OrdinalIgnoreCase) || category.Equals("Excellent", StringComparison.OrdinalIgnoreCase)) return "优";
        if (category.Contains("良", StringComparison.OrdinalIgnoreCase) || category.Equals("Good", StringComparison.OrdinalIgnoreCase)) return "良";
        if (category.Contains("轻", StringComparison.OrdinalIgnoreCase)) return "轻度";
        if (category.Contains("中", StringComparison.OrdinalIgnoreCase)) return "中度";
        if (category.Contains("污染", StringComparison.OrdinalIgnoreCase)) return "污染";
        return AirFor(aqi);
    }

    static string CompactCondition(string value)
    {
        if (value == "毛毛雨") return "细雨";
        if (value.Length <= 2) return value;
        if (value.Contains("雷")) return "雷雨";
        if (value.Contains("阵雨")) return "阵雨";
        if (value.Contains("暴雨")) return "暴雨";
        if (value.Contains("大雨")) return "大雨";
        if (value.Contains("中雨")) return "中雨";
        if (value.Contains("雨")) return "小雨";
        if (value.Contains("暴雪")) return "暴雪";
        if (value.Contains("大雪")) return "大雪";
        if (value.Contains("中雪")) return "中雪";
        if (value.Contains("雪")) return "小雪";
        if (value.Contains("霾")) return "霾";
        if (value.Contains("雾")) return "雾";
        if (value.Contains("云")) return "多云";
        return value[..2];
    }

    static int QWeatherIcon(string value)
    {
        if (!int.TryParse(value, out var code)) return 2;
        if (code is 100 or 150) return 0;
        if (code is >= 101 and <= 103 or >= 151 and <= 153) return 1;
        if (code is 104 or 154) return 2;
        if (code is >= 500 and <= 515) return 3;
        if (code is >= 400 and <= 499) return 5;
        if (code is >= 302 and <= 304) return 6;
        if (code is >= 300 and <= 399) return 4;
        return 2;
    }

    static int ParseUtcOffset(string value)
    {
        if (TimeSpan.TryParse(value?.TrimStart('+'), CultureInfo.InvariantCulture, out var offset)
            && offset.TotalSeconds is >=-43200 and <=50400 && offset.TotalSeconds % 60 == 0)
            return (int)offset.TotalSeconds;
        return 0; // Unknown provider zone: never substitute the PC time zone.
    }

    static double ParseDouble(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    static string NormalizeHost(string value)
    {
        var host = value.Trim();
        if (Uri.TryCreate(host.Contains("://") ? host : "https://" + host, UriKind.Absolute, out var uri))
            return uri.Host;
        return host.Trim('/');
    }

    static void ValidateQWeatherHost(string host)
    {
        if (host.Length == 0) throw new InvalidOperationException("请输入 API Host。 ");
        if (!host.EndsWith(".qweatherapi.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("API Host 必须是和风天气控制台分配的 qweatherapi.com 域名。 ");
    }

    static string AirFor(double aqi) => double.IsNaN(aqi) ? "--" : aqi <= 50 ? "优" : aqi <= 100 ? "良" : aqi <= 150 ? "轻度" : aqi <= 200 ? "中度" : "污染";
    static int IconFor(int code) => code == 0 ? 0 : code <= 2 ? 1 : code == 3 ? 2 : code <= 48 ? 3 : code <= 67 || code >= 80 && code <= 82 ? 4 : code <= 77 ? 5 : 6;
    static string ConditionFor(int code) => code switch
    {
        0 => "晴", 1 or 2 => "少云", 3 => "阴", 45 or 48 => "雾",
        >= 51 and <= 57 => "细雨", >= 61 and <= 67 => "小雨",
        >= 71 and <= 77 => "雪", >= 80 and <= 82 => "阵雨", _ => "雷雨",
    };
}
