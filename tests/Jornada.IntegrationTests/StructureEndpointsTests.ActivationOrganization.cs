using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What an activation changes in the organization (BLK-F1-009 part 9d-4; RF-ADM-008 CA2, 07 §5.2): the worker delivers <c>MembershipActivatedV1</c>, the
/// invitation becomes <c>Activated</c> at the moment of the redemption, the codes of the worker still open are revoked (part 9c) and the account gets the
/// role <c>Employee</c> over itself, once, with both changes in the audit log.
/// </summary>
public sealed partial class StructureEndpointsActivationOrganizationTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_008_CA2_the_worker_turns_an_activation_into_an_activated_invitation_and_the_role_Employee_once()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Ríos"));
        var (anaUser, anaToken) = await ActivatedAccountAsync(identity, hr, ana, "ana@example.com", "203.0.113.60");
        await PrintedCodeAsync(hr, bruno);

        // Until the worker delivers the message, nothing changed in the organization: Ana's invitation is still sent and she has no role. (Her session is
        // not asked here: the API keeps the roles of a person for up to 60 seconds, and the test would read that copy.)
        (await InvitationOfAsync(hr, ana))["status"]!.GetValue<string>().ShouldBe("Sent");
        (await EmployeeAssignmentsAsync(identity.Database, anaUser)).ShouldBeEmpty();

        await using var worker = WorkerServices(identity.Database);
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        (await dispatcher.DispatchBatchAsync(Token)).ShouldBe(1);

        // The invitation is activated at the moment of the redemption (the RedeemedAtUtc of the code, which the procedure also wrote as the moment of the
        // message), not when the worker delivered it; Bruno's is untouched, and so is his code: the activation revokes only the codes of who activated.
        var anaInvitation = await InvitationOfAsync(hr, ana);
        anaInvitation["status"]!.GetValue<string>().ShouldBe("Activated");
        var redeemed = (await CodesOfAsync(identity.Database, ana)).ShouldHaveSingleItem().RedeemedAtUtc.ShouldNotBeNull();
        anaInvitation["activatedAt"]!.GetValue<string>().ShouldBe(Rfc3339(redeemed));
        (await InvitationOfAsync(hr, bruno))["status"]!.GetValue<string>().ShouldBe("Sent");
        var brunoCode = (await CodesOfAsync(identity.Database, bruno)).ShouldHaveSingleItem();
        brunoCode.RedeemedAtUtc.ShouldBeNull();
        brunoCode.RevokedAtUtc.ShouldBeNull();

        // The role Employee over herself, from today, granted by whoever printed her code; and she now sees it in her session.
        var assignments = await EmployeeAssignmentsAsync(identity.Database, anaUser);
        var assignment = assignments.ShouldHaveSingleItem();
        assignment.Scope.ShouldBe("Self");
        assignment.RevokedAtUtc.ShouldBeNull();
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ToList();
        var sent = audit.Single(row => row.Action == "InvitationSent" && row.EntityId == (string)anaInvitation["id"]!);
        assignment.GrantedBy.ShouldBe(sent.ActorUserId.ShouldNotBeNull());
        using var anaClient = api.CreateClient(anaToken);
        (await SessionRolesAsync(anaClient)).ShouldBe([Roles.Employee.Code]);

        // Both changes are in the audit log, done by the system (the worker), never with a name.
        var activated = audit.Single(row => row.Action == "InvitationActivated");
        activated.EntityId.ShouldBe((string)anaInvitation["id"]!);
        activated.ActorKind.ShouldBe("System");
        var granted = audit.Single(row => row.Action == "RoleGranted" && row.EntityId == assignment.Id.ToString());
        granted.ActorKind.ShouldBe("System");
        ShouldNotName(activated.ChangesJson + granted.ChangesJson, "Ana");

        // A second delivery of the same message (at least once) changes nothing: the inbox skips it.
        await ExecuteAsync(identity.Database, "UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL WHERE Type = 'MembershipActivatedV1';");
        (await dispatcher.DispatchBatchAsync(Token)).ShouldBe(1);
        (await EmployeeAssignmentsAsync(identity.Database, anaUser)).ShouldHaveSingleItem().Id.ShouldBe(assignment.Id);

        // Ana's invitation can no longer be printed again: she already activated.
        var (status, body, _) = await PrintAsync(hr, ana);
        status.ShouldBe(HttpStatusCode.Conflict, body.ToJsonString());
    }

    [Fact]
    public async Task RF_ADM_008_CA2_a_sheet_printed_between_the_redemption_and_its_delivery_is_revoked_when_the_activation_arrives()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        await ActivatedAccountAsync(identity, hr, ana, "ana@example.com", "203.0.113.61");

        // Ana redeemed her code, but the worker has not delivered the activation yet: the invitation still reads "sent", so human resources prints her
        // sheet again. The new code goes on the same invitation, and the redeemed one stays redeemed.
        await PrintedCodeAsync(hr, ana);
        var before = await CodesOfAsync(identity.Database, ana);
        before.Count.ShouldBe(2);
        var first = before.Single(static code => code.RedeemedAtUtc is not null);
        var reprinted = before.Single(static code => code.RedeemedAtUtc is null);
        reprinted.RevokedAtUtc.ShouldBeNull();

        await using var worker = WorkerServices(identity.Database);
        (await worker.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token)).ShouldBe(1);

        // The delivery activates the invitation at the moment of the redemption and revokes the code of the new sheet, which can no longer activate
        // anything; the redeemed code is not revoked.
        var invitation = await InvitationOfAsync(hr, ana);
        invitation["status"]!.GetValue<string>().ShouldBe("Activated");
        invitation["activatedAt"]!.GetValue<string>().ShouldBe(Rfc3339(first.RedeemedAtUtc!.Value));
        var after = await CodesOfAsync(identity.Database, ana);
        after.Single(code => code.Id == first.Id).RevokedAtUtc.ShouldBeNull();
        after.Single(code => code.Id == reprinted.Id).RevokedAtUtc.ShouldNotBeNull();

        // And no other sheet can be printed for her.
        var (status, body, _) = await PrintAsync(hr, ana);
        status.ShouldBe(HttpStatusCode.Conflict, body.ToJsonString());
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The activation codes of the worker as the owner of the database reads them, the oldest first.</summary>
    private protected static async Task<List<(Guid Id, DateTime? RedeemedAtUtc, DateTime? RevokedAtUtc)>> CodesOfAsync(TestDatabase database, string employeeId)
    {
        await using var owner = await database.OpenAsync();
        await using var command = owner.CreateCommand();
        command.CommandText = "SELECT Id, RedeemedAtUtc, RevokedAtUtc FROM [identity].ActivationCode WHERE EmployeeId = @employee ORDER BY ExpiresAtUtc;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(Guid, DateTime?, DateTime?)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2)));
        }

        return rows;
    }

    /// <summary>
    /// Activates the account of the worker as the app does (the printed code, the ticket, the page and its password, the authorization) and returns the
    /// new account and its access token.
    /// </summary>
    private protected static async Task<(Guid User, string AccessToken)> ActivatedAccountAsync(IdentityServer identity, HttpClient hr, string employeeId, string email, string ip)
    {
        var ticket = await VerifiedTicketAsync(identity, hr, employeeId, ip);
        using var browser = identity.CreateBrowser();
        var mobile = IdentityServer.Mobile();
        var activate = await ActivationPageAsync(browser, mobile, ticket);
        using var activated = await IdentityServer.SubmitAsync(browser, activate, Passwords(AnaPassword, AnaPassword));
        activated.StatusCode.ShouldBe(HttpStatusCode.Redirect, await activated.Content.ReadAsStringAsync(Token));
        using var authorized = await browser.GetAsync(activated.Headers.Location.ShouldNotBeNull().OriginalString, Token);
        var callback = authorized.Headers.Location.ShouldNotBeNull();
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, mobile, QueryHelpers.ParseQuery(callback.Query)["code"].ToString());
        tokens.Error.ShouldBeNull(tokens.ErrorDescription);
        return ((await AccountAsync(identity.Database, email)).ShouldNotBeNull().Id, tokens.AccessToken!);
    }

    /// <summary>The services of the worker for the outbox (<c>WorkerHost</c>): the modules that consume, the audit log with the system as its actor, the dispatcher.</summary>
    private protected static ServiceProvider WorkerServices(TestDatabase database) => TestDatabase.BuildServices(database.ConnectionString, services =>
    {
        services.AddJornadaTime();
        services.AddLogging();
        services.AddMetrics();
        services.AddPlatformModule();
        services.AddOrganizationModule();
        services.AddComplianceModule();
        services.AddAuditLogOfTheHost();
        services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        services.AddOutboxDispatcher();
    });

    private protected static async Task<JsonObject> InvitationOfAsync(HttpClient hr, string employeeId)
    {
        var (status, page, _) = await SendAsync(hr, HttpMethod.Get, Invitations);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return page["items"]!.AsArray().Select(static item => item!.AsObject()).Single(view => (string)view["employeeId"]! == employeeId);
    }

    private protected static async Task<List<string>> SessionRolesAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/me/session", Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var session = JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject();
        return [.. session["roles"]!.AsArray().Select(static role => (string)role!)];
    }

    /// <summary>The assignments of the role <c>Employee</c> of the account in tenant A.</summary>
    private protected static async Task<List<(Guid Id, string Scope, Guid GrantedBy, DateTime? RevokedAtUtc)>> EmployeeAssignmentsAsync(TestDatabase database, Guid userId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, ScopeType, GrantedByUserId, RevokedAtUtc FROM org.RoleAssignment WHERE UserId = @user AND Role = 'Employee';";
        command.Parameters.AddWithValue("@user", userId);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(Guid, string, Guid, DateTime?)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3)));
        }

        return rows;
    }
}
