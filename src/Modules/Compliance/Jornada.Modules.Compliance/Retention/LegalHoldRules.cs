using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// The shape of a legal hold in the API (BLK-F1-033 part 33d), its answers, its audit and its events. What the pure core decides (<see cref="LegalHolds"/>)
/// is not decided again here: a draft is read into the domain and <see cref="LegalHolds.Check"/> says what is wrong with it. Messages in es-MX (05 §14).
/// </summary>
internal static class LegalHoldRules
{
    /// <summary>The hold is released already, or its release would precede its placement (409, 07 §4).</summary>
    public const string InvalidStateTransition = nameof(InvalidStateTransition);

    /// <summary>The audited actions (06 ENT-AuditEntry: <c>LegalHoldPlaced</c>; <c>LegalHoldReleased</c> is proposed to 06 in §6 of the note).</summary>
    public const string LegalHoldPlaced = nameof(LegalHoldPlaced);

    public const string LegalHoldReleased = nameof(LegalHoldReleased);

    /// <summary>The kind of entity of the audit log.</summary>
    public const string Entity = "LegalHold";

    private static readonly string Released = nameof(LegalHoldStatus.Released);

    private static readonly IReadOnlyList<string> CategoryNames = Enum.GetNames<DataCategory>();

    /// <summary>The kind of scope written exactly, or null.</summary>
    public static LegalHoldScopeType? ScopeType(string? text) => text switch
    {
        nameof(LegalHoldScopeType.Employee) => LegalHoldScopeType.Employee,
        nameof(LegalHoldScopeType.WorkSite) => LegalHoldScopeType.WorkSite,
        nameof(LegalHoldScopeType.Employer) => LegalHoldScopeType.Employer,
        nameof(LegalHoldScopeType.Tenant) => LegalHoldScopeType.Tenant,
        _ => null,
    };

    /// <summary>The status written exactly, or null.</summary>
    public static LegalHoldStatus? Status(string? text) => text switch
    {
        nameof(LegalHoldStatus.Active) => LegalHoldStatus.Active,
        nameof(LegalHoldStatus.Released) => LegalHoldStatus.Released,
        _ => null,
    };

    /// <summary>A day written <c>yyyy-MM-dd</c> that the column holds (years 1 to 9999), or null.</summary>
    public static LocalDate? Date(string? text) =>
        text is not null && LocalDatePattern.Iso.Parse(text) is { Success: true, Value: { Year: >= 1 and <= 9999 } day } ? day : null;

    /// <summary>The free text as it is kept: without spaces at its ends.</summary>
    public static string Text(string? text) => text?.Trim() ?? string.Empty;

    /// <summary>
    /// The problems of a draft as validation errors. A kind of scope, a category or a day that is not written exactly is reported here; the rest is what
    /// <see cref="LegalHolds.Check"/> says of the draft read into the domain. A hold of the tenant may omit its subject: the handler names the tenant.
    /// </summary>
    public static List<Error> Errors(PlaceLegalHoldDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la retención legal.")];
        }

        List<Error> errors = [];
        var type = ScopeType(draft.ScopeType);
        if (type is null)
        {
            errors.Add(Invalid("scopeType", "El alcance es Employee (un trabajador), WorkSite (un centro de trabajo), Employer (una razón social) o Tenant (toda la organización)."));
        }

        var categories = Categories(draft.Categories, errors);
        var from = Day(draft.PeriodFrom, "periodFrom", "El primer día del periodo es una fecha yyyy-MM-dd.", errors);
        var to = Day(draft.PeriodTo, "periodTo", "El último día del periodo es una fecha yyyy-MM-dd.", errors);
        var subjectGiven = draft.ScopeId is not null || type is not LegalHoldScopeType.Tenant;
        var domain = new LegalHoldDraft(
            new LegalHoldScope(type ?? LegalHoldScopeType.Employee, draft.ScopeId ?? Guid.Empty, categories ?? new HashSet<DataCategory>(), from, to),
            Text(draft.CaseReference),
            Text(draft.Reason));
        foreach (var problem in LegalHolds.Check(domain))
        {
            // A kind or a category not written exactly was reported above; a hold of the tenant without its subject takes the tenant in the handler.
            if ((problem == LegalHoldProblem.CategoriesMissing && categories is null) || (problem == LegalHoldProblem.ScopeMissing && (type is null || !subjectGiven)))
            {
                continue;
            }

            errors.Add(ErrorOf(problem));
        }

