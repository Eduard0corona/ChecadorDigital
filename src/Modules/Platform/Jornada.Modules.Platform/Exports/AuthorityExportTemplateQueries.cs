using Jornada.Application;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Platform.Exports;

/// <summary>The versions of the templates, in every status, by code and version (the platform console, UX-121).</summary>
internal sealed record ListAuthorityExportTemplatesQuery : IQuery<AuthorityExportTemplatePage>;

/// <summary>A version of a template with its definition.</summary>
/// <param name="TemplateId">The version.</param>
internal sealed record GetAuthorityExportTemplateQuery(Guid TemplateId) : IQuery<AuthorityExportTemplateDetail>;

internal sealed class ListAuthorityExportTemplatesHandler(PlatformDbContext context) : IQueryHandler<ListAuthorityExportTemplatesQuery, AuthorityExportTemplatePage>
{
    public async Task<Result<AuthorityExportTemplatePage>> Handle(ListAuthorityExportTemplatesQuery query, CancellationToken cancellationToken)
    {
        // A handful of versions: the whole list, without pages, and without the definitions (the detail has them).
        var rows = await context.AuthorityExportTemplates.AsNoTracking()
            .Join(context.RegulatoryParameterSets.AsNoTracking(), static template => template.ParameterSetId, static set => set.Id, static (template, set) => new { template, set.Code })
            .OrderBy(static row => row.template.Code)
            .ThenBy(static row => row.template.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new AuthorityExportTemplatePage([.. rows.Select(static row => AuthorityExportTemplateViews.Summary(row.template, row.Code))]);
    }
}

internal sealed class GetAuthorityExportTemplateHandler(PlatformDbContext context) : IQueryHandler<GetAuthorityExportTemplateQuery, AuthorityExportTemplateDetail>
{
    public async Task<Result<AuthorityExportTemplateDetail>> Handle(GetAuthorityExportTemplateQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var row = await context.AuthorityExportTemplates.AsNoTracking()
            .Where(template => template.Id == query.TemplateId)
            .Join(context.RegulatoryParameterSets.AsNoTracking(), static template => template.ParameterSetId, static set => set.Id, static (template, set) => new { template, set.Code })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? AuthorityExportTemplateViews.NotFound : AuthorityExportTemplateViews.Detail(row.template, row.Code);
    }
}
