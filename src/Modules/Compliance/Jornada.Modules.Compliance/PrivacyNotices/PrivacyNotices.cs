using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Domain.Privacy;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>The privacy notices of the tenant, in the order they were created (07: <c>GET /privacy-notices</c>).</summary>
/// <param name="EmployerId">Only the notice of this employer; null for all.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListPrivacyNoticesQuery(Guid? EmployerId, int? Limit, string? Cursor) : IQuery<PrivacyNoticePage>;

/// <summary>A privacy notice with its contact, its drafts and its versions (<c>GET /privacy-notices/{id}</c>).</summary>
/// <param name="PrivacyNoticeId">The notice.</param>
internal sealed record GetPrivacyNoticeQuery(Guid PrivacyNoticeId) : IQuery<PrivacyNoticeView>;

/// <summary>A published version with its exact text (<c>GET /privacy-notices/{id}/versions/{versionId}</c>).</summary>
/// <param name="PrivacyNoticeId">The notice.</param>
/// <param name="VersionId">The version.</param>
internal sealed record GetPrivacyNoticeVersionQuery(Guid PrivacyNoticeId, Guid VersionId) : IQuery<PrivacyNoticeVersionView>;

/// <summary>The administrator creates the privacy notice of an employer (07: <c>POST /privacy-notices</c>).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="Draft">The employer, the contact of the data and the drafts.</param>
internal sealed record CreatePrivacyNoticeCommand(UserId Author, CreatePrivacyNoticeDraft Draft) : ICommand<PrivacyNoticeView>;

/// <summary>The administrator replaces the contact of the data and the drafts (<c>PUT /privacy-notices/{id}</c>).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="PrivacyNoticeId">The notice.</param>
/// <param name="IfMatch">The <c>ETag</c> of the notice that was read.</param>
/// <param name="Edit">The contact and the drafts.</param>
internal sealed record SavePrivacyNoticeCommand(UserId Author, Guid PrivacyNoticeId, string? IfMatch, PrivacyNoticeEdit Edit) : ICommand<PrivacyNoticeView>;

/// <summary>The administrator publishes the draft of one kind as its version in force (07: <c>POST /privacy-notices/{id}/publish</c>).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="PrivacyNoticeId">The notice.</param>
/// <param name="IfMatch">The <c>ETag</c> of the notice that was read: it pins the draft reviewed.</param>
/// <param name="Draft">Which kind, and whether the change is substantial.</param>
internal sealed record PublishPrivacyNoticeCommand(UserId Author, Guid PrivacyNoticeId, string? IfMatch, PublishPrivacyNoticeDraft Draft) : ICommand<PrivacyNoticeView>;

/// <summary>The shape of a privacy notice, its answers and its audit. Messages in es-MX (05 §14).</summary>
internal static class PrivacyNoticeRules
{
    /// <summary>The employer already has a privacy notice (409). <c>SUPUESTO</c> (part 20e): 07 has no code for it; it follows <c>DuplicateAgreement</c>.</summary>
    public const string DuplicatePrivacyNotice = nameof(DuplicatePrivacyNotice);

    /// <summary>The full notice lacks one of the six sections of art. 15 (422, PRV-004). <c>SUPUESTO</c> (part 20e): 07 has no code for it.</summary>
    public const string PrivacyNoticeSectionsMissing = nameof(PrivacyNoticeSectionsMissing);

    /// <summary>The notice has no contact of the data, so nothing is published (422, PRV-036). <c>SUPUESTO</c> (part 20e): 07 has no code for it.</summary>
    public const string DataContactMissing = nameof(DataContactMissing);

    /// <summary>The audited actions (06 ENT-AuditEntry).</summary>
    public const string PrivacyNoticeCreated = nameof(PrivacyNoticeCreated);

    public const string PrivacyNoticeSaved = nameof(PrivacyNoticeSaved);

