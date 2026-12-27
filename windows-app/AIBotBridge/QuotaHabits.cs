using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Local percentage deltas only. Never learn across stale observations, resets or account changes.
internal sealed class QuotaHabits(string? file = null)
{
    private sealed record Bucket(DateOnly Day, int Slot, double Hours, double Points);
    private sealed record Profile(string Scope, List<Bucket> Buckets);
    private readonly Dictionary<string,Profile> profiles = Load(file);
    private DateTimeOffset lastSave;
    private bool dirty;
    internal string? Error { get; private set; }

    private static Dictionary<string,Profile> Load(string? path)
    {
        if (path is null) return [];
        try {
            if (File.Exists(path) && new FileInfo(path).Length <= 512 * 1024 &&
                JsonSerializer.Deserialize<Dictionary<string,Profile>>(File.ReadAllBytes(path)) is { Count: <= 6 } data &&
                data.All(p => p.Value is { Scope.Length: 64, Buckets.Count: <= 360 } &&
                    p.Value.Buckets.All(b => b is { Slot: >= 0 and < 12, Hours: > 0 and <= 4, Points: >= 0 and <= 3000 })))
                return data;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {
            System.Diagnostics.Trace.TraceWarning("Quota profile unavailable: {0}",e.GetType().Name);
        }
        return [];
    }

    internal void Save(DateTimeOffset now, bool force = false)
    {
        if (!dirty || file is null || (!force && now-lastSave < TimeSpan.FromMinutes(5))) return;
        lastSave = now;
        string temp = file + "." + Environment.ProcessId + ".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(profiles));
            File.Move(temp,file,true);
            dirty = false;
            Error = null;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Error = e.GetType().Name;
            System.Diagnostics.Trace.TraceWarning("Quota profile save failed: {0}",Error);
        }
    }

    internal bool Select(string key,string? identity,DateTimeOffset at)
    {
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity ?? "")));
        if (!profiles.TryGetValue(key,out var profile) || profile.Scope != scope) {
            profiles[key] = new(scope,[]);
            dirty = true;
            return true;
        }
        var today=DateOnly.FromDateTime(at.LocalDateTime);
        dirty |= profile.Buckets.RemoveAll(b => b.Day > today || b.Day < today.AddDays(-29)) > 0;
        return profile.Buckets.Count == 0;
    }

    private static bool Daytime(int slot) => slot is >= 4 and < 11;
    private static bool Weekend(DateOnly day) => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    internal void Learn(string key,DateTimeOffset start,DateTimeOffset end,double delta)
    {
        double hours=(end-start).TotalHours;
        if (hours<=0 || hours>11.0/60 || delta<0 || delta>100) return;
        // A sample can straddle midnight. Attribute the short interval to its midpoint.
        var local=(start+(end-start)/2).LocalDateTime;
        var day=DateOnly.FromDateTime(local);
        int slot=local.Hour/2;
        var buckets=profiles[key].Buckets;
        buckets.RemoveAll(b=>b.Day<day.AddDays(-29));
        int i=buckets.FindLastIndex(b=>b.Day==day&&b.Slot==slot);
        if (i<0) buckets.Add(new(day,slot,hours,delta));
        else {
            var b=buckets[i];
            buckets[i]=new(day,slot,b.Hours+hours,b.Points+delta);
        }
        dirty=true;
    }

    // Local two-hour slots, with a day/night fallback when coverage is sparse.
    // Do not mix weekends with weekdays or include the session being predicted.
    internal double?[] Schedule(string key,DateTimeOffset at)
    {
        var today=DateOnly.FromDateTime(at.LocalDateTime);
        var counts=new int[24];
        var hours=new double[24];
        var points=new double[24];
        var days=new HashSet<(DateOnly Day,bool Daytime)>();
        foreach(var b in profiles[key].Buckets){
            if(b.Day>=today||today.DayNumber-b.Day.DayNumber>=30||b.Hours<0.25)continue;
            int i=b.Slot+(Weekend(b.Day)?12:0);
            counts[i]++;
            hours[i]+=b.Hours;
            points[i]+=b.Points;
            days.Add((b.Day,Daytime(b.Slot)));
        }
        var rates=new double?[24];
        for(int i=0;i<24;i++){
            bool weekend=i>=12,day=Daytime(i%12);
            double total=0,used=0;
            for(int j=weekend?12:0;j<(weekend?24:12);j++){
                if(Daytime(j%12)!=day)continue;
                total+=hours[j];used+=points[j];
            }
            if(total<2||days.Count(d=>Weekend(d.Day)==weekend&&d.Daytime==day)<2)continue;
            double broad=used/total;
            rates[i]=counts[i]>=2&&hours[i]>=1 ? (points[i]+0.5*broad)/(hours[i]+0.5) : broad;
        }
        return rates;
    }

    internal static double? Rate(double?[] schedule,DateTimeOffset target)
    {
        var local=target.LocalDateTime;
        return schedule[local.Hour/2+(Weekend(DateOnly.FromDateTime(local))?12:0)];
    }
}
