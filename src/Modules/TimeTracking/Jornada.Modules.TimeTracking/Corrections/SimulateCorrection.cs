using Jornada.Application;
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

/// <summary>A punch of the sequence a correction would leave (RN-160), with what RN-022 says of it.</summary>
/// <param name="PunchId">The punch; null for the one an <c>AddPunch</c> would create, which has no id until it applies.</param>
/// <param name="PunchType">Its type in force, or the proposed one.</param>
/// <param name="OccurredAt">Its time in force, or the proposed one (RFC 3339 UTC with milliseconds).</param>
/// <param name="Verdict"><c>InSequence</c>, <c>MissingClockIn</c> (an exit with no entry, RN-022) or <c>OutOfSequence</c>.</param>
/// <param name="Proposed">Whether the correction adds it or changes it.</param>
/// <param name="Offending">Whether the correction leaves it out of sequence, so <c>POST /corrections</c> would refuse it (<c>CorrectionInvalidSequence</c>).</param>
internal sealed record SimulatedPunchView(Guid? PunchId, string PunchType, string OccurredAt, string Verdict, bool Proposed, bool Offending);

/// <summary>The answer of <c>POST /corrections/simulate</c> (07 API-Corrections, RN-160): whether the sequence stays valid, and the sequence.</summary>
/// <param name="Valid">Whether RN-160 admits the correction.</param>
/// <param name="Sequence">The punches in force of the worker around the workday after the correction, in the order of RN-021.</param>
internal sealed record CorrectionSimulation(bool Valid, IReadOnlyList<SimulatedPunchView> Sequence);

/// <summary>Simulates a correction without saving anything (07 <c>POST /corrections/simulate</c>, RN-160).</summary>
/// <param name="Scope">Whom the person proposes corrections to.</param>
/// <param name="Request">The body.</param>
internal sealed record SimulateCorrectionQuery(ProposerScope Scope, CorrectionSimulationRequest Request) : IQuery<CorrectionSimulation>;

/// <summary>The form of each field and the shape of RN-160 (<see cref="CorrectionProposals"/>), with the trusted clock for the proposed time.</summary>
internal sealed class SimulateCorrectionValidator(IClock clock) : IValidator<SimulateCorrectionQuery>
{
    public IReadOnlyList<Error> Validate(SimulateCorrectionQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return CorrectionProposals.Read(instance.Request, clock.GetCurrentInstant()).Errors;
    }
}

/// <summary>
/// Reads what a correction would change and replays the sequence it would leave (<see cref="CorrectionSequence.Simulate"/>), as <c>POST /corrections</c>
/// will before saving one:
/// <list type="number">
/// <item>the worker must be in the reach of the person (<see cref="ProposerScope"/>); otherwise 404, as any id out of reach (07 §2.3);</item>
/// <item>the punch to correct, a canonical punch of that worker; another one, 404; an invalidated one, 409 <c>InvalidStateTransition</c> (RN-180: only a
/// new punch is proposed for it);</item>
/// <item>the change must touch the workday it names (<see cref="CorrectionWindow"/>) and change something;</item>
/// <item>the punches in force of the worker around it (RN-162, without the invalidated ones), with <c>open_workday_max_hours</c> of that workday.</item>
/// </list>
/// Nothing is saved, nothing is published and the punches do not change.
/// </summary>
internal sealed class SimulateCorrectionHandler(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IClock clock)
    : IQueryHandler<SimulateCorrectionQuery, CorrectionSimulation>
{
    public async Task<Result<CorrectionSimulation>> Handle(SimulateCorrectionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = clock.GetCurrentInstant();
        var (target, errors) = CorrectionProposals.Read(query.Request, now);
        if (target is null)
        {
            throw new InvalidOperationException($"The validator admitted a body with {errors.Count} errors.");
        }

        var read = await CorrectionWindow.ReadAsync(context, organization, scopeFilter, query.Scope, target, cancellationToken).ConfigureAwait(false);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var window = read.Value;
        var simulation = CorrectionSequence.Simulate(window.InForce, target.Change, now, window.OpenWorkdayMax);
        var offending = simulation.Offending.Select(static verdict => verdict.Punch.PunchId).ToHashSet();
        return new CorrectionSimulation(
            simulation.IsValid,
            [.. simulation.Sequence.Select(verdict => new SimulatedPunchView(
                verdict.Punch.PunchId == CorrectionSequence.AddedPunchId ? null : verdict.Punch.PunchId,
                verdict.Punch.Type.ToString(),
                PunchViews.InstantText.Format(verdict.Punch.At),
                verdict.Verdict.ToString(),
                verdict.Touched,
                offending.Contains(verdict.Punch.PunchId)))]);
    }
}
