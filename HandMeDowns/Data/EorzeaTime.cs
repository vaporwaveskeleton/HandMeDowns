using System;
using System.Linq;

namespace HandMeDowns.Data;

/// <summary>Eorzea time runs 144/7 (about 20.57x) faster than real time.</summary>
public static class EorzeaTime
{
    private const double Ratio = 144.0 / 7.0;

    /// <summary>Current Eorzean minutes after midnight (0-1439).</summary>
    public static int NowMinutes()
    {
        var etSeconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 * Ratio;
        return (int)(etSeconds / 60 % 1440);
    }

    /// <summary>Real time until the given Eorzean minute next comes round.</summary>
    public static TimeSpan RealTimeUntil(int etMinutes)
    {
        var delta = ((etMinutes - NowMinutes()) % 1440 + 1440) % 1440;
        return TimeSpan.FromSeconds(delta * 60 / Ratio);
    }

    public static string Format(int etMinutes) => $"{etMinutes / 60:00}:{etMinutes % 60:00}";

    /// <summary>"up now" / "next at ET 08:00 (in 12m)".</summary>
    public static string Describe(SpawnInfo spawn)
    {
        var now = NowMinutes();
        if (spawn.EndMinutes is { } end)
        {
            var start = spawn.StartMinutes[0];
            var up = start <= end ? now >= start && now < end : now >= start || now < end;
            if (up)
                return $"up now (ET {Format(start)}-{Format(end)}), {Short(RealTimeUntil(end))} left";
            return $"ET {Format(start)}-{Format(end)}, opens in {Short(RealTimeUntil(start))}";
        }

        int EndOf(int s) => (s + spawn.DurationMinutes) % 1440;
        foreach (var s in spawn.StartMinutes)
        {
            if (((now - s) % 1440 + 1440) % 1440 < spawn.DurationMinutes)
                return $"up now (ET {Format(s)}-{Format(EndOf(s))}), {Short(RealTimeUntil(EndOf(s)))} left";
        }

        var next = spawn.StartMinutes.OrderBy(s => ((s - now) % 1440 + 1440) % 1440).First();
        var times = string.Join(" / ", spawn.StartMinutes.Select(s => spawn.DurationMinutes > 0 ? $"{Format(s)}-{Format(EndOf(s))}" : Format(s)));
        return $"spawns ET {times}; next in {Short(RealTimeUntil(next))}";
    }

    private static string Short(TimeSpan t) => t.TotalMinutes >= 60 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))}m";
}
