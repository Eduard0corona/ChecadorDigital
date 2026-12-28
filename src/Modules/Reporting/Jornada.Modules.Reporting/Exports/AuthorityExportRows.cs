using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// What every row of an authority export says of its employer, its work site and its worker (the fields every data set of
/// <see cref="ExportVocabulary"/> shares; RF-AUT-002: "patrón (razón social, RFC, registro patronal), centro, datos del trabajador").
/// </summary>
/// <param name="Employer">The employer of the export.</param>
/// <param name="WorkSiteId">The work site of the row; null for a relation without an adscription in the period.</param>
/// <param name="WorkSite">The code and name of that work site; null when there is none or it is not a work site of the tenant.</param>
/// <param name="EmployeeNumber">The number of the worker at the employer on the day of the row.</param>
/// <param name="EmployeeName">The name of the worker (06 ENT-Employee <c>DisplayName</c>); personal data written only into the file.</param>
internal sealed record ExportRowParty(EmployerProfile Employer, Guid? WorkSiteId, WorkSiteLabel? WorkSite, string? EmployeeNumber, string? EmployeeName)
{
    /// <summary>The value of a shared field; false when <paramref name="key"/> is not one of them.</summary>
    /// <param name="key">The key of the field.</param>
    /// <param name="value">Its value.</param>
    public bool TryValue(string key, out object? value)
    {
        switch (key)
        {
            case "employer.legalName":
                value = Employer.LegalName;
                return true;
            case "employer.rfc":
                value = Employer.Rfc;
                return true;
            case "employer.registrationNumber":
                value = Employer.RegistrationNumberFor(WorkSiteId);
                return true;
            case "workSite.code":
                value = WorkSite?.Code;
                return true;
            case "workSite.name":
                value = WorkSite?.Name;
                return true;
            case "employee.number":
                value = EmployeeNumber;
                return true;
            case "employee.name":
                value = EmployeeName;
                return true;
            default:
                value = null;
                return false;
        }
    }

    /// <summary>The failure of a field the data set does not have: the layout only reads fields of the vocabulary, so this is a field without a row.</summary>
    /// <param name="dataset">The data set of the row.</param>
    /// <param name="key">The key of the field.</param>
    public static InvalidOperationException Unknown(string dataset, string key) =>
        new($"The rows of the data set {dataset} have no value for the field {key}.");

    /// <summary>
    /// The failure of a reference to the chain that the row was built without: the generator reads the <c>entryHash</c> only for a file whose template
    /// has a column for it (BLK-F1-031 part 31c-1), and never writes such a column empty.
    /// </summary>
    /// <param name="key">The key of the field.</param>
    public static InvalidOperationException WithoutReferences(string key) =>
        new($"A row was built without the entryHash of its entries although its file has a column {key}.");
}

/// <summary>The IANA zones of the rows of an export (Z6, Z7), from the time zone database of the deployment.</summary>
internal static class ExportZones
{
    /// <summary>The zone named <paramref name="zone"/>.</summary>
    /// <param name="zone">An IANA zone as the source recorded it.</param>
    /// <exception cref="InvalidOperationException">The zone is not in the database: the source validated it against the same one when it recorded it.</exception>
    public static DateTimeZone Of(string zone) =>
        JornadaTzdb.Provider.GetZoneOrNull(zone) ?? throw new InvalidOperationException($"The IANA zone {zone} of an exported row is not in the time zone database.");
}

/// <summary>
/// A row of the data set <c>workdays</c>: a calculated workday as Attendance recorded it (06 ENT-WorkdayRecord; RF-AUT-002: "cada jornada con inicio y
/// fin (hora local y de referencia con desplazamiento), pausas y totales, modalidad del día").
/// </summary>
/// <param name="party">Its employer, work site and worker.</param>
/// <param name="workday">The workday.</param>
/// <param name="startZone">The zone where the punch that starts it was captured, for <c>workday.startLocal</c>.</param>
/// <param name="endZone">The zone where the punch that ends it was captured, for <c>workday.endLocal</c>.</param>
/// <param name="entryHashes">
/// The <c>entryHash</c> of the entries that recorded its punches, in ascending <c>seq</c> (<c>workday.entryHashes</c>); null when its file has no column
/// for them.
/// </param>
internal sealed class WorkdayExportRow(
    ExportRowParty party, WorkdayForExport workday, DateTimeZone startZone, DateTimeZone endZone, IReadOnlyList<ReadOnlyMemory<byte>>? entryHashes = null)
    : IExportRow
{
    private readonly DateTimeZone reference = ExportZones.Of(workday.ReferenceTimeZone);

    /// <summary>The names of the states of a workday, the text of <c>workday.flags</c> (RN-031).</summary>
    /// <param name="states">The states.</param>
    public static IReadOnlyList<string> Flags(WorkdayStates states) =>
        [.. Enum.GetValues<WorkdayStates>().Where(state => state != WorkdayStates.None && states.HasFlag(state)).Select(static state => state.ToString())];

    public object? Value(string key)
    {
        if (party.TryValue(key, out var shared))
        {
            return shared;
        }

        return key switch
        {
            "workday.date" => workday.Date,
            "workday.referenceTimeZone" => workday.ReferenceTimeZone,
            "workday.start" => workday.Start?.InZone(reference),
            "workday.end" => workday.End?.InZone(reference),
            "workday.startLocal" => workday.Start?.InZone(startZone),
            "workday.endLocal" => workday.End?.InZone(endZone),
            "workday.workMode" => workday.WorkMode,
            "workday.dayKind" => workday.DayKind,
            "workday.scheduledMinutes" => workday.ScheduledMinutes,
            "workday.effectiveMinutes" => workday.EffectiveMinutes,
            "workday.computableBreakMinutes" => workday.ComputableBreakMinutes,
            "workday.nonComputableBreakMinutes" => workday.NonComputableBreakMinutes,
            "workday.ordinaryMinutes" => workday.OrdinaryMinutes,
            "workday.excessOverAgreedMinutes" => workday.ExcessOverAgreedMinutes,
            "workday.excessOverLegalMinutes" => workday.ExcessOverLegalMinutes,
            "workday.restDayWorkMinutes" => workday.RestDayWorkMinutes,
            "workday.holidayWorkMinutes" => workday.HolidayWorkMinutes,
            "workday.flags" => Flags(workday.Flags),
            "workday.exempt" => workday.Flags.HasFlag(WorkdayStates.Exempt),
            "workday.noAgreement" => workday.Flags.HasFlag(WorkdayStates.NoAgreement),

            // RN-026 "Pausa sin clasificar, cálculo provisional", RN-225 export_as_pending: the pending concept as it is, never as zero; unknown (empty)
            // for a workday of an older calculation, which said nothing of it.
            "workday.unclassifiedBreakMinutes" => workday.UnclassifiedBreakMinutes,
            "workday.unclassifiedBreakPending" => workday.UnclassifiedBreakMinutes is null ? null : workday.Flags.HasFlag(WorkdayStates.UnclassifiedBreakPending),
            ExportVocabulary.WorkdayEntryHashes => entryHashes ?? throw ExportRowParty.WithoutReferences(key),
            _ => throw ExportRowParty.Unknown(ExportVocabulary.Workdays, key),
        };
    }
}

