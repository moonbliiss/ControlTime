namespace ControlTime;

public sealed class AccessMode
{
    // Windows may delay launching applications registered in Run after sign-in.
    public const int StartupWaitSeconds = 20;
    private int? session;
    private bool dashboardReady;
    private long? latestStart;
    private long? deadline;
    public bool IsParent { get; private set; }

    public void UpdateSession(int? activeSession)
    {
        if (session == activeSession)
            return;

        session = activeSession;
        dashboardReady = false;
        if (IsParent)
            UseChildMode();
    }

    public void DashboardReady(int sessionId)
    {
        if (session == sessionId)
            dashboardReady = true;
    }

    public void UseParentMode()
    {
        IsParent = true;
        latestStart = deadline = null;
    }

    public void UseChildMode() => IsParent = false;

    public int? SecondsBeforeShutdown(bool childAllowed, long monotonicMilliseconds,
        int passwordSeconds = Settings.DefaultPasswordSeconds)
    {
        if (session is null || IsParent)
            return null;

        if (childAllowed)
        {
            latestStart = deadline = null;
            return null;
        }

        // Neither another poll nor switching sessions can extend a pending countdown.
        if (deadline is null)
        {
            latestStart ??= monotonicMilliseconds + StartupWaitSeconds * 1000L;
            if (!dashboardReady && monotonicMilliseconds < latestStart.Value)
                return passwordSeconds;

            deadline = Math.Min(monotonicMilliseconds, latestStart.Value) + passwordSeconds * 1000L;
        }
        long remaining = Math.Max(0, deadline.Value - monotonicMilliseconds);
        return (int)((remaining + 999) / 1000);
    }
}
