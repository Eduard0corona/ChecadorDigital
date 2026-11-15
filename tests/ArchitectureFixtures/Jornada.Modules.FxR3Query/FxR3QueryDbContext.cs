using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.FxR3Query;

/// <summary>
/// Violates rule 3 without mapping a table of another schema: the foreign data arrives through a raw query, a database function and a
/// stored procedure, which the table-and-view check cannot see.
/// </summary>
internal sealed class FxR3QueryDbContext(DbContextOptions<FxR3QueryDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<OwnRow>().ToTable("own_rows", FxR3QueryModule.Schema);
        modelBuilder.Entity<QueryRow>().HasNoKey().ToSqlQuery("SELECT Id FROM org.people");
        modelBuilder.Entity<FunctionRow>().HasNoKey().ToFunction("fn_people_of_other_schema");
        modelBuilder.Entity<ProcedureRow>().Property(row => row.Id).ValueGeneratedNever();
        modelBuilder.Entity<ProcedureRow>()
            .ToTable("procedure_rows", FxR3QueryModule.Schema)
            .InsertUsingStoredProcedure("sp_insert_procedure_row", procedure => procedure.HasParameter(row => row.Id));
    }
}

internal sealed class OwnRow
{
    public int Id { get; set; }
}

internal sealed class QueryRow
{
    public int Id { get; set; }
}

internal sealed class FunctionRow
{
    public int Id { get; set; }
}

internal sealed class ProcedureRow
{
    public int Id { get; set; }
}
