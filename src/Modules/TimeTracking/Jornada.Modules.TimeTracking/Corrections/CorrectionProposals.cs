using System.Text.Json.Serialization;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>The proposed values of a correction (07 API-Corrections <c>proposed</c>): the ones its kind changes, the others null or absent.</summary>
/// <param name="PunchType">The proposed type (<c>ClockIn</c>, <c>BreakStart</c>, <c>BreakEnd</c>, <c>ClockOut</c>).</param>
/// <param name="OccurredAt">The proposed time (07 <c>Instant</c>, RFC 3339 UTC with milliseconds).</param>
/// <param name="WorkdayDate">The proposed workday (<c>2027-01-15</c>).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ProposedValues(string? PunchType, string? OccurredAt, string? WorkdayDate);

/// <summary>
/// The body of <c>POST /corrections/simulate</c> (07 API-Corrections, RN-160): what a correction would change, as the body of <c>POST /corrections</c>
/// without its reason, which does not change the sequence.
/// </summary>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Kind">What it changes (06 ENT-PunchCorrection <c>Kind</c>).</param>
/// <param name="TargetPunchId">The punch it corrects; null only to add one.</param>
/// <param name="Proposed">The proposed values.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionSimulationRequest(Guid? EmployeeId, string? WorkdayDate, string? Kind, Guid? TargetPunchId, ProposedValues? Proposed);

/// <summary>What a correction changes, read from a body: its worker and its change (RN-160).</summary>
/// <param name="Employee">The worker.</param>
/// <param name="Change">The change, with the shape of its kind.</param>
internal sealed record CorrectionTarget(EmployeeId Employee, ProposedChange Change);

/// <summary>
/// Reads the part of a body of API-Corrections that names a change (07 <c>POST /corrections</c>): each field in the form of 07, then the shape of RN-160
/// (<see cref="CorrectionShape"/>). The messages are in es-MX and never carry the value sent.
/// </summary>
internal static class CorrectionProposals
{
    /// <summary>The name of the worker in the body of 07.</summary>
    public const string EmployeeField = "employeeId";

    /// <summary>The name of the workday in the body of 07.</summary>
    public const string WorkdayDateField = "workdayDate";

    /// <summary>The name of the kind in the body of 07.</summary>
    public const string KindField = "kind";

    /// <summary>The errors of the change of <paramref name="request"/> by field, and the change when it has none.</summary>
    /// <param name="request">The body.</param>
    /// <param name="now">The trusted time of the request: a proposed time is not after it (RN-160).</param>
    public static (CorrectionTarget? Target, IReadOnlyList<Error> Errors) Read(CorrectionSimulationRequest request, Instant now)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<Error>();
        if (request.EmployeeId is not { } employee || employee == Guid.Empty)
        {
            errors.Add(Invalid(EmployeeField, "Indica el trabajador."));
        }

        var workday = Date(request.WorkdayDate, WorkdayDateField, "Indica la jornada (aaaa-mm-dd).", errors);
        CorrectionKind? kind = null;
        if (request.Kind is null || !Enum.TryParse<CorrectionKind>(request.Kind, ignoreCase: false, out var parsed) || !Named(parsed, request.Kind))
        {
            errors.Add(Invalid(KindField, "Indica el tipo: AddPunch, ChangeTime, ChangeType, InvalidatePunch o ReassignWorkdayDate."));
        }
        else
        {
            kind = parsed;
        }

        if (request.TargetPunchId == Guid.Empty)
        {
            errors.Add(Invalid(CorrectionShape.TargetField, "El marcaje no es válido."));
        }

        PunchType? type = null;
        if (request.Proposed?.PunchType is { } typeText)
        {
            if (Enum.TryParse<PunchType>(typeText, ignoreCase: false, out var punchType) && Named(punchType, typeText))
            {
                type = punchType;
            }
            else
            {
                errors.Add(Invalid(CorrectionShape.TypeField, "El tipo de marcaje es ClockIn, BreakStart, BreakEnd o ClockOut."));
            }
        }

        Instant? at = null;
        if (request.Proposed?.OccurredAt is { } atText)
        {
            if (ListMyPunchesValidator.TryParse(atText, out var instant))
            {
                at = instant;
            }
            else
            {
                errors.Add(Invalid(CorrectionShape.OccurredAtField, "La hora va en UTC con milisegundos (aaaa-mm-ddThh:mm:ss.fffZ)."));
            }
        }

        var proposedDate = request.Proposed?.WorkdayDate is null
            ? null
            : Date(request.Proposed.WorkdayDate, CorrectionShape.WorkdayDateField, "La jornada propuesta va como aaaa-mm-dd.", errors);
        if (errors.Count > 0 || kind is not { } correctionKind || workday is not { } date)
        {
            return (null, errors);
        }

        var change = new ProposedChange(correctionKind, date, request.TargetPunchId, type, at, proposedDate);
        var shape = CorrectionShape.Check(change, now);
        return shape.Count > 0
            ? (null, [.. shape.Select(static error => Invalid(error.Field, error.Message))])
            : (new CorrectionTarget(EmployeeId.From(request.EmployeeId!.Value), change), []);
    }

    /// <summary>A field of the body that is not valid, by its name in 07.</summary>
    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    // Enum.TryParse also reads "3", "-1", " ClockIn" and "ChangeTime,ChangeType" (the OR of both, InvalidatePunch): the contract names each value, so
    // only the exact name of a defined member is read.
    private static bool Named<TEnum>(TEnum value, string text)
        where TEnum : struct, Enum => Enum.IsDefined(value) && string.Equals(value.ToString(), text, StringComparison.Ordinal);

    private static LocalDate? Date(string? text, string field, string message, List<Error> errors)
    {
        if (text is not null && BusinessDates.TryParse(text, out var date))
        {
            return date;
        }

        errors.Add(Invalid(field, message));
        return null;
    }
}
