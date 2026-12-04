using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Scheduling.Schedules.ScheduleVocabulary;

namespace Jornada.Modules.Scheduling.Schedules;

/// <summary>A new template with its first version (RF-TUR-001).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateWorkScheduleCommand(UserId Author, EmployeeScope Scope, WorkScheduleDraft Draft) : ICommand<WorkScheduleView>;

/// <summary>A new version of a template from its first day, which closes the last one (RF-TUR-001 CA2).</summary>
/// <param name="Author">Who adds it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="WorkScheduleId">The template.</param>
/// <param name="Draft">The version.</param>
internal sealed record AddWorkScheduleVersionCommand(UserId Author, EmployeeScope Scope, Guid WorkScheduleId, WorkScheduleVersionDraft Draft)
    : ICommand<WorkScheduleView>;

/// <summary>One template with its versions.</summary>
/// <param name="WorkScheduleId">The template.</param>
internal sealed record GetWorkScheduleQuery(Guid WorkScheduleId) : IQuery<WorkScheduleView>;

/// <summary>The templates of the tenant by name, by pages of a cursor.</summary>
/// <param name="Kind">Only the templates of this kind.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListWorkSchedulesQuery(string? Kind, int? Limit, string? Cursor) : IQuery<WorkSchedulePage>;

/// <summary>What a version gets when it is saved: its figures and its warnings of RN-047 over the days evaluated.</summary>
/// <param name="Figures">Its type of workday and its minutes (<see cref="ScheduleFigures.Of"/>).</param>
/// <param name="Warnings">What it exceeds of the law (<see cref="ScheduleWarnings.Of"/>).</param>
/// <param name="From">The first day evaluated: its first day.</param>
/// <param name="To">The last day evaluated: 60 days after the later of today and its first day.</param>
internal sealed record Evaluation(VersionFigures Figures, IReadOnlyList<ScheduleWarning> Warnings, LocalDate From, LocalDate To);

/// <summary>The shape of a template and of a version; never the values in the messages.</summary>
internal static partial class ScheduleRules
{
    /// <summary>The longest name (06: <c>nvc(200)</c>).</summary>
    public const int NameMaxLength = 200;

    private static readonly LocalDatePattern DateText = LocalDatePattern.Iso;

    /// <summary>The definition an <c>Unscheduled</c> template stores: no day worked.</summary>
    public const string UnscheduledJson = """{"days":{}}""";

    public static List<Error> Errors(WorkScheduleDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la plantilla de horario.")];
        }

