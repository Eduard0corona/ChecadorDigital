using System.Data.Common;

// The namespace is the one of the real library on purpose: the rule recognises Dapper by namespace or assembly name, and Dapper is not a package of this repository.
namespace Dapper;

/// <summary>A local stand-in for <c>Dapper.SqlMapper</c>: extension methods over a connection that take SQL text. Never executed.</summary>
internal static class SqlMapper
{
    public static IEnumerable<T> Query<T>(this DbConnection connection, string sql, object? parameters = null) =>
        throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");

    public static int Execute(this DbConnection connection, string sql, object? parameters = null) =>
        throw new NotSupportedException("A stand-in for the architecture fixtures; it is never called.");
}

/// <summary>A local stand-in for <c>Dapper.DynamicParameters</c>: a type of the library that is not a call, used in a signature.</summary>
internal sealed class DynamicParameters
{
    public int Count => 0;
}
