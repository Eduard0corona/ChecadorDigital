using System.Text.Json;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>
/// Reads the published catalogue from <c>plat</c> with a context of its own (the schema has no tenant, so no unit of work or tenant scope is needed):
/// only the rows of sets whose status is <c>Published</c> (RF-PLT-008 CA2: a set without its second approval never takes effect).
/// </summary>
internal sealed class SqlCatalogSource(SqlConnectionStringSource connectionString) : ICatalogSource
{
    private const string Published = "Published";

    /// <inheritdoc />
    public async Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = new PlatformDbContext(PlatformDatabase.Options(connectionString.Get()));
        var parameters = await (
                from parameter in context.RegulatoryParameters.AsNoTracking()
                join set in context.RegulatoryParameterSets.AsNoTracking() on parameter.ParameterSetId equals set.Id
                where set.Status == Published
                select new { parameter, set.Code, set.PublishedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var holidays = await (
                from holiday in context.StatutoryHolidays.AsNoTracking()
                join set in context.RegulatoryParameterSets.AsNoTracking() on holiday.ParameterSetId equals set.Id
                where set.Status == Published
                select new { holiday, set.Code, set.PublishedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var versions = parameters.Select(static row => new ParameterVersion(
            row.parameter.Id,
            row.parameter.Key,
            Parse(row.parameter.ValueJson),
            LocalDate.FromDateOnly(row.parameter.ValidFrom),
            row.parameter.ValidTo is { } validTo ? LocalDate.FromDateOnly(validTo) : null,
            CatalogCodes.Level(row.parameter.Level),
            CatalogCodes.Direction(row.parameter.ImprovementDirection),
            row.parameter.LegalBasis,
            row.Code,
            PublishedInstant(row.PublishedAtUtc)));
        var days = holidays.Select(static row => new HolidayVersion(
            new StatutoryHoliday(LocalDate.FromDateOnly(row.holiday.HolidayDate), row.holiday.Key, row.holiday.StateCode, row.holiday.IsElection, row.holiday.LegalBasis),
            row.Code,
            PublishedInstant(row.PublishedAtUtc)));
        return new CatalogSnapshot(versions, days);
    }

    // A published set always has its instant (CK_RegulatoryParameterSet_Published).
    private static Instant PublishedInstant(DateTime? publishedAtUtc) =>
        Instant.FromDateTimeUtc(DateTime.SpecifyKind(publishedAtUtc ?? throw new InvalidOperationException("A published set without PublishedAtUtc."), DateTimeKind.Utc));

    // A clone: the snapshot outlives the document of each row.
    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
