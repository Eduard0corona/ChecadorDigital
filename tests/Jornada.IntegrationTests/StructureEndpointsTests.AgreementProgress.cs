using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The progress of the acceptance of the agreement (RF-ADM-013 CA1, RN-168, BLK-F1-020 part 20d-2): the workers in force at the employer of the agreement,
/// within the reach of the caller, each with their standing; the projection follows each publication and retirement through the outbox, keeps a row only for
/// whoever acted, and is of its tenant only.
/// </summary>
public sealed partial class StructureEndpointsAgreementProgressTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_013_CA1_the_progress_shows_the_standing_of_each_worker_of_the_employer_and_follows_each_change_of_the_version_in_force()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (otherSite, _) = await WorkSiteAsync(admin, "CDMX-02", employer);
        var (otherEmployer, otherEmployerSite) = await StructureAsync(admin, "OTR990101AB1", "MTY-01");
        var first = await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var second = await HiredAsync(hr, Worker("E-002", employer, site, email: "dos@example.com"));
        var third = await HiredAsync(hr, Worker("E-003", employer, otherSite, email: "tres@example.com"));
        await HiredAsync(hr, Worker("X-001", otherEmployer, otherEmployerSite, email: "otra@example.com"));

        var (_, agreement, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()));
        var id = (string)agreement["id"]!;
        var progress = $"{Agreements}/{id}/acceptance-progress";
        var (_, afterV1, v1Etag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        var v1 = (string)afterV1["versions"]![0]!["id"]!;

        // Nobody acted yet: every worker of the employer, and only of it, is without agreement with v1 pending; there is no row in the projection.
        var (read, before, _) = await SendAsync(hr, HttpMethod.Get, progress);
        read.ShouldBe(HttpStatusCode.OK, before.ToJsonString());
        ((int)before["versionInForce"]!["versionNumber"]!).ShouldBe(1);
        Totals(before).ShouldBe((3, 3, 0, 0, 0));
        Standings(before).ShouldBe([("E-001", "WithoutAgreement", null, 1), ("E-002", "WithoutAgreement", null, 1), ("E-003", "WithoutAgreement", null, 1)]);
        ((string?)before["items"]![0]!["employeeId"]).ShouldBe(first);
        ((string?)before["items"]![0]!["displayName"]).ShouldNotBeNullOrWhiteSpace();
        await using var worker = WorkerServices(identity.Database);
        await DeliverAllAsync(worker);
        (await StandingRowsAsync(identity.Database)).ShouldBeEmpty("a worker without acts has no row");

        // E-001 accepted v1 (the acceptance itself arrives with part 20f); v2 is substantial, and E-002 declines it before the projection follows.
        await ActAsync(identity.Database, first, v1, "Accepted");
        var (_, _, draftEtag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/versions", DraftEdit(AgreementDrafts.Complete("Cambio sustancial.\n")), ifMatch: v1Etag);
        var (_, afterV2, v2Etag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: draftEtag);
        var v2 = (string)afterV2["versions"]![0]!["id"]!;
        await ActAsync(identity.Database, second, v2, "Declined");
        await DeliverAllAsync(worker);

        var (_, now, _) = await SendAsync(admin, HttpMethod.Get, progress);
        ((int)now["versionInForce"]!["versionNumber"]!).ShouldBe(2);
        Totals(now).ShouldBe((3, 1, 0, 1, 1));
        Standings(now).ShouldBe([("E-001", "PendingReacceptance", 1, 2), ("E-002", "Declined", null, 2), ("E-003", "WithoutAgreement", null, 2)]);
        (await StandingRowsAsync(identity.Database)).Select(static row => (row.Employee, row.Status)).Order().ShouldBe(
            new[] { (first, "PendingReacceptance"), (second, "Declined") }.Order());

        // The filter, the pages and the reach: the totals count every worker within reach, whatever the filter.
        var (_, declined, _) = await SendAsync(auditor, HttpMethod.Get, $"{progress}?status=Declined");
        Standings(declined).ShouldBe([("E-002", "Declined", null, 2)]);
        Totals(declined).ShouldBe((3, 1, 0, 1, 1));
        var (_, page1, _) = await SendAsync(admin, HttpMethod.Get, $"{progress}?limit=2");
        Standings(page1).Select(static item => item.Number).ShouldBe(["E-001", "E-002"]);
        var cursor = (string)page1["nextCursor"]!;
        var (_, page2, _) = await SendAsync(admin, HttpMethod.Get, $"{progress}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        Standings(page2).Select(static item => item.Number).ShouldBe(["E-003"]);
        page2["nextCursor"].ShouldBeNull();
        (await SendAsync(admin, HttpMethod.Get, $"{progress}?status=Declined&cursor={Uri.EscapeDataString(cursor)}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Get, $"{progress}?status=Unknown")).Status.ShouldBe(HttpStatusCode.BadRequest);
        using var siteHr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(otherSite));
        var (_, scoped, _) = await SendAsync(siteHr, HttpMethod.Get, progress);
        Standings(scoped).ShouldBe([("E-003", "WithoutAgreement", null, 2)]);
        ((string?)scoped["items"]![0]!["employeeId"]).ShouldBe(third);
        Totals(scoped).ShouldBe((1, 1, 0, 0, 0));
        (await SendAsync(payroll, HttpMethod.Get, progress)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Retiring the version in force leaves nobody with something pending: who accepted v1 keeps it, and the rest are without agreement.
        await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/retire", ifMatch: v2Etag);
        await DeliverAllAsync(worker);
        var (_, retired, _) = await SendAsync(admin, HttpMethod.Get, progress);
        retired["versionInForce"].ShouldBeNull();
        Totals(retired).ShouldBe((3, 2, 1, 0, 0));
        Standings(retired).ShouldBe([("E-001", "Accepted", 1, null), ("E-002", "WithoutAgreement", null, null), ("E-003", "WithoutAgreement", null, null)]);
        (await PendingAgreementMessagesAsync(identity.Database)).ShouldBe(0, "every change of the version in force was delivered without an error");
        (string Employee, string Status, string? Accepted, string? Pending)[] afterRetirement = [(first, "Accepted", v1, null), (second, "WithoutAgreement", null, null)];
        (await StandingRowsAsync(identity.Database)).ShouldBe(afterRetirement, ignoreOrder: true);

        // The publication of v2 delivered late, after its retirement (05 §9.1: at least once and without a global order), as if its first delivery had
        // not committed (no record in the inbox): the projector runs again and rebuilds the rows as the versions are when it runs, so nobody gets v2
        // pending again.
        await ExecuteAsync(
            identity.Database,
            $"""
            DECLARE @message uniqueidentifier = (
                SELECT MessageId FROM outbox.OutboxMessage WHERE Type = 'AgreementVersionPublishedV1' AND PayloadJson LIKE N'%{Guid.Parse(v2):D}%');
            DELETE FROM outbox.InboxMessage WHERE MessageId = @message;
            UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL WHERE MessageId = @message;
            """);
        (await PendingAgreementMessagesAsync(identity.Database)).ShouldBe(1, "only the publication of v2 is delivered again");
        await DeliverAllAsync(worker);
        (await PendingAgreementMessagesAsync(identity.Database)).ShouldBe(0);
        (await StandingRowsAsync(identity.Database)).ShouldBe(afterRetirement, ignoreOrder: true, customMessage: "a late publication does not undo the retirement");
        var (_, late, _) = await SendAsync(admin, HttpMethod.Get, progress);
        Standings(late).ShouldBe(Standings(retired));

        // An agreement of no one, or of another tenant, is not found.
        (await SendAsync(admin, HttpMethod.Get, $"{Agreements}/{Guid.NewGuid()}/acceptance-progress")).Status.ShouldBe(HttpStatusCode.NotFound);
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        (await SendAsync(otherAdmin, HttpMethod.Get, progress)).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<string> HiredAsync(HttpClient hr, JsonObject worker)
    {
        var (status, body, _) = await SendAsync(hr, HttpMethod.Post, Employees, worker);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return (string)body["id"]!;
    }

    private protected static (int Workers, int WithoutAgreement, int Accepted, int PendingReacceptance, int Declined) Totals(JsonObject progress)
    {
        var totals = progress["totals"]!;
        return ((int)totals["workers"]!, (int)totals["withoutAgreement"]!, (int)totals["accepted"]!, (int)totals["pendingReacceptance"]!, (int)totals["declined"]!);
    }

    private protected static List<(string Number, string Status, int? Accepted, int? Pending)> Standings(JsonObject progress) =>
        [
            .. progress["items"]!.AsArray().Select(static item => (
                (string)item!["employeeNumber"]!, (string)item["status"]!, (int?)item["acceptedVersionNumber"], (int?)item["pendingVersionNumber"])),
        ];

    /// <summary>Every message of the outbox delivered to the consumers of the worker.</summary>
    private protected static async Task DeliverAllAsync(ServiceProvider worker)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }
    }

    /// <summary>An act of a worker on a version, as part 20f will record it (here with plain SQL, by the owner of the database in tenant A).</summary>
    private protected static async Task ActAsync(TestDatabase database, string employee, string version, string action)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO compl.AgreementAcceptance
                (Id, TenantId, EmployeeId, AgreementVersionId, Action, Channel, ContentSha256, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            SELECT NEWID(), v.TenantId, @employee, v.Id, @action, 'Web', v.ContentSha256, 1, SYSUTCDATETIME(), NEWID(), 'User'
            FROM compl.TimeRecordingAgreementVersion AS v WHERE v.Id = @version;
            """;
        command.Parameters.Add(new SqlParameter("@employee", Guid.Parse(employee)));
        command.Parameters.Add(new SqlParameter("@version", Guid.Parse(version)));
        command.Parameters.Add(new SqlParameter("@action", action));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The rows of the projection in tenant A, with the accepted and the pending version of each.</summary>
    private protected static async Task<List<(string Employee, string Status, string? Accepted, string? Pending)>> StandingRowsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployeeId, Status, AcceptedVersionId, PendingVersionId FROM compl.EmployeeAgreementStatus;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, string?, string?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((
                reader.GetGuid(0).ToString("D"),
                reader.GetString(1),
                await reader.IsDBNullAsync(2, Token) ? null : reader.GetGuid(2).ToString("D"),
                await reader.IsDBNullAsync(3, Token) ? null : reader.GetGuid(3).ToString("D")));
        }

        return rows;
    }

    private protected static async Task<int> PendingAgreementMessagesAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM outbox.OutboxMessage
            WHERE Type IN ('AgreementVersionPublishedV1', 'AgreementVersionRetiredV1') AND (ProcessedAtUtc IS NULL OR LastError IS NOT NULL);
            """;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
