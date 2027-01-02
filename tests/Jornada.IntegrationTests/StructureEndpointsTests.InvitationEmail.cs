using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Notifications;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Invitations;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The invitation by e-mail (BLK-F1-009 part 9e; RF-ADM-008, 05 §8.4 step 1, D58), over SQL Server, the API, the identity host and the worker with a sender
/// of the test (ACS is never called): human resources ask for it (202, with its <c>Idempotency-Key</c>), the API publishes only ids, the worker issues the
/// code, sends it and forgets it, so it exists in clear only in the e-mail; a resend revokes the code before; and with e-mail off nobody is invited by e-mail.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Resend = "/api/v1/invitations/resend";

    /// <summary>A code as an e-mail or a sheet shows it.</summary>
    private protected static readonly Regex DisplayedCode = new("[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

public sealed partial class StructureEndpointsInvitationEmailTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_008_an_invitation_by_email_carries_its_code_only_in_the_email_and_a_resend_revokes_the_code_before()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var apiLogs = new AnchorWorld.CapturedLogs();
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.AddSingleton<ILoggerProvider>(apiLogs);
            EmailOn(services);
        });
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var hasher = api.Factory.Services.GetRequiredService<ActivationCodeHasher>();

        // Human resources ask; the answer is the workers asked for, never a code, and it is not stored by a browser or a proxy.
        var key = Guid.NewGuid().ToString();
        var asked = await InviteAsync(hr, ana, "Email", key);
        asked.Status.ShouldBe(HttpStatusCode.Accepted, asked.Body.ToJsonString());
        asked.CacheControl.ShouldBe("no-store");
        JsonNode.DeepEquals(asked.Body, new JsonObject { ["channel"] = "Email", ["employeeIds"] = new JsonArray(ana) }).ShouldBeTrue(asked.Body.ToJsonString());
        (await ActivationRowsAsync(identity.Database, ana)).ShouldBeEmpty("the API issues no code: the worker does, when it sends the e-mail");

        // The same key and body replay the answer without asking again; the same key with another body is refused.
        var replay = await InviteAsync(hr, ana, "Email", key);
        replay.Status.ShouldBe(HttpStatusCode.Accepted);
        JsonNode.DeepEquals(replay.Body, asked.Body).ShouldBeTrue(replay.Body.ToJsonString());
        var reused = await InviteAsync(hr, ana, "Sms", key);
        reused.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        ((string?)reused.Body["code"]).ShouldBe("IdempotencyKeyReused");

        // The message carries the worker and who asked: ids only, once.
        var payload = (await RequestedMessagesAsync(identity.Database)).ShouldHaveSingleItem();
        payload.Select(static field => field.Key).ShouldBe(["employeeId", "requestedBy"], ignoreOrder: true);
        ((string)payload["employeeId"]!).ShouldBe(ana);

        // The worker gives the job ids and the instant of the request, in the queue notifications; the job issues the code and the e-mail carries it.
        var sender = new InvitationSender();
        await using var worker = InvitationWorker(identity, sender, out var jobs);
        await worker.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        var job = jobs.Created.ShouldHaveSingleItem();
        (job.Job.Type, job.Job.Method.Name, job.Job.Queue, job.State.Name).ShouldBe((typeof(SendInvitationEmailJob), "RunAsync", "notifications", "Enqueued"));
        job.Job.Args.Take(4).Select(static argument => argument.GetType()).ShouldBe([typeof(TenantId), typeof(Guid), typeof(Guid), typeof(DateTime)]);
        await RunInvitationJobAsync(worker, job.Job);
        var email = sender.Sent.ShouldHaveSingleItem();
        email.To.Value.ShouldBe("ana@example.com");
        email.Subject.ShouldBe("Activa tu cuenta de Jornada");
        var display = DisplayedCode.Match(email.PlainText).Value;
        ActivationCodes.TryNormalize(display, out var code).ShouldBeTrue(email.PlainText);
        ShouldNotName(email.PlainText, "Ana");
        email.PlainText.ShouldNotContain("E-001");

        // The table keeps the HMAC of the code with the number, of the channel Email; the invitation follows it, by e-mail, sent.
        var open = (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem();
        open.CodeHash.ShouldBe(hasher.Hash(code!, "E-001"));
        open.Channel.ShouldBe("Email");
        open.RevokedAtUtc.ShouldBeNull();
        var invitation = await InvitationOfAsync(hr, ana);
        ((string?)invitation["channel"]).ShouldBe("Email");
        ((string?)invitation["status"]).ShouldBe("Sent");
        ((int)invitation["reminderCount"]!).ShouldBe(0);
        invitation.ContainsKey("code").ShouldBeFalse();
        Rfc3339(open.ExpiresAtUtc).ShouldBe((string)invitation["expiresAt"]!);

        // The audit log: the request by human resources over the worker, and the sending by the system over the invitation; no code in either.
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).ToList();
        var request = audit.Single(static row => row.Action == "InvitationRequested");
        (request.EntityType, request.EntityId, request.ActorRole).ShouldBe(("Employee", ana, "HrGeneralist"));
        var sent = audit.Single(static row => row.Action == "InvitationSent");
        (sent.EntityId, sent.ActorKind).ShouldBe(((string)invitation["id"]!, "System"));

        // The code with its number opens the activation at the identity host, and no one-time password is asked: the e-mail was the proof.
        using var app = ActivationClient(identity, "203.0.113.90");
        var (started, startedBody, _) = await PostActivationAsync(app, StartActivation, new { code = display, employeeNumber = "E-001" });
        started.ShouldBe(HttpStatusCode.OK, startedBody.ToJsonString());
        startedBody["otpChannel"].ShouldBeNull();

        // A resend within 15 minutes of the e-mail is refused, and asks for nothing.
        var invitationId = (string)invitation["id"]!;
        var (early, earlyProblem, _) = await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(invitationId));
        early.ShouldBe(HttpStatusCode.UnprocessableEntity, earlyProblem.ToJsonString());
        ((string?)earlyProblem["code"]).ShouldBe("InvitationSentRecently");
        ((string?)earlyProblem["employeeId"]).ShouldBe(ana);
        (await RequestedMessagesAsync(identity.Database)).Count.ShouldBe(1);

        // Later it goes: a new code by e-mail, the one before revoked (it no longer opens anything), one more reminder of the same invitation.
        await ExecuteAsync(identity.Database, $"UPDATE org.Invitation SET SentAtUtc = DATEADD(MINUTE, -20, SentAtUtc) WHERE EmployeeId = '{ana}';");
        var (resent, resentBody, _) = await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(invitationId));
        resent.ShouldBe(HttpStatusCode.Accepted, resentBody.ToJsonString());
        await worker.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        jobs.Created.Count.ShouldBe(2);
        await RunInvitationJobAsync(worker, jobs.Created[1].Job);
        sender.Sent.Count.ShouldBe(2);
        var secondDisplay = DisplayedCode.Match(sender.Sent[1].PlainText).Value;
        ActivationCodes.TryNormalize(secondDisplay, out var second).ShouldBeTrue();
        second.ShouldNotBe(code);
        var rows = await ActivationRowsAsync(identity.Database, ana);
        rows.Count.ShouldBe(2);
        rows.Single(static row => row.RevokedAtUtc is null).CodeHash.ShouldBe(hasher.Hash(second!, "E-001"));
        rows.Single(static row => row.RevokedAtUtc is not null).CodeHash.ShouldBe(hasher.Hash(code!, "E-001"));
        var again = await InvitationOfAsync(hr, ana);
        ((string)again["id"]!).ShouldBe(invitationId);
        ((int)again["reminderCount"]!).ShouldBe(1);
        (await PostActivationAsync(app, StartActivation, new { code = display, employeeNumber = "E-001" })).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await PostActivationAsync(app, StartActivation, new { code = secondDisplay, employeeNumber = "E-001" })).Status.ShouldBe(HttpStatusCode.OK);

        // Neither code is anywhere but in its e-mail: not in a column of the database (the outbox, the stored answers and the audit log included), not in
        // the arguments of a job, not in what the API or the worker logged.
        string[] secrets = [code!, display, second!, secondDisplay];
        (await TablesHoldingAsync(identity.Database, secrets)).ShouldBeEmpty();
        var arguments = string.Join(" ", jobs.Created.SelectMany(static created => created.Job.Args).Select(static argument => $"{argument}"));
        var logged = string.Join("\n", apiLogs.Snapshot().Select(static log => log.Message)) + "\n" + WorkerLogged(worker);
        foreach (var secret in secrets)
        {
            arguments.ShouldNotContain(secret, Case.Insensitive);
            logged.ShouldNotContain(secret, Case.Insensitive);
        }

        logged.ShouldContain("Invitation by e-mail: Sent.");
        logged.ShouldNotContain("ana@example.com", Case.Insensitive);
    }

    [Fact]
    public async Task RF_ADM_008_two_requests_before_the_worker_send_one_email_and_a_print_after_a_request_stands()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, EmailOn);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Arias"));

        // Two requests for Ana (two keys) before the worker runs: the first job sends, the second finds a sending after its request and sends nothing.
        (await InviteAsync(hr, ana, "Email")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await InviteAsync(hr, ana, "Email")).Status.ShouldBe(HttpStatusCode.Accepted);

        // Bruno is asked for by e-mail and then printed before the worker runs: the sheet stands, the e-mail is not sent.
        (await InviteAsync(hr, bruno, "Email")).Status.ShouldBe(HttpStatusCode.Accepted);
        var (sheet, _) = await PrintedCodeAsync(hr, bruno);

        var sender = new InvitationSender();
        await using var worker = InvitationWorker(identity, sender, out var jobs);
        await worker.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        jobs.Created.Count.ShouldBe(3);
        foreach (var (job, _) in jobs.Created)
        {
            await RunInvitationJobAsync(worker, job);
        }

        sender.Sent.Select(static email => email.To.Value).ShouldBe(["ana@example.com"]);
        (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem().Channel.ShouldBe("Email");
        var brunoCode = (await ActivationRowsAsync(identity.Database, bruno)).ShouldHaveSingleItem();
        brunoCode.Channel.ShouldBe("Printed");
        brunoCode.RevokedAtUtc.ShouldBeNull("the printed sheet still works");
        ((string?)(await InvitationOfAsync(hr, bruno))["channel"]).ShouldBe("Printed");
        ActivationCodes.TryNormalize(sheet, out _).ShouldBeTrue();
        var outcomes = WorkerLogged(worker);
        Regex.Count(outcomes, "Invitation by e-mail: Sent\\.").ShouldBe(1);
        Regex.Count(outcomes, "Invitation by e-mail: Superseded\\.").ShouldBe(2);

        // A printed invitation is not resent by e-mail: it is printed again, or the worker is invited by e-mail.
        var printed = (string)(await InvitationOfAsync(hr, bruno))["id"]!;
        var (notByEmail, problem, _) = await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(printed));
        notByEmail.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["reason"]).ShouldBe("InvitationNotByEmail");
        ((string?)problem["invitationId"]).ShouldBe(printed);
        (await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(Guid.NewGuid().ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);

        // An invitation by e-mail that is no longer open is not resent either, with its own reason: a revoked one, and one whose account was activated
        // (its row as the redemption leaves it). Both still say Email, so only the order of the checks tells the reasons apart. Nothing more is asked.
        var byEmail = (string)(await InvitationOfAsync(hr, ana))["id"]!;
        var asked = (await RequestedMessagesAsync(identity.Database)).Count;
        foreach (var (row, reason) in new[]
                 {
                     ("Status = 'Revoked'", "InvitationRevoked"),
                     ("Status = 'Activated', ActivatedAtUtc = SYSUTCDATETIME()", "AccountActivated"),
                 })
        {
            await ExecuteAsync(identity.Database, $"UPDATE org.Invitation SET {row} WHERE Id = '{byEmail}';");
            var (closed, closedProblem, _) = await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(byEmail));
            closed.ShouldBe(HttpStatusCode.Conflict, closedProblem.ToJsonString());
            ((string?)closedProblem["code"]).ShouldBe("InvalidStateTransition");
            ((string?)closedProblem["reason"]).ShouldBe(reason);
            ((string?)closedProblem["invitationId"]).ShouldBe(byEmail);
        }

        (await RequestedMessagesAsync(identity.Database)).Count.ShouldBe(asked);
    }

    [Fact]
    public async Task RF_ADM_008_an_email_refused_or_not_taken_by_the_provider_leaves_the_invitation_and_its_codes_as_they_were()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, EmailOn);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        await PrintedCodeAsync(hr, ana);
        var before = (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem();
        (await InviteAsync(hr, ana, "Email")).Status.ShouldBe(HttpStatusCode.Accepted);

        // Throttled: the command rolls back (the printed code is not revoked, no code is kept) and Hangfire retries the job.
        var outcome = EmailOutcome.Throttled;
        var sender = new InvitationSender(_ => new EmailReceipt(outcome, ProviderMessageId: null));
        await using var worker = InvitationWorker(identity, sender, out var jobs);
        await worker.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Token);
        var job = jobs.Created.ShouldHaveSingleItem().Job;
        await Should.ThrowAsync<InvitationEmailNotSentException>(() => RunInvitationJobAsync(worker, job));
        var rows = (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem("the code of the attempt rolled back");
        rows.CodeHash.ShouldBe(before.CodeHash);
        rows.RevokedAtUtc.ShouldBeNull();
        ((string?)(await InvitationOfAsync(hr, ana))["channel"]).ShouldBe("Printed");

        // Refused: the same, and it is not retried.
        outcome = EmailOutcome.Rejected;
        await RunInvitationJobAsync(worker, job);
        (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem().RevokedAtUtc.ShouldBeNull();
        WorkerLogged(worker).ShouldContain("Invitation by e-mail refused by the provider of e-mail: not retried, the invitation is unchanged.");

        // Taken at last: the printed code is revoked and the e-mail one stands.
        outcome = EmailOutcome.Accepted;
        await RunInvitationJobAsync(worker, job);
        var after = await ActivationRowsAsync(identity.Database, ana);
        after.Count.ShouldBe(2);
        after.Single(static row => row.RevokedAtUtc is null).Channel.ShouldBe("Email");
        sender.Sent.Count.ShouldBe(3);
        sender.Sent.Select(static email => email.OperationId).Distinct().Count().ShouldBe(3, "each attempt issues its own code");
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static row => row.Action == "InvitationSent").ShouldBe(2, "the print and the e-mail");
    }

    [Fact]
    public async Task RF_ADM_008_SEC_029_inviting_by_email_needs_Organization_Manage_stays_in_the_scope_and_tenant_and_asks_for_workers_who_can_receive_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, EmailOn);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", employer);
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", employer);
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", employer, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", employer, norte, email: "bruno@example.com"), "Bruno", "Arias"));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        await PrintedCodeAsync(hr, ana);
        var anaInvitation = (string)(await InvitationOfAsync(hr, ana))["id"]!;

        // Without Organization.Manage (07: HR, ADM) neither action answers: an auditor, payroll, the direct manager, the worker themself.
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var manager = await LinkedPersonAsync(identity, api, ana);
        using var self = await LinkedPersonAsync(identity, api, bruno, Roles.Employee);
        foreach (var (name, other) in new[] { ("auditor", auditor), ("payroll", payroll), ("manager", manager), ("self", self) })
        {
            (await InviteAsync(other, bruno, "Email")).Status.ShouldBe(HttpStatusCode.Forbidden, name);
            (await SendAsync(other, HttpMethod.Post, Resend, ResendDraft(anaInvitation))).Status.ShouldBe(HttpStatusCode.Forbidden, name);
        }

        // Human resources of a work site invite the workers of their site only.
        using var hrNorte = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(norte));
        (await InviteAsync(hrNorte, ana, "Email")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hrNorte, HttpMethod.Post, Resend, ResendDraft(anaInvitation))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Another tenant does not see the worker nor the invitation (RLS): 404, never 403.
        using var otherHr = await PersonInAsync(identity, api, Roles.HrGeneralist, TestDatabase.TenantB.Value);
        (await InviteAsync(otherHr, ana, "Email")).Status.ShouldBe(HttpStatusCode.NotFound);
        var (elsewhere, elsewhereProblem, _) = await SendAsync(otherHr, HttpMethod.Post, Resend, ResendDraft(anaInvitation));
        elsewhere.ShouldBe(HttpStatusCode.NotFound, elsewhereProblem.ToJsonString());
        ((string?)elsewhereProblem["invitationId"]).ShouldBe(anaInvitation);
        (await RequestedMessagesAsync(identity.Database)).ShouldBeEmpty("a refused request asks the worker for nothing");

        // Who cannot receive it: the kiosk only (422), without e-mail (422), with a termination (409); an SMS is not offered yet (422) and a printed code
        // has its own action (400). The problems name the worker by id only.
        var kiosk = await WorkerIdAsync(hr, Named(Worker("E-003", employer, centro, kioskOnly: true), "Kiosco", "Solo"));
        var phoneOnly = await WorkerIdAsync(hr, Named(Worker("E-004", employer, centro, phone: "+525512345678"), "Carla", "Mena"));
        var gone = await WorkerIdAsync(hr, Named(Worker("E-005", employer, centro, email: "ida@example.com"), "Ida", "Baja"));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{gone}/terminate", new JsonObject { ["terminationDate"] = "2026-11-15", ["reasonCode"] = "Resignation" }))
            .Status.ShouldBe(HttpStatusCode.OK);
        foreach (var (employee, channel, status, code) in new[]
        {
            (kiosk, "Email", HttpStatusCode.UnprocessableEntity, "EmployeeKioskOnly"),
            (phoneOnly, "Email", HttpStatusCode.UnprocessableEntity, "EmployeeWithoutEmail"),
            (gone, "Email", HttpStatusCode.Conflict, "InvalidStateTransition"),
            (ana, "Sms", HttpStatusCode.UnprocessableEntity, "InvitationChannelUnavailable"),
        })
        {
            var refused = await InviteAsync(hr, employee, channel);
            refused.Status.ShouldBe(status, refused.Body.ToJsonString());
            ((string?)refused.Body["code"]).ShouldBe(code);
            if (channel == "Email")
            {
                ((string?)refused.Body["employeeId"]).ShouldBe(employee);
            }

            ShouldNotName(refused.Body.ToJsonString(), "Carla");
        }

        foreach (var channel in new[] { "Printed", "email", string.Empty })
        {
            var invalid = await InviteAsync(hr, ana, channel);
            invalid.Status.ShouldBe(HttpStatusCode.BadRequest, channel);
            invalid.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["channel"], channel);
        }

        (await InviteAsync(hr, Guid.NewGuid().ToString(), "Email")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await RequestedMessagesAsync(identity.Database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_008_with_email_off_the_API_invites_nobody_by_email_and_the_job_sends_and_issues_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        await PrintedCodeAsync(hr, ana);
        var invitation = (string)(await InvitationOfAsync(hr, ana))["id"]!;

        // D58: e-mail is off unless the environment turns it on. The refusal says so and points to the printed code.
        var invite = await InviteAsync(hr, ana, "Email");
        invite.Status.ShouldBe(HttpStatusCode.UnprocessableEntity, invite.Body.ToJsonString());
        ((string?)invite.Body["code"]).ShouldBe("InvitationChannelUnavailable");
        ((string?)invite.Body["detail"]).ShouldNotBeNull().ShouldContain("imprime el código");
        var (resend, resendProblem, _) = await SendAsync(hr, HttpMethod.Post, Resend, ResendDraft(invitation));
        resend.ShouldBe(HttpStatusCode.UnprocessableEntity, resendProblem.ToJsonString());
        ((string?)resendProblem["code"]).ShouldBe("InvitationChannelUnavailable");
        (await RequestedMessagesAsync(identity.Database)).ShouldBeEmpty();

        // A request that reaches a worker with e-mail off (one turned on in the API only) sends nothing and issues nothing: that worker has no pepper.
        var sender = new InvitationSender();
        await using var worker = InvitationWorker(identity, sender, out _, emailOn: false);
        await using (var scope = worker.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IActivationCodeIssuer>().GetType().Name.ShouldBe("NoActivationCodeIssuer");
        }

        var requestedBy = Guid.CreateVersion7();
        await RunInvitationJobAsync(worker, TestDatabase.TenantA, Guid.Parse(ana), requestedBy, TimeProvider.System.GetUtcNow().UtcDateTime);
        sender.Sent.ShouldBeEmpty();
        (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem().Channel.ShouldBe("Printed");
        WorkerLogged(worker).ShouldContain("Invitation by e-mail: EmailOff.");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Turns e-mail on in the API (<c>Notifications:Email:Enabled</c>, D58).</summary>
    private protected static void EmailOn(IServiceCollection services) => services.PostConfigure<EmailDeliveryOptions>(static options => options.Enabled = true);

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> InviteAsync(
        HttpClient client, string employeeId, string channel, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Employees}/{employeeId}/invitations")
        {
            Content = JsonContent.Create(new JsonObject { ["channel"] = channel }),
        };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private protected static JsonObject ResendDraft(params string[] invitationIds) =>
        new() { ["invitationIds"] = new JsonArray([.. invitationIds.Select(static id => (JsonNode?)id)]) };

    /// <summary>The payloads of the requests of an invitation by e-mail in the outbox, the oldest first.</summary>
    private protected static async Task<List<JsonObject>> RequestedMessagesAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PayloadJson FROM outbox.OutboxMessage WHERE Type = 'InvitationEmailRequestedV1' ORDER BY OccurredAtUtc;";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var payloads = new List<JsonObject>();
        while (await reader.ReadAsync(Token))
        {
            payloads.Add(JsonNode.Parse(reader.GetString(0))!.AsObject());
        }

        return payloads;
    }

    /// <summary>
    /// The worker of the invitations by e-mail (<c>WorkerHost</c>): the modules, the audit log with the system as its actor, the dispatcher, the consumer and
    /// the job of Organization, with e-mail on and the pepper of the identity host (or off, without a pepper), a client of Hangfire that records the jobs,
    /// the sender of the test and its logs captured.
    /// </summary>
    private protected static ServiceProvider InvitationWorker(IdentityServer identity, InvitationSender sender, out AnchorWorld.RecordingClient jobs, bool emailOn = true)
    {
        var recorded = new AnchorWorld.RecordingClient();
        jobs = recorded;
        return TestDatabase.BuildServices(identity.Database.ConnectionString, services =>
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:Email:Enabled"] = emailOn ? "true" : "false",
                ["Activation:CodePepper"] = emailOn ? identity.ActivationPepper : null,
            }).Build());
            services.AddJornadaTime();
            services.AddLogging(static logging => logging.AddFakeLogging());
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddNotificationsModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddOutboxDispatcher();
            services.AddSingleton<Hangfire.IBackgroundJobClient>(recorded);
            services.AddUnusedRecurringJobs(); // the schedule of the maintenance of the imports, which the test does not start
            services.AddOrganizationWorker();
            if (emailOn)
            {
                services.AddActivationCodeIssuing();
            }

            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(sender));
        });
    }

    private protected static Task RunInvitationJobAsync(ServiceProvider worker, Hangfire.Common.Job job) =>
        RunInvitationJobAsync(worker, (TenantId)job.Args[0], (Guid)job.Args[1], (Guid)job.Args[2], (DateTime)job.Args[3]);

    /// <summary>Runs the job as Hangfire does, inside its tenant (<c>TenantJobFilter</c>).</summary>
    private protected static async Task RunInvitationJobAsync(ServiceProvider worker, TenantId tenant, Guid employeeId, Guid requestedBy, DateTime requestedAtUtc)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SendInvitationEmailJob>().RunAsync(tenant, employeeId, requestedBy, requestedAtUtc, Token);
    }

    /// <summary>Everything the worker logged: the messages and the values of their parameters.</summary>
    private protected static string WorkerLogged(ServiceProvider worker) =>
        string.Join(
            "\n",
            worker.GetFakeLogCollector().GetSnapshot().Select(static record =>
                record.Message + " " + string.Join(" ", record.StructuredState?.Select(static pair => pair.Value) ?? [])));

    /// <summary>
    /// The tables of the database, as tenant A sees them (the schemas without RLS whole), with a text or binary column that holds one of
    /// <paramref name="secrets"/>: as text (any case), or as the bytes of its ASCII or UTF-16 text.
    /// </summary>
    private protected static async Task<List<string>> TablesHoldingAsync(TestDatabase database, string[] secrets)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var columns = new List<(string Table, string Column, bool Binary)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name), QUOTENAME(c.name), CAST(CASE WHEN TYPE_NAME(c.system_type_id) IN ('binary', 'varbinary') THEN 1 ELSE 0 END AS bit)
                FROM sys.columns AS c
                JOIN sys.tables AS t ON t.object_id = c.object_id
                JOIN sys.schemas AS s ON s.schema_id = t.schema_id
                WHERE t.is_ms_shipped = 0
                  AND TYPE_NAME(c.system_type_id) IN ('char', 'varchar', 'nchar', 'nvarchar', 'text', 'ntext', 'binary', 'varbinary');
                """;
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                columns.Add((reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
            }
        }

        columns.Count.ShouldBeGreaterThan(100, "the scan reads the columns of every module");
        var holding = new List<string>();
        foreach (var table in columns.GroupBy(static column => column.Table))
        {
            await using var command = connection.CreateCommand();
            var predicates = new List<string>();
            for (var index = 0; index < secrets.Length; index++)
            {
                command.Parameters.AddWithValue($"@text{index}", $"%{secrets[index]}%");
                command.Parameters.AddWithValue($"@ascii{index}", System.Text.Encoding.ASCII.GetBytes(secrets[index]));
                command.Parameters.AddWithValue($"@unicode{index}", System.Text.Encoding.Unicode.GetBytes(secrets[index]));
                foreach (var (_, column, binary) in table)
                {
                    predicates.Add(binary
                        ? $"CHARINDEX(@ascii{index}, {column}) > 0 OR CHARINDEX(@unicode{index}, {column}) > 0"
                        : $"{column} LIKE @text{index}");
                }
            }

            command.CommandText = $"SELECT COUNT_BIG(*) FROM {table.Key} WHERE {string.Join(" OR ", predicates)};";
            if ((long)(await command.ExecuteScalarAsync(Token))! > 0)
            {
                holding.Add(table.Key);
            }
        }

        return holding;
    }

    /// <summary>The sender of the test: it records each e-mail and answers what the test says (accepted, by default).</summary>
    private protected sealed class InvitationSender(Func<OutgoingEmail, EmailReceipt>? answer = null) : IEmailSender
    {
        private readonly ConcurrentQueue<OutgoingEmail> _sent = new();

        public IReadOnlyList<OutgoingEmail> Sent => [.. _sent];

        public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            _sent.Enqueue(email);
            return Task.FromResult(answer is null ? new EmailReceipt(EmailOutcome.Accepted, email.OperationId.ToString("D")) : answer(email));
        }
    }
}
