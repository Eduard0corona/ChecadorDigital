using System.Text.Json;

namespace Jornada.Modules.Platform.Exports;

// The bodies of API-Platform for the authority export templates (07: /platform/authority-export-templates, RF-AUT-006, RN-242). Dates are ISO dates
// (yyyy-MM-dd) and a validity is half-open [validFrom, validTo), as the catalogue (RN-222). The members of a request are nullable because System.Text.Json
// does not enforce the annotations: the validator says what is missing.

/// <summary>A new version of a template, created as a draft; its version number is the next of its code.</summary>
/// <param name="Code">The code (<c>STPS-2027</c>): letters without accent, digits and hyphens.</param>
/// <param name="ValidFrom">The first day it is in force once published.</param>
/// <param name="ValidTo">The first day after it; absent while open.</param>
/// <param name="ParameterSetId">The version of the regulatory catalogue it comes with (06 <c>ParameterSetId</c>, RN-243).</param>
/// <param name="Definition">Its files and columns, in the form <c>jornada-export-template/v1</c>.</param>
internal sealed record AuthorityExportTemplateDraft(string? Code, string? ValidFrom, string? ValidTo, Guid? ParameterSetId, JsonElement Definition);

/// <summary>A version of a template, without its definition.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Code">Its code.</param>
/// <param name="Version">Its version, from 1 for each code.</param>
/// <param name="ValidFrom">The first day it is in force.</param>
/// <param name="ValidTo">The first day after it; null while open.</param>
/// <param name="Status"><c>Draft</c>, <c>Published</c> or <c>Retired</c>.</param>
/// <param name="ParameterSetId">The version of the catalogue it comes with.</param>
/// <param name="ParameterSetCode">The code of that version.</param>
internal sealed record AuthorityExportTemplateSummary(
    Guid Id, string Code, int Version, string ValidFrom, string? ValidTo, string Status, Guid ParameterSetId, string ParameterSetCode);

/// <summary>The versions of the templates, by code and version.</summary>
/// <param name="Items">The versions.</param>
internal sealed record AuthorityExportTemplatePage(IReadOnlyList<AuthorityExportTemplateSummary> Items);

/// <summary>A version of a template with its definition.</summary>
/// <param name="Template">The version.</param>
/// <param name="Definition">Its files and columns, as they were saved.</param>
internal sealed record AuthorityExportTemplateDetail(AuthorityExportTemplateSummary Template, JsonElement Definition);
