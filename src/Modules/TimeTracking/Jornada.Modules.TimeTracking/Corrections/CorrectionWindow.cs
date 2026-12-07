using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>The punch a correction corrects, with its value and its status in force (RN-162, 06 ENT-PunchView).</summary>
/// <param name="Id">The punch.</param>
/// <param name="EmployerId">The employer whose records hold it.</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force.</param>
/// <param name="Status">Its status in force (RN-180).</param>
/// <param name="OpenCorrectionId">The correction open on it, if any (RN-160).</param>
/// <param name="WorkdayDate">The workday the calculation assigned it (RN-004), once it has run.</param>
internal sealed record CorrectedPunch(Guid Id, Guid EmployerId, PunchType Type, Instant At, PunchStatus Status, Guid? OpenCorrectionId, LocalDate? WorkdayDate);

/// <summary>What a correction reads before it is simulated or saved.</summary>
/// <param name="Origin">The origin the person proposes it with (06 <c>Origin</c>).</param>
/// <param name="Punch">The punch it corrects; null for an <c>AddPunch</c>.</param>
/// <param name="EmployerId">The employer whose records the correction belongs to: of the punch, or of the worker at the proposed time.</param>
/// <param name="Zone">The reference zone of the workday: of the punch, or of the work site of the worker at the proposed time.</param>
/// <param name="InForce">The punches in force of the worker around the workday (RN-162), without the invalidated ones.</param>
/// <param name="OpenWorkdayMax"><c>Attendance.open_workday_max_hours</c> of the worker on the workday (RN-005).</param>
internal sealed record CorrectionWindowRead(
    CorrectionOrigin Origin, CorrectedPunch? Punch, Guid EmployerId, DateTimeZone Zone, IReadOnlyCollection<SimulatedPunch> InForce, Duration OpenWorkdayMax);

