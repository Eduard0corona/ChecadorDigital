using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The switch of the escalation of the missing punches in this deployment (section <c>Attendance:MissingPunchEscalation</c>; RN-025, D59; 06 ENT-MissingPunch,
/// "despliegue con versiones mezcladas"; BLK-F1-017 part 17d-3b). A setting of the platform, not a policy of the tenant: off, <see cref="MissingPunchDetectionJob"/>
/// escalates nothing and publishes nothing, in every tenant.
/// </summary>
/// <remarks>
/// <para>
/// Off by default, in every environment. The code that adds <c>OccurrenceId</c> (17d-3a) and this one ship with it off, because the code of the previous
/// version does not know the column: while both run, a move of the old code leaves the new row without an occurrence and a reopening keeps the occurrence
/// that ended, so a notice could be duplicated or lost. An operator turns it on (<c>Attendance__MissingPunchEscalation__Enabled=true</c> in the App Settings
/// of the worker) only once no instance of the previous version runs and after running <c>Jornada.DbMigrator</c> again, which repeats the backfill over the
/// rows that code left without an occurrence. Then every open row escalates once, with the occurrence it has at that moment.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a setting of the environment (App Settings, 05 §18.5), as the e-mail of the notifications (<c>Notifications:Email</c>, D58), not a flag of
/// <c>plat.FeatureFlag</c> (05 §18.1), which does not exist yet. It is no secret, so it never goes to Key Vault. Only the worker reads it: the job runs there.
/// The reconciliation of Notifications (BLK-F1-021) brings its own switch.
/// </para>
/// </remarks>
internal sealed class MissingPunchEscalationOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Attendance:MissingPunchEscalation";

    /// <summary>Whether the missing punches escalate (RN-025). Off by default.</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Reads <see cref="MissingPunchEscalationOptions"/> from <see cref="MissingPunchEscalationOptions.Section"/> of the configuration of the host. A container
/// without configuration (a composition of the tests) keeps the default: off.
/// </summary>
/// <param name="configuration">The configuration of the host; null when the container has none.</param>
internal sealed class MissingPunchEscalationOptionsSetup(IConfiguration? configuration = null) : IConfigureOptions<MissingPunchEscalationOptions>
{
    /// <inheritdoc />
    public void Configure(MissingPunchEscalationOptions options) => configuration?.GetSection(MissingPunchEscalationOptions.Section).Bind(options);
}
