using Jornada.Application;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.Holidays.HolidayVocabulary;

namespace Jornada.Modules.Scheduling.Holidays;

/// <summary>The holidays of a year, for the whole tenant or for a work site (07 <c>GET /holidays</c>, RN-048).</summary>
/// <param name="Year">The year (1970–9998); the current one in the zone of reference when absent.</param>
/// <param name="WorkSiteId">The work site; none for the days of the whole tenant only.</param>
internal sealed record GetEffectiveHolidaysQuery(int? Year, Guid? WorkSiteId) : IQuery<EffectiveHolidayPage>;

internal sealed class GetEffectiveHolidaysValidator : IValidator<GetEffectiveHolidaysQuery>
{
    public IReadOnlyList<Error> Validate(GetEffectiveHolidaysQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Year is null or (>= HolidayRules.MinYear and <= HolidayRules.MaxYear) ? [] : [HolidayRules.Invalid("year", "El año va de 1970 a 9998.")];
    }
}

/// <summary>
/// RN-048: a holiday applies if it is national or if it matches the employer or the work site of the worker. Without a work site, the national days of
/// art. 74 (the federal election days included: SUPUESTO, art. 74 fr. IX applies to the whole country) and those of the active calendars of the whole
/// tenant. With a work site, also those of its active calendars and of the active calendars of its employers, each on the days the employer operates
/// there (06 ENT-WorkSiteEmployer). A calendar with <c>IncludeStateElectionsFor</c> adds the local election days that the platform publishes for that
/// state. Nothing is merged: the same date may come from several sources, each item with its own, and the calculation (BLK-F1-016) reads the date.
/// SUPUESTO: without a year, the current one in America/Mexico_City, as <c>/legal-parameters</c> without a date (the zone of reference of the tenant
/// arrives with its configuration).
/// </summary>
internal sealed class GetEffectiveHolidaysHandler(SchedulingDbContext context, ILegalParameters legal, IOrganizationQueries organization, IClock clock)
    : IQueryHandler<GetEffectiveHolidaysQuery, EffectiveHolidayPage>
{
    private static readonly DateTimeZone ReferenceZone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    public async Task<Result<EffectiveHolidayPage>> Handle(GetEffectiveHolidaysQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var year = query.Year ?? clock.GetCurrentInstant().InZone(ReferenceZone).Year;
        IReadOnlyList<EmployerAtWorkSite> employers = [];
        if (query.WorkSiteId is { } workSiteId)
        {
            var site = await organization.GetWorkSiteEmployersAsync(workSiteId, cancellationToken).ConfigureAwait(false);
            if (site is null)
            {
                return Error.NotFound(ErrorCodes.NotFound, "El centro de trabajo no existe.");
            }

            employers = site.Employers;
        }

        var employerIds = employers.Select(static period => (Guid?)period.EmployerId).Distinct().ToList();
        var calendars = await context.HolidayCalendars.AsNoTracking()
            .Where(calendar => calendar.Status == Active
                && (calendar.ScopeType == TenantScope
                    || (calendar.ScopeType == WorkSiteScope && calendar.ScopeId == query.WorkSiteId)
                    || (calendar.ScopeType == EmployerScope && employerIds.Contains(calendar.ScopeId))))
            .OrderBy(static calendar => calendar.Name)
            .ThenBy(static calendar => calendar.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var calendarIds = calendars.Select(static calendar => calendar.Id).ToList();
        var first = new DateOnly(year, 1, 1);
        var next = first.AddYears(1);
        var entries = (await context.HolidayCalendarEntries.AsNoTracking()
                .Where(entry => calendarIds.Contains(entry.HolidayCalendarId) && entry.HolidayDate >= first && entry.HolidayDate < next)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static entry => entry.HolidayCalendarId);
        var statutory = await legal.GetHolidaysAsync(year, cancellationToken).ConfigureAwait(false);

        List<(LocalDate Date, int Order, EffectiveHolidayView View)> items =
        [
            .. statutory.Where(static day => day.StateCode is null).Select(static day => (day.Date, 0, new EffectiveHolidayView(
                HolidayRules.Text(day.Date), NationalSource, day.IsElection ? Election : Statutory, day.Key, null, day.LegalBasis, null, null, null, null))),
        ];
        for (var index = 0; index < calendars.Count; index++)
        {
            var calendar = calendars[index];
            bool Applies(LocalDate date) => calendar.ScopeType != EmployerScope || employers.Any(period =>
                period.EmployerId == calendar.ScopeId && period.ValidFrom <= date && (period.ValidTo is not { } to || date < to));

            var order = index + 1;
            items.AddRange(entries[calendar.Id]
                .Select(static entry => (Date: LocalDate.FromDateOnly(entry.HolidayDate), Entry: entry))
                .Where(item => Applies(item.Date))
                .Select(item => (item.Date, order, new EffectiveHolidayView(
                    HolidayRules.Text(item.Date), CalendarSource, item.Entry.Kind, null, item.Entry.Name, item.Entry.LegalBasis, null, calendar.Id, calendar.ScopeType, calendar.ScopeId))));
            if (calendar.IncludeStateElectionsFor is { } state)
            {
                items.AddRange(statutory
                    .Where(day => day.IsElection && day.StateCode == state && Applies(day.Date))
                    .Select(day => (day.Date, order, new EffectiveHolidayView(
                        HolidayRules.Text(day.Date), CalendarSource, Election, day.Key, null, day.LegalBasis, day.StateCode, calendar.Id, calendar.ScopeType, calendar.ScopeId))));
            }
        }

        return new EffectiveHolidayPage(year, query.WorkSiteId, [.. items.OrderBy(static item => item.Date).ThenBy(static item => item.Order).Select(static item => item.View)]);
    }
}
