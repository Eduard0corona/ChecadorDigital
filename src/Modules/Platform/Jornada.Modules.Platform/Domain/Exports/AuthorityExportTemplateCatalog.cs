using System.Text.Json;
using System.Text.RegularExpressions;
using NodaTime;

namespace Jornada.Modules.Platform.Domain.Exports;

/// <summary>The status of a version of a template (06 ENT-AuthorityExportTemplate <c>Status</c>).</summary>
internal enum AuthorityExportTemplateStatus
{
    /// <summary>Being written: no tenant sees it.</summary>
    Draft,

    /// <summary>Published: it is offered while its validity started, and it never changes again.</summary>
    Published,

    /// <summary>Retired: it is no longer offered; an export generated with it keeps it.</summary>
    Retired,
}

/// <summary>A version of a template as the catalogue rules see it: without its definition, which only the generator reads.</summary>
/// <param name="Id">The id of the row.</param>
/// <param name="Code">Its code (<c>JORNADA-PROPIA</c>, <c>STPS-2027</c>).</param>
/// <param name="Version">Its version, from 1 for each code.</param>
/// <param name="ValidFrom">The first day it is in force.</param>
/// <param name="ValidTo">The first day after it (<c>[ValidFrom, ValidTo)</c>, as the catalogue, RN-222); null while open.</param>
/// <param name="Status">Its status.</param>
internal sealed record AuthorityExportTemplateVersion(
    Guid Id,
    string Code,
    int Version,
    LocalDate ValidFrom,
    LocalDate? ValidTo,
    AuthorityExportTemplateStatus Status)
{
    /// <summary>Whether its validity includes <paramref name="date"/>.</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } end || date < end);
}

/// <summary>
/// The rules of the catalogue of authority export templates, pure (RN-242, RF-AUT-006, UX-075): which version is in force on a day, which earlier ones
/// may still be chosen, and how a version is numbered and published. The catalogue parameter <c>authority_export_format</c> says which template is the
/// official one: <c>null</c> is the own format, <see cref="OwnFormatCode"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29c): <c>authority_export_format</c> is <c>null</c> or the code of a template as a JSON string
/// (<c>"STPS-2027"</c>). Naming the template in the catalogue gives the official format the two approvals of a set (RF-PLT-008 CA2, RN-243), while the
/// template itself is published by one platform administrator (07: <c>/publish</c>, PLA).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: when the code the catalogue names has no published version in force that day (the set was published before its template), the own
/// format is the one in force: an export for the authority is never refused for want of a template, and the own format always has a version.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the earlier versions that may be chosen are every published version, of any code, whose validity started on or before the day; a
/// retired one is not offered, and a draft is never seen outside the platform.
/// </para>
/// </remarks>
internal static partial class AuthorityExportTemplateCatalog
{
    /// <summary>The code of the own format (06 §9.2, <c>authority_export_format = null</c>).</summary>
    public const string OwnFormatCode = "JORNADA-PROPIA";

    /// <summary>The longest code (06 <c>Code</c> vc(64)).</summary>
    public const int MaxCodeLength = 64;

    /// <summary>Whether <paramref name="code"/> can be the code of a template: letters without accent, digits and hyphens, starting with a letter or a digit.</summary>
    public static bool IsCode(string? code) => code is not null && CodePattern().IsMatch(code);

    /// <summary>
    /// Why <paramref name="value"/> is not a value of <c>authority_export_format</c>; null when it is (<c>null</c> or the code of a template as a string).
    /// </summary>
    public static string? FormatProblem(JsonElement value) =>
        value.ValueKind == JsonValueKind.Null || (value.ValueKind == JsonValueKind.String && IsCode(value.GetString()))
            ? null
            : $"El formato de la autoridad es null (el formato propio) o el código de una plantilla: de 1 a {MaxCodeLength} letras sin acento, dígitos o guiones (por ejemplo, \"STPS-2027\").";

