namespace AIBotBridge;

internal sealed class MigratedWeatherService
{
    private readonly MigratedWeather.WeatherMonitor _monitor;
    internal MigratedWeatherService(MigratedWeather.WeatherMonitor? monitor=null) {
        _monitor=monitor??new();
        _monitor.LoadCache();
    }
    internal MigratedWeather.WeatherMonitor Monitor => _monitor;
    internal WeatherSnapshot? Snapshot
    {
        get
        {
            var value = _monitor.Current;
            if (value.UpdatedUtc == 0) return null;
            return new(value.City, value.Condition, value.Temperature, value.High, value.Low,
                value.Humidity, -1, value.Pm25 < 0 ? null : value.Pm25, value.AirQualityIndex is double aqi?(int)Math.Round(aqi):null, value.Source,
                DateTimeOffset.FromUnixTimeSeconds(value.UpdatedUtc), value.Stale,
                value.AirQuality, MigratedWeather.WeatherMonitor.Animation,
                _monitor.HeaderCenterX, _monitor.DateCenterX, _monitor.RangeY, value.Icon, value.UtcOffsetS)
                { PressureHpa=value.PressureHpa,PressureKind=value.PressureKind,AirQualityStandard=value.AirQualityStandard,
                    PressureChange3hHpa=value.Stale?null:value.PressureChange3hHpa,Pm25Index=value.Pm25Index,Pm25Standard=value.Pm25Standard,
                    LocationStatus=_monitor.LocationStatus,Hourly=value.Hourly,Daily=value.Daily,
                    WeatherAttributions=value.Source=="qweather"?value.QWeatherAttributions():[],
                    HourlyStale=value.Stale||value.HourlyStale,DailyStale=value.Stale||value.DailyStale };
        }
    }
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        Task pending=Task.CompletedTask;
        try {
            do {
                if(pending.IsCompleted) pending=PollAsync(Environment.TickCount64);
                else if(!_monitor.HasDemand) { _online=false; _monitor.PauseAutomatic(); }
            } while(await timer.WaitForNextTickAsync(cancellationToken));
        } finally {
            _monitor.PauseAutomatic();
            await pending;
            _online=false;
        }
    }
    private bool _online,_started;
    private long _next;
    internal Task PollAsync(long ticks) {
        if(!_monitor.HasDemand) {
            _online=false;
            _monitor.PauseAutomatic();
            return Task.CompletedTask;
        }
        if(_online && ticks<_next)return Task.CompletedTask;
        var reason=!_started?"startup":_online?"timer":"reconnect";
        _started=_online=true;
        _next=ticks+60000;
        return _monitor.Refresh(reason);
    }
    internal IReadOnlyList<ResourcePayload> Resources()
    {
        if (Snapshot is null) return [];
        _ = _monitor.ToJson(); // Refresh the date bitmap independently of weather fetch time.
        return [new(BinaryResourceKind.WeatherHeader, _monitor.TextRev, _monitor.HeaderBitmap),
            new(BinaryResourceKind.WeatherDate, _monitor.TextRev, _monitor.DateBitmap),
            new(BinaryResourceKind.WeatherAir, _monitor.TextRev, _monitor.AirBitmap)];
    }
}
