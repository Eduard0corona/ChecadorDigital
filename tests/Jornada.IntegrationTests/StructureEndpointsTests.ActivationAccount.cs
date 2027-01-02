extern alias Identity;

using System.Data;
using System.Net;
using System.Text.Json.Nodes;
using Identity::Jornada.Identity.Activation;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages.Account;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The end of the redemption at the identity host (BLK-F1-009 part 9d-3; RF-ADM-008, 05 §8.4 step 3, SEC-023, SEC-004; ADR-IMP-005): the app opens the
/// authorization with the verified ticket as <c>login_hint</c>; the page greets the worker and takes a password; the account, its membership with the worker
/// and the redemption commit together, the redemption publishes <c>MembershipActivatedV1</c>, and the authorization gives the app its code. The identity host
/// writes the outbox only through its procedure, inside the transaction of the account.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string AnaPassword = "una frase larga para Ana 2026";
}

public sealed partial class StructureEndpointsActivationAccountTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_008_the_verified_ticket_opens_the_activation_and_the_password_creates_the_account_its_membership_and_the_redemption_in_one_step()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com", phone: "+525512345678"), "Ana", "Zamora"));
        var ticket = await VerifiedTicketAsync(identity, hr, ana, "203.0.113.50");
        using var browser = identity.CreateBrowser();
        var mobile = IdentityServer.Mobile();

        // The app opens the authorization with the ticket as login_hint: the activation page, with the ticket kept in a cookie and never again in a URL.
        var activate = await ActivationPageAsync(browser, mobile, ticket);
        Uri.UnescapeDataString(activate).ShouldNotContain("login_hint", Case.Sensitive);
        Uri.UnescapeDataString(activate).ShouldNotContain(ticket, Case.Sensitive);
        var (status, html, _) = await IdentityServer.GetPageAsync(browser, activate);
        status.ShouldBe(HttpStatusCode.OK);
        var page = WebUtility.HtmlDecode(html);
        page.ShouldContain("Hola, Ana Zamora.", Case.Sensitive);
        page.ShouldNotContain("ana@example.com");
        page.ShouldNotContain("5512345678");

        // Two passwords that differ, and one too short (SEC-023): no account, and the code stays open.
        using (var mismatch = await IdentityServer.SubmitAsync(browser, activate, Passwords(AnaPassword, AnaPassword + "!")))
        {
            mismatch.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await DecodedAsync(mismatch)).ShouldContain("Las dos contraseñas no coinciden.", Case.Sensitive);
        }

        using (var weak = await IdentityServer.SubmitAsync(browser, activate, Passwords("corta1", "corta1")))
        {
            weak.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await DecodedAsync(weak);
            body.ShouldContain("role=\"alert\"", Case.Sensitive);
            body.ShouldContain("Hola, Ana Zamora.", Case.Sensitive, "the ticket still activates");
        }

        (await AccountAsync(identity.Database, "ana@example.com")).ShouldBeNull();
        (await RedeemedAsync(identity.Database, ana)).ShouldBeFalse();

        // The password: the account and its session, then back to the authorization without the hint, which gives the app its code.
        using var activated = await IdentityServer.SubmitAsync(browser, activate, Passwords(AnaPassword, AnaPassword));
        activated.StatusCode.ShouldBe(HttpStatusCode.Redirect, await activated.Content.ReadAsStringAsync(Token));
        var back = activated.Headers.Location.ShouldNotBeNull().OriginalString;
        back.ShouldStartWith("/connect/authorize?", Case.Sensitive);
        back.ShouldNotContain("login_hint", Case.Sensitive);
        using var authorized = await browser.GetAsync(back, Token);
        authorized.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var callback = authorized.Headers.Location.ShouldNotBeNull();
        callback.GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.MobileRedirectUri.ToString());
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, mobile, QueryHelpers.ParseQuery(callback.Query)["code"].ToString());
        tokens.Error.ShouldBeNull(tokens.ErrorDescription);
        var accessToken = IdentityServer.Read(tokens.AccessToken!);
        accessToken.GetClaim("tenant_id").Value.ShouldBe(TenantA.ToString());
        accessToken.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value).ShouldBe(["pwd"]);

        // The account carries what human resources registered; a printed code without a one-time password proves neither the e-mail nor the mobile.
        var account = (await AccountAsync(identity.Database, "ana@example.com")).ShouldNotBeNull();
        accessToken.Subject.ShouldBe(account.Id.ToString());
        account.ShouldBe((account.Id, "Ana Zamora", "+525512345678", false, false, "Active"));

        // Its membership names the worker of the code, the code is redeemed, and the redemption published MembershipActivatedV1 with ids only.
        await using (var connection = await identity.Database.OpenAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT m.TenantId, m.EmployeeId, m.Status, m.ActivatedAtUtc FROM [identity].TenantMembership AS m WHERE m.UserId = @user;
                SELECT o.TenantId, o.PayloadJson, o.ProcessedAtUtc FROM outbox.OutboxMessage AS o WHERE o.Type = 'MembershipActivatedV1';
                """;
            command.Parameters.AddWithValue("@user", account.Id);
            await using var reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).ShouldBeTrue();
            (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.IsDBNull(3)).ShouldBe((TenantA, Guid.Parse(ana), "Active", false));
            (await reader.ReadAsync(Token)).ShouldBeFalse("one membership");
            (await reader.NextResultAsync(Token)).ShouldBeTrue();
            (await reader.ReadAsync(Token)).ShouldBeTrue();
            reader.GetGuid(0).ShouldBe(TenantA);
            var payload = JsonNode.Parse(reader.GetString(1))!.AsObject();
            payload.Select(static pair => pair.Key).Order(StringComparer.Ordinal).ShouldBe(["employeeId", "userId"]);
            ((string?)payload["userId"]).ShouldBe(account.Id.ToString());
            ((string?)payload["employeeId"]).ShouldBe(ana);
            reader.IsDBNull(2).ShouldBeTrue("the worker has not dispatched it yet");
            (await reader.ReadAsync(Token)).ShouldBeFalse("one message");
        }

        (await RedeemedAsync(identity.Database, ana)).ShouldBeTrue();

        // The ticket is spent: the same hint is only a hint now (the sign-in page), and the code no longer starts an activation.
        using var other = identity.CreateBrowser();
        using var again = await other.GetAsync(IdentityServer.AuthorizeUrl(mobile, new Dictionary<string, string?> { ["login_hint"] = "activation:" + ticket }), Token);
        again.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldContain(SessionPaths.Login + "?", Case.Sensitive);
        var page2 = WebUtility.HtmlDecode((await IdentityServer.GetPageAsync(other, SessionPaths.Activate)).Body);
        page2.ShouldContain(ActivateModel.InvalidMessage, Case.Sensitive);
        ShouldNotName(page2, "Ana");
    }

    [Fact]
    public async Task RF_ADM_008_an_email_that_already_has_an_account_or_a_ticket_that_stopped_working_leave_no_account_and_the_code_open()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Ríos"));
        var mobile = IdentityServer.Mobile();

        // Ana's e-mail already has an account: the page says so, the code stays open, nothing is published.
        var existing = await identity.CreateUserAsync(email: "ana@example.com", password: "otra frase larga de Ana");
        var anaTicket = await VerifiedTicketAsync(identity, hr, ana, "203.0.113.51");
        using (var browser = identity.CreateBrowser())
        {
            var activate = await ActivationPageAsync(browser, mobile, anaTicket);
            using var refused = await IdentityServer.SubmitAsync(browser, activate, Passwords(AnaPassword, AnaPassword));
            refused.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await DecodedAsync(refused)).ShouldContain(ActivateModel.AccountExistsMessage, Case.Sensitive);
        }

        (await AccountAsync(identity.Database, "ana@example.com")).ShouldNotBeNull().Id.ShouldBe(existing);
        (await RedeemedAsync(identity.Database, ana)).ShouldBeFalse();

        // Bruno leaves between the ticket and the password: the generic message, no account, the code open (its worker no longer activates anyway).
        var brunoTicket = await VerifiedTicketAsync(identity, hr, bruno, "203.0.113.52");
        using (var browser = identity.CreateBrowser())
        {
            var activate = await ActivationPageAsync(browser, mobile, brunoTicket);
            var (_, _, formToken) = await IdentityServer.GetPageAsync(browser, activate);
            await ExecuteAsync(identity.Database, $"UPDATE org.Employment SET TerminationDate = HireDate, TerminationReasonCode = 'Resignation' WHERE EmployeeId = '{bruno}';");
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>(Passwords("una frase larga para Bruno", "una frase larga para Bruno"))
            {
                ["__RequestVerificationToken"] = formToken.ShouldNotBeNull(),
            });
            using var refused = await browser.PostAsync(activate, form, Token);
            refused.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await DecodedAsync(refused);
            body.ShouldContain(ActivateModel.InvalidMessage, Case.Sensitive);
            ShouldNotName(body, "Bruno");
        }

        (await AccountAsync(identity.Database, "bruno@example.com")).ShouldBeNull();
        (await RedeemedAsync(identity.Database, bruno)).ShouldBeFalse();
        (await OutboxCountAsync(identity.Database)).ShouldBe(0);

        // A page opened without a ticket, or with one that is not the host's, greets nobody.
        using var stranger = identity.CreateBrowser();
        var (_, empty, token) = await IdentityServer.GetPageAsync(stranger, SessionPaths.Activate);
        WebUtility.HtmlDecode(empty).ShouldContain(ActivateModel.InvalidMessage, Case.Sensitive);
        token.ShouldBeNull("no form without a ticket");
        using var forged = await stranger.GetAsync(IdentityServer.AuthorizeUrl(mobile, new Dictionary<string, string?> { ["login_hint"] = "activation:not-a-ticket" }), Token);
        forged.Headers.Location.ShouldNotBeNull().OriginalString.ShouldContain(SessionPaths.Login + "?", Case.Sensitive);
    }

    [Fact]
    public async Task SEC_004_the_identity_host_publishes_the_activation_only_through_its_procedure_inside_the_transaction_of_the_account()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        await PrintedCodeAsync(hr, ana);
        var codeId = await OpenCodeIdAsync(identity.Database, ana);
        var user = await identity.CreateUserAsync(email: "ana@example.com");
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;

        await using var host = new SqlConnection(identity.ConnectionString);
        await host.OpenAsync(Token);

        // The outbox stays closed to the identity host (229: permission denied); it publishes only through the procedure.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(host, $"""
            INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
            VALUES (NEWID(), '{TenantA}', 'MembershipActivatedV1', N'[]', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
            """))).Number.ShouldBe(229);

        // Outside a transaction the procedure refuses: the redemption and the account go together.
        (await Should.ThrowAsync<SqlException>(() => RedeemAsync(host, null, codeId, user, now))).Message.ShouldContain("transaction", Case.Sensitive);

        // Inside one, it refuses an account without the membership of the worker of the code (not even of another worker), and the code stays open.
        await using (var transaction = (SqlTransaction)await host.BeginTransactionAsync(Token))
        {
            await MembershipAsync(host, transaction, user, Guid.CreateVersion7());
            (await Should.ThrowAsync<SqlException>(() => RedeemAsync(host, transaction, codeId, user, now))).Message.ShouldContain("membership", Case.Sensitive);
        }

        (await RedeemedAsync(identity.Database, ana)).ShouldBeFalse();
        (await OutboxCountAsync(identity.Database)).ShouldBe(0);

        // With it, once: the second redemption of the same code answers false and publishes nothing; a rollback undoes both.
        await using (var transaction = (SqlTransaction)await host.BeginTransactionAsync(Token))
        {
            await MembershipAsync(host, transaction, user, Guid.Parse(ana));
            (await RedeemAsync(host, transaction, codeId, user, now)).ShouldBeTrue();
            (await RedeemAsync(host, transaction, codeId, user, now)).ShouldBeFalse();
            await transaction.RollbackAsync(Token);
        }

        (await RedeemedAsync(identity.Database, ana)).ShouldBeFalse();
        (await OutboxCountAsync(identity.Database)).ShouldBe(0);

        // An expired code is not redeemed; and the API cannot run the procedure.
        await using (var transaction = (SqlTransaction)await host.BeginTransactionAsync(Token))
        {
            await MembershipAsync(host, transaction, user, Guid.Parse(ana));
            (await RedeemAsync(host, transaction, codeId, user, now.AddDays(8))).ShouldBeFalse();
            await transaction.RollbackAsync(Token);
        }

        await using var app = new SqlConnection(api.ConnectionString);
        await app.OpenAsync(Token);
        await using (var transaction = (SqlTransaction)await app.BeginTransactionAsync(Token))
        {
            (await Should.ThrowAsync<SqlException>(() => RedeemAsync(app, transaction, codeId, user, now))).Number.ShouldBe(229);
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Prints the code of the worker and starts its activation as the app does (no channel delivers yet, so the ticket is already verified).</summary>
    private protected static async Task<string> VerifiedTicketAsync(IdentityServer identity, HttpClient hr, string employeeId, string ip)
    {
        var (code, number) = await PrintedCodeAsync(hr, employeeId);
        using var app = ActivationClient(identity, ip);
        var (status, started, _) = await PostActivationAsync(app, StartActivation, new { code, employeeNumber = number });
        status.ShouldBe(HttpStatusCode.OK, started.ToJsonString());
        started["otpChannel"].ShouldBeNull();
        return (string)started["activationId"]!;
    }

    /// <summary>Opens the authorization of the app with the ticket as <c>login_hint</c> and returns the activation page it sends the browser to.</summary>
    private protected static async Task<string> ActivationPageAsync(HttpClient browser, AuthorizationRequest client, string ticket)
    {
        using var response = await browser.GetAsync(
            IdentityServer.AuthorizeUrl(client, new Dictionary<string, string?> { ["login_hint"] = OidcEndpoints.ActivationHintPrefix + ticket }), Token);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(Token));
        response.Headers.GetValues("Set-Cookie").ShouldContain(cookie => cookie.StartsWith(PendingActivation.CookieName + "=", StringComparison.Ordinal));
        var location = response.Headers.Location.ShouldNotBeNull().OriginalString;
        location.ShouldStartWith(SessionPaths.Activate + "?", Case.Sensitive);
        return location;
    }

    private protected static async Task<string> DecodedAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Token));

    private protected static Dictionary<string, string> Passwords(string password, string confirmation) => new()
    {
        ["Input.Password"] = password,
        ["Input.Confirmation"] = confirmation,
    };

    /// <summary>The account with the e-mail: its id, name, mobile, whether the e-mail and the mobile are confirmed, and its status.</summary>
    private protected static async Task<(Guid Id, string DisplayName, string? Phone, bool EmailConfirmed, bool PhoneConfirmed, string Status)?> AccountAsync(
        TestDatabase database, string email)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, DisplayName, PhoneNumber, EmailConfirmed, PhoneNumberConfirmed, Status FROM [identity].[User] WHERE NormalizedEmail = UPPER(@email);
            """;
        command.Parameters.AddWithValue("@email", email);
        await using var reader = await command.ExecuteReaderAsync(Token);
        if (!await reader.ReadAsync(Token))
        {
            return null;
        }

        return (reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4), reader.GetString(5));
    }

    /// <summary>Whether the last code issued to the worker is redeemed.</summary>
    private protected static async Task<bool> RedeemedAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP (1) CASE WHEN RedeemedAtUtc IS NULL THEN 0 ELSE 1 END FROM [identity].ActivationCode WHERE EmployeeId = @employee ORDER BY Id DESC;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    private protected static async Task<Guid> OpenCodeIdAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM [identity].ActivationCode WHERE EmployeeId = @employee AND RevokedAtUtc IS NULL AND RedeemedAtUtc IS NULL;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        return (Guid)(await command.ExecuteScalarAsync(Token))!;
    }

    private protected static async Task<int> OutboxCountAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM outbox.OutboxMessage WHERE Type = 'MembershipActivatedV1';";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>Adds an active membership of the account in tenant A with the worker, in the transaction, as the identity host does before redeeming.</summary>
    private protected static async Task MembershipAsync(SqlConnection connection, SqlTransaction transaction, Guid userId, Guid employeeId)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO [identity].TenantMembership (UserId, TenantId, EmployeeId, Status, ActivatedAtUtc) VALUES (@user, @tenant, @employee, 'Active', SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@user", userId);
        command.Parameters.AddWithValue("@tenant", TenantA);
        command.Parameters.AddWithValue("@employee", employeeId);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>Runs <c>[identity].RedeemActivationCode</c> on a connection, as the identity host does.</summary>
    private protected static async Task<bool> RedeemAsync(SqlConnection connection, SqlTransaction? transaction, Guid codeId, Guid userId, DateTime atUtc)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "[identity].RedeemActivationCode";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.AddWithValue("@ActivationCodeId", codeId);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.Add("@AtUtc", SqlDbType.DateTime2).Value = atUtc;
        command.Parameters.AddWithValue("@MessageId", Guid.CreateVersion7());
        return await command.ExecuteScalarAsync(Token) is true;
    }
}
