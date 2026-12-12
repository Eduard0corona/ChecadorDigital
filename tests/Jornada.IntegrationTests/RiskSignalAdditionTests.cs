using System.Net;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// A signal added to a punch after it was recorded (BLK-F1-018 part 18b; 05 §7.1 step 9, RN-143, RN-144, RN-180, D18): Attendance sends
/// <see cref="AddRiskSignalV1"/> through the outbox, the worker delivers it to the consumer of TimeTracking, and the signal is a new fact beside the punch:
/// its row <c>Async</c>, its entry <c>PunchSignalAdded</c>, the score of the view and, when it sends a valid punch to review, the change
/// <c>AsyncSignalEscalation</c> with its entry <c>PunchStatusChanged</c>. The punch itself is never touched. The API and the worker share the database
/// and the clock of the test.
/// </summary>
public sealed class RiskSignalAdditionTests(SqlServerFixture sql)
{
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_144_a_high_signal_of_attendance_chains_its_fact_and_sends_the_valid_punch_to_review_without_touching_it_and_once()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await PunchAsync(client, Nine);
        var before = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        await using var worker = Worker(identity.Database, clock);

        // Ten minutes later, Attendance finds the punch on a day of sick leave (PunchDuringAbsence, High).
        clock.Now = Nine + Duration.FromMinutes(10);
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await DeliverAsync(worker, identity.Database);

        var recordedAt = (Nine + Duration.FromMinutes(10)).ToDateTimeUtc();
        (await SignalRowsAsync(identity.Database, punch)).ShouldBe([("PunchDuringAbsence", "High", (short)60, "Async", (long?)2, recordedAt)]);