        List<Error> errors = [];
        if (draft.Code is null || !Code().IsMatch(draft.Code))
        {
            errors.Add(Invalid("code", "La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito."));
        }

        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Length > NameMaxLength || draft.Name.Trim() != draft.Name)
        {
            errors.Add(Invalid("name", $"El nombre lleva de 1 a {NameMaxLength} caracteres, sin espacios al inicio ni al final."));
        }

        if (draft.Kind == Flexible)
        {
            errors.Add(Invalid("kind", "Los horarios flexibles todavía no se pueden capturar: usa Fixed, WeeklyVariable o Unscheduled."));
        }
        else if (draft.Kind is null || !WritableKinds.Contains(draft.Kind, StringComparer.Ordinal))
        {
            errors.Add(Invalid("kind", "El tipo es Fixed, WeeklyVariable o Unscheduled."));
        }

        DateErrors(errors, draft.ValidFrom);
        if (draft.Kind is { } kind && WritableKinds.Contains(kind, StringComparer.Ordinal))
        {
            errors.AddRange(DefinitionErrors(kind, draft.Definition));
        }

        return errors;
    }

    public static List<Error> Errors(WorkScheduleVersionDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la versión de la plantilla.")];
        }

        List<Error> errors = [];
        DateErrors(errors, draft.ValidFrom);

        // Whether the template takes a definition at all depends on its kind, which the handler reads (DefinitionErrors).
        if (draft.Definition is { ValueKind: not JsonValueKind.Null } definition)
        {
            errors.AddRange(Read(definition).Errors);
        }

        return errors;
    }

    /// <summary>
    /// What is wrong with the definition of a template of <paramref name="kind"/>: an <c>Unscheduled</c> one takes none; the others take one that
    /// <see cref="ScheduleDefinitionJson"/> reads, and a <c>Fixed</c> one has the same hours every day worked.
    /// </summary>
    public static List<Error> DefinitionErrors(string kind, JsonElement? definition)
    {
        var given = definition is { ValueKind: not JsonValueKind.Null };
        if (kind == Unscheduled)
        {
            return given ? [Invalid("definition", "Una plantilla sin horario (Unscheduled) no lleva definición.")] : [];
        }

        if (!given)
        {
            return [Invalid("definition", "Falta la definición de los días de la plantilla.")];
        }

        var reading = Read(definition!.Value);
        if (reading.Definition is { } read && kind == Fixed && !ScheduleFigures.SameEveryDay(read))
        {
            return [Invalid("kind", "Una plantilla fija (Fixed) tiene las mismas horas cada día trabajado; con días distintos es WeeklyVariable.")];
        }

        return reading.Errors;
    }

    /// <summary>The definition of a draft already validated (null for an <c>Unscheduled</c> template), and the text the version stores.</summary>
    public static (ScheduleDefinition Definition, string Json) Definition(string kind, JsonElement? definition) =>
        kind == Unscheduled
            ? (ScheduleFigures.Unscheduled, UnscheduledJson)
            : (ScheduleDefinitionJson.Parse(definition!.Value.GetRawText()).Definition!, JsonSerializer.Serialize(definition.Value));

    /// <summary>A date written exactly as ISO 8601 (<c>yyyy-MM-dd</c>), between 1900 and 9998; null otherwise.</summary>
    public static LocalDate? Date(string? text) =>
        text is not null && DateText.Parse(text) is { Success: true } parsed && DateText.Format(parsed.Value) == text && parsed.Value.Year is >= 1900 and <= 9998
            ? parsed.Value
            : null;

    public static string Text(LocalDate date) => DateText.Format(date);

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La plantilla de horario no existe.");

    public static Error CodeTaken() => Error.Conflict(DuplicateWorkScheduleCode, "Ya existe una plantilla de horario con esa clave en tu organización.");

    /// <summary>
    /// The 403 of a caller whose scope is smaller than the tenant. SUPUESTO: a template is an object of the whole tenant that any worker may come to have,
    /// so only a scope over the whole tenant creates one or adds a version (as with the teams of BLK-F1-002); a scoped human resources reads them.
    /// </summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "Solo un alcance sobre toda la organización crea plantillas de horario o les agrega versiones: puedes consultarlas.");

    /// <summary>The 409 of two versions added to the same template at once: the other one saved first.</summary>
    public static Error Busy() =>
        Error.Conflict(WorkScheduleBusy, "Otra persona agregó una versión a la plantilla al mismo tiempo: vuelve a consultarla y repite el cambio.");

    /// <summary>Whether a save failed on a unique key (another request took the same value between the check and the insert).</summary>
    public static bool IsDuplicateKey(DbUpdateException exception) => exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>
    /// The figures of a version (<see cref="ScheduleFigures.Of"/>) and its warnings of RN-047 (<see cref="ScheduleWarnings.Of"/>), with the legal values
    /// in force over the days evaluated (AI-01 §4, invariant 7: never constants); a 400 on <c>validFrom</c> when the catalogue lacks one of them. A template
    /// with no day worked needs none and has no warning.
    /// </summary>
    /// <param name="legal">The catalogue.</param>
    /// <param name="definition">The definition of the version.</param>
    /// <param name="validFrom">Its first day.</param>
    /// <param name="today">Today: the days evaluated reach 60 days after the later of today and <paramref name="validFrom"/> (RN-047).</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static async Task<Result<Evaluation>> EvaluateAsync(
        ILegalParameters legal, ScheduleDefinition definition, LocalDate validFrom, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Days.Count == 0)
        {
            return new Evaluation(ScheduleFigures.Of(definition, validFrom, NoNight, Duration.Zero), [], validFrom, validFrom);
        }

        var until = LocalDate.Max(validFrom, today).PlusDays(WarningHorizonDays);
        List<ScheduleLimits> periods = [];
        for (var day = validFrom; day <= until;)
        {
            var values = new Dictionary<string, LegalParameterValue>(StringComparer.Ordinal);
            foreach (var key in LimitKeys)
            {
                if (await legal.GetAsync(key, day, cancellationToken).ConfigureAwait(false) is not { } value)
                {
                    return Invalid(
                        "validFrom",
                        "El catálogo normativo no tiene vigentes en esa fecha los parámetros que clasifican y validan la jornada (RN-045, RN-047): elige una fecha posterior.");
                }

                values[key] = value;
            }

            periods.Add(Limits(day, values));

            // Not the ValidTo of the values in force: a set published later that opens inside them wins from its first day (RN-222, MAJOR of #126).
            LocalDate? next = null;
            foreach (var key in LimitKeys)
            {
                if (await legal.GetNextChangeAsync(key, day, cancellationToken).ConfigureAwait(false) is { } change && (next is not { } earliest || change < earliest))
                {
                    next = change;
                }
            }

            if (next is not { } following)
            {
                break;
            }

            day = following;
        }

        var first = periods[0];
        return new Evaluation(
            ScheduleFigures.Of(definition, validFrom, first.Night, first.MixedNightThreshold), ScheduleWarnings.Of(definition, periods), validFrom, until);
    }

    /// <summary>The 400 of a version with warnings saved without <c>acceptWarnings</c>: each warning, so that the person reads them before accepting.</summary>
    public static Error WarningsNotAccepted(IReadOnlyList<ScheduleWarning> warnings) => Error.Validation(
        ScheduleWarningsNotAccepted,
        "El horario excede lo que permite la LFT: revisa las advertencias y, si las aceptas, vuelve a guardarlo con acceptWarnings.",
        new Dictionary<string, string[]>(StringComparer.Ordinal) { ["acceptWarnings"] = [.. warnings.Select(static warning => warning.Message)] });

    /// <summary>What a version stores of its validation (06 <c>ValidationResultJson</c>): the days evaluated and each warning.</summary>
    public static string ValidationJson(Evaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        var warnings = new JsonArray();
        foreach (var warning in evaluation.Warnings)
        {
            var item = new JsonObject { ["code"] = warning.Code, ["legalBasis"] = warning.LegalBasis };
            if (warning.Day is { } day)
            {
                item["day"] = day;
            }

            item["from"] = Text(warning.From);
            item["message"] = warning.Message;
            warnings.Add(item);
        }

        return new JsonObject { ["evaluatedFrom"] = Text(evaluation.From), ["evaluatedTo"] = Text(evaluation.To), ["warnings"] = warnings }.ToJsonString();
    }

    /// <summary>The view of a template with its versions in order.</summary>
    public static WorkScheduleView View(WorkSchedule schedule, IEnumerable<WorkScheduleVersion> versions) =>
        new(schedule.Id, schedule.Code, schedule.Name, schedule.Kind, schedule.Status, [.. versions.OrderBy(static version => version.VersionNumber).Select(version => View(schedule, version))]);

    /// <summary>The view of a version: its stored definition and figures, and S_d of each day computed again from the definition (no parameter needed).</summary>
    public static WorkScheduleVersionView View(WorkSchedule schedule, WorkScheduleVersion version)
    {
        using var document = JsonDocument.Parse(version.DefinitionJson);
        var definition = schedule.Kind == Unscheduled ? ScheduleFigures.Unscheduled : ScheduleDefinitionJson.Parse(version.DefinitionJson).Definition!;
        var daily = ScheduleFigures.DailyMinutes(definition, LocalDate.FromDateOnly(version.ValidFrom));
        return new WorkScheduleVersionView(
            version.VersionNumber,
            Text(LocalDate.FromDateOnly(version.ValidFrom)),
            version.ValidTo is { } validTo ? Text(LocalDate.FromDateOnly(validTo)) : null,
            document.RootElement.Clone(),
            version.ScheduledWorkdayType,
            version.WeeklyScheduledMinutes,
            DayNames.Select(static (name, index) => (Name: name, Day: (IsoDayOfWeek)(index + 1)))
                .Where(pair => daily.ContainsKey(pair.Day))
                .ToDictionary(static pair => pair.Name, pair => daily[pair.Day], StringComparer.Ordinal),
            Warnings(version.ValidationResultJson),
            version.AcceptedWarningsByUserId?.Value);
    }

    /// <summary>The warnings a version was saved with, read from its <c>ValidationResultJson</c>; none when it has no validation.</summary>
    private static List<ScheduleWarningView> Warnings(string? validation)
    {
        if (validation is null)
        {
            return [];
        }

        using var document = JsonDocument.Parse(validation);
        return
        [
            .. document.RootElement.GetProperty("warnings").EnumerateArray().Select(static warning => new ScheduleWarningView(
                warning.GetProperty("code").GetString()!,
                warning.GetProperty("legalBasis").GetString()!,
                warning.TryGetProperty("day", out var day) ? day.GetString() : null,
                warning.GetProperty("from").GetString()!,
                warning.GetProperty("message").GetString()!)),
        ];
    }

    /// <summary>
    /// A new version row with what was computed from its definition and its validation: a template with no day worked has none, and a version with
    /// warnings records who accepted them.
    /// </summary>
    public static WorkScheduleVersion Version(Guid id, Guid scheduleId, int number, LocalDate validFrom, string json, Evaluation evaluation, UserId author) => new()
    {
        Id = id,
        WorkScheduleId = scheduleId,
        VersionNumber = number,
        ValidFrom = validFrom.ToDateOnly(),
        DefinitionJson = json,
        ScheduledWorkdayType = evaluation.Figures.ScheduledWorkdayType.ToString(),
        WeeklyScheduledMinutes = evaluation.Figures.WeeklyScheduledMinutes,
        ValidationResultJson = evaluation.Figures.DailyScheduledMinutes.Count == 0 ? null : ValidationJson(evaluation),
        AcceptedWarningsByUserId = evaluation.Warnings.Count == 0 ? null : author,
    };

    /// <summary>The values of the catalogue a version is validated with (<see cref="ScheduleLimits"/>).</summary>
    private static readonly string[] LimitKeys =
    [
        LegalParameterKeys.ShiftWindowNight, LegalParameterKeys.MixedNightThresholdHours, LegalParameterKeys.DailyMaxHoursDay,
        LegalParameterKeys.DailyMaxHoursNight, LegalParameterKeys.DailyMaxHoursMixed, LegalParameterKeys.WeeklyMaxOrdinaryHours,
        LegalParameterKeys.MinBreakContinuousShiftMinutes, LegalParameterKeys.WeeklyRestDaysPer6Worked,
    ];

    /// <summary>The days after the later of today and the first day of a version that its validation reaches (RN-047: "los próximos 60 días").</summary>
    private const int WarningHorizonDays = 60;

    /// <summary>
    /// Today, in UTC: a template has no zone, and a day more or less at the end of the 60 days of RN-047 changes nothing that a version of a later day
    /// would not show.
    /// </summary>
    public static LocalDate Today(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.GetCurrentInstant().InUtc().Date;
    }

    private static ScheduleLimits Limits(LocalDate from, Dictionary<string, LegalParameterValue> values) => new(
        from,
        NightWindow.FromParameter(values[LegalParameterKeys.ShiftWindowNight].Value),
        Hours(values[LegalParameterKeys.MixedNightThresholdHours]),
        Hours(values[LegalParameterKeys.DailyMaxHoursDay]),
        Hours(values[LegalParameterKeys.DailyMaxHoursNight]),
        Hours(values[LegalParameterKeys.DailyMaxHoursMixed]),
        Hours(values[LegalParameterKeys.WeeklyMaxOrdinaryHours]),
        (int)Number(values[LegalParameterKeys.MinBreakContinuousShiftMinutes]),
        (int)Number(values[LegalParameterKeys.WeeklyRestDaysPer6Worked]));

    private static Duration Hours(LegalParameterValue value) => Duration.FromSeconds((long)decimal.Round(Number(value) * 3_600m));

    private static decimal Number(LegalParameterValue value) =>
        value.AsDecimal() ?? throw new InvalidOperationException($"The legal parameter {value.Key} is not a number: the catalogue is wrong.");

    /// <summary>A night window that never matters: a template with no day worked has no minute to classify.</summary>
    private static readonly NightWindow NoNight = new(new LocalTime(20, 0), new LocalTime(6, 0));

    private static void DateErrors(List<Error> errors, string? validFrom)
    {
        if (Date(validFrom) is null)
        {
            errors.Add(Invalid("validFrom", "La fecha de inicio va en formato AAAA-MM-DD, entre 1900 y 9998."));
        }
    }

    /// <summary>The definition read by <see cref="ScheduleDefinitionJson"/>, with its errors on <c>definition.{path}</c>.</summary>
    private static (ScheduleDefinition? Definition, List<Error> Errors) Read(JsonElement definition)
    {
        var reading = ScheduleDefinitionJson.Parse(definition.GetRawText());
        return (reading.Definition, [.. reading.Errors.Select(static error => Invalid(error.Path.Length == 0 ? "definition" : "definition." + error.Path, error.Message))]);
    }

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9_-]{0,31}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Code();
}

