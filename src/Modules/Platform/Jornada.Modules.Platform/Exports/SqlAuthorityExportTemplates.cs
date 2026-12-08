using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Exports;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Platform.Exports;

/// <summary>
/// <see cref="IAuthorityExportTemplates"/> over <c>plat.AuthorityExportTemplate</c>, with the context of the scope, and the official format of the
/// catalogue (<c>authority_export_format</c>, RN-242). The table holds a handful of versions, so the rules run over all of them in memory
/// (<see cref="AuthorityExportTemplateCatalog"/>); no draft leaves this class.
/// </summary>
/// <param name="context">The context of the <c>plat</c> schema.</param>
/// <param name="parameters">The catalogue in force.</param>
internal sealed class SqlAuthorityExportTemplates(PlatformDbContext context, ILegalParameters parameters) : IAuthorityExportTemplates
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<AuthorityExportTemplateChoice>> GetChoicesAsync(LocalDate day, CancellationToken cancellationToken)
    {
        var format = await parameters.GetAsync(LegalParameterKeys.AuthorityExportFormat, day, cancellationToken).ConfigureAwait(false);
        var versions = await context.AuthorityExportTemplates.AsNoTracking()
            .Where(static template => template.Status != nameof(AuthorityExportTemplateStatus.Draft))
            .Select(static template => new { template.Id, template.Code, template.Version, template.ValidFrom, template.ValidTo, template.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var choices = AuthorityExportTemplateCatalog.Choices(
            versions.Select(static row => new AuthorityExportTemplateVersion(
                row.Id,
                row.Code,
                row.Version,
                LocalDate.FromDateOnly(row.ValidFrom),
                row.ValidTo is { } validTo ? LocalDate.FromDateOnly(validTo) : null,
                Status(row.Status))),
            format is null ? null : AuthorityExportTemplateCatalog.FormatCode(format.Value),
            day);
        return [.. choices.Select(static (version, index) => new AuthorityExportTemplateChoice(
            version.Id, version.Code, version.Version, version.ValidFrom, version.ValidTo, InForce: index == 0))];
    }

    /// <inheritdoc />
    public async Task<AuthorityExportTemplate?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await context.AuthorityExportTemplates.AsNoTracking()
            .Where(template => template.Id == id && template.Status != nameof(AuthorityExportTemplateStatus.Draft))
            .Select(static template => new { template.Id, template.Code, template.Version, template.DefinitionJson })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        // A published version was valid when it was published, and the vocabulary only grows; one that no longer fits is a defect, never a silent
        // export with fewer columns.
        var definition = ExportTemplateParser.Parse(row.DefinitionJson, out var problems)
            ?? throw new InvalidOperationException($"The authority export template {row.Code} v{row.Version} no longer fits the vocabulary: {problems.Count} problems.");
        return new AuthorityExportTemplate(row.Id, row.Code, row.Version, definition);
    }

    // CK_AuthorityExportTemplate_Status keeps the column to these three names.
    private static AuthorityExportTemplateStatus Status(string status) => status switch
    {
        nameof(AuthorityExportTemplateStatus.Draft) => AuthorityExportTemplateStatus.Draft,
        nameof(AuthorityExportTemplateStatus.Published) => AuthorityExportTemplateStatus.Published,
        nameof(AuthorityExportTemplateStatus.Retired) => AuthorityExportTemplateStatus.Retired,
        _ => throw new InvalidOperationException($"An authority export template with the status {status}."),
    };
}
