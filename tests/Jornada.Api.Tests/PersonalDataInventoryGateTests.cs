extern alias DbMigrator;
extern alias Worker;

using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hangfire.SqlServer;
using Jornada.Api;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Worker::Jornada.Worker;
using RlsCoverageReader = DbMigrator::Jornada.DbMigrator.RlsCoverageReader;

namespace Jornada.Api.Tests;

/// <summary>
/// The gate of D56 (BLK-F1-033 §2, item 5; part 33c-2b): the inventory of categories by store of Compliance against every class of the hosts that
/// implements the contract, what the hosts register and resolve, <c>db/security/table-classes.json</c> and the models. It needs the composition of the
/// hosts, so it lives with their tests; the fakes below prove, with the same discovery, that each kind of break fails it.
/// </summary>
public sealed partial class PersonalDataInventoryGateTests
{
    /// <summary>
    /// Where the tables of each schema that <c>table-classes.json</c> does not classify come from. The schemas are the migrator's own list
    /// (<see cref="RlsCoverageReader.ExemptSchemas"/>), so a new one fails the gate until it says where its tables come from (MINOR of #407).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 33d): <c>plat</c>, <c>identity</c> and <c>outbox</c> are of EF, so their tables are those the snapshots of their models
    /// create; <c>hangfire</c> is of Hangfire, so its tables are those its install script leaves (the migrator runs that script,
    /// <c>HangfireSchemaMigration</c>); <c>Security</c> and <c>retention</c> hold no table (the function and the policy of the row-level security; the
    /// signed procedures of #48, later), and no script of <c>db/</c> creates one in them.
    /// </remarks>
    private static readonly Dictionary<string, ExemptSchemaSource> ExemptSchemas = new(StringComparer.Ordinal)
    {
        ["plat"] = ExemptSchemaSource.Models,
        ["identity"] = ExemptSchemaSource.Models,
        ["outbox"] = ExemptSchemaSource.Models,
        ["hangfire"] = ExemptSchemaSource.HangfireInstallScript,
        ["Security"] = ExemptSchemaSource.NoTables,
        ["retention"] = ExemptSchemaSource.NoTables,
    };

    private enum ExemptSchemaSource
    {
        Models,
        HangfireInstallScript,
        NoTables,
    }

    [Fact]
    public async Task D56_every_table_and_every_handler_of_the_hosts_matches_the_inventory_of_compliance()
    {
        var input = await RealInputAsync();

        // Controls: the tables of the business schemas and of the exempt ones are read, and so are the classes of the modules.
        input.Tables.ShouldContain("time.PunchLocation", "a table of table-classes.json");
        input.Tables.ShouldContain("identity.User", "a table of an exempt schema, from the models");
        input.Tables.ShouldContain("outbox.OutboxMessage");
        input.Tables.ShouldContain("hangfire.Job", "a table of the install script of Hangfire");
        input.Tables.ShouldNotContain("hangfire.Value", "the script creates it and drops it later");
        input.Tables.Count.ShouldBeGreaterThan(100);
        input.Inventory.Count.ShouldBeGreaterThan(0);

        PersonalDataInventoryGate.Check(input).ShouldBeEmpty();
    }

