using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The authority export templates through the API (BLK-F1-029 part 29c-2; RF-AUT-006, RN-242, RN-243): real tokens of Jornada.Identity, the endpoints
/// of the Platform module in Jornada.Api, the trigger of <c>plat.AuthorityExportTemplate</c> and the catalogue Reporting reads
/// (<see cref="IAuthorityExportTemplates"/>). As in <see cref="RegulatoryEndpointsTests"/>, the roles of the platform are given with
/// <see cref="PlatformPeople"/> until its realm arrives.
/// </summary>
public sealed class AuthorityExportTemplateEndpointsTests(SqlServerFixture sql)
{
    private const string Templates = "/api/v1/platform/authority-export-templates";

    private const string Sets = "/api/v1/platform/regulatory-parameter-sets";

    private const string Format = "authority_export_format";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_template_the_platform_publishes_is_the_one_in_force_for_the_tenants_on_its_dates_without_deploying_code()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, author) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, first) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, second) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (author)
        using (first)
        using (second)
        {
            // RF-AUT-006 CA1 with the fictitious "STPS-prueba": a version of the catalogue names it as the official format from 2027 (RN-243)…
            var (setStatus, setBody) = await CreateAsync(author, Sets, FormatSet("STPS-PRUEBA-2027", "STPS-prueba", "2027-01-01"));
            setStatus.ShouldBe(HttpStatusCode.Created, setBody.ToJsonString());
            var setId = (string)setBody["set"]!["id"]!;

            // …and the template comes with it, as a draft that no tenant sees.
            var (created, draft) = await CreateAsync(first, Templates, Template("STPS-prueba", "2027-01-01", null, setId));
            created.ShouldBe(HttpStatusCode.Created, draft.ToJsonString());
            var template = draft["template"]!.AsObject();
            var templateId = (string)template["id"]!;
            ((string?)template["code"]).ShouldBe("STPS-prueba");
            ((int?)template["version"]).ShouldBe(1);
            ((string?)template["status"]).ShouldBe("Draft");
            ((string?)template["validFrom"]).ShouldBe("2027-01-01");
            ((string?)template["validTo"]).ShouldBeNull();
            ((string?)template["parameterSetCode"]).ShouldBe("STPS-PRUEBA-2027");
            JsonNode.DeepEquals(draft["definition"], Definition()).ShouldBeTrue(draft["definition"]!.ToJsonString());
            (await ChoicesAsync(api, new LocalDate(2027, 3, 1))).ShouldBe(["JORNADA-PROPIA v1 in force"]);

            // RN-243: the template takes effect with the two approvals of its version of the catalogue, never before.
            var (early, earlyBody) = await PostAsync(first, $"{Templates}/{templateId}/publish");
            early.ShouldBe(HttpStatusCode.Conflict, earlyBody.ToJsonString());
            ((string?)earlyBody["code"]).ShouldBe("InvalidStateTransition");
            (await PostAsync(first, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(second, $"{Sets}/{setId}/approve")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(first, $"{Sets}/{setId}/publish")).Status.ShouldBe(HttpStatusCode.OK);

            // The catalogue names a template that is not published yet: the own format stays in force, so an export is never refused for want of one.
            (await ChoicesAsync(api, new LocalDate(2027, 3, 1))).ShouldBe(["JORNADA-PROPIA v1 in force"]);

            var (published, publishedBody) = await PostAsync(first, $"{Templates}/{templateId}/publish");
            published.ShouldBe(HttpStatusCode.OK, publishedBody.ToJsonString());
            ((string?)publishedBody["status"]).ShouldBe("Published");

            // In force at once on its dates, with the own format as the earlier option (RN-242, UX-075); before 2027 nothing changes.
            (await ChoicesAsync(api, new LocalDate(2027, 3, 1))).ShouldBe(["STPS-prueba v1 in force", "JORNADA-PROPIA v1"]);
            (await ChoicesAsync(api, new LocalDate(2026, 12, 31))).ShouldBe(["JORNADA-PROPIA v1 in force"]);
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                await using var scope = api.Factory.Services.CreateAsyncScope();
                var found = (await scope.ServiceProvider.GetRequiredService<IAuthorityExportTemplates>().FindAsync(Guid.Parse(templateId), Token)).ShouldNotBeNull();
                found.Definition.Files.Select(static file => (file.Name, file.Columns.Count)).ShouldBe([("jornadas", 2)]);
            }

            (await PostAsync(second, $"{Templates}/{templateId}/publish")).Status.ShouldBe(HttpStatusCode.Conflict, "a published version is published once");

            using var list = await second.GetAsync(Templates, Token);
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await JsonAsync(list))["items"]!.AsArray().Select(static item => $"{item!["code"]} v{item["version"]} {item["status"]} {item["parameterSetCode"]}")
                .ShouldBe(["JORNADA-PROPIA v1 Published LFT-2026-05", "STPS-prueba v1 Published STPS-PRUEBA-2027"]);

            using var detail = await second.GetAsync($"{Templates}/{templateId}", Token);
            detail.StatusCode.ShouldBe(HttpStatusCode.OK);
            var detailBody = await JsonAsync(detail);
            ((string?)detailBody["template"]!["status"]).ShouldBe("Published");
            JsonNode.DeepEquals(detailBody["definition"], Definition()).ShouldBeTrue(detailBody["definition"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task A_definition_is_checked_when_it_is_saved_each_save_is_the_next_version_and_two_versions_of_a_code_never_share_a_day()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, admin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, support) = await platform.PersonAsync(identity, api, Roles.PlatformSupport);
        using var hr = await TenantPersonAsync(identity, api, Roles.TenantAdmin);
        using (admin)
        using (support)
        {
            var seed = await SeedSetIdAsync(admin);

            // UX-121: every problem of the definition with its path, and the other fields with theirs; nothing is saved.
            var wrong = Template("bad code!", "2027-02-30", "2026-01-01", Guid.Empty.ToString());
            wrong["definition"]!["files"]![0]!["columns"]![0]!["field"] = "employee.salary";
            var (invalid, problem) = await CreateAsync(admin, Templates, wrong);
            invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ValidationFailed");
            var errors = problem["errors"]!.AsObject();
            errors.Select(static error => error.Key).ShouldBe(["code", "validFrom", "parameterSetId", "definition"], ignoreOrder: true);
            ((string?)errors["definition"]![0]).ShouldStartWith("files[0].columns[0].field:");

            var (unknownSet, unknownSetBody) = await CreateAsync(admin, Templates, Template("STPS-X", "2027-01-01", null, Guid.NewGuid().ToString()));
            unknownSet.ShouldBe(HttpStatusCode.BadRequest, unknownSetBody.ToJsonString());
            unknownSetBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["parameterSetId"]);

            // Each save of a code is its next version; a version never changes.
            var (one, first) = await CreateAsync(admin, Templates, Template("STPS-X", "2027-01-01", null, seed));
            one.ShouldBe(HttpStatusCode.Created, first.ToJsonString());
            var (two, secondDraft) = await CreateAsync(admin, Templates, Template("STPS-X", "2028-01-01", null, seed));
            two.ShouldBe(HttpStatusCode.Created, secondDraft.ToJsonString());
            var (three, thirdDraft) = await CreateAsync(admin, Templates, Template("STPS-X", "2025-01-01", "2027-01-01", seed));
            three.ShouldBe(HttpStatusCode.Created, thirdDraft.ToJsonString());
            new[] { first, secondDraft, thirdDraft }.Select(static body => (int)body["template"]!["version"]!).ShouldBe([1, 2, 3]);

            // On each day a code has at most one published version: v2 shares every day from 2028 with v1; v3 ends the day v1 starts.
            (await PostAsync(admin, $"{Templates}/{Id(first)}/publish")).Status.ShouldBe(HttpStatusCode.OK);
            var (overlap, overlapBody) = await PostAsync(admin, $"{Templates}/{Id(secondDraft)}/publish");
            overlap.ShouldBe(HttpStatusCode.Conflict, overlapBody.ToJsonString());
            ((string?)overlapBody["detail"]).ShouldBe(
                "Su vigencia se traslapa con la versión 1 publicada de STPS-X: en cada día un código tiene a lo más una versión vigente.");
            (await PostAsync(admin, $"{Templates}/{Id(thirdDraft)}/publish")).Status.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(admin, $"{Templates}/{Guid.NewGuid()}/publish")).Status.ShouldBe(HttpStatusCode.NotFound);

            // PLA writes; SUP only reads; a tenant does not reach the platform (SEC-029).
            using (var read = await support.GetAsync(Templates, Token))
            {
                read.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            (await CreateAsync(support, Templates, Template("STPS-Y", "2027-01-01", null, seed))).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await PostAsync(support, $"{Templates}/{Id(secondDraft)}/publish")).Status.ShouldBe(HttpStatusCode.Forbidden);
            using (var tenant = await hr.GetAsync(Templates, Token))
            {
                tenant.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            }

            (await CreateAsync(hr, Templates, Template("STPS-Y", "2027-01-01", null, seed))).Status.ShouldBe(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Two_drafts_of_a_code_saved_at_once_take_consecutive_versions_and_of_two_overlapping_ones_published_at_once_only_one_passes()
    {
        var platform = new PlatformPeople();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await platform.StartApiAsync(identity);
        var (_, first) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (_, second) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        using (first)
        using (second)
        {
            var seed = await SeedSetIdAsync(first);

            // RN-242: the numbering runs under the lock of the code, so two saves at once never share a version (nor end in a 500 from the unique index).
            var created = await Task.WhenAll(
                CreateAsync(first, Templates, Template("STPS-RACE", "2027-01-01", null, seed)),
                CreateAsync(second, Templates, Template("STPS-RACE", "2027-06-01", null, seed)));
            created.Select(static reply => reply.Status)
                .ShouldBe([HttpStatusCode.Created, HttpStatusCode.Created], string.Join(" ", created.Select(static reply => reply.Body.ToJsonString())));
            created.Select(static reply => (int)reply.Body["template"]!["version"]!).Order().ShouldBe([1, 2]);

            // Both drafts share every day from 2027-06-01; the database has no constraint for it, so only the lock keeps one of the two out.
            var published = await Task.WhenAll(
                PostAsync(first, $"{Templates}/{Id(created[0].Body)}/publish"),
                PostAsync(second, $"{Templates}/{Id(created[1].Body)}/publish"));
            published.Select(static reply => reply.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
            ((string?)published.Single(static reply => reply.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("InvalidStateTransition");

            using var list = await second.GetAsync(Templates, Token);
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await JsonAsync(list))["items"]!.AsArray().Where(static item => (string?)item!["code"] == "STPS-RACE")
                .Select(static item => (string?)item!["status"]).Order(StringComparer.Ordinal).ShouldBe(["Draft", "Published"]);
        }
    }

    private static string Id(JsonObject created) => (string)created["template"]!["id"]!;

    private static async Task<IReadOnlyList<string>> ChoicesAsync(ApiServer api, LocalDate day)
    {
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var choices = await scope.ServiceProvider.GetRequiredService<IAuthorityExportTemplates>().GetChoicesAsync(day, Token);
            return [.. choices.Select(static choice => $"{choice.Code} v{choice.Version}{(choice.InForce ? " in force" : string.Empty)}")];
        }
    }

    private static async Task<string> SeedSetIdAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Sets, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (string)(await JsonAsync(response))["items"]!.AsArray().Single(static item => (string?)item!["code"] == "LFT-2026-05")!["id"]!;
    }

    private static async Task<HttpClient> TenantPersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, role.Code, "Tenant");
        return api.CreateClient(await PlatformPeople.TokenAsync(identity, user));
    }

    private static JsonObject FormatSet(string code, string template, string from) => new()
    {
        ["code"] = code,
        ["description"] = "Formato de la autoridad de prueba",
        ["sourceRef"] = "DOF de prueba",
        ["parameters"] = new JsonArray(new JsonObject
        {
            ["key"] = Format,
            ["value"] = template,
            ["validFrom"] = from,
            ["level"] = "S",
            ["legalBasis"] = "LFT 132 fr. XXXIV",
            ["sourceRef"] = "DOF de prueba",
        }),
        ["holidays"] = new JsonArray(),
    };

    private static JsonObject Template(string code, string from, string? to, string setId) => new()
    {
        ["code"] = code,
        ["validFrom"] = from,
        ["validTo"] = to,
        ["parameterSetId"] = setId,
        ["definition"] = Definition(),
    };

    private static JsonObject Definition() => new()
    {
        ["schema"] = "jornada-export-template/v1",
        ["files"] = new JsonArray(new JsonObject
        {
            ["name"] = "jornadas",
            ["dataset"] = "workdays",
            ["format"] = "csv",
            ["columns"] = new JsonArray(
                new JsonObject { ["field"] = "employee.number", ["header"] = "Número de empleado" },
                new JsonObject { ["field"] = "workday.date", ["header"] = "Fecha", ["format"] = "dd/MM/yyyy" }),
        }),
    };

    private static async Task<(HttpStatusCode Status, JsonObject Body)> CreateAsync(HttpClient client, string path, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, string path)
    {
        using var response = await client.PostAsync(path, content: null, Token);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        return text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject();
    }
}
