using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The geofence of a web punch (BLK-F1-010 part 10d-2; RF-VER-002, RN-142, 05 §5.3 and §7.2, D34, D18): when the rule of the day asks for the method
/// <c>Geofence</c>, the reading is evaluated on the server against the geofences of the work site in force at the trusted time; the punch and its entry keep
/// the result, the version and the distance outside the edge rounded to 100 m, and the reading keeps the one rounded to 10 m for the reviewer. Outside, or
/// without a reading, the punch is recorded "en revisión", never refused.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected static readonly Guid BuildingVersion = Guid.Parse("0193a0b1-0000-7000-8000-0000000010d2");
}

public sealed partial class StructureEndpointsGeofenceTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_VER_002_inside_its_geofence_a_punch_is_valid_and_outside_coarse_or_without_a_reading_it_goes_to_review_with_the_distance_of_D34()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, oficina, kioskOnly: true));
        var diego = await WorkerIdAsync(hr, Worker("E-004", alfa, oficina, kioskOnly: true));

        // From 1-oct the office punches from the browser inside its geofence: a circle of 150 m around the building, in force since that day (RN-142).
        var rule = await ChannelRuleIdAsync(admin, "Geocerca", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["Geofence"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                DECLARE @geofence uniqueidentifier = NEWID();
                INSERT INTO org.Geofence (Id, TenantId, WorkSiteId, Name) VALUES (@geofence, @tenant, @site, N'Edificio');
                INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, Area, GeoJson, ValidFromUtc)
                VALUES (@version, @tenant, @geofence, 'Circle', 24.809065, -107.394012, 150, geography::Point(24.809065, -107.394012, 4326), '{}', '2026-10-01');
                """;
            command.Parameters.AddWithValue("@tenant", TenantA);
            command.Parameters.AddWithValue("@site", Guid.Parse(oficina));
            command.Parameters.AddWithValue("@version", BuildingVersion);
            await command.ExecuteNonQueryAsync(Token);
        }

        await using var october = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober))));
        var version = BuildingVersion.ToString("D");

        // RF-VER-002 CA1: Ana punches at the building with a precise reading. Inside: the method passes, the punch is valid, and every distance is 0.
        using var anaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, ana, workMode: null));
        var (status, body) = await PunchPipelineTests.PostAsync(anaClient, Located(Guid.CreateVersion7(), Reading(Lat, Lon, 12)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var inside = body["punch"]!.AsObject();
        ((string?)inside["status"], (string?)inside["verification"]!["outcome"]).ShouldBe(("Valid", "Pass"), inside.ToJsonString());
        JsonNode.DeepEquals(inside["verification"]!["methods"], JsonNode.Parse("""[{"method":"Geofence","result":"Inside"}]""")).ShouldBeTrue(inside.ToJsonString());
        var anaId = Guid.Parse((string)inside["punchId"]!);
        await ExpectGeofenceAsync(identity.Database, anaId, "Inside", BuildingVersion, 0, 0);
        var anaEntry = PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana))).Entries.Single());
        // The body of the entry is JCS (jornada-ledger/v1): its keys in the order of their code points.
        anaEntry["geofence"]!.ToJsonString().ShouldBe($$"""{"distanceM":0,"geofenceVersion":"{{version}}","result":"Inside"}""");

        // RF-VER-002 CA2: Bruno punches 404 m from the center, 254 m outside the edge, with 10 m of accuracy. Outside: the method fails and the punch is
        // recorded "en revisión" (D18). The punch and its entry keep 300 m, what stays after the 90 days; the reading keeps 250 m for the reviewer (D34).
        using var brunoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, bruno, workMode: null));
        var (late, review) = await PunchPipelineTests.PostAsync(brunoClient, Located(Guid.CreateVersion7(), Reading("24.8090650", "-107.3900120", 10)));
        late.ShouldBe(HttpStatusCode.Created, review.ToJsonString());
        var outside = review["punch"]!.AsObject();
        ((string?)outside["status"], (string?)outside["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), outside.ToJsonString());
        ((string?)outside["verification"]!["outcome"]).ShouldBe("Fail", outside.ToJsonString());
        JsonNode.DeepEquals(outside["verification"]!["methods"], JsonNode.Parse("""[{"method":"Geofence","result":"Outside"}]""")).ShouldBeTrue(outside.ToJsonString());
        var brunoId = Guid.Parse((string)outside["punchId"]!);
        await ExpectGeofenceAsync(identity.Database, brunoId, "Outside", BuildingVersion, 300, 250);
        var brunoChain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(bruno));
        PunchPipelineTests.BodyOf(brunoChain.Entries.Single())["geofence"]!.ToJsonString()
            .ShouldBe($$"""{"distanceM":300,"geofenceVersion":"{{version}}","result":"Outside"}""", "the distance at 100 m, never the one at 10 m (D34)");
        PunchPipelineTests.BodyOf(brunoChain.Entries.Single())["signals"]!.ToJsonString().ShouldBe("[]", "a precise reading outside the edge is no signal: only the method fails");
        ChainVerifier.Verify(TenantA, Guid.Parse(bruno), brunoChain.Entries, brunoChain.Head).IsValid.ShouldBeTrue();

        // Carla's browser sends no reading (the permission was denied): nothing to place, so the method cannot tell. Indeterminate without a version, the
        // punch "en revisión", and no reading kept.
        using var carlaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, carla, workMode: null));
        var (blind, unknown) = await PunchPipelineTests.PostAsync(carlaClient, PunchPipelineTests.Envelope(Guid.CreateVersion7(), "ClockIn", PunchPipelineTests.WallClock(MidOctober)));
        blind.ShouldBe(HttpStatusCode.Created, unknown.ToJsonString());
        var indeterminate = unknown["punch"]!.AsObject();
        ((string?)indeterminate["status"]).ShouldBe("UnderReview", indeterminate.ToJsonString());
        JsonNode.DeepEquals(indeterminate["verification"]!["methods"], JsonNode.Parse("""[{"method":"Geofence","result":"Indeterminate"}]""")).ShouldBeTrue(indeterminate.ToJsonString());
        var carlaId = Guid.Parse((string)indeterminate["punchId"]!);
        var carlaRow = await PunchPipelineTests.RowAsync(
            identity.Database, "SELECT GeofenceResult, GeofenceVersionId, GeofenceDistanceM, MethodResultsJson FROM [time].Punch WHERE Id = @id;", carlaId);
        ((string?)carlaRow["GeofenceResult"], carlaRow["GeofenceVersionId"], carlaRow["GeofenceDistanceM"]).ShouldBe(("Indeterminate", null, null));
        ((string?)carlaRow["MethodResultsJson"]).ShouldBe("""[{"m":"Geofence","r":"Indeterminate"}]""");
        (await LocationCountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchLocation WHERE PunchId = @id;", carlaId)).ShouldBe(0);
        PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(carla))).Entries.Single())["geofence"]!.ToJsonString()
            .ShouldBe("""{"distanceM":null,"geofenceVersion":null,"result":"Indeterminate"}""");

        // Diego's browser, at Bruno's point, only knows it within 1,500 m: coarser than max_accuracy_m (100 m) and its circle does not fit in the
        // geofence, so the method cannot say inside nor outside (RN-142). Indeterminate, but with the version it was compared with and its distances: the
        // punch "en revisión" with LowLocationAccuracy, the row that CK_Punch_Geofence takes, and the entry that jornada-verify accepts (MINOR of #216, D18).
        using var diegoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, diego, workMode: null));
        var (coarse, vague) = await PunchPipelineTests.PostAsync(diegoClient, Located(Guid.CreateVersion7(), Reading("24.8090650", "-107.3900120", 1500)));
        coarse.ShouldBe(HttpStatusCode.Created, vague.ToJsonString());
        var imprecise = vague["punch"]!.AsObject();
        ((string?)imprecise["status"], (string?)imprecise["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), imprecise.ToJsonString());
        ((string?)imprecise["verification"]!["outcome"]).ShouldBe("Fail", "a method that could not tell leaves its group without a pass (RN-141, RN-144)");
        JsonNode.DeepEquals(imprecise["verification"]!["methods"], JsonNode.Parse("""[{"method":"Geofence","result":"Indeterminate"}]""")).ShouldBeTrue(imprecise.ToJsonString());
        await ExpectGeofenceAsync(identity.Database, Guid.Parse((string)imprecise["punchId"]!), "Indeterminate", BuildingVersion, 300, 250);
        var diegoChain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(diego));
        PunchPipelineTests.BodyOf(diegoChain.Entries.Single())["geofence"]!.ToJsonString()
            .ShouldBe($$"""{"distanceM":300,"geofenceVersion":"{{version}}","result":"Indeterminate"}""");
        PunchPipelineTests.BodyOf(diegoChain.Entries.Single())["signals"]!.ToJsonString()
            .ShouldBe("""["LowLocationAccuracy"]""", "1,500 m is coarser than max_accuracy_m: the signal is what sets Diego apart from Bruno (RF-VER-001 CA2, RN-143; MINOR of #217)");
        ChainVerifier.Verify(TenantA, Guid.Parse(diego), diegoChain.Entries, diegoChain.Head).IsValid.ShouldBeTrue();

        // No answer and no event carries the degrees of a worker (PRV-015).
        foreach (var answer in new[] { body, review, unknown, vague })
        {
            answer.ToJsonString().ShouldNotContain("24.809", Case.Sensitive);
            answer.ToJsonString().ShouldNotContain("107.39", Case.Sensitive);
        }

        (await PunchPipelineTests.EventsAsync(identity.Database)).ShouldAllBe(static message => !message.PayloadJson.Contains("24.809") && !message.PayloadJson.Contains("107.39"));
    }

    [Fact]
    public async Task RF_ADM_004_CA2_after_a_change_of_radius_the_earlier_punches_keep_the_result_evaluated_with_the_geofence_of_their_moment()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
        var rule = await ChannelRuleIdAsync(admin, "Geocerca", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["Geofence"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        // From 1-oct the building has a circle of 450 m around its center.
        var geofence = Guid.CreateVersion7();
        var wide = Guid.CreateVersion7();
        var narrow = Guid.CreateVersion7();
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.Geofence (Id, TenantId, WorkSiteId, Name) VALUES (@geofence, @tenant, @site, N'Edificio');
                INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, Area, GeoJson, ValidFromUtc)
                VALUES (@wide, @tenant, @geofence, 'Circle', 24.809065, -107.394012, 450, geography::Point(24.809065, -107.394012, 4326), '{}', '2026-10-01');
                """;
            command.Parameters.AddWithValue("@tenant", TenantA);
            command.Parameters.AddWithValue("@site", Guid.Parse(oficina));
            command.Parameters.AddWithValue("@geofence", geofence);
            command.Parameters.AddWithValue("@wide", wide);
            await command.ExecuteNonQueryAsync(Token);
        }

        // Mid-October Ana punches 404 m from the center: inside the 450 m, the punch valid and every distance 0. One server whose clock the test moves: the
        // root of the local KEKs lives in each process (LocalKeyEncryptionKeys), so a second server could not open the data key of the tenant.
        var clock = new FieldEncryptionTests.MutableClock(MidOctober);
        await using var moving = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        using var anaClient = await ClientAsync(identity, moving, await WorkerPersonAsync(identity, ana, workMode: null));
        var (status, body) = await PunchPipelineTests.PostAsync(anaClient, Located(Guid.CreateVersion7(), Reading("24.8090650", "-107.3900120", 10)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var anaId = Guid.Parse((string)body["punch"]!["punchId"]!);
        ((string?)body["punch"]!["status"]).ShouldBe("Valid", body.ToJsonString());
        await ExpectGeofenceAsync(identity.Database, anaId, "Inside", wide, 0, 0);
        var anaBefore = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana));

        // On 20-oct the radius changes to 150 m, as PUT /geofences/{id} writes it (RF-ADM-004 CA2 in GeofenceEndpointsTests): the version in force ends at
        // that instant, once, and the new one starts there.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE org.GeofenceVersion SET ValidToUtc = '2026-10-20' WHERE Id = @wide;
                INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, Area, GeoJson, ValidFromUtc)
                VALUES (@narrow, @tenant, @geofence, 'Circle', 24.809065, -107.394012, 150, geography::Point(24.809065, -107.394012, 4326), '{}', '2026-10-20');
                """;
            command.Parameters.AddWithValue("@tenant", TenantA);
            command.Parameters.AddWithValue("@geofence", geofence);
            command.Parameters.AddWithValue("@wide", wide);
            command.Parameters.AddWithValue("@narrow", narrow);
            await command.ExecuteNonQueryAsync(Token);
        }

        // On 25-oct Bruno punches at the same point: the geofence of his moment is the 150 m one, so he is 254 m outside its edge, "en revisión" (D18).
        var lateOctober = Instant.FromUtc(2026, 10, 25, 15, 0);
        clock.Now = lateOctober;
        using var brunoClient = await ClientAsync(identity, moving, await WorkerPersonAsync(identity, bruno, workMode: null));
        var located = PunchPipelineTests.Envelope(Guid.CreateVersion7(), "ClockIn", PunchPipelineTests.WallClock(lateOctober));
        located["envelope"]!["evidence"] = new JsonObject { ["location"] = Reading("24.8090650", "-107.3900120", 10) };
        var (afterStatus, after) = await PunchPipelineTests.PostAsync(brunoClient, located);
        afterStatus.ShouldBe(HttpStatusCode.Created, after.ToJsonString());
        ((string?)after["punch"]!["status"], (string?)after["punch"]!["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), after.ToJsonString());
        await ExpectGeofenceAsync(identity.Database, Guid.Parse((string)after["punch"]!["punchId"]!), "Outside", narrow, 300, 250);

        // Ana's punch keeps what it was evaluated with: Inside, with the 450 m version and 0 m, in its row, in its detail and in its entry, untouched.
        await ExpectGeofenceAsync(identity.Database, anaId, "Inside", wide, 0, 0);
        using var reviewer = await PersonAsync(identity, moving, Roles.TenantAdmin);
        var (detailStatus, detail, _) = await SendAsync(reviewer, HttpMethod.Get, $"/api/v1/punches/{anaId}");
        detailStatus.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["status"]).ShouldBe("Valid", detail.ToJsonString());
        JsonNode.DeepEquals(detail["verification"]!["methods"], JsonNode.Parse("""[{"method":"Geofence","result":"Inside"}]""")).ShouldBeTrue(detail.ToJsonString());
        var anaAfter = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana));
        var (entryBefore, entryAfter) = (anaBefore.Entries.Single(), anaAfter.Entries.Single());
        entryAfter.Seq.ShouldBe(entryBefore.Seq);
        entryAfter.CanonicalBytes.ToArray().ShouldBe(entryBefore.CanonicalBytes.ToArray(), "the entry of Ana, byte for byte");
        entryAfter.EntryHash.ToArray().ShouldBe(entryBefore.EntryHash.ToArray());
        PunchPipelineTests.BodyOf(anaAfter.Entries.Single())["geofence"]!.ToJsonString()
            .ShouldBe($$"""{"distanceM":0,"geofenceVersion":"{{wide:D}}","result":"Inside"}""");
        ChainVerifier.Verify(TenantA, Guid.Parse(ana), anaAfter.Entries, anaAfter.Head).IsValid.ShouldBeTrue();
    }
}

public abstract partial class StructureEndpointsTests
{
    // The columns of the geofence in the punch and in its reading, and the element of the method in MethodResultsJson (06: the distance at 100 m).
    private protected static async Task ExpectGeofenceAsync(TestDatabase database, Guid punch, string result, Guid version, int recordM, int reviewerM)
    {
        var row = await PunchPipelineTests.RowAsync(
            database, "SELECT GeofenceResult, GeofenceVersionId, GeofenceDistanceM, MethodResultsJson FROM [time].Punch WHERE Id = @id;", punch);
        ((string?)row["GeofenceResult"], (Guid?)row["GeofenceVersionId"], (int?)row["GeofenceDistanceM"]).ShouldBe((result, version, recordM));
        ((string?)row["MethodResultsJson"]).ShouldBe($$"""[{"m":"Geofence","r":"{{result}}","distanceM":{{recordM}},"gv":"{{version:D}}"}]""");
        var location = await PunchPipelineTests.RowAsync(database, "SELECT DistanceToGeofenceM FROM [time].PunchLocation WHERE PunchId = @id;", punch);
        ((int?)location["DistanceToGeofenceM"]).ShouldBe(reviewerM);
    }
}
