namespace ControlTime;

public sealed record SessionPlan(int UseMinutes, int BreakMinutes);
public sealed record QuietHours(DayOfWeek StartDay, int StartMinute, int EndMinute)
{
    public bool Contains(DateTime local)
    {
        int minute = local.Hour * 60 + local.Minute;
        if (StartMinute < EndMinute)
            return local.DayOfWeek == StartDay && minute >= StartMinute && minute < EndMinute;

        return (local.DayOfWeek == StartDay && minute >= StartMinute)
            || (local.AddDays(-1).DayOfWeek == StartDay && minute < EndMinute);
    }
}

public sealed record Scenario(Guid Id, string Name, SessionPlan[] Sessions, int? DailyMinutes = null,
    int[]? WeekMinutes = null)
{
    public override string ToString() => Name;
}

public sealed record Settings(SessionPlan[] Sessions, QuietHours[] QuietHours,
    Guid ResetRequest, string TimeZoneId = "UTC", Scenario[]? Scenarios = null, Guid? ActiveScenarioId = null,
    bool ShutDownOnLimit = true, int? DailyShutdownMinute = null,
    int PasswordSeconds = Settings.DefaultPasswordSeconds,
    bool AutoPause = true, bool Warnings = true, bool AutoUpdate = true)
{
    public const int DefaultPasswordSeconds = 30;
    public const int MinPasswordSeconds = 5;
    public const int MaxPasswordSeconds = 300;
    public const int MaxScenarios = 20;
    public const int MaxSessions = 24;

    public Scenario[] GetScenarios() => Scenarios ?? [new(Guid.Empty, "Мой сценарий", Sessions)];
    public Guid GetActiveScenarioId() => ActiveScenarioId ?? Guid.Empty;

    public int? GetDailyMinutes(DayOfWeek? day = null)
    {
        var active = Scenarios?.FirstOrDefault(s => s.Id == GetActiveScenarioId());
        return day is { } weekday && active?.DailyMinutes != null && active.WeekMinutes is { } week
            ? week[((int)weekday + 6) % 7] : active?.DailyMinutes;
    }

    public bool StartsNewPlan(Settings previous) =>
        previous.GetActiveScenarioId() != GetActiveScenarioId() ||
        previous.GetDailyMinutes().HasValue != GetDailyMinutes().HasValue;

    public void Validate()
    {
        if (PasswordSeconds is < MinPasswordSeconds or > MaxPasswordSeconds)
            throw new InvalidDataException($"На ввод пароля можно дать от {MinPasswordSeconds} до {MaxPasswordSeconds} секунд.");

        var scenarios = GetScenarios();
        if (scenarios.Length is < 1 or > MaxScenarios
            || scenarios.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 48
                || s.DailyMinutes is < 1 or > 1440
                || s.WeekMinutes is { } week && (week.Length != 7 || week.Any(m => m is < 0 or > 1440))
                || s.Sessions is null || s.Sessions.Length > MaxSessions
                || s.Sessions.Any(plan => plan is null || plan.UseMinutes is < 1 or > 1440
                    || plan.BreakMinutes is < 0 or > 1440))
            || scenarios.Select(s => s.Id).Distinct().Count() != scenarios.Length
            || scenarios.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != scenarios.Length
            || !scenarios.Any(s => s.Id == GetActiveScenarioId()))
            throw new InvalidDataException("Проверьте названия сценариев, активный сценарий и длительность занятий.");

        if (string.IsNullOrWhiteSpace(TimeZoneId) || DailyShutdownMinute is < 0 or >= 1440
            || QuietHours is null || QuietHours.Length > 168
            || QuietHours.Any(s => s is null || !Enum.IsDefined(typeof(DayOfWeek), s.StartDay)
                || s.StartMinute is < 0 or >= 1440 || s.EndMinute is < 0 or >= 1440))
            throw new InvalidDataException("Проверьте часовой пояс, запретные часы и время выключения.");
    }

    public Settings WithActiveSessions()
    {
        Validate();
        var active = GetScenarios().Single(s => s.Id == GetActiveScenarioId());
        // Preserve the saved schedule in the scenario while the daily budget is active.
        return this with { Sessions = active.DailyMinutes.HasValue ? [] : active.Sessions };
    }

    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
}

public sealed record Usage(DateOnly Day, Guid ResetRequest, int Session, int UsedSeconds,
    DateTimeOffset? FinishedAt, int BonusMinutes = 0, DateTimeOffset? LastUtc = null);
public enum AccessRestriction { None, Break, DayComplete, QuietHours, DailyShutdown }

public sealed record Decision(Usage Usage, bool Allowed, string Reason, bool ForceShutdown = false)
{
    public AccessRestriction Restriction { get; init; }
}

