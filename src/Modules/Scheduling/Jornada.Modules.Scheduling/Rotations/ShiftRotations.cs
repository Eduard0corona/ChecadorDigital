using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.Rotations.RotationVocabulary;

namespace Jornada.Modules.Scheduling.Rotations;

/// <summary>A new rotation with its crews (RF-TUR-003).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="Draft">The rotation.</param>
internal sealed record CreateShiftRotationCommand(UserId Author, EmployeeScope Scope, ShiftRotationDraft Draft) : ICommand<ShiftRotationView>;

/// <summary>Changes the name and the status of a rotation and adds crews, if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="ShiftRotationId">The rotation.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Edit">Its new name, status and crews.</param>
internal sealed record UpdateShiftRotationCommand(UserId Author, EmployeeScope Scope, Guid ShiftRotationId, string? IfMatch, ShiftRotationEdit Edit)
    : ICommand<ShiftRotationView>;

/// <summary>One rotation with its crews.</summary>
/// <param name="ShiftRotationId">The rotation.</param>
internal sealed record GetShiftRotationQuery(Guid ShiftRotationId) : IQuery<ShiftRotationView>;

/// <summary>The rotations of the tenant by name, by pages of a cursor.</summary>
/// <param name="Status">Only those of this status.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListShiftRotationsQuery(string? Status, int? Limit, string? Cursor) : IQuery<ShiftRotationPage>;

/// <summary>The warnings of RN-047 of a rotation over the days evaluated (<c>SUPUESTO</c> 11 of BLK-F2-003).</summary>
/// <param name="Warnings">What it exceeds of the law (<see cref="ScheduleWarnings.OfRotation"/>); all of them warn (<see cref="RotationRules.EvaluateAsync"/>).</param>
/// <param name="From">The first day evaluated.</param>
/// <param name="To">The last day evaluated: 60 days after the later of today and <paramref name="From"/>.</param>
internal sealed record RotationEvaluation(IReadOnlyList<ScheduleWarning> Warnings, LocalDate From, LocalDate To);

/// <summary>A version a shift of a rotation names, with what the rotation needs of it and of its template.</summary>
/// <param name="Id">The version.</param>
/// <param name="WorkScheduleId">Its template.</param>
/// <param name="VersionNumber">Its number.</param>
/// <param name="Kind">The kind of its template.</param>
/// <param name="Status">The status of its template.</param>
/// <param name="DefinitionJson">Its definition, as stored.</param>
internal sealed record ShiftVersion(Guid Id, Guid WorkScheduleId, int VersionNumber, string Kind, string Status, string DefinitionJson);

/// <summary>The shape of a rotation and of its crews, and what it is checked against; never the values in the messages.</summary>
internal static partial class RotationRules
{
    /// <summary>The longest name (06: <c>nvc(200)</c>).</summary>
    public const int NameMaxLength = 200;

    /// <summary>
    /// The most crews a rotation takes. <c>SUPUESTO</c> of part 3e: a bound of the size of a request, not a legal value; a plant has a handful of crews, and a
    /// worker with an offset of their own (RF-TUR-003: "desfase por trabajador o cuadrilla") is a crew of one.
    /// </summary>
    public const int MaxCrews = 100;

    private const string DateFormat = "va en formato AAAA-MM-DD, entre 1900 y 9998";

    public static List<Error> Errors(ShiftRotationDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la rotación: su nombre, su ancla, sus posiciones y sus cuadrillas.")];
        }

        List<Error> errors = [];
        NameErrors(errors, draft.Name);
        if (ScheduleRules.Date(draft.AnchorDate) is null)
        {
            errors.Add(Invalid("anchorDate", $"La fecha ancla {DateFormat}."));
        }