    public const string PrivacyNoticeVersionPublished = nameof(PrivacyNoticeVersionPublished);

    /// <summary>The kinds of entity of the audit log: the notice and its versions.</summary>
    public const string NoticeEntity = nameof(PrivacyNotice);

    public const string VersionEntity = nameof(PrivacyNoticeVersion);

    /// <summary>The variable of the legal name of the employer.</summary>
    public const string LegalNameVariable = "razon_social";

    /// <summary>The variable of the contact of the data (PRV-036).</summary>
    public const string DataContactVariable = "contacto_de_datos";

    /// <summary>
    /// The variables publishing can resolve today. <c>SUPUESTO</c> (part 20e): <c>{razon_social}</c> comes from the employer and <c>{contacto_de_datos}</c>
    /// from the notice. The data by method, the days of the photo and the subprocessors depend on configuration that is set per policy group or does not exist
    /// yet (the retention by category, the platform's list of subprocessors), and the address of the responsible is the administrator's to write: a draft
    /// that inserts them is saved but not published.
    /// </summary>
    public static readonly IReadOnlySet<string> AvailableVariables = new HashSet<string>(StringComparer.Ordinal) { LegalNameVariable, DataContactVariable };

    private static readonly string InForce = nameof(DocumentVersionStatus.Published);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El aviso de privacidad no existe.");

    public static Error VersionNotFound() => Error.NotFound(ErrorCodes.NotFound, "La versión del aviso de privacidad no existe.");

    public static Error EmployerNotFound() => Error.NotFound(ErrorCodes.NotFound, "La razón social no existe.");

    public static Error Stale() => Error.PreconditionFailed(
        ErrorCodes.ConcurrencyConflict, "El aviso de privacidad cambió desde que lo consultaste: vuelve a leerlo y aplica el cambio sobre la versión nueva.");

    public static Error Duplicate() => Error.Conflict(DuplicatePrivacyNotice, "La razón social ya tiene un aviso de privacidad: edita sus borradores.");

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>Compares the version of <paramref name="ifMatch"/> with the one read; null when they match (the save compares it once more).</summary>
    public static Error? Expect(PrivacyNotice notice, string? ifMatch)
    {
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(notice.RowVersion) ? Stale() : null;
    }

    /// <summary>The contact of the data, trimmed; it may be null, never blank.</summary>
    public static void DataContact(List<Error> errors, string? contact)
    {
        if (contact is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(contact))
        {
            errors.Add(Invalid("dataContact", "El contacto de datos personales no puede estar en blanco: escribe la persona o el departamento, o envía null."));
        }
        else if (contact.Trim().Length > ComplianceDbContext.DataContactMaxLength)
        {
            errors.Add(Invalid(
                "dataContact", string.Create(CultureInfo.InvariantCulture, $"El contacto de datos personales tiene a lo más {ComplianceDbContext.DataContactMaxLength} caracteres.")));
        }
    }

    /// <summary>The problems of a draft as validation errors of <paramref name="field"/>; a null draft is none.</summary>
    public static void Draft(List<Error> errors, string field, string? draft)
    {
        if (draft is null)
        {
            return;
        }

        foreach (var problem in DocumentTemplate.Check(draft, DocumentTemplate.PrivacyNoticeVariables))
        {
            errors.Add(Invalid(field, problem switch
            {
                TemplateProblem.Empty => "El borrador está vacío: envía null si no hay nada que publicar.",
                TemplateProblem.TooLong => string.Create(CultureInfo.InvariantCulture, $"El borrador tiene a lo más {DocumentTemplate.MaxLength} caracteres."),
                _ => $"El borrador usa variables que el aviso no tiene: {string.Join(", ", Unknown(draft).Select(static name => $"{{{name}}}"))}.",
            }));
        }
    }

    public static string? Trimmed(string? contact) => contact?.Trim();

    public static string? Canonical(string? draft) => draft is null ? null : DocumentTemplate.Canonical(draft);

