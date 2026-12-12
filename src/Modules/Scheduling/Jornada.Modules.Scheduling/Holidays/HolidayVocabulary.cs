namespace Jornada.Modules.Scheduling.Holidays;

/// <summary>The values of the calendars of holidays (06 ENT-HolidayCalendar) and of the effective holidays (07 <c>/holidays</c>).</summary>
internal static class HolidayVocabulary
{
    /// <summary>A calendar for every worker of the tenant.</summary>
    public const string TenantScope = "Tenant";

    /// <summary>A calendar for the workers of an employer.</summary>
    public const string EmployerScope = "Employer";

    /// <summary>A calendar for the workers of a work site.</summary>
    public const string WorkSiteScope = "WorkSite";

    /// <summary>A calendar in use.</summary>
    public const string Active = "Active";

    /// <summary>A calendar that adds no day.</summary>
    public const string Inactive = "Inactive";

    /// <summary>A day the company grants.</summary>
    public const string Company = "Company";

    /// <summary>A day of the collective agreement.</summary>
    public const string Cct = "Cct";

    /// <summary>A local election day captured by hand (the ones the platform publishes come with <c>IncludeStateElectionsFor</c>).</summary>
    public const string ElectionLocal = "ElectionLocal";

    /// <summary>The source of a day of art. 74 for the whole country (<c>plat.StatutoryHoliday</c> without a state).</summary>
    public const string NationalSource = "National";

    /// <summary>The source of a day that a calendar of the tenant adds.</summary>
    public const string CalendarSource = "Calendar";

    /// <summary>A mandatory rest day of art. 74, fractions I to VIII.</summary>
    public const string Statutory = "Statutory";

    /// <summary>An election day of art. 74, fraction IX, as the platform publishes it.</summary>
    public const string Election = "Election";

    /// <summary>The scopes of 06 (<c>CK_HolidayCalendar_ScopeType</c>).</summary>
    public static readonly string[] ScopeTypes = [TenantScope, EmployerScope, WorkSiteScope];

    /// <summary>The statuses of a calendar (<c>CK_HolidayCalendar_Status</c>).</summary>
    public static readonly string[] Statuses = [Active, Inactive];

    /// <summary>The kinds of a day of a calendar (<c>CK_HolidayCalendarEntry_Kind</c>).</summary>
    public static readonly string[] EntryKinds = [Company, Cct, ElectionLocal];
}
