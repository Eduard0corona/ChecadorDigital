using System.Data.Common;

// A namespace that starts like Dapper without being Dapper (and an assembly that is not Dapper either): the rule matches the whole first segment, not the prefix.
namespace Dapperish.Tools;

/// <summary>A type of our own in a namespace called Dapperish.Tools. Never executed.</summary>
internal static class Helper
{
    public static int Count(DbConnection connection) => connection is null ? 0 : 1;
}