    public static string? DraftOf(PrivacyNotice notice, PrivacyNoticeKind kind) =>
        kind == PrivacyNoticeKind.Full ? notice.FullDraftMarkdown : notice.SimplifiedDraftMarkdown;

    public static string? Sha256(string? draft) => draft is null ? null : AgreementRules.Hex(DocumentTemplate.Sha256(draft));

    public static JsonValue? Text(string? value) => value is null ? null : JsonValue.Create(value);

    public static PrivacyNoticeVersionSummary Summary(PrivacyNoticeVersion version) => Summary(
        version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256);

    /// <summary>A summary from only the columns it reads, for the queries that do not load the text of the version or its sections.</summary>
    public static PrivacyNoticeVersionSummary Summary(
        Guid id, string kind, int number, string status, bool isSubstantial, DateTime publishedAtUtc, UserId publishedBy, byte[] contentSha256) => new(
        id, kind, number, status, isSubstantial, AgreementRules.Instant(publishedAtUtc), publishedBy.Value, AgreementRules.Hex(contentSha256));

    public static PrivacyNoticeVersionView VersionView(PrivacyNoticeVersion version) => new(
        version.Id,
        version.PrivacyNoticeId,
        version.Kind,
        version.VersionNumber,
        version.Status,
        version.IsSubstantial,
        AgreementRules.Instant(version.PublishedAtUtc),
        version.PublishedByUserId.Value,
        version.ContentMarkdown,
        AgreementRules.Hex(version.ContentSha256),
        JsonSerializer.Deserialize<string[]>(version.SectionsChecklistJson) ?? []);

    /// <summary>The view of a notice: the draft of the full notice checked against art. 15 and the summaries of the versions of both kinds, as given.</summary>
    public static PrivacyNoticeView View(PrivacyNotice notice, IReadOnlyList<PrivacyNoticeVersionSummary> versions)
    {
        var present = notice.FullDraftMarkdown is { } draft ? DocumentSections.Check(draft, DocumentSections.FullPrivacyNotice).Present : [];
        return new(
            notice.Id,
            notice.EmployerId,
            notice.DataContact,
            notice.FullDraftMarkdown,
            Sha256(notice.FullDraftMarkdown),
            [.. DocumentSections.FullPrivacyNotice.Select(section => new DocumentSectionState(section.Key, section.Name, present.Contains(section.Key)))],
            notice.SimplifiedDraftMarkdown,
            Sha256(notice.SimplifiedDraftMarkdown),
            [.. DocumentTemplate.PrivacyNoticeVariables.Select(static variable => new DocumentVariableView(variable.Key, variable.Description, AvailableVariables.Contains(variable.Key)))],
            versions,
            EntityTags.Format(notice.RowVersion));
    }