        return errors;
    }

    /// <summary>The reason of a release, as <see cref="LegalHolds.DecideRelease"/> requires it.</summary>
    public static List<Error> ReleaseErrors(ReleaseLegalHoldDraft? draft)
    {
        var reason = Text(draft?.Reason);
        return reason.Length switch
        {
            0 => [Invalid("reason", "Falta el motivo de la liberación.")],
            > LegalHolds.ReasonMaxLength => [TooLong("reason", "El motivo de la liberación", LegalHolds.ReasonMaxLength)],
            _ => [],
        };
    }

    /// <summary>The validation error of a problem of the domain, on the field of the body it comes from.</summary>
    public static Error ErrorOf(LegalHoldProblem problem) => problem switch
    {
        LegalHoldProblem.ScopeMissing => Invalid("scopeId", "Falta el trabajador, el centro de trabajo o la razón social de la retención."),
        LegalHoldProblem.ScopeTypeUnknown => Invalid("scopeType", "El alcance no es uno de los que existen."),
        LegalHoldProblem.CategoriesMissing => Invalid("categories", "Indica al menos una categoría de datos: una retención sin categorías no congela nada (D56)."),
        LegalHoldProblem.CategoryUnknown => Invalid("categories", "Una de las categorías no existe."),
        LegalHoldProblem.PeriodInverted => Invalid("periodTo", "El último día del periodo no puede ser anterior al primero."),
        LegalHoldProblem.CaseReferenceMissing => Invalid("caseReference", "Falta el expediente o la referencia del caso."),
        LegalHoldProblem.CaseReferenceTooLong => TooLong("caseReference", "El expediente", LegalHolds.CaseReferenceMaxLength),
        LegalHoldProblem.ReasonMissing => Invalid("reason", "Falta el motivo de la retención."),
        LegalHoldProblem.ReasonTooLong => TooLong("reason", "El motivo", LegalHolds.ReasonMaxLength),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "A problem of a legal hold this code does not know."),
    };

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La retención legal no existe.");

    /// <summary>A subject that is not of the organization, or that the caller does not reach: the same answer for both (07 §1.3, §2.4).</summary>
    public static Error SubjectNotFound() =>
        Error.NotFound(ErrorCodes.NotFound, "No encontramos ese trabajador, centro de trabajo, razón social u organización.");

    public static Error AlreadyReleased() =>
        Error.Conflict(InvalidStateTransition, "La retención legal ya se liberó: una retención liberada no vuelve a estar activa ni se libera otra vez.");

    public static Error BeforePlacement() =>
        Error.Conflict(InvalidStateTransition, "La retención legal se colocó después de este momento según el reloj del servidor: intenta de nuevo.");

    public static Error Stale() => Error.PreconditionFailed(
        ErrorCodes.ConcurrencyConflict, "La retención legal cambió desde que la consultaste: vuelve a leerla antes de liberarla.");

    /// <summary>Compares the version of <paramref name="ifMatch"/> with the one read; null when they match (the save compares it once more).</summary>
    public static Error? Expect(LegalHoldRecord hold, string? ifMatch)
    {
        ArgumentNullException.ThrowIfNull(hold);
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(hold.RowVersion) ? Stale() : null;
    }

    /// <summary>The hold of a row and its categories, in the domain (the columns are constrained by the checks of 33b-1, so they read back).</summary>
    public static LegalHold Domain(LegalHoldRecord hold, IEnumerable<string> categories)
    {
        ArgumentNullException.ThrowIfNull(hold);
        var scope = new LegalHoldScope(
            Enum.Parse<LegalHoldScopeType>(hold.ScopeType),
            hold.ScopeId,
            categories.Select(Enum.Parse<DataCategory>).ToHashSet(),
            Day(hold.PeriodFrom),
            Day(hold.PeriodTo));
        var release = hold.Status == Released
            ? new LegalHoldRelease(hold.ReleasedByUserId!.Value, Moment(hold.ReleasedAtUtc!.Value), hold.ReleaseReason!)
            : null;
        return new LegalHold(hold.Id, scope, hold.CaseReference, hold.Reason, hold.PlacedByUserId, Moment(hold.PlacedAtUtc), release);
    }

    /// <summary>The code of the scope in the events (07 §5.2): the same names, with their fixed numbers.</summary>
    public static LegalHoldScopeCode Code(LegalHoldScopeType type) => type switch
    {
        LegalHoldScopeType.Employee => LegalHoldScopeCode.Employee,
        LegalHoldScopeType.WorkSite => LegalHoldScopeCode.WorkSite,
        LegalHoldScopeType.Employer => LegalHoldScopeCode.Employer,
        LegalHoldScopeType.Tenant => LegalHoldScopeCode.Tenant,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A kind of scope the events do not have."),
    };

    /// <summary>The view of a hold with its categories, in the order of <see cref="DataCategory"/>.</summary>
    public static LegalHoldView View(LegalHoldRecord hold, IEnumerable<string> categories)
    {
        ArgumentNullException.ThrowIfNull(hold);
        return new LegalHoldView(
            hold.Id,
            hold.ScopeType,
            hold.ScopeId,
            [.. categories.OrderBy(static category => Enum.TryParse<DataCategory>(category, out var known) ? (int)known : int.MaxValue).ThenBy(static c => c, StringComparer.Ordinal)],
            Text(hold.PeriodFrom),
            Text(hold.PeriodTo),
            hold.CaseReference,
            hold.Reason,
            hold.Status,
            hold.PlacedByUserId.Value,
            AgreementRules.Instant(hold.PlacedAtUtc),
            hold.ReleasedByUserId?.Value,
            hold.ReleasedAtUtc is { } released ? AgreementRules.Instant(released) : null,
            hold.ReleaseReason,
            EntityTags.Format(hold.RowVersion));
    }

    public static Instant Moment(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <summary>
    /// The instant of the server to the millisecond, as <c>datetime2(3)</c> keeps it: what is recorded is what is answered and what a release compares
    /// (the check of the table wants a release at or after its placement).
    /// </summary>
    public static DateTimeOffset Milliseconds(DateTimeOffset now) => new(MyAgreements.Milliseconds(now));

    private static LocalDate? Day(DateOnly? day) => day is { } value ? LocalDate.FromDateOnly(value) : null;

    private static string? Text(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The categories written exactly and each once; null (with its error) when one is not, or when there is no list.</summary>
    private static HashSet<DataCategory>? Categories(IReadOnlyList<string>? names, List<Error> errors)
    {
        if (names is null)
        {
            return new HashSet<DataCategory>();
        }

        if (names.Any(name => name is null || !CategoryNames.Contains(name, StringComparer.Ordinal)))
        {
            errors.Add(Invalid("categories", $"Una de las categorías no existe. Las categorías son {string.Join(", ", CategoryNames)}."));
            return null;
        }

        var categories = names.Select(Enum.Parse<DataCategory>).ToHashSet();
        if (categories.Count < names.Count)
        {
            errors.Add(Invalid("categories", "Cada categoría va una sola vez."));
            return null;
        }

        return categories;
    }

    private static LocalDate? Day(string? text, string field, string message, List<Error> errors)
    {
        if (text is null)
        {
            return null;
        }

        var day = Date(text);
        if (day is null)
        {
            errors.Add(Invalid(field, message));
        }

        return day;
    }

    private static Error TooLong(string field, string what, int maxLength) =>
        Invalid(field, string.Create(CultureInfo.InvariantCulture, $"{what} tiene a lo más {maxLength} caracteres."));
}
