using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using NodaTime;
using Microsoft.Extensions.Options;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// A person asks for the export of the electronic record for an authority (07: <c>POST /exports/authority</c>, "HR, ADM, AUD (si se otorga) — reauth", K;
/// RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1, RN-242; BLK-F1-029 part 29e).
/// </summary>
/// <param name="Author">The caller, who requests it.</param>
/// <param name="Scope">The scope of the caller for <c>Export.Authority</c>.</param>
/// <param name="Draft">What they ask for.</param>
internal sealed record RequestAuthorityExportCommand(UserId Author, EmployeeScope Scope, AuthorityExportDraft Draft) : ICommand<ExportAccepted>;

/// <summary>What the request of an authority export shares with its validator and with the reads of 29e.</summary>
internal static class AuthorityExports
{
    /// <summary>The action of 06 ENT-AuditEntry for a requested export (PRV-035, SEC-054: "registro en la bitácora").</summary>
    public const string ExportRequested = nameof(ExportRequested);

    /// <summary>The entity of the audit entries of an export.</summary>
    public const string ExportJobEntity = "ExportJob";

    /// <summary>The longest code of a template (<c>plat.AuthorityExportTemplate.Code</c>, 64 characters).</summary>
    public const int MaxTemplateCodeLength = 64;

    /// <summary>
    /// The zone of reference of the platform, where "today" ends the period (29b) and picks the template in force (RN-242). <c>SUPUESTO</c> (note §7): it
    /// is <c>America/Mexico_City</c>, not the default zone of the tenant, because the catalogue of Platform decides in it which version is in force and
    /// Organization reads in it the assignments of today; a request in another zone would ask for a day the catalogue does not consider.
    /// </summary>
    public static readonly DateTimeZone ReferenceZone = JornadaTzdb.Provider["America/Mexico_City"];

    private static readonly LocalDatePattern DateText = LocalDatePattern.Iso;

    /// <summary>A date written exactly as the API writes it (<c>2027-01-31</c>); null for anything else.</summary>
    public static LocalDate? Date(string? text) =>
        text is not null && DateText.Parse(text) is { Success: true } parsed && DateText.Format(parsed.Value) == text && parsed.Value.Year is >= 1900 and <= 9998
            ? parsed.Value
            : null;

    /// <summary>The text of a date as the API writes it.</summary>
    public static string Text(LocalDate date) => DateText.Format(date);

