namespace Jornada.Modules.Scheduling.Holidays;

/// <summary>A new calendar of holidays (07 <c>POST /holiday-calendars</c>).</summary>
/// <param name="Name">Its name, 1 to 200 characters.</param>
/// <param name="ScopeType"><c>Tenant</c>, <c>Employer</c> or <c>WorkSite</c>.</param>
/// <param name="ScopeId">The employer or the work site; none for <c>Tenant</c>.</param>
/// <param name="IncludeStateElectionsFor">The INEGI code of a state (<c>01</c> to <c>32</c>) whose local election days, as the platform publishes them, it adds.</param>
/// <param name="Entries">Its days; none by default.</param>
internal sealed record HolidayCalendarDraft(
    string? Name, string? ScopeType, Guid? ScopeId, string? IncludeStateElectionsFor, IReadOnlyList<HolidayEntryDraft>? Entries = null);

/// <summary>The data of a calendar (07 <c>PUT /holiday-calendars/{id}</c>, 07 §1.1: the whole editable DTO); its days change with <c>/entries</c>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="ScopeType">Its scope.</param>
/// <param name="ScopeId">The employer or the work site.</param>
/// <param name="IncludeStateElectionsFor">The state whose local election days it adds.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
internal sealed record HolidayCalendarEdit(string? Name, string? ScopeType, Guid? ScopeId, string? IncludeStateElectionsFor, string? Status);

/// <summary>Every day of a calendar (07 <c>PUT /holiday-calendars/{id}/entries</c>): it replaces the ones it has.</summary>
/// <param name="Entries">The days, one per date.</param>
internal sealed record HolidayEntriesDraft(IReadOnlyList<HolidayEntryDraft>? Entries);

/// <summary>A day of a calendar.</summary>
/// <param name="Date">Its date (<c>yyyy-MM-dd</c>).</param>
/// <param name="Kind"><c>Company</c>, <c>Cct</c> or <c>ElectionLocal</c>.</param>
/// <param name="Name">Its name, 1 to 100 characters.</param>
/// <param name="LegalBasis">The clause or the document it comes from, up to 200 characters.</param>
internal sealed record HolidayEntryDraft(string? Date, string? Kind, string? Name, string? LegalBasis = null);

/// <summary>A calendar with its days, by date.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="ScopeType">Its scope.</param>
/// <param name="ScopeId">The employer or the work site; null for <c>Tenant</c>.</param>
/// <param name="IncludeStateElectionsFor">The state whose local election days it adds.</param>
/// <param name="Status">Its status.</param>
/// <param name="Entries">Its days.</param>
/// <param name="Etag">Its version, for If-Match.</param>
internal sealed record HolidayCalendarView(
    Guid Id, string Name, string ScopeType, Guid? ScopeId, string? IncludeStateElectionsFor, string Status, IReadOnlyList<HolidayEntryView> Entries, string Etag);

/// <summary>A day of a calendar.</summary>
/// <param name="Date">Its date.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Name">Its name.</param>
/// <param name="LegalBasis">Where it comes from.</param>
internal sealed record HolidayEntryView(string Date, string Kind, string Name, string? LegalBasis);

/// <summary>A calendar in a list, without its days.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="ScopeType">Its scope.</param>
/// <param name="ScopeId">The employer or the work site.</param>
/// <param name="IncludeStateElectionsFor">The state whose local election days it adds.</param>
/// <param name="Status">Its status.</param>
/// <param name="EntryCount">How many days it has.</param>
internal sealed record HolidayCalendarSummary(Guid Id, string Name, string ScopeType, Guid? ScopeId, string? IncludeStateElectionsFor, string Status, int EntryCount);

/// <summary>A page of calendars by name.</summary>
/// <param name="Items">The calendars.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record HolidayCalendarPage(IReadOnlyList<HolidayCalendarSummary> Items, string? NextCursor);

/// <summary>The holidays of a year (07 <c>GET /holidays</c>, RN-048): those of art. 74 and those the calendars that apply add.</summary>
/// <param name="Year">The year.</param>
/// <param name="WorkSiteId">The work site asked for; null for the days of the whole tenant only.</param>
/// <param name="Items">The days by date: the national ones first, then those of each calendar.</param>
internal sealed record EffectiveHolidayPage(int Year, Guid? WorkSiteId, IReadOnlyList<EffectiveHolidayView> Items);

/// <summary>A holiday and where it comes from.</summary>
/// <param name="Date">Its date.</param>
/// <param name="Source"><c>National</c> (art. 74 for the whole country) or <c>Calendar</c> (a calendar of the tenant).</param>
/// <param name="Kind"><c>Statutory</c> or <c>Election</c> (from the platform), or the kind of the day of a calendar (<c>Company</c>, <c>Cct</c>, <c>ElectionLocal</c>).</param>
/// <param name="Key">The key of a day of the platform (<c>holiday.new_year</c>…); null for a day of a calendar.</param>
/// <param name="Name">The name of a day of a calendar; null for a day of the platform (its key names it).</param>
/// <param name="LegalBasis">Its legal basis.</param>
/// <param name="StateCode">The state of a local election day of the platform; null otherwise.</param>
/// <param name="HolidayCalendarId">The calendar that adds it; null for a national day.</param>
/// <param name="ScopeType">The scope of that calendar.</param>
/// <param name="ScopeId">The employer or the work site of that calendar.</param>
internal sealed record EffectiveHolidayView(
    string Date, string Source, string Kind, string? Key, string? Name, string? LegalBasis, string? StateCode, Guid? HolidayCalendarId, string? ScopeType, Guid? ScopeId);
