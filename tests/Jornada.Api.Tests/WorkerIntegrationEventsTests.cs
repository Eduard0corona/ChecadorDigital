extern alias Worker;

using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Platform.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Worker::Jornada.Worker;

namespace Jornada.Api.Tests;

/// <summary>
/// ADR-IMP-008: no event that this version publishes becomes poison only because nobody consumes it yet. Every type the code of the hosts passes to
/// <see cref="IOutbox.Add{TEvent}"/>, and every event a script of <c>db/</c> writes to <c>outbox.OutboxMessage</c>, is consumed by a handler of the worker
/// or declared without consumer (<c>AddIntegrationEventWithoutConsumer</c>). A type the worker knows neither way is retried until it is poison, as the event
/// of a newer version would be, so here it fails the build instead. A declaration whose first consumer arrived, or whose event nobody publishes any more,
/// fails too: the list says exactly what is published and not consumed.
/// </summary>
public sealed partial class WorkerIntegrationEventsTests
{
    [Fact]
    public void Every_event_the_hosts_publish_is_consumed_by_the_worker_or_declared_without_consumer()
    {
        var registry = WorkerRegistry();
        var published = PublishedIntegrationEvents.Of(HostAssemblies.All());

        published.Problems.ShouldBeEmpty();
        published.Types.ShouldContain(typeof(PunchRecordedV1), "control: the scan finds the events of a module (TimeTracking, inside an async handler)");
        published.Types.ShouldContain(typeof(PolicyChangedV1), "control: and those built by a helper (Organization)");

        var unknown = published.Types.Where(type => !Knows(registry, type)).Select(static type => type.FullName).Order(StringComparer.Ordinal).ToList();
        unknown.ShouldBeEmpty(
            "each of these is published and the worker neither consumes it nor has it declared, so it would be retried until it is poison: register its "
            + "consumer or, until it exists, add services.AddIntegrationEventWithoutConsumer<TEvent>() next to the code that publishes it (ADR-IMP-008)");
    }

    [Fact]
    public void Every_event_declared_without_consumer_is_published_and_still_has_no_consumer()
    {
        var registry = WorkerRegistry();
        var published = PublishedIntegrationEvents.Of(HostAssemblies.All()).Types;

        var consumed = registry.DeclaredWithoutConsumer.Where(type => registry.HandlersOf(type).Count > 0).Select(static type => type.FullName).Order(StringComparer.Ordinal);
        consumed.ShouldBeEmpty("its consumer arrived: remove its AddIntegrationEventWithoutConsumer, which the worker now ignores");

        var unpublished = registry.DeclaredWithoutConsumer.Where(type => !published.Contains(type)).Select(static type => type.FullName).Order(StringComparer.Ordinal);
        unpublished.ShouldBeEmpty("no code of the hosts publishes it any more: remove its AddIntegrationEventWithoutConsumer");
    }

    [Fact]
    public void The_worker_notifies_a_punch_validated_a_missing_punch_and_a_version_of_the_agreement_to_accept()
    {
        // BLK-F1-021 part 21e-2: N-12, N-14 and N-25 have their consumer in Notifications, and none of their events is declared without consumer any more.
        var registry = WorkerRegistry();

        foreach (var type in new[] { typeof(PunchStatusChangedV1), typeof(MissingPunchDetectedV1), typeof(AgreementVersionPublishedV1) })
        {
            registry.HandlersOf(type).Select(static handler => handler.Assembly.GetName().Name)
                .ShouldContain("Jornada.Modules.Notifications", $"{type.Name}: its notification is written by the worker");
            registry.DeclaredWithoutConsumer.ShouldNotContain(type);
        }

        registry.HandlersOf(typeof(AgreementVersionPublishedV1)).Count.ShouldBe(2, "and Compliance still rebuilds the standings of the workers of the employer");
    }

    [Fact]
    public void The_worker_delivers_the_notice_of_an_escalated_missing_punch_and_the_event_is_no_longer_declared_without_consumer()
    {
        // BLK-F1-021 part 21g-1: Notifications consumes MissingPunchEscalatedV1 (D59), so its declaration without consumer of part 17d-3b is gone; only
        // Notifications handles it.
        var registry = WorkerRegistry();

        registry.HandlersOf(typeof(MissingPunchEscalatedV1)).Select(static handler => handler.Assembly.GetName().Name)
            .ShouldBe(["Jornada.Modules.Notifications"], "its notice is delivered by the worker, once");
        registry.DeclaredWithoutConsumer.ShouldNotContain(typeof(MissingPunchEscalatedV1));
    }