        // The chain of the worker: the punch, its signal and the change of its status, in that order; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchSignalAdded", "PunchStatusChanged"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        JsonNode.DeepEquals(BodyOf(chain.Entries[1]), new JsonObject
        {
            ["punchId"] = punch.ToString(),
            ["signal"] = "PunchDuringAbsence",
            ["severity"] = "High",
            ["detector"] = "Attendance",
        }).ShouldBeTrue(BodyOf(chain.Entries[1]).ToJsonString());
        JsonNode.DeepEquals(BodyOf(chain.Entries[2]), new JsonObject
        {
            ["punchId"] = punch.ToString(),
            ["from"] = "Valid",
            ["to"] = "UnderReview",
            ["reason"] = "AsyncSignalEscalation",
            ["referenceId"] = null,
            ["noteCommitment"] = null,
        }).ShouldBeTrue(BodyOf(chain.Entries[2]).ToJsonString());
        var employer = await EmployerAsync(identity.Database, employee);
        chain.Columns.Skip(1).Select(static column => column.Employer).ShouldBe([employer, employer], "the employer of the punch");

        var change = await RowAsync(identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE PunchId = @id;", punch);
        Pick(change, "FromStatus", "ToStatus", "Reason", "ActorKind", "ActorUserId", "LedgerSeq", "RecordedAtUtc")
            .ShouldBe(["Valid", "UnderReview", "AsyncSignalEscalation", "System", null, 3L, recordedAt]);

        // The view: "en revisión" with the category the worker sees (RN-143), the score with the weight of the signal and its severity.
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "CurrentStatus", "StatusReasonCode", "RiskScore", "MaxSeverity", "UpdatedAtUtc").ShouldBe(["UnderReview", "ManualReview", (short)60, "High", recordedAt]);

        // The punch is the same row it was (D18): the signal is a fact beside it.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(before);

        // The events: the signal, the change of status and the days whose workdays count it provisionally now (RN-030).
        var events = await EventsAsync(identity.Database);
        Read<PunchSignalAddedV1>(events.Single(static message => message.Type == nameof(PunchSignalAddedV1)))
            .ShouldBe(new PunchSignalAddedV1(punch, EmployeeId.From(employee), SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        Read<PunchStatusChangedV1>(events.Single(static message => message.Type == nameof(PunchStatusChangedV1)))
            .ShouldBe(new PunchStatusChangedV1(punch, EmployeeId.From(employee), PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusChangeReasonCode.AsyncSignalEscalation));
        events.Where(static message => message.Type == nameof(WorkdayInputsChangedV1)).Select(static message => Read<WorkdayInputsChangedV1>(message)).ShouldBe(
        [
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.PunchRecorded),
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.PunchStatusChanged),
        ]);

        // Whoever reviews reads the signal in the detail of the punch, now "en revisión".
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        var (status, detail) = await PunchReadTests.GetAsync(admin, $"/api/v1/punches/{punch}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["status"]).ShouldBe("UnderReview");
        JsonNode.DeepEquals(
            detail["signals"],
            new JsonArray(new JsonObject { ["code"] = "PunchDuringAbsence", ["category"] = "ManualReview", ["severity"] = "High" })).ShouldBeTrue(detail.ToJsonString());

        // The same signal again (a detector delivered twice, a new message) adds nothing: one row, one fact, no event.
        clock.Now = Nine + Duration.FromMinutes(20);
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await DeliverAsync(worker, identity.Database);
        (await SignalRowsAsync(identity.Database, punch)).Count.ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(3);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(PunchSignalAddedV1)).ShouldBe(1);

        // The same code with its other severity of 06 §3.6.1 (Info, a vacation): the first one wins and the delivery succeeds. It never reaches the unique
        // key, so it is never a poison message, and the view keeps the score and the severity of the first signal (D18, RN-143).
        clock.Now = Nine + Duration.FromMinutes(30);
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.Info));
        await DeliverAsync(worker, identity.Database);
        (await SignalRowsAsync(identity.Database, punch)).ShouldBe([("PunchDuringAbsence", "High", (short)60, "Async", (long?)2, recordedAt)]);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(3);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "CurrentStatus", "RiskScore", "MaxSeverity", "UpdatedAtUtc")
            .ShouldBe(["UnderReview", (short)60, "High", recordedAt]);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(PunchSignalAddedV1)).ShouldBe(1);
    }

    [Fact]
    public async Task RN_143_an_informative_signal_chains_its_fact_and_leaves_the_punch_valid_and_one_under_review_stays_under_review()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var valid = await PunchAsync(client, Nine);

        // 30 s later, another entry: a near duplicate out of sequence, "en revisión" with a score of 30 and a Medium (RN-022).
        clock.Now = Nine + Duration.FromSeconds(30);
        var underReview = await PunchAsync(client, clock.Now, expected: "UnderReview");
        await using var worker = Worker(identity.Database, clock);

        // On vacation (PunchDuringAbsence, Info): it weighs 0 and never escalates by itself (RN-143).
        clock.Now = Nine + Duration.FromMinutes(5);
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(valid, SignalCode.PunchDuringAbsence, SignalSeverityCode.Info));
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(underReview, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await DeliverAsync(worker, identity.Database);

        (await SignalRowsAsync(identity.Database, valid)).ShouldBe([("PunchDuringAbsence", "Info", (short)0, "Async", (long?)3, clock.Now.ToDateTimeUtc())]);
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", valid);
        Pick(view, "CurrentStatus", "StatusReasonCode", "RiskScore", "MaxSeverity").ShouldBe(["Valid", null, (short)0, "Info"]);

        // The punch already "en revisión" keeps its status and its category, with the weight and the severity of the signal; no change is recorded.
        (await SignalRowsAsync(identity.Database, underReview)).Where(static row => row.DetectedBy == "Async")
            .ShouldBe([("PunchDuringAbsence", "High", (short)60, "Async", (long?)4, clock.Now.ToDateTimeUtc())]);
        var reviewed = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", underReview);
        Pick(reviewed, "CurrentStatus", "StatusReasonCode", "RiskScore", "MaxSeverity").ShouldBe(["UnderReview", "OutOfSequence", (short)90, "High"]);

        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchRecorded", "PunchSignalAdded", "PunchSignalAdded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange;")).ShouldBe(0);
        var events = await EventsAsync(identity.Database);
        events.Count(static message => message.Type == nameof(PunchSignalAddedV1)).ShouldBe(2);
        events.ShouldNotContain(static message => message.Type == nameof(PunchStatusChangedV1));
        events.Count(static message => message.Type == nameof(WorkdayInputsChangedV1)).ShouldBe(2, "only the two punches");
    }

    [Fact]
    public async Task SEC_002_a_command_that_could_never_be_kept_is_dropped_and_a_tenant_never_reaches_the_punch_of_another()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await PunchAsync(client, Nine);
        await using var worker = Worker(identity.Database, clock);

        // A signal of a newer sender, one of the punch path, OutOfSequence and PunchDuringAbsence with a severity outside their catalogue, a punch that
        // does not exist, and the punch of A sent in B.
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, (SignalCode)99, SignalSeverityCode.High));
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.NearDuplicate, SignalSeverityCode.Info));
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.OutOfSequence, SignalSeverityCode.High));
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.Medium));
        await SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(Guid.CreateVersion7(), SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await SendAsync(worker, TestDatabase.TenantB, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await DeliverAsync(worker, identity.Database);

        (await EventsAsync(identity.Database)).Where(static message => message.Type == nameof(AddRiskSignalV1))
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldBe(Enumerable.Repeat((true, (string?)null), 6), "each one delivered and dropped");
        (await SignalRowsAsync(identity.Database, punch)).ShouldBeEmpty();
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Columns.Count.ShouldBe(1, "only the punch");
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "CurrentStatus", "RiskScore", "MaxSeverity").ShouldBe(["Valid", (short)0, null]);
        (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(PunchSignalAddedV1));
    }

    internal static async Task<Guid> PunchAsync(HttpClient client, Instant at, string expected = "Valid")
    {
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(at)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        ((string?)body["punch"]!["status"]).ShouldBe(expected);
        return Guid.Parse((string)body["punch"]!["punchId"]!);
    }

    /// <summary>
    /// The worker over the database of the API (its owner, so the dispatcher can claim the outbox) with the modules the signal reads (the policies of
    /// Organization) and the consumer of <see cref="AddRiskSignalV1"/>, with the clock of the test as both clocks; <paramref name="configure"/> replaces
    /// services last (the KEKs of the API whose readings it opens, part 18d; the deferred steps of the corrections, part 19f). Hangfire is never reached:
    /// a test that delivers a proposal records its steps instead.
    /// </summary>
    internal static ServiceProvider Worker(TestDatabase database, FieldEncryptionTests.MutableClock clock, Action<IServiceCollection>? configure = null) =>
        TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddJornadaTime();
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new ClockTime(clock)));
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddSchedulingModule();
            services.AddTimeTrackingModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddOutboxDispatcher();
            services.AddTimeTrackingWorker();
            services.AddUnusedHangfire();
            configure?.Invoke(services);
        });

    /// <summary>Sends the command as Attendance does: in the outbox of a transaction of <paramref name="tenant"/>.</summary>
    internal static async Task SendAsync(ServiceProvider worker, TenantId tenant, AddRiskSignalV1 command)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            _ =>
            {
                outbox.Add(command);
                return Task.FromResult(Result.Success(0));
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    /// <summary>Delivers the messages of the outbox to their consumers, as the worker does, and checks every command was delivered without an error.</summary>
    internal static async Task DeliverAsync(ServiceProvider worker, TestDatabase database)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await EventsAsync(database)).Where(static message => message.Type == nameof(AddRiskSignalV1))
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldAllBe(static delivery => delivery.Item1 && delivery.LastError == null);
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<int> CountAsync(TestDatabase database, string query)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>The clock of the test as a <see cref="TimeProvider"/>; its timers are the ones of the system.</summary>
    private sealed class ClockTime(IClock clock) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => clock.GetCurrentInstant().ToDateTimeOffset();
    }
}
