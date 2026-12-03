using System.Text.Json;
using Jornada.Application;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>A new version of the catalogue, as a draft (RF-PLT-008): it takes effect only after two approvals by different people and its publication.</summary>
/// <param name="Author">Who creates it (a platform administrator).</param>
/// <param name="Draft">Its rows and days.</param>
internal sealed record CreateRegulatoryParameterSetCommand(UserId Author, RegulatoryParameterSetDraft Draft) : ICommand<RegulatoryParameterSetDetail>;

/// <summary>
/// The shape of a version: a code, a source, rows in the format of 01 §5 (key, JSON value, a non-empty half-open validity, level, direction, basis and
/// source) and days of mandatory rest (a national day, or the local election of a state with its INEGI code). Two versions of the same key may not
/// overlap inside one set, and a day may not repeat: the set must say one thing for each day.
/// </summary>
internal sealed class CreateRegulatoryParameterSetValidator : IValidator<CreateRegulatoryParameterSetCommand>
{
    public IReadOnlyList<Error> Validate(CreateRegulatoryParameterSetCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [];
        if (draft is null)
        {
            return [Invalid("body", "Falta la versión del catálogo.")];
        }

        if (draft.Code is null || !CodePattern().IsMatch(draft.Code))
        {
            errors.Add(Invalid("code", "El código lleva de 1 a 64 mayúsculas, dígitos o guiones, y empieza con letra o dígito (por ejemplo, LFT-2027-01)."));
        }

        Text(errors, "description", draft.Description, 400, "La descripción");
        Text(errors, "sourceRef", draft.SourceRef, 400, "La fuente legal");
        var parameters = draft.Parameters ?? [];
        var holidays = draft.Holidays ?? [];
        if (parameters.Count == 0 && holidays.Count == 0)
        {
            errors.Add(Invalid("parameters", "La versión debe traer al menos un parámetro o un día de descanso."));
        }

        if (parameters.Count > MaxParameters)
        {
            errors.Add(Invalid("parameters", $"Una versión lleva a lo más {MaxParameters} parámetros."));
        }

        if (holidays.Count > MaxHolidays)
        {
            errors.Add(Invalid("holidays", $"Una versión lleva a lo más {MaxHolidays} días de descanso."));
        }

        var versions = new List<(string Key, LocalDate From, LocalDate? To, int Index)>();
        for (var index = 0; index < parameters.Count; index++)
        {
            if (ValidateParameter(errors, parameters[index], index) is { } version)
            {
                versions.Add((version.Key, version.From, version.To, index));
            }
        }

        // Two versions of the same key that share a day would make the set ambiguous for that day.
        foreach (var group in versions.GroupBy(static version => version.Key, StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(static version => version.From).ToList();
            for (var next = 1; next < ordered.Count; next++)
            {
                if (ordered[next - 1].To is not { } previousEnd || previousEnd > ordered[next].From)
                {
                    errors.Add(Invalid($"parameters[{ordered[next].Index}].validFrom", $"La clave {group.Key} tiene dos versiones que se traslapan en esta versión del catálogo."));
                }
            }
        }

        var days = new HashSet<(LocalDate, string, string?)>();
        for (var index = 0; index < holidays.Count; index++)
        {
            if (ValidateHoliday(errors, holidays[index], index) is { } day && !days.Add(day))
            {
                errors.Add(Invalid($"holidays[{index}]", "El día de descanso se repite (misma fecha, clave y entidad)."));
            }
        }

        return errors;
    }

    private static (string Key, LocalDate From, LocalDate? To)? ValidateParameter(List<Error> errors, RegulatoryParameterDraft? parameter, int index)
    {
        var field = $"parameters[{index}]";
        if (parameter is null)
        {
            errors.Add(Invalid(field, "Falta el parámetro."));
            return null;
        }

        var valid = true;
        if (parameter.Key is null || !KeyPattern().IsMatch(parameter.Key))
        {
            errors.Add(Invalid($"{field}.key", "La clave lleva de 1 a 96 minúsculas, dígitos, guiones bajos o puntos, y empieza con letra (por ejemplo, weekly_max_ordinary_hours)."));
            valid = false;
        }

        if (parameter.Value.ValueKind == JsonValueKind.Undefined)
        {
            errors.Add(Invalid($"{field}.value", "Falta el valor (cualquier valor JSON; null si todavía no tiene)."));
        }

        var from = Date(parameter.ValidFrom);
        if (from is null)
        {
            errors.Add(Invalid($"{field}.validFrom", "El inicio de la vigencia es una fecha ISO (aaaa-mm-dd) entre 1970 y 9998."));
            valid = false;
        }

        LocalDate? to = null;
        if (parameter.ValidTo is not null)
        {
            to = Date(parameter.ValidTo);
            if (to is null || (from is { } start && to <= start))
            {
                errors.Add(Invalid($"{field}.validTo", "El fin de la vigencia es el primer día sin ella: una fecha ISO posterior al inicio."));
                valid = false;
            }
        }

        if (parameter.Level is null || !Levels.Contains(parameter.Level, StringComparer.Ordinal))
        {
            errors.Add(Invalid($"{field}.level", "El nivel es F (fijo), M (mínimo), S (STPS pendiente) o I (informativo)."));
        }

        if (parameter.ImprovementDirection is not null && !Directions.Contains(parameter.ImprovementDirection, StringComparer.Ordinal))
        {
            errors.Add(Invalid($"{field}.improvementDirection", "La dirección de mejora es Lower, Higher o None."));
        }

        Text(errors, $"{field}.legalBasis", parameter.LegalBasis, 200, "El fundamento");
        Text(errors, $"{field}.sourceRef", parameter.SourceRef, 400, "La fuente");
        return valid ? (parameter.Key!, from!.Value, to) : null;
    }

    private static (LocalDate, string, string?)? ValidateHoliday(List<Error> errors, StatutoryHolidayDraft? holiday, int index)
    {
        var field = $"holidays[{index}]";
        if (holiday is null)
        {
            errors.Add(Invalid(field, "Falta el día de descanso."));
            return null;
        }

        var valid = true;
        var date = Date(holiday.Date);
        if (date is null)
        {
            errors.Add(Invalid($"{field}.date", "La fecha es una fecha ISO (aaaa-mm-dd)."));
            valid = false;
        }

        if (holiday.Key is null || !HolidayKeyPattern().IsMatch(holiday.Key))
        {
            errors.Add(Invalid($"{field}.key", "La clave es la de su regla del art. 74 (holiday.election, holiday.new_year…)."));
            valid = false;
        }

        if (holiday.StateCode is not null && (!StateCodePattern().IsMatch(holiday.StateCode) || !holiday.IsElection))
        {
            errors.Add(Invalid($"{field}.stateCode", "Solo una jornada electoral local lleva entidad: su clave INEGI de 01 a 32."));
            valid = false;
        }

        Text(errors, $"{field}.legalBasis", holiday.LegalBasis, 200, "El fundamento");
        return valid ? (date!.Value, holiday.Key!, holiday.StateCode) : null;
    }

    private static void Text(List<Error> errors, string field, string? value, int maxLength, string what)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Trim() != value)
        {
            errors.Add(Invalid(field, $"{what} lleva de 1 a {maxLength} caracteres, sin espacios al inicio ni al final."));
        }
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>Writes the draft with its rows and days in the transaction of the command (the triggers of 060_platform.sql only take rows into a draft).</summary>
internal sealed class CreateRegulatoryParameterSetHandler(PlatformDbContext context, TimeProvider timeProvider)
    : ICommandHandler<CreateRegulatoryParameterSetCommand, RegulatoryParameterSetDetail>
{
    // SQL Server errors of a duplicate key: 2601 of a unique index (UQ_RegulatoryParameterSet_Code), 2627 of a unique constraint.
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateConstraintKey = 2627;

    public async Task<Result<RegulatoryParameterSetDetail>> Handle(CreateRegulatoryParameterSetCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (await context.RegulatoryParameterSets.AnyAsync(set => set.Code == draft.Code, cancellationToken).ConfigureAwait(false))
        {
            return CodeTaken(draft.Code!);
        }

        // 06: a day (date, key, state) is in one version only (UQ_StatutoryHoliday_Date_Key_State, across versions): a correction of a day is another date,
        // and a day that does not change stays in the version that has it.
        var days = (draft.Holidays ?? []).Select(static holiday => (Date: Date(holiday.Date)!.Value.ToDateOnly(), holiday.Key!, holiday.StateCode)).ToList();
        var dates = days.Select(static day => day.Date).Distinct().ToList();
        var stored = dates.Count == 0
            ? []
            : await context.StatutoryHolidays.AsNoTracking().Where(holiday => dates.Contains(holiday.HolidayDate))
                .Select(static holiday => new { holiday.HolidayDate, holiday.Key, holiday.StateCode }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var taken = stored.Select(static holiday => (holiday.HolidayDate, holiday.Key, holiday.StateCode)).ToHashSet();
        if (days.FindIndex(taken.Contains) is var index and >= 0)
        {
            return HolidayTaken(index);
        }

        var set = new RegulatoryParameterSetRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            Code = draft.Code!,
            Description = draft.Description!,
            SourceRef = draft.SourceRef!,
            Status = Draft,
            CreatedByUserId = command.Author.Value,
        };
        var parameters = (draft.Parameters ?? []).Select(parameter => new RegulatoryParameterRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            ParameterSetId = set.Id,
            Key = parameter.Key!,
            ValueJson = parameter.Value.GetRawText(),
            ValidFrom = Date(parameter.ValidFrom)!.Value.ToDateOnly(),
            ValidTo = Date(parameter.ValidTo)?.ToDateOnly(),
            Level = parameter.Level!,
            ImprovementDirection = parameter.ImprovementDirection,
            LegalBasis = parameter.LegalBasis!,
            SourceRef = parameter.SourceRef!,
        }).ToList();
        var holidays = (draft.Holidays ?? []).Select(holiday => new StatutoryHolidayRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            HolidayDate = Date(holiday.Date)!.Value.ToDateOnly(),
            Key = holiday.Key!,
            Scope = holiday.StateCode is null ? National : State,
            StateCode = holiday.StateCode,
            IsElection = holiday.IsElection,
            LegalBasis = holiday.LegalBasis!,
            ParameterSetId = set.Id,
        }).ToList();

        // The draft first: the triggers check, row by row, that the set of a new row is a draft.
        context.RegulatoryParameterSets.Add(set);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateConstraintKey })
        {
            // Another request created the same code between the check and the insert.
            return CodeTaken(draft.Code!);
        }

        context.RegulatoryParameters.AddRange(parameters);
        context.StatutoryHolidays.AddRange(holidays);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateConstraintKey })
        {
            // Another version took one of its days between the check and the insert; the transaction of the command drops the draft too.
            return HolidayTaken(index: null);
        }

        return RegulatoryViews.Detail(set, parameters, holidays);
    }

    private static Error CodeTaken(string code) =>
        Error.Conflict(RegulatoryParameterSetCodeTaken, $"Ya existe una versión del catálogo con el código {code}; una corrección es una versión nueva con otro código.");

    private static Error HolidayTaken(int? index) => Error.Conflict(
        StatutoryHolidayTaken,
        $"{(index is { } at ? $"El día de descanso holidays[{at}]" : "Un día de descanso")} ya está en otra versión del catálogo (misma fecha, clave y entidad); una corrección lleva otra fecha.");
}
