using System.Data.Common;
using Dapper;

namespace Jornada.Modules.FxR5Dapper;

/// <summary>Violates rule 5 with Dapper outside a *Reader class.</summary>
internal static class DapperCaller
{
    public static IEnumerable<int> Ids(DbConnection connection, string sql) => connection.Query<int>(sql);

    public static int Touch(DbConnection connection, string sql) => connection.Execute(sql);

    /// <summary>A type of the library that appears only in a signature: there is no call to report, the dependency on the type is the evidence.</summary>
    public static int Count(DynamicParameters parameters) => parameters.Count;
}

/// <summary>The reviewed place for Dapper (a *Reader class): the same calls are allowed here.</summary>
internal static class DapperReader
{
    public static IEnumerable<int> Ids(DbConnection connection, string sql) => connection.Query<int>(sql);
}