        int? length = null;
        if (draft.Positions is not { ValueKind: not JsonValueKind.Null } positions)
        {
            errors.Add(Invalid("positions", "Faltan las posiciones del ciclo: un turno {\"workScheduleVersionId\",\"day\"} o \"Rest\" por día."));
        }
        else
        {
            var reading = ShiftRotationJson.Parse(positions.GetRawText());
            errors.AddRange(reading.Errors.Select(static error => Invalid(error.Path.Length == 0 ? "positions" : "positions" + error.Path, error.Message)));
            length = reading.Positions?.Count;
        }

        CrewErrors(errors, draft.Crews, length);
        return errors;
    }

    public static List<Error> Errors(ShiftRotationEdit? edit)
    {
        if (edit is null)
        {
            return [Invalid("body", "Falta la rotación: su nombre, su estado y todas sus cuadrillas.")];
        }

        List<Error> errors = [];
        NameErrors(errors, edit.Name);
        if (edit.Status is null || !Statuses.Contains(edit.Status, StringComparer.Ordinal))
        {
            errors.Add(Invalid("status", "El estado es Active o Inactive."));
        }

        // The length of the cycle is in the row: the handler checks each new offset against it.
        CrewErrors(errors, edit.Crews, length: null);
        return errors;
    }

    public static List<Error> Errors(ListShiftRotationsQuery query)
    {
        List<Error> errors = [];
        if (query.Status is not null && !Statuses.Contains(query.Status, StringComparer.Ordinal))
        {
            errors.Add(Invalid("status", "El estado es Active o Inactive."));
        }

        if (query.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (query.Cursor is not null && NameCursor.Decode(query.Cursor, ListShiftRotationsHandler.Filters(query)) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    /// <summary>The positions of a draft the validator let through, in order from position 0.</summary>
    public static IReadOnlyList<RotationPosition> Positions(JsonElement? positions) =>
        ShiftRotationJson.Parse(positions!.Value.GetRawText()).Positions
        ?? throw new InvalidOperationException("The validator lets through only positions that ShiftRotationJson reads.");

    /// <summary>The cycle of a stored rotation (its positions were validated when it was saved, and they never change).</summary>
    public static ShiftRotationCycle Cycle(ShiftRotation rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        var positions = ShiftRotationJson.Parse(rotation.PositionsJson).Positions
            ?? throw new InvalidOperationException($"The rotation {rotation.Id} has positions the module does not read: they were validated when it was saved (part 3e).");
        return new ShiftRotationCycle(LocalDate.FromDateOnly(rotation.AnchorDate), positions);
    }

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La rotación no existe.");

    /// <summary>The 400 of a rotation saved on a day the catalogue lacks the values of RN-045 and RN-047 for (it is evaluated from today).</summary>
    public static Error CatalogueGapToday() => Invalid(
        "positions", "El catálogo normativo no tiene vigentes hoy los parámetros que validan la jornada (RN-045, RN-047): la rotación no se puede validar.");

    /// <summary>
    /// The 403 of a caller whose scope is smaller than the tenant. <c>SUPUESTO</c> of part 3e: as a template (part 4b of BLK-F1-004), a rotation is an object
    /// of the whole tenant that any worker may come to follow, so only a scope over the whole tenant creates or changes one; a scoped human resources reads them.
    /// </summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "Solo un alcance sobre toda la organización crea o cambia rotaciones: puedes consultarlas.");

    public static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "La rotación cambió desde que la consultaste: vuelve a leerla y aplica el cambio sobre la versión nueva.");

    /// <summary>The 409 of a <c>PUT</c> that leaves out a crew of the rotation or changes its offset (<c>SUPUESTO</c> 9 of BLK-F2-003).</summary>
    public static Error CrewImmutable() => Error.Conflict(
        ShiftRotationCrewImmutable,
        "Una cuadrilla no se quita ni cambia su desfase: reescribiría los días de quien la sigue. Envía todas las cuadrillas de la rotación con su desfase y "
        + "agrega solo las nuevas; un ciclo distinto es una rotación nueva.");

    /// <summary>412 unless <paramref name="ifMatch"/> names the version of the rotation as it is now.</summary>
    public static Error? Expect(ShiftRotation rotation, string? ifMatch)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(rotation.RowVersion) ? Stale() : null;
    }

    /// <summary>
    /// The versions that the shifts of <paramref name="positions"/> name, read in the tenant of the request (row-level security and the filter of EF), with
    /// the kind and the status of their templates; a version of another tenant is not there.
    /// </summary>
    public static async Task<Dictionary<Guid, ShiftVersion>> VersionsAsync(
        SchedulingDbContext context, IEnumerable<RotationPosition> positions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        List<Guid> ids = [.. positions.Select(static position => position.Shift).OfType<RotationShift>().Select(static shift => shift.WorkScheduleVersionId).Distinct()];
        return await context.WorkScheduleVersions.AsNoTracking()
            .Where(version => ids.Contains(version.Id))
            .Join(
                context.WorkSchedules.AsNoTracking(),
                static version => version.WorkScheduleId,
                static schedule => schedule.Id,
                static (version, schedule) => new ShiftVersion(version.Id, schedule.Id, version.VersionNumber, schedule.Kind, schedule.Status, version.DefinitionJson))
            .ToDictionaryAsync(static version => version.Id, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks each shift of a new rotation against the versions it names (part 3e: "que cada versión exista en el tenant y trabaje ese día"): 404 when a
    /// version does not exist in the tenant (07 §2.4: one of another tenant does not exist here); otherwise a 400 on <c>positions[i]</c> when its template
    /// is not of fixed or weekly hours, or is inactive, or when the version does not work that day. The definition of each version named, when every
    /// shift holds.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> of part 3e: a shift is a day with segments of a template of kind <c>Fixed</c> or <c>WeeklyVariable</c>. An <c>Unscheduled</c> template
    /// has no day, and a <c>Flexible</c> one (part 3g) has a band and a target, not the segments of a shift. The version may be closed (its template has a
    /// later version): the rotation names the version, not the template, so its shift does not change when the template does.
    /// </remarks>
    public static Result<Dictionary<Guid, ScheduleDefinition>> Shifts(IReadOnlyList<RotationPosition> positions, IReadOnlyDictionary<Guid, ShiftVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(versions);
        for (var index = 0; index < positions.Count; index++)
        {
            if (positions[index].Shift is { } shift && !versions.ContainsKey(shift.WorkScheduleVersionId))
            {
                return Error.NotFound(
                    ErrorCodes.NotFound,
                    $"La versión de plantilla del día {(index + 1).ToString(CultureInfo.InvariantCulture)} del ciclo no existe.");
            }
        }

        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        Dictionary<Guid, ScheduleDefinition> definitions = [];
        for (var index = 0; index < positions.Count; index++)
        {
            if (positions[index].Shift is not { } shift)
            {
                continue;
            }

            var path = "positions[" + index.ToString(CultureInfo.InvariantCulture) + "]";
            var version = versions[shift.WorkScheduleVersionId];
            if (version.Kind is not (ScheduleVocabulary.Fixed or ScheduleVocabulary.WeeklyVariable))
            {
                errors[path + ".workScheduleVersionId"] = ["El turno de una rotación es un día de una plantilla fija (Fixed) o semanal variable (WeeklyVariable)."];
                continue;
            }

            if (version.Status != ScheduleVocabulary.Active)
            {
                errors[path + ".workScheduleVersionId"] = ["La plantilla de esa versión está inactiva: usa una activa."];
                continue;
            }

            var definition = Definition(version);
            if (!definition.Days.ContainsKey(shift.Day))
            {
                errors[path + ".day"] = ["Esa versión no trabaja ese día: elige un día con tramos en la versión."];
                continue;
            }

            definitions[version.Id] = definition;
        }

        return errors.Count > 0 ? Error.Validation(ErrorCodes.ValidationFailed, "Uno o más turnos de la rotación no son válidos.", errors) : definitions;
    }

    /// <summary>The definition of each version a stored rotation names: they were checked when it was saved (<see cref="Shifts"/>), and never change.</summary>
    public static Dictionary<Guid, ScheduleDefinition> Definitions(IReadOnlyDictionary<Guid, ShiftVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.Values.ToDictionary(static version => version.Id, Definition);
    }

    /// <summary>
    /// The warnings of RN-047 of a rotation (<see cref="ScheduleWarnings.OfRotation"/>, part 3b) over the days from <paramref name="from"/> to 60 days after
    /// the later of today and that day (<c>SUPUESTO</c> 11 of BLK-F2-003), with the legal values of each version of the catalogue in force over them; a
    /// <paramref name="catalogueGap"/> when the catalogue lacks one.
    /// </summary>
    /// <remarks>
    /// The decision is <see cref="ScheduleActions.Decide"/> without levels reached (<c>PA-F2-003-10</c>, conservative choice): a rotation saved on its own
    /// reaches no worker, so every finding warns and is saved only with <c>acceptWarnings</c> (D14). <c>SUPUESTO</c> of part 3e: an assignment of a rotation
    /// is evaluated the same way, because reading <c>schedule_excess_action</c> at each level it reaches needs the reach of an assignment and the policies
    /// of a level, which come with part 3i; until then its findings warn too. No finding of minors comes without a worker (<see cref="MinorScheduleRules"/>,
    /// part 3i).
    /// </remarks>
    public static async Task<Result<RotationEvaluation>> EvaluateAsync(
        ILegalParameters legal,
        ShiftRotationCycle cycle,
        IReadOnlyDictionary<Guid, ScheduleDefinition> versions,
        LocalDate from,
        LocalDate today,
        Error catalogueGap,
        CancellationToken cancellationToken)
    {
        var until = ScheduleRules.Horizon(from, today);
        if (await ScheduleRules.PeriodsAsync(legal, from, until, cancellationToken).ConfigureAwait(false) is not { } periods)
        {
            return catalogueGap;
        }

        var decision = ScheduleActions.Decide(ScheduleWarnings.OfRotation(cycle, versions, periods), []);
        if (decision.IsBlocked)
        {
            throw new InvalidOperationException("A rotation without a worker has no finding of minors, and with no level reached nothing else blocks (part 3b).");
        }

        return new RotationEvaluation(decision.Warnings, from, until);
    }

    public static ShiftRotationView View(ShiftRotation rotation, IEnumerable<ShiftRotationCrew> crews, IReadOnlyList<ScheduleWarningView>? warnings)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(crews);
        using var document = JsonDocument.Parse(rotation.PositionsJson);
        return new ShiftRotationView(
            rotation.Id,
            rotation.Name,
            rotation.CycleLengthDays,
            ScheduleRules.Text(LocalDate.FromDateOnly(rotation.AnchorDate)),
            document.RootElement.Clone(),
            rotation.Status,
            [.. crews.OrderBy(static crew => crew.CrewCode, StringComparer.Ordinal).Select(static crew => new ShiftRotationCrewView(crew.CrewCode, crew.OffsetDays))],
            warnings,
            EntityTags.Format(rotation.RowVersion));
    }

    private static ScheduleDefinition Definition(ShiftVersion version) =>
        ScheduleDefinitionJson.Parse(version.DefinitionJson).Definition
        ?? throw new InvalidOperationException($"The version {version.Id} has a definition the module does not read: it was validated when saved (part 4b).");

    private static void NameErrors(List<Error> errors, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > NameMaxLength || name.Trim() != name)
        {
            errors.Add(Invalid("name", $"El nombre lleva de 1 a {NameMaxLength} caracteres, sin espacios al inicio ni al final."));
        }
    }

    /// <summary>
    /// The crews of a rotation: at least one and at most <see cref="MaxCrews"/>, each code once, each offset from 0 to N − 1 (<c>SUPUESTO</c> 4 of the
    /// block), or to the longest cycle − 1 while N is not known.
    /// </summary>
    private static void CrewErrors(List<Error> errors, IReadOnlyList<ShiftRotationCrewDraft?>? crews, int? length)
    {
        if (crews is null || crews.Count == 0)
        {
            errors.Add(Invalid("crews", "Falta al menos una cuadrilla, con su clave y su desfase."));
            return;
        }

        if (crews.Count > MaxCrews)
        {
            errors.Add(Invalid("crews", $"Una rotación lleva a lo más {MaxCrews} cuadrillas."));
            return;
        }

        HashSet<string> codes = new(StringComparer.Ordinal);
        for (var index = 0; index < crews.Count; index++)
        {
            var path = "crews[" + index.ToString(CultureInfo.InvariantCulture) + "]";
            if (crews[index] is not { } crew)
            {
                errors.Add(Invalid(path, "Cada cuadrilla lleva su clave y su desfase."));
                continue;
            }

            if (crew.CrewCode is null || !CrewCode().IsMatch(crew.CrewCode))
            {
                errors.Add(Invalid(path + ".crewCode", "La clave de la cuadrilla lleva de 1 a 16 mayúsculas, dígitos o _, y empieza con letra o dígito."));
            }
            else if (!codes.Add(crew.CrewCode))
            {
                errors.Add(Invalid(path + ".crewCode", "Cuadrilla repetida: cada clave va una sola vez."));
            }

            var top = (length ?? ShiftRotationCycle.MaxLength) - 1;
            if (crew.OffsetDays is not { } offset || offset < 0 || offset > top)
            {
                errors.Add(Invalid(path + ".offsetDays", "El desfase es un número de días de 0 al largo del ciclo menos 1."));
            }
        }
    }

    /// <summary>
    /// A code of a crew. <c>SUPUESTO</c> of part 3e: 06 gives it <c>vc(16)</c>; it is written as the codes of the tenant (uppercase letters and digits)
    /// with <c>_</c> and no <c>-</c>, because it names the field of its crew in the audit log (<c>crew.{code}</c>, letters, digits, <c>_</c> and <c>.</c>).
    /// </summary>
    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_]{0,15}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex CrewCode();
}

