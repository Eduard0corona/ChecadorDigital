using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>The <c>changes</c> of the approval of a correction the worker requested (07 API-Approvals: <c>{"proposed":{…}}</c>, a counterproposal).</summary>
/// <param name="Proposed">The values the approver proposes instead: the ones the kind of the request changes, the others null or absent.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionCounterProposal(ProposedValues? Proposed);

/// <summary>
/// Checks a decision about a correction before Requests records it (<see cref="IApprovalSubjectValidator"/> of <c>PunchCorrection</c>, ADR-020; BLK-F1-019
/// part 19h-3): the correction still waits for approval, and a counterproposal (<c>changes.proposed</c>, RN-187) is one that <c>POST /corrections</c>
/// would admit for the same punch and workday: the shape of its kind, a change of the value in force and a valid sequence (RN-160).
/// </summary>
/// <remarks>
/// <para>
/// A correction that no longer waits (replaced by a new request or a proposal of HR before its <c>CancelApprovalV1</c> closed the step) is 409
/// <see cref="RequestAlreadyResolved"/>, as a step already decided. Nothing is saved: the decision applies when <c>ApprovalDecidedV1</c> arrives.
/// </para>
/// <para>
/// The <c>changes</c> are read strictly (each name with its exact spelling, none twice, none unknown), so the body has only one meaning, and an admitted
/// counterproposal goes back to Requests written again from the values validated (<see cref="Canonical"/>): the step and the event keep those, never the
/// text as it was sent (ADR-020, 05 §3.4 rule 7).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a counterproposal keeps the kind, the punch and the workday of the request and changes only its proposed values; one equal to the
/// request is refused (it is an approval without changes), as is any for an <c>InvalidatePunch</c>, which has no value to propose. The sequence is
/// replayed as for HR (the reach was checked by Requests), with the punches in force now.
/// </para>
/// </remarks>
internal sealed class CorrectionApprovalValidator(
    TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, IClock clock) : IApprovalSubjectValidator
{
    /// <summary>07 §1.3: the subject no longer waits for a decision (RN-203).</summary>
    public const string RequestAlreadyResolved = "RequestAlreadyResolved";

    /// <summary>The name of the changes in the body of 07.</summary>
    public const string ChangesField = "changes";

    /// <summary>The name of the counterproposal in the body of 07.</summary>
    public const string ProposedField = "changes.proposed";

    // Requests checked that the person reaches the worker: the window is read as HR would read it, without a condition.
    private static readonly ProposerScope Approver = new(EmployeeScope.WholeTenant, EmployeeScope.Nothing);

    // One spelling of each name and no name twice: with the defaults of the web a second "occurredAt", or an "OccurredAt", would win over the first.
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false };

    public ApprovalSubjectType SubjectType => ApprovalSubjectType.PunchCorrection;

    public async ValueTask<ApprovalSubjectVerdict> ValidateAsync(ApprovalSubjectDecision decision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var correction = await context.PunchCorrections.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == decision.SubjectId, cancellationToken)
            .ConfigureAwait(false);
        if (correction is null || correction.Status != nameof(CorrectionStatus.PendingApproval))
        {
            return ApprovalSubjectVerdict.Refused(
                Error.Conflict(RequestAlreadyResolved, "La corrección ya no espera una decisión: se resolvió o el trabajador la reemplazó."));
        }

        if (decision.Changes is not { } changes)
        {
            return ApprovalSubjectVerdict.Admitted;
        }

        if (decision.Decision != ApprovalDecision.Approved || Read(changes) is not { } proposed)
        {
            return ApprovalSubjectVerdict.Refused(Error.InvalidField(
                ChangesField, ErrorCodes.ValidationFailed, "Los cambios de una corrección son {\"proposed\":{…}}: el tipo, la hora o la jornada que contrapropones."));
        }

        if (correction.Kind == nameof(CorrectionKind.InvalidatePunch))
        {
            return ApprovalSubjectVerdict.Refused(
                Error.InvalidField(ProposedField, ErrorCodes.ValidationFailed, "Una invalidación no lleva valores: apruébala sin cambios o recházala."));
        }

        var now = clock.GetCurrentInstant();
        var request = new CorrectionSimulationRequest(
            correction.EmployeeId.Value,
            correction.WorkdayDate.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture),
            correction.Kind,
            correction.TargetPunchId,
            proposed);
        var (target, errors) = CorrectionProposals.Read(request, now);
        if (target is null)
        {
            return ApprovalSubjectVerdict.Refused(Relabel(errors));
        }

        if (SameAsRequested(target.Change, correction))
        {
            return ApprovalSubjectVerdict.Refused(
                Error.InvalidField(ProposedField, ErrorCodes.ValidationFailed, "La contrapropuesta es igual a lo que se solicitó: apruébala sin cambios."));
        }

        var read = await CorrectionWindow.ReadAsync(context, organization, scopeFilter, Approver, target, cancellationToken).ConfigureAwait(false);
        if (read.IsFailure)
        {
            return ApprovalSubjectVerdict.Refused(read.Error!.Type == ErrorType.Validation ? Relabel([read.Error]) : read.Error);
        }

        var window = read.Value;
        return CorrectionSequence.Simulate(window.InForce, target.Change, now, window.OpenWorkdayMax).IsValid
            ? ApprovalSubjectVerdict.AdmittedWith(Canonical(target.Change))
            : ApprovalSubjectVerdict.Refused(Error.BusinessRule(
                ProposeCorrectionHandler.CorrectionInvalidSequence,
                "La contrapropuesta deja fuera de secuencia un marcaje de la jornada (RN-022). Simúlala para ver cuál."));
    }

    /// <summary>
    /// The canonical <c>changes</c> of an admitted counterproposal: <c>{"proposed":{…}}</c> with only the values its kind changes, by their names of 07
    /// (<see cref="ProposedValues"/> in camelCase), the type by its name, the time as a 07 <c>Instant</c> with milliseconds and the workday as
    /// <c>aaaa-mm-dd</c>. It is written from the values validated, so the step and <c>ApprovalDecidedV1</c> say exactly what was checked.
    /// </summary>
    internal static string Canonical(ProposedChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var proposed = new JsonObject();
        if (change.Type is { } type)
        {
            proposed[JsonNamingPolicy.CamelCase.ConvertName(nameof(ProposedValues.PunchType))] = type.ToString();
        }

        if (change.OccurredAt is { } occurredAt)
        {
            proposed[JsonNamingPolicy.CamelCase.ConvertName(nameof(ProposedValues.OccurredAt))] = PunchViews.InstantText.Format(occurredAt);
        }

        if (change.ProposedWorkdayDate is { } workday)
        {
            proposed[JsonNamingPolicy.CamelCase.ConvertName(nameof(ProposedValues.WorkdayDate))] = LocalDatePattern.Iso.Format(workday);
        }

        return new JsonObject { [JsonNamingPolicy.CamelCase.ConvertName(nameof(CorrectionCounterProposal.Proposed))] = proposed }.ToJsonString();
    }

    private static ProposedValues? Read(JsonElement changes)
    {
        try
        {
            return changes.Deserialize<CorrectionCounterProposal>(Strict)?.Proposed;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool SameAsRequested(ProposedChange change, PunchCorrection correction) =>
        change.Type?.ToString() == correction.ProposedPunchType
        && change.OccurredAt?.ToDateTimeUtc().Ticks == correction.ProposedOccurredAtUtc?.Ticks
        && change.ProposedWorkdayDate?.ToDateOnly() == correction.ProposedWorkdayDate;

    // The fields of the request (proposed.occurredAt…) are under changes in the body of the approval; the others come from the stored correction, so the
    // counterproposal as a whole is what does not fit them (an added punch outside the labour relation, a value equal to the one in force).
    private static Error Relabel(IReadOnlyList<Error> errors)
    {
        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (field, messages) in errors.SelectMany(static error => error.FieldErrors ?? new Dictionary<string, string[]>()))
        {
            var name = field.StartsWith("proposed.", StringComparison.Ordinal) ? ChangesField + "." + field : ProposedField;
            fields[name] = fields.TryGetValue(name, out var previous) ? [.. previous, .. messages] : messages;
        }

        return fields.Count == 0
            ? Error.InvalidField(ProposedField, ErrorCodes.ValidationFailed, "La contrapropuesta no es válida.")
            : Error.Validation(ErrorCodes.ValidationFailed, "La contrapropuesta no es válida.", fields);
    }
}
