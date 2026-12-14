using System.Text.Json;
using ControlTime;

var zone = TimeZoneInfo.Utc;
var start = new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);
var settings = new Settings([new(60, 180), new(60, 0)], [], Guid.Empty);
settings.Validate();

Decision Check(Usage? usage, DateTimeOffset now, bool active = false) =>
    Policy.Evaluate(settings, usage, now, zone, active);

Usage? state = null;
for (int second = 0; second < 3600; second++)
{
    var decision = Check(state, start.AddSeconds(second), true);
    Expect(decision.Allowed, "full first hour is granted");
    state = decision.Usage;
}

var persisted = JsonSerializer.Deserialize<Usage>(JsonSerializer.Serialize(state));
var breakStart = start.AddHours(1);
Expect(Check(persisted, breakStart, true) is { Allowed: false, Restriction: AccessRestriction.Break },
    "limit survives serialized restart and is reported as a break");
Expect(!Check(persisted, breakStart.AddHours(2)).Allowed, "one hour of break remains after two parent hours");
Expect(!Check(persisted, breakStart.AddHours(3).AddSeconds(-1)).Allowed, "break remains enforced until deadline");
var available = Check(persisted, breakStart.AddHours(3));
Expect(available is { Allowed: true, Restriction: AccessRestriction.None, Usage: { Session: 1, UsedSeconds: 0 } },
    "second hour is available in full");
Expect(Check(available.Usage, breakStart.AddHours(4)).Usage.UsedSeconds == 0, "parent work does not consume child time");

var lastSecond = available.Usage with { UsedSeconds = 3599 };
var lastGrant = Check(lastSecond, breakStart.AddHours(4), true);
Expect(lastGrant.Allowed, "last second is granted");
Expect(Check(lastGrant.Usage, breakStart.AddHours(4).AddSeconds(1), true) is
    { Allowed: false, Restriction: AccessRestriction.DayComplete }, "last session exhausts the day");
Expect(Check(lastGrant.Usage, start.AddDays(1)).Usage is { Session: 0, UsedSeconds: 0 }, "next day resets usage");

settings = settings with { QuietHours = [new(DayOfWeek.Monday, 20 * 60, 10 * 60)] };
Expect(Check(null, start.AddHours(10)) is { Allowed: false, Restriction: AccessRestriction.QuietHours },
    "quiet hours include the starting minute");
Expect(!Check(null, start.AddDays(1).AddMinutes(-1)).Allowed, "overnight prohibition survives midnight");
Expect(Check(null, start.AddDays(1)).Allowed, "quiet hours exclude ending minute");
Expect(Check(null, start.AddDays(1).AddHours(10)).Allowed, "one-day rule does not repeat the next evening");
var blocked = Check(null, start.AddHours(10), true);
Expect(blocked.Usage.UsedSeconds == 0, "prohibition does not consume usage");
Expect(new QuietHours(DayOfWeek.Monday, 600, 600).Contains(start.AddDays(1).AddSeconds(-1).DateTime),
    "equal endpoints produce a full day");
Expect(!new QuietHours(DayOfWeek.Monday, 600, 600).Contains(start.AddDays(1).DateTime),
    "full-day prohibition ends after 24 local hours");

settings = settings with { ResetRequest = Guid.NewGuid() };
Expect(Check(lastGrant.Usage, start.AddHours(5)).Usage is { Session: 0, UsedSeconds: 0 }, "parent reset clears usage");
var legacy = JsonSerializer.Deserialize<Settings>(
    """{"Sessions":[{"UseMinutes":60,"BreakMinutes":0}],"QuietHours":[],"ResetRequest":"00000000-0000-0000-0000-000000000000"}""")!;
Expect(legacy.WithActiveSessions().Sessions[0].UseMinutes == 60 && legacy.ShutDownOnLimit,
    "old profiles keep their sessions and shutdown behavior");

var weekend = new Scenario(Guid.NewGuid(), "Weekend", [new(90, 0)]);
var unlimited = new Scenario(Guid.NewGuid(), "Unlimited", []);
var scenarios = new[] { legacy.GetScenarios()[0], weekend, unlimited };
var multi = (legacy with { Scenarios = scenarios, ActiveScenarioId = weekend.Id, ShutDownOnLimit = false })
    .WithActiveSessions();
Expect(multi.Sessions[0].UseMinutes == 90 && !multi.ShutDownOnLimit, "only the active scenario is applied");
var roundTrip = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(multi))!.WithActiveSessions();
Expect(roundTrip.GetScenarios().Length == 3 && roundTrip.GetActiveScenarioId() == weekend.Id,
    "saved scenarios survive serialization");

