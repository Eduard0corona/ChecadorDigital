using System.Data.Common;

// The namespace does NOT start with Dapper on purpose (the assembly name does): see the project file.
namespace FxContrib.Extensions;

/// <summary>A local stand-in for the extension methods of an extension library of Dapper (Dapper.Contrib): it takes an entity and writes the SQL itself. Never executed.</summary>
public static class ContribMapper
{
    public static long Insert<T>(this DbConnection connection, T entity)
        where T : class =>
        throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");
}