/// <summary>
/// A row of the data set <c>punches</c>: a punch with its values in force and what it recorded about its time, channel, verification and place (06
/// ENT-Punch, ENT-PunchView; RF-AUT-002: "marcajes con método de verificación (sin datos biométricos), estado y señales").
/// </summary>
/// <param name="party">Its employer, work site and worker.</param>
/// <param name="punch">The punch.</param>
/// <param name="workdayDate">The date of the workday it belongs to.</param>
/// <param name="entryHash">
/// The <c>entryHash</c> of the entry that recorded it, the one of its <see cref="PunchForExport.LedgerSeq"/> (<c>punch.entryHash</c>); null when its file
/// has no column for it.
/// </param>
internal sealed class PunchExportRow(ExportRowParty party, PunchForExport punch, LocalDate workdayDate, ReadOnlyMemory<byte>? entryHash = null) : IExportRow
{
    private readonly DateTimeZone reference = ExportZones.Of(punch.ReferenceTimeZone);

    private readonly DateTimeZone capture = ExportZones.Of(punch.CaptureTimeZone);

    public object? Value(string key)
    {
        if (party.TryValue(key, out var shared))
        {
            return shared;
        }

        var inForce = punch.Punch;
        return key switch
        {
            "punch.folio" => punch.Folio,
            "punch.type" => inForce.Type.ToString(),
            "punch.breakType" => inForce.BreakType?.ToString(),
            "punch.at" => inForce.At.InZone(reference),
            "punch.atLocal" => inForce.At.InZone(capture),
            "punch.captureTimeZone" => punch.CaptureTimeZone,
            "punch.deviceClock" => punch.DeviceClock is { } clock ? ExportCellFormatter.Text(clock) : null,
            "punch.receivedAt" => inForce.ReceivedAt.InZone(reference),
            "punch.timeSource" => punch.TimeSource,
            "punch.timeEvidenceStatus" => punch.TimeEvidenceStatus,
            "punch.capturedOffline" => punch.CapturedOffline,
            "punch.channel" => punch.Channel,
            "punch.verificationOutcome" => punch.VerificationOutcome,
            "punch.status" => inForce.Status.ToString(),
            "punch.corrected" => inForce.Corrected,
            "punch.disputed" => inForce.Disputed,
            "punch.workdayDate" => workdayDate,
            "punch.municipalityCode" => punch.MunicipalityCode,
            "punch.geofenceResult" => punch.GeofenceResult,
            "punch.latitude" => punch.Coordinates?.Latitude,
            "punch.longitude" => punch.Coordinates?.Longitude,
            ExportVocabulary.PunchEntryHash => entryHash ?? throw ExportRowParty.WithoutReferences(key),
            _ => throw ExportRowParty.Unknown(ExportVocabulary.Punches, key),
        };
    }
}

/// <summary>
/// A row of the data set <c>employees</c>: a labour relation with the employer in the period and one of its adscriptions (06 ENT-Employment,
/// ENT-EmployeeAssignment), those that ended included (RF-AUT-001 CA1).
/// </summary>
/// <param name="party">Its employer, work site and worker.</param>
/// <param name="employment">The relation.</param>
/// <param name="adscription">The adscription; null for a relation without one in the period.</param>
internal sealed class EmployeeExportRow(ExportRowParty party, EmployerEmployment employment, AdscriptionPeriod? adscription) : IExportRow
{
    public object? Value(string key)
    {
        if (party.TryValue(key, out var shared))
        {
            return shared;
        }

        return key switch
        {
            "employment.start" => employment.HireDate,
            "employment.end" => employment.TerminationDate,
            "assignment.start" => adscription?.ValidFrom,
            "assignment.end" => adscription?.ValidTo?.PlusDays(-1),
            _ => throw ExportRowParty.Unknown(ExportVocabulary.Employees, key),
        };
    }
}
