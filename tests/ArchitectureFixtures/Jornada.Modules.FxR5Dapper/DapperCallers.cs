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

/// <summary>Uses an extension library whose assembly is named Dapper.FxContrib but whose types are in the namespace FxContrib.Extensions: it is Dapper by the name of the assembly.</summary>
internal static class DapperByAssemblyCaller
{
    public static long Add(DbConnection connection, object row) => FxContrib.Extensions.ContribMapper.Insert(connection, row);
}

/// <summary>Uses a type of our own whose namespace only STARTS like Dapper (Dapperish.Tools): it is not Dapper and the rule must not report it.</summary>
internal static class DapperishCaller
{
    public static int Use(DbConnection connection) => Dapperish.Tools.Helper.Count(connection);
}

/// <summary>The reviewed place for Dapper (a *Reader class): the same calls are allowed here.</summary>
internal static class DapperReader
{
    public static IEnumerable<int> Ids(DbConnection connection, string sql) => connection.Query<int>(sql);
}
