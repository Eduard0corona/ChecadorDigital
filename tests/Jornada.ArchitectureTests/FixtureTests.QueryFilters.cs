using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rule 11 (BLK-F0-004; CLAUDE.md invariant 1): no code of <c>src/</c> drops the tenant filter of EF Core with <c>IgnoreQueryFilters</c>. The compiled samples are
/// types of this test project, not a fixture project, as for rule 10: the test project already references EF Core, and nothing else in this assembly calls
/// <c>IgnoreQueryFilters</c>.
/// </summary>
public partial class FixtureTests
{
    private const string QuerySamples = "Jornada.ArchitectureTests.QueryFilterSamples";

    private static readonly Lazy<ArchitectureSubject> QuerySamplesSubject = new(() => new ArchitectureSubject([typeof(QueryFilterSamples).Assembly]));

    [Fact]
    public void R11_reports_every_call_to_ignore_query_filters_in_either_overload_also_from_lambdas_and_async_methods()
    {
        var violations = ArchitectureRules.QueryFilterBypass(QuerySamplesSubject.Value, []);

        violations.ShouldReport($"R11 {QuerySamples}+Direct.Read in Jornada.ArchitectureTests", "calls EntityFrameworkQueryableExtensions.IgnoreQueryFilters", "drops the tenant filter");
        violations.ShouldReport($"{QuerySamples}+Named.Read", "IgnoreQueryFilters");
        violations.ShouldReport($"{QuerySamples}+InLambda.Read", "IgnoreQueryFilters");
        violations.ShouldReport($"{QuerySamples}+InAsync.ReadAsync", "IgnoreQueryFilters");
        violations.ShouldReport($"{QuerySamples}+Reviewed.Read", "IgnoreQueryFilters");
    }

    [Fact]
    public void R11_ignores_a_query_that_keeps_its_filters_and_a_method_of_its_own_with_the_same_name()
    {
        var violations = ArchitectureRules.QueryFilterBypass(QuerySamplesSubject.Value, []);

        violations.ShouldNotReport($"{QuerySamples}+Clean");
        violations.ShouldNotReport($"{QuerySamples}+OwnMethod");
    }

    [Fact]
    public void R11_accepts_a_reviewed_use_and_reports_a_reviewed_entry_that_no_longer_matches_a_use()
    {
        ReviewedQueryFilterBypass[] reviewed =
        [
            new("Jornada.ArchitectureTests", $"{QuerySamples}+Reviewed.Read", "A job that walks the tenants under an explicit TenantScope."),
            new("Jornada.ArchitectureTests", $"{QuerySamples}+Clean.Read", "Stale: it keeps its filters."),
            new("Jornada.Other", $"{QuerySamples}+Gone.Read", "An assembly that is not inspected here is not judged."),
        ];

        var violations = ArchitectureRules.QueryFilterBypass(QuerySamplesSubject.Value, reviewed);

        violations.ShouldNotReport($"{QuerySamples}+Reviewed.Read in");
        violations.ShouldReport($"R11 the reviewed use {QuerySamples}+Clean.Read in Jornada.ArchitectureTests no longer calls IgnoreQueryFilters");
        violations.ShouldNotReport("Gone.Read");
        violations.ShouldReport($"{QuerySamples}+Direct.Read", "IgnoreQueryFilters");
    }

    [Fact]
    public void R11_compiled_half_sees_a_subquery_inside_an_expression_tree_and_a_method_group()
    {
        // The subquery inside Where(...) is built with Expression.Call over a method handle (ldtoken), and the method group with ldftn: no call instruction in either,
        // and the model of ArchUnitNET still records both as a use of the method.
        var violations = ArchitectureRules.QueryFilterBypass(QuerySamplesSubject.Value, []);

        violations.ShouldReport($"{QuerySamples}+InExpression.Read", "IgnoreQueryFilters");
        violations.ShouldReport($"{QuerySamples}+MethodGroup.Read", "IgnoreQueryFilters");
    }
}

/// <summary>Queries that drop the query filters in each way rule 11 sees, one that keeps them, and a method of its own named like the one of EF Core.</summary>
internal static class QueryFilterSamples
{
    internal static class Direct
    {
        public static IQueryable<SampleRow> Read(DbContext context) => context.Set<SampleRow>().IgnoreQueryFilters();
    }

    internal static class Named
    {
        public static IQueryable<SampleRow> Read(DbContext context) => context.Set<SampleRow>().IgnoreQueryFilters(["Tenant"]);
    }

    internal static class InLambda
    {
        /// <summary>The call sits in a lambda: the compiler moves it to a closure class, and the rule must still see it.</summary>
        public static Func<int> Read(DbContext context) => () => context.Set<SampleRow>().IgnoreQueryFilters().Count();
    }

    internal static class InAsync
    {
        /// <summary>The call sits in an async method: the compiler moves it to a state machine, and the rule must still see it.</summary>
        public static async Task<int> ReadAsync(DbContext context, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return await context.Set<SampleRow>().IgnoreQueryFilters().CountAsync(cancellationToken);
        }
    }

    internal static class InExpression
    {
        public static IQueryable<SampleRow> Read(DbContext context) =>
            context.Set<SampleRow>().Where(row => context.Set<SampleRow>().IgnoreQueryFilters().Any(other => other.Id == row.Id));
    }

    internal static class MethodGroup
    {
        public static Func<IQueryable<SampleRow>, IQueryable<SampleRow>> Read() => EntityFrameworkQueryableExtensions.IgnoreQueryFilters;
    }

    internal static class Reviewed
    {
        public static IQueryable<SampleRow> Read(DbContext context) => context.Set<SampleRow>().IgnoreQueryFilters();
    }

    internal static class Clean
    {
        public static IQueryable<SampleRow> Read(DbContext context) => context.Set<SampleRow>().Where(row => row.Id > 0);
    }

    internal static class OwnMethod
    {
        public static int Read() => IgnoreQueryFilters();

        private static int IgnoreQueryFilters() => 0;
    }

    internal sealed class SampleRow
    {
        public int Id { get; set; }
    }
}
