using System.Data;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The in-app center of the person (07 API-Notifications: <c>GET /me/notifications</c>, <c>GET /me/notifications/{id}</c>,
/// <c>POST /me/notifications/{id}/read</c>, <c>POST /me/notifications/read-all</c>; RF-NOT-002, UX-040; BLK-F1-021 part 21c): the notifications whose
/// recipient is the caller in the tenant of the token, delivered and not expired, newest first by pages of a cursor, with their full text built when read
/// from the template of their key; the counter of the unread ones; and the read mark, idempotent, written with the time of the server.
/// </summary>
public sealed class NotificationCenterTests(SqlServerFixture sql)
{
    private const string Center = "/api/v1/me/notifications";

    // 18:00 UTC of Thursday 15 July 2027, the time of the server when the center is first read; the notifications were created minutes before.
    private static readonly Instant Now = Instant.FromUtc(2027, 7, 15, 18, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_center_lists_only_the_own_delivered_notifications_newest_first_by_pages_with_their_full_text_and_counts_the_unread_ones()
    {
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (worker, client) = await PersonAsync(identity, api, Roles.Employee, "Self", TenantA);
        using var workerClient = client;
        var (colleague, colleagueClient) = await PersonAsync(identity, api, Roles.HrGeneralist, "Tenant", TenantA);
        using var hr = colleagueClient;
        var database = identity.Database;

        // Five delivered notifications of the worker, one minute apart, the last two in the same millisecond (the id breaks the tie).
        var proposed = Id(0xa1);
        var missing = Id(0xa2);
        var agreement = Id(0xa3);
        var reviewed = Id(0xa4);
        var tied = Id(0xa5);
        await InsertAsync(database, TenantA, worker, proposed, Minutes(-5), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-07-14"}""");
        await InsertAsync(database, TenantA, worker, missing, Minutes(-4), NotificationCatalog.MissingPunchDetected, """{"tipo_registro":"ClockOut","fecha_jornada":"2027-07-13"}""");
        await InsertAsync(database, TenantA, worker, agreement, Minutes(-3), NotificationCatalog.AgreementPending, "{}");
        await InsertAsync(database, TenantA, worker, reviewed, Minutes(-2), NotificationCatalog.PunchReviewed, "{}");
        await InsertAsync(database, TenantA, worker, tied, Minutes(-2), NotificationCatalog.PunchReviewed, "{}");

        // Not in the center of the worker: one held by the disconnection window until 20:00 (RN-150), one created 91 days ago (expired), one of a colleague,
        // and one of the same person in another tenant (not the tenant of the token).
        var held = Id(0xb1);
        var expired = Id(0xb2);
        var theirs = Id(0xb3);
        var otherTenant = Id(0xb4);
        await InsertAsync(database, TenantA, worker, held, Minutes(-1), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-07-15"}""", deliverAfter: Minutes(120));
        await InsertAsync(database, TenantA, worker, expired, Now.Minus(Duration.FromDays(91)), NotificationCatalog.PunchReviewed, "{}");
        await InsertAsync(database, TenantA, colleague, theirs, Minutes(-1), NotificationCatalog.CorrectionResponded, """{"respuesta":"Rejected","fecha_jornada":"2027-07-14"}""");
        await InsertAsync(database, TenantB, worker, otherTenant, Minutes(-1), NotificationCatalog.PunchReviewed, "{}");

        // The first page, with the count: the newest first, the tie by id, and the cursor of the next one. No cache keeps it (07 §1.10).
        var (status, first, cacheControl) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?limit=2&includeTotal=true");
        status.ShouldBe(HttpStatusCode.OK, first.ToJsonString());
        cacheControl.ShouldBe("no-store");
        Ids(first).ShouldBe([tied, reviewed]);
        ((int?)first["total"]).ShouldBe(5);
        var cursor = (string)first["nextCursor"]!;
        var (_, second, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        Ids(second).ShouldBe([agreement, missing]);
        second["total"].ShouldBeNull("only with includeTotal=true (07 §1.5)");
        var (_, last, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?limit=2&cursor={Uri.EscapeDataString((string)second["nextCursor"]!)}");
        Ids(last).ShouldBe([proposed]);
        last["nextCursor"].ShouldBeNull();

        // Each one with its full text, built from the template of its key and the raw values of its payload.
        JsonNode.DeepEquals(last["items"]![0], new JsonObject
        {
            ["id"] = proposed.ToString(),
            ["eventCode"] = "CorrectionProposed",
            ["title"] = "Corrección por revisar",
            ["body"] = "Hay un cambio propuesto en tu registro del mié 14/07. Revísalo y responde si estás de acuerdo.",
            ["deepLink"] = $"/correcciones/{proposed}",
            ["createdAt"] = "2027-07-15T17:55:00.000Z",
            ["readAt"] = null,
        }).ShouldBeTrue(last["items"]![0]!.ToJsonString());
        ((string?)second["items"]![1]!["body"]).ShouldBe("No registraste tu salida del mar 13/07. Puedes solicitar la corrección desde el detalle.");

        // A cursor is of one filter, and a page has from 1 to 200 notifications (07 §1.5).
        var (wrongFilter, wrongFilterProblem, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?unread=true&limit=2&cursor={Uri.EscapeDataString(cursor)}");
        wrongFilter.ShouldBe(HttpStatusCode.BadRequest, wrongFilterProblem.ToJsonString());
        FieldsOf(wrongFilterProblem).ShouldBe(["cursor"]);
        var (tooMany, tooManyProblem, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?limit=201");
        tooMany.ShouldBe(HttpStatusCode.BadRequest, tooManyProblem.ToJsonString());
        FieldsOf(tooManyProblem).ShouldBe(["limit"]);

        // The colleague sees theirs only.
        var (_, colleagues, _) = await SendAsync(hr, HttpMethod.Get, $"{Center}?includeTotal=true");
        Ids(colleagues).ShouldBe([theirs]);
        ((string?)colleagues["items"]![0]!["body"]).ShouldBe("La persona no aceptó el cambio que propusiste para su registro del mié 14/07.");

        // The detail of one of their own, without marking it read; anything else is not found, whatever the reason (07 §1.3).
        var (detailStatus, detail, detailCache) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}/{proposed}");
        detailStatus.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        detailCache.ShouldBe("no-store");
        JsonNode.DeepEquals(detail, last["items"]![0]).ShouldBeTrue(detail.ToJsonString());
        foreach (var (id, reason) in new[] { (held, "held"), (expired, "expired"), (theirs, "of another person"), (otherTenant, "of another tenant"), (Guid.CreateVersion7(), "that does not exist") })
        {
            var (notFound, problem, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}/{id}");
            notFound.ShouldBe(HttpStatusCode.NotFound, reason);
            ((string?)problem["code"]).ShouldBe("NotFound", reason);
            (await SendAsync(workerClient, HttpMethod.Post, $"{Center}/{id}/read")).Status.ShouldBe(HttpStatusCode.NotFound, reason);
        }

        (await ReadMarkAsync(database, TenantA, held)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantA, expired)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantA, theirs)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantB, otherTenant)).ShouldBe((null, null, null));

        // Opening one marks it read with the time of the server, and only the read mark and the update columns change; marking it again keeps the first time.
        clock.Now = Minutes(1);
        var (read, readView, readCache) = await SendAsync(workerClient, HttpMethod.Post, $"{Center}/{proposed}/read");
        read.ShouldBe(HttpStatusCode.OK, readView.ToJsonString());
        readCache.ShouldBe("no-store");
        ((string?)readView["readAt"]).ShouldBe("2027-07-15T18:01:00.000Z");
        ((string?)readView["body"]).ShouldBe((string?)detail["body"]);
        (await ReadMarkAsync(database, TenantA, proposed)).ShouldBe((Minutes(1).ToDateTimeUtc(), Minutes(1).ToDateTimeUtc(), worker));
        clock.Now = Minutes(2);
        var (again, againView, _) = await SendAsync(workerClient, HttpMethod.Post, $"{Center}/{proposed}/read");
        again.ShouldBe(HttpStatusCode.OK, againView.ToJsonString());
        ((string?)againView["readAt"]).ShouldBe("2027-07-15T18:01:00.000Z");
        (await ReadMarkAsync(database, TenantA, proposed)).ShouldBe((Minutes(1).ToDateTimeUtc(), Minutes(1).ToDateTimeUtc(), worker));
        (await SendAsync(workerClient, HttpMethod.Post, $"{Center}/{missing}/read")).Status.ShouldBe(HttpStatusCode.OK);

        // Three unread: the counter of the bell is the count of the unread ones (RF-NOT-002 CA1); the read ones are their own tab.
        var (_, unread, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?unread=true&includeTotal=true&limit=1");
        ((int?)unread["total"]).ShouldBe(3);
        Ids(unread).ShouldBe([tied]);
        var (_, readOnes, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?unread=false");
        Ids(readOnes).ShouldBe([missing, proposed]);

        // Marking all of them read marks the delivered ones still unread, with the time of the server, and is idempotent; the held one, the colleague's and
        // the other tenant's stay as they were.
        clock.Now = Minutes(3);
        var (allRead, allReadBody, _) = await SendAsync(workerClient, HttpMethod.Post, $"{Center}/read-all");
        allRead.ShouldBe(HttpStatusCode.NoContent, allReadBody.ToJsonString());
        foreach (var id in new[] { agreement, reviewed, tied })
        {
            (await ReadMarkAsync(database, TenantA, id)).ShouldBe((Minutes(3).ToDateTimeUtc(), Minutes(3).ToDateTimeUtc(), worker), id.ToString());
        }

        (await ReadMarkAsync(database, TenantA, proposed)).ShouldBe((Minutes(1).ToDateTimeUtc(), Minutes(1).ToDateTimeUtc(), worker));
        clock.Now = Minutes(4);
        (await SendAsync(workerClient, HttpMethod.Post, $"{Center}/read-all")).Status.ShouldBe(HttpStatusCode.NoContent);
        (await ReadMarkAsync(database, TenantA, tied)).ShouldBe((Minutes(3).ToDateTimeUtc(), Minutes(3).ToDateTimeUtc(), worker));
        (await ReadMarkAsync(database, TenantA, held)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantA, expired)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantA, theirs)).ShouldBe((null, null, null));
        (await ReadMarkAsync(database, TenantB, otherTenant)).ShouldBe((null, null, null));
        var (_, none, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?unread=true&includeTotal=true");
        (Ids(none).Count, (int?)none["total"], (string?)none["nextCursor"]).ShouldBe((0, 0, null));

        // When the window opens the held one is delivered, unread, at the top of the center.
        clock.Now = Minutes(120);
        var (_, delivered, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?unread=true&includeTotal=true");
        Ids(delivered).ShouldBe([held]);
        ((int?)delivered["total"]).ShouldBe(1);
    }

    [Fact]
    public async Task A_notification_whose_text_cannot_be_built_is_still_listed_with_a_generic_text_its_link_and_its_read_mark()
    {
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (worker, client) = await PersonAsync(identity, api, Roles.Employee, "Self", TenantA);
        using var workerClient = client;

        // The code N-1 reads a notification written with the template of a later version (expand/contract, ADR-016): the check of 21b keeps that key out
        // while the code that writes it is the one that reads it, so the test lifts it as the schema of N would.
        await using (var owner = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = owner.CreateCommand();
            command.CommandText = "ALTER TABLE notif.Notification NOCHECK CONSTRAINT CK_Notification_TitleKey;";
            await command.ExecuteNonQueryAsync(Token);
        }

        var later = Id(0xc1);
        var broken = Id(0xc2);
        var fine = Id(0xc3);
        await InsertAsync(identity.Database, TenantA, worker, later, Minutes(-3), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-07-14","hora":"18:00"}""", titleKey: "CorrectionProposed.v2");
        await InsertAsync(identity.Database, TenantA, worker, broken, Minutes(-2), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"jue 15/07"}""");
        await InsertAsync(identity.Database, TenantA, worker, fine, Minutes(-1), NotificationCatalog.CorrectionProposed, """{"fecha_jornada":"2027-07-14"}""");

        var (status, page, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}?includeTotal=true");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        Ids(page).ShouldBe([fine, broken, later]);
        ((int?)page["total"]).ShouldBe(3);
        var items = page["items"]!.AsArray();
        ((string?)items[0]!["body"]).ShouldBe("Hay un cambio propuesto en tu registro del mié 14/07. Revísalo y responde si estás de acuerdo.");

        // A known key with values it cannot read keeps the title of its template; an unknown key gets the generic title. Both keep their link.
        ((string?)items[1]!["title"], (string?)items[1]!["body"], (string?)items[1]!["deepLink"])
            .ShouldBe(("Corrección por revisar", "Ábrela para ver el detalle.", $"/correcciones/{broken}"));
        ((string?)items[2]!["title"], (string?)items[2]!["body"], (string?)items[2]!["deepLink"])
            .ShouldBe(("Tienes una notificación", "Ábrela para ver el detalle.", $"/correcciones/{later}"));
        page.ToJsonString().ShouldNotContain("18:00", Case.Sensitive, "a value of a template this code does not have is never shown");
        page.ToJsonString().ShouldNotContain("jue 15/07", Case.Sensitive, "nor a value its template cannot read");

        // It opens and is marked read like any other.
        var (detail, view, _) = await SendAsync(workerClient, HttpMethod.Get, $"{Center}/{later}");
        detail.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["title"]).ShouldBe("Tienes una notificación");
        var (read, readView, _) = await SendAsync(workerClient, HttpMethod.Post, $"{Center}/{later}/read");
        read.ShouldBe(HttpStatusCode.OK, readView.ToJsonString());
        ((string?)readView["readAt"]).ShouldBe("2027-07-15T18:00:00.000Z");
    }

    [Fact]
    [Trait("SEC", "SEC-003")]
    public async Task SEC_003_a_person_of_two_tenants_sees_and_marks_in_each_only_the_notifications_of_the_tenant_of_the_token()
    {
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TenantA);
        await identity.AddMembershipAsync(person, TenantB);
        await ApiServer.GrantAsync(identity.Database, TenantA, person, Roles.Employee.Code, "Self");
        await ApiServer.GrantAsync(identity.Database, TenantB, person, Roles.Employee.Code, "Self");
        using var inA = api.CreateClient(await TokenAsync(identity, person, TenantA));
        using var inB = api.CreateClient(await TokenAsync(identity, person, TenantB));
        var hereA = Id(0xd1);
        var hereB = Id(0xd2);
        await InsertAsync(identity.Database, TenantA, person, hereA, Minutes(-2), NotificationCatalog.AgreementPending, "{}");
        await InsertAsync(identity.Database, TenantB, person, hereB, Minutes(-1), NotificationCatalog.AgreementPending, "{}");

        var (_, pageA, _) = await SendAsync(inA, HttpMethod.Get, $"{Center}?includeTotal=true");
        Ids(pageA).ShouldBe([hereA]);
        var (_, pageB, _) = await SendAsync(inB, HttpMethod.Get, $"{Center}?includeTotal=true");
        Ids(pageB).ShouldBe([hereB]);
        (await SendAsync(inA, HttpMethod.Get, $"{Center}/{hereB}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(inA, HttpMethod.Post, $"{Center}/{hereB}/read")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Marking all of them read in one tenant leaves the other one as it was.
        (await SendAsync(inA, HttpMethod.Post, $"{Center}/read-all")).Status.ShouldBe(HttpStatusCode.NoContent);
        (await ReadMarkAsync(identity.Database, TenantA, hereA)).ShouldBe((Now.ToDateTimeUtc(), Now.ToDateTimeUtc(), person));
        (await ReadMarkAsync(identity.Database, TenantB, hereB)).ShouldBe((null, null, null));
        var (_, unreadB, _) = await SendAsync(inB, HttpMethod.Get, $"{Center}?unread=true&includeTotal=true");
        ((int?)unreadB["total"]).ShouldBe(1);
    }

    /// <summary>A notification of <paramref name="recipient"/> in <paramref name="tenant"/>, written as the consumers of 21e write it.</summary>
    internal static async Task InsertAsync(
        TestDatabase database,
        Guid tenant,
        Guid recipient,
        Guid id,
        Instant createdAt,
        NotificationEventDefinition definition,
        string payloadJson,
        Instant? deliverAfter = null,
        string? titleKey = null)
    {
        await using var connection = await database.OpenAsync(TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO notif.Notification (Id, TenantId, RecipientUserId, EventCode, IsCritical, TitleKey, PayloadJson, DeepLink, SubjectType, SubjectId,
                DeliverAfterUtc, ReadAtUtc, ExpiresAtUtc, CreatedAtUtc, CreatedByUserId)
            VALUES (@id, @tenant, @recipient, @event, 0, @key, @payload, @link, @subjectType, @subject, @deliverAfter, NULL, DATEADD(DAY, 90, @created), @created, NULL);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@recipient", recipient);
        command.Parameters.AddWithValue("@event", definition.EventCode);
        command.Parameters.AddWithValue("@key", titleKey ?? definition.TitleKey);
        command.Parameters.AddWithValue("@payload", payloadJson);
        command.Parameters.AddWithValue("@link", $"/correcciones/{id}");
        command.Parameters.AddWithValue("@subjectType", NotificationSubjects.Of(definition.Code).ToString());
        command.Parameters.AddWithValue("@subject", Guid.CreateVersion7());
        command.Parameters.Add(new SqlParameter("@created", SqlDbType.DateTime2) { Scale = 3, Value = createdAt.ToDateTimeUtc() });
        command.Parameters.Add(new SqlParameter("@deliverAfter", SqlDbType.DateTime2) { Scale = 3, Value = (deliverAfter ?? createdAt).ToDateTimeUtc() });
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The read mark of a notification and its update columns, as stored.</summary>
    private static async Task<(DateTime? ReadAt, DateTime? UpdatedAt, Guid? UpdatedBy)> ReadMarkAsync(TestDatabase database, Guid tenant, Guid id)
    {
        await using var connection = await database.OpenAsync(TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ReadAtUtc, UpdatedAtUtc, UpdatedByUserId FROM notif.Notification WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue(id.ToString());
        return (
            reader.IsDBNull(0) ? null : DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc),
            reader.IsDBNull(1) ? null : DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc),
            reader.IsDBNull(2) ? null : reader.GetGuid(2));
    }

    /// <summary>A person with the role in the tenant, and a client with their token.</summary>
    private static async Task<(Guid User, HttpClient Client)> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope, Guid tenant)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, tenant);
        await ApiServer.GrantAsync(identity.Database, tenant, user, role.Code, scope);
        return (user, api.CreateClient(await TokenAsync(identity, user, tenant)));
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user, Guid tenant)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenant.ToString() });
        return tokens.AccessToken!;
    }

    /// <summary>Sends a request and returns its status, its body and its <c>Cache-Control</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> SendAsync(HttpClient client, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private static List<Guid> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!))];

    private static List<string> FieldsOf(JsonObject problem) => [.. problem["errors"]!.AsObject().Select(static error => error.Key)];

    private static Instant Minutes(int minutes) => Now.Plus(Duration.FromMinutes(minutes));

    /// <summary>A fixed id whose order is the same in .NET and in SQL Server: they differ only in the last byte, which SQL Server compares first.</summary>
    private static Guid Id(byte last) => Guid.Parse($"0199c000-0000-7000-8000-0000000000{last:x2}");
}
