using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.ServiceDefaults;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The method <c>WebIp</c> (BLK-F1-007 part 7c; RF-VER-009, RN-142, 05 §7.6; TST-064 parts 1 and 2): behind Application Gateway, the address of a web punch
/// is the one the gateway appended (SEC-020, ADR-IMP-001), whatever the browser wrote before it. From an allowed range the method passes and the punch
/// names the range; from another network it fails and the punch is recorded "en revisión" (D18). Either way the address and the <i>user-agent</i> are
/// kept apart in <c>time.PunchNetwork</c>, and the punch and its entry keep only the commitment of the address (05 §5.3). An address of a cloud, hosting,
/// VPN or relay network (the local base of part 7d) that fails the method adds the signal <c>AnonymizerIp</c> (TST-064 part 3).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string AllowedIpRanges = "/api/v1/allowed-ip-ranges";
    private protected const string Browser = "Mozilla/5.0 (X11; Linux x86_64) TST-064";

    /// <summary>App Service with Application Gateway in front, its subnet 10.40.0.0/24 (ADR-IMP-001, BLK-F0-008 part 8b-2).</summary>
    private protected static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);
}

public sealed partial class StructureEndpointsWebIpTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("TST", "TST-064")]
    public async Task RF_VER_009_CA1_a_web_punch_from_the_office_network_is_valid_with_WebIp_and_one_that_only_claims_it_is_recorded_under_review()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));

        // From 1-oct the tenant lets its workers punch on site from the browser, on the network of the office: the /24 of the work site and, wider, a /16
        // of the whole organization. The range of the work site is the one a punch from the office names (RN-220: the most specific level).
        var rule = await ChannelRuleIdAsync(admin, "Red de la oficina", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        var office = await RangeIdAsync(admin, "201.150.10.0/24", "Oficina CDMX piso 3", "WorkSite", oficina);
        await RangeIdAsync(admin, "201.150.0.0/16", "Red corporativa", "Tenant", null);

        await using var october = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober)));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });

        // TST-064 part 1: Ana's browser writes the address of the office first; the gateway appends the one it saw, 198.51.100.7, and only that one counts.
        using var anaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, ana, workMode: null));
        await ShouldPunchFromAsync(anaClient, "OnSite", "Web");
        var spoofed = await PunchThroughGatewayAsync(anaClient, "201.150.10.45, 198.51.100.7, 10.40.0.5");
        spoofed.Status.ShouldBe(HttpStatusCode.Created, spoofed.Body.ToJsonString());
        var outside = spoofed.Body["punch"]!.AsObject();
        ((string?)outside["status"], (string?)outside["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), outside.ToJsonString());
        ((string?)outside["verification"]!["outcome"]).ShouldBe("Fail", outside.ToJsonString());
        JsonNode.DeepEquals(outside["verification"]!["methods"], JsonNode.Parse("""[{"method":"WebIp","result":"Fail"}]""")).ShouldBeTrue(outside.ToJsonString());
        var outsideId = Guid.Parse((string)outside["punchId"]!);
        (await NetworkAsync(identity.Database, outsideId)).Address.ShouldBe(IPAddress.Parse("198.51.100.7"), "the client the gateway appended, not the one it wrote");
        (await PunchColumnsAsync(identity.Database, outsideId)).Range.ShouldBeNull("in no allowed range");
        var outsideEntry = PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana))).Entries.Single());
        outsideEntry["ipCheck"]!.ToJsonString().ShouldBe("""{"rangeId":null,"result":"IpNotAllowed"}""");

        // TST-064 part 2: Bruno punches from the office, through the gateway: WebIp passes with the range of the work site, and the punch is valid.
        using var brunoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, bruno, workMode: null));
        var fromOffice = await PunchThroughGatewayAsync(brunoClient, "201.150.10.45, 10.40.0.5");
        fromOffice.Status.ShouldBe(HttpStatusCode.Created, fromOffice.Body.ToJsonString());
        var inside = fromOffice.Body["punch"]!.AsObject();
        ((string?)inside["status"]).ShouldBe("Valid", inside.ToJsonString());
        ((string?)inside["verification"]!["outcome"]).ShouldBe("Pass", inside.ToJsonString());
        JsonNode.DeepEquals(inside["verification"]!["methods"], JsonNode.Parse("""[{"method":"WebIp","result":"Pass"}]""")).ShouldBeTrue(inside.ToJsonString());
        var insideId = Guid.Parse((string)inside["punchId"]!);
        var punch = await PunchColumnsAsync(identity.Database, insideId);
        punch.Range.ShouldBe(Guid.Parse(office), "the range of the work site before the wider one of the organization");

        // The address and the user-agent in clear, apart from the punch, for a year (R-IP); their commitment in the punch and in its entry (05 §5.3).
        var network = await NetworkAsync(identity.Database, insideId);
        network.Address.ShouldBe(IPAddress.Parse("201.150.10.45"));
        network.UserAgent.ShouldBe(Browser);
        network.IsAnonymizer.ShouldBeFalse();
        network.RetainUntil.ShouldBe(network.CapturedAt.AddYears(1));
        var commitment = HMACSHA256.HashData(network.Salt, Encoding.UTF8.GetBytes("201.150.10.45"));
        punch.Commitment.ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(address)), ADR-004");
        var chain = await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(bruno));
        var entry = PunchPipelineTests.BodyOf(chain.Entries.Single());
        entry["ipCheck"]!.ToJsonString().ShouldBe($$"""{"rangeId":"{{office}}","result":"Pass"}""");
        ((string?)entry["ipCommitment"]).ShouldBe(Base64Url.EncodeToString(commitment));
        Encoding.UTF8.GetString(chain.Entries[0].CanonicalBytes.Span).ShouldNotContain("201.150.10.45", Case.Sensitive, "the chain keeps the commitment, never the address");
        ChainVerifier.Verify(TenantA, Guid.Parse(bruno), chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // No answer and no event carries the address of a worker (D12, 08 §2).
        fromOffice.Body.ToJsonString().ShouldNotContain("201.150.10.45", Case.Sensitive);
        spoofed.Body.ToJsonString().ShouldNotContain("198.51.100.7", Case.Sensitive);
        (await PunchPipelineTests.EventsAsync(identity.Database)).ShouldAllBe(static message => !message.PayloadJson.Contains("201.150.") && !message.PayloadJson.Contains("198.51.100."));
    }

    [Fact]
    [Trait("TST", "TST-064")]
    public async Task RF_VER_009_CA2_a_web_punch_through_a_VPN_outside_the_ranges_is_under_review_with_AnonymizerIp_and_one_through_the_corporate_VPN_in_a_range_is_not()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
        var rule = await ChannelRuleIdAsync(admin, "Red de la oficina", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        // The exit of the corporate VPN lives in a cloud, and the organization chose it: an allowed range (F12: "salvo decisión explícita").
        var vpn = await RangeIdAsync(admin, "18.200.0.0/24", "VPN corporativa", "Tenant", null);

        // The local base as the monthly job leaves it (part 7d): a range of AWS that holds the exit of the corporate VPN, and one of a VPN service.
        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(
                connection,
                "INSERT INTO plat.AnonymizerNetwork (Family, RangeStart, RangeEnd, Asn) VALUES (4, 0x12C80000, 0x12C8FFFF, 16509), (4, 0xB9418600, 0xB94187FF, 39351);");
        }

        await using var october = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober)));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });

        // TST-064 part 3: Ana punches through a VPN service (185.65.134.20). Out of the ranges: under review with IpNotAllowed, and the signal AnonymizerIp
        // (RF-VER-009 CA2). The punch is recorded all the same (D18).
        using var anaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, ana, workMode: null));
        var hidden = await PunchThroughGatewayAsync(anaClient, "185.65.134.20, 10.40.0.5");
        hidden.Status.ShouldBe(HttpStatusCode.Created, hidden.Body.ToJsonString());
        var outside = hidden.Body["punch"]!.AsObject();
        ((string?)outside["status"], (string?)outside["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), outside.ToJsonString());
        ((string?)outside["verification"]!["outcome"]).ShouldBe("Fail", outside.ToJsonString());
        var outsideId = Guid.Parse((string)outside["punchId"]!);
        (await NetworkAsync(identity.Database, outsideId)).IsAnonymizer.ShouldBeTrue();
        var outsideEntry = PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(ana))).Entries.Single());
        outsideEntry["ipCheck"]!.ToJsonString().ShouldBe("""{"rangeId":null,"result":"IpNotAllowed"}""");
        outsideEntry["signals"]!.ToJsonString().ShouldBe("""["AnonymizerIp"]""");
        (await PunchPipelineTests.RowAsync(identity.Database, "SELECT InitialRiskScore FROM [time].Punch WHERE Id = @id;", outsideId))["InitialRiskScore"]
            .ShouldBe((short)30, "AnonymizerIp is Medium (06 §3.6.1)");

        // Bruno punches through the corporate VPN: in its range, the punch is valid and carries no signal, though its network says the address is of a cloud.
        using var brunoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, bruno, workMode: null));
        var corporate = await PunchThroughGatewayAsync(brunoClient, "18.200.0.7, 10.40.0.5");
        corporate.Status.ShouldBe(HttpStatusCode.Created, corporate.Body.ToJsonString());
        var inside = corporate.Body["punch"]!.AsObject();
        ((string?)inside["status"]).ShouldBe("Valid", inside.ToJsonString());
        var insideId = Guid.Parse((string)inside["punchId"]!);
        (await PunchColumnsAsync(identity.Database, insideId)).Range.ShouldBe(Guid.Parse(vpn));
        (await NetworkAsync(identity.Database, insideId)).IsAnonymizer.ShouldBeTrue();
        PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(bruno))).Entries.Single())["signals"]!.ToJsonString().ShouldBe("[]");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>An allowed range, created by the administrator through the API (part 7b-1).</summary>
    private protected static async Task<string> RangeIdAsync(HttpClient admin, string cidr, string label, string scopeType, string? scopeId)
    {
        var draft = new JsonObject { ["cidr"] = cidr, ["label"] = label, ["scopeType"] = scopeType, ["scopeId"] = scopeId, ["validFrom"] = "2026-10-01" };
        var (status, range, _) = await SendAsync(admin, HttpMethod.Post, AllowedIpRanges, draft);
        status.ShouldBe(HttpStatusCode.Created, range.ToJsonString());
        return (string)range["id"]!;
    }
}

