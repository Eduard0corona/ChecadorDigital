using Microsoft.EntityFrameworkCore;

// Folder and namespace agree ("domain", in lower case), so the folder = namespace rule is satisfied; rule 2 looks for "{assembly}.Domain." and must not miss it.
namespace Jornada.Modules.FxR2Lowercase.domain;

/// <summary>A domain entity that depends on EF Core, hidden from a case-sensitive rule 2 by the case of its namespace.</summary>
internal sealed class LowercaseEntity
{
    public DbContext? Context { get; set; }
}
