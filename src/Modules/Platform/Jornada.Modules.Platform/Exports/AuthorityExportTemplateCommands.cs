using System.Text.Json;
using Jornada.Application;
using Jornada.Modules.Platform.Domain.Exports;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Platform.Regulatory.RegulatoryVocabulary;

namespace Jornada.Modules.Platform.Exports;

/// <summary>A new version of a template as a draft (RF-AUT-006): no tenant sees it until it is published.</summary>
/// <param name="Author">Who creates it (a platform administrator).</param>
/// <param name="Draft">Its code, validity, version of the catalogue and definition.</param>
internal sealed record CreateAuthorityExportTemplateCommand(UserId Author, AuthorityExportTemplateDraft Draft) : ICommand<AuthorityExportTemplateDetail>;

/// <summary>The publication of a draft: from then on it is offered on the days of its validity (RN-242), without deploying code (RF-AUT-006 CA1).</summary>
/// <param name="Publisher">Who publishes.</param>
/// <param name="TemplateId">The version.</param>
internal sealed record PublishAuthorityExportTemplateCommand(UserId Publisher, Guid TemplateId) : ICommand<AuthorityExportTemplateSummary>;

/// <summary>
/// The shape of a new version: a code, a non-empty half-open validity, the version of the catalogue it comes with and a definition the generator can fill
/// (<see cref="ExportTemplateParser"/>: every problem with its path, for UX-121). A template is validated when it is saved, not when a tenant exports.
/// </summary>
internal sealed class CreateAuthorityExportTemplateValidator : IValidator<CreateAuthorityExportTemplateCommand>
{
    public IReadOnlyList<Error> Validate(CreateAuthorityExportTemplateCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        if (draft is null)
        {
            return [Invalid("body", "Falta la versión de la plantilla.")];
        }

        List<Error> errors = [];
        if (!AuthorityExportTemplateCatalog.IsCode(draft.Code))
        {
            errors.Add(Invalid(
                "code",
                $"El código lleva de 1 a {AuthorityExportTemplateCatalog.MaxCodeLength} letras sin acento, dígitos o guiones, y empieza con letra o dígito (por ejemplo, STPS-2027)."));
        }

        var from = Date(draft.ValidFrom);
        if (from is null)
        {
            errors.Add(Invalid("validFrom", "El inicio de la vigencia es una fecha ISO (aaaa-mm-dd) entre 1970 y 9998."));
        }

        if (draft.ValidTo is not null && (Date(draft.ValidTo) is not { } to || (from is { } start && to <= start)))
        {
            errors.Add(Invalid("validTo", "El fin de la vigencia es el primer día sin ella: una fecha ISO posterior al inicio."));
        }

        if (draft.ParameterSetId is not { } set || set == Guid.Empty)
        {
            errors.Add(Invalid("parameterSetId", "Falta la versión del catálogo con la que llega la plantilla."));
        }

        if (draft.Definition.ValueKind != JsonValueKind.Object)
        {
            errors.Add(Invalid("definition", "Falta la definición: un objeto con su esquema y sus archivos."));
        }
        else if (ExportTemplateParser.Parse(draft.Definition.GetRawText(), out var problems) is null)
        {
            errors.AddRange(problems.Select(static problem => Invalid("definition", problem)));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Writes the draft with the next version of its code. The versions of a code are numbered under the application lock of the code, so two drafts
/// created at once take consecutive versions instead of one failing on <c>UQ_AuthorityExportTemplate_Code_Version</c>.
/// </summary>
internal sealed class CreateAuthorityExportTemplateHandler(PlatformDbContext context, TimeProvider timeProvider)
    : ICommandHandler<CreateAuthorityExportTemplateCommand, AuthorityExportTemplateDetail>
{
    public async Task<Result<AuthorityExportTemplateDetail>> Handle(CreateAuthorityExportTemplateCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var code = draft.Code!;
        var set = await context.RegulatoryParameterSets.AsNoTracking()
            .Where(set => set.Id == draft.ParameterSetId!.Value)
            .Select(static set => new { set.Code, set.Status })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (set is null || set.Status == Withdrawn)
        {
            // SUPUESTO: a template comes with a version of the catalogue that is in force or on its way (RN-243), never with a withdrawn one.
            return Error.InvalidField(
                "parameterSetId",
                ErrorCodes.ValidationFailed,
                "No existe esa versión del catálogo, o está retirada: la plantilla llega con una versión publicada o en camino.");
        }

        if (!await PlatformLocks.AcquireAsync(context, AuthorityExportTemplateViews.LockOf(code), cancellationToken).ConfigureAwait(false))
        {
            return AuthorityExportTemplateViews.Busy;
        }

        var versions = await context.AuthorityExportTemplates.AsNoTracking()
            .Where(template => template.Code == code)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var template = new AuthorityExportTemplateRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            Code = code,
            Version = AuthorityExportTemplateCatalog.NextVersion(versions.Select(AuthorityExportTemplateViews.Version), code),
            DefinitionJson = draft.Definition.GetRawText(),
            ValidFrom = Date(draft.ValidFrom)!.Value.ToDateOnly(),
            ValidTo = Date(draft.ValidTo)?.ToDateOnly(),
            Status = nameof(AuthorityExportTemplateStatus.Draft),
            ParameterSetId = draft.ParameterSetId!.Value,
        };
        context.AuthorityExportTemplates.Add(template);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return AuthorityExportTemplateViews.Detail(template, set.Code);
    }
}

/// <summary>
/// Publishes a draft. Its version of the catalogue must already be published, so the template takes effect with the two approvals of RN-243 (the
/// catalogue parameter <c>authority_export_format</c> names the official one), and its validity may not share a day with another published version of
/// its code (<see cref="AuthorityExportTemplateCatalog.PublishProblem"/>). The check and the change run under the application lock of the code, so two
/// overlapping drafts published at once never both pass.
/// </summary>
internal sealed class PublishAuthorityExportTemplateHandler(PlatformDbContext context)
    : ICommandHandler<PublishAuthorityExportTemplateCommand, AuthorityExportTemplateSummary>
{
    public async Task<Result<AuthorityExportTemplateSummary>> Handle(PublishAuthorityExportTemplateCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var code = await context.AuthorityExportTemplates.AsNoTracking()
            .Where(template => template.Id == command.TemplateId)
            .Select(static template => template.Code)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (code is null)
        {
            return AuthorityExportTemplateViews.NotFound;
        }

        if (!await PlatformLocks.AcquireAsync(context, AuthorityExportTemplateViews.LockOf(code), cancellationToken).ConfigureAwait(false))
        {
            return AuthorityExportTemplateViews.Busy;
        }

        // Read again under the lock: another publication of the code may have finished while this one waited.
        var versions = await context.AuthorityExportTemplates
            .Where(template => template.Code == code)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var template = versions.Single(template => template.Id == command.TemplateId);
        if (AuthorityExportTemplateCatalog.PublishProblem(versions.Select(AuthorityExportTemplateViews.Version), AuthorityExportTemplateViews.Version(template)) is { } problem)
        {
            return Error.Conflict(InvalidStateTransition, problem);
        }

        var set = await context.RegulatoryParameterSets.AsNoTracking()
            .Where(set => set.Id == template.ParameterSetId)
            .Select(static set => new { set.Code, set.Status })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        if (set.Status != Published)
        {
            return Error.Conflict(
                InvalidStateTransition,
                $"La plantilla se publica cuando su versión del catálogo ({set.Code}) ya está publicada, con sus dos aprobaciones (RN-243).");
        }

        template.Status = nameof(AuthorityExportTemplateStatus.Published);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return AuthorityExportTemplateViews.Summary(template, set.Code);
    }
}
