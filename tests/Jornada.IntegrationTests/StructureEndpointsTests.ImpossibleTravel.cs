using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Impossible travel (BLK-F1-018 part 18d; RN-147, RF-VER-012 CA2, TST-065, 05 §7.1 step 9): the worker compares the reading of each recorded punch with
/// those of the punches of the same worker just before and just after it, and the second punch of a pair faster than
/// <c>Verification.impossible_travel_kmh</c> (250 km/h by default) gets <c>ImpossibleTravel</c> (Medium, <c>Async</c>), which sends a valid punch to review;
/// the punch itself is never touched. A simulated reading is never compared.
/// </summary>
public sealed partial class StructureEndpointsTests
{
    private const string MexicoCityLat = "19.4326000";
    private const string MexicoCityLon = "-99.1332000";
    private const string MonterreyLat = "25.6714000";
    private const string MonterreyLon = "-100.3093000";

    // 0.02° of longitude in Monterrey: 2 km to the east.
    private const string MonterreyEastLon = "-100.2893000";

    private static readonly InstantPattern FixPattern = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    [Fact]
    public async Task RF_VER_012_CA2_a_punch_in_Monterrey_half_an_hour_after_one_in_Mexico_City_goes_to_review_with_ImpossibleTravel_and_a_walk_or_a_simulated_reading_does_not()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var travel = await TravellersAsync(identity);
        await using var api = travel.Api;
        await using var worker = travel.Worker;
        var clock = travel.Clock;
        using var ana = await ClientAsync(identity, api, await WorkerPersonAsync(identity, travel.Ana, workMode: null));

        // 09:00 Ana starts in Mexico City; the worker finds nothing to compare it with.
        var start = await TravelPunchAsync(ana, clock, MidOctober, "ClockIn", MexicoCityLat, MexicoCityLon, 15);
        await DeliverTravelAsync(worker, identity.Database);

        // 09:30 she starts her break in Monterrey, 704 km away: about 1,408 km/h (RF-VER-012 CA2). The API records it valid; the worker, two minutes later,
        // adds ImpossibleTravel (Medium, 30) to it, the second punch of the pair, and sends it to review.
        var monterrey = await TravelPunchAsync(ana, clock, MidOctober + Duration.FromMinutes(30), "BreakStart", MonterreyLat, MonterreyLon, 20);
        ((string?)monterrey["status"]).ShouldBe("Valid", "the API does not compare readings");
        var monterreyId = Guid.Parse((string)monterrey["punchId"]!);
        var before = PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", monterreyId));
        clock.Now = MidOctober + Duration.FromMinutes(32);
        await DeliverTravelAsync(worker, identity.Database);

