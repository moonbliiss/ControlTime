using System.Diagnostics;
using System.IO.Pipes;
using System.ServiceProcess;
using System.Text.Json;

namespace ControlTime;

internal sealed class ControlService : ServiceBase
{
    public const string Name = "ControlTime";
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly object sync = new();
    private readonly AccessMode mode = new();
    private readonly HashSet<int> locked = [];
    private CancellationTokenSource? cancellation;
    private Task? worker;
    private Task? listener;
    private Task? timeSync;
    private readonly ScheduleClock scheduleClock = new();
    private long idleUntil;
    private long lastSync = -1;
    private string? lastError;
    private bool shutdownRequested;
    private bool configured;
    private Settings? settingsForEditing;
    private int? activeSession;
    private Status status = new(false, false, false, "Служба ControlTime запускается.");

    public ControlService()
    {
        ServiceName = Name;
        CanHandleSessionChangeEvent = true;
        AutoLog = true;
    }

    protected override void OnStart(string[] args)
    {
        cancellation = new CancellationTokenSource();
        worker = Task.Run(() => Run(cancellation.Token));
        listener = Task.Run(() => OpenChannel(cancellation.Token));
        timeSync = Task.Run(() => SyncTime(cancellation.Token));
    }

    protected override void OnStop()
    {
        cancellation?.Cancel();
        worker?.GetAwaiter().GetResult();
        listener?.GetAwaiter().GetResult();
        timeSync?.GetAwaiter().GetResult();
        cancellation?.Dispose();
    }

    protected override void OnSessionChange(SessionChangeDescription change)
    {
        lock (sync)
        {
            if (change.Reason == SessionChangeReason.SessionLock)
                locked.Add(change.SessionId);
            if (change.Reason is SessionChangeReason.SessionUnlock or SessionChangeReason.SessionLogon
                or SessionChangeReason.SessionLogoff)
                locked.Remove(change.SessionId);

            if (activeSession == change.SessionId && (change.Reason is SessionChangeReason.SessionLogon
                or SessionChangeReason.SessionLogoff))
                UpdateSession(null);
        }
    }

