namespace Jornada.Infrastructure.Jobs;

/// <summary>The queues of Hangfire (05 §9.2, ADR-012), in priority order: a worker takes from the first non-empty one.</summary>
public static class JornadaQueues
{
    /// <summary>Integrity (anchoring, verification): a failure is P1.</summary>
    public const string Critical = "critical";

    /// <summary>Most jobs.</summary>
    public const string Default = "default";

    /// <summary>Recalculation of workdays and aggregates.</summary>
    public const string Recalc = "recalc";

    /// <summary>Notifications and reminders.</summary>
    public const string Notifications = "notifications";

    /// <summary>Exports (limited concurrency, ADR-019).</summary>
    public const string Exports = "exports";

    /// <summary>Retention, cleanups, tzdb updates, billing.</summary>
    public const string Maintenance = "maintenance";

    /// <summary>Every queue, in priority order.</summary>
    public static IReadOnlyList<string> All { get; } = [Critical, Default, Recalc, Notifications, Exports, Maintenance];
}
