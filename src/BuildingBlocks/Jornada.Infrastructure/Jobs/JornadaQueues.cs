namespace Jornada.Infrastructure.Jobs;

/// <summary>
/// The queues of Hangfire (05 §9.2, ADR-012). They give no priority with <c>Hangfire.SqlServer</c>: it takes them in alphanumeric order and ignores the
/// order of the array (only Hangfire.Pro.Redis honors it). Isolation between queues comes from servers or a <c>WorkerCount</c> per queue (ADR-012 §2):
/// <see cref="Exports"/> has a server of its own with at most two workers (ADR-019, BLK-F1-029 part 29g-3), and so has <see cref="Imports"/> (07 §1.7: a
/// global budget of workers per instance, D57; BLK-F1-009 part 9f-2b); the others share one.
/// </summary>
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

    /// <summary>
    /// The validation and the confirmation of the CSV imports (05 §9.2: <c>ImportValidationJob</c>, <c>ImportCommitJob</c>), with a budget of workers of
    /// its own per instance so the imports never take capacity from the punches (07 §1.7, D57).
    /// </summary>
    public const string Imports = "imports";

    /// <summary>Retention, cleanups, tzdb updates, billing.</summary>
    public const string Maintenance = "maintenance";

    /// <summary>Every queue (the order is not a priority with SQL Server storage).</summary>
    public static IReadOnlyList<string> All { get; } = [Critical, Default, Recalc, Notifications, Exports, Imports, Maintenance];
}