    private async Task SyncTime(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var sample = await InternetTime.Read(token);
                if (sample.HasValue)
                {
                    lock (sync)
                    {
                        lastSync = clock.ElapsedMilliseconds;
                        scheduleClock.Synchronize(sample.Value, lastSync);
                    }
                }
                await Task.Delay(TimeSpan.FromMinutes(sample.HasValue ? 60 : 5), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private DateTimeOffset Now(Usage? usage) =>
        scheduleClock.Read(clock.ElapsedMilliseconds, DateTimeOffset.UtcNow, usage?.LastUtc);

    private async Task Run(CancellationToken token)
    {
        long nextTick = clock.ElapsedMilliseconds;
        try
        {
            do
            {
                lock (sync)
                {
                    try
                    {
                        Check();
                        lastError = null;
                    }
                    catch (Exception error)
                    {
                        Report(error);
                        int? remaining = configured
                            ? mode.SecondsBeforeShutdown(false, clock.ElapsedMilliseconds,
                                settingsForEditing?.PasswordSeconds ?? Settings.DefaultPasswordSeconds)
                            : null;
                        bool shutDown = settingsForEditing?.ShutDownOnLimit ?? true;
                        string action = shutDown ? "Выключение" : "Выход из Windows";
                        string message = remaining is int seconds
                            ? $"Не удалось проверить лимит. {action} через {seconds} с."
                            : "Ошибка проверки ограничений ControlTime.";
                        status = new(configured, mode.IsParent, remaining is not null,
                            message + " " + error.Message, settingsForEditing);
                        if (remaining == 0 && activeSession is int sessionId && !shutdownRequested)
                            Enforce(sessionId, shutDown);
                    }
                }
                nextTick = Math.Max(nextTick + 1000, clock.ElapsedMilliseconds);
                await Task.Delay((int)Math.Max(0, nextTick - clock.ElapsedMilliseconds), token);
            } while (!token.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private async Task OpenChannel(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var pipe = ServiceChannel.Listen();
                    await Listen(pipe, token).ConfigureAwait(false);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    lock (sync)
                        Report(error);
                    await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private async Task Listen(NamedPipeServerStream pipe, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
            try
            {
                int session = ServiceChannel.ClientSession(pipe);
                Request request;
                using (var receive = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    receive.CancelAfter(TimeSpan.FromSeconds(5));
                    request = await ServiceChannel.Read<Request>(pipe, receive.Token).ConfigureAwait(false);
                }

                if (request.Idle && !ServiceChannel.InstalledDashboard(pipe))
                    request = request with { Idle = false };
                // Password verification and durable writes must not consume the reply timeout.
                Status response;
                lock (sync)
                {
                    try
                    {
                        response = Respond(session, request);
                    }
                    catch (Exception error)
                    {
                        Report(error);
                        string message = error switch
                        {
                            UnauthorizedAccessException => "Службе не хватает прав для доступа к настройкам.",
                            IOException => "Не удалось прочитать или записать настройки. Проверьте свободное место на диске.",
                            System.Security.Cryptography.CryptographicException => "Не удалось проверить пароль средствами Windows.",
                            JsonException => "Не удалось прочитать файл настроек ControlTime.",
                            _ => "Ошибка обработки запроса ControlTime."
                        };
                        response = status with { Error = $"{message} Код 0x{error.HResult:X8}." };
                    }
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await ServiceChannel.Write(pipe, response, timeout.Token).ConfigureAwait(false);

                // Disconnect discards unread bytes. The client closes its end after reading the reply.
                await pipe.ReadAsync(new byte[1], 0, 1, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or JsonException)
            {
                // A client disconnected, stalled or sent an invalid request.
            }
            catch (Exception error)
            {
                lock (sync)
                    Report(error);
            }
            finally
            {
                pipe.Disconnect();
            }
        }
    }

    private Status Respond(int session, Request request)
    {
        if (session != activeSession && session != Sessions.ActiveConsole)
            return status with { Error = "Откройте ControlTime на экране ноутбука." };

        if (request.Command == "dashboard")
        {
            mode.DashboardReady(session);
            if (session == activeSession)
                idleUntil = request.Idle ? clock.ElapsedMilliseconds + 2000 : 0;
            return status;
        }
        if (request.Command == "status")
            return status;
        if ((request.Command != "save" && session != activeSession) || locked.Contains(session))
            return status with { Error = "Сеанс Windows ещё не готов. Повторите попытку." };

        if (request.Command == "child")
        {
            if (mode.IsParent)
            {
                mode.UseChildMode();
                return status = status with { ParentMode = false, Message = "Детский режим" };
            }
            return status;
        }

        if (request.Command is not ("parent" or "save" or "bonus" or "reset" or "password"))
            return status with { Error = "Неизвестная команда ControlTime." };

        var profile = Storage.ReadProfile();
        if (profile is null)
            return status with { Error = "Сначала задайте родительский пароль." };

        var now = Now(Storage.ReadUsage());
        var attempts = Storage.ReadAttempts();
        if (attempts.RetryAt > now.AddSeconds(32))
            Storage.Save(attempts = attempts with { RetryAt = now.AddSeconds(32) });
        if (now < attempts.RetryAt)
        {
            int wait = (int)Math.Ceiling((attempts.RetryAt - now).TotalSeconds);
            return status with { Error = $"Повторите попытку через {wait} с." };
        }

        if (!profile.Password.Matches(request.Password))
        {
            Storage.Save(attempts.Failed(Now(null)));
            return status with { Error = "Неверный родительский пароль." };
        }

        if (attempts != Attempts.Empty)
            Storage.Save(Attempts.Empty);

        if (request.Command == "parent")
        {
            mode.UseParentMode();
            return status = status with { ParentMode = true, Blocked = false, Message = "Родительский режим" };
        }

        if (request.Command == "password")
        {
            if (request.NewPassword is not { } replacement || !ParentPassword.ValidLength(replacement))
                return status with { Error = "Новый пароль должен содержать от 4 до 128 символов." };
            Storage.Save(profile with { Password = ParentPassword.Create(replacement) });
            return status;
        }

        if (request.Command is "bonus" or "reset")
        {
            var plan = profile.Settings.WithActiveSessions();
            var usage = Storage.ReadUsage();
            var timestamp = Now(usage);
            if (request.Command == "bonus" && request.ExtraMinutes == 0)
                return status with { Error = "Выберите 15, 30 или 60 минут." };
            try
            {
                var adjusted = Policy.ChangeToday(plan, usage, timestamp, plan.GetTimeZone(),
                    request.Command == "reset" ? 0 : request.ExtraMinutes);
                Storage.Save(adjusted with { LastUtc = timestamp });
            }
            catch (InvalidDataException error)
            {
                return status with { Error = error.Message };
            }
            Check(countSecond: false);
            return status;
        }

        if (request.Settings is not { } settings)
            return status with { Error = "Отсутствует расписание." };
        try
        {
            settings = settings.WithActiveSessions();
            _ = settings.GetTimeZone();
        }
        catch (Exception error) when (error is InvalidDataException or TimeZoneNotFoundException)
        {
            return status with { Error = error.Message };
        }

        bool switchedScenario = settings.StartsNewPlan(profile.Settings);
        Guid revision = request.ResetToday || switchedScenario ? Guid.NewGuid() : profile.Settings.ResetRequest;
        settings = settings with { ResetRequest = revision };
        Storage.Save(profile with { Settings = settings });
        settingsForEditing = settings;
        bool changedTimeline = switchedScenario || request.ResetToday ||
            status.Settings is not { } previous || previous.GetDailyMinutes() != settings.GetDailyMinutes() ||
            !previous.Sessions.SequenceEqual(settings.Sessions);
        return status = status with { Settings = settings, Timer = changedTimeline ? null : status.Timer };
    }

    private void Report(Exception error)
    {
        string description = error.GetType().Name + ": " + error.Message;
        if (description == lastError)
            return;
        lastError = description;
        try
        {
            EventLog.WriteEntry(description, EventLogEntryType.Error);
        }
        catch (Exception)
        {
            // Event logging cannot interrupt enforcement.
        }
    }

    private void UpdateSession(int? session)
    {
        if (activeSession == session)
            return;
        activeSession = session;
        idleUntil = 0;
        mode.UpdateSession(session);
        shutdownRequested = false;
    }

    private void Check(bool countSecond = true)
    {
        var profile = Storage.ReadProfile();
        if (profile is null)
        {
            if (configured)
                throw new InvalidDataException("Профиль ControlTime отсутствует.");

            status = new(false, false, false, "Задайте отдельный пароль родителя.");
            return;
        }

        configured = true;
        var settings = profile.Settings.WithActiveSessions();
        var zone = settings.GetTimeZone();
        settingsForEditing = settings;

        var sessions = Sessions.List();
        int console = Sessions.ActiveConsole;
        var current = sessions.Find(session => session.Id == console && session.Active);
        UpdateSession(current?.Id);
        bool ready = activeSession is int sessionId && !locked.Contains(sessionId);
        var usage = Storage.ReadUsage();
        var now = Now(usage);
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var today = DateOnly.FromDateTime(local);
        // Repair a future date inherited from an incorrect clock without awarding a new quota.
        var prior = usage;
        if (scheduleClock.Synchronized && usage != null && usage.Day > today)
            usage = usage with { Day = today, FinishedAt = usage.FinishedAt > now ? now : usage.FinishedAt };
        bool idle = settings.AutoPause && ready && !mode.IsParent && clock.ElapsedMilliseconds < idleUntil;
        var decision = Policy.Evaluate(settings, usage, now, zone,
            countSecond && ready && !idle && !mode.IsParent);
        if (decision.Usage != prior || prior?.LastUtc is not { } last || Math.Abs((now - last).TotalSeconds) >= 15)
            Storage.Save(decision.Usage with { LastUtc = now });

        int? remaining = mode.SecondsBeforeShutdown(decision.Allowed, clock.ElapsedMilliseconds, settings.PasswordSeconds);
        bool shutDown = settings.ShutDownOnLimit || decision.ForceShutdown;
        var timer = GetTimer(settings, decision, now, remaining, shutDown, local.DayOfWeek);
        bool online = lastSync >= 0 && clock.ElapsedMilliseconds - lastSync < 65 * 60 * 1000;
        string timeSource = online ? "Сверено по интернету" : "Автономный отсчёт";
        status = new(true, mode.IsParent, remaining is not null,
            Describe(settings, decision, remaining, shutDown, timer), settings, Timer: timer,
            ClockText: $"{local:dd.MM.yyyy  HH:mm:ss}  ·  {timeSource}",
            Idle: idle && decision.Allowed && timer.DurationSeconds > 0,
            WarningSeconds: ready && decision.Allowed && !mode.IsParent && !idle
                ? Reminders.SecondsLeft(settings, now, zone, timer.DurationSeconds > 0 ? timer.SecondsLeft : null)
                : null);
        if (remaining is null)
            shutdownRequested = false;
        if (remaining != 0 || shutdownRequested || current is null)
            return;

        Enforce(current.Id, shutDown);
    }

    private void Enforce(int sessionId, bool shutDown)
    {
        try
        {
            if (!shutDown || Sessions.List().Any(other => other.Id != sessionId))
                Sessions.LogOff(sessionId);
            else
                Sessions.ShutDown();
            shutdownRequested = true;
        }
        catch (Exception error)
        {
            Report(error);
        }
    }

    private static ScheduleTimer GetTimer(Settings settings, Decision decision, DateTimeOffset now,
        int? enforcementSeconds, bool shutDown, DayOfWeek day)
    {
        int index = decision.Usage.Session;
        var session = index < settings.Sessions.Length ? settings.Sessions[index] : null;
        int duration = (Policy.Minutes(settings, decision.Usage, day) ?? 0) * 60;
        int secondsLeft = Math.Max(0, Math.Min(duration - decision.Usage.UsedSeconds, duration));
        if (decision.Restriction == AccessRestriction.Break && session is not null &&
            decision.Usage.FinishedAt is { } finished)
        {
            duration = session.BreakMinutes * 60;
            int remaining = (int)Math.Ceiling((finished.AddMinutes(session.BreakMinutes) - now).TotalSeconds);
            secondsLeft = Math.Max(0, Math.Min(remaining, duration));
        }
        return new(decision.Restriction, index, secondsLeft, duration, enforcementSeconds, shutDown, decision.Usage.BonusMinutes);
    }

    private string Describe(Settings settings, Decision decision, int? remaining, bool shutDown, ScheduleTimer timer)
    {
        if (mode.IsParent)
            return "Родительский режим включён. Детское время не расходуется.";
        if (remaining is int seconds)
            return $"{decision.Reason} {(shutDown ? "Выключение" : "Выход из Windows")} через {seconds} с.";
        if (!decision.Allowed)
            return decision.Reason;

        var name = settings.GetScenarios().Single(s => s.Id == settings.GetActiveScenarioId()).Name;
        if (settings.GetDailyMinutes().HasValue)
        {
            var balance = TimeSpan.FromSeconds(timer.SecondsLeft);
            return $"Дневной лимит · {name}. Осталось {(int)balance.TotalHours:00}:{balance.Minutes:00}:{balance.Seconds:00}.";
        }
        if (settings.Sessions.Length == 0)
            return $"Детский режим · {name}. Лимита занятий нет.";

        var usage = decision.Usage;
        var left = TimeSpan.FromSeconds(timer.SecondsLeft);
        return $"Детский режим · {name}. Занятие {usage.Session + 1} из {settings.Sessions.Length}. Осталось {(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}.";
    }
}
