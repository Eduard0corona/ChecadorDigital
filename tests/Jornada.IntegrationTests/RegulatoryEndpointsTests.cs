using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The regulatory catalogue through the API (BLK-F1-001; RF-PLT-008, RN-222, RN-243): real tokens of Jornada.Identity, the endpoints of the Platform
/// module in Jornada.Api, the triggers of <c>plat</c> and the catalogue that every module reads. The realm of the platform (RF-PLT-006) arrives with its
/// block: until then a tenant never assigns PLA or SUP, so these tests add those roles to chosen people with <see cref="PlatformRoles"/> over the real
/// loading of <c>org.RoleAssignment</c>.
/// </summary>
public sealed class RegulatoryEndpointsTests(SqlServerFixture sql)
{
    private const string Sets = "/api/v1/platform/regulatory-parameter-sets";

    private const string Holidays = "/api/v1/platform/statutory-holidays";

    private const string LegalParameters = "/api/v1/legal-parameters";

    private const string WeeklyHours = "weekly_max_ordinary_hours";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_PLT_008_CA2_a_version_takes_effect_only_after_two_approvals_by_different_people_and_its_publication()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, platform);
        var (authorId, author) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (firstId, first) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (secondId, second) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        using var hr = await TenantPersonAsync(identity, api, Roles.HrGeneralist);
        using (author)
        using (first)
        using (second)
        {
            // The seed says 46 hours for 2027 (01 §5.1, the reform in steps).
            (await LegalValueAsync(hr, "2027-03-01", WeeklyHours)).ShouldBe(("46", "LFT-2026-05"));

            var (status, created) = await CreateAsync(author, Sets, Draft("LFT-2027-TEST"));
            status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
            var set = created["set"]!.AsObject();
            var setId = (string)set["id"]!;
            ((string?)set["code"]).ShouldBe("LFT-2027-TEST");
            ((string?)set["status"]).ShouldBe("Draft");
            ((int?)set["parameterCount"]).ShouldBe(1);
            ((int?)set["holidayCount"]).ShouldBe(1);
            ((string?)set["createdByUserId"]).ShouldBe(authorId.ToString());
            ((string?)set["firstApprovedByUserId"]).ShouldBeNull();
            ((string?)set["publishedAt"]).ShouldBeNull();
            created["parameters"]!.AsArray().Select(static row => ((string?)row!["key"], row["value"]!.ToJsonString(), (string?)row["validFrom"], (string?)row["validTo"]))
                .ShouldBe([(WeeklyHours, "40", "2027-01-01", "2028-01-01")]);

            // A draft, and a version approved once or twice, are not in force: only a published one is (RN-222).
            (await LegalValueAsync(hr, "2027-03-01", WeeklyHours)).ShouldBe(("46", "LFT-2026-05"));
            (await PostAsync(first, $"{Sets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.Conflict, "a draft is not published");

            // UX-121: whoever wrote the version never approves it; two other people do.
            var (byAuthor, byAuthorBody) = await PostAsync(author, $"{Sets}/{setId}/approve");
            byAuthor.ShouldBe(HttpStatusCode.Forbidden, byAuthorBody.ToJsonString());
            ((string?)byAuthorBody["code"]).ShouldBe("ConflictOfInterest");

            var (approved, once) = await PostAsync(first, $"{Sets}/{setId}/approve");
            approved.ShouldBe(HttpStatusCode.OK, once.ToJsonString());
            ((string?)once["status"]).ShouldBe("PendingSecondApproval");
            ((string?)once["firstApprovedByUserId"]).ShouldBe(firstId.ToString());
            ((string?)once["secondApprovedByUserId"]).ShouldBeNull();

            var (publishedOnce, publishedOnceBody) = await PostAsync(first, $"{Sets}/{setId}/publish");
            publishedOnce.ShouldBe(HttpStatusCode.Conflict, "one approval is not enough");
            ((string?)publishedOnceBody["code"]).ShouldBe("InvalidStateTransition");

            // RF-PLT-008 CA2: the same person never gives the second approval.
            var (again, againBody) = await PostAsync(first, $"{Sets}/{setId}/approve");
            again.ShouldBe(HttpStatusCode.Forbidden, againBody.ToJsonString());
            ((string?)againBody["code"]).ShouldBe("ConflictOfInterest");
            (await PostAsync(author, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.Forbidden, "the author does not give the second approval either");

            var (approvedTwice, twice) = await PostAsync(second, $"{Sets}/{setId}/approve");
            approvedTwice.ShouldBe(HttpStatusCode.OK, twice.ToJsonString());
            ((string?)twice["status"]).ShouldBe("PendingSecondApproval");
            ((string?)twice["firstApprovedByUserId"]).ShouldBe(firstId.ToString());
            ((string?)twice["secondApprovedByUserId"]).ShouldBe(secondId.ToString());
            (await LegalValueAsync(hr, "2027-03-01", WeeklyHours)).ShouldBe(("46", "LFT-2026-05"), "approved twice is not yet published");

            var (third, thirdBody) = await PostAsync(first, $"{Sets}/{setId}/approve");
            third.ShouldBe(HttpStatusCode.Conflict, "there is no third approval");
            ((string?)thirdBody["code"]).ShouldBe("InvalidStateTransition");

            // The holiday of the version is not a day of rest until it is published (RF-TUR-009 CA1 reads the catalogue).
            (await HolidayKeysAsync(first, 2027)).ShouldNotContain("2027-06-06 holiday.election 15");

            var before = TimeProvider.System.GetUtcNow().AddSeconds(-1);
            var (published, publishedBody) = await PostAsync(first, $"{Sets}/{setId}/publish");
            published.ShouldBe(HttpStatusCode.OK, publishedBody.ToJsonString());
            ((string?)publishedBody["status"]).ShouldBe("Published");
            DateTimeOffset.Parse((string)publishedBody["publishedAt"]!, System.Globalization.CultureInfo.InvariantCulture).ShouldBeGreaterThan(before);

            // In force at once in this instance, without deploying code (RNF-027): the version published last wins on its dates, and only on them.
            (await LegalValueAsync(hr, "2027-03-01", WeeklyHours)).ShouldBe(("40", "LFT-2027-TEST"));
            (await LegalValueAsync(hr, "2026-12-31", WeeklyHours)).ShouldBe(("48", "LFT-2026-05"));
            (await LegalValueAsync(hr, "2028-03-01", WeeklyHours)).ShouldBe(("44", "LFT-2026-05"));
            (await HolidayKeysAsync(first, 2027)).ShouldContain("2027-06-06 holiday.election 15");

            (await PostAsync(second, $"{Sets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.Conflict, "a published version is published once");
            (await PostAsync(second, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.Conflict);

            using var list = await first.GetAsync(Sets, Token);
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await JsonAsync(list))["items"]!.AsArray().Select(static item => ((string?)item!["code"], (string?)item["status"]))
                .ShouldBe([("LFT-2026-05", "Published"), ("LFT-2027-TEST", "Published")]);

            using var detail = await first.GetAsync($"{Sets}/{setId}", Token);
            detail.StatusCode.ShouldBe(HttpStatusCode.OK);
            var detailBody = await JsonAsync(detail);
            ((string?)detailBody["set"]!["status"]).ShouldBe("Published");
            detailBody["holidays"]!.AsArray().Select(static day => $"{day!["date"]} {day["key"]} {day["stateCode"]} {day["isElection"]}")
                .ShouldBe(["2027-06-06 holiday.election 15 true"]);
        }
    }

    [Fact]
    public async Task RN_222_a_published_code_is_never_reused_a_draft_says_one_thing_for_each_day_and_an_abandoned_draft_blocks_no_day()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, platform);
        var (_, admin) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (_, first) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (_, second) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        using (admin)
        using (first)
        using (second)
        {
            // A correction is a new version with another code: the code of the seed, or of any version, is taken.
            var (taken, takenBody) = await CreateAsync(admin, Sets, Draft("LFT-2026-05"));
            taken.ShouldBe(HttpStatusCode.Conflict, takenBody.ToJsonString());
            ((string?)takenBody["code"]).ShouldBe("RegulatoryParameterSetCodeTaken");

            var overlapping = Draft("LFT-2027-OVERLAP");
            overlapping["parameters"]!.AsArray().Add(Parameter(WeeklyHours, 39, "2027-06-01", null));
            overlapping["holidays"]!.AsArray().Add(Holiday("2027-06-06", "holiday.election", "15"));
            overlapping["holidays"]!.AsArray().Add(Holiday("2027-06-07", "holiday.election", "15", isElection: false));
            overlapping["code"] = "lft-2027";
            var (invalid, invalidBody) = await CreateAsync(admin, Sets, overlapping);
            invalid.ShouldBe(HttpStatusCode.BadRequest, invalidBody.ToJsonString());
            ((string?)invalidBody["code"]).ShouldBe("ValidationFailed");
            invalidBody["errors"]!.AsObject().Select(static pair => pair.Key).Order(StringComparer.Ordinal)
                .ShouldBe(["code", "holidays[1]", "holidays[2].stateCode", "parameters[1].validFrom"]);

            var (empty, _) = await CreateAsync(admin, Sets, new JsonObject { ["code"] = "LFT-EMPTY", ["description"] = "Vacía", ["sourceRef"] = "Ninguna" });
            empty.ShouldBe(HttpStatusCode.BadRequest, "a version brings at least one row or day");

            // The days of a local election through their own path: the same draft with the same two approvals.
            var (holidays, holidaysBody) = await CreateAsync(admin, Holidays, new JsonObject
            {
                ["code"] = "ELECCIONES-2027-15",
                ["description"] = "Jornada electoral local 2027 del Estado de México",
                ["sourceRef"] = "Calendario del IEEM 2027",
                ["holidays"] = new JsonArray(Holiday("2027-06-06", "holiday.election", "15")),
            });
            holidays.ShouldBe(HttpStatusCode.Created, holidaysBody.ToJsonString());
            ((string?)holidaysBody["set"]!["status"]).ShouldBe("Draft");
            ((int?)holidaysBody["set"]!["parameterCount"]).ShouldBe(0);

            // MAJOR of #99: the draft above is abandoned (nobody approves it) and blocks nothing. A day is unique inside its version only; across versions
            // the one published last wins for each year, key and state, so a correction brings the same day again, with the new year of the seed too.
            var (again, againBody) = await CreateAsync(admin, Holidays, new JsonObject
            {
                ["code"] = "ELECCIONES-2027-15-B",
                ["description"] = "La misma jornada local, con su fundamento corregido",
                ["sourceRef"] = "Calendario del IEEM 2027, fe de erratas",
                ["holidays"] = new JsonArray(Holiday("2027-06-06", "holiday.election", "15"), Holiday("2027-01-01", "holiday.new_year", null, isElection: false)),
            });
            again.ShouldBe(HttpStatusCode.Created, againBody.ToJsonString());
            var againId = (string)againBody["set"]!["id"]!;
            (await PostAsync(first, $"{Sets}/{againId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(second, $"{Sets}/{againId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(first, $"{Sets}/{againId}/publish")).Status.ShouldBe(HttpStatusCode.OK);

            var days = await HolidayKeysAsync(admin, 2027);
            days.Count(static day => day == "2027-06-06 holiday.election 15").ShouldBe(1, "the abandoned draft is not in force and the published day counts once");
            days.Count(static day => day == "2027-01-01 holiday.new_year").ShouldBe(1);
            using (var abandoned = await admin.GetAsync($"{Sets}/{(string)holidaysBody["set"]!["id"]!}", Token))
            {
                ((string?)(await JsonAsync(abandoned))["set"]!["status"]).ShouldBe("Draft");
            }

            using var missing = await admin.GetAsync($"{Sets}/{Guid.CreateVersion7()}", Token);
            missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await PostAsync(admin, $"{Sets}/{Guid.CreateVersion7()}/approve")).Status.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task SEC_029_support_reads_the_catalogue_and_never_changes_it_and_a_tenant_only_reads_the_values_in_force()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, platform);
        var (_, support) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformSupport);
        var (_, admin) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        using var payroll = await TenantPersonAsync(identity, api, Roles.Payroll);
        using var worker = await TenantPersonAsync(identity, api, Roles.Employee);
        using (admin)
        using (support)
        {
            using (var list = await support.GetAsync(Sets, Token))
            {
                list.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            // 07 §2.3: SUP reads the days of rest of the catalogue (StatutoryHolidays_List; the helper checks the 200).
            (await HolidayKeysAsync(support, 2027)).ShouldContain("2027-01-01 holiday.new_year");

            // 07: PLA creates, approves and publishes; SUP only reads, neither a new version nor its days, nor an approval or publication of a draft of PLA.
            (await CreateAsync(support, Sets, Draft("LFT-SUP"))).Status.ShouldBe(HttpStatusCode.Forbidden, "07: PLA creates and approves, SUP only reads");
            (await CreateAsync(support, Holidays, new JsonObject
            {
                ["code"] = "ELECCIONES-SUP",
                ["description"] = "Días de descanso que soporte no puede crear",
                ["sourceRef"] = "Prueba",
                ["holidays"] = new JsonArray(Holiday("2027-06-06", "holiday.election", "15")),
            })).Status.ShouldBe(HttpStatusCode.Forbidden);
            var (created, createdBody) = await CreateAsync(admin, Sets, Draft("LFT-PLA"));
            created.ShouldBe(HttpStatusCode.Created, createdBody.ToJsonString());
            var setId = (string)createdBody["set"]!["id"]!;
            (await PostAsync(support, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await PostAsync(support, $"{Sets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.Forbidden);
            using (var detail = await support.GetAsync($"{Sets}/{setId}", Token))
            {
                detail.StatusCode.ShouldBe(HttpStatusCode.OK);
                var set = (await JsonAsync(detail))["set"]!;
                ((string?)set["status"]).ShouldBe("Draft", "the refused approval left nothing");
                ((string?)set["firstApprovedByUserId"]).ShouldBeNull();
            }

            // The tenant reads the values in force, with their level and basis, never the versions and their approvals.
            using var page = await payroll.GetAsync($"{LegalParameters}?date=2026-06-15", Token);
            page.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await JsonAsync(page);
            ((string?)body["date"]).ShouldBe("2026-06-15");
            var weekly = body["items"]!.AsArray().Single(static item => (string?)item!["key"] == WeeklyHours)!;
            weekly["value"]!.ToJsonString().ShouldBe("48");
            ((string?)weekly["level"]).ShouldBe("M");
            ((string?)weekly["improvementDirection"]).ShouldBe("Lower");
            ((string?)weekly["legalBasis"]).ShouldBe("LFT 59; T2");
            ((string?)weekly["validTo"]).ShouldBe("2027-01-01");
            body["items"]!.AsArray().Select(static item => (string?)item!["key"]).ShouldBeUnique();

            using (var sets = await payroll.GetAsync(Sets, Token))
            {
                sets.StatusCode.ShouldBe(HttpStatusCode.Forbidden, "the versions are of the platform");
            }

            using (var refused = await worker.GetAsync(LegalParameters, Token))
            {
                refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, "the matrix gives LegalParameter.View to HR, ADM, PAY and AUD");
            }

            using var invalid = await payroll.GetAsync($"{LegalParameters}?date=2026-13-01&key=Weekly", Token);
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await JsonAsync(invalid))["errors"]!.AsObject().Select(static pair => pair.Key).Order(StringComparer.Ordinal).ShouldBe(["date", "key"]);
        }
    }

    [Fact]
    [Trait("TST", "TST-037")]
    public async Task CP_37_an_instrument_of_the_STPS_published_through_the_catalogue_changes_who_must_keep_the_record_without_a_deployment()
    {
        // 03 CP-37 with the fictitious instrument of tests/fixtures/regulatory: micro employers (<= 10) obliged from 2028-01-01 with 60 days of grace,
        // and the position "Vigilante nocturno" exempt with its basis. The rules are read through IRegistrationRules of the running host.
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, platform);
        var (_, author) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (_, first) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var (_, second) = await PlatformPersonAsync(identity, api, platform, Roles.PlatformAdmin);
        var rules = api.Factory.Services.GetRequiredService<IRegistrationRules>();
        var employer = new EmployerRegistrationProfile(ActiveWorkers: 8, CapturedSizeBand: null, ScianCode: null, LaborJurisdiction.Federal);
        var guard = new EmployeeRegistrationProfile(Guid.NewGuid(), Guid.NewGuid(), null, null, [], "Vigilante nocturno");
        var inJanuary = new LocalDate(2028, 1, 15);
        using (author)
        using (first)
        using (second)
        {
            // Before: the seed (01 §5.3), every employer obliged from 2027-01-01 without grace, and nobody exempt.
            var seeded = await rules.GetObligationAsync(employer, inJanuary, Token);
            (seeded.MandatoryFrom, seeded.Phase, seeded.StpsRulesVersion).ShouldBe((new LocalDate(2027, 1, 1), RegistrationPhase.Mandatory, (string?)null));
            (await rules.GetSubjectionAsync(guard, [], inJanuary, Token)).Exempt.ShouldBeFalse();

            // RN-241: an exemption without its legal basis never reaches an approval; the version is rejected when it is created.
            var fixture = JsonNode.Parse(await File.ReadAllTextAsync(FixturePath(), Token))!.AsObject();
            var unfounded = fixture.DeepClone().AsObject();
            unfounded["code"] = "STPS-PRUEBA-SIN-FUNDAMENTO";
            var exemptions = unfounded["parameters"]!.AsArray().Single(static row => (string?)row!["key"] == LegalParameterKeys.RegistrationExemptions)!;
            exemptions["value"]![0]!["legalBasis"] = null;
            var (rejected, rejectedBody) = await CreateAsync(author, Sets, unfounded);
            rejected.ShouldBe(HttpStatusCode.BadRequest, rejectedBody.ToJsonString());
            rejectedBody["errors"]!.AsObject().Select(static pair => pair.Key).ShouldBe(["parameters[2].value"]);

            // The instrument with its two approvals (neither of its author, UX-121) and its publication, through the API: no deployment.
            var (created, createdBody) = await CreateAsync(author, Sets, fixture);
            created.ShouldBe(HttpStatusCode.Created, createdBody.ToJsonString());
            var setId = (string)createdBody["set"]!["id"]!;
            (await PostAsync(first, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(second, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(first, $"{Sets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.OK);

            // RN-240 and RN-243: an employer with 8 workers is micro, obliged from 2028-01-01; its alerts are Info until the end of the grace.
            (await rules.GetObligationAsync(employer, new LocalDate(2027, 12, 31), Token)).Phase.ShouldBe(RegistrationPhase.NotYetMandatory);
            var inGrace = await rules.GetObligationAsync(employer, inJanuary, Token);
            (inGrace.MandatoryFrom, inGrace.GraceEndsOn, inGrace.Phase, inGrace.SizeBand, inGrace.StpsRulesVersion)
                .ShouldBe((new LocalDate(2028, 1, 1), (LocalDate?)new LocalDate(2028, 3, 1), RegistrationPhase.Grace, (string?)"micro", (string?)"DOF-PRUEBA-2027-10-01"));
            inGrace.AlertsAsInfo.ShouldBeTrue();
            var enforced = await rules.GetObligationAsync(employer, new LocalDate(2028, 3, 1), Token);
            enforced.Phase.ShouldBe(RegistrationPhase.Mandatory);
            enforced.AlertsAsInfo.ShouldBeFalse();

            // RN-241: the exempt position is not subject, with the basis for the export; any other position is.
            var exempt = await rules.GetSubjectionAsync(guard, [], inJanuary, Token);
            exempt.SubjectToRegistration.ShouldBeFalse();
            exempt.LegalBases.ShouldBe(["Disposiciones STPS de prueba, art. 7, DOF ficticio del 1-oct-2027"]);
            (await rules.GetSubjectionAsync(guard with { Position = "Cajero" }, [], inJanuary, Token)).SubjectToRegistration.ShouldBeTrue();
        }
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity, PlatformPeople platform) => ApiServer.StartAsync(identity, services =>
    {
        // Over the real loading of the roles (org.RoleAssignment, its cache): the people of the platform get their role on top.
        var real = services.Last(static descriptor => descriptor.ServiceType == typeof(IAssignedRoles)).ImplementationType
            ?? throw new InvalidOperationException("The roles are loaded by a type of the Organization module.");
        services.AddScoped<IAssignedRoles>(provider => new PlatformRoles((IAssignedRoles)ActivatorUtilities.CreateInstance(provider, real), platform));
    });

    private static async Task<(Guid User, HttpClient Client)> PlatformPersonAsync(IdentityServer identity, ApiServer api, PlatformPeople platform, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        platform.Roles[user] = role;
        return (user, api.CreateClient(await TokenAsync(identity, user)));
    }

    private static async Task<HttpClient> TenantPersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, role == Roles.Employee ? "Self" : "Tenant");
        return api.CreateClient(await TokenAsync(identity, user));
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    private static JsonObject Draft(string code) => new()
    {
        ["code"] = code,
        ["description"] = "Reforma de prueba: 40 horas desde 2027",
        ["sourceRef"] = "DOF de prueba",
        ["parameters"] = new JsonArray(Parameter(WeeklyHours, 40, "2027-01-01", "2028-01-01")),
        ["holidays"] = new JsonArray(Holiday("2027-06-06", "holiday.election", "15")),
    };

    private static JsonObject Parameter(string key, int value, string from, string? to) => new()
    {
        ["key"] = key,
        ["value"] = value,
        ["validFrom"] = from,
        ["validTo"] = to,
        ["level"] = "M",
        ["improvementDirection"] = "Lower",
        ["legalBasis"] = "LFT 59; T2",
        ["sourceRef"] = "DOF de prueba",
    };

    private static JsonObject Holiday(string date, string key, string? state, bool isElection = true) => new()
    {
        ["date"] = date,
        ["key"] = key,
        ["stateCode"] = state,
        ["isElection"] = isElection,
        ["legalBasis"] = "LFT 74 IX",
    };

    private static async Task<(HttpStatusCode Status, JsonObject Body)> CreateAsync(HttpClient client, string path, JsonObject draft)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(draft) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, string path)
    {
        using var response = await client.PostAsync(path, content: null, Token);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<(string Value, string Set)> LegalValueAsync(HttpClient client, string date, string key)
    {
        using var response = await client.GetAsync($"{LegalParameters}?date={date}&key={key}", Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await JsonAsync(response);
        ((string?)body["date"]).ShouldBe(date);
        var item = body["items"]!.AsArray().ShouldHaveSingleItem()!;
        return (item["value"]!.ToJsonString(), (string)item["parameterSetCode"]!);
    }

    private static async Task<List<string>> HolidayKeysAsync(HttpClient client, int year)
    {
        using var response = await client.GetAsync($"{Holidays}?year={year}", Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await JsonAsync(response);
        ((int?)body["year"]).ShouldBe(year);
        return [.. body["items"]!.AsArray().Select(static day => $"{day!["date"]} {day["key"]} {day["stateCode"]}".TrimEnd())];
    }

    // The fictitious instrument of CP-37, shared with the unit tests of the Platform module.
    private static string FixturePath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jornada.slnx")))
        {
            root = root.Parent;
        }

        return Path.Combine(root.ShouldNotBeNull().FullName, "tests", "fixtures", "regulatory", "stps-prueba-cp37.json");
    }

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        return text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>The people who hold a role of the platform in these tests (the realm of RF-PLT-006 is not built yet).</summary>
    private sealed class PlatformPeople
    {
        public ConcurrentDictionary<Guid, Role> Roles { get; } = new();
    }

    /// <summary>The real roles of the person in the tenant, plus the role of the platform the test gave them.</summary>
    private sealed class PlatformRoles(IAssignedRoles real, PlatformPeople platform) : IAssignedRoles
    {
        public async ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken)
        {
            var roles = await real.GetAsync(user, cancellationToken).ConfigureAwait(false);
            return platform.Roles.TryGetValue(user.Value, out var role) ? [.. roles, new AssignedRole(role, AssignmentScope.Tenant, null)] : roles;
        }
    }
}