var free = (multi with { ActiveScenarioId = unlimited.Id, DailyShutdownMinute = 20 * 60 }).WithActiveSessions();
var beforeCutoff = Policy.Evaluate(free, null, start.AddHours(9), zone, true);
Expect(beforeCutoff.Allowed && beforeCutoff.Usage.UsedSeconds == 0, "an empty scenario imposes no activity limit");
var afterCutoff = Policy.Evaluate(free, beforeCutoff.Usage, start.AddHours(10), zone, true);
Expect(afterCutoff is { Allowed: false, ForceShutdown: true, Restriction: AccessRestriction.DailyShutdown },
    "the separate daily cutoff shuts down even when ordinary time limits only log off");
Expect(Policy.Evaluate(free, afterCutoff.Usage, start.AddDays(1), zone, true).Allowed,
    "a daily cutoff expires at midnight");
var quiet = free with { QuietHours = [new(DayOfWeek.Monday, 600, 660)] };
Expect(!Policy.Evaluate(quiet, null, start, zone, true).Allowed, "quiet hours still apply to an empty scenario");

Expect(legacy.PasswordSeconds == 30, "legacy profiles give parents 30 seconds");
var custom = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(multi with { PasswordSeconds = 73 }))!;
Expect(custom.PasswordSeconds == 73, "the password timeout survives a restart");
foreach (int duration in new[] { 5, 300 })
    (custom with { PasswordSeconds = duration }).Validate();
foreach (int invalid in new[] { 0, 4, 301 })
{
    try
    {
        (custom with { PasswordSeconds = invalid }).Validate();
        throw new InvalidOperationException("invalid password duration accepted");
    }
    catch (InvalidDataException) { }
}

Settings Budget(int minutes) => (multi with
{
    Scenarios = [weekend with { DailyMinutes = minutes, Sessions = [new(1, 120), new(1, 0)] }]
}).WithActiveSessions();
var daily = Budget(90);
Expect(daily.StartsNewPlan(multi) && !Budget(100).StartsNewPlan(daily), "only mode changes reset today's budget");
Expect(daily.Sessions.Length == 0 && daily.GetScenarios()[0].Sessions.Length == 2,
    "daily limits preserve the original schedule without applying it");
foreach (int invalid in new[] { -1, 0, 1441 })
{
    try
    {
        Budget(invalid);
        throw new InvalidOperationException("invalid daily budget accepted");
    }
    catch (InvalidDataException) { }
}
Usage? progress = null;
for (int i = 0; i < 1800; ++i)
    progress = Policy.Evaluate(daily, progress, start.AddSeconds(i), zone, true).Usage;
Expect(progress?.UsedSeconds == 1800, "30 minutes of a daily budget");
progress = JsonSerializer.Deserialize<Usage>(JsonSerializer.Serialize(progress));
daily = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(daily))!.WithActiveSessions();
Expect(daily.GetDailyMinutes() == 90 && Policy.Evaluate(daily, progress, start.AddHours(3), zone, false).Usage == progress,
    "pause, parent time and restarts preserve the balance");
var window = daily with { QuietHours = [new(DayOfWeek.Monday, 780, 840)] };
var duringQuiet = Policy.Evaluate(window, progress, start.AddHours(3), zone, true);
Expect(duringQuiet.Restriction == AccessRestriction.QuietHours && duringQuiet.Usage == progress, "quiet hours pause the budget");
Expect(Policy.Evaluate(daily with { DailyShutdownMinute = 780 }, progress, start.AddHours(3), zone, true)
    is { Allowed: false, ForceShutdown: true }, "daily shutdown applies to the budget");
for (int i = 0; i < 3600; ++i)
{
    var part = Policy.Evaluate(daily, progress, start.AddHours(4).AddSeconds(i), zone, true);
    Expect(part.Allowed, "spend the remaining hour whenever desired");
    progress = part.Usage;
}
Expect(Policy.Evaluate(daily, progress, start.AddHours(5), zone, true) is
    { Allowed: false, Restriction: AccessRestriction.DayComplete, Usage.UsedSeconds: 5400 }, "stop at 90 minutes");
Expect(Policy.Evaluate(Budget(91), progress, start.AddHours(6), zone, true).Usage.UsedSeconds == 5401,
    "adding a minute does not reset spent time");
