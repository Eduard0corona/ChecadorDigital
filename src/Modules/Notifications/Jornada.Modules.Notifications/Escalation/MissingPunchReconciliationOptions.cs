using Jornada.Modules.Attendance.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>
/// The switch and the limits of the reconciliation of the notices of escalated missing punches in this deployment (section
/// <c>Notifications:MissingPunchReconciliation</c>; RN-025 "Conciliación", D59; 05 §9.2 <c>MissingPunchNoticeReconciliationJob</c>; BLK-F1-021 part 21g-2).
/// A setting of the platform, not a policy of the tenant: off, the job is not scheduled and a run already enqueued reads and writes nothing.
/// </summary>
/// <remarks>
/// <para>
/// Off by default, in every environment, like the escalation it reconciles (<c>Attendance:MissingPunchEscalation</c>). D59 asks only that they are turned
/// on after <c>Jornada.DbMigrator</c> ran again once no instance of the previous version runs (it repeats the backfill of the occurrences, 17d-3a). The
/// order between the two switches is the one of the note of BLK-F1-021 ("Cómo se enciende"): this one first
/// (<c>Notifications__MissingPunchReconciliation__Enabled=true</c> in the App Settings of the worker) and then the one of the escalation, or both in the same
/// restart, so there are never escalations without a reconciliation. The first run of each tenant fixes its cutoff then.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a setting of the environment (App Settings, 05 §18.5), as the e-mail of the notifications (<c>Notifications:Email</c>, D58), not a flag of
/// <c>plat.FeatureFlag</c> (05 §18.1), which does not exist yet. It is no secret, so it never goes to Key Vault. Only the worker reads it.
/// </para>
/// </remarks>
internal sealed class MissingPunchReconciliationOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Notifications:MissingPunchReconciliation";

    /// <summary>The shortest margin.</summary>
    public static readonly TimeSpan MinMargin = TimeSpan.FromMinutes(1);

    /// <summary>The longest margin.</summary>
    public static readonly TimeSpan MaxMargin = TimeSpan.FromHours(24);

    /// <summary>The most pages of a part, or notices retried, in one run.</summary>
    public const int MaxPagesPerRun = 1000;

    /// <summary>The most notices retried in one run.</summary>
    public const int MaxRetriesPerRun = 10_000;

    /// <summary>Whether the reconciliation runs (RN-025). Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// How far behind now the periodic part reads (RN-025: <c>[max(checkpoint, cutoff − margin), now − margin)</c>), and how far before the cutoff it starts.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (<c>PA-021-32</c>): 15 minutes. The margin must be longer than the longest transaction that escalates an occurrence, whose
    /// <c>EscalatedAtUtc</c> is taken at its start and is visible only at its commit, plus the skew between the clocks of the instances. That transaction
    /// (<c>EscalateMissingPunchHandler</c>, one per occurrence) runs five commands at most, each under the timeout of 30 seconds of SqlClient (none is
    /// overridden): 2.5 minutes in the worst case that does not fail, plus the skew of the clocks of App Service (seconds). 15 minutes leave a factor of five.
    /// An occurrence committed later than that (a stalled instance) is not lost: the backup reads it.
    /// </remarks>
    public TimeSpan Margin { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The occurrences of one page (1 to <see cref="EscalatedOccurrencePage.MaxLimit"/>): one transaction each.</summary>
    public int PageSize { get; set; } = 100;

    /// <summary>The most pages of the periodic part in one run; the next run goes on from its checkpoint.</summary>
    public int PeriodicPagesPerRun { get; set; } = 10;

    /// <summary>The most pages of the backup in one run; the next run goes on from its checkpoint.</summary>
    public int BackupPagesPerRun { get; set; } = 10;

    /// <summary>The most notices <c>Pending</c> or <c>Unroutable</c> retried in one run, oldest attempt first.</summary>
    public int RetriesPerRun { get; set; } = 100;

    /// <summary><see cref="Margin"/> as a duration.</summary>
    public Duration MarginDuration => Duration.FromTimeSpan(Margin);
}

/// <summary>
/// Reads <see cref="MissingPunchReconciliationOptions"/> from <see cref="MissingPunchReconciliationOptions.Section"/> of the configuration of the host. A
/// container without configuration (a composition of the tests) keeps the defaults: off.
/// </summary>
/// <param name="configuration">The configuration of the host; null when the container has none.</param>
internal sealed class MissingPunchReconciliationOptionsSetup(IConfiguration? configuration = null) : IConfigureOptions<MissingPunchReconciliationOptions>
{
    /// <inheritdoc />
    public void Configure(MissingPunchReconciliationOptions options) => configuration?.GetSection(MissingPunchReconciliationOptions.Section).Bind(options);
}

/// <summary>
/// Validates <see cref="MissingPunchReconciliationOptions"/> when the worker starts, on or off (a setting that is wrong while off would fail the day it is
/// turned on). Each message names the setting and its range, never the value.
/// </summary>
internal sealed class MissingPunchReconciliationOptionsValidator : IValidateOptions<MissingPunchReconciliationOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, MissingPunchReconciliationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        const string section = MissingPunchReconciliationOptions.Section;
        var failures = new List<string>();
        if (options.Margin < MissingPunchReconciliationOptions.MinMargin || options.Margin > MissingPunchReconciliationOptions.MaxMargin)
        {
            failures.Add($"{section}:Margin must be from {MissingPunchReconciliationOptions.MinMargin:c} to {MissingPunchReconciliationOptions.MaxMargin:c}.");
        }

        if (options.PageSize is < 1 or > EscalatedOccurrencePage.MaxLimit)
        {
            failures.Add($"{section}:PageSize must be from 1 to {EscalatedOccurrencePage.MaxLimit}.");
        }

        if (options.PeriodicPagesPerRun is < 1 or > MissingPunchReconciliationOptions.MaxPagesPerRun)
        {
            failures.Add($"{section}:PeriodicPagesPerRun must be from 1 to {MissingPunchReconciliationOptions.MaxPagesPerRun}.");
        }

        if (options.BackupPagesPerRun is < 1 or > MissingPunchReconciliationOptions.MaxPagesPerRun)
        {
            failures.Add($"{section}:BackupPagesPerRun must be from 1 to {MissingPunchReconciliationOptions.MaxPagesPerRun}.");
        }

        if (options.RetriesPerRun is < 1 or > MissingPunchReconciliationOptions.MaxRetriesPerRun)
        {
            failures.Add($"{section}:RetriesPerRun must be from 1 to {MissingPunchReconciliationOptions.MaxRetriesPerRun}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