public sealed partial class StructureEndpointsWebIpTests
{
    /// <summary>A web punch, on time, through App Service and the gateway: <paramref name="forwardedFor"/> as the front end of App Service hands it over.</summary>
    [Fact]
    public async Task RF_MAR_016_CA1_with_the_web_allowed_without_restriction_a_punch_from_a_laptop_is_recorded_with_the_channel_Web_its_address_and_its_user_agent()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var diego = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));

        // From 1-oct the tenant lets its workers punch on site from the browser, without a method: no network and no location.
        var rule = await ChannelRuleIdAsync(admin, "Web sin restricción", """{"allowedChannels":["Web","App"],"default":{"allOf":[]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        await using var october = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober)));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });

        // Diego punches his entry from his laptop, through the gateway: valid, with no method to pass.
        using var laptop = await ClientAsync(identity, october, await WorkerPersonAsync(identity, diego, workMode: null));
        var recorded = await PunchThroughGatewayAsync(laptop, "189.203.4.12, 10.40.0.5");
        recorded.Status.ShouldBe(HttpStatusCode.Created, recorded.Body.ToJsonString());
        var punch = recorded.Body["punch"]!.AsObject();
        ((string?)punch["status"], (string?)punch["verification"]!["outcome"]).ShouldBe(("Valid", "Pass"), punch.ToJsonString());
        punch["verification"]!["methods"]!.AsArray().ShouldBeEmpty();
        var id = Guid.Parse((string)punch["punchId"]!);

        // The channel Web, the address the gateway appended and the user-agent of the browser, the last two apart from the punch for a year (05 §7.6).
        ((string?)(await PunchPipelineTests.RowAsync(identity.Database, "SELECT Channel FROM [time].Punch WHERE Id = @id;", id))["Channel"]).ShouldBe("Web");
        var network = await NetworkAsync(identity.Database, id);
        network.Address.ShouldBe(IPAddress.Parse("189.203.4.12"));
        network.UserAgent.ShouldBe(Browser);
        network.RetainUntil.ShouldBe(network.CapturedAt.AddYears(1));
        var columns = await PunchColumnsAsync(identity.Database, id);
        columns.Range.ShouldBeNull("the rule asks for no network");
        columns.Commitment.ShouldBe(HMACSHA256.HashData(network.Salt, Encoding.UTF8.GetBytes("189.203.4.12")), "the punch keeps the commitment of the address");
        var entry = PunchPipelineTests.BodyOf((await LedgerTests.ReadChainAsync(identity.Database, Guid.Parse(diego))).Entries.Single());
        entry["ipCheck"].ShouldBeNull("the rule does not ask for WebIp");
        recorded.Body.ToJsonString().ShouldNotContain("189.203.4.12", Case.Sensitive);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<(HttpStatusCode Status, JsonObject Body)> PunchThroughGatewayAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, PunchesPath)
        {
            Content = JsonContent.Create(PunchPipelineTests.Envelope(Guid.CreateVersion7(), "ClockIn", PunchPipelineTests.WallClock(MidOctober))),
        };
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        request.Headers.TryAddWithoutValidation("User-Agent", Browser);
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject());
    }

    private protected static async Task<(Guid? Range, byte[]? Commitment)> PunchColumnsAsync(TestDatabase database, Guid punch)
    {
        var row = await PunchPipelineTests.RowAsync(database, "SELECT AllowedIpRangeId, IpCommitment FROM [time].Punch WHERE Id = @id;", punch);
        return ((Guid?)row["AllowedIpRangeId"], (byte[]?)row["IpCommitment"]);
    }

    private protected static async Task<(IPAddress Address, byte[] Salt, string UserAgent, bool IsAnonymizer, DateTime CapturedAt, DateTime RetainUntil)> NetworkAsync(
        TestDatabase database, Guid punch)
    {
        var row = await PunchPipelineTests.RowAsync(database, "SELECT * FROM [time].PunchNetwork WHERE PunchId = @id;", punch);
        return (new IPAddress((byte[])row["IpAddress"]!), (byte[])row["IpSalt"]!, (string)row["UserAgent"]!, (bool)row["IsAnonymizer"]!,
            (DateTime)row["CapturedAtUtc"]!, (DateTime)row["RetainUntilUtc"]!);
    }
}
