using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// A punch is never edited nor deleted (BLK-F1-006 part 6f-4; RF-MAR-017 CA1, 07 §1.3 and §3): <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> on
/// <c>/punches/{punchId}</c> do not exist for any role. They answer 405 <c>PunchEditNotAllowed</c> with <c>Allow: GET</c>, and the attempt stays in the
/// audit log of the tenant.
/// </summary>
public sealed partial class PunchReadTests
{
    [Fact]
    public async Task RF_MAR_017_CA1_no_role_edits_or_deletes_a_punch_the_api_answers_405_and_the_attempt_stays_in_the_audit_log()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (_, worker) = await WorkerAsync(identity, api);
        var recorded = await PostAsync(worker, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)));
        recorded.Status.ShouldBe(HttpStatusCode.Created, recorded.Body.ToJsonString());
        var punchId = (string)recorded.Body["punch"]!["punchId"]!;

        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        using var hr = await PersonAsync(identity, api, "HrGeneralist", "Tenant");
        var (_, before) = await GetAsync(admin, $"/api/v1/punches/{punchId}");

        // The administrator, human resources and the worker of the punch, each with every method; and a punch that does not exist, the same answer.
        var unknown = Guid.CreateVersion7().ToString("D");
        (HttpClient Client, string Method, string Id)[] attempts =
        [
            (admin, "PUT", punchId), (admin, "PATCH", punchId), (admin, "DELETE", punchId),
            (hr, "DELETE", punchId), (worker, "PUT", punchId), (worker, "DELETE", unknown),
        ];
        foreach (var (client, method, id) in attempts)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), new Uri($"/api/v1/punches/{id}", UriKind.Relative));
            if (method != "DELETE")
            {
                request.Content = new StringContent("""{"type":"ClockOut","occurredAt":"2027-01-15T23:00:00.000Z"}""", Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(request, Token);
            var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject();
            response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed, $"{method} {id}: {problem.ToJsonString()}");
            ((string?)problem["code"]).ShouldBe("PunchEditNotAllowed");
            string.Join(',', response.Content.Headers.Allow).ShouldBe("GET", $"{method}: RFC 9110 §15.5.6");
        }

        // Without a session, there is nobody whose attempt to keep: 401, as any other operation of the API.
        using (var anonymous = api.CreateClient())
        using (var response = await anonymous.DeleteAsync(new Uri($"/api/v1/punches/{punchId}", UriKind.Relative), Token))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // The punch is the same, and each attempt is one entry of the audit log with its method, never its body.
        var (_, after) = await GetAsync(admin, $"/api/v1/punches/{punchId}");
        JsonNode.DeepEquals(after, before).ShouldBeTrue(after.ToJsonString());
        var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.Action == "PunchEditAttempted").ToList();
        rows.Select(static row => (row.EntityType, row.EntityId, row.ActorKind, JsonNode.Parse(row.ScopeJson!)!["method"]!.GetValue<string>())).ShouldBe(
            attempts.Select(static attempt => ("Punch", attempt.Id, "User", attempt.Method)));
        rows.ShouldAllBe(static row => row.ChangesJson == null && row.Reason == null);
    }
}
