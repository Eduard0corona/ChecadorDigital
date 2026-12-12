using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A calendar of holidays of the tenant (06 ENT-HolidayCalendar; RN-048, RF-TUR-009): the days of the company, of a collective agreement or local that
/// add to those of art. 74 (<c>plat.StatutoryHoliday</c>), for the whole tenant, an employer or a work site.
/// </summary>
internal sealed class HolidayCalendar : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string Name { get; set; } = "";

    /// <summary><c>Tenant</c>, <c>Employer</c> or <c>WorkSite</c>: whose workers it applies to.</summary>
    public string ScopeType { get; set; } = "";

    /// <summary>The employer or the work site; null for <c>Tenant</c>.</summary>
    public Guid? ScopeId { get; set; }

    /// <summary>The INEGI code of a state whose local election days (published by the platform) it adds; null for none.</summary>
    public string? IncludeStateElectionsFor { get; set; }

    /// <summary><c>Active</c> or <c>Inactive</c>: an inactive calendar adds no day.</summary>
    public string Status { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    /// <summary>The version of the calendar and of its days: a change of its days stamps it too, so its ETag moves with what its view shows.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>A day of a calendar (06 ENT-HolidayCalendar, <c>sched.HolidayCalendarEntry</c>): one per date.</summary>
internal sealed class HolidayCalendarEntry : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid HolidayCalendarId { get; set; }

    public DateOnly HolidayDate { get; set; }

    /// <summary><c>Company</c>, <c>Cct</c> or <c>ElectionLocal</c>.</summary>
    public string Kind { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>The clause of the agreement or the document it comes from; optional.</summary>
    public string? LegalBasis { get; set; }
}
