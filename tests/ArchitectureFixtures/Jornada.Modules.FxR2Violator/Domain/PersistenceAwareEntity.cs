using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR2Violator.Domain;

/// <summary>Violates rule 2: a domain type that depends on EF Core.</summary>
internal sealed class PersistenceAwareEntity
{
    public static IQueryable<PersistenceAwareEntity> Load(DbContext context) => context.Set<PersistenceAwareEntity>();
}
