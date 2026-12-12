using System.Text.Json;
using Jornada.Modules.Platform.Domain.Exports;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Exports;

/// <summary>The versions of the templates as the API shows them, and the common answers of their commands.</summary>
internal static class AuthorityExportTemplateViews
{
    /// <summary>The template does not exist (or is not visible to the caller).</summary>
    public static readonly Error NotFound = Error.NotFound(ErrorCodes.NotFound, "No existe esa versión de la plantilla.");

    /// <summary>Another change of the same code held its lock for longer than the wait.</summary>
    public static readonly Error Busy = Error.Conflict(InvalidStateTransition, "Otra persona está cambiando las versiones de esta plantilla; vuelve a intentarlo.");

    /// <summary>The name of the application lock of the versions of <paramref name="code"/>: creating and publishing them wait for each other.</summary>
    public static string LockOf(string code) => $"plat.AuthorityExportTemplate:{code}";

    public static AuthorityExportTemplateSummary Summary(AuthorityExportTemplateRecord template, string setCode) => new(
        template.Id,
        template.Code,
        template.Version,
        DateText.Format(LocalDate.FromDateOnly(template.ValidFrom)),
        template.ValidTo is { } to ? DateText.Format(LocalDate.FromDateOnly(to)) : null,
        template.Status,
        template.ParameterSetId,
        setCode);

    public static AuthorityExportTemplateDetail Detail(AuthorityExportTemplateRecord template, string setCode)
    {
        using var document = JsonDocument.Parse(template.DefinitionJson);
        return new AuthorityExportTemplateDetail(Summary(template, setCode), document.RootElement.Clone());
    }

    /// <summary>A row as the rules of the catalogue see it.</summary>
    public static AuthorityExportTemplateVersion Version(AuthorityExportTemplateRecord template) => new(
        template.Id,
        template.Code,
        template.Version,
        LocalDate.FromDateOnly(template.ValidFrom),
        template.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null,
        Status(template.Status));

    // CK_AuthorityExportTemplate_Status keeps the column to these three names.
    public static AuthorityExportTemplateStatus Status(string status) => status switch
    {
        nameof(AuthorityExportTemplateStatus.Draft) => AuthorityExportTemplateStatus.Draft,
        nameof(AuthorityExportTemplateStatus.Published) => AuthorityExportTemplateStatus.Published,
        nameof(AuthorityExportTemplateStatus.Retired) => AuthorityExportTemplateStatus.Retired,
        _ => throw new InvalidOperationException($"An authority export template with the status {status}."),
    };
}
