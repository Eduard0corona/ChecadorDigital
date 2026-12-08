using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>The agreements of the tenant, by title (07: <c>GET /agreements</c>).</summary>
/// <param name="EmployerId">Only the agreement of this employer; null for all.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListAgreementsQuery(Guid? EmployerId, int? Limit, string? Cursor) : IQuery<AgreementPage>;

/// <summary>An agreement with its draft and its versions (07: <c>GET /agreements/{id}</c>).</summary>
/// <param name="AgreementId">The agreement.</param>
internal sealed record GetAgreementQuery(Guid AgreementId) : IQuery<AgreementView>;

/// <summary>A published version with its exact text (07: <c>GET /agreements/{id}/versions/{versionId}</c>).</summary>
/// <param name="AgreementId">The agreement.</param>
/// <param name="VersionId">The version.</param>
internal sealed record GetAgreementVersionQuery(Guid AgreementId, Guid VersionId) : IQuery<AgreementVersionView>;

/// <summary>The administrator creates the agreement of an employer (07: <c>POST /agreements</c>).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="Draft">The employer, the title and the first draft.</param>
internal sealed record CreateAgreementCommand(UserId Author, CreateAgreementDraft Draft) : ICommand<AgreementView>;

/// <summary>The administrator saves the draft of the next version (07: <c>POST /agreements/{id}/versions</c>).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="AgreementId">The agreement.</param>
/// <param name="IfMatch">The <c>ETag</c> of the agreement that was read.</param>
/// <param name="Edit">The title and the draft.</param>
internal sealed record SaveAgreementDraftCommand(UserId Author, Guid AgreementId, string? IfMatch, AgreementDraftEdit Edit) : ICommand<AgreementView>;

/// <summary>The administrator publishes the draft as the version in force (07: <c>POST /agreements/{id}/publish</c>, RN-189).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="AgreementId">The agreement.</param>
/// <param name="IfMatch">The <c>ETag</c> of the agreement that was read: it pins the draft reviewed.</param>
/// <param name="Draft">Whether the change is substantial.</param>
internal sealed record PublishAgreementCommand(UserId Author, Guid AgreementId, string? IfMatch, PublishAgreementDraft Draft) : ICommand<AgreementView>;

/// <summary>The administrator withdraws the version in force without a successor (<c>POST /agreements/{id}/retire</c>, RN-189).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="AgreementId">The agreement.</param>
/// <param name="IfMatch">The <c>ETag</c> of the agreement that was read.</param>
internal sealed record RetireAgreementVersionCommand(UserId Author, Guid AgreementId, string? IfMatch) : ICommand<AgreementView>;

/// <summary>The shape of an agreement, its answers and its audit. Messages in es-MX (05 §14).</summary>
internal static class AgreementRules
{
    /// <summary>The employer already has an agreement (409). <c>SUPUESTO</c> (part 20d): 07 has no code for it; it follows <c>DuplicateEmployerRfc</c>.</summary>
    public const string DuplicateAgreement = nameof(DuplicateAgreement);

    /// <summary>
    /// The draft lacks a mandatory section of NRM-015 (422). <c>SUPUESTO</c> (part 20d): 07 says "publicar exige secciones NRM-015" without a code.
    /// </summary>
    public const string AgreementSectionsMissing = nameof(AgreementSectionsMissing);

    /// <summary>
    /// The draft inserts a variable whose value the server cannot resolve yet (422). <c>SUPUESTO</c> (part 20d): only <c>{razon_social}</c> has a source
    /// today; the others get theirs with the blocks of their configuration.
    /// </summary>
    public const string TemplateVariableUnavailable = nameof(TemplateVariableUnavailable);

    /// <summary>A transition the version or the draft does not allow (07 §1.5): nothing to publish or nothing in force to retire.</summary>
    public const string InvalidStateTransition = nameof(InvalidStateTransition);

    /// <summary>The audited actions (06 ENT-AuditEntry).</summary>
    public const string AgreementCreated = nameof(AgreementCreated);

    public const string AgreementDraftSaved = nameof(AgreementDraftSaved);

    public const string AgreementVersionPublished = nameof(AgreementVersionPublished);

    public const string AgreementVersionRetired = nameof(AgreementVersionRetired);

    /// <summary>The kinds of entity of the audit log: the agreement and its versions.</summary>
    public const string AgreementEntity = nameof(TimeRecordingAgreement);

