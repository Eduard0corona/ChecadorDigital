using Microsoft.EntityFrameworkCore;

// The file lives under Domain/ but declares the namespace of another layer: a rule that finds the domain by namespace never inspects it.
namespace Jornada.Modules.FxR2Evasion.Infrastructure;

/// <summary>A domain entity hidden from rule 2 by its namespace: it depends on EF Core.</summary>
internal sealed class MisplacedEntity
{
    public DbContext? Context { get; set; }
}