internal sealed class CreateWorkScheduleValidator : IValidator<CreateWorkScheduleCommand>
{
    public IReadOnlyList<Error> Validate(CreateWorkScheduleCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return ScheduleRules.Errors(instance.Draft);
    }
}

internal sealed class AddWorkScheduleVersionValidator : IValidator<AddWorkScheduleVersionCommand>
{
    public IReadOnlyList<Error> Validate(AddWorkScheduleVersionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return ScheduleRules.Errors(instance.Draft);
    }
}

internal sealed class ListWorkSchedulesValidator : IValidator<ListWorkSchedulesQuery>
{
    public IReadOnlyList<Error> Validate(ListWorkSchedulesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Kind is not null && !Kinds.Contains(instance.Kind, StringComparer.Ordinal))
        {
            errors.Add(ScheduleRules.Invalid("kind", "El tipo es Fixed, WeeklyVariable, Flexible o Unscheduled."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(ScheduleRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, ListWorkSchedulesHandler.Filters(instance)) is null)
        {
            errors.Add(ScheduleRules.Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }
}

/// <summary>
/// Writes the template and its first version, with its figures computed (RN-045, RN-040), its warnings of RN-047 accepted by its author, and the
/// action audited.
/// </summary>
internal sealed class CreateWorkScheduleHandler(SchedulingDbContext context, ILegalParameters legal, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<CreateWorkScheduleCommand, WorkScheduleView>
{
    public async Task<Result<WorkScheduleView>> Handle(CreateWorkScheduleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return ScheduleRules.OutOfScope();
        }

        var draft = command.Draft;
        var validFrom = ScheduleRules.Date(draft.ValidFrom)!.Value;
        var (definition, json) = ScheduleRules.Definition(draft.Kind!, draft.Definition);
        var evaluation = await ScheduleRules.EvaluateAsync(legal, definition, validFrom, ScheduleRules.Today(clock), cancellationToken).ConfigureAwait(false);
        if (evaluation.IsFailure)
        {
            return evaluation.Error!;
        }

        if (evaluation.Value.Warnings.Count > 0 && draft.AcceptWarnings != true)
        {
            return ScheduleRules.WarningsNotAccepted(evaluation.Value.Warnings);
        }

        if (await context.WorkSchedules.AnyAsync(schedule => schedule.Code == draft.Code, cancellationToken).ConfigureAwait(false))
        {
            return ScheduleRules.CodeTaken();
        }

        var now = timeProvider.GetUtcNow();
        var schedule = new WorkSchedule
        {
            Id = Guid.CreateVersion7(now),
            Code = draft.Code!,
            Name = draft.Name!,
            Kind = draft.Kind!,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        var version = ScheduleRules.Version(Guid.CreateVersion7(now), schedule.Id, 1, validFrom, json, evaluation.Value, command.Author);
        context.WorkSchedules.Add(schedule);
        context.WorkScheduleVersions.Add(version);
        var changes = SchedulingAudit.WorkSchedule.Changes(context.Entry(schedule));
        changes.AddRange(SchedulingAudit.Version(context.Entry(version)));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (ScheduleRules.IsDuplicateKey(exception))
        {
            return ScheduleRules.CodeTaken();
        }

        await audit.RecordAsync(SchedulingAudit.Actions.WorkScheduleCreated, SchedulingAudit.Entities.WorkSchedule, schedule.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return ScheduleRules.View(schedule, [version]);
    }
}

/// <summary>
/// Adds a version after the last one: it starts after the first day of the last one, which it closes (its <c>ValidTo</c>, the only column of a version
/// that changes, 06 §5.1). The template is stamped with it, so two versions added at once do not both save (its <c>RowVersion</c>, and the unique
/// number of the version). SUPUESTO: the first day may be in the past (RN-223 recalculates from the start of a change of schedule; the closed periods of
/// RN-224 come with BLK-F2).
/// </summary>
internal sealed class AddWorkScheduleVersionHandler(SchedulingDbContext context, ILegalParameters legal, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<AddWorkScheduleVersionCommand, WorkScheduleView>
{
    public async Task<Result<WorkScheduleView>> Handle(AddWorkScheduleVersionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return ScheduleRules.OutOfScope();
        }

        var schedule = await context.WorkSchedules.SingleOrDefaultAsync(row => row.Id == command.WorkScheduleId, cancellationToken).ConfigureAwait(false);
        if (schedule is null)
        {
            return ScheduleRules.NotFound();
        }

        var draft = command.Draft;
        if (ScheduleRules.DefinitionErrors(schedule.Kind, draft.Definition) is [var invalid, ..])
        {
            return invalid;
        }

        var versions = await context.WorkScheduleVersions.Where(version => version.WorkScheduleId == schedule.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var last = versions.MaxBy(static version => version.VersionNumber)!;
        var validFrom = ScheduleRules.Date(draft.ValidFrom)!.Value;
        if (validFrom <= LocalDate.FromDateOnly(last.ValidFrom))
        {
            return Error.Conflict(EffectiveDateConflict, "La versión nueva empieza después del primer día de la última versión: el historial no se reescribe.");
        }

        var (definition, json) = ScheduleRules.Definition(schedule.Kind, draft.Definition);
        var evaluation = await ScheduleRules.EvaluateAsync(legal, definition, validFrom, ScheduleRules.Today(clock), cancellationToken).ConfigureAwait(false);
        if (evaluation.IsFailure)
        {
            return evaluation.Error!;
        }

        if (evaluation.Value.Warnings.Count > 0 && draft.AcceptWarnings != true)
        {
            return ScheduleRules.WarningsNotAccepted(evaluation.Value.Warnings);
        }

        var now = timeProvider.GetUtcNow();
        last.ValidTo = validFrom.ToDateOnly();
        var version = ScheduleRules.Version(Guid.CreateVersion7(now), schedule.Id, last.VersionNumber + 1, validFrom, json, evaluation.Value, command.Author);
        context.WorkScheduleVersions.Add(version);
        schedule.UpdatedAtUtc = now.UtcDateTime;
        schedule.UpdatedByUserId = command.Author;
        var changes = SchedulingAudit.Version(context.Entry(last));
        changes.AddRange(SchedulingAudit.Version(context.Entry(version)));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ScheduleRules.Busy();
        }
        catch (DbUpdateException exception) when (ScheduleRules.IsDuplicateKey(exception))
        {
            return ScheduleRules.Busy();
        }

        await audit.RecordAsync(SchedulingAudit.Actions.WorkScheduleVersionAdded, SchedulingAudit.Entities.WorkSchedule, schedule.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        versions.Add(version);
        return ScheduleRules.View(schedule, versions);
    }
}

internal sealed class GetWorkScheduleHandler(SchedulingDbContext context) : IQueryHandler<GetWorkScheduleQuery, WorkScheduleView>
{
    public async Task<Result<WorkScheduleView>> Handle(GetWorkScheduleQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var schedule = await context.WorkSchedules.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.WorkScheduleId, cancellationToken).ConfigureAwait(false);
        if (schedule is null)
        {
            return ScheduleRules.NotFound();
        }

        var versions = await context.WorkScheduleVersions.AsNoTracking().Where(version => version.WorkScheduleId == schedule.Id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return ScheduleRules.View(schedule, versions);
    }
}

/// <summary>The templates by name and id, each with its last version. A template holds no data of workers: whoever has <c>Policy.View</c> reads them all.</summary>
internal sealed class ListWorkSchedulesHandler(SchedulingDbContext context) : IQueryHandler<ListWorkSchedulesQuery, WorkSchedulePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListWorkSchedulesQuery query) => query.Kind is { } kind ? "kind=" + kind : "";

    public async Task<Result<WorkSchedulePage>> Handle(ListWorkSchedulesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var schedules = context.WorkSchedules.AsNoTracking();
        if (query.Kind is { } kind)
        {
            schedules = schedules.Where(schedule => schedule.Kind == kind);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            schedules = schedules.Where(schedule => schedule.Name.CompareTo(after.Name) > 0 || (schedule.Name == after.Name && schedule.Id > after.Id));
        }

        var page = await schedules.OrderBy(static schedule => schedule.Name).ThenBy(static schedule => schedule.Id).Take(limit + 1).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var ids = items.Select(static schedule => schedule.Id).ToList();
        var lastVersions = await context.WorkScheduleVersions.AsNoTracking()
            .Where(version => ids.Contains(version.WorkScheduleId)
                && !context.WorkScheduleVersions.Any(later => later.WorkScheduleId == version.WorkScheduleId && later.VersionNumber > version.VersionNumber))
            .ToDictionaryAsync(static version => version.WorkScheduleId, cancellationToken)
            .ConfigureAwait(false);
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new WorkSchedulePage(
            [.. items.Select(schedule => new WorkScheduleSummary(
                schedule.Id, schedule.Code, schedule.Name, schedule.Kind, schedule.Status, ScheduleRules.View(schedule, lastVersions[schedule.Id])))],
            next);
    }
}