    [Fact]
    public void The_worker_moves_the_pending_approvals_of_a_worker_whose_manager_changed()
    {
        // BLK-F2-004 part 4d: Organization publishes ManagerChangedV1 (RN-205) and only Requests consumes it, so it is never declared without consumer.
        var registry = WorkerRegistry();

        PublishedIntegrationEvents.Of(HostAssemblies.All()).Types.ShouldContain(typeof(ManagerChangedV1));
        registry.HandlersOf(typeof(ManagerChangedV1)).Select(static handler => handler.Assembly.GetName().Name).ShouldBe(["Jornada.Modules.Requests"]);
        registry.DeclaredWithoutConsumer.ShouldNotContain(typeof(ManagerChangedV1));
    }

    [Fact]
    public void The_worker_seeds_the_routes_of_a_new_tenant_from_the_event_of_its_provisioning()
    {
        // BLK-F2-004 part 4h-2b-3a: Platform publishes TenantCreatedV1 in the scope of the new tenant (06 §9.3) and only Requests consumes it (05 §3.4 rule 6),
        // so it is never declared without consumer.
        var registry = WorkerRegistry();

        PublishedIntegrationEvents.Of(HostAssemblies.All()).Types.ShouldContain(typeof(TenantCreatedV1));
        registry.HandlersOf(typeof(TenantCreatedV1)).Select(static handler => handler.Assembly.GetName().Name).ShouldBe(["Jornada.Modules.Requests"]);
        registry.DeclaredWithoutConsumer.ShouldNotContain(typeof(TenantCreatedV1));
    }

    [Fact]
    public void Every_event_a_script_of_db_writes_to_the_outbox_is_known_to_the_worker()
    {
        // The identity host cannot write the outbox itself (05 §4.4): a procedure writes MembershipActivatedV1 for it (ADR-IMP-005, decision 6). The scan
        // of the IL cannot see a type named in SQL, so the scripts are read.
        var registry = WorkerRegistry();
        var db = Path.Combine(RepoRoot.Find(), "db");
        var written = Directory.EnumerateFiles(db, "*.sql", SearchOption.AllDirectories)
            .SelectMany(static path => EventsAScriptCanWriteToTheOutbox(File.ReadAllText(path)))
            .ToHashSet(StringComparer.Ordinal);

        written.ShouldContain(nameof(MembershipActivatedV1), "control: the procedure of the redemption of an activation code (db/security/057_identity_redeem.sql)");
        written.Where(name => !registry.TryResolve(name, out _)).Order(StringComparer.Ordinal).ShouldBeEmpty(
            "a script writes these events and the worker neither consumes them nor has them declared without consumer (ADR-IMP-008)");
    }

    [Fact]
    public void The_scan_of_db_sees_the_events_of_every_form_that_names_the_outbox()
    {
        // T-SQL takes INTO as optional, brackets around each part of the name, a database before the schema, spaces around the dots and a literal with or
        // without N, and dynamic SQL doubles the quotes. MERGE and OUTPUT INTO write the table too, so any script that names it is read.
        string[] forms =
        [
            "INSERT outbox.OutboxMessage (Type) VALUES (N'NoIntoSampleV1');",
            "insert into [outbox].[OutboxMessage] (Type) values ('BracketsSampleV1');",
            "INSERT INTO outbox.[OutboxMessage] (Type) VALUES (N'OneBracketSampleV1');",
            "INSERT INTO [Jornada].[outbox] . [OutboxMessage] (Type) VALUES (N'DatabaseSampleV1');",
            "EXEC sp_executesql N'INSERT INTO outbox.OutboxMessage (Type) VALUES (N''DynamicSampleV1'');';",
            "MERGE outbox.OutboxMessage AS target USING (VALUES (N'MergeSampleV1')) AS source (Type) ON 1 = 0 WHEN NOT MATCHED THEN INSERT (Type) VALUES (source.Type);",
        ];
        forms.SelectMany(EventsAScriptCanWriteToTheOutbox).ShouldBe(
            ["NoIntoSampleV1", "BracketsSampleV1", "OneBracketSampleV1", "DatabaseSampleV1", "DynamicSampleV1", "MergeSampleV1"]);

        EventsAScriptCanWriteToTheOutbox("INSERT INTO outbox.OutboxMessageArchive (Type) VALUES (N'ArchiveSampleV1');").ShouldBeEmpty("another table");
        EventsAScriptCanWriteToTheOutbox("INSERT INTO myoutbox.OutboxMessage (Type) VALUES (N'OtherSchemaSampleV1');").ShouldBeEmpty("another schema");
        EventsAScriptCanWriteToTheOutbox("SELECT N'SelectSampleV1';").ShouldBeEmpty("a script that does not name the outbox");
    }

