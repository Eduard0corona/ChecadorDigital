using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Exports;

/// <summary>A version of a template a tenant may choose for an export (UX-075), without its definition.</summary>
/// <param name="Id">The id of the version (<c>rep.ExportJob.TemplateId</c>).</param>
/// <param name="Code">Its code (<c>JORNADA-PROPIA</c>, <c>STPS-2027</c>).</param>
/// <param name="Version">Its version.</param>
/// <param name="ValidFrom">The first day it is in force.</param>
/// <param name="ValidTo">The first day after it; null while open.</param>
/// <param name="InForce">Whether it is the version in force on the day asked (only the first of a list of choices).</param>
public sealed record AuthorityExportTemplateChoice(Guid Id, string Code, int Version, LocalDate ValidFrom, LocalDate? ValidTo, bool InForce);

/// <summary>A published version of a template with its definition, to generate an export with it.</summary>
/// <param name="Id">The id of the version.</param>
/// <param name="Code">Its code.</param>
/// <param name="Version">Its version.</param>
/// <param name="Definition">Its files and columns, validated against <see cref="ExportVocabulary"/>.</param>
public sealed record AuthorityExportTemplate(Guid Id, string Code, int Version, ExportTemplateDefinition Definition);

/// <summary>
/// The catalogue of authority export templates as Reporting reads it (RN-242, RF-AUT-006): the platform publishes them without a deployment, and a tenant
/// generates with the one in force on the day of the generation or with an earlier one. Only published versions are visible; a draft never is.
/// </summary>
public interface IAuthorityExportTemplates
{
    /// <summary>
    /// What may be chosen on <paramref name="day"/>: the version in force first (<see cref="AuthorityExportTemplateChoice.InForce"/>), then the earlier
    /// ones, the newest first. Empty only when the catalogue has no template for that day.
    /// </summary>
    Task<IReadOnlyList<AuthorityExportTemplateChoice>> GetChoicesAsync(LocalDate day, CancellationToken cancellationToken);

    /// <summary>
    /// A version with its definition by its id, published or retired (an export keeps the version it was generated with); null when there is no such
    /// version or it is a draft.
    /// </summary>
    /// <exception cref="AuthorityExportTemplateUnfitException">The stored definition no longer fits the vocabulary of this deployment.</exception>
    Task<AuthorityExportTemplate?> FindAsync(Guid id, CancellationToken cancellationToken);
}
