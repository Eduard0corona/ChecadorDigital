using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The location of a web punch (BLK-F1-010 part 10d-1; RF-VER-001, RF-VER-003, RN-142, 05 §5.3 and §7.2, D34, PRV-015, RN-001): when the rule of the day
/// asks for a location, the reading of the browser is kept encrypted in <c>time.PunchLocation</c> with the salt of its commitment for 90 days, the punch and
/// its entry keep only the commitment, the punch keeps the municipality the reading falls in (from the local base: nothing leaves the database), and the
/// zone of that municipality is the zone of the capture. Its answers read the legible reference of that municipality ("Culiacán, Sin.", part 10h-2).
/// When the rule asks for none, the reading is not kept at all.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Lat = "24.8090650";
    private protected const string Lon = "-107.3940120";
}

public sealed partial class StructureEndpointsLocationTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_VER_003_CA1_a_free_location_in_Culiacan_is_valid_as_Culiacan_Sin_in_America_Mazatlan_with_the_reading_encrypted_for_90_days_and_its_commitment_in_the_chain()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));

        // From 1-oct the field workers punch from the browser with their location, wherever they are (RN-142 "Ubicación libre").
        var rule = await ChannelRuleIdAsync(admin, "Ubicación libre", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        // The local base of the municipalities, as the monthly load leaves it (part 10c-3): Culiacán, in the zone of Sinaloa.
        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, """
                INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary) VALUES
                ('25006', '25', N'Culiacán', 'Sin.', 'America/Mazatlan',
                    geography::STGeomFromText('POLYGON((-107.6 24.6, -107.2 24.6, -107.2 25.0, -107.6 25.0, -107.6 24.6))', 4326));
                """);
        }

        await using var october = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober))));

        // Ana punches in Culiacán with a precise reading: the method passes and the punch is valid.
        using var anaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, ana, workMode: null));
        var envelope = Located(Guid.CreateVersion7(), Reading(Lat, Lon, 12));
        var (status, body) = await PunchPipelineTests.PostAsync(anaClient, envelope);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punch = body["punch"]!.AsObject();
        ((string?)punch["status"], (string?)punch["verification"]!["outcome"]).ShouldBe(("Valid", "Pass"), punch.ToJsonString());
        JsonNode.DeepEquals(punch["verification"]!["methods"], JsonNode.Parse("""[{"method":"FreeLocation","result":"Pass"}]""")).ShouldBeTrue(punch.ToJsonString());
        var id = Guid.Parse((string)punch["punchId"]!);

        // RF-VER-003 CA1: Ramiro (here, Ana) in Culiacán is valid with "Culiacán, Sin." and the zone America/Mazatlan, in the answer, in the detail RH
        // reads, in the receipt and in the history of the worker.
        ((string?)punch["municipality"], (string?)punch["local"]!["captureTimeZone"]).ShouldBe(("Culiacán, Sin.", "America/Mazatlan"), punch.ToJsonString());
        var (detailStatus, detail, _) = await SendAsync(hr, HttpMethod.Get, $"/api/v1/punches/{id}");
        detailStatus.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["municipality"]).ShouldBe("Culiacán, Sin.", detail.ToJsonString());
        var (receiptStatus, receipt, _) = await SendAsync(anaClient, HttpMethod.Get, $"/api/v1/punches/{id}/receipt");
        receiptStatus.ShouldBe(HttpStatusCode.OK, receipt.ToJsonString());
        ((string?)receipt["municipality"]).ShouldBe("Culiacán, Sin.", receipt.ToJsonString());
        var (historyStatus, history, _) = await SendAsync(anaClient, HttpMethod.Get, "/api/v1/me/punches");
        historyStatus.ShouldBe(HttpStatusCode.OK, history.ToJsonString());
        ((string?)history["items"]![0]!["municipality"]).ShouldBe("Culiacán, Sin.", history.ToJsonString());

        // The reading lives encrypted apart from the punch, with the salt of its commitment, for 90 days (D34); the cipher opens only for its column and row.
        var location = await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchLocation WHERE PunchId = @id;", id);
        var message = $"lat={Lat}|lon={Lon}|acc=12|fix=2026-10-15T15:59:30.000Z";
        var cipher = (byte[])location["CoordinatesCipher"]!;
        (await DecryptAsync(october, id, cipher)).ShouldBe(message);
        var salt = (byte[])location["Salt"]!;
        salt.Length.ShouldBe(32);
        ((int?)location["KeyVersion"]).ShouldBe(EncryptedValues.KeyVersionOf(cipher));
        ((int?)location["AccuracyM"]).ShouldBe(12);
        ((bool)location["IsMocked"]!, (bool)location["IsApproximate"]!).ShouldBe((false, false));
        location["DistanceToGeofenceM"].ShouldBeNull("no geofence in a free location");
        ((DateTime)location["RetainUntilUtc"]!).ShouldBe(((DateTime)location["CapturedAtUtc"]!).AddDays(90));
        Encoding.UTF8.GetString(cipher).ShouldNotContain("24.809", Case.Sensitive);

        // The punch keeps the commitment and the municipality, and the zone of the capture is the one of the municipality, not the one of the browser (RN-001).
        var columns = await PunchPipelineTests.RowAsync(
            identity.Database, "SELECT LocationCommitment, MunicipalityCode, CaptureTimeZone, IsCaptureTimeZoneInferred FROM [time].Punch WHERE Id = @id;", id);
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(message));
        ((byte[])columns["LocationCommitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(lat=…|lon=…|acc=…|fix=…)), 05 §5.3");
        ((string?)columns["MunicipalityCode"]).ShouldBe("25006");
        ((string?)columns["CaptureTimeZone"]).ShouldBe("America/Mazatlan", "the browser said America/Mexico_City");
        ((bool?)columns["IsCaptureTimeZoneInferred"]).ShouldBe(false);

        // The entry carries the commitment and the zone of the capture, never the degrees, and the chain verifies (jornada-verify).
        var chain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana));
        var entry = PunchPipelineTests.BodyOf(chain.Entries.Single());
        ((string?)entry["locationCommitment"]).ShouldBe(Base64Url.EncodeToString(commitment));
        ((string?)entry["captureTz"]).ShouldBe("America/Mazatlan");
        entry["signals"]!.AsArray().ShouldBeEmpty();
        Encoding.UTF8.GetString(chain.Entries[0].CanonicalBytes.Span).ShouldNotContain("24.809", Case.Sensitive, "the chain keeps the commitment, never the degrees");
        ChainVerifier.Verify(TenantA, Guid.Parse(ana), chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // A retry of the same envelope answers the original; the same key with another reading is a conflict (RN-023 b), and nothing else is kept.
        var retry = await PunchPipelineTests.PostAsync(anaClient, envelope);
        retry.Status.ShouldBe(HttpStatusCode.OK, retry.Body.ToJsonString());
        ((string?)retry.Body["punch"]!["punchId"]).ShouldBe(id.ToString());
        ((string?)retry.Body["punch"]!["municipality"]).ShouldBe("Culiacán, Sin.", "the original, as it was answered");
        var moved = await PunchPipelineTests.PostAsync(anaClient, Located(Guid.Parse((string)envelope["envelope"]!["clientPunchId"]!), Reading("24.8090651", Lon, 12)));
        moved.Status.ShouldBe(HttpStatusCode.Conflict, moved.Body.ToJsonString());
        ((string?)moved.Body["code"]).ShouldBe("ClientPunchIdConflict");
        (await LocationCountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchLocation WHERE PunchId = @id;", id)).ShouldBe(1);

        // TST-061, RF-VER-001 CA2: Bruno's phone simulates its location, with only the approximate one allowed and a reading of 5 km, in the sea off
        // Sinaloa. The method passes (a free location takes any reading), the three signals send the punch to review (D18), and outside every
        // municipality the punch has none and keeps the zone of the browser.
        using var brunoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, bruno, workMode: null));
        var (doubtful, review) = await PunchPipelineTests.PostAsync(
            brunoClient, Located(Guid.CreateVersion7(), Reading("24.2000000", "-108.0000000", 5000, mocked: true, approximate: true)));
        doubtful.ShouldBe(HttpStatusCode.Created, review.ToJsonString());
        var underReview = review["punch"]!.AsObject();
        ((string?)underReview["status"], (string?)underReview["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), underReview.ToJsonString());
        ((string?)underReview["verification"]!["outcome"]).ShouldBe("Pass", underReview.ToJsonString());
        underReview["municipality"].ShouldBeNull("outside every municipality, no reference");
        var brunoId = Guid.Parse((string)underReview["punchId"]!);
        var brunoEntry = PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(bruno))).Entries.Single());
        brunoEntry["signals"]!.ToJsonString().ShouldBe("""["LowLocationAccuracy","ApproximateLocationOnly","MockLocationDetected"]""", "in the order of the catalogue");
        var sea = await PunchPipelineTests.RowAsync(identity.Database, "SELECT MunicipalityCode, CaptureTimeZone FROM [time].Punch WHERE Id = @id;", brunoId);
        sea["MunicipalityCode"].ShouldBeNull("outside every municipality");
        ((string?)sea["CaptureTimeZone"]).ShouldBe("America/Mexico_City", "the zone of the browser");
        var seaLocation = await PunchPipelineTests.RowAsync(identity.Database, "SELECT IsMocked, IsApproximate, AccuracyM FROM [time].PunchLocation WHERE PunchId = @id;", brunoId);
        ((bool)seaLocation["IsMocked"]!, (bool)seaLocation["IsApproximate"]!, (int?)seaLocation["AccuracyM"]).ShouldBe((true, true, 5000));

        // No answer and no event carries the degrees of a worker (PRV-015, D12).
        foreach (var answer in new[] { body, detail, receipt, history, retry.Body, review })
        {
            answer.ToJsonString().ShouldNotContain("24.809", Case.Sensitive);
            answer.ToJsonString().ShouldNotContain("-108.0", Case.Sensitive);
        }

        (await PunchPipelineTests.EventsAsync(identity.Database)).ShouldAllBe(static message => !message.PayloadJson.Contains("24.809") && !message.PayloadJson.Contains("-108.0"));
    }

    [Fact]
    public async Task RF_VER_001_a_rule_that_asks_for_no_location_keeps_no_reading_and_a_malformed_one_is_refused_without_repeating_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var diego = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var rule = await ChannelRuleIdAsync(admin, "Web sin restricción", """{"allowedChannels":["Web"],"default":{"allOf":[]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        await using var october = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober))));
        using var client = await ClientAsync(identity, october, await WorkerPersonAsync(identity, diego, workMode: null));

        // A browser that sends a reading anyway: the punch is recorded, and its reading is not kept at all (RF-VER-001, PRV-015).
        var (status, body) = await PunchPipelineTests.PostAsync(client, Located(Guid.CreateVersion7(), Reading(Lat, Lon, 12, mocked: true)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        ((string?)body["punch"]!["status"]).ShouldBe("Valid", "a simulated reading the rule did not ask for is no signal");
        var id = Guid.Parse((string)body["punch"]!["punchId"]!);
        (await LocationCountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchLocation;", id)).ShouldBe(0);
        var columns = await PunchPipelineTests.RowAsync(identity.Database, "SELECT LocationCommitment, MunicipalityCode, CaptureTimeZone FROM [time].Punch WHERE Id = @id;", id);
        columns["LocationCommitment"].ShouldBeNull();
        columns["MunicipalityCode"].ShouldBeNull();
        ((string?)columns["CaptureTimeZone"]).ShouldBe("America/Mexico_City");
        PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(diego))).Entries.Single())["locationCommitment"].ShouldBeNull();

        // A malformed reading is a malformed envelope: 400 with its fields, without the values, and nothing kept.
        var (refused, problem) = await PunchPipelineTests.PostAsync(client, Located(Guid.CreateVersion7(), Reading("124.8090650", Lon, -3)));
        refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ValidationFailed");
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["envelope.evidence.location.lat", "envelope.evidence.location.accuracyM"], ignoreOrder: true);
        problem.ToJsonString().ShouldNotContain("124.809", Case.Sensitive);

        // A reading without its accuracy, and an evidence the web does not take (a QR), are bodies the endpoint cannot read: 400, nothing kept.
        var withoutAccuracy = Located(Guid.CreateVersion7(), Reading(Lat, Lon, 12));
        withoutAccuracy["envelope"]!["evidence"]!["location"]!.AsObject().Remove("accuracyM");
        (await PunchPipelineTests.PostAsync(client, withoutAccuracy)).Status.ShouldBe(HttpStatusCode.BadRequest);
        var withQr = Located(Guid.CreateVersion7(), Reading(Lat, Lon, 12));
        withQr["envelope"]!["evidence"]!["qr"] = "JQR1.abcdefgh12345678";
        (await PunchPipelineTests.PostAsync(client, withQr)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(diego))).Entries.Count.ShouldBe(1);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Reading(string lat, string lon, int accuracyM, bool mocked = false, bool approximate = false) => new()
    {
        ["lat"] = lat,
        ["lon"] = lon,
        ["accuracyM"] = accuracyM,
        ["fixAt"] = "2026-10-15T15:59:30.000Z",
        ["mocked"] = mocked,
        ["approximate"] = approximate,
    };

    private protected static JsonObject Located(Guid key, JsonObject reading)
    {
        var envelope = PunchPipelineTests.Envelope(key, "ClockIn", PunchPipelineTests.WallClock(MidOctober));
        envelope["envelope"]!["evidence"] = new JsonObject { ["location"] = reading };
        return envelope;
    }

    private protected static async Task<int> LocationCountAsync(TestDatabase database, string query, Guid id) =>
        Convert.ToInt32((await PunchPipelineTests.RowAsync(database, query.Replace("SELECT COUNT(*)", "SELECT COUNT(*) AS N", StringComparison.Ordinal), id))["N"], System.Globalization.CultureInfo.InvariantCulture);

    private protected static async Task<string> DecryptAsync(ApiServer server, Guid punch, byte[] cipher)
    {
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = server.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IFieldEncryptor>()
            .DecryptAsync(new EncryptedColumn("time", "PunchLocation", "CoordinatesCipher"), punch, cipher, Token);
    }
}