Expect(!Policy.Evaluate(Budget(60), progress, start.AddHours(6), zone, true).Allowed, "shorter budget enforced");
Expect(Policy.Evaluate(daily, progress, start.AddHours(14), zone, true) is
    { Allowed: true, Usage.UsedSeconds: 1 }, "fresh budget at local midnight");

Expect(legacy.AutoPause && legacy.AutoUpdate && legacy.Warnings, "upgraded profiles get the new options");
var weekly = (daily with
{
    Scenarios = [daily.GetScenarios()[0] with { WeekMinutes = [90, 90, 90, 90, 0, 180, 120] }]
}).WithActiveSessions();
var weekCopy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(weekly))!.WithActiveSessions();
Expect(weekCopy.GetDailyMinutes(DayOfWeek.Monday) == 90 && weekCopy.GetDailyMinutes(DayOfWeek.Saturday) == 180
    && weekCopy.GetDailyMinutes(DayOfWeek.Sunday) == 120, "weekdays round-trip in Monday-first order");
Expect(!Policy.Evaluate(weekly, null, start.AddDays(4), zone, true).Allowed, "zero-minute Friday");
Expect(Policy.Evaluate(weekly, progress! with { Day = DateOnly.FromDateTime(start.AddDays(5).Date) },
    start.AddDays(5), zone, true).Allowed, "longer Saturday");
foreach (int bonus in new[] { 15, 30, 60 })
{
    var extra = Policy.ChangeToday(weekly, progress, start.AddHours(6), zone, bonus);
    Expect(Policy.Minutes(weekly, extra, DayOfWeek.Monday) == 90 + bonus &&
        Policy.Evaluate(weekly, extra, start.AddHours(6), zone, true).Allowed, "extend a completed day");
    Expect(Policy.Evaluate(weekly, extra, start.AddDays(1), zone, false).Usage.BonusMinutes == 0,
        "extra time expires at midnight");
    Expect(Policy.ChangeToday(weekly, extra, start.AddHours(6), zone, 0) is
        { UsedSeconds: 0, Session: 0, BonusMinutes: 0, FinishedAt: null }, "manual reset clears the extra time");
}
var schedule = new Settings([new(1, 10), new(1, 0)], [], Guid.Empty);
var finished = new Usage(DateOnly.FromDateTime(start.Date), Guid.Empty, 0, 60, start);
var extended = Policy.ChangeToday(schedule, finished, start, zone, 15);
Expect(Policy.Evaluate(schedule, extended, start, zone, true) is
    { Allowed: true, Usage.UsedSeconds: 61, Usage.BonusMinutes: 15 }, "add time during a break");
var extendedEnd = extended with { UsedSeconds = 960, FinishedAt = start.AddMinutes(15) };
Expect(Policy.Evaluate(schedule, extendedEnd, start.AddMinutes(26), zone, true).Usage is
    { Session: 1, BonusMinutes: 0, UsedSeconds: 1 }, "bonus doesn't repeat across sessions");
Expect(!Policy.Evaluate(window, Policy.ChangeToday(window, progress, start.AddHours(3), zone, 15),
    start.AddHours(3), zone, true).Allowed, "bonus does not bypass quiet hours");

var guarded = new ScheduleClock();
Expect(guarded.Read(0, start.AddYears(-20), start) == start, "BIOS reset keeps last checkpoint");
Expect(guarded.Read(60000, start.AddDays(5), null) == start.AddMinutes(1), "moving Windows forward is ignored");
Expect(guarded.Read(90000, start.AddDays(-5), null) == start.AddSeconds(90), "moving Windows backward is ignored");
guarded.Synchronize(start.AddHours(5), 90000);
Expect(guarded.Read(91000, start, null) == start.AddHours(5).AddSeconds(1), "Internet time restores elapsed offline time");
Expect(ScheduleClock.Consensus([null, start, start.AddDays(1)]) == null, "reject a lone or conflicting time");
Expect(ScheduleClock.Consensus([start.AddDays(-1), start, start.AddSeconds(2)]) == start.AddSeconds(2),
    "two agreeing sources outvote an outlier");
Expect(Reminders.SecondsLeft(window, start.AddHours(3).AddMinutes(-5), zone, 600) == 300, "quiet hours warning");
Expect(Reminders.SecondsLeft(weekly with { DailyShutdownMinute = 615 }, start, zone, null) == 900,
    "daily shutdown warning without a running timer");