    /// <summary>An error of one field of the body.</summary>
    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

internal sealed class RequestAuthorityExportValidator : IValidator<RequestAuthorityExportCommand>
{
    public IReadOnlyList<Error> Validate(RequestAuthorityExportCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [];
        if (draft.EmployerId is null)
        {
            errors.Add(AuthorityExports.Invalid("employerId", "Elige la razón social."));
        }

        if (AuthorityExports.Date(draft.From) is null)
        {
            errors.Add(AuthorityExports.Invalid("from", "La fecha inicial es una fecha como 2027-01-01."));
        }

        if (AuthorityExports.Date(draft.To) is null)
        {
            errors.Add(AuthorityExports.Invalid("to", "La fecha final es una fecha como 2027-06-30."));
        }

        if (draft.Template is { } template)
        {
            if (string.IsNullOrWhiteSpace(template.Code) || template.Code.Length > AuthorityExports.MaxTemplateCodeLength)
            {
                errors.Add(AuthorityExports.Invalid(
                    "template.code",
                    string.Create(CultureInfo.InvariantCulture, $"Escribe el código de la plantilla, de a lo más {AuthorityExports.MaxTemplateCodeLength} caracteres.")));
            }

            if (template.Version is < 1)
            {
                errors.Add(AuthorityExports.Invalid("template.version", "La versión de la plantilla es un número desde 1."));
            }
        }

        return errors;
    }
}

/// <summary>
/// Queues an authority export (07 <c>POST /exports/authority</c>): the rules of the request (29b), the employer, the work sites and the workers it names,
/// the scope of the caller over them, the template it is generated with, the row of <c>rep.ExportJob</c> in <c>Queued</c>, the audit entry
/// <see cref="AuthorityExports.ExportRequested"/> and <see cref="ExportRequestedV1"/> in the outbox, in one transaction. The worker gives it to the
/// queue <c>exports</c>, where <see cref="GenerateExportJob"/> generates it (part 29g-3).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 29e): the scope of the caller covers the whole request or the request is refused (403), and the file never depends on who asked
/// for it once it is queued. It covers it when it reaches the whole tenant or the employer, when every work site named is a work site of its assignment,
/// or when it reaches today every worker named. A request without work sites nor workers needs the whole tenant or the employer. A scope of an area or a
/// team names its workers one by one; a worker who already left is out of a scope of today, so their record is exported by whoever reaches the employer
/// or their work site (RF-AUT-001 CA1).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the own scope of <c>Export.Authority</c> (S, "constancia propia" in the matrix) is the certificate of the worker (RF-MAR-014), not this
/// package, which 07 gives to HR, the administrator and the auditor: a scope that reaches no unit of the organization (only the own records of the
/// caller) finds no employer (404, as one that does not exist, so it cannot tell which exist; and 403 stays for the roles outside the matrix, SEC-029).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the auditor holds <c>Export.Authority</c> only "si se otorga" (07), and that grant (<c>ExplicitGrant</c>) has no storage yet, so their
/// scope reaches nobody and they find no employer (404) until the grant arrives (fails closed).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the template is optional; without it the export goes with the one in force today, and with it, with that code and version among those
/// of today (RN-242: "vigente o anterior"); with a code and no version, the newest of that code.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a work site or a worker named that does not exist in the tenant (or is of another tenant) is a 404, as the employer (SEC-003); a work
/// site of the tenant where the employer did not operate in the period is a 400 in <c>workSiteIds</c>.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the reference and the justification are free text that may name someone, so the audit entry keeps only their digest (as the reference
/// of an acceptance on paper, part 20g) and their text stays on the request, whose content never changes (<c>TR_ExportJob_ContentImmutable</c>).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 29e-3): the exports in progress of 07 §1.7 ("≤ 3 en curso") are those of the tenant waiting or being generated, of any kind and
/// of any requester; a request past them is a 429 <c>RateLimited</c> with <c>Retry-After</c> (<see cref="ExportQueue"/>), counted after every other check.
/// </para>
/// </remarks>
internal sealed class RequestAuthorityExportHandler(
    ReportingDbContext context,
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    IAuthorityExportTemplates templates,
    IAuditTrail audit,
    IOutbox outbox,
    ITenantContext tenantContext,
    IOptions<ExportQueueLimits> queueLimits,
    TimeProvider timeProvider)
    : ICommandHandler<RequestAuthorityExportCommand, ExportAccepted>
{
    public async Task<Result<ExportAccepted>> Handle(RequestAuthorityExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var now = timeProvider.GetUtcNow();
        var today = Instant.FromDateTimeOffset(now).InZone(AuthorityExports.ReferenceZone).Date;
        var input = new AuthorityExportInput(
            draft.EmployerId ?? throw new InvalidOperationException("The validator admitted a request without an employer."),
            draft.WorkSiteIds,
            draft.EmployeeIds,
            AuthorityExports.Date(draft.From) ?? throw new InvalidOperationException("The validator admitted a request without a valid first date."),
            AuthorityExports.Date(draft.To) ?? throw new InvalidOperationException("The validator admitted a request without a valid last date."),
            draft.ReasonCode,
            draft.Reference,
            draft.IncludeSensitive?.Coordinates ?? false,
            draft.IncludeSensitive?.Selfies ?? false,
            draft.SensitiveJustification);
        if (AuthorityExportRequests.Check(input, today, out var problems) is not { } request)
        {
            return Refusal(problems);
        }

        // A scope that reaches no unit of the organization (the own records, or the auditor without their grant) finds no employer, as one that does not
        // exist: it cannot tell which exist (the second and third SUPUESTO).
        if ((!command.Scope.IsWholeTenant && command.Scope.Units.IsEmpty)
            || !await organization.EmployerExistsAsync(request.EmployerId, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No encontramos esa razón social.");
        }

        if (!await CoversAsync(command.Scope, request, cancellationToken).ConfigureAwait(false))
        {
            return Error.Forbidden(
                ErrorCodes.Forbidden,
                "Tu alcance no cubre todo lo que pides: elige centros de trabajo o trabajadores que alcanzas, o pide la exportación a quien alcanza la razón social.");
        }

        if (await WorkSiteProblemAsync(request, cancellationToken).ConfigureAwait(false) is { } workSites)
        {
            return workSites;
        }

        if (await EmployeeProblemAsync(request, cancellationToken).ConfigureAwait(false) is { } employees)
        {
            return employees;
        }

        var choices = await templates.GetChoicesAsync(today, cancellationToken).ConfigureAwait(false);
        if (Template(choices, draft.Template) is not { } template)
        {
            // Without one in force (the catalogue always has its own format, RN-242) there is nothing to choose: 400 in template too, as 07 lists no other code.
            return AuthorityExports.Invalid(
                "template",
                draft.Template is null
                    ? "No hay una plantilla de exportación vigente hoy: avisa a soporte."
                    : "Esa plantilla no existe o no se puede usar hoy: elige la vigente o una anterior.");
        }

        // 07 §1.7 exports: at most InProgress exports of the tenant waiting or running, counted under the lock of the tenant (part 29e-3). Last of the
        // checks, so a request with a mistake hears about its mistake and not about the queue.
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("An export is of one tenant: a command runs with its tenant in scope.");
        if (await ExportQueue.RefusalAsync(context, tenant, queueLimits.Value, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return full;
        }

        var job = new ExportJob
        {
            Id = Guid.CreateVersion7(now),
            Kind = nameof(ExportKind.Authority),
            Status = nameof(ExportJobStatus.Queued),
            FiltersJson = Filters(request).ToJsonString(),
            TemplateId = template.Id,
            ReasonCode = request.Reason.ToString(),
            Reference = request.Reference,
            IncludeSensitive = request.IncludesSensitive,
            SensitiveJustification = request.SensitiveJustification,
            RequestedByUserId = command.Author,
            RequestedAtUtc = now.UtcDateTime,
            ExpiresAtUtc = ExportJobs.ExpiresAt(Instant.FromDateTimeOffset(now)).ToDateTimeUtc(),
            CutoffJson = "{}",
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.ExportJobs.Add(job);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // To the queue exports if and only if the request commits (part 29g-3).
        outbox.Add(new ExportRequestedV1(job.Id));

        // IAuditTrail: last. Who, what it reaches, why and with what (PRV-035): the free texts only as their digest.
        List<AuditChange> changes =
        [
            AuditChange.Plain("status", null, JsonValue.Create(job.Status)),
            AuditChange.Plain("reasonCode", null, JsonValue.Create(job.ReasonCode)),
            AuditChange.Personal("reference", null, request.Reference),
            AuditChange.Plain("templateId", null, JsonValue.Create(template.Id.ToString("D"))),
            AuditChange.Plain("templateCode", null, JsonValue.Create(template.Code)),
            AuditChange.Plain("templateVersion", null, JsonValue.Create(template.Version)),
            AuditChange.Plain("includeCoordinates", null, JsonValue.Create(request.IncludeCoordinates)),
            AuditChange.Plain("includeSelfies", null, JsonValue.Create(request.IncludeSelfies)),
        ];
        if (request.SensitiveJustification is { } justification)
        {
            changes.Add(AuditChange.Personal("sensitiveJustification", null, justification));
        }

        await audit.RecordAsync(
            new AuditRecord(AuthorityExports.ExportRequested, AuthorityExports.ExportJobEntity, job.Id.ToString("D"))
            {
                Scope = Filters(request),
                Changes = changes,
                Reason = job.ReasonCode,
            },
            cancellationToken).ConfigureAwait(false);
        return new ExportAccepted(job.Id, job.Status);
    }

    /// <summary>What the file covers, as <c>FiltersJson</c> keeps it and the audit entry shows it: identifiers and dates, nothing personal.</summary>
    internal static JsonObject Filters(AuthorityExportRequest request) => new()
    {
        ["employerId"] = request.EmployerId.ToString("D"),
        ["workSiteIds"] = new JsonArray([.. request.WorkSiteIds.Select(static id => (JsonNode?)JsonValue.Create(id.ToString("D")))]),
        ["employeeIds"] = new JsonArray([.. request.EmployeeIds.Select(static id => (JsonNode?)JsonValue.Create(id.ToString("D")))]),
        ["from"] = AuthorityExports.Text(request.From),
        ["to"] = AuthorityExports.Text(request.To),
        ["includeSensitive"] = new JsonObject { ["coordinates"] = request.IncludeCoordinates, ["selfies"] = request.IncludeSelfies },
    };

    /// <summary>
    /// The template of the request among <paramref name="choices"/> (the one in force first): the one in force without a reference, else the one with that
    /// code and version, or the newest of that code without a version; null when none fits.
    /// </summary>
    internal static AuthorityExportTemplateChoice? Template(IReadOnlyList<AuthorityExportTemplateChoice> choices, ExportTemplateReference? reference)
    {
        if (reference is null)
        {
            return choices.FirstOrDefault(static choice => choice.InForce);
        }

        var code = reference.Code?.Trim();
        return choices
            .Where(choice => string.Equals(choice.Code, code, StringComparison.Ordinal) && (reference.Version is null || choice.Version == reference.Version))
            .OrderByDescending(static choice => choice.Version)
            .FirstOrDefault();
    }

    /// <summary>The answer to a request that breaks its rules: 422 with the code of 07 for the reason or the justification, 400 with every field otherwise.</summary>
    private static Error Refusal(IReadOnlyList<ExportRequestProblem> problems)
    {
        var code = AuthorityExportRequests.CodeOf(problems);
        if (code != ErrorCodes.ValidationFailed)
        {
            return Error.BusinessRule(code, problems.First(problem => problem.Code == code).Message);
        }

        var fields = problems
            .GroupBy(static problem => problem.Field, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Select(static problem => problem.Message).ToArray(), StringComparer.Ordinal);
        return Error.Validation(ErrorCodes.ValidationFailed, "La solicitud de exportación tiene datos inválidos.", fields);
    }

    /// <summary>Whether <paramref name="scope"/> covers everything <paramref name="request"/> may put in the file (the first <c>SUPUESTO</c>).</summary>
    private async Task<bool> CoversAsync(EmployeeScope scope, AuthorityExportRequest request, CancellationToken cancellationToken)
    {
        if (scope.IsWholeTenant || scope.Units.Any(unit => unit.Type == AssignmentScope.Employer && unit.Id == request.EmployerId))
        {
            return true;
        }

        if (request.WorkSiteIds.Count > 0
            && request.WorkSiteIds.All(site => scope.Units.Any(unit => unit.Type == AssignmentScope.WorkSite && unit.Id == site)))
        {
            return true;
        }

        // The own records (S of Export.Authority) are the certificate of the worker ("constancia propia", RF-MAR-014), not a package for an authority.
        if (request.EmployeeIds.Count == 0 || scope.Units.IsEmpty)
        {
            return false;
        }

        var reached = (await scopeFilter.EmployeesAsync(scope, cancellationToken).ConfigureAwait(false)).ToHashSet();
        return request.EmployeeIds.All(employee => reached.Contains(EmployeeId.From(employee)));
    }

    /// <summary>A work site named that is not of the tenant (404), or where the employer did not operate on any day of the period (400); null when all are.</summary>
    private async Task<Error?> WorkSiteProblemAsync(AuthorityExportRequest request, CancellationToken cancellationToken)
    {
        foreach (var site in request.WorkSiteIds)
        {
            var employers = await organization.GetWorkSiteEmployersAsync(site, cancellationToken).ConfigureAwait(false);
            if (employers is null)
            {
                return Error.NotFound(ErrorCodes.NotFound, "No encontramos uno de los centros de trabajo.");
            }

            if (!employers.Employers.Any(period =>
                    period.EmployerId == request.EmployerId && period.ValidFrom <= request.To && (period.ValidTo is null || period.ValidTo > request.From)))
            {
                return AuthorityExports.Invalid("workSiteIds", "En uno de los centros de trabajo la razón social no operó en el periodo.");
            }
        }

        return null;
    }

    /// <summary>A worker named who is not of the tenant (404); null when all are.</summary>
    private async Task<Error?> EmployeeProblemAsync(AuthorityExportRequest request, CancellationToken cancellationToken)
    {
        foreach (var chunk in request.EmployeeIds.Select(EmployeeId.From).Chunk(IOrganizationQueries.MaxEmployeeDisplayNames))
        {
            var found = await organization.GetEmployeeDisplayNamesAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (found.Count != chunk.Length)
            {
                return Error.NotFound(ErrorCodes.NotFound, "No encontramos a uno de los trabajadores.");
            }
        }

        return null;
    }
}
