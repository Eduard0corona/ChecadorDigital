using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The corrections of a page of workers for the package for the authority (<see cref="ICorrectionExportQueries"/>, BLK-F1-030 part 30e; 04 REP-028,
/// RN-164, RN-187): every correction whose workday (or the one it proposes) is in the period, in every status the caller asks, with the punch it corrects as
/// it was recorded and in force, the entry that applied it and its events with the <c>seq</c> of each one in the chain of the worker, and the two texts
/// REP-028 names (the reason, the justification of a resolution by the employer) and no other, read through the public contract in a tenant scope, on
/// real SQL Server.
/// </summary>
/// <remarks>
/// A resolution by the employer asks for a recent authentication (07 §2.2), which the identity server dates with its own clock, so the world lives in the
/// present: its days are the last week in Mexico City (<see cref="CorrectionWorldAsync"/>).
/// </remarks>
public sealed class CorrectionExportQueriesTests(SqlServerFixture sql)
{
    internal const string Corrections = "/api/v1/corrections";

    internal const string ReasonText = "El trabajador avisó por escrito que el reloj falló ese día.";

    internal const string RejectionText = "No es cierto, salí a otra hora.";

    internal const string Justification = "El reloj checador del centro registró la hora y el trabajador no lo objetó por escrito.";

    internal const string EvidenceText = "Bitácora del vigilante, hoja 3, firmada por el supervisor.";

    internal static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("RF", "RF-COR-005")]
    public async Task Every_status_of_RN_187_comes_with_its_punch_as_recorded_and_in_force_its_application_and_each_event_with_its_seq_in_the_chain()
    {
        await using var world = await CorrectionWorldAsync(sql);
        var c = world.Ids;
        var chain = await LedgerTests.ReadChainAsync(world.Identity.Database, world.Employee);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, world.Employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        var all = await ReadAsync(world, TestDatabase.TenantA, [world.Employee], world.Day(-7), world.Day(-3), Enum.GetValues<CorrectionStatusCode>());

        // Every correction of the period once, by workday, then when it was proposed; in every status, the non accepted ones too (RN-164).
        all.Select(static correction => correction.CorrectionId)
            .ShouldBe([c.NoResponse, c.Accepted, c.Added, c.Requested, c.Resolved, c.Rejected, c.Pending, c.Withdrawn, c.Invalidated, c.Reassigned]);
        all.Select(static correction => correction.Status).ShouldBe(
        [
            CorrectionStatusCode.NoResponse, CorrectionStatusCode.Accepted, CorrectionStatusCode.Accepted, CorrectionStatusCode.PendingApproval,
            CorrectionStatusCode.EmployerResolved, CorrectionStatusCode.Rejected, CorrectionStatusCode.PendingEmployee, CorrectionStatusCode.Withdrawn,
            CorrectionStatusCode.Accepted, CorrectionStatusCode.PendingEmployee,
        ]);
        all.ShouldAllBe(correction => correction.Employee == EmployeeId.From(world.Employee));
        var byId = all.ToDictionary(static correction => correction.CorrectionId);

        // Each event is the entry whose source is the event; the punch it corrects, the entry of the punch; the reason, its commitment in the proposal.
        foreach (var correction in all)
        {
            correction.Events.Select(static step => step.LedgerSeq).ShouldBeInOrder(SortDirection.Ascending);
            foreach (var step in correction.Events)
            {
                Entry(chain, step.LedgerSeq).Source.ShouldBe(step.EventId, $"{correction.Kind} {step.EventType}");
                step.ContentSha256.ShouldNotBeNullOrEmpty();
            }

            if (correction.Target is { } target)
            {
                (Entry(chain, target.LedgerSeq).Source, Entry(chain, target.LedgerSeq).Type).ShouldBe((target.PunchId, "PunchRecorded"));
                (target.EmployerId, target.WorkSiteId, target.ReferenceTimeZone).ShouldBe((world.Employer, world.Site, "America/Mexico_City"));
            }

            BodyOf(chain.Entries[(int)correction.Events[0].LedgerSeq - 1])["reasonCommitment"]!.GetValue<string>().ShouldBe(correction.ReasonCommitment);
        }

        // Accepted: the time it proposed is in force, the punch as recorded does not change, and a change of time has no entry of its own.
        var accepted = byId[c.Accepted];
        (accepted.Kind, accepted.Origin, accepted.ProposedOccurredAt, accepted.ApplicationSeq, accepted.Created).ShouldBe(
            ("ChangeTime", "Hr", world.Nine(-7) - Duration.FromMinutes(15), (long?)null, (CorrectionPunchForExport?)null));
        var punch = accepted.Target.ShouldNotBeNull();
        (punch.PunchId, punch.RecordedType, punch.RecordedAt, punch.Type, punch.At, punch.Status, punch.WorkdayDate).ShouldBe(
            (world.Punches[0], PunchTypeCode.ClockIn, world.Nine(-7), PunchTypeCode.ClockIn, world.Nine(-7) - Duration.FromMinutes(15), PunchStatusCode.Valid,
                (LocalDate?)null), "no calculation assigned it a workday in this world, and no reassignment gave it one");
        accepted.AppliedAt.ShouldNotBeNull();
        accepted.Events.Select(static step => (step.EventType, step.FromStatus, step.ToStatus, step.ActorRole))
            .ShouldBe([("Proposed", null, "PendingEmployee", "Proposer"), ("Accepted", "PendingEmployee", "Accepted", "AffectedEmployee")]);
        accepted.Events[0].ContentSha256.ShouldBe(world.Contents[c.Accepted], "the hash of the content the worker accepted");

        // An added punch: the punch it created is in force and its entry applied it; an invalidation: the change of status of the punch applied it.
        var added = byId[c.Added];
        added.Target.ShouldBeNull();
        var created = added.Created.ShouldNotBeNull();
        (created.RecordedType, created.At, created.Status).ShouldBe((PunchTypeCode.ClockOut, world.Nine(-6) + Duration.FromHours(9), PunchStatusCode.Valid));
        added.ApplicationSeq.ShouldBe(created.LedgerSeq);
        (Entry(chain, created.LedgerSeq).Source, Entry(chain, created.LedgerSeq).Type).ShouldBe((created.PunchId, "PunchRecorded"));
        var invalidated = byId[c.Invalidated];
        invalidated.Target.ShouldNotBeNull().Status.ShouldBe(PunchStatusCode.Invalidated);
        var invalidation = invalidated.ApplicationSeq.ShouldNotBeNull();
        Entry(chain, invalidation).Type.ShouldBe("PunchStatusChanged");
        invalidation.ShouldBeGreaterThan(invalidated.Events[^1].LedgerSeq);

        // Resolved by the employer (RN-164): the rejection and the resolution among its events, each note by its commitment, the value it proposed in force.
        var resolved = byId[c.Resolved];
        resolved.Events.Select(static step => (step.EventType, step.FromStatus, step.ToStatus)).ShouldBe(
            [("Proposed", null, "PendingEmployee"), ("Rejected", "PendingEmployee", "Rejected"), ("EmployerResolved", "Rejected", "EmployerResolved")]);
        resolved.Events[1].NoteCommitment.ShouldNotBeNullOrEmpty("the comment of the rejection");
        var resolution = BodyOf(chain.Entries[(int)resolved.Events[2].LedgerSeq - 1]);
        (resolved.Events[2].NoteCommitment, resolved.Events[2].EvidenceCommitment).ShouldBe(
            (resolution["justificationCommitment"]!.GetValue<string>(), resolution["evidenceCommitment"]!.GetValue<string>()));
        (resolved.AppliedAt, resolved.Target.ShouldNotBeNull().At).ShouldBe((resolved.Events[2].RecordedAt, world.Nine(-5) - Duration.FromMinutes(15)));

        // Not accepted: what is in force is what was recorded and nothing applied it.
        foreach (var id in new[] { c.Rejected, c.Pending, c.Withdrawn })
        {
            var open = byId[id];
            var recorded = open.Target.ShouldNotBeNull();
            (open.AppliedAt, open.ApplicationSeq, recorded.At, recorded.Type).ShouldBe(((Instant?)null, (long?)null, recorded.RecordedAt, recorded.RecordedType));
        }

        byId[c.Rejected].Events.Select(static step => step.EventType).ShouldBe(["Proposed", "Rejected"]);
        byId[c.Withdrawn].Events.Select(static step => (step.EventType, step.ToStatus)).ShouldBe([("Proposed", "PendingEmployee"), ("Withdrawn", "Withdrawn")]);
        var noResponse = byId[c.NoResponse];
        (noResponse.Kind, noResponse.Target, noResponse.Created, noResponse.ProposedType).ShouldBe(
            ("AddPunch", (CorrectionPunchForExport?)null, (CorrectionPunchForExport?)null, (PunchTypeCode?)PunchTypeCode.ClockOut));
        noResponse.Events.Select(static step => (step.EventType, step.ToStatus, step.ActorRole, step.Actor))
            .ShouldBe([("Proposed", "PendingEmployee", "Proposer", (UserId?)noResponse.ProposedBy), ("NoResponse", "NoResponse", "System", null)]);
        noResponse.ResponseDueAt.ShouldNotBeNull();
        var requested = byId[c.Requested];
        (requested.Origin, requested.ResponseDueAt, requested.Events.Single().EventType).ShouldBe(("Employee", (Instant?)null, "Requested"));
        var reassigned = byId[c.Reassigned];
        (reassigned.Kind, reassigned.WorkdayDate, reassigned.ProposedWorkdayDate).ShouldBe(("ReassignWorkdayDate", world.Day(-3), (LocalDate?)world.Day(-4)));

        // The texts REP-028 names: the reason of every correction and the justification of the resolution by the employer, on its event only.
        all.ShouldAllBe(static correction => correction.Reason == new NoteTextForExport(ReasonText) && !correction.Reason.Suppressed);
        resolved.Events.Select(static step => step.Justification).ShouldBe([null, null, new NoteTextForExport(Justification)]);
        all.Where(correction => correction.CorrectionId != c.Resolved).SelectMany(static correction => correction.Events)
            .ShouldAllBe(static step => step.Justification == null);

        // Never the text of the answer of the worker nor of the evidence (REP-028, PRV-035): their commitments only.
        var json = JsonSerializer.Serialize(all);
        foreach (var text in new[] { RejectionText, EvidenceText })
        {
            json.ShouldNotContain(text);
        }
    }

    [Fact]
    [Trait("TST", "TST-026")]
    [Trait("PRV", "PRV-035")]
    public async Task A_reason_or_a_justification_the_retention_suppressed_comes_as_suppressed_with_its_commitment()
    {
        await using var world = await CorrectionWorldAsync(sql);
        var c = world.Ids;
        var every = Enum.GetValues<CorrectionStatusCode>();
        var before = (await ReadAsync(world, TestDatabase.TenantA, [world.Employee], world.Day(-7), world.Day(-3), every)).ToDictionary(static correction => correction.CorrectionId);

        // The retention suppresses the reason of the accepted change and the justification of the resolution: the text and its salt, never the commitment.
        await using (var connection = await world.Identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            var reason = await ScalarAsync(connection, $"SELECT ReasonNoteId FROM [time].PunchCorrection WHERE Id = '{c.Accepted}';");
            var justification = await ScalarAsync(
                connection, $"SELECT NoteId FROM [time].PunchCorrectionEvent WHERE CorrectionId = '{c.Resolved}' AND EventType = 'EmployerResolved';");
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
            {
                (await AppendOnlyTests.ExecuteAsync(
                    connection,
                    $"UPDATE [time].PunchNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE Id IN ('{reason}', '{justification}');"))
                    .ShouldBe(2);
            }
        }

        var after = (await ReadAsync(world, TestDatabase.TenantA, [world.Employee], world.Day(-7), world.Day(-3), every)).ToDictionary(static correction => correction.CorrectionId);

        (after[c.Accepted].Reason.Text, after[c.Accepted].Reason.Suppressed, after[c.Accepted].ReasonCommitment)
            .ShouldBe(((string?)null, true, before[c.Accepted].ReasonCommitment));
        var resolution = after[c.Resolved].Events[^1];
        (resolution.Justification!.Text, resolution.Justification.Suppressed, resolution.NoteCommitment)
            .ShouldBe(((string?)null, true, before[c.Resolved].Events[^1].NoteCommitment));
        after[c.Resolved].Reason.ShouldBe(new NoteTextForExport(ReasonText), "only the notes the retention reached");
        after.Values.Where(correction => correction.CorrectionId != c.Accepted).ShouldAllBe(static correction => !correction.Reason.Suppressed);
    }

    [Fact]
    [Trait("TST", "TST-026")]
    public async Task The_period_the_statuses_the_page_of_workers_and_the_tenant_decide_which_corrections_come()
    {
        await using var world = await CorrectionWorldAsync(sql);
        var c = world.Ids;
        var every = Enum.GetValues<CorrectionStatusCode>();
        async Task<List<Guid>> IdsAsync(TenantId tenant, IReadOnlyCollection<Guid> employees, int from, int to, params CorrectionStatusCode[] statuses) =>
            [.. (await ReadAsync(world, tenant, employees, world.Day(from), world.Day(to), statuses)).Select(static correction => correction.CorrectionId)];

        // A reassignment from a day outside the period to one inside it is in the period; an invalidation of a day after it is not.
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -7, -4, every))
            .ShouldBe([c.NoResponse, c.Accepted, c.Added, c.Requested, c.Resolved, c.Rejected, c.Pending, c.Withdrawn, c.Reassigned]);
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -3, -3, every)).ShouldBe([c.Invalidated, c.Reassigned]);
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -2, 0, every)).ShouldBeEmpty("the events after the period do not bring a correction into it");

        // The statuses asked, and only them: one rejected that HR resolved is no longer rejected.
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -7, -3, CorrectionStatusCode.Rejected)).ShouldBe([c.Rejected]);
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -7, -3, CorrectionStatusCode.PendingEmployee, CorrectionStatusCode.PendingApproval))
            .ShouldBe([c.Requested, c.Pending, c.Reassigned]);
        (await IdsAsync(TestDatabase.TenantA, [world.Employee], -7, -3)).ShouldBeEmpty("no status asked");

        // A page of up to 200 workers, a repeated one counted once; one more is refused before anything is read; no worker, nothing.
        var others = Enumerable.Range(0, ICorrectionExportQueries.MaxEmployees - 1).Select(static _ => Guid.CreateVersion7()).ToList();
        (await IdsAsync(TestDatabase.TenantA, [.. others, world.Employee, world.Employee], -5, -5, every)).ShouldBe([c.Resolved, c.Rejected]);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(async () =>
            await IdsAsync(TestDatabase.TenantA, [.. others, world.Employee, Guid.CreateVersion7()], -5, -5, every));
        (await IdsAsync(TestDatabase.TenantA, [], -7, -3, every)).ShouldBeEmpty();

        // Tenant B does not see the corrections of tenant A, even asking for the same worker; outside a tenant scope nothing is read.
        (await IdsAsync(TestDatabase.TenantB, [world.Employee], -7, -3, every)).ShouldBeEmpty();
        await using var scope = world.Api.Factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ICorrectionExportQueries>()
            .GetCorrectionsForExportAsync([EmployeeId.From(world.Employee)], new DateInterval(world.Day(-7), world.Day(-3)), every, Token)).ShouldBeEmpty();
    }

    /// <summary>
    /// The world of the corrections, in the present (D<i>n</i> is <i>n</i> days from today in Mexico City; each punch at 09:00 or 18:00 of its day, each
    /// proposal from 20:00 of the day it corrects, by HR of the work site of the worker):
    /// <list type="bullet">
    /// <item>D−7: an entry, corrected to 08:45 and accepted; a proposal to add the exit at 18:00 that the worker never answers (<c>NoResponse</c>, RN-163);</item>
    /// <item>D−6: an entry; the exit at 18:00 added and accepted (an <c>AddPunch</c> applied); the worker asks to change the entry (<c>PendingApproval</c>);</item>
    /// <item>D−5: entry and exit, a change of each one rejected; the change of the entry resolved by the employer now (<c>EmployerResolved</c>, RN-164);</item>
    /// <item>D−4: entry and exit, a change of the entry waiting for the worker; a change of the exit withdrawn by HR;</item>
    /// <item>D−3: entry and exit, the invalidation of the entry accepted; the exit reassigned to D−4, waiting for the worker.</item>
    /// </list>
    /// </summary>
    /// <param name="sql">The SQL Server.</param>
    /// <param name="configure">Replaces services last, in the API and in the worker (the store of the anchors, for the package).</param>
    internal static async Task<CorrectionWorld> CorrectionWorldAsync(SqlServerFixture sql, Action<IServiceCollection>? configure = null)
    {
        var today = SystemClock.Instance.GetCurrentInstant().InZone(MexicoCity).Date;
        LocalDate Day(int offset) => today.PlusDays(offset);
        Instant Nine(int offset) => (Day(offset) + new LocalTime(9, 0)).InZoneStrictly(MexicoCity).ToInstant();
        var clock = new FieldEncryptionTests.MutableClock(Nine(-7));
        var identity = await IdentityServer.StartAsync(sql);
        var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            configure?.Invoke(services);
        });
        var worker = RiskSignalAdditionTests.Worker(identity.Database, clock, services =>
        {
            services.AddSingleton<ICorrectionDeadlineJobs>(new RecordingCorrectionDeadlineJobs());
            configure?.Invoke(services);
        });
        var (employee, client) = await WorkerAsync(identity, api);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        List<Guid> punches = [];
        var contents = new Dictionary<Guid, string>();
        async Task<Guid> ProposeAsync(HttpClient by, Instant at, JsonObject body)
        {
            clock.Now = at;
            var (id, content) = await CorrectionAcceptanceTests.ProposedAsync(by, body);
            contents[id] = content;
            return id;
        }

        async Task AnswerAsync(HttpClient by, Instant at, Guid correction, string verb, JsonObject? body = null)
        {
            clock.Now = at;
            var (status, answer) = verb == "accept"
                ? await CorrectionAcceptanceTests.AcceptAsync(by, correction, contents[correction], Guid.NewGuid())
                : await CorrectionAnswerTests.SendAsync(by, $"{Corrections}/{correction}/{verb}", body, Guid.NewGuid());
            status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        }

        async Task PunchAsync(int day, string type, int hours)
        {
            clock.Now = Nine(day) + Duration.FromHours(hours);
            var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), type, WallClock(clock.Now)));
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
            punches.Add(Guid.Parse((string)body["punch"]!["punchId"]!));
        }

        Instant Evening(int day, int minutes = 0) => Nine(day) + Duration.FromHours(11) + Duration.FromMinutes(minutes);
        JsonObject Change(string kind, Guid? punch, int day, JsonObject? proposed, string reason = "ForgotToPunch")
        {
            var body = new JsonObject
            {
                ["employeeId"] = employee.ToString(),
                ["workdayDate"] = Day(day).ToString("uuuu-MM-dd", CultureInfo.InvariantCulture),
                ["kind"] = kind,
                ["targetPunchId"] = punch?.ToString(),
                ["reasonCode"] = reason,
                ["reasonText"] = ReasonText,
            };
            if (proposed is not null)
            {
                body["proposed"] = proposed;
            }

            return body;
        }

        JsonObject At(Instant at, string? type = null) => type is null
            ? new JsonObject { ["occurredAt"] = Rfc3339.Format(at) }
            : new JsonObject { ["punchType"] = type, ["occurredAt"] = Rfc3339.Format(at) };

        await PunchAsync(-7, "ClockIn", 0);
        var noResponse = await ProposeAsync(hr, Evening(-7), Change("AddPunch", null, -7, At(Nine(-7) + Duration.FromHours(9), "ClockOut")));
        var accepted = await ProposeAsync(hr, Evening(-7, 1), Change("ChangeTime", punches[0], -7, At(Nine(-7) - Duration.FromMinutes(15))));
        await AnswerAsync(client, Evening(-7, 2), accepted, "accept");

        await PunchAsync(-6, "ClockIn", 0);
        var added = await ProposeAsync(hr, Evening(-6), Change("AddPunch", null, -6, At(Nine(-6) + Duration.FromHours(9), "ClockOut")));
        await AnswerAsync(client, Evening(-6, 1), added, "accept");
        var requested = await ProposeAsync(client, Evening(-6, 2), Change("ChangeTime", punches[1], -6, At(Nine(-6) - Duration.FromMinutes(10)), "AppFailure"));

        await PunchAsync(-5, "ClockIn", 0);
        await PunchAsync(-5, "ClockOut", 9);
        var resolved = await ProposeAsync(hr, Evening(-5), Change("ChangeTime", punches[2], -5, At(Nine(-5) - Duration.FromMinutes(15))));
        var rejected = await ProposeAsync(hr, Evening(-5, 1), Change("ChangeTime", punches[3], -5, At(Nine(-5) + Duration.FromMinutes(570))));
        await AnswerAsync(client, Evening(-5, 2), resolved, "reject", new JsonObject { ["comment"] = RejectionText });
        await AnswerAsync(client, Evening(-5, 3), rejected, "reject", new JsonObject { ["comment"] = RejectionText });

        await PunchAsync(-4, "ClockIn", 0);
        await PunchAsync(-4, "ClockOut", 9);
        var pending = await ProposeAsync(hr, Evening(-4), Change("ChangeTime", punches[4], -4, At(Nine(-4) - Duration.FromMinutes(5))));
        var withdrawn = await ProposeAsync(hr, Evening(-4, 1), Change("ChangeTime", punches[5], -4, At(Nine(-4) + Duration.FromMinutes(545))));
        await AnswerAsync(hr, Evening(-4, 2), withdrawn, "withdraw");

        await PunchAsync(-3, "ClockIn", 0);
        await PunchAsync(-3, "ClockOut", 9);
        var invalidated = await ProposeAsync(hr, Evening(-3), Change("InvalidatePunch", punches[6], -3, null));
        await AnswerAsync(client, Evening(-3, 1), invalidated, "accept");
        var reassigned = await ProposeAsync(
            hr, Evening(-3, 2), Change("ReassignWorkdayDate", punches[7], -3, new JsonObject { ["workdayDate"] = Day(-4).ToString("uuuu-MM-dd", CultureInfo.InvariantCulture) }));

        // RN-163: the worker did not answer by the end of the fifth day; RN-164: HR resolves the rejected change of the entry of D−5, now.
        clock.Now = Now() - Duration.FromHours(1);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CorrectionDeadlineJob>().RunAsync(TestDatabase.TenantA, noResponse, daysBefore: null, Token);
        }

        clock.Now = Now();
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{Corrections}/{resolved}/resolve", UriKind.Relative)))
        {
            request.Content = JsonContent.Create(new JsonObject { ["justification"] = Justification, ["evidenceText"] = EvidenceText });
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await hr.SendAsync(request, Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Token));
        }

        return new CorrectionWorld(
            identity,
            api,
            worker,
            hr,
            client,
            clock,
            employee,
            await EmployerAsync(identity.Database, employee),
            site,
            today,
            punches,
            contents,
            new CorrectionIds(noResponse, accepted, added, requested, resolved, rejected, pending, withdrawn, invalidated, reassigned));
    }

    // When a resolution happens: now, to the second, as the identity server dates the authentication.
    internal static Instant Now() => Instant.FromUnixTimeSeconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeSeconds());

    private static async Task<IReadOnlyList<CorrectionForExport>> ReadAsync(
        CorrectionWorld world, TenantId tenant, IReadOnlyCollection<Guid> employees, LocalDate from, LocalDate to, IReadOnlyCollection<CorrectionStatusCode> statuses)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICorrectionExportQueries>()
            .GetCorrectionsForExportAsync([.. employees.Select(EmployeeId.From)], new DateInterval(from, to), statuses, Token);
    }

    private static async Task<Guid> ScalarAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (Guid)(await command.ExecuteScalarAsync(Token)).ShouldNotBeNull();
    }

    private static LedgerEntryV1 Entry(LedgerTests.StoredChain chain, long seq) => LedgerEntryV1.Parse(chain.Entries[(int)seq - 1].CanonicalBytes);

    /// <summary>The corrections of <see cref="CorrectionWorldAsync"/>, by what happened to each one.</summary>
    internal sealed record CorrectionIds(
        Guid NoResponse,
        Guid Accepted,
        Guid Added,
        Guid Requested,
        Guid Resolved,
        Guid Rejected,
        Guid Pending,
        Guid Withdrawn,
        Guid Invalidated,
        Guid Reassigned);

    /// <summary>The servers, the worker, the people and the facts of <see cref="CorrectionWorldAsync"/>.</summary>
    internal sealed record CorrectionWorld(
        IdentityServer Identity,
        ApiServer Api,
        ServiceProvider Worker,
        HttpClient Hr,
        HttpClient Client,
        FieldEncryptionTests.MutableClock Clock,
        Guid Employee,
        Guid Employer,
        Guid Site,
        LocalDate Today,
        IReadOnlyList<Guid> Punches,
        IReadOnlyDictionary<Guid, string> Contents,
        CorrectionIds Ids) : IAsyncDisposable
    {
        public LocalDate Day(int offset) => Today.PlusDays(offset);

        public Instant Nine(int offset) => (Day(offset) + new LocalTime(9, 0)).InZoneStrictly(MexicoCity).ToInstant();

        public async ValueTask DisposeAsync()
        {
            Hr.Dispose();
            Client.Dispose();
            await Worker.DisposeAsync();
            await Api.DisposeAsync();
            await Identity.DisposeAsync();
        }
    }
}
