using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// A row of <c>rep.DailyEmployeeFact</c> as the pure core of 04 reads it (<see cref="FactRow"/>, BLK-F1-032 part 32a): the boards and the reports of 032
/// compute over these, never over the entity. The vocabularies are those of <see cref="ReportingVocabulary"/>, which the check constraints of the table
/// enforce, so a value outside them is a fault of the database, not of the data.
/// </summary>
/// <remarks>
/// SUPUESTO: the row has no employment, subjection or exemption of its own (<see cref="FactRow.EmploymentActive"/>, <see cref="FactRow.SubjectToRegistration"/>,
/// <see cref="FactRow.IsExempt"/>): a fact exists only for a worker in force on the date (17f-2), and the exemptions arrive with their block (S4).
/// </remarks>
internal static class DailyFactRows
{
    /// <summary>The zone of a row whose zone the database of zones does not know (06 §10.1: the default zone of a tenant).</summary>
    public const string FallbackTimeZone = "America/Mexico_City";

    /// <summary>The row of the core for <paramref name="fact"/>.</summary>
    /// <param name="fact">The row of the table.</param>
    public static FactRow ToFactRow(this DailyEmployeeFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        return new FactRow
        {
            Employee = fact.EmployeeId,
            Date = LocalDate.FromDateOnly(fact.WorkdayDate),
            ReferenceZone = ZoneOf(fact.ReferenceTimeZone),
            EmployerId = fact.EmployerId,
            WorkSiteId = fact.WorkSiteId,
            DepartmentId = fact.DepartmentId,
            ManagerEmployeeId = fact.ManagerEmployeeId,
            DayKind = Enum.Parse<DayKind>(fact.DayKind),
            DesignatedToWork = fact.DesignatedToWork,
            ScheduleKind = fact.ScheduleKind is { } kind ? Enum.Parse<ScheduleKind>(kind) : null,
            WorkMode = Enum.Parse<WorkMode>(fact.EffectiveWorkMode),
            ScheduledMinutes = fact.ScheduledMinutes,
            EffectiveMinutes = fact.EffectiveMinutes,
            ProvisionalMinutes = fact.ProvisionalMinutes,
            DisputedMinutes = fact.DisputedMinutes,
            IsIncomplete = fact.IsIncomplete,
            IsProvisional = fact.IsProvisional,
            IsCorrected = fact.IsCorrected,
            IsDisputed = fact.IsDisputed,
            MissingPunchOpenCount = fact.MissingPunchOpenCount,
            NoAgreement = fact.NoAgreement,
            AgreementStatus = fact.AgreementStatus is { } status ? Enum.Parse<AgreementStatus>(status) : null,
            PunchCount = fact.PunchCount,
            PunchValidCount = fact.PunchValidCount,
            PunchUnderReviewCount = fact.PunchUnderReviewCount,
            PunchInitialUnderReviewCount = fact.PunchInitialUnderReviewCount,
            PunchInvalidatedCount = fact.PunchInvalidatedCount,
            PunchByCorrectionCount = fact.PunchByCorrectionCount,
        };
    }

    /// <summary>The reference zone of a row (RN-002); <see cref="FallbackTimeZone"/> when the database of zones does not know it.</summary>
    /// <param name="timeZone">The IANA zone of the row.</param>
    public static DateTimeZone ZoneOf(string? timeZone) =>
        (timeZone is null ? null : JornadaTzdb.Provider.GetZoneOrNull(timeZone)) ?? JornadaTzdb.Provider[FallbackTimeZone];
}