public static class Policy
{
    public static int? Minutes(Settings settings, Usage usage, DayOfWeek day)
    {
        int? minutes = settings.GetDailyMinutes(day);
        if (!minutes.HasValue && usage.Session >= 0 && usage.Session < settings.Sessions.Length)
            minutes = settings.Sessions[usage.Session].UseMinutes;
        return minutes + usage.BonusMinutes;
    }

    public static Usage ChangeToday(Settings settings, Usage? previous, DateTimeOffset now,
        TimeZoneInfo zone, int extra)
    {
        var current = Evaluate(settings, previous, now, zone, false).Usage;
        if (extra == 0)
            return current with { Session = 0, UsedSeconds = 0, BonusMinutes = 0, FinishedAt = null };
        if (extra is not (15 or 30 or 60) || current.BonusMinutes + extra > 1440)
            throw new InvalidDataException("Проверьте количество дополнительных минут.");
        if (!settings.GetDailyMinutes().HasValue && current.Session >= settings.Sessions.Length)
            throw new InvalidDataException("В активном сценарии нет лимита времени.");
        return current with { BonusMinutes = current.BonusMinutes + extra, FinishedAt = null };
    }

    public static Decision Evaluate(Settings settings, Usage? previous, DateTimeOffset now,
        TimeZoneInfo zone, bool childUsingComputer)
    {
        DateTime local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        DateOnly today = DateOnly.FromDateTime(local);
        Usage usage = previous is null || today > previous.Day || previous.ResetRequest != settings.ResetRequest
            ? new Usage(today, settings.ResetRequest, 0, 0, null)
            : previous;

        if (settings.DailyShutdownMinute is int cutoff && local.Hour * 60 + local.Minute >= cutoff)
            return new Decision(usage, false, "Наступило время ежедневного выключения.", ForceShutdown: true)
                { Restriction = AccessRestriction.DailyShutdown };

        if (settings.GetDailyMinutes(local.DayOfWeek) is int budget)
        {
            // Use only accumulated seconds. Increasing a depleted budget unlocks the difference.
            if (usage.UsedSeconds >= (budget + usage.BonusMinutes) * 60)
                return new Decision(usage, false, "Дневной лимит исчерпан.") { Restriction = AccessRestriction.DayComplete };
            if (settings.QuietHours.Any(window => window.Contains(local)))
                return new Decision(usage, false, "Сейчас действует запрет по расписанию.")
                    { Restriction = AccessRestriction.QuietHours };
            if (childUsingComputer)
                usage = usage with { UsedSeconds = usage.UsedSeconds + 1 };
            return new Decision(usage, true, "");
        }

        if (settings.Sessions.Length == 0)
            return settings.QuietHours.Any(window => window.Contains(local))
                ? new Decision(usage, false, "Сейчас действует запрет по расписанию.")
                    { Restriction = AccessRestriction.QuietHours }
                : new Decision(usage, true, "");

        while (usage.Session < settings.Sessions.Length)
        {
            var session = settings.Sessions[usage.Session];
            if (usage.UsedSeconds < (session.UseMinutes + usage.BonusMinutes) * 60 && usage.FinishedAt is null)
                break;

            if (usage.Session == settings.Sessions.Length - 1)
            {
                if (usage.FinishedAt is null)
                    usage = usage with { FinishedAt = now };
                return new Decision(usage, false, "Занятия на сегодня закончились.") { Restriction = AccessRestriction.DayComplete };
            }

            DateTimeOffset finished = usage.FinishedAt ?? now;
            if (now < finished.AddMinutes(session.BreakMinutes))
                return new Decision(usage with { FinishedAt = finished }, false,
                    "Перерыв до " + TimeZoneInfo.ConvertTime(finished.AddMinutes(session.BreakMinutes), zone).ToString("HH:mm") + ".")
                    { Restriction = AccessRestriction.Break };

            usage = usage with { Session = usage.Session + 1, UsedSeconds = 0, BonusMinutes = 0, FinishedAt = null };
        }

        if (usage.Session >= settings.Sessions.Length)
            return new Decision(usage, false, "Занятия на сегодня закончились.") { Restriction = AccessRestriction.DayComplete };

        if (settings.QuietHours.Any(window => window.Contains(local)))
            return new Decision(usage, false, "Сейчас действует запрет по расписанию.") { Restriction = AccessRestriction.QuietHours };

        // Reserve the next second before the child can use it.
        if (childUsingComputer)
        {
            int seconds = usage.UsedSeconds + 1;
            DateTimeOffset? finished = seconds == (settings.Sessions[usage.Session].UseMinutes + usage.BonusMinutes) * 60
                ? now.AddSeconds(1)
                : null;
            usage = usage with { UsedSeconds = seconds, FinishedAt = finished };
        }

        return new Decision(usage, true, "");
    }
}
