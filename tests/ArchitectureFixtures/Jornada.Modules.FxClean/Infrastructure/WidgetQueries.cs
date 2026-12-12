using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxClean.Infrastructure;

/// <summary>Uses the parametrized FromSql (allowed everywhere by rule 5).</summary>
internal static class WidgetQueries
{
    public static IQueryable<WidgetRow> ByOwner(DbContext context, int ownerId) =>
        context.Set<WidgetRow>().FromSql($"SELECT * FROM fxclean.widgets WHERE Id = {ownerId}");
}
