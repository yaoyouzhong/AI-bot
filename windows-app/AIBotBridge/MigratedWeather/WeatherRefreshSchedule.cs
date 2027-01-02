namespace AIBotBridge.MigratedWeather;

// Keep the last successful query separate from saved settings. A settings window
// can update coordinates before the collector's next tick.
internal sealed class WeatherRefreshSchedule
{
    internal sealed record Query(bool Automatic, string City, string Provider, string Host,
        double Latitude, double Longitude);
    internal static bool SamePlace(Query? a, Query b) =>
        a != null && a.Automatic==b.Automatic && a.City==b.City && a.Provider==b.Provider && a.Host==b.Host &&
        (!a.Automatic || WeatherMonitor.DistanceMeters(a.Latitude,a.Longitude,b.Latitude,b.Longitude)<100);

    private Query? _last;
    private DateTimeOffset _due;

    internal bool ShouldFetch(Query query, bool locationAvailable, bool force, DateTimeOffset now)
    {
        // Permission recovery alone does not invalidate fresh weather.
        return force || _last != query || now >= _due;
    }

    internal void Succeeded(Query query, bool locationAvailable, DateTimeOffset now)
    {
        _last = query;
        _due = now.AddMinutes(15);
    }

    internal void Failed() => _due = DateTimeOffset.MinValue;
}
