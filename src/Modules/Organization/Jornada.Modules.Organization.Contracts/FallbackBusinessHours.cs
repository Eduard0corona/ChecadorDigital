using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The value of <c>Approval.fallback_business_hours</c> (03 §12.3; RN-203 "Calendario de quien espera", S-18; BLK-F2-004 part 4j-2): the week of business
/// hours that counts the time of an approver without hours of their own. Local times, with no zone: the caller places them in the zone that applies (the
/// zone of the approver that day, or <c>Tenant.DefaultTimeZone</c>) and takes away the holidays that apply. A value of the company, never personal data.
/// </summary>
/// <param name="Days">The days of the week it covers, each once.</param>
/// <param name="Start">When the hours start each day it covers.</param>
/// <param name="End">When they end, later the same day.</param>
/// <param name="Breaks">The breaks that do not count that the value declares, in order, inside the hours and without overlapping; none by default.</param>
/// <param name="ValueId">The <c>org.PolicyValue</c> that sets it (06 ENT-PolicyValue), or null when the default of 03 §12.3 applies.</param>
public sealed record FallbackBusinessHours(
    IReadOnlyList<IsoDayOfWeek> Days, LocalTime Start, LocalTime End, IReadOnlyList<FallbackBreak> Breaks, Guid? ValueId = null);

/// <summary>A break that does not count, declared in <see cref="FallbackBusinessHours.Breaks"/>.</summary>
/// <param name="Start">When it starts.</param>
/// <param name="End">When it ends, later the same day.</param>
public readonly record struct FallbackBreak(LocalTime Start, LocalTime End);

/// <summary>
/// How <c>Approval.fallback_business_hours</c> is resolved for whoever a step waits for (03 §12.3 and RN-203; <c>SUPUESTO</c> of the review of PR #497,
/// comment 5025892373; BLK-F2-004 part 4j-2): for an approver who is a person with an employee record, by RN-220 at the levels where that approver is on
/// the date, never the worker of the subject; for HR of the scope as a group or an approver without a record, only the value of the level <c>Tenant</c>,
/// so the calendar is the same for the same group whatever the employer or the work site of the requester (<c>PA-F2-004-49</c>). Read only, in the tenant
/// of the scope (row-level security and the tenant filter of EF).
/// </summary>
public interface IFallbackBusinessHours
{
    /// <summary>
    /// The value for <paramref name="approver"/> on <paramref name="day"/> (RN-220, RN-222): at the levels where they are placed that date (the employer of
    /// their labour relation, the work site of their adscription, their teams and groups, themself), or the default of 03 §12.3. Null when they are not
    /// placed that date (no relation or no adscription in force, or an id that is not a worker of the tenant).
    /// </summary>
    /// <param name="approver">The approver, a worker of the tenant.</param>
    /// <param name="day">The date, in the zone of the approver.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<FallbackBusinessHours?> GetForApproverAsync(EmployeeId approver, LocalDate day, CancellationToken cancellationToken);

    /// <summary>The value of the level <c>Tenant</c> in force on <paramref name="day"/>, or the default of 03 §12.3 when the tenant does not set it.</summary>
    /// <param name="day">The date, in the zone of the tenant.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<FallbackBusinessHours> GetOfTenantAsync(LocalDate day, CancellationToken cancellationToken);
}
