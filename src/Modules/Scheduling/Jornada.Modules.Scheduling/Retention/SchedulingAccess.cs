using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Scheduling.Persistence;
using NodaTime;

namespace Jornada.Modules.Scheduling.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>sched</c> (BLK-F1-033 part 33i-1c-2; 08 §4.10: the access to the record of the workday
/// "Procede"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who created, changed or approved a row (<c>CreatedByUserId</c>, <c>UpdatedByUserId</c>, <c>ApprovedByUserId</c>: users of other people,
/// <see cref="DataCategory.Audit"/>, §2); the tenant, the level and the id of the titular, which the package names; the version of the row; the reason
/// someone wrote for a change of shift (free text of another person, <c>reasonWithheld</c>); and the structure of the tenant around the titular (the
/// templates, rotations, distributions and hybrid calendars of other levels, by their id only).
/// </para>
/// <para>
/// Each value is the stored one: the days as dates, the instants in UTC to the millisecond, the ids as ids, and a pattern or the day of a change of shift
/// as its JSON text. Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class SchedulingAccess
{
    /// <summary>A schedule assigned to the titular alone (<c>TargetType = 'Employee'</c>): what it assigns, by id, with its validity.</summary>
    public static PersonalDataRecord Record(ScheduleAssignment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workScheduleId", PersonalDataValue.Id(row.WorkScheduleId)),
            ("shiftRotationId", PersonalDataValue.Id(row.ShiftRotationId)),
            ("crewCode", PersonalDataValue.Text(row.CrewCode)),
            ("workWeekDistributionId", PersonalDataValue.Id(row.WorkWeekDistributionId)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>A hybrid calendar of the titular alone (<c>OwnerType = 'Employee'</c>): its pattern as its JSON text, with its validity.</summary>
    public static PersonalDataRecord Record(HybridPattern row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("weekPattern", PersonalDataValue.Text(row.WeekPatternJson)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A base work mode of the titular: the mode, its hybrid calendar by id (theirs or of their team), the reference of their agreement of remote work
    /// (art. 330-B) and its validity.
    /// </summary>
    public static PersonalDataRecord Record(WorkModeAssignment row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workMode", PersonalDataValue.Text(row.WorkMode)),
            ("hybridPatternId", PersonalDataValue.Id(row.HybridPatternId)),
            ("teleworkAgreementRef", PersonalDataValue.Text(row.TeleworkAgreementRef)),
            ("validFrom", Day(row.ValidFrom)),
            ("validTo", Day(row.ValidTo)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A change of shift of the titular for one date: the day, what it schedules as its JSON text, whether it designates a holiday to be worked; the reason
    /// someone wrote is withheld and it says so (<c>reasonWithheld</c>, true only when there is one).
    /// </summary>
    public static PersonalDataRecord Record(ShiftOverride row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("definition", PersonalDataValue.Text(row.DefinitionJson)),
            ("isHolidayWorkDesignation", PersonalDataValue.Boolean(row.IsHolidayWorkDesignation)),
            ("reasonWithheld", PersonalDataValue.Boolean(row.Reason is not null)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Day(DateOnly? day) => PersonalDataValue.Date(day is { } value ? LocalDate.FromDateOnly(value) : null);
}
