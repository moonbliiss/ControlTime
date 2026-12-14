namespace ControlTime;

// The OS wall clock is only a bootstrap when no checkpoint or Internet sample exists.
public sealed class ScheduleClock
{
    private DateTimeOffset origin;
    private long anchor;
    public bool Synchronized { get; private set; }
    public bool Started { get; private set; }

    public DateTimeOffset Read(long elapsedMs, DateTimeOffset systemUtc, DateTimeOffset? checkpoint)
    {
        if (!Started)
        {
            origin = checkpoint ?? systemUtc;
            anchor = elapsedMs;
            Started = true;
        }
        return origin.AddMilliseconds(elapsedMs - anchor);
    }

    public void Synchronize(DateTimeOffset utc, long elapsedMs)
    {
        origin = utc;
        anchor = elapsedMs;
        Synchronized = Started = true;
    }

    public static DateTimeOffset? Consensus(IEnumerable<DateTimeOffset?> samples)
    {
        var valid = samples.Where(x => x.HasValue).Select(x => x!.Value).OrderBy(x => x).ToArray();
        for (int i = 1; i < valid.Length; i++)
            if ((valid[i] - valid[i - 1]).TotalSeconds <= 10)
                return valid[i];
        return null;
    }
}

public static class Reminders
{
    // Look ahead only as far as the largest notification, in the chosen zone.
    public static int? SecondsLeft(Settings settings, DateTimeOffset now, TimeZoneInfo zone, int? remaining)
    {
        if (!settings.Warnings) return null;
        if (settings.QuietHours.Length == 0 && settings.DailyShutdownMinute is null)
            return remaining;
        var minute = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, now.Offset);
        for (int i = 1; i <= 16; i++)
        {
            var next = minute.AddMinutes(i);
            int seconds = (int)Math.Ceiling((next - now).TotalSeconds);
            if (remaining.HasValue && seconds >= remaining.Value) break;
            var local = TimeZoneInfo.ConvertTime(next, zone).DateTime;
            if ((settings.DailyShutdownMinute is int cutoff && local.Hour * 60 + local.Minute >= cutoff)
                || settings.QuietHours.Any(window => window.Contains(local)))
                return seconds;
        }
        return remaining;
    }

    public static int? Crossed(int? previous, int? current)
    {
        if (current is not > 0) return null;
        foreach (int minutes in new[] { 1, 5, 15 })
        {
            int threshold = minutes * 60;
            if (previous.GetValueOrDefault(int.MaxValue) > threshold &&
                current <= threshold && current > threshold - 5)
                return minutes;
        }
        return null;
    }
}
