using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Workdays;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using OpenIddict.Validation;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// CP-40 with the real modules (BLK-F1-020 part 20h, RN-168, TST-040 in its part of workdays): the administrator publishes the agreement of register and its
/// substantial v2 through the API, the workers answer it in <c>/me/agreement</c>, and the recalculation of the worker reads their acceptances through
/// <c>IComplianceQueries</c> over SQL Server. The worker who accepted v1 and not v2 keeps their workdays tied to v1, with no flag; a worker without an
/// acceptance has <c>NoAgreement</c>; once they accept, <c>AgreementAcceptedV1</c> queues the dates around the acceptance, and the workdays whose first
/// punch is after it take the version accepted (the workday already begun keeps its flag). The flag in the dashboard and in the export is of BLK-F1-030.
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    private const string Agreements = "/api/v1/agreements";

    private const string MyAgreement = "/api/v1/me/agreement";

    [Fact]
    [Trait("TST", "TST-040")]
    public async Task CP_40_the_worker_who_accepted_v1_keeps_it_while_v2_is_pending_and_a_worker_without_an_acceptance_has_NoAgreement_until_they_accept()
    {
        // Week of Monday 8 March 2027 in Mexico City: office 09–18 for Ana and for Bruno, each hired by their own employer.
        var monday = new LocalDate(2027, 3, 8);
        var wednesday = monday.PlusDays(2);
        var thursday = monday.PlusDays(3);
        var clock = new FieldEncryptionTests.MutableClock(At(monday, 8, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            // Compliance takes the hour of the act from the TimeProvider (RN-161): the clock of the test too, so the relation of the worker is in force
            // and each acceptance falls on its day of the week. The bearer tokens, issued at the real hour, are still validated with the real one.
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new ClockTime(clock)));
            services.Configure<OpenIddictValidationOptions>(static options => options.TimeProvider = TimeProvider.System);
        });
        var (ana, anaClient) = await PlacedWorkerAsync(identity, api, NineToSix);
        using var anaApp = anaClient;
        var (bruno, brunoClient) = await PlacedWorkerAsync(identity, api, NineToSix);
        using var brunoApp = brunoClient;
        using var admin = await DayContextTests.AdminAsync(identity, api);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        // Monday 08:00: v1 of the agreement of the employer of Ana is published and she accepts it.
        var (anaAgreement, anaV1, anaEtag) = await PublishAgreementAsync(admin, await EmployerOfAsync(identity.Database, ana));
        (await AnswerPendingAsync(anaApp)).ShouldBe(anaV1);

        // Tuesday 08:00: a substantial v2 for Ana, which she does not accept; v1 for the employer of Bruno, who does not answer it yet.
        clock.Now = At(monday.PlusDays(1), 8, 0);
        var edit = new JsonObject { ["title"] = "Convenio de registro electrónico", ["draftMarkdown"] = AgreementDrafts.Complete("Cambio sustancial.\n") };
        var (_, draftEtag) = await CallAsync(admin, $"{Agreements}/{anaAgreement}/versions", edit, anaEtag);
        var (afterV2, _) = await CallAsync(admin, $"{Agreements}/{anaAgreement}/publish", new JsonObject { ["isSubstantial"] = true }, draftEtag);
        var anaV2 = Guid.Parse((string)afterV2["versions"]![0]!["id"]!);
        anaV2.ShouldNotBe(anaV1);
        var (_, brunoV1, _) = await PublishAgreementAsync(admin, await EmployerOfAsync(identity.Database, bruno));
        var standing = await ReadAsync(anaApp);
        ((string?)standing["status"], (string?)standing["accepted"]!["versionId"], (string?)standing["pending"]!["versionId"])
            .ShouldBe(("PendingReacceptance", anaV1.ToString("D"), anaV2.ToString("D")));

        // Wednesday, both from 09:00 to 18:00; at 19:00 the worker delivers the changes and recalculates the date.
        clock.Now = At(wednesday, 9, 0);
        await PunchAsync(anaApp, clock, "ClockIn");
        await PunchAsync(brunoApp, clock, "ClockIn");
        clock.Now = At(wednesday, 18, 0);
        await PunchAsync(anaApp, clock, "ClockOut");
        await PunchAsync(brunoApp, clock, "ClockOut");
        clock.Now = At(wednesday, 19, 0);
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        (await QueueAsync(worker)).ShouldBeEmpty();

        // CP-40: Ana did not accept v2, so her workday stays tied to v1 (PendingReacceptance does not block the record, D14); Bruno has none.
        var anaWednesday = (await RecordsAsync(worker, ana)).ShouldHaveSingleItem();
        (anaWednesday.WorkdayDate, anaWednesday.AgreementVersionId, anaWednesday.HasNoAgreement).ShouldBe((wednesday.ToDateOnly(), (Guid?)anaV1, false));
        var brunoWednesday = (await RecordsAsync(worker, bruno)).ShouldHaveSingleItem();
        (brunoWednesday.WorkdayDate, brunoWednesday.AgreementVersionId, brunoWednesday.HasNoAgreement).ShouldBe((wednesday.ToDateOnly(), (Guid?)null, true));
        (brunoWednesday.EffectiveMinutes, brunoWednesday.IsIncomplete).ShouldBe((anaWednesday.EffectiveMinutes, false), "the flag blocks nothing (RN-168)");

        // Wednesday 20:00: Bruno accepts. Its event queues the dates around the acceptance (its UTC date, Thursday, and the one before, one more on each
        // side) and asks for the job of the tenant.
        clock.Now = At(wednesday, 20, 0);
        (await AnswerPendingAsync(brunoApp)).ShouldBe(brunoV1);
        var asked = jobs.Enqueued.Count;
        await DeliverAsync(worker, identity.Database);
        jobs.Enqueued.Count.ShouldBe(asked + 1);
        (await QueueAsync(worker)).ShouldBe([
            .. Enumerable.Range(1, 4).Select(day => (bruno, monday.PlusDays(day).ToDateOnly(), AgreementAcceptedConsumer.Reason)),
        ]);

        // His Wednesday began before the acceptance: it keeps NoAgreement, and its row is not written again.
        await RecalculateAsync(worker);
        var stillWithout = (await RecordsAsync(worker, bruno)).ShouldHaveSingleItem();
        (stillWithout.Revision, stillWithout.HasNoAgreement).ShouldBe((brunoWednesday.Revision, true));
        stillWithout.RowVersion.ShouldBe(brunoWednesday.RowVersion, "the row was not written");

        // Thursday from 09:00 to 18:00: his workday takes the version he accepted.
        clock.Now = At(thursday, 9, 0);
        await PunchAsync(brunoApp, clock, "ClockIn");
        clock.Now = At(thursday, 18, 0);
        await PunchAsync(brunoApp, clock, "ClockOut");
        clock.Now = At(thursday, 19, 0);
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var brunoWeek = await RecordsAsync(worker, bruno);
        brunoWeek.Select(static row => (row.WorkdayDate, row.AgreementVersionId, row.HasNoAgreement)).ShouldBe([
            (wednesday.ToDateOnly(), (Guid?)null, true),
            (thursday.ToDateOnly(), (Guid?)brunoV1, false),
        ]);
    }

    /// <summary>The administrator creates the agreement of the employer with every mandatory section and publishes it: its id, its version 1 and its ETag.</summary>
    private static async Task<(Guid Agreement, Guid Version, string Etag)> PublishAgreementAsync(HttpClient admin, Guid employer)
    {
        var draft = new JsonObject { ["employerId"] = employer, ["title"] = "Convenio de registro electrónico", ["draftMarkdown"] = AgreementDrafts.Complete() };
        var (created, etag) = await CallAsync(admin, Agreements, draft, null);
        var agreement = Guid.Parse((string)created["id"]!);
        var (published, publishedEtag) = await CallAsync(admin, $"{Agreements}/{agreement}/publish", new JsonObject { ["isSubstantial"] = true }, etag);
        return (agreement, Guid.Parse((string)published["versions"]![0]!["id"]!), publishedEtag);
    }

    /// <summary>The worker reads their agreement and accepts the version pending with the hash of the text they read; the version accepted.</summary>
    private static async Task<Guid> AnswerPendingAsync(HttpClient worker)
    {
        var pending = (await ReadAsync(worker))["pending"]!;
        var version = (string)pending["versionId"]!;
        var answer = new JsonObject { ["versionId"] = version, ["contentSha256"] = (string)pending["contentSha256"]! };
        var (act, _) = await CallAsync(worker, $"{MyAgreement}/accept", answer, null);
        ((string?)act["action"], (string?)act["versionId"]).ShouldBe(("Accepted", version));
        return Guid.Parse(version);
    }

    private static async Task<JsonObject> ReadAsync(HttpClient worker)
    {
        using var response = await worker.GetAsync(new Uri(MyAgreement, UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>A command of the API with a new <c>Idempotency-Key</c> and, when given, <c>If-Match</c>; its answer (201 or 200) and its ETag.</summary>
    private static async Task<(JsonObject Body, string Etag)> CallAsync(HttpClient client, string path, JsonObject body, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBeOneOf([HttpStatusCode.Created, HttpStatusCode.OK], text);
        return (JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString() ?? "");
    }

    private static async Task<Guid> EmployerOfAsync(TestDatabase database, EmployeeId employee)
    {
        await using var connection = await database.OpenAsync(Tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @employee;";
        command.Parameters.Add(new SqlParameter("@employee", employee.Value));
        return (Guid)(await command.ExecuteScalarAsync(Token))!;
    }
}