    /// <summary>The versions of a notice from the newest, read again after a change.</summary>
    public static async Task<PrivacyNoticeView> ReadViewAsync(ComplianceDbContext context, PrivacyNotice notice, CancellationToken cancellationToken)
    {
        // Only the columns of the summaries: the text of a version (up to 200 000 characters) and its sections are not read to list them.
        var versions = await context.PrivacyNoticeVersions.AsNoTracking()
            .Where(version => version.PrivacyNoticeId == notice.Id)
            .OrderByDescending(static version => version.PublishedAtUtc)
            .ThenByDescending(static version => version.VersionNumber)
            .Select(static version => new
            {
                version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return View(
            notice,
            [
                .. versions.Select(static version => Summary(
                    version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256)),
            ]);
    }

    /// <summary>The version in force of one kind of a notice, tracked; null when none.</summary>
    public static Task<PrivacyNoticeVersion?> InForceAsync(ComplianceDbContext context, Guid notice, string kind, CancellationToken cancellationToken) =>
        context.PrivacyNoticeVersions.SingleOrDefaultAsync(version => version.PrivacyNoticeId == notice && version.Kind == kind && version.Status == InForce, cancellationToken);

    private static IEnumerable<string> Unknown(string draft) =>
        DocumentTemplate.Names(draft).Where(static name => !DocumentTemplate.PrivacyNoticeVariables.Any(variable => variable.Key == name));
}

internal sealed class ListPrivacyNoticesValidator : IValidator<ListPrivacyNoticesQuery>
{
    public IReadOnlyList<Error> Validate(ListPrivacyNoticesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(PrivacyNoticeRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, ListPrivacyNoticesHandler.Filters(instance)) is null)
        {
            errors.Add(PrivacyNoticeRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

internal sealed class CreatePrivacyNoticeValidator : IValidator<CreatePrivacyNoticeCommand>
{
    public IReadOnlyList<Error> Validate(CreatePrivacyNoticeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [PrivacyNoticeRules.Invalid("body", "Falta el aviso de privacidad.")];
        }

        List<Error> errors = [];
        if (draft.EmployerId is null)
        {
            errors.Add(PrivacyNoticeRules.Invalid("employerId", "Falta la razón social del aviso."));
        }

        PrivacyNoticeRules.DataContact(errors, draft.DataContact);
        PrivacyNoticeRules.Draft(errors, "fullDraftMarkdown", draft.FullDraftMarkdown);
        PrivacyNoticeRules.Draft(errors, "simplifiedDraftMarkdown", draft.SimplifiedDraftMarkdown);
        return errors;
    }
}

internal sealed class SavePrivacyNoticeValidator : IValidator<SavePrivacyNoticeCommand>
{
    public IReadOnlyList<Error> Validate(SavePrivacyNoticeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Edit is not { } edit)
        {
            return [PrivacyNoticeRules.Invalid("body", "Falta el aviso de privacidad.")];
        }

        List<Error> errors = [];
        PrivacyNoticeRules.DataContact(errors, edit.DataContact);
        PrivacyNoticeRules.Draft(errors, "fullDraftMarkdown", edit.FullDraftMarkdown);
        PrivacyNoticeRules.Draft(errors, "simplifiedDraftMarkdown", edit.SimplifiedDraftMarkdown);
        return errors;
    }
}

internal sealed class PublishPrivacyNoticeValidator : IValidator<PublishPrivacyNoticeCommand>
{
    public IReadOnlyList<Error> Validate(PublishPrivacyNoticeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Draft?.Kind is nameof(PrivacyNoticeKind.Full) or nameof(PrivacyNoticeKind.Simplified)
            ? []
            : [PrivacyNoticeRules.Invalid("kind", "Indica qué aviso publicas: Full (integral) o Simplified (simplificado).")];
    }
}

/// <summary>
/// The privacy notices of the tenant in the order of their id (stable for the cursor), with the version in force of each kind; the drafts are not read. An employer
/// of the filter that is not of the tenant does not exist here (404, 07 §2.4).
/// </summary>
internal sealed class ListPrivacyNoticesHandler(ComplianceDbContext context, IOrganizationQueries organization)
    : IQueryHandler<ListPrivacyNoticesQuery, PrivacyNoticePage>
{
    private static readonly string InForce = nameof(DocumentVersionStatus.Published);

    private static readonly string FullKind = nameof(PrivacyNoticeKind.Full);

    private static readonly string SimplifiedKind = nameof(PrivacyNoticeKind.Simplified);

    /// <summary>The fingerprint of the filters a cursor belongs to.</summary>
    public static string Filters(ListPrivacyNoticesQuery query) =>
        query.EmployerId is { } employer ? $"list=privacy-notices&employerId={employer:N}" : "list=privacy-notices";

    public async Task<Result<PrivacyNoticePage>> Handle(ListPrivacyNoticesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var notices = context.PrivacyNotices.AsNoTracking();
        if (query.EmployerId is { } employer)
        {
            if (!await organization.EmployerExistsAsync(employer, cancellationToken).ConfigureAwait(false))
            {
                return PrivacyNoticeRules.EmployerNotFound();
            }

            notices = notices.Where(notice => notice.EmployerId == employer);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            notices = notices.Where(notice => notice.Id > after.Id);
        }

        var page = await notices.OrderBy(static notice => notice.Id).Take(limit + 1)
            .Select(notice => new
            {
                notice.Id,
                notice.EmployerId,
                HasDataContact = notice.DataContact != null,
                HasFullDraft = notice.FullDraftMarkdown != null,
                HasSimplifiedDraft = notice.SimplifiedDraftMarkdown != null,
                // Only the columns of the summaries: the text of a version (up to 200 000 characters) and its sections are not read for a list.
                Full = context.PrivacyNoticeVersions
                    .Where(version => version.PrivacyNoticeId == notice.Id && version.Kind == FullKind && version.Status == InForce)
                    .Select(static version => new
                    {
                        version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256,
                    })
                    .FirstOrDefault(),
                Simplified = context.PrivacyNoticeVersions
                    .Where(version => version.PrivacyNoticeId == notice.Id && version.Kind == SimplifiedKind && version.Status == InForce)
                    .Select(static version => new
                    {
                        version.Id, version.Kind, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256,
                    })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(string.Empty, items[^1].Id).Encode(filters) : null;
        return new PrivacyNoticePage(
            [
                .. items.Select(static item => new PrivacyNoticeSummary(
                    item.Id,
                    item.EmployerId,
                    item.HasDataContact,
                    item.HasFullDraft,
                    item.HasSimplifiedDraft,
                    item.Full is not { } full
                        ? null
                        : PrivacyNoticeRules.Summary(
                            full.Id, full.Kind, full.VersionNumber, full.Status, full.IsSubstantial, full.PublishedAtUtc, full.PublishedByUserId, full.ContentSha256),
                    item.Simplified is not { } simplified
                        ? null
                        : PrivacyNoticeRules.Summary(
                            simplified.Id,
                            simplified.Kind,
                            simplified.VersionNumber,
                            simplified.Status,
                            simplified.IsSubstantial,
                            simplified.PublishedAtUtc,
                            simplified.PublishedByUserId,
                            simplified.ContentSha256))),
            ],
            next);
    }
}

internal sealed class GetPrivacyNoticeHandler(ComplianceDbContext context) : IQueryHandler<GetPrivacyNoticeQuery, PrivacyNoticeView>
{
    public async Task<Result<PrivacyNoticeView>> Handle(GetPrivacyNoticeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var notice = await context.PrivacyNotices.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.PrivacyNoticeId, cancellationToken).ConfigureAwait(false);
        return notice is null ? PrivacyNoticeRules.NotFound() : await PrivacyNoticeRules.ReadViewAsync(context, notice, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetPrivacyNoticeVersionHandler(ComplianceDbContext context) : IQueryHandler<GetPrivacyNoticeVersionQuery, PrivacyNoticeVersionView>
{
    public async Task<Result<PrivacyNoticeVersionView>> Handle(GetPrivacyNoticeVersionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var version = await context.PrivacyNoticeVersions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == query.VersionId && row.PrivacyNoticeId == query.PrivacyNoticeId, cancellationToken)
            .ConfigureAwait(false);
        return version is null ? PrivacyNoticeRules.VersionNotFound() : PrivacyNoticeRules.VersionView(version);
    }
}

/// <summary>
/// Writes the privacy notice of an employer of the tenant, one per employer (<c>CIX_PrivacyNotice</c>). A draft not given is the one the product generates
/// (<see cref="PrivacyNoticeTemplates"/>, PRV-004). The audit log gets the contact of the data only as its digest (06 §1 <b>DP</b>) and the drafts only as
/// their hashes.
/// </summary>
internal sealed class CreatePrivacyNoticeHandler(ComplianceDbContext context, IOrganizationQueries organization, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreatePrivacyNoticeCommand, PrivacyNoticeView>
{
    public async Task<Result<PrivacyNoticeView>> Handle(CreatePrivacyNoticeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var employer = draft.EmployerId!.Value;
        if (!await organization.EmployerExistsAsync(employer, cancellationToken).ConfigureAwait(false))
        {
            return PrivacyNoticeRules.EmployerNotFound();
        }

        if (await context.PrivacyNotices.AsNoTracking().AnyAsync(row => row.EmployerId == employer, cancellationToken).ConfigureAwait(false))
        {
            return PrivacyNoticeRules.Duplicate();
        }

        var now = timeProvider.GetUtcNow();
        var notice = new PrivacyNotice
        {
            Id = Guid.CreateVersion7(now),
            EmployerId = employer,
            DataContact = PrivacyNoticeRules.Trimmed(draft.DataContact),
            FullDraftMarkdown = PrivacyNoticeRules.Canonical(draft.FullDraftMarkdown) ?? PrivacyNoticeTemplates.For(PrivacyNoticeKind.Full),
            SimplifiedDraftMarkdown = PrivacyNoticeRules.Canonical(draft.SimplifiedDraftMarkdown) ?? PrivacyNoticeTemplates.For(PrivacyNoticeKind.Simplified),
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.PrivacyNotices.Add(notice);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two administrators created the notice of the same employer at the same instant: the unique key kept the first one.
            return PrivacyNoticeRules.Duplicate();
        }

        await audit.RecordAsync(
            new AuditRecord(PrivacyNoticeRules.PrivacyNoticeCreated, PrivacyNoticeRules.NoticeEntity, notice.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("employerId", null, PrivacyNoticeRules.Text(employer.ToString("D"))),
                    AuditChange.Personal("dataContact", null, notice.DataContact),
                    AuditChange.Plain("fullDraftSha256", null, PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(notice.FullDraftMarkdown))),
                    AuditChange.Plain("simplifiedDraftSha256", null, PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(notice.SimplifiedDraftMarkdown))),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return PrivacyNoticeRules.View(notice, []);
    }
}

/// <summary>Replaces the contact of the data and the drafts, in canonical form, over the version of the notice that was read.</summary>
internal sealed class SavePrivacyNoticeHandler(ComplianceDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<SavePrivacyNoticeCommand, PrivacyNoticeView>
{
    public async Task<Result<PrivacyNoticeView>> Handle(SavePrivacyNoticeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var notice = await context.PrivacyNotices.SingleOrDefaultAsync(row => row.Id == command.PrivacyNoticeId, cancellationToken).ConfigureAwait(false);
        if (notice is null)
        {
            return PrivacyNoticeRules.NotFound();
        }

        if (PrivacyNoticeRules.Expect(notice, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var contact = PrivacyNoticeRules.Trimmed(command.Edit.DataContact);
        var full = PrivacyNoticeRules.Canonical(command.Edit.FullDraftMarkdown);
        var simplified = PrivacyNoticeRules.Canonical(command.Edit.SimplifiedDraftMarkdown);
        List<AuditChange> changes = [];
        if (!string.Equals(notice.DataContact, contact, StringComparison.Ordinal))
        {
            changes.Add(AuditChange.Personal("dataContact", notice.DataContact, contact));
        }

        if (!string.Equals(notice.FullDraftMarkdown, full, StringComparison.Ordinal))
        {
            changes.Add(AuditChange.Plain(
                "fullDraftSha256", PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(notice.FullDraftMarkdown)), PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(full))));
        }

        if (!string.Equals(notice.SimplifiedDraftMarkdown, simplified, StringComparison.Ordinal))
        {
            changes.Add(AuditChange.Plain(
                "simplifiedDraftSha256",
                PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(notice.SimplifiedDraftMarkdown)),
                PrivacyNoticeRules.Text(PrivacyNoticeRules.Sha256(simplified))));
        }

        if (changes.Count > 0)
        {
            notice.DataContact = contact;
            notice.FullDraftMarkdown = full;
            notice.SimplifiedDraftMarkdown = simplified;
            notice.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            notice.UpdatedByUserId = command.Author;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return PrivacyNoticeRules.Stale();
            }
        }

        await audit.RecordAsync(
            new AuditRecord(PrivacyNoticeRules.PrivacyNoticeSaved, PrivacyNoticeRules.NoticeEntity, notice.Id.ToString("D")) { Changes = changes },
            cancellationToken).ConfigureAwait(false);
        return await PrivacyNoticeRules.ReadViewAsync(context, notice, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Publishes the draft of one kind as its version in force (RF-ADM-014, PRV-004, PRV-007, PRV-036). Without the contact of the data nothing is published;
/// the draft must insert only variables the server can resolve; the full notice must have the six sections of art. 15. The variables are resolved once, with
/// the employer and the contact at this instant, and the text is stored canonical with its SHA-256, the evidence of what is shown (PRV-005). The version in
/// force of that kind, if any, is superseded first and the draft is cleared, in the transaction of the command. The first version of a kind is always
/// substantial; from the second the administrator says whether the change is.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 20e): no integration event; 07 §5.2 has none for the notice, and whoever must see a new version learns it when they read the notice
/// pending (<see cref="Consents.NoticePending"/>, part 20f).
/// </remarks>
internal sealed class PublishPrivacyNoticeHandler(ComplianceDbContext context, IOrganizationQueries organization, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<PublishPrivacyNoticeCommand, PrivacyNoticeView>
{
    public async Task<Result<PrivacyNoticeView>> Handle(PublishPrivacyNoticeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var notice = await context.PrivacyNotices.SingleOrDefaultAsync(row => row.Id == command.PrivacyNoticeId, cancellationToken).ConfigureAwait(false);
        if (notice is null)
        {
            return PrivacyNoticeRules.NotFound();
        }

        if (PrivacyNoticeRules.Expect(notice, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var kind = Enum.Parse<PrivacyNoticeKind>(command.Draft.Kind!);
        if (PrivacyNoticeRules.DraftOf(notice, kind) is not { } draft)
        {
            return Error.Conflict(
                AgreementRules.InvalidStateTransition,
                kind == PrivacyNoticeKind.Full ? "El aviso no tiene borrador integral que publicar: guarda uno primero." : "El aviso no tiene borrador simplificado que publicar: guarda uno primero.");
        }

        if (notice.DataContact is not { } contact)
        {
            return Error.BusinessRule(
                PrivacyNoticeRules.DataContactMissing, "Captura el contacto de datos personales (la persona o el departamento que atiende los datos) antes de publicar el aviso.");
        }

        var unavailable = DocumentTemplate.Names(draft).Where(static name => !PrivacyNoticeRules.AvailableVariables.Contains(name)).ToList();
        if (unavailable.Count > 0)
        {
            return Error.BusinessRule(
                AgreementRules.TemplateVariableUnavailable,
                $"El borrador usa variables que todavía no se pueden llenar: {string.Join(", ", unavailable.Select(static name => $"{{{name}}}"))}. Escribe ese texto directamente.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal) { [PrivacyNoticeRules.DataContactVariable] = contact };
        if (DocumentTemplate.Names(draft).Contains(PrivacyNoticeRules.LegalNameVariable))
        {
            if (await organization.GetEmployerLegalNameAsync(notice.EmployerId, cancellationToken).ConfigureAwait(false) is not { } legalName)
            {
                return PrivacyNoticeRules.EmployerNotFound();
            }

            values[PrivacyNoticeRules.LegalNameVariable] = legalName;
        }

        var rendered = DocumentTemplate.Render(draft, values);
        if (DocumentPublication.PrivacyNotice(kind, rendered.Content, hasDataContact: true) == PublicationRefusal.MissingSections)
        {
            var missing = DocumentSections.Check(rendered.Content, DocumentSections.FullPrivacyNotice).Missing;
            var names = DocumentSections.FullPrivacyNotice.Where(section => missing.Contains(section.Key)).Select(static section => section.Name);
            return Error.BusinessRule(
                PrivacyNoticeRules.PrivacyNoticeSectionsMissing, $"Al aviso integral le faltan secciones obligatorias: {string.Join(", ", names)}.");
        }

        var kindText = kind.ToString();
        var last = await context.PrivacyNoticeVersions.AsNoTracking().Where(version => version.PrivacyNoticeId == notice.Id && version.Kind == kindText)
            .MaxAsync(static version => (int?)version.VersionNumber, cancellationToken)
            .ConfigureAwait(false);
        var first = last is null;
        if (!first && command.Draft.IsSubstantial is null)
        {
            return PrivacyNoticeRules.Invalid("isSubstantial", "Indica si el cambio es sustancial: si lo es, todas las personas tendrán que verlo de nuevo antes de registrar.");
        }

        var now = timeProvider.GetUtcNow();
        var current = await PrivacyNoticeRules.InForceAsync(context, notice.Id, kindText, cancellationToken).ConfigureAwait(false);
        if (current is not null)
        {
            current.Status = DocumentVersions.After(Enum.Parse<DocumentVersionStatus>(current.Status), DocumentVersionAction.Supersede).ToString();
        }

        if (kind == PrivacyNoticeKind.Full)
        {
            notice.FullDraftMarkdown = null;
        }
        else
        {
            notice.SimplifiedDraftMarkdown = null;
        }

        notice.UpdatedAtUtc = now.UtcDateTime;
        notice.UpdatedByUserId = command.Author;
        var version = new PrivacyNoticeVersion
        {
            Id = Guid.CreateVersion7(now),
            PrivacyNoticeId = notice.Id,
            Kind = kindText,
            VersionNumber = (last ?? 0) + 1,
            Status = DocumentVersions.After(DocumentVersionStatus.Draft, DocumentVersionAction.Publish).ToString(),
            ContentMarkdown = rendered.Content,
            ContentSha256 = rendered.ContentSha256,
            SectionsChecklistJson = JsonSerializer.Serialize(
                kind == PrivacyNoticeKind.Full ? DocumentSections.Check(rendered.Content, DocumentSections.FullPrivacyNotice).Present : []),
            IsSubstantial = first || command.Draft.IsSubstantial!.Value,
            PublishedAtUtc = now.UtcDateTime,
            PublishedByUserId = command.Author,
        };
        try
        {
            // The superseded version leaves the filtered unique index of the version in force before the new one enters it.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            context.PrivacyNoticeVersions.Add(version);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PrivacyNoticeRules.Stale();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return PrivacyNoticeRules.Stale();
        }

        await audit.RecordAsync(
            new AuditRecord(PrivacyNoticeRules.PrivacyNoticeVersionPublished, PrivacyNoticeRules.VersionEntity, version.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("privacyNoticeId", null, PrivacyNoticeRules.Text(notice.Id.ToString("D"))),
                    AuditChange.Plain("kind", null, PrivacyNoticeRules.Text(version.Kind)),
                    AuditChange.Plain("versionNumber", null, JsonValue.Create(version.VersionNumber)),
                    AuditChange.Plain("contentSha256", null, PrivacyNoticeRules.Text(AgreementRules.Hex(version.ContentSha256))),
                    AuditChange.Plain("isSubstantial", null, JsonValue.Create(version.IsSubstantial)),
                    AuditChange.Plain("supersededVersionId", null, current is null ? null : PrivacyNoticeRules.Text(current.Id.ToString("D"))),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return await PrivacyNoticeRules.ReadViewAsync(context, notice, cancellationToken).ConfigureAwait(false);
    }
}
