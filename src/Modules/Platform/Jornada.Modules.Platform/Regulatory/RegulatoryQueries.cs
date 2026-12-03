using Jornada.Application;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>The versions of the catalogue, in every status, by code (the platform console, UX-121).</summary>
internal sealed record ListRegulatoryParameterSetsQuery : IQuery<RegulatoryParameterSetPage>;

/// <summary>A version of the catalogue with its rows and days.</summary>
/// <param name="SetId">The version.</param>
internal sealed record GetRegulatoryParameterSetQuery(Guid SetId) : IQuery<RegulatoryParameterSetDetail>;

/// <summary>The days of mandatory rest in force in a year.</summary>
/// <param name="Year">The year (1970–9998).</param>
internal sealed record ListStatutoryHolidaysQuery(int? Year) : IQuery<StatutoryHolidayPage>;

/// <summary>The legal parameters in force on a date, for a tenant (read only).</summary>
/// <param name="Date">The date (ISO); today in the zone of reference when absent.</param>
/// <param name="Key">Only this key, when given.</param>
internal sealed record ListLegalParametersQuery(string? Date, string? Key) : IQuery<LegalParameterPage>;

internal sealed class ListStatutoryHolidaysValidator : IValidator<ListStatutoryHolidaysQuery>
{
    public IReadOnlyList<Error> Validate(ListStatutoryHolidaysQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Year is >= 1970 and <= 9998 ? [] : [Error.InvalidField("year", ErrorCodes.ValidationFailed, "El año va de 1970 a 9998.")];
    }
}

internal sealed class ListLegalParametersValidator : IValidator<ListLegalParametersQuery>
{
    public IReadOnlyList<Error> Validate(ListLegalParametersQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Date is not null && RegulatoryVocabulary.Date(instance.Date) is null)
        {
            errors.Add(Error.InvalidField("date", ErrorCodes.ValidationFailed, "La fecha es una fecha ISO (aaaa-mm-dd)."));
        }

        if (instance.Key is not null && !KeyPattern().IsMatch(instance.Key))
        {
            errors.Add(Error.InvalidField("key", ErrorCodes.ValidationFailed, "La clave lleva minúsculas, dígitos, guiones bajos o puntos (por ejemplo, weekly_max_ordinary_hours)."));
        }

        return errors;
    }
}

internal sealed class ListRegulatoryParameterSetsHandler(PlatformDbContext context) : IQueryHandler<ListRegulatoryParameterSetsQuery, RegulatoryParameterSetPage>
{
    public async Task<Result<RegulatoryParameterSetPage>> Handle(ListRegulatoryParameterSetsQuery query, CancellationToken cancellationToken)
    {
        // A handful of versions a year: the whole list, without pages.
        var sets = await context.RegulatoryParameterSets.AsNoTracking().OrderBy(static set => set.Code).ToListAsync(cancellationToken).ConfigureAwait(false);
        var parameters = await context.RegulatoryParameters.AsNoTracking().GroupBy(static parameter => parameter.ParameterSetId)
            .Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static row => row.Key, static row => row.Count, cancellationToken).ConfigureAwait(false);
        var holidays = await context.StatutoryHolidays.AsNoTracking().GroupBy(static holiday => holiday.ParameterSetId)
            .Select(static group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(static row => row.Key, static row => row.Count, cancellationToken).ConfigureAwait(false);
        return new RegulatoryParameterSetPage([.. sets.Select(set => RegulatoryViews.Summary(set, parameters.GetValueOrDefault(set.Id), holidays.GetValueOrDefault(set.Id)))]);
    }
}

internal sealed class GetRegulatoryParameterSetHandler(PlatformDbContext context) : IQueryHandler<GetRegulatoryParameterSetQuery, RegulatoryParameterSetDetail>
{
    public async Task<Result<RegulatoryParameterSetDetail>> Handle(GetRegulatoryParameterSetQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var set = await context.RegulatoryParameterSets.AsNoTracking().SingleOrDefaultAsync(set => set.Id == query.SetId, cancellationToken).ConfigureAwait(false);
        if (set is null)
        {
            return RegulatoryErrors.NotFound;
        }

        var parameters = await context.RegulatoryParameters.AsNoTracking().Where(parameter => parameter.ParameterSetId == set.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var holidays = await context.StatutoryHolidays.AsNoTracking().Where(holiday => holiday.ParameterSetId == set.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return RegulatoryViews.Detail(set, parameters, holidays);
    }
}

internal sealed class ListStatutoryHolidaysHandler(ILegalParameters catalog) : IQueryHandler<ListStatutoryHolidaysQuery, StatutoryHolidayPage>
{
    public async Task<Result<StatutoryHolidayPage>> Handle(ListStatutoryHolidaysQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var year = query.Year!.Value;
        var holidays = await catalog.GetHolidaysAsync(year, cancellationToken).ConfigureAwait(false);
        return new StatutoryHolidayPage(year, [.. holidays.Select(RegulatoryViews.Holiday)]);
    }
}

/// <summary>
/// The legal parameters in force on a date. SUPUESTO: without a date, today in America/Mexico_City (the zone of reference of the tenant arrives with its
/// organization, BLK-F1-002); the parameters change on calendar days, so the zone only matters around midnight.
/// </summary>
internal sealed class ListLegalParametersHandler(ILegalParameters catalog, IClock clock) : IQueryHandler<ListLegalParametersQuery, LegalParameterPage>
{
    private static readonly DateTimeZone ReferenceZone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    public async Task<Result<LegalParameterPage>> Handle(ListLegalParametersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var day = RegulatoryVocabulary.Date(query.Date) ?? clock.GetCurrentInstant().InZone(ReferenceZone).Date;
        IReadOnlyList<LegalParameterValue> values = query.Key is { } key
            ? [.. new[] { await catalog.GetAsync(key, day, cancellationToken).ConfigureAwait(false) }.OfType<LegalParameterValue>()]
            : await catalog.GetAllAsync(day, cancellationToken).ConfigureAwait(false);
        return new LegalParameterPage(DateText.Format(day), [.. values.Select(RegulatoryViews.Legal)]);
    }
}
