using System.Net;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The approvals port (ADR-020; BLK-F1-019 parts 19h-1 and 19h-2): the request of a worker (<c>POST /corrections</c>, <c>PendingApproval</c>) commits the
/// command <c>OpenApprovalV1</c>, which opens the first level of the route of its subject in <c>req.ApprovalStep</c> (RN-161: the direct manager, or HR of
/// the scope without one) with the card its module gives, once however many times it arrives, and <c>GET /approvals/inbox</c> (07 API-Approvals, UX-051)
/// shows each step to whom it is assigned and to HR of its scope, who may resolve it (A-4), never to the worker it is about (RN-201).
/// </summary>
public sealed class ApprovalInboxTests(SqlServerFixture sql)
{
    private const string Inbox = "/api/v1/approvals/inbox";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the correction is asked for and its approval opens.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly LocalDate Workday = new(2027, 1, 15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_161_a_correction_waits_for_the_direct_manager_of_its_worker_once_with_its_card_and_HR_of_its_scope_sees_it_as_well()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var admin = await AdminAsync(identity, api);
        var (boss, manager) = await ManagerAsync(identity, api, admin, employee);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var (other, _) = await WorkerAsync(identity, api);
        using var hrOther = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, other));
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        await using var worker = Worker(identity.Database, clock);

        // The request committed its command; once more, as the outbox may deliver it twice: one step.
        await SendAsync(worker, Open(correction, employee));
        await DeliverAsync(worker, identity.Database);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(OpenApprovalV1)).ShouldBe(2);
        (await CountAsync(identity.Database)).ShouldBe(1);
        var row = await StepAsync(identity.Database, correction);
        Pick(row, "SubjectModule", "SubjectType", "SubjectEmployeeId", "Level", "AssigneeKind", "AssigneeEmployeeId", "Status", "DueAtUtc", "EscalationLevel",
                "DecidedByUserId", "DecidedAtUtc", "DelegatedFromEmployeeId")
            .ShouldBe(["TimeTracking", "PunchCorrection", employee, (byte)1, "DirectManager", boss, "Pending", new DateTime(2027, 1, 18, 2, 0, 0), (byte)0, null, null, null]);

        // The manager sees it with its card, escalating 48 calendar hours after the request (SUPUESTO), never in a batch (RN-206).
        var (status, page, tag) = await InboxAsync(manager, Inbox);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var item = page["items"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        Pick(item, "stepId", "subjectType", "subjectId", "level", "dueAt", "escalated", "delegatedFrom", "batchApprovable", "etag").ShouldBe(
        [
            ((Guid)row["Id"]!).ToString(), "PunchCorrection", correction.ToString(), "1", "2027-01-18T02:00:00.000Z", false, null, false,
            "\"" + Convert.ToBase64String((byte[])row["RowVersion"]!).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "\"",
        ]);
        Same(item["employee"]!, new JsonObject { ["id"] = employee.ToString(), ["displayName"] = "Persona De Prueba", ["initials"] = "PD" });
        Same(item["allowedActions"]!, new JsonArray("Approve", "ApproveWithChanges", "Reject"));
        Same(item["context"]!, new JsonArray());
        var summary = item["summary"]!.AsObject();
        Pick(summary, "correctionId", "workdayDate", "kind", "punchId", "reasonCode", "isExtemporaneous")
            .ShouldBe([correction.ToString(), "2027-01-15", "ChangeTime", punch.ToString(), "ForgotToPunch", false]);
        ((string?)summary["inForce"]!["occurredAt"]).ShouldBe("2027-01-15T15:00:00.000Z");
        ((string?)summary["proposed"]!["occurredAt"]).ShouldBe("2027-01-15T14:45:00.000Z");
        summary.ContainsKey("reasonText").ShouldBeFalse("the card carries no free text");
        page["nextCursor"].ShouldBeNull();
        tag.ShouldStartWith("W/\"");

        // The same page again with its tag: 304, without a body.
        var (unchanged, empty, sameTag) = await InboxAsync(manager, Inbox, tag);
        unchanged.ShouldBe(HttpStatusCode.NotModified, empty.ToJsonString());
        sameTag.ShouldBe(tag);
        (await InboxAsync(manager, Inbox, "\"otra\", *")).Status.ShouldBe(HttpStatusCode.NotModified);
        (await InboxAsync(manager, Inbox, "W/\"otra\"")).Status.ShouldBe(HttpStatusCode.OK);

        // HR of the site of the worker and the administrator see it as well, as they may resolve it (A-4, SUPUESTO); HR of another site does not, and the
        // worker has no Approval.Decide.
        (await ItemsAsync(hr)).ShouldBe([correction]);
        (await ItemsAsync(admin)).ShouldBe([correction]);
        (await ItemsAsync(hrOther)).ShouldBeEmpty();
        (await InboxAsync(client, Inbox)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RN_161_an_administrator_who_is_the_direct_manager_of_the_worker_sees_the_step_assigned_to_them()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var adminUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(adminUser, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, adminUser, "TenantAdmin", "Tenant", null);
        var adminEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, adminUser);
        using var admin = api.CreateClient(await TokenAsync(identity, adminUser));
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = adminEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        await using var worker = Worker(identity.Database, clock);
        await DeliverAsync(worker, identity.Database);
        Pick(await StepAsync(identity.Database, correction), "AssigneeKind", "AssigneeEmployeeId").ShouldBe(["DirectManager", adminEmployee]);

        // Their scope for Approval.Decide is the whole tenant, which drops their team when it joins it: the step assigned to them reaches them all the same,
        // and HR of the site sees it too, so it never waits where nobody sees it.
        (await ItemsAsync(admin)).ShouldBe([correction]);
        (await ItemsAsync(hr)).ShouldBe([correction]);
    }

    [Fact]
    public async Task RN_201_without_a_manager_HR_of_its_scope_decides_never_about_itself_in_pages_with_a_cursor()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (other, otherClient) = await WorkerAsync(identity, api);
        var otherPunch = await RiskSignalAdditionTests.PunchAsync(otherClient, Nine);
        var adminUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(adminUser, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, adminUser, "TenantAdmin", "Tenant", null);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, adminUser, "Employee", "Self");
        var adminEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, adminUser);
        using var admin = api.CreateClient(await TokenAsync(identity, adminUser));
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        using var hrOther = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, other));
        clock.Now = Evening;
        var (first, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Evening + Duration.FromMinutes(1);
        var (second, _) = await CorrectionAcceptanceTests.ProposedAsync(otherClient, CorrectionAcceptanceTests.ChangeTime(other, otherPunch, "2027-01-15T14:50:00.000Z"));

        // The administrator, who is HR of the whole tenant, asks for a correction of their own record as its worker.
        var (third, _) = await CorrectionAcceptanceTests.ProposedAsync(admin, AddPunch(adminEmployee));
        await using var worker = Worker(identity.Database, clock);
        await DeliverAsync(worker, identity.Database);
        (await CountAsync(identity.Database)).ShouldBe(3, "the step about the administrator opened as well, so its absence below is the rule and not a missing step");
        Pick(await StepAsync(identity.Database, first), "AssigneeKind", "AssigneeEmployeeId", "DueAtUtc").ShouldBe(["HrOfScope", null, new DateTime(2027, 1, 18, 2, 0, 0)]);
        Pick(await StepAsync(identity.Database, third), "SubjectEmployeeId", "AssigneeKind").ShouldBe([adminEmployee, "HrOfScope"]);

        // HR of each site sees the step of its worker; the administrator, both and never the one about themselves.
        (await ItemsAsync(hr)).ShouldBe([first]);
        (await ItemsAsync(hrOther)).ShouldBe([second]);
        (await ItemsAsync(admin)).ShouldBe([first, second], "the one that escalates first comes first");

        // In pages of one, the cursor of a page reaches the next one; with other filters it is refused.
        var (status, page, _) = await InboxAsync(admin, $"{Inbox}?limit=1");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        Subjects(page).ShouldBe([first]);
        var cursor = (string)page["nextCursor"]!;
        var (_, last, _) = await InboxAsync(admin, $"{Inbox}?limit=1&cursor={Uri.EscapeDataString(cursor)}");
        Subjects(last).ShouldBe([second]);
        last["nextCursor"].ShouldBeNull();
        await RefusedAsync(admin, $"{Inbox}?limit=1&subjectType=PunchCorrection&cursor={Uri.EscapeDataString(cursor)}", "cursor");

        // The filters: by type, by the ones that escalate in the next 24 hours (SUPUESTO) and by escalated (none before BLK-F2-004).
        (await ItemsAsync(admin, "?subjectType=PunchCorrection")).ShouldBe([first, second]);
        (await ItemsAsync(admin, "?dueToday=true")).ShouldBeEmpty();
        (await ItemsAsync(admin, "?escalated=true")).ShouldBeEmpty();
        (await ItemsAsync(admin, "?escalated=false")).ShouldBe([first, second]);
        clock.Now = Evening + Duration.FromHours(24);
        (await ItemsAsync(admin, "?dueToday=true")).ShouldBe([first]);
        await RefusedAsync(admin, $"{Inbox}?subjectType=Vacation", "subjectType");
        await RefusedAsync(admin, $"{Inbox}?limit=0", "limit");
        await RefusedAsync(admin, $"{Inbox}?limit=201", "limit");
        await RefusedAsync(admin, $"{Inbox}?cursor=no-es-un-cursor", "cursor");
    }

    [Fact]
    public async Task A_step_without_a_due_time_is_never_due_today_and_comes_after_every_step_with_one_by_its_creation_in_pages_with_a_cursor()
    {
        // 07 API-Approvals: dueAt is null only in a step of a notice without escalation (NoticeOnly). Nothing opens one before part 4i, so the steps are
        // written as it will (BLK-F2-004 part 4h-2b-2): the readers already take them.
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, _) = await WorkerAsync(identity, api);
        using var admin = await AdminAsync(identity, api);
        var soon = await UndueStepAsync(identity.Database, employee, "DATEADD(HOUR, 1, SYSUTCDATETIME())", "DATEADD(HOUR, -1, SYSUTCDATETIME())");
        var lateNotice = await UndueStepAsync(identity.Database, employee, "NULL", "DATEADD(HOUR, -2, SYSUTCDATETIME())");
        var later = await UndueStepAsync(identity.Database, employee, "DATEADD(HOUR, 30, SYSUTCDATETIME())", "DATEADD(HOUR, -5, SYSUTCDATETIME())");
        var earlyNotice = await UndueStepAsync(identity.Database, employee, "NULL", "DATEADD(HOUR, -3, SYSUTCDATETIME())");

        // The ones with a date by their date, then the ones without by when they opened; "vencen hoy" leaves the notices out.
        (await ItemsAsync(admin)).ShouldBe([soon, later, earlyNotice, lateNotice]);
        (await ItemsAsync(admin, "?dueToday=true")).ShouldBe([soon]);

        // In pages of one, across the step with a date and the steps without.
        List<Guid> seen = [];
        string? cursor = null;
        do
        {
            var (status, page, _) = await InboxAsync(admin, $"{Inbox}?limit=1" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));
            status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
            seen.AddRange(Subjects(page));
            cursor = (string?)page["nextCursor"];
        }
        while (cursor is not null && seen.Count < 10);
        seen.ShouldBe([soon, later, earlyNotice, lateNotice]);

        // Its item and its detail say dueAt null, never a date that was made up.
        var (_, all, _) = await InboxAsync(admin, Inbox);
        var notice = all["items"]!.AsArray().Single(item => Guid.Parse((string)item!["subjectId"]!) == earlyNotice)!;
        notice.AsObject().ContainsKey("dueAt").ShouldBeTrue();
        notice["dueAt"].ShouldBeNull();
        var (detailStatus, detail) = await PunchReadTests.GetAsync(admin, $"/api/v1/approvals/{notice["stepId"]}");
        detailStatus.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        (detail.ContainsKey("dueAt"), detail["dueAt"]).ShouldBe((true, null));
    }

    [Fact]
    public async Task A_command_its_route_cannot_keep_is_dropped_and_not_retried()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        var (other, otherClient) = await WorkerAsync(identity, api);
        var otherPunch = await RiskSignalAdditionTests.PunchAsync(otherClient, Nine);
        clock.Now = Evening;
        var (proposal, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (request, _) = await CorrectionAcceptanceTests.ProposedAsync(otherClient, CorrectionAcceptanceTests.ChangeTime(other, otherPunch, "2027-01-15T14:45:00.000Z"));
        await SetAsideAsync(identity.Database);
        await using var worker = Worker(identity.Database, clock);

        // ADR-020 (d): every type of subject of the port has the module that gives its card, or its steps could never be opened.
        await using (var scope = worker.CreateAsyncScope())
        {
            using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
            scope.ServiceProvider.GetServices<IApprovalSubjectProvider>().Select(static provider => provider.SubjectType)
                .ShouldBe(Enum.GetValues<ApprovalSubjectType>(), ignoreOrder: true);
        }

        // A subject its module does not find and a proposal of HR (it waits for the worker, not for an approval); and a request that waits for its
        // approval, whose own command was set aside, without its date or from a module outside the port (a newer sender): each guard drops its command
        // on its own.
        await SendAsync(worker, Open(Guid.CreateVersion7(), employee));
        await SendAsync(worker, Open(proposal, employee));
        await SendAsync(worker, Open(request, other) with { EffectiveFrom = null });
        await SendAsync(worker, Open(request, other) with { SubjectModule = (ApprovalSubjectModule)7 });
        await DeliverAsync(worker, identity.Database);
        (await CountAsync(identity.Database)).ShouldBe(0);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(OpenApprovalV1)).ShouldBe(5);

        // Control: the request with its date and its module opens its step.
        await SendAsync(worker, Open(request, other));
        await DeliverAsync(worker, identity.Database);
        (await CountAsync(identity.Database)).ShouldBe(1);
        Pick(await StepAsync(identity.Database, request), "SubjectEmployeeId").ShouldBe([other]);
    }

    [Fact]
    public async Task SEC_003_an_administrator_of_another_tenant_sees_no_step_and_a_command_of_it_naming_a_subject_of_this_one_is_dropped()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var admin = await AdminAsync(identity, api);
        using var adminB = await AdminAsync(identity, api, TestDatabase.TenantB);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        await SetAsideAsync(identity.Database);
        await using var worker = Worker(identity.Database, clock);

        // Only a command of B that names the request of A, which waits for its approval: run as A, it would open its step; in B its module does not find
        // it, so nothing opens in either tenant and nothing of A is copied.
        await SendAsync(worker, Open(correction, employee), TestDatabase.TenantB);
        await DeliverAsync(worker, identity.Database);
        (await CountAsync(identity.Database)).ShouldBe(0, "the command of B did not run as A");
        (await CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe(0, "the command of B opened nothing in B");

        // Control: the command of A opens its step; the administrator of A sees it, and the one of B, whose inbox is not filtered by worker, sees nothing.
        await SendAsync(worker, Open(correction, employee));
        await DeliverAsync(worker, identity.Database);
        (await CountAsync(identity.Database)).ShouldBe(1);
        (await ItemsAsync(admin)).ShouldBe([correction]);
        (await ItemsAsync(adminB)).ShouldBeEmpty();
    }

    /// <summary>The worker with the module of approvals: its context, the consumer of <see cref="OpenApprovalV1"/> and the card of TimeTracking.</summary>
    internal static ServiceProvider Worker(TestDatabase database, FieldEncryptionTests.MutableClock clock) =>
        RiskSignalAdditionTests.Worker(database, clock, static services =>
        {
            services.AddRequestsModule();
            services.AddRequestsWorker();
        });

    private static OpenApprovalV1 Open(Guid correction, Guid employee) =>
        new(
            ApprovalSubjectModule.TimeTracking,
            ApprovalSubjectType.PunchCorrection,
            correction,
            EmployeeId.From(employee),
            ApprovalSubjectKind.PunchCorrection,
            UserId.From(Guid.CreateVersion7()),
            Workday,
            EffectiveTo: null);

    // Sent as TimeTracking does: in the outbox of a transaction of the tenant.
    internal static async Task SendAsync<TCommand>(ServiceProvider worker, TCommand command, TenantId? tenant = null)
        where TCommand : class
    {
        using var tenantScope = TenantScope.Begin(tenant ?? TestDatabase.TenantA);
        await using var scope = worker.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            _ =>
            {
                outbox.Add(command);
                return Task.FromResult(Result.Success(0));
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
    }

    // Every command of the port delivered without an error: the dropped ones too, so none is retried.
    internal static async Task DeliverAsync(ServiceProvider worker, TestDatabase database)
    {
        var dispatcher = worker.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchBatchAsync(Token) > 0)
        {
        }

        (await EventsAsync(database)).Where(static message => message.Type is nameof(OpenApprovalV1) or nameof(CancelApprovalV1))
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldAllBe(static delivery => delivery.Item1 && delivery.LastError == null);
    }

    // The commands of the port that the requests committed, marked delivered without running: so a test decides which command reaches the consumer.
    internal static async Task SetAsideAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE outbox.OutboxMessage SET ProcessedAtUtc = SYSUTCDATETIME() WHERE Type = 'OpenApprovalV1' AND ProcessedAtUtc IS NULL;";
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1, "the request committed one command");
    }

    // An administrator of the tenant (A unless another one is named), signed in to it.
    private static async Task<HttpClient> AdminAsync(IdentityServer identity, ApiServer api, TenantId? tenant = null)
    {
        var of = (tenant ?? TestDatabase.TenantA).Value;
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, of);
        await ApiServer.GrantAsync(identity.Database, of, admin, "TenantAdmin", "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), admin, new Dictionary<string, string?> { ["tenant_hint"] = of.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    // A person hired and named direct manager of the worker from 2026 (D38).
    private static async Task<(Guid Employee, HttpClient Client)> ManagerAsync(IdentityServer identity, ApiServer api, HttpClient admin, Guid employee)
    {
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
        var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        return (bossEmployee, api.CreateClient(await TokenAsync(identity, boss)));
    }

    // An entry at 09:00 of the workday, which a record without punches admits (RN-022).
    private static JsonObject AddPunch(Guid employee) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = "2027-01-15",
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockIn", ["occurredAt"] = "2027-01-15T15:00:00.000Z" },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "Entré a las 9:00 y no marqué.",
    };

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Tag)> InboxAsync(HttpClient client, string path, string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString());
    }

    internal static async Task<List<Guid>> ItemsAsync(HttpClient client, string query = "")
    {
        var (status, page, _) = await InboxAsync(client, Inbox + query);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return Subjects(page);
    }

    private static List<Guid> Subjects(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["subjectId"]!))];

    private static async Task RefusedAsync(HttpClient client, string path, string field)
    {
        var (status, problem, _) = await InboxAsync(client, path);
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
    }

    // A pending step of HR of the scope about the worker, with the due time and the creation given as SQL; its subject is returned.
    private static async Task<Guid> UndueStepAsync(TestDatabase database, Guid employee, string dueAtUtc, string createdAtUtc)
    {
        var subject = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                Status, DueAtUtc, EscalationLevel, SummaryJson, CreatedAtUtc)
            VALUES (NEWID(), @tenant, 'TimeTracking', 'PunchCorrection', @subject, @employee, NEWID(), 1, 'HrOfScope', 'Pending', {{dueAtUtc}}, 0, N'{}', {{createdAtUtc}});
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@employee", employee);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return subject;
    }

    internal static Task<Dictionary<string, object?>> StepAsync(TestDatabase database, Guid subject) =>
        RowAsync(database, "SELECT * FROM req.ApprovalStep WHERE SubjectId = @id;", subject);

    internal static async Task<int> CountAsync(TestDatabase database, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM req.ApprovalStep;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    // The fields of a JSON object as plain values: a text, a flag, null, or the JSON of anything else.
    private static object?[] Pick(JsonObject node, params string[] fields) =>
    [
        .. fields.Select(field => node[field] switch
        {
            null => (object?)null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
            var other => other.ToJsonString(),
        }),
    ];
}