        var detectedAt = clock.Now.ToDateTimeUtc();
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, monterreyId)).ShouldBe([("ImpossibleTravel", "Medium", (short)30, "Async", (long?)3, detectedAt)]);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, Guid.Parse((string)start["punchId"]!))).ShouldBeEmpty("the first punch of the pair is not the trip");
        var view = await PunchPipelineTests.RowAsync(identity.Database, "SELECT CurrentStatus, StatusReasonCode, RiskScore, MaxSeverity FROM [time].PunchView WHERE PunchId = @id;", monterreyId);
        ((string?)view["CurrentStatus"], (string?)view["StatusReasonCode"], (short?)view["RiskScore"], (string?)view["MaxSeverity"])
            .ShouldBe(("UnderReview", "LocationNotVerified", (short?)30, "Medium"));
        var change = await PunchPipelineTests.RowAsync(identity.Database, "SELECT FromStatus, ToStatus, Reason, ActorKind FROM [time].PunchStatusChange WHERE PunchId = @id;", monterreyId);
        ((string?)change["FromStatus"], (string?)change["ToStatus"], (string?)change["Reason"], (string?)change["ActorKind"])
            .ShouldBe(("Valid", "UnderReview", "AsyncSignalEscalation", "System"));
        PunchAnnotationTests.Comparable(await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", monterreyId))
            .ShouldBe(before, "the signal is a fact beside the punch (D18)");

        // The entry of the signal names the detector and carries no reading: the chain keeps the commitments, never the degrees.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(travel.Ana));
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchRecorded", "PunchSignalAdded", "PunchStatusChanged"]);
        JsonNode.DeepEquals(PunchPipelineTests.BodyOf(chain.Entries[2]), new JsonObject
        {
            ["punchId"] = monterreyId.ToString(),
            ["signal"] = "ImpossibleTravel",
            ["severity"] = "Medium",
            ["detector"] = "ImpossibleTravel",
        }).ShouldBeTrue(PunchPipelineTests.BodyOf(chain.Entries[2]).ToJsonString());

        // 09:40 she ends her break 2 km away, a walk of 12 km/h: nothing. 09:50 she leaves with a simulated reading back in Mexico City: the punch path
        // already sends it to review (MockLocationDetected) and the worker never compares it, though Monterrey to Mexico City in ten minutes is no walk.
        var walk = await TravelPunchAsync(ana, clock, MidOctober + Duration.FromMinutes(40), "BreakEnd", MonterreyLat, MonterreyEastLon, 20);
        var simulated = await TravelPunchAsync(ana, clock, MidOctober + Duration.FromMinutes(50), "ClockOut", MexicoCityLat, MexicoCityLon, 15, mocked: true);
        ((string?)simulated["status"]).ShouldBe("UnderReview", simulated.ToJsonString());
        await DeliverTravelAsync(worker, identity.Database);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, Guid.Parse((string)walk["punchId"]!))).ShouldBeEmpty();
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, Guid.Parse((string)simulated["punchId"]!))).Select(static signal => signal.Code)
            .ShouldNotContain("ImpossibleTravel");

        chain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(travel.Ana));
        chain.Columns.Count.ShouldBe(6);
        ChainVerifier.Verify(TenantA, Guid.Parse(travel.Ana), chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task RN_147_a_punch_whose_delivery_comes_late_flags_the_punch_after_it_and_the_late_delivery_adds_nothing_more()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var travel = await TravellersAsync(identity);
        await using var api = travel.Api;
        await using var worker = travel.Worker;
        var clock = travel.Clock;
        using var bruno = await ClientAsync(identity, api, await WorkerPersonAsync(identity, travel.Bruno, workMode: null));

        // Bruno starts in Mexico City and, half an hour later, his break in Monterrey; the delivery of the second one is held back (a busy worker, a retry).
        var start = Guid.Parse((string)(await TravelPunchAsync(bruno, clock, MidOctober, "ClockIn", MexicoCityLat, MexicoCityLon, 15))["punchId"]!);
        var monterrey = Guid.Parse((string)(await TravelPunchAsync(bruno, clock, MidOctober + Duration.FromMinutes(30), "BreakStart", MonterreyLat, MonterreyLon, 20))["punchId"]!);
        var held = (await PunchPipelineTests.EventsAsync(identity.Database))
            .Single(message => message.Type == nameof(PunchRecordedV1) && PunchPipelineTests.Read<PunchRecordedV1>(message).PunchId == monterrey).Id;
        await HoldAsync(identity.Database, held, "2030-01-01");

        // The first punch is compared with the one just after it, and that one is the second of the pair.
        clock.Now = MidOctober + Duration.FromMinutes(31);
        await DeliverTravelAsync(worker, identity.Database, held);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, monterrey)).Select(static signal => (signal.Code, signal.Severity)).ShouldBe([("ImpossibleTravel", "Medium")]);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, start)).ShouldBeEmpty();
        (await PunchPipelineTests.EventsAsync(identity.Database)).Single(message => message.Id == held).ProcessedAtUtc.ShouldBeNull();

        // The late delivery compares the same pair again: the signal is already there, one row and one fact.
        await HoldAsync(identity.Database, held, "2026-01-01");
        await DeliverTravelAsync(worker, identity.Database);
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, monterrey)).Count.ShouldBe(1);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(travel.Bruno));
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchRecorded", "PunchSignalAdded", "PunchStatusChanged"]);
        ChainVerifier.Verify(TenantA, Guid.Parse(travel.Bruno), chain.Entries, chain.Head).IsValid.ShouldBeTrue();
    }

    /// <summary>
    /// Ana and Bruno punch from the browser with their location, wherever they are, from 1-oct (RN-142 "Ubicación libre"). Then one API and one worker over
    /// the same database, the same clock and the same root of the local KEKs, so the worker opens the readings the API kept: each process has its own root
    /// (<see cref="LocalKeyEncryptionKeys"/>).
    /// </summary>
    private static async Task<(ApiServer Api, ServiceProvider Worker, FieldEncryptionTests.MutableClock Clock, string Ana, string Bruno)> TravellersAsync(IdentityServer identity)
    {
        string ana, bruno;
        await using (var setup = await ApiServer.StartAsync(identity))
        {
            using var hr = await PersonAsync(identity, setup, Roles.HrGeneralist);
            using var admin = await PersonAsync(identity, setup, Roles.TenantAdmin);
            var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
            ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
            bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
            var rule = await ChannelRuleIdAsync(admin, "Ubicación libre", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}""");
            var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
            saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        }

        var clock = new FieldEncryptionTests.MutableClock(MidOctober);
        var keys = new LocalKeyEncryptionKeys();
        var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton<IKeyEncryptionKeys>(keys));
        });
        var worker = RiskSignalAdditionTests.Worker(identity.Database, clock, services => services.Replace(ServiceDescriptor.Singleton<IKeyEncryptionKeys>(keys)));
        return (api, worker, clock, ana, bruno);
    }

    private static async Task<JsonObject> TravelPunchAsync(
        HttpClient client, FieldEncryptionTests.MutableClock clock, Instant at, string type, string lat, string lon, int accuracyM, bool mocked = false)
    {
        clock.Now = at;
        var reading = Reading(lat, lon, accuracyM, mocked);
        reading["fixAt"] = FixPattern.Format(at - Duration.FromSeconds(20));
        var envelope = PunchPipelineTests.Envelope(Guid.CreateVersion7(), type, PunchPipelineTests.WallClock(at));
        envelope["envelope"]!["evidence"] = new JsonObject { ["location"] = reading };
        var (status, body) = await PunchPipelineTests.PostAsync(client, envelope);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body["punch"]!.AsObject();
    }

    /// <summary>Delivers the outbox as the worker does, and checks every recorded punch but <paramref name="held"/> reached its consumers without an error.</summary>
    private static async Task DeliverTravelAsync(ServiceProvider worker, TestDatabase database, long? held = null)
    {
        await RiskSignalAdditionTests.DeliverAsync(worker, database);
        (await PunchPipelineTests.EventsAsync(database)).Where(message => message.Type == nameof(PunchRecordedV1) && message.Id != held)
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldAllBe(static delivery => delivery.Item1 && delivery.LastError == null);
    }

    // When the message becomes available to the dispatcher (the owner of the database, as the worker is).
    private static async Task HoldAsync(TestDatabase database, long message, string availableAt)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE outbox.OutboxMessage SET AvailableAtUtc = '{availableAt}' WHERE Id = {message};");
    }
}
