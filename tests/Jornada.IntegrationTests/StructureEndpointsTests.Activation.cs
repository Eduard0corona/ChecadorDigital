extern alias Identity;

using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Identity::Jornada.Identity.Security;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The start of the redemption of an activation code at the identity host (BLK-F1-009 part 9d-1; RF-ADM-008, 05 §8.4, SEC-027, SEC-004; ADR-IMP-005):
/// the code printed by the API and the employee number open an activation; a printed code asks for a one-time password through a channel that delivers,
/// and every password sent or typed spends one of the 5 attempts of the code; every failure answers the same; the host reads the worker only through its
/// procedure, and only for an open code.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string StartActivation = "/api/activation/start";

    private protected const string VerifyActivationOtp = "/api/activation/verify-otp";

    /// <summary>The letters of an opaque token (a ticket, an antiforgery token): base64url, with no room for a word of its own.</summary>
    private protected const string TokenLetter = @"[\p{L}\p{N}_\-]";
}

public sealed partial class StructureEndpointsActivationTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_008_a_printed_code_with_its_number_starts_the_activation_and_without_a_channel_that_delivers_the_code_is_the_proof()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com", phone: "+525512345678"), "Ana", "Zamora"));
        var (code, number) = await PrintedCodeAsync(hr, ana);
        using var app = ActivationClient(identity, "203.0.113.10");

        // As typed from the paper: in lower case and without the dash. The e-mail and the SMS of the identity host deliver nothing yet, so no password goes
        // out: the code with the number is the proof (05 §8.4, the worker without a phone).
        var (status, started, cacheControl) = await PostActivationAsync(app, StartActivation, new { code = code.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant(), employeeNumber = number });
        status.ShouldBe(HttpStatusCode.OK, started.ToJsonString());
        cacheControl.ShouldBe("no-store");
        ((string?)started["activationId"]).ShouldNotBeNullOrEmpty();
        started["otpChannel"].ShouldBeNull();
        started["otpDestination"].ShouldBeNull();

        // Nothing of the worker travels back, and no attempt was spent.
        started.ToJsonString().ShouldNotContain("example.com");
        ShouldNotName(started.ToJsonString(), "Ana");
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(0);

        // The ticket is a verified one: verify-otp, which takes only a pending ticket, refuses it.
        var (verify, _, _) = await PostActivationAsync(app, VerifyActivationOtp, new { activationId = (string)started["activationId"]!, otp = "000000" });
        verify.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_008_SEC_027_a_printed_code_asks_for_a_one_time_password_and_each_one_sent_or_typed_spends_one_of_its_5_attempts()
    {
        var sms = new CapturingSmsSender();
        var mail = new CapturingEmailSender();
        await using var identity = await IdentityServer.StartAsync(sql, services =>
        {
            services.AddSingleton<ISmsSender>(sms);
            services.AddSingleton<IIdentityEmailSender>(mail);
        });
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com", phone: "+525512345678"), "Ana", "Zamora"));
        var beto = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "beto@example.com"), "Beto", "Arias"));
        var (anaCode, anaNumber) = await PrintedCodeAsync(hr, ana);
        var (betoCode, betoNumber) = await PrintedCodeAsync(hr, beto);
        using var app = ActivationClient(identity, "203.0.113.20");

        // The mobile first: the password goes there, and the answer shows only its last two digits. Sending it spends an attempt.
        var (status, started, _) = await PostActivationAsync(app, StartActivation, new { code = anaCode, employeeNumber = anaNumber });
        status.ShouldBe(HttpStatusCode.OK, started.ToJsonString());
        ((string?)started["otpChannel"]).ShouldBe("Sms");
        ((string?)started["otpDestination"]).ShouldBe("••78");
        var sent = sms.Codes.ShouldHaveSingleItem();
        sent.PhoneNumber.ShouldBe("+525512345678");
        Regex.IsMatch(sent.Code, "^[0-9]{6}$").ShouldBeTrue(sent.Code);
        mail.Codes.ShouldBeEmpty();
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(1);
        var pending = (string)started["activationId"]!;

        // A wrong password is refused and spends an attempt; the right one (as typed, with a space) gives a verified ticket, which verify-otp refuses.
        var wrong = sent.Code == "000000" ? "111111" : "000000";
        (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = pending, otp = wrong })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(2);
        var (verified, proven, _) = await PostActivationAsync(app, VerifyActivationOtp, new { activationId = pending, otp = sent.Code[..3] + " " + sent.Code[3..] });
        verified.ShouldBe(HttpStatusCode.OK, proven.ToJsonString());
        ((string)proven["activationId"]!).ShouldNotBe(pending);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(3);
        (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = (string)proven["activationId"]!, otp = sent.Code })).Status
            .ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(3, "a ticket of another stage is refused before counting");

        // One more password sent reaches the fourth attempt. Another would spend the fifth and leave none to type it, so none is sent; the last one still
        // works once, and from the fifth attempt on the code opens nothing, not even with that right password again.
        var (lastStatus, last, _) = await PostActivationAsync(app, StartActivation, new { code = anaCode, employeeNumber = anaNumber });
        lastStatus.ShouldBe(HttpStatusCode.OK, last.ToJsonString());
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(4);
        (await PostActivationAsync(app, StartActivation, new { code = anaCode, employeeNumber = anaNumber })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        sms.Codes.Count.ShouldBe(2, "no password is sent that could not be typed");
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(4);
        (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = (string)last["activationId"]!, otp = sms.Codes[^1].Code })).Status
            .ShouldBe(HttpStatusCode.OK);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(5);
        (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = (string)last["activationId"]!, otp = sms.Codes[^1].Code })).Status
            .ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PostActivationAsync(app, StartActivation, new { code = anaCode, employeeNumber = anaNumber })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(5);

        // Only an e-mail: the password goes there, and the answer shows its first letter and its domain.
        var (betoStatus, betoStarted, _) = await PostActivationAsync(app, StartActivation, new { code = betoCode, employeeNumber = betoNumber });
        betoStatus.ShouldBe(HttpStatusCode.OK, betoStarted.ToJsonString());
        ((string?)betoStarted["otpChannel"]).ShouldBe("Email");
        ((string?)betoStarted["otpDestination"]).ShouldBe("b•••@example.com");
        mail.Codes.ShouldHaveSingleItem().Email.ShouldBe("beto@example.com");
    }

    [Fact]
    public async Task SEC_027_wrong_passwords_typed_at_the_same_time_never_count_past_the_5_attempts_of_the_code()
    {
        var sms = new CapturingSmsSender();
        await using var identity = await IdentityServer.StartAsync(sql, services => services.AddSingleton<ISmsSender>(sms));
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, phone: "+525512345678"), "Ana", "Zamora"));
        var (code, number) = await PrintedCodeAsync(hr, ana);
        using var app = ActivationClient(identity, "203.0.113.50");
        var (status, started, _) = await PostActivationAsync(app, StartActivation, new { code, employeeNumber = number });
        status.ShouldBe(HttpStatusCode.OK, started.ToJsonString());
        var pending = (string)started["activationId"]!;
        var right = sms.Codes.ShouldHaveSingleItem().Code;
        var wrong = right == "000000" ? "111111" : "000000";

        // Eight wrong passwords at once on a code with 4 attempts left: the conditional UPDATE lets exactly 4 count, and none goes past the fifth.
        var answers = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(async _ => (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = pending, otp = wrong })).Status));
        answers.ShouldAllBe(answer => answer == HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(5);

        // The code is spent: the right password no longer opens it, and it counts nothing more.
        (await PostActivationAsync(app, VerifyActivationOtp, new { activationId = pending, otp = right })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(5);
    }

    [Fact]
    public async Task SEC_027_starts_at_the_same_time_from_many_addresses_never_send_more_passwords_than_the_attempts_of_the_code_leave_to_type()
    {
        var sms = new CapturingSmsSender();
        await using var identity = await IdentityServer.StartAsync(sql, services => services.AddSingleton<ISmsSender>(sms));
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, phone: "+525512345678"), "Ana", "Zamora"));
        var (code, number) = await PrintedCodeAsync(hr, ana);

        // Eight starts at once with the same sheet, each from its own address and so with its own quota of auth-sensitive: the conditional UPDATE lets
        // exactly 4 send a password, which leaves the fifth attempt to type one, and no more SMS go out to the worker.
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            using var app = ActivationClient(identity, $"198.51.100.{10 + index}");
            return (await PostActivationAsync(app, StartActivation, new { code, employeeNumber = number })).Status;
        }));
        answers.Count(static answer => answer == HttpStatusCode.OK).ShouldBe(4);
        answers.Count(static answer => answer == HttpStatusCode.UnprocessableEntity).ShouldBe(4);
        (await ActivationAttemptsAsync(identity.Database, ana)).ShouldBe(4);
        sms.Codes.Count.ShouldBe(4);
    }

    [Fact]
    public async Task RF_ADM_008_a_code_that_came_by_email_proves_that_channel_and_a_mobile_whose_sms_does_not_deliver_gets_the_password_by_email()
    {
        var sms = new CapturingSmsSender { Delivers = false };
        var mail = new CapturingEmailSender();
        await using var identity = await IdentityServer.StartAsync(sql, services =>
        {
            services.AddSingleton<ISmsSender>(sms);
            services.AddSingleton<IIdentityEmailSender>(mail);
        });
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com", phone: "+525512345678"), "Ana", "Zamora"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, email: "carla@example.com"), "Carla", "Mena"));
        var (anaCode, anaNumber) = await PrintedCodeAsync(hr, ana);
        using var app = ActivationClient(identity, "203.0.113.30");

        // The SMS does not deliver: the password of the printed code goes to the e-mail, never to a mobile that would not get it.
        var (status, started, _) = await PostActivationAsync(app, StartActivation, new { code = anaCode, employeeNumber = anaNumber });
        status.ShouldBe(HttpStatusCode.OK, started.ToJsonString());
        ((string?)started["otpChannel"]).ShouldBe("Email");
        sms.Codes.ShouldBeEmpty();
        mail.Codes.ShouldHaveSingleItem().Email.ShouldBe("ana@example.com");

        // A code that arrived by e-mail (the invitation of part 9e: here its row, as the worker will insert it) already proves the e-mail: no password.
        var emailed = ActivationCodes.Generate();
        var hasher = identity.Factory.Services.GetRequiredService<ActivationCodeHasher>();
        await using (var connection = await identity.Database.OpenAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO [identity].ActivationCode (Id, TenantId, EmployeeId, CodeHash, Channel, ExpiresAtUtc, Attempts)
                VALUES (NEWID(), @tenant, @employee, @hash, 'Email', DATEADD(DAY, 7, SYSUTCDATETIME()), 0);
                """;
            command.Parameters.AddWithValue("@tenant", TenantA);
            command.Parameters.AddWithValue("@employee", Guid.Parse(carla));
            command.Parameters.Add("@hash", SqlDbType.Binary, 32).Value = hasher.Hash(emailed, "E-003");
            await command.ExecuteNonQueryAsync(Token);
        }

        var (emailedStatus, emailedStarted, _) = await PostActivationAsync(app, StartActivation, new { code = ActivationCodes.Display(emailed), employeeNumber = "e-003" });
        emailedStatus.ShouldBe(HttpStatusCode.OK, emailedStarted.ToJsonString());
        emailedStarted["otpChannel"].ShouldBeNull();
        mail.Codes.Count.ShouldBe(1, "no password for a code that came by e-mail");
        (await ActivationAttemptsAsync(identity.Database, carla)).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_008_SEC_027_a_wrong_number_or_code_a_revoked_expired_redeemed_or_spent_code_and_a_worker_who_left_get_the_same_answer()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var workers = new Dictionary<string, string>();
        foreach (var (name, number) in new[] { ("ana", "E-001"), ("beto", "E-002"), ("carla", "E-003"), ("dario", "E-004"), ("eva", "E-005"), ("fer", "E-006"), ("gus", "E-007") })
        {
            workers[name] = await WorkerIdAsync(hr, Named(Worker(number, alfa, centro, email: name + "@example.com"), name, "Prueba"));
        }

        var codes = new Dictionary<string, (string Code, string Number)>();
        foreach (var (name, id) in workers)
        {
            codes[name] = await PrintedCodeAsync(hr, id);
        }

        // Beto's code is replaced, Carla's expired, Darío's redeemed and Eva's spent; Fer left the company and Gus now marks only at the kiosk.
        var replaced = codes["beto"];
        codes["beto"] = await PrintedCodeAsync(hr, workers["beto"]);
        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                UPDATE [identity].ActivationCode SET ExpiresAtUtc = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE EmployeeId = '{workers["carla"]}';
                UPDATE [identity].ActivationCode SET RedeemedAtUtc = SYSUTCDATETIME() WHERE EmployeeId = '{workers["dario"]}';
                UPDATE [identity].ActivationCode SET Attempts = 5 WHERE EmployeeId = '{workers["eva"]}';
                """);
        }

        await ExecuteAsync(identity.Database, $"""
            UPDATE org.Employment SET TerminationDate = HireDate, TerminationReasonCode = 'Resignation' WHERE EmployeeId = '{workers["fer"]}';
            UPDATE org.Employee SET UsesKioskOnly = 1, Email = NULL, Phone = NULL WHERE Id = '{workers["gus"]}';
            """);

        using var app = ActivationClient(identity, "203.0.113.40");
        var refused = new List<(string Case, HttpStatusCode Status, JsonObject Body, string? ContentType)>();
        async Task RefuseAsync(string name, string path, object body)
        {
            using var response = await app.PostAsJsonAsync(path, body, Token);
            var text = await response.Content.ReadAsStringAsync(Token);
            refused.Add((name, response.StatusCode, JsonNode.Parse(text)!.AsObject(), response.Content.Headers.ContentType?.MediaType));
        }

        await RefuseAsync("wrong number", StartActivation, new { code = codes["ana"].Code, employeeNumber = "E-002" });
        await RefuseAsync("not a code", StartActivation, new { code = "hola", employeeNumber = "E-001" });
        await RefuseAsync("nothing", StartActivation, new { });
        await RefuseAsync("replaced", StartActivation, new { code = replaced.Code, employeeNumber = replaced.Number });
        await RefuseAsync("expired", StartActivation, new { code = codes["carla"].Code, employeeNumber = codes["carla"].Number });
        await RefuseAsync("redeemed", StartActivation, new { code = codes["dario"].Code, employeeNumber = codes["dario"].Number });
        await RefuseAsync("spent", StartActivation, new { code = codes["eva"].Code, employeeNumber = codes["eva"].Number });
        await RefuseAsync("left", StartActivation, new { code = codes["fer"].Code, employeeNumber = codes["fer"].Number });
        await RefuseAsync("kiosk only", StartActivation, new { code = codes["gus"].Code, employeeNumber = codes["gus"].Number });
        await RefuseAsync("forged ticket", VerifyActivationOtp, new { activationId = "CfDJ8-no-es-un-boleto", otp = "123456" });

        // One answer for all: the same problem, without a word of which part was wrong.
        foreach (var (name, status, body, contentType) in refused)
        {
            status.ShouldBe(HttpStatusCode.UnprocessableEntity, name);
            contentType.ShouldBe("application/problem+json", name);
            ((string?)body["code"]).ShouldBe("ActivationCodeInvalid", name);
            ((string?)body["type"]).ShouldBe("https://errors.jornada.mx/ActivationCodeInvalid", name);
            ((string?)body["title"]).ShouldBe((string?)refused[0].Body["title"], name);
            ((string?)body["detail"]).ShouldBe((string?)refused[0].Body["detail"], name);
        }

        // The refusals spent nothing: Ana's code, with her number, still opens, and so does Beto's new one, from the same address (the quota of
        // auth-sensitive is per IP and code, and each refusal was another code).
        (await PostActivationAsync(app, StartActivation, new { code = codes["ana"].Code, employeeNumber = codes["ana"].Number })).Status.ShouldBe(HttpStatusCode.OK);
        (await PostActivationAsync(app, StartActivation, new { code = codes["beto"].Code, employeeNumber = codes["beto"].Number })).Status.ShouldBe(HttpStatusCode.OK);
        (await ActivationAttemptsAsync(identity.Database, workers["ana"])).ShouldBe(0);
    }

    [Fact]
    public async Task SEC_027_the_activation_takes_10_requests_per_15_minutes_per_IP_and_code_so_workers_behind_one_address_do_not_block_each_other()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        using var first = ActivationClient(identity, "198.51.100.7");
        using var second = ActivationClient(identity, "198.51.100.8");
        var code = new { code = "ABCD-EFGH", employeeNumber = "E-001" };

        for (var attempt = 0; attempt < 10; attempt++)
        {
            (await PostActivationAsync(first, StartActivation, code)).Status.ShouldBe(HttpStatusCode.UnprocessableEntity, $"attempt {attempt + 1}");
        }

        // The eleventh start of that code from that address waits (07 §1.3 and §1.7: 429 RateLimited with Retry-After).
        using (var limited = await first.PostAsJsonAsync(StartActivation, code, Token))
        {
            limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            limited.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1));
            limited.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
            ((string?)JsonNode.Parse(await limited.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
        }

        // Another code from the same address (a coworker behind the same NAT; the same code with another number is another code), the same code from
        // another address, and the other endpoint still answer.
        (await PostActivationAsync(first, StartActivation, new { code = "ABCD-EFGJ", employeeNumber = "E-001" })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PostActivationAsync(first, StartActivation, new { code = "ABCD-EFGH", employeeNumber = "E-002" })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PostActivationAsync(second, StartActivation, code)).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PostActivationAsync(first, VerifyActivationOtp, new { activationId = "x", otp = "123456" })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // What is not a ticket (or not a code) shares one partition per address: ten of them spend it.
        for (var attempt = 1; attempt < 10; attempt++)
        {
            (await PostActivationAsync(first, VerifyActivationOtp, new { activationId = "y" + attempt, otp = "123456" })).Status
                .ShouldBe(HttpStatusCode.UnprocessableEntity, $"attempt {attempt + 1}");
        }

        (await PostActivationAsync(first, VerifyActivationOtp, new { activationId = "z", otp = "123456" })).Status.ShouldBe(HttpStatusCode.TooManyRequests);
        (await PostActivationAsync(second, VerifyActivationOtp, new { activationId = "z", otp = "123456" })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SEC_004_the_identity_host_reads_the_worker_of_an_open_code_through_its_procedure_and_never_org_itself()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com", phone: "+525512345678"), "Ana", "Zamora"));
        await PrintedCodeAsync(hr, ana);
        Guid codeId;
        await using (var owner = await identity.Database.OpenAsync())
        {
            await using var command = owner.CreateCommand();
            command.CommandText = "SELECT Id FROM [identity].ActivationCode WHERE EmployeeId = @employee AND RevokedAtUtc IS NULL;";
            command.Parameters.AddWithValue("@employee", Guid.Parse(ana));
            codeId = (Guid)(await command.ExecuteScalarAsync(Token))!;
        }

        await using var host = new SqlConnection(identity.ConnectionString);
        await host.OpenAsync(Token);

        // The open code gives its worker (name, e-mail, mobile, still employed), and the session keeps no tenant afterwards.
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var contact = (await ContactAsync(host, codeId, now)).ShouldNotBeNull();
        contact.ShouldBe(("Ana Zamora", "ana@example.com", "+525512345678", true));
        await using (var context = host.CreateCommand())
        {
            context.CommandText = "SELECT SESSION_CONTEXT(N'TenantId');";
            (await context.ExecuteScalarAsync(Token)).ShouldBe(DBNull.Value);
        }

        // Once expired, nothing; nor for a code that does not exist.
        (await ContactAsync(host, codeId, now.AddDays(8))).ShouldBeNull();
        (await ContactAsync(host, Guid.NewGuid(), now)).ShouldBeNull();

        // Nor for a revoked or a redeemed code, nor for a worker no longer active (blocked or dissociated). These predicates are the limit of SEC-004,
        // and only this test exercises them: ActivationFlow discards such a code before it calls the procedure. Each one is undone afterwards, and the
        // code gives its worker again (control).
        foreach (var (what, end, undo) in (IEnumerable<(string, string, string)>)[
            ("revoked", $"UPDATE [identity].ActivationCode SET RevokedAtUtc = SYSUTCDATETIME() WHERE Id = '{codeId}';",
                $"UPDATE [identity].ActivationCode SET RevokedAtUtc = NULL WHERE Id = '{codeId}';"),
            ("redeemed", $"UPDATE [identity].ActivationCode SET RedeemedAtUtc = SYSUTCDATETIME() WHERE Id = '{codeId}';",
                $"UPDATE [identity].ActivationCode SET RedeemedAtUtc = NULL WHERE Id = '{codeId}';"),
            ("blocked", $"UPDATE org.Employee SET DataLifecycleState = 'Blocked' WHERE Id = '{ana}';",
                $"UPDATE org.Employee SET DataLifecycleState = 'Active' WHERE Id = '{ana}';"),
            ("dissociated", $"UPDATE org.Employee SET DataLifecycleState = 'Dissociated', DissociatedAtUtc = SYSUTCDATETIME() WHERE Id = '{ana}';",
                $"UPDATE org.Employee SET DataLifecycleState = 'Active', DissociatedAtUtc = NULL WHERE Id = '{ana}';"),
        ])
        {
            await using (var owner = await identity.Database.OpenAsync(TestDatabase.TenantA))
            {
                (await AppendOnlyTests.ExecuteAsync(owner, end)).ShouldBe(1, what);
            }

            (await ContactAsync(host, codeId, now)).ShouldBeNull(what);
            await using (var owner = await identity.Database.OpenAsync(TestDatabase.TenantA))
            {
                (await AppendOnlyTests.ExecuteAsync(owner, undo)).ShouldBe(1, what);
            }

            (await ContactAsync(host, codeId, now)).ShouldNotBeNull("control: " + what);
        }

        // org itself stays closed to the identity host, and the procedure to the API (229: permission denied).
        foreach (var statement in new[] { "SELECT TOP (1) Email FROM org.Employee;", "SELECT TOP (1) EmployeeNumber FROM org.Employment;" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(host, statement))).Number.ShouldBe(229, statement);
        }

        await using var app = new SqlConnection(api.ConnectionString);
        await app.OpenAsync(Token);
        (await Should.ThrowAsync<SqlException>(() => ContactAsync(app, codeId, now))).Number.ShouldBe(229);
    }

    [Fact]
    public async Task SEC_004_outside_development_the_identity_host_without_the_pepper_of_the_activation_codes_refuses_to_start()
    {
        var settings = IdentityServer.OutsideDevelopmentSettings();
        settings["Activation:CodePepper"] = null;
        await using var identity = await IdentityServer.StartAsync(sql, configuration: settings, environment: "Production");

        var failure = Should.Throw<Exception>(() => identity.CreateBrowser());
        failure.ToString().ShouldContain("Activation:CodePepper");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Prints the code of one worker through the API, as human resources do, and returns it with the employee number of the sheet.</summary>
    private protected static async Task<(string Code, string Number)> PrintedCodeAsync(HttpClient hr, string employeeId)
    {
        var (status, body, _) = await PrintAsync(hr, employeeId);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        var sheet = body["items"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        return ((string)sheet["code"]!, (string)sheet["employeeNumber"]!);
    }

    /// <summary>The app as the identity host sees it: no cookies, from its own address (the quota of <c>auth-sensitive</c> is per IP and code).</summary>
    private protected static HttpClient ActivationClient(IdentityServer identity, string ip)
    {
        var client = identity.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false,
        });
        client.DefaultRequestHeaders.Add(IdentityServer.ClientIpHeader, ip);
        return client;
    }

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> PostActivationAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    /// <summary>
    /// The one-time passwords sent and typed for the code of the worker issued last: the one that expires last (every code lives 7 days from its issue),
    /// never by its id, which SQL Server does not order by time (a uniqueidentifier compares its random bytes first).
    /// </summary>
    private protected static async Task<int> ActivationAttemptsAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP (1) Attempts FROM [identity].ActivationCode WHERE EmployeeId = @employee ORDER BY ExpiresAtUtc DESC;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        return Convert.ToInt32(await command.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Runs <c>[identity].ActivationContact</c> on a connection, as the identity host does.</summary>
    private protected static async Task<(string Name, string? Email, string? Phone, bool Employed)?> ContactAsync(SqlConnection connection, Guid codeId, DateTime atUtc)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "[identity].ActivationContact";
        command.CommandType = CommandType.StoredProcedure;
        command.Parameters.AddWithValue("@ActivationCodeId", codeId);
        command.Parameters.Add("@AtUtc", SqlDbType.DateTime2).Value = atUtc;
        await using var reader = await command.ExecuteReaderAsync(Token);
        if (!await reader.ReadAsync(Token))
        {
            return null;
        }

        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3));
    }

    /// <summary>
    /// The name appears nowhere as a word of its own, in any case (as Shouldly's ShouldNotContain, so "ana@example.com" or "ANA" still fail). An opaque token
    /// may carry its letters by chance (the ticket "…Q8ANALaC…" carries "ana"), so a bare search for the letters fails at random; a name the response
    /// shows stands alone, between spaces or marks such as "@", "." or quotes, while a token, far longer than a name, always has more of its letters on one side.
    /// </summary>
    private protected static void ShouldNotName(string text, string name) =>
        Regex.IsMatch(text, $"(?<!{TokenLetter}){Regex.Escape(name)}(?!{TokenLetter})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .ShouldBeFalse($"\"{name}\" appears in: {text}");
}