    public const string VersionEntity = nameof(TimeRecordingAgreementVersion);

    /// <summary>The variable of the legal name of the employer, the only one with a source in part 20d.</summary>
    public const string LegalNameVariable = "razon_social";

    /// <summary>
    /// The variables publishing can resolve today. <c>SUPUESTO</c> (part 20d): <c>{razon_social}</c> comes from the employer (Organization). The policies
    /// behind the others are set per policy group, work site or worker, not per employer, or do not exist yet (the weekly summary, the travel time, the
    /// retention by category): one agreement per employer cannot print one value for them without inventing it. They stay in the catalog of the editor,
    /// marked unavailable, and a draft that inserts them is not published until their source exists.
    /// </summary>
    public static readonly IReadOnlySet<string> AvailableVariables = new HashSet<string>(StringComparer.Ordinal) { LegalNameVariable };

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static readonly string InForce = nameof(DocumentVersionStatus.Published);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El convenio no existe.");

    public static Error VersionNotFound() => Error.NotFound(ErrorCodes.NotFound, "La versión del convenio no existe.");

    public static Error EmployerNotFound() => Error.NotFound(ErrorCodes.NotFound, "La razón social no existe.");

    public static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "El convenio cambió desde que lo consultaste: vuelve a leerlo y aplica el cambio sobre la versión nueva.");

    public static Error Duplicate() => Error.Conflict(DuplicateAgreement, "La razón social ya tiene un convenio: edita su borrador.");

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>Compares the version of <paramref name="ifMatch"/> with the one read; null when they match (the save compares it once more).</summary>
    public static Error? Expect(TimeRecordingAgreement agreement, string? ifMatch)
    {
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(agreement.RowVersion) ? Stale() : null;
    }

    public static void Title(List<Error> errors, string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            errors.Add(Invalid("title", "El título del convenio es obligatorio."));
        }
        else if (title.Trim().Length > ComplianceDbContext.TitleMaxLength)
        {
            errors.Add(Invalid("title", string.Create(CultureInfo.InvariantCulture, $"El título del convenio tiene a lo más {ComplianceDbContext.TitleMaxLength} caracteres.")));
        }
    }

    /// <summary>The problems of a draft as validation errors of <c>draftMarkdown</c>.</summary>
    public static void Draft(List<Error> errors, string? draft)
    {
        if (draft is null)
        {
            errors.Add(Invalid("draftMarkdown", "Falta el texto del borrador."));
            return;
        }

        foreach (var problem in DocumentTemplate.Check(draft, DocumentTemplate.AgreementVariables))
        {
            errors.Add(Invalid("draftMarkdown", problem switch
            {
                TemplateProblem.Empty => "El borrador está vacío.",
                TemplateProblem.TooLong => string.Create(CultureInfo.InvariantCulture, $"El borrador tiene a lo más {DocumentTemplate.MaxLength} caracteres."),
                _ => $"El borrador usa variables que el convenio no tiene: {string.Join(", ", Unknown(draft).Select(static name => $"{{{name}}}"))}.",
            }));
        }
    }

    public static string Instant(DateTime utc) => InstantText.Format(NodaTime.Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    public static string Hex(byte[] hash) => Convert.ToHexStringLower(hash);

    public static AgreementVersionSummary Summary(TimeRecordingAgreementVersion version) => new(
        version.Id, version.VersionNumber, version.Status, version.IsSubstantial, Instant(version.PublishedAtUtc), version.PublishedByUserId.Value, Hex(version.ContentSha256));

    public static AgreementVersionView VersionView(TimeRecordingAgreementVersion version) => new(
        version.Id,
        version.AgreementId,
        version.VersionNumber,
        version.Status,
        version.IsSubstantial,
        Instant(version.PublishedAtUtc),
        version.PublishedByUserId.Value,
        version.ContentMarkdown,
        Hex(version.ContentSha256),
        JsonSerializer.Deserialize<string[]>(version.SectionsChecklistJson) ?? []);

    /// <summary>The view of an agreement: its draft checked against NRM-015 and its versions from the newest.</summary>
    public static AgreementView View(TimeRecordingAgreement agreement, IEnumerable<TimeRecordingAgreementVersion> versions)
    {
        var present = agreement.DraftMarkdown is { } draft ? DocumentSections.Check(draft, DocumentSections.Agreement).Present : [];
        return new(
            agreement.Id,
            agreement.EmployerId,
            agreement.Title,
            agreement.DraftMarkdown,
            agreement.DraftMarkdown is { } text ? Hex(DocumentTemplate.Sha256(text)) : null,
            [.. DocumentSections.Agreement.Select(section => new DocumentSectionState(section.Key, section.Name, present.Contains(section.Key)))],
            [.. DocumentTemplate.AgreementVariables.Select(static variable => new DocumentVariableView(variable.Key, variable.Description, AvailableVariables.Contains(variable.Key)))],
            [.. versions.OrderByDescending(static version => version.VersionNumber).Select(Summary)],
            EntityTags.Format(agreement.RowVersion));
    }

    /// <summary>The versions of an agreement, read again after a change.</summary>
    public static async Task<AgreementView> ReadViewAsync(ComplianceDbContext context, TimeRecordingAgreement agreement, CancellationToken cancellationToken)
    {
        var versions = await context.AgreementVersions.AsNoTracking().Where(version => version.AgreementId == agreement.Id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return View(agreement, versions);
    }

    /// <summary>The version in force of an agreement, tracked; null when none.</summary>
    public static Task<TimeRecordingAgreementVersion?> InForceAsync(ComplianceDbContext context, Guid agreement, CancellationToken cancellationToken) =>
        context.AgreementVersions.SingleOrDefaultAsync(version => version.AgreementId == agreement && version.Status == InForce, cancellationToken);

    public static JsonValue Text(string value) => JsonValue.Create(value);

    private static IEnumerable<string> Unknown(string draft) =>
        DocumentTemplate.Names(draft).Where(static name => !DocumentTemplate.AgreementVariables.Any(variable => variable.Key == name));
}

internal sealed class ListAgreementsValidator : IValidator<ListAgreementsQuery>
{
    public IReadOnlyList<Error> Validate(ListAgreementsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(AgreementRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, ListAgreementsHandler.Filters(instance)) is null)
        {
            errors.Add(AgreementRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

internal sealed class CreateAgreementValidator : IValidator<CreateAgreementCommand>
{
    public IReadOnlyList<Error> Validate(CreateAgreementCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [AgreementRules.Invalid("body", "Falta el convenio.")];
        }

        List<Error> errors = [];
        if (draft.EmployerId is null)
        {
            errors.Add(AgreementRules.Invalid("employerId", "Falta la razón social del convenio."));
        }

        AgreementRules.Title(errors, draft.Title);
        if (draft.DraftMarkdown is not null)
        {
            AgreementRules.Draft(errors, draft.DraftMarkdown);
        }

        return errors;
    }
}

internal sealed class SaveAgreementDraftValidator : IValidator<SaveAgreementDraftCommand>
{
    public IReadOnlyList<Error> Validate(SaveAgreementDraftCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Edit is not { } edit)
        {
            return [AgreementRules.Invalid("body", "Falta el borrador.")];
        }

        List<Error> errors = [];
        AgreementRules.Title(errors, edit.Title);
        AgreementRules.Draft(errors, edit.DraftMarkdown);
        return errors;
    }
}

/// <summary>
/// The agreements of the tenant by title, with the version in force of each one; the drafts are not read. An employer of the filter that is not of the tenant
/// does not exist here (404, 07 §2.4).
/// </summary>
internal sealed class ListAgreementsHandler(ComplianceDbContext context, IOrganizationQueries organization) : IQueryHandler<ListAgreementsQuery, AgreementPage>
{
    private static readonly string InForce = nameof(DocumentVersionStatus.Published);

    /// <summary>The fingerprint of the filters a cursor belongs to.</summary>
    public static string Filters(ListAgreementsQuery query) => query.EmployerId is { } employer ? $"employerId={employer:N}" : string.Empty;

    public async Task<Result<AgreementPage>> Handle(ListAgreementsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var agreements = context.Agreements.AsNoTracking();
        if (query.EmployerId is { } employer)
        {
            if (!await organization.EmployerExistsAsync(employer, cancellationToken).ConfigureAwait(false))
            {
                return AgreementRules.EmployerNotFound();
            }

            agreements = agreements.Where(agreement => agreement.EmployerId == employer);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            agreements = agreements.Where(agreement => agreement.Title.CompareTo(after.Name) > 0 || (agreement.Title == after.Name && agreement.Id > after.Id));
        }

        var page = await agreements.OrderBy(static agreement => agreement.Title).ThenBy(static agreement => agreement.Id).Take(limit + 1)
            .Select(agreement => new
            {
                agreement.Id,
                agreement.EmployerId,
                agreement.Title,
                HasDraft = agreement.DraftMarkdown != null,
                // Only the columns of the summary: the text of the version (up to 200 000 characters) is not read for a list.
                InForce = context.AgreementVersions
                    .Where(version => version.AgreementId == agreement.Id && version.Status == InForce)
                    .Select(static version => new
                    {
                        version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256,
                    })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Title, items[^1].Id).Encode(filters) : null;
        return new AgreementPage(
            [.. items.Select(static item => new AgreementSummary(
                item.Id,
                item.EmployerId,
                item.Title,
                item.HasDraft,
                item.InForce is not { } version
                    ? null
                    : new AgreementVersionSummary(
                        version.Id,
                        version.VersionNumber,
                        version.Status,
                        version.IsSubstantial,
                        AgreementRules.Instant(version.PublishedAtUtc),
                        version.PublishedByUserId.Value,
                        AgreementRules.Hex(version.ContentSha256))))],
            next);
    }
}

internal sealed class GetAgreementHandler(ComplianceDbContext context) : IQueryHandler<GetAgreementQuery, AgreementView>
{
    public async Task<Result<AgreementView>> Handle(GetAgreementQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var agreement = await context.Agreements.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.AgreementId, cancellationToken).ConfigureAwait(false);
        return agreement is null ? AgreementRules.NotFound() : await AgreementRules.ReadViewAsync(context, agreement, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetAgreementVersionHandler(ComplianceDbContext context) : IQueryHandler<GetAgreementVersionQuery, AgreementVersionView>
{
    public async Task<Result<AgreementVersionView>> Handle(GetAgreementVersionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var version = await context.AgreementVersions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == query.VersionId && row.AgreementId == query.AgreementId, cancellationToken)
            .ConfigureAwait(false);
        return version is null ? AgreementRules.VersionNotFound() : AgreementRules.VersionView(version);
    }
}

/// <summary>
/// Writes the agreement of an employer of the tenant, one per employer (<c>CIX_TimeRecordingAgreement</c>), with its first draft in canonical form, and
/// audits it. The draft goes to the audit log only as its hash.
/// </summary>
internal sealed class CreateAgreementHandler(ComplianceDbContext context, IOrganizationQueries organization, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateAgreementCommand, AgreementView>
{
    public async Task<Result<AgreementView>> Handle(CreateAgreementCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var employer = draft.EmployerId!.Value;
        if (!await organization.EmployerExistsAsync(employer, cancellationToken).ConfigureAwait(false))
        {
            return AgreementRules.EmployerNotFound();
        }

        if (await context.Agreements.AsNoTracking().AnyAsync(row => row.EmployerId == employer, cancellationToken).ConfigureAwait(false))
        {
            return AgreementRules.Duplicate();
        }

        var now = timeProvider.GetUtcNow();
        var agreement = new TimeRecordingAgreement
        {
            Id = Guid.CreateVersion7(now),
            EmployerId = employer,
            Title = draft.Title!.Trim(),
            DraftMarkdown = draft.DraftMarkdown is { } text ? DocumentTemplate.Canonical(text) : null,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.Agreements.Add(agreement);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two administrators created the agreement of the same employer at the same instant: the unique key kept the first one.
            return AgreementRules.Duplicate();
        }

        await audit.RecordAsync(
            new AuditRecord(AgreementRules.AgreementCreated, AgreementRules.AgreementEntity, agreement.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("employerId", null, AgreementRules.Text(employer.ToString("D"))),
                    AuditChange.Plain("title", null, AgreementRules.Text(agreement.Title)),
                    AuditChange.Plain("draftSha256", null, agreement.DraftMarkdown is { } saved ? AgreementRules.Text(AgreementRules.Hex(DocumentTemplate.Sha256(saved))) : null),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return AgreementRules.View(agreement, []);
    }
}

/// <summary>Replaces the title and the draft of the next version, in canonical form, over the version of the agreement that was read.</summary>
internal sealed class SaveAgreementDraftHandler(ComplianceDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<SaveAgreementDraftCommand, AgreementView>
{
    public async Task<Result<AgreementView>> Handle(SaveAgreementDraftCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var agreement = await context.Agreements.SingleOrDefaultAsync(row => row.Id == command.AgreementId, cancellationToken).ConfigureAwait(false);
        if (agreement is null)
        {
            return AgreementRules.NotFound();
        }

        if (AgreementRules.Expect(agreement, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var title = command.Edit.Title!.Trim();
        var draft = DocumentTemplate.Canonical(command.Edit.DraftMarkdown!);
        List<AuditChange> changes = [];
        if (!string.Equals(agreement.Title, title, StringComparison.Ordinal))
        {
            changes.Add(AuditChange.Plain("title", AgreementRules.Text(agreement.Title), AgreementRules.Text(title)));
        }

        if (!string.Equals(agreement.DraftMarkdown, draft, StringComparison.Ordinal))
        {
            changes.Add(AuditChange.Plain(
                "draftSha256",
                agreement.DraftMarkdown is { } before ? AgreementRules.Text(AgreementRules.Hex(DocumentTemplate.Sha256(before))) : null,
                AgreementRules.Text(AgreementRules.Hex(DocumentTemplate.Sha256(draft)))));
        }

        if (changes.Count > 0)
        {
            agreement.Title = title;
            agreement.DraftMarkdown = draft;
            agreement.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            agreement.UpdatedByUserId = command.Author;
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                return AgreementRules.Stale();
            }
        }

        await audit.RecordAsync(
            new AuditRecord(AgreementRules.AgreementDraftSaved, AgreementRules.AgreementEntity, agreement.Id.ToString("D")) { Changes = changes },
            cancellationToken).ConfigureAwait(false);
        return await AgreementRules.ReadViewAsync(context, agreement, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Publishes the draft as the version in force (RN-189): it must have every section of NRM-015 and insert only variables the server can resolve. The
/// variables are resolved once, with the configuration of the employer at this instant, and the text is stored canonical with its SHA-256, the evidence of
/// what is accepted (RN-161). The version in force, if any, is superseded first; the draft is cleared; <c>AgreementVersionPublishedV1</c> goes to the outbox
/// and the entry to the audit log, all in the transaction of the command. The first version is always substantial; from the second the administrator says
/// whether the change is (PRV-007, UX-097).
/// </summary>
internal sealed class PublishAgreementHandler(
    ComplianceDbContext context, IOrganizationQueries organization, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<PublishAgreementCommand, AgreementView>
{
    public async Task<Result<AgreementView>> Handle(PublishAgreementCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var agreement = await context.Agreements.SingleOrDefaultAsync(row => row.Id == command.AgreementId, cancellationToken).ConfigureAwait(false);
        if (agreement is null)
        {
            return AgreementRules.NotFound();
        }

        if (AgreementRules.Expect(agreement, command.IfMatch) is { } stale)
        {
            return stale;
        }

        if (agreement.DraftMarkdown is not { } draft)
        {
            return Error.Conflict(AgreementRules.InvalidStateTransition, "El convenio no tiene borrador que publicar: guarda uno primero.");
        }

        var unavailable = DocumentTemplate.Names(draft).Where(static name => !AgreementRules.AvailableVariables.Contains(name)).ToList();
        if (unavailable.Count > 0)
        {
            return Error.BusinessRule(
                AgreementRules.TemplateVariableUnavailable,
                $"El borrador usa variables que todavía no se pueden llenar: {string.Join(", ", unavailable.Select(static name => $"{{{name}}}"))}. Escribe ese texto directamente.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (DocumentTemplate.Names(draft).Contains(AgreementRules.LegalNameVariable))
        {
            if (await organization.GetEmployerLegalNameAsync(agreement.EmployerId, cancellationToken).ConfigureAwait(false) is not { } legalName)
            {
                return AgreementRules.EmployerNotFound();
            }

            values[AgreementRules.LegalNameVariable] = legalName;
        }

        var rendered = DocumentTemplate.Render(draft, values);
        var sections = DocumentSections.Check(rendered.Content, DocumentSections.Agreement);
        if (!sections.IsComplete)
        {
            var missing = DocumentSections.Agreement.Where(section => sections.Missing.Contains(section.Key)).Select(static section => section.Name);
            return Error.BusinessRule(AgreementRules.AgreementSectionsMissing, $"Al convenio le faltan secciones obligatorias: {string.Join(", ", missing)}.");
        }

        var last = await context.AgreementVersions.AsNoTracking().Where(version => version.AgreementId == agreement.Id)
            .MaxAsync(static version => (int?)version.VersionNumber, cancellationToken)
            .ConfigureAwait(false);
        var first = last is null;
        if (!first && command.Draft.IsSubstantial is null)
        {
            return AgreementRules.Invalid("isSubstantial", "Indica si el cambio es sustancial: si lo es, todas las personas tendrán que aceptarlo de nuevo.");
        }

        var now = timeProvider.GetUtcNow();
        var current = await AgreementRules.InForceAsync(context, agreement.Id, cancellationToken).ConfigureAwait(false);
        if (current is not null)
        {
            current.Status = DocumentVersions.After(Enum.Parse<DocumentVersionStatus>(current.Status), DocumentVersionAction.Supersede).ToString();
        }

        agreement.DraftMarkdown = null;
        agreement.UpdatedAtUtc = now.UtcDateTime;
        agreement.UpdatedByUserId = command.Author;
        var version = new TimeRecordingAgreementVersion
        {
            Id = Guid.CreateVersion7(now),
            AgreementId = agreement.Id,
            VersionNumber = (last ?? 0) + 1,
            Status = DocumentVersions.After(DocumentVersionStatus.Draft, DocumentVersionAction.Publish).ToString(),
            ContentMarkdown = rendered.Content,
            ContentSha256 = rendered.ContentSha256,
            SectionsChecklistJson = JsonSerializer.Serialize(sections.Present),
            IsSubstantial = first || command.Draft.IsSubstantial!.Value,
            PublishedAtUtc = now.UtcDateTime,
            PublishedByUserId = command.Author,
        };
        try
        {
            // The superseded version leaves the filtered unique index of the version in force before the new one enters it.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            context.AgreementVersions.Add(version);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AgreementRules.Stale();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return AgreementRules.Stale();
        }

        outbox.Add(new AgreementVersionPublishedV1(version.Id, agreement.Id, agreement.EmployerId, version.VersionNumber, version.IsSubstantial));
        await audit.RecordAsync(
            new AuditRecord(AgreementRules.AgreementVersionPublished, AgreementRules.VersionEntity, version.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("agreementId", null, AgreementRules.Text(agreement.Id.ToString("D"))),
                    AuditChange.Plain("versionNumber", null, JsonValue.Create(version.VersionNumber)),
                    AuditChange.Plain("contentSha256", null, AgreementRules.Text(AgreementRules.Hex(version.ContentSha256))),
                    AuditChange.Plain("isSubstantial", null, JsonValue.Create(version.IsSubstantial)),
                    AuditChange.Plain("supersededVersionId", null, current is null ? null : AgreementRules.Text(current.Id.ToString("D"))),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return await AgreementRules.ReadViewAsync(context, agreement, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Withdraws the version in force without a successor (RN-189). <c>SUPUESTO</c> (part 20d): 07 has no route for it, and the machine of 20a allows it to the
/// administrator; nothing is left to accept, and the acceptances already given stay as the evidence of the records made under them. The agreement is
/// stamped, so its <c>ETag</c> moves, and <see cref="AgreementVersionRetiredV1"/> goes to the outbox in the same transaction (part 20d-2).
/// </summary>
internal sealed class RetireAgreementVersionHandler(ComplianceDbContext context, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<RetireAgreementVersionCommand, AgreementView>
{
    public async Task<Result<AgreementView>> Handle(RetireAgreementVersionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var agreement = await context.Agreements.SingleOrDefaultAsync(row => row.Id == command.AgreementId, cancellationToken).ConfigureAwait(false);
        if (agreement is null)
        {
            return AgreementRules.NotFound();
        }

        if (AgreementRules.Expect(agreement, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var current = await AgreementRules.InForceAsync(context, agreement.Id, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Error.Conflict(AgreementRules.InvalidStateTransition, "El convenio no tiene una versión vigente que retirar.");
        }

        var before = current.Status;
        current.Status = DocumentVersions.After(Enum.Parse<DocumentVersionStatus>(before), DocumentVersionAction.Retire).ToString();
        agreement.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        agreement.UpdatedByUserId = command.Author;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AgreementRules.Stale();
        }

        outbox.Add(new AgreementVersionRetiredV1(current.Id, agreement.Id, agreement.EmployerId));
        await audit.RecordAsync(
            new AuditRecord(AgreementRules.AgreementVersionRetired, AgreementRules.VersionEntity, current.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("status", AgreementRules.Text(before), AgreementRules.Text(current.Status))],
            },
            cancellationToken).ConfigureAwait(false);
        return await AgreementRules.ReadViewAsync(context, agreement, cancellationToken).ConfigureAwait(false);
    }
}