    [Fact]
    public void The_scan_finds_the_events_of_lambdas_and_async_methods_and_reports_what_it_cannot_attribute()
    {
        // The samples below are in this test assembly, which the other tests do not scan.
        var scanned = PublishedIntegrationEvents.Of([typeof(PublishingSamples).Assembly]);

        scanned.Types.ShouldBe(
            [typeof(PublishingSamples.DirectSampleV1), typeof(PublishingSamples.AsyncSampleV1), typeof(PublishingSamples.LambdaSampleV1), typeof(PublishingSamples.OpenSampleV1)],
            ignoreOrder: true);
        scanned.Problems.Count.ShouldBe(2);
        scanned.Problems.ShouldContain(problem => problem.Contains("generic type argument", StringComparison.Ordinal));
        scanned.Problems.ShouldContain(problem => problem.Contains(nameof(PublishingSamples.OpenSampleV1), StringComparison.Ordinal) && problem.Contains("not sealed", StringComparison.Ordinal));
    }

    /// <summary>The registry of the worker as its composition root fills it (every module and every <c>Add{X}Worker</c>), without building the host.</summary>
    private static IntegrationEventRegistry WorkerRegistry()
    {
        var builder = WorkerHost.CreateBuilder(["--environment", "Development"]);
        return builder.Services.Single(static d => d.ServiceType == typeof(IntegrationEventRegistry)).ImplementationInstance as IntegrationEventRegistry
            ?? throw new InvalidOperationException("The worker registers its registry of integration events as an instance.");
    }

    private static bool Knows(IntegrationEventRegistry registry, Type eventType) =>
        registry.TryResolve(IntegrationEventRegistry.NameOf(eventType), out var known) && known == eventType;

    /// <summary>
    /// The names of events in a script that names the table of the outbox, in any form: whatever writes it (INSERT, MERGE, OUTPUT INTO) names it. A literal
    /// that looks like an event in such a script and is not one fails the test, which errs on the side of the alert.
    /// </summary>
    private static IEnumerable<string> EventsAScriptCanWriteToTheOutbox(string sql) =>
        OutboxTable().IsMatch(sql) ? EventName().Matches(sql).Select(static match => match.Groups["name"].Value) : [];

    // outbox.OutboxMessage with or without brackets on each part, spaces around the dot, and a database before it.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])\[?outbox\]?\s*\.\s*\[?OutboxMessage\]?(?![A-Za-z0-9_])", RegexOptions.IgnoreCase)]
    private static partial Regex OutboxTable();

    // The type of the message in a literal of T-SQL, with or without N, quoted once or, inside dynamic SQL, twice: 'XxxV1', N'XxxV1' or N''XxxV1''.
    [GeneratedRegex(@"N?'{1,2}(?<name>[A-Z][A-Za-z0-9]*V[0-9]+)'{1,2}")]
    private static partial Regex EventName();
}

/// <summary>Calls of <see cref="IOutbox.Add{TEvent}"/> for the test of the scan; nothing runs them.</summary>
internal static class PublishingSamples
{
    internal static void Publish(IOutbox outbox) => outbox.Add(new DirectSampleV1(Guid.Empty));

    internal static async Task PublishAfterAwaitAsync(IOutbox outbox)
    {
        await Task.Yield();
        outbox.Add(new AsyncSampleV1(Guid.Empty));
    }

    internal static Action<IOutbox> PublishLater() => static outbox => outbox.Add(new LambdaSampleV1(Guid.Empty));

    // The outbox would write DerivedSampleV1, the runtime type, under a call the scan sees as OpenSampleV1.
    internal static void PublishOpen(IOutbox outbox) => outbox.Add<OpenSampleV1>(new DerivedSampleV1(Guid.Empty));

    internal static void Forward<TEvent>(IOutbox outbox, TEvent integrationEvent)
        where TEvent : class => outbox.Add(integrationEvent);

    internal sealed record DirectSampleV1(Guid Id);

    internal sealed record AsyncSampleV1(Guid Id);

    internal sealed record LambdaSampleV1(Guid Id);

    internal record OpenSampleV1(Guid Id);

    internal sealed record DerivedSampleV1(Guid Id) : OpenSampleV1(Id);
}