    /// <summary>The code the catalogue names in <c>authority_export_format</c> (a value that fits <see cref="FormatProblem"/>), or null for the own format.</summary>
    public static string? FormatCode(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();

    /// <summary>
    /// The version in force on <paramref name="date"/>: the published version of the code the catalogue names (<paramref name="formatCode"/>, or the own
    /// format when it is null) whose validity includes the day, or that of the own format when the named code has none. Null only when not even the own
    /// format has one.
    /// </summary>
    public static AuthorityExportTemplateVersion? InForce(IEnumerable<AuthorityExportTemplateVersion> versions, string? formatCode, LocalDate date)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var published = versions.Where(version => version.Status == AuthorityExportTemplateStatus.Published && version.Covers(date)).ToList();
        return Latest(published, formatCode ?? OwnFormatCode) ?? Latest(published, OwnFormatCode);
    }

    /// <summary>
    /// What a tenant may choose on <paramref name="date"/> (UX-075: "plantilla vigente … con opción de una anterior"): the version in force first, then the
    /// other published versions whose validity started on or before the day, the newest first (by start, then code, then version).
    /// </summary>
    public static IReadOnlyList<AuthorityExportTemplateVersion> Choices(IEnumerable<AuthorityExportTemplateVersion> versions, string? formatCode, LocalDate date)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var all = versions.ToList();
        if (InForce(all, formatCode, date) is not { } inForce)
        {
            return [];
        }

        return
        [
            inForce,
            .. all.Where(version => version.Status == AuthorityExportTemplateStatus.Published && version.ValidFrom <= date && version.Id != inForce.Id)
                .OrderByDescending(static version => version.ValidFrom)
                .ThenBy(static version => version.Code, StringComparer.Ordinal)
                .ThenByDescending(static version => version.Version),
        ];
    }

    /// <summary>The version a new draft of <paramref name="code"/> takes: one more than the highest of the code, in any status, or 1.</summary>
    public static int NextVersion(IEnumerable<AuthorityExportTemplateVersion> versions, string code)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions.Where(version => string.Equals(version.Code, code, StringComparison.Ordinal)).Select(static version => version.Version).DefaultIfEmpty(0).Max() + 1;
    }

    /// <summary>
    /// Why <paramref name="draft"/> cannot be published among <paramref name="versions"/>; null when it can. Only a draft is published, and its validity
    /// may not share a day with another published version of its code: on each day a code has at most one version in force.
    /// </summary>
    public static string? PublishProblem(IEnumerable<AuthorityExportTemplateVersion> versions, AuthorityExportTemplateVersion draft)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Status != AuthorityExportTemplateStatus.Draft)
        {
            return "Solo se publica un borrador: una versión publicada o retirada no cambia.";
        }

        var overlapping = versions
            .Where(version => version.Status == AuthorityExportTemplateStatus.Published && version.Id != draft.Id && string.Equals(version.Code, draft.Code, StringComparison.Ordinal))
            .Where(version => Overlap(version, draft))
            .OrderBy(static version => version.Version)
            .FirstOrDefault();
        return overlapping is null
            ? null
            : $"Su vigencia se traslapa con la versión {overlapping.Version} publicada de {draft.Code}: en cada día un código tiene a lo más una versión vigente.";
    }

    /// <summary>Whether a version in <paramref name="from"/> may move to <paramref name="to"/>: a draft is published or retired, a published one is retired.</summary>
    public static bool CanMove(AuthorityExportTemplateStatus from, AuthorityExportTemplateStatus to) => (from, to) switch
    {
        (AuthorityExportTemplateStatus.Draft, AuthorityExportTemplateStatus.Published) => true,
        (AuthorityExportTemplateStatus.Draft, AuthorityExportTemplateStatus.Retired) => true,
        (AuthorityExportTemplateStatus.Published, AuthorityExportTemplateStatus.Retired) => true,
        _ => false,
    };

    private static AuthorityExportTemplateVersion? Latest(List<AuthorityExportTemplateVersion> published, string code) =>
        published.Where(version => string.Equals(version.Code, code, StringComparison.Ordinal)).MaxBy(static version => version.Version);

    // Two half-open validities [from, to) share a day when each starts before the other ends.
    private static bool Overlap(AuthorityExportTemplateVersion left, AuthorityExportTemplateVersion right) =>
        (right.ValidTo is not { } rightEnd || left.ValidFrom < rightEnd) && (left.ValidTo is not { } leftEnd || right.ValidFrom < leftEnd);

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9-]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodePattern();
}
