using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>The rows of the catalogue as the API shows them.</summary>
internal static class RegulatoryViews
{
    public static RegulatoryParameterSetSummary Summary(RegulatoryParameterSetRecord set, int parameters, int holidays) => new(
        set.Id,
        set.Code,
        set.Description,
        set.SourceRef,
        set.Status,
        set.CreatedByUserId,
        set.FirstApprovedByUserId,
        set.SecondApprovedByUserId,
        set.PublishedAtUtc is { } published ? InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(published, DateTimeKind.Utc))) : null,
        parameters,
        holidays);

    public static RegulatoryParameterSetDetail Detail(RegulatoryParameterSetRecord set, IReadOnlyList<RegulatoryParameterRecord> parameters, IReadOnlyList<StatutoryHolidayRecord> holidays) => new(
        Summary(set, parameters.Count, holidays.Count),
        [.. parameters.OrderBy(static parameter => parameter.Key, StringComparer.Ordinal).ThenBy(static parameter => parameter.ValidFrom).Select(Parameter)],
        [.. holidays.OrderBy(static holiday => holiday.HolidayDate).ThenBy(static holiday => holiday.Key, StringComparer.Ordinal).ThenBy(static holiday => holiday.StateCode, StringComparer.Ordinal).Select(Holiday)]);

    public static RegulatoryParameterView Parameter(RegulatoryParameterRecord parameter) => new(
        parameter.Id,
        parameter.Key,
        Json(parameter.ValueJson),
        DateText.Format(LocalDate.FromDateOnly(parameter.ValidFrom)),
        parameter.ValidTo is { } to ? DateText.Format(LocalDate.FromDateOnly(to)) : null,
        parameter.Level,
        parameter.ImprovementDirection,
        parameter.LegalBasis,
        parameter.SourceRef);

    public static StatutoryHolidayView Holiday(StatutoryHolidayRecord holiday) =>
        new(DateText.Format(LocalDate.FromDateOnly(holiday.HolidayDate)), holiday.Key, holiday.StateCode, holiday.IsElection, holiday.LegalBasis);

    public static StatutoryHolidayView Holiday(StatutoryHoliday holiday) =>
        new(DateText.Format(holiday.Date), holiday.Key, holiday.StateCode, holiday.IsElection, holiday.LegalBasis);

    public static LegalParameterView Legal(LegalParameterValue value) => new(
        value.ParameterId,
        value.Key,
        value.Value,
        DateText.Format(value.ValidFrom),
        value.ValidTo is { } to ? DateText.Format(to) : null,
        value.Level switch
        {
            LegalLevel.Fixed => "F",
            LegalLevel.Minimum => "M",
            LegalLevel.Stps => "S",
            _ => "I",
        },
        value.Direction.ToString(),
        value.LegalBasis,
        value.ParameterSetCode);

    /// <summary>How many rows and days a version has.</summary>
    public static async Task<(int Parameters, int Holidays)> CountsAsync(PlatformDbContext context, Guid setId, CancellationToken cancellationToken)
    {
        var parameters = await context.RegulatoryParameters.CountAsync(parameter => parameter.ParameterSetId == setId, cancellationToken).ConfigureAwait(false);
        var holidays = await context.StatutoryHolidays.CountAsync(holiday => holiday.ParameterSetId == setId, cancellationToken).ConfigureAwait(false);
        return (parameters, holidays);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