internal sealed class CreateShiftRotationValidator : IValidator<CreateShiftRotationCommand>
{
    public IReadOnlyList<Error> Validate(CreateShiftRotationCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return RotationRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateShiftRotationValidator : IValidator<UpdateShiftRotationCommand>
{
    public IReadOnlyList<Error> Validate(UpdateShiftRotationCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return RotationRules.Errors(instance.Edit);
    }
}

internal sealed class ListShiftRotationsValidator : IValidator<ListShiftRotationsQuery>
{
    public IReadOnlyList<Error> Validate(ListShiftRotationsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return RotationRules.Errors(instance);
    }
}

/// <summary>
/// Writes a rotation and its crews after checking each shift against its version in the tenant, with its warnings of RN-047 over the days from today
/// (<c>SUPUESTO</c> 11 of the block) accepted by its author, and the action audited with them: 06 gives a rotation no column for its validation, so the
/// audit entry of its creation keeps it (<c>SUPUESTO</c> of part 3e). Its positions are stored in the canonical form of <see cref="ShiftRotationJson"/>.
/// </summary>
internal sealed class CreateShiftRotationHandler(SchedulingDbContext context, ILegalParameters legal, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<CreateShiftRotationCommand, ShiftRotationView>
{
    public async Task<Result<ShiftRotationView>> Handle(CreateShiftRotationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return RotationRules.OutOfScope();
        }

        var draft = command.Draft;
        var positions = RotationRules.Positions(draft.Positions);
        var shifts = RotationRules.Shifts(positions, await RotationRules.VersionsAsync(context, positions, cancellationToken).ConfigureAwait(false));
        if (shifts.IsFailure)
        {
            return shifts.Error!;
        }

        var anchor = ScheduleRules.Date(draft.AnchorDate)!.Value;
        var cycle = new ShiftRotationCycle(anchor, positions);
        var today = ScheduleRules.Today(clock);
        var evaluation = await RotationRules.EvaluateAsync(legal, cycle, shifts.Value, today, today, RotationRules.CatalogueGapToday(), cancellationToken)
            .ConfigureAwait(false);
        if (evaluation.IsFailure)
        {
            return evaluation.Error!;
        }

        if (evaluation.Value.Warnings.Count > 0 && draft.AcceptWarnings != true)
        {
            return ScheduleRules.WarningsNotAccepted(evaluation.Value.Warnings);
        }

        var now = timeProvider.GetUtcNow();
        var rotation = new ShiftRotation
        {
            Id = Guid.CreateVersion7(now),
            Name = draft.Name!,
            CycleLengthDays = (short)cycle.Length,
            AnchorDate = anchor.ToDateOnly(),
            PositionsJson = ShiftRotationJson.Canonical(positions),
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        List<ShiftRotationCrew> crews =
        [
            .. draft.Crews!.Select(crew => new ShiftRotationCrew { ShiftRotationId = rotation.Id, CrewCode = crew!.CrewCode!, OffsetDays = (short)crew.OffsetDays!.Value }),
        ];
        context.ShiftRotations.Add(rotation);
        context.ShiftRotationCrews.AddRange(crews);
        var changes = SchedulingAudit.ShiftRotation.Changes(context.Entry(rotation));
        foreach (var crew in crews)
        {
            changes.AddRange(SchedulingAudit.Crew(context.Entry(crew)));
        }

        changes.AddRange(SchedulingAudit.Validation(evaluation.Value.From, evaluation.Value.To, evaluation.Value.Warnings, command.Author));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(SchedulingAudit.Actions.ShiftRotationCreated, SchedulingAudit.Entities.ShiftRotation, rotation.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return RotationRules.View(rotation, crews, [.. evaluation.Value.Warnings.Select(ScheduleRules.View)]);
    }
}

/// <summary>
/// Changes the name and the status of a rotation and adds the crews that are new (<c>SUPUESTO</c> 9 of the block, until <c>PA-F2-003-4</c>): its cycle is
/// not part of the change, every crew it has must come again with its offset (409 otherwise), and each new offset is less than N. Adding crews needs no
/// new evaluation of RN-047, which already covered every seven days of the cycle from any position (<c>SUPUESTO</c> 6 and 14). The rotation is stamped with
/// every change, so its <c>ETag</c> moves even when only crews join; a <c>PUT</c> that repeats it writes nothing.
/// </summary>
internal sealed class UpdateShiftRotationHandler(SchedulingDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateShiftRotationCommand, ShiftRotationView>
{
    public async Task<Result<ShiftRotationView>> Handle(UpdateShiftRotationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return RotationRules.OutOfScope();
        }

        var rotation = await context.ShiftRotations.SingleOrDefaultAsync(row => row.Id == command.ShiftRotationId, cancellationToken).ConfigureAwait(false);
        if (rotation is null)
        {
            return RotationRules.NotFound();
        }

        if (RotationRules.Expect(rotation, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var crews = await context.ShiftRotationCrews.Where(crew => crew.ShiftRotationId == rotation.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var edit = command.Edit;
        var given = edit.Crews!.Select(static crew => crew!).ToList();
        var offsets = given.ToDictionary(static crew => crew.CrewCode!, static crew => crew.OffsetDays!.Value, StringComparer.Ordinal);
        if (crews.Exists(crew => !offsets.TryGetValue(crew.CrewCode, out var offset) || offset != crew.OffsetDays))
        {
            return RotationRules.CrewImmutable();
        }

        var known = crews.Select(static crew => crew.CrewCode).ToHashSet(StringComparer.Ordinal);
        List<ShiftRotationCrew> added = [];
        for (var index = 0; index < given.Count; index++)
        {
            var crew = given[index];
            if (known.Contains(crew.CrewCode!))
            {
                continue;
            }

            if (crew.OffsetDays!.Value >= rotation.CycleLengthDays)
            {
                return RotationRules.Invalid(
                    "crews[" + index.ToString(CultureInfo.InvariantCulture) + "].offsetDays", "El desfase es un número de días de 0 al largo del ciclo menos 1.");
            }

            added.Add(new ShiftRotationCrew { ShiftRotationId = rotation.Id, CrewCode = crew.CrewCode!, OffsetDays = (short)crew.OffsetDays.Value });
        }

        rotation.Name = edit.Name!;
        rotation.Status = edit.Status!;
        context.ShiftRotationCrews.AddRange(added);
        var changes = SchedulingAudit.ShiftRotation.Changes(context.Entry(rotation));
        foreach (var crew in added)
        {
            changes.AddRange(SchedulingAudit.Crew(context.Entry(crew)));
        }

        if (context.ChangeTracker.HasChanges())
        {
            rotation.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            rotation.UpdatedByUserId = command.Author;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return RotationRules.Stale();
            }
            catch (DbUpdateException exception) when (ScheduleRules.IsDuplicateKey(exception))
            {
                // Another change added the same crew first: the rotation is no longer the one read.
                return RotationRules.Stale();
            }
        }

        await audit.RecordAsync(SchedulingAudit.Actions.ShiftRotationUpdated, SchedulingAudit.Entities.ShiftRotation, rotation.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return RotationRules.View(rotation, [.. crews, .. added], warnings: null);
    }
}

internal sealed class GetShiftRotationHandler(SchedulingDbContext context) : IQueryHandler<GetShiftRotationQuery, ShiftRotationView>
{
    public async Task<Result<ShiftRotationView>> Handle(GetShiftRotationQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rotation = await context.ShiftRotations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.ShiftRotationId, cancellationToken).ConfigureAwait(false);
        if (rotation is null)
        {
            return RotationRules.NotFound();
        }

        var crews = await context.ShiftRotationCrews.AsNoTracking().Where(crew => crew.ShiftRotationId == rotation.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return RotationRules.View(rotation, crews, warnings: null);
    }
}

/// <summary>
/// The rotations by name and id, each with its crews. A rotation holds no data of workers (ids of versions and codes of crews): whoever has
/// <c>Policy.View</c> reads them all, as the templates.
/// </summary>
internal sealed class ListShiftRotationsHandler(SchedulingDbContext context) : IQueryHandler<ListShiftRotationsQuery, ShiftRotationPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListShiftRotationsQuery query) => query.Status is { } status ? "status=" + status : "";

    public async Task<Result<ShiftRotationPage>> Handle(ListShiftRotationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var rotations = context.ShiftRotations.AsNoTracking();
        if (query.Status is { } status)
        {
            rotations = rotations.Where(rotation => rotation.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            rotations = rotations.Where(rotation => rotation.Name.CompareTo(after.Name) > 0 || (rotation.Name == after.Name && rotation.Id > after.Id));
        }

        var page = await rotations.OrderBy(static rotation => rotation.Name).ThenBy(static rotation => rotation.Id).Take(limit + 1).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var ids = items.Select(static rotation => rotation.Id).ToList();
        var crews = (await context.ShiftRotationCrews.AsNoTracking().Where(crew => ids.Contains(crew.ShiftRotationId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(static crew => crew.ShiftRotationId);
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new ShiftRotationPage([.. items.Select(rotation => RotationRules.View(rotation, crews[rotation.Id], warnings: null))], next);
    }
}