Expect(Reminders.SecondsLeft(weekly with { Warnings = false }, start, zone, 60) == null, "warnings can be disabled");
foreach (int threshold in new[] { 15, 5, 1 })
{
    int seconds = threshold * 60;
    Expect(Reminders.Crossed(seconds + 1, seconds - 1) == threshold &&
        Reminders.Crossed(seconds, seconds) == null && Reminders.Crossed(seconds, seconds - 1) == null,
        "warning fires once even if a refresh is skipped");
}

var mode = new AccessMode();
mode.UpdateSession(1);
mode.DashboardReady(1);
Expect(mode.SecondsBeforeShutdown(true, 0) is null, "normal child access");
Expect(mode.SecondsBeforeShutdown(false, 1000, 73) == 73, "configured time when child access ends");
Expect(mode.SecondsBeforeShutdown(false, 73999, 73) == 1, "allow the entire last second");
Expect(mode.SecondsBeforeShutdown(false, 74000, 73) == 0, "enforce at the deadline");
mode.UseParentMode();
Expect(mode.IsParent && mode.SecondsBeforeShutdown(false, 75000) is null, "parent can work during a break");
mode.UpdateSession(2);
Expect(!mode.IsParent, "new Windows sign-in starts in child mode");
Expect(mode.SecondsBeforeShutdown(false, 0) == 30, "blocked sign-in prepares the password prompt");
mode.DashboardReady(1);
Expect(mode.SecondsBeforeShutdown(false, 9000) == 30, "another session cannot start the timer");
mode.DashboardReady(2);
Expect(mode.SecondsBeforeShutdown(false, 12000) == 30, "slow dashboard startup preserves time to type");
mode.UpdateSession(null);
mode.UpdateSession(3);
mode.DashboardReady(3);
Expect(mode.SecondsBeforeShutdown(false, 17000) == 25, "signing out does not reset a countdown");
mode.UseChildMode();
Expect(mode.SecondsBeforeShutdown(false, 22000) == 20, "repeated child requests do not reset a countdown");
Expect(mode.SecondsBeforeShutdown(false, 42000) == 0, "blocked sign-in cannot use more time");
mode.UseParentMode();
mode.UseChildMode();
Expect(!mode.IsParent && mode.SecondsBeforeShutdown(false, 43000) == 30, "return to child mode");
Expect(mode.SecondsBeforeShutdown(true, 44000) is null, "break ending cancels shutdown");
Expect(mode.SecondsBeforeShutdown(false, 45000, 5) == 5, "a later restriction has its own countdown");
mode.UseParentMode();
Expect(mode.SecondsBeforeShutdown(false, 50000, 5) is null, "correct password cancels shutdown");

var missingUi = new AccessMode();
missingUi.UpdateSession(1);
Expect(missingUi.SecondsBeforeShutdown(false, 0, 5) == 5, "startup grace begins");
missingUi.UpdateSession(null);
missingUi.UpdateSession(2);
Expect(missingUi.SecondsBeforeShutdown(false, (AccessMode.StartupWaitSeconds + 5) * 1000, 5) == 0,
    "missing dashboard and re-login cannot postpone enforcement indefinitely");

string password = "parent password for test";
var firstPassword = ParentPassword.Create(password);
var secondPassword = ParentPassword.Create(password);
Expect(firstPassword.Matches(password) && !firstPassword.Matches("different password"),
    "parent password validation");
Expect(!firstPassword.Salt.SequenceEqual(secondPassword.Salt)
    && !firstPassword.Hash.SequenceEqual(secondPassword.Hash), "passwords use separate random salts");
Expect(!ParentPassword.ValidLength("123") && !ParentPassword.ValidLength("") &&
    !ParentPassword.ValidLength(new string('x', 129)), "reject invalid password lengths");
var pin = ParentPassword.Create("0123");
Expect(pin.Matches("0123") && !pin.Matches("0124") && !pin.Matches(null), "four-character password");
Expect(ParentPassword.ValidLength("abcd") && ParentPassword.ValidLength(new string('x', 128)),
    "four to 128 characters including existing passwords");
var failed = Attempts.Empty.Failed(start);
Expect(failed.RetryAt == start.AddSeconds(2) && failed.Failed(start).RetryAt == start.AddSeconds(4),
    "failed password attempts have increasing cooldowns");
Expect(JsonSerializer.Deserialize<Attempts>(JsonSerializer.Serialize(failed)) == failed,
    "password retry limit persists after restart");
Console.WriteLine("Time policy, same-account modes, password validation and retry checks passed.");

static void Expect(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException(description);
}