/// <summary>
/// The reads a correction needs before RN-160 judges its sequence (<c>POST /corrections/simulate</c> and <c>POST /corrections</c>): the reach of the person,
/// the punch it corrects, the day it touches and the punches in force around it.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> a correction is of one workday: the punch it corrects and the time it proposes fall, in the reference zone of the workday, on its date,
/// the day before or the day after (RN-004: an exit after midnight belongs to the workday before; an entry early enough, to the one after). Anything further
/// is another workday, and 400 on the field that falls outside. A correction that changes nothing (the time or the type in force, or the workday the
/// calculation already assigned the punch) is refused too: the worker would accept a change that is not one.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the punches the simulation replays are those in force of the worker from <c>open_workday_max_hours</c> before the earliest instant the
/// correction touches to twice that after the latest one. A workday that started earlier expires before that earliest instant (RN-005), so the sequence of
/// the workday is whole; after it, the punches that a change of type or time can move out of sequence.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the zone of an <c>AddPunch</c> is the one of the work site of the worker at the proposed time (<c>GetPunchContextAsync</c>, as a punch
/// of that time would have taken). Without a labour relation in force at that time there is no punch to add: 400 on <c>proposed.occurredAt</c>.
/// </para>
/// </remarks>
internal static class CorrectionWindow
{
    /// <summary>07 §1: a transition the machine of RN-180 does not allow (a correction of an invalidated punch).</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    public static async Task<Result<CorrectionWindowRead>> ReadAsync(
        TimeTrackingDbContext context,
        IOrganizationQueries organization,
        IEmployeeScopeFilter scopeFilter,
        ProposerScope scope,
        CorrectionTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        var employee = target.Employee;
        var change = target.Change;
        if (await scope.OriginAsync(employee, change.WorkdayDate, scopeFilter, organization, cancellationToken).ConfigureAwait(false) is not { } origin)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
        }

        CorrectedPunch? punch = null;
        DateTimeZone zone;
        Guid employerId;
        if (change.TargetPunchId is { } punchId)
        {
            var row = await (
                    from canonical in context.Punches.AsNoTracking()
                    join view in context.PunchViews.AsNoTracking() on canonical.Id equals view.PunchId
                    where canonical.Id == punchId && canonical.EmployeeId == employee && canonical.LedgerSeq != null
                    select new
                    {
                        canonical.Id,
                        canonical.EmployerId,
                        canonical.ReferenceTimeZone,
                        view.EffectivePunchType,
                        view.EffectiveOccurredAtUtc,
                        view.CurrentStatus,
                        view.OpenCorrectionId,
                        view.WorkdayDate,
                    })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (row?.EmployerId is not { } employer || row.ReferenceTimeZone is not { } referenceZone)
            {
                return Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id de ese trabajador a tu alcance.");
            }

            punch = new CorrectedPunch(
                row.Id, employer, PunchCodes.TypeOf(row.EffectivePunchType), Utc(row.EffectiveOccurredAtUtc), Enum.Parse<PunchStatus>(row.CurrentStatus), row.OpenCorrectionId,
                row.WorkdayDate is { } assigned ? LocalDate.FromDateOnly(assigned) : null);
            if (punch.Status == PunchStatus.Invalidated)
            {
                return Error.Conflict(InvalidStateTransition, "El marcaje está invalidado: propón un marcaje nuevo en su lugar.");
            }

            zone = JornadaTzdb.Provider[referenceZone];
            employerId = employer;
        }
        else
        {
            var at = change.OccurredAt ?? throw new ArgumentException("An added punch has its time.", nameof(target));
            if (await organization.GetPunchContextAsync(employee, at, cancellationToken).ConfigureAwait(false) is not { } where)
            {
                return CorrectionProposals.Invalid(CorrectionShape.OccurredAtField, "El trabajador no tenía relación laboral vigente a esa hora.");
            }

            zone = JornadaTzdb.Provider[where.TimeZone];
            employerId = where.EmployerId;
        }

        if (Unchanged(change, punch) is { } same)
        {
            return same;
        }

        var anchors = new List<(Instant At, string Field)>();
        if (punch is not null)
        {
            anchors.Add((punch.At, CorrectionShape.TargetField));
        }

        if (change.OccurredAt is { } proposed)
        {
            anchors.Add((proposed, CorrectionShape.OccurredAtField));
        }

        foreach (var (at, field) in anchors)
        {
            if (Math.Abs(Period.Between(change.WorkdayDate, at.InZone(zone).Date, PeriodUnits.Days).Days) > 1)
            {
                return CorrectionProposals.Invalid(field, "Cae fuera de la jornada: debe ser de su día, del anterior o del siguiente.");
            }
        }

        if (await organization.GetWorkdayPoliciesAsync(employee, change.WorkdayDate, cancellationToken).ConfigureAwait(false) is not { } policies)
        {
            return CorrectionProposals.Invalid(CorrectionProposals.WorkdayDateField, "El trabajador no tenía relación laboral vigente en esa jornada.");
        }

        var open = policies.OpenWorkdayMax;
        var from = anchors.Min(static anchor => anchor.At) - open;
        var to = anchors.Max(static anchor => anchor.At) + open + open;
        var inForce = await InForceAsync(context, employee, from, to, cancellationToken).ConfigureAwait(false);
        return new CorrectionWindowRead(origin, punch, employerId, zone, inForce, open);
    }

    private static Error? Unchanged(ProposedChange change, CorrectedPunch? punch) => (change.Kind, punch) switch
    {
        (CorrectionKind.ChangeTime, { } target) when change.OccurredAt == target.At =>
            CorrectionProposals.Invalid(CorrectionShape.OccurredAtField, "Es la hora vigente del marcaje: la corrección no cambiaría nada."),
        (CorrectionKind.ChangeType, { } target) when change.Type == target.Type =>
            CorrectionProposals.Invalid(CorrectionShape.TypeField, "Es el tipo vigente del marcaje: la corrección no cambiaría nada."),
        (CorrectionKind.ReassignWorkdayDate, { WorkdayDate: { } assigned }) when change.ProposedWorkdayDate == assigned =>
            CorrectionProposals.Invalid(CorrectionShape.WorkdayDateField, "Es la jornada vigente del marcaje: la corrección no cambiaría nada."),
        _ => null,
    };

    /// <summary>The punches in force of the worker whose time in force falls in [<paramref name="from"/>, <paramref name="to"/>], without the invalidated ones.</summary>
    private static async Task<List<SimulatedPunch>> InForceAsync(
        TimeTrackingDbContext context, EmployeeId employee, Instant from, Instant to, CancellationToken cancellationToken)
    {
        var start = from.ToDateTimeUtc();
        var end = to.ToDateTimeUtc();
        var invalidated = nameof(PunchStatus.Invalidated);
        var rows = await (
                from view in context.PunchViews.AsNoTracking()
                join canonical in context.Punches.AsNoTracking() on view.PunchId equals canonical.Id
                where view.EmployeeId == employee && canonical.LedgerSeq != null && view.CurrentStatus != invalidated
                    && view.EffectiveOccurredAtUtc >= start && view.EffectiveOccurredAtUtc <= end
                select new { view.PunchId, view.EffectivePunchType, view.EffectiveOccurredAtUtc, canonical.ReceivedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(static row => new SimulatedPunch(row.PunchId, PunchCodes.TypeOf(row.EffectivePunchType), Utc(row.EffectiveOccurredAtUtc), Utc(row.ReceivedAtUtc)))];
    }

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