    [Fact]
    public void D56_the_gate_fails_on_each_kind_of_break_of_the_inventory_and_passes_a_handler_that_matches_it()
    {
        var notification = PersonalDataStore.Table("notif.Notification");
        var delivery = PersonalDataStore.Table("notif.NotificationDelivery");
        List<PersonalDataInventoryEntry> inventory =
        [
            // The stores the hosts handle beyond Notifications (Organization, part 33i-1c-1) as pending: this host registers none of their handlers.
            .. PersonalDataInventory.Entries.Where(entry => entry.Category != DataCategory.Notifications).Select(entry => entry.Status == PersonalDataStoreStatus.Handled
                ? PersonalDataInventoryEntry.HandlerPending(entry.Category, entry.Store, "33i-1")
                : entry),
            PersonalDataInventoryEntry.Handled(DataCategory.Notifications, notification),
            PersonalDataInventoryEntry.Handled(DataCategory.Notifications, delivery),
            PersonalDataInventoryEntry.HandlerPending(DataCategory.RiskSignals, PersonalDataStore.Table("time.RiskSignal"), "33i-1"),
            PersonalDataInventoryEntry.HandlerPending(DataCategory.Audit, PersonalDataStore.Table("rep.ExportJob"), "33i-1"),
        ];
        List<NoTitularDataStore> reviewed =
        [
            .. PersonalDataInventory.WithoutTitularData,
            new(PersonalDataStore.Table("org.Employee"), NoTitularDataReason.Configuration),
            PersonalDataInventory.WithoutTitularData[0],
        ];
        var tables = RealTables();
        tables.Remove("att.RecalcQueue");
        tables.Remove("time.PunchNetwork");
        tables.Remove("org.Department");
        tables.Add("time.PunchEvidence");
        tables.Add("sched.Unclassified");

        var services = new ServiceCollection()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.FineHandler>()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.PendingHandler>()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.TwinHandler>()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.OutsideHandler>()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.OperationalHandler>()
            .AddScoped<IPersonalDataHandler, PersonalDataHandlerFakes.ReviewedHandler>()
            .AddScoped<IRetentionHandler, PersonalDataHandlerFakes.RetentionOnlyHandler>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var input = new PersonalDataGateInput(
            inventory,
            PersonalDataInventory.Operational,
            reviewed,
            Implementations([typeof(PersonalDataHandlerFakes).Assembly]),
            Registrations(services),
            Declared(scope.ServiceProvider),
            tables);
        var violations = PersonalDataInventoryGate.Check(input);

        const string fakes = "Jornada.Api.Tests.PersonalDataHandlerFakes+";
        violations.ShouldContain(v => v.StartsWith($"{fakes}RetentionOnlyHandler implements only IRetentionHandler", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"A host registers {fakes}RetentionOnlyHandler as IRetentionHandler", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}UnregisteredHandler implements IPersonalDataHandler and no host resolves it", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}OutsideHandler declares the pair Location Sql:time.Nowhere, which is not in the inventory", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}OperationalHandler claims the operational store Sql:api.IdempotencyRecord", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}ReviewedHandler claims Sql:org.Department, reviewed as holding no personal data", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}PendingHandler covers the pair Location Sql:time.PunchLocation, which the inventory lists as HandlerPending in 33i-1", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith($"{fakes}TwinHandler covers the pair Location Sql:time.PunchLocation", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Two handlers declare the pair Location Sql:time.PunchLocation", StringComparison.Ordinal));
        violations.ShouldContain("The inventory lists the pair Notifications Sql:notif.NotificationDelivery as Handled and no host resolves a handler for it.");
        violations.ShouldContain(v => v.StartsWith("The inventory lists the pair RiskSignals Sql:time.RiskSignal 2 times", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Sql:rep.ExportJob is in the inventory and among the operational stores", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Sql:org.Employee is reviewed as holding no personal data of a titular and is also in the inventory", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Sql:time.PunchEvidence exists now (Selfie, pending in BLK-F1-023)", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Sql:time.PunchNetwork (Network) is not a table", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("Sql:org.Department is reviewed as holding no personal data of a titular and is no table any more", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("The table sched.Unclassified is not in the inventory of Compliance", StringComparison.Ordinal));
        violations.ShouldContain(v => v.StartsWith("The operational store Sql:att.RecalcQueue is not a table", StringComparison.Ordinal));
        violations.ShouldContain($"{PersonalDataInventory.WithoutTitularData[0].Store} is reviewed as holding no personal data of a titular more than once.");

        violations.ShouldNotContain(v => v.Contains("FineHandler", StringComparison.Ordinal), "its pair is in the inventory as Handled");
        violations.ShouldNotContain(v => v.Contains("Sql:notif.Notification ", StringComparison.Ordinal));
        violations.Count.ShouldBe(19, string.Join(Environment.NewLine, violations));
    }

    /// <summary>The real input: the inventory, the classes of the hosts, what the worker and the modules of the Api register, and what the worker resolves.</summary>
    private static async Task<PersonalDataGateInput> RealInputAsync()
    {
        // A connection string that nothing opens: the contexts the handlers take are built, never connected.
        var builder = WorkerHost.CreateBuilder(["--environment", "Development", "--ConnectionStrings:Sql", "Server=gate.invalid;Database=Gate;Encrypt=True"]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        var registrations = Registrations(builder.Services).Concat(Registrations(new ServiceCollection().AddJornadaModules())).ToList();

        await using var host = WorkerHost.Build(builder);
        using var scope = host.Services.CreateScope();
        return new PersonalDataGateInput(
            PersonalDataInventory.Entries,
            PersonalDataInventory.Operational,
            PersonalDataInventory.WithoutTitularData,
            Implementations(HostAssemblies.All()),
            registrations,
            Declared(scope.ServiceProvider),
            RealTables());
    }

    /// <summary>The classes of <paramref name="assemblies"/> that implement <see cref="IRetentionHandler"/>, abstract ones included.</summary>
    private static List<Type> Implementations(IEnumerable<Assembly> assemblies) =>
    [
        .. assemblies.SelectMany(TypesOf)
            .Where(static type => type.IsClass && typeof(IRetentionHandler).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal),
    ];

    /// <summary>What <paramref name="services"/> registers as either facet of the contract.</summary>
    private static List<ServiceDescriptor> Registrations(IServiceCollection services) =>
        [.. services.Where(static d => d.ServiceType == typeof(IRetentionHandler) || d.ServiceType == typeof(IPersonalDataHandler))];

    /// <summary>The handlers the pipeline would resolve in <paramref name="services"/>, each with its pair.</summary>
    private static List<DeclaredHandler> Declared(IServiceProvider services) =>
        [.. services.GetServices<IPersonalDataHandler>().Select(static handler => new DeclaredHandler(handler.GetType(), handler.Category, handler.Store))];

    /// <summary>
    /// The tables that exist: every table of <c>db/security/table-classes.json</c> (the business schemas, which the gate of the migrator keeps complete)
    /// and, for the exempt schemas it does not classify, the tables of their source (<see cref="ExemptSchemas"/>): the snapshots of the models, or the
    /// install script of Hangfire. A schema of the migrator's list without a source, or a script of <c>db/</c> that creates a table in a schema without
    /// tables, fails here.
    /// </summary>
    private static HashSet<string> RealTables()
    {
        var root = RepoRoot.Find();
        var unknown = RlsCoverageReader.ExemptSchemas.Where(schema => !ExemptSchemas.ContainsKey(schema)).ToList();
        unknown.ShouldBeEmpty("an exempt schema of the migrator must say where its tables come from, so that the gate sees them");

        using var classes = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "db", "security", "table-classes.json")));
        var tables = classes.RootElement.GetProperty("tables").EnumerateObject().Select(static table => table.Name).ToHashSet(StringComparer.Ordinal);
        var models = Directory.EnumerateFiles(Path.Combine(root, "src"), "*ModelSnapshot.cs", SearchOption.AllDirectories)
            .SelectMany(static snapshot => SnapshotTable().Matches(File.ReadAllText(snapshot)))
            .Select(static table => (Schema: table.Groups["schema"].Value, Table: table.Groups["table"].Value))
            .ToList();
        var scripts = Directory.EnumerateFiles(Path.Combine(root, "db"), "*.sql", SearchOption.AllDirectories)
            .SelectMany(static script => ScriptTable().Matches(File.ReadAllText(script)))
            .Select(static table => table.Groups["schema"].Value)
            .ToList();
        foreach (var schema in RlsCoverageReader.ExemptSchemas)
        {
            switch (ExemptSchemas[schema])
            {
                case ExemptSchemaSource.Models:
                    tables.UnionWith(models.Where(table => table.Schema == schema).Select(table => $"{schema}.{table.Table}"));
                    break;
                case ExemptSchemaSource.HangfireInstallScript:
                    tables.UnionWith(HangfireTables().Select(table => $"{schema}.{table}"));
                    break;
                default:
                    // SQL Server compares the names of schemas without case (the collation of the database).
                    models.ShouldNotContain(
                        table => string.Equals(table.Schema, schema, StringComparison.OrdinalIgnoreCase), $"a model creates a table in {schema}: say where its tables come from");
                    scripts.ShouldNotContain(
                        name => string.Equals(name, schema, StringComparison.OrdinalIgnoreCase), $"a script of db/ creates a table in {schema}: say where its tables come from");
                    break;
            }
        }

        return tables;
    }

    /// <summary>
    /// The tables the install script of Hangfire.SqlServer leaves, in its order: a table it creates and later drops (<c>Value</c>) is not one, and one it
    /// drops and creates again (<c>Hash</c>) is.
    /// </summary>
    private static List<string> HangfireTables()
    {
        using var stream = typeof(SqlServerObjectsInstaller).Assembly.GetManifestResourceStream("Hangfire.SqlServer.Install.sql")
            ?? throw new InvalidOperationException("Hangfire.SqlServer no longer embeds Install.sql: read the tables of its schema another way.");
        using var reader = new StreamReader(stream);
        List<string> tables = [];
        foreach (Match statement in HangfireTable().Matches(reader.ReadToEnd()))
        {
            var table = statement.Groups["table"].Value;
            tables.Remove(table);
            if (statement.Groups["verb"].Value == "CREATE")
            {
                tables.Add(table);
            }
        }

        tables.ShouldNotBeEmpty("control: the install script of Hangfire creates its tables with CREATE TABLE [$(HangFireSchema)].[Name]");
        return tables;
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    // b.ToTable("User", "identity") or b.ToTable("OutboxMessage", "outbox", t => ...), as EF writes a snapshot.
    [GeneratedRegex("""ToTable\("(?<table>[A-Za-z0-9_]+)", "(?<schema>[A-Za-z]+)"[,)]""")]
    private static partial Regex SnapshotTable();

    // CREATE TABLE [$(HangFireSchema)].[Job] ( or DROP TABLE [$(HangFireSchema)].[Value];, as the install script of Hangfire.SqlServer writes them.
    [GeneratedRegex("""(?<verb>CREATE|DROP) TABLE \[\$\(HangFireSchema\)\]\.\[(?<table>[A-Za-z0-9_]+)\]""")]
    private static partial Regex HangfireTable();

    // CREATE TABLE Security.X, [retention].[X] or "retention".X in a script of db/, whatever the case and the spaces.
    [GeneratedRegex("""CREATE\s+TABLE\s+[\["]?(?<schema>[A-Za-z0-9_]+)[\]"]?\s*\.""", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTable();
}

/// <summary>Handlers that break the inventory in each way, and one that matches it. This assembly is not one of the hosts', so no other test sees them.</summary>
internal static class PersonalDataHandlerFakes
{
    internal abstract class FakeHandler(DataCategory category, string table) : IPersonalDataHandler
    {
        public DataCategory Category => category;

        public PersonalDataStore Store => PersonalDataStore.Table(table);

        public PersonalDataRectification Rectification => PersonalDataRectification.ByAuditedEdit;

        public Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public Task<PersonalDataResult> DeliverAsync(PersonalDataContext context, IPersonalDataDelivery delivery, CancellationToken cancellationToken) =>
            Task.FromResult(PersonalDataResult.Of());

        public Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());

        public Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());
    }

    internal sealed class FineHandler() : FakeHandler(DataCategory.Notifications, "notif.Notification");

    internal sealed class PendingHandler() : FakeHandler(DataCategory.Location, "time.PunchLocation");

    internal sealed class TwinHandler() : FakeHandler(DataCategory.Location, "time.PunchLocation");

    internal sealed class OutsideHandler() : FakeHandler(DataCategory.Location, "time.Nowhere");

    internal sealed class OperationalHandler() : FakeHandler(DataCategory.Account, "api.IdempotencyRecord");

    internal sealed class ReviewedHandler() : FakeHandler(DataCategory.Account, "org.Department");

    internal sealed class UnregisteredHandler() : FakeHandler(DataCategory.Audit, "compl.AuditEntry");

    internal sealed class RetentionOnlyHandler : IRetentionHandler
    {
        public DataCategory Category => DataCategory.Audit;

        public PersonalDataStore Store => PersonalDataStore.Table("compl.AuditEntry");

        public Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken) => Task.FromResult(PersonalDataResult.Of());
    }
}
