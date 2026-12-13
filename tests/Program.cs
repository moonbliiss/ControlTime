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
Expect(!ParentPassword.ValidLength("short"), "reject short password");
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
