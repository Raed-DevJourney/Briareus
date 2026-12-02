namespace Briareus.Tools.NetworkMonitor;

/// <summary>Evaluates one-time and fixed-offset daily maintenance windows.</summary>
internal static class NetworkMaintenanceSchedule
{
    /// <summary>Checks whether the maintenance window contains the supplied instant.</summary>
    internal static bool IsActive(MaintenanceWindow window, DateTimeOffset now)
    {
        var elapsed = now - window.StartsAt;
        if (elapsed < TimeSpan.Zero)
        {
            return false;
        }

        var activeTicks = window.RepeatDaily ? elapsed.Ticks % TimeSpan.TicksPerDay : elapsed.Ticks;
        return activeTicks < (window.EndsAt - window.StartsAt).Ticks;
    }

    /// <summary>Checks for maintenance inside a half-open coverage interval.</summary>
    internal static bool Overlaps(MaintenanceWindow window, DateTimeOffset from, DateTimeOffset until)
    {
        if (from >= until || window.StartsAt >= until)
        {
            return false;
        }

        if (!window.RepeatDaily)
        {
            return window.EndsAt > from;
        }

        var first = from >= window.StartsAt ? from : window.StartsAt;
        if (IsActive(window, first))
        {
            return true;
        }

        var elapsed = (first - window.StartsAt).Ticks % TimeSpan.TicksPerDay;
        return (until - first).Ticks > TimeSpan.TicksPerDay - elapsed;
    }
}
