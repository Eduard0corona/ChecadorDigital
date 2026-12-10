using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The counts of the punches of a worker by date and the live presence of many workers on a date (BLK-F1-032 part 32b-2; 04 §2.2, MET-005, MET-041;
/// <see cref="ITimeTrackingQueries.CountPunchesByDateAsync"/> and <see cref="ITimeTrackingQueries.GetPresenceAsync"/>), read through the public contract in a
/// tenant scope as Reporting reads them: by the status in force of the view, the initial status and the correction of the punch, the stored state of work
/// and the punches of the date; only in the tenant of the scope (SEC-002), and with thousands of ids in one read (the limit of 2,100 parameters).
/// </summary>
public sealed class PunchCountsAndPresenceTests(SqlServerFixture sql)
{
    // Friday 15 January 2027 in Mexico City (UTC−6): 09:00 is 15:00Z; 20:00, when the correction is proposed and accepted, is 02:00Z of the 16th.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly LocalDate Fifteenth = new(2027, 1, 15);

    private const int ManyIds = 3_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_counts_of_a_date_follow_the_status_in_force_of_its_punches_their_initial_status_and_the_correction_that_added_one()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (_, betoClient) = await WorkerAsync(identity, api);

        // Ana: the entry at 09:00; a second entry at 10:00, out of sequence, enters "en revisión" (RN-144); the exit at 18:00 she forgot, added by HR and
        // accepted by her (RN-162: a punch of the channel Correction with its correction). Beto punches too: his punch is never hers.
        var entry = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        clock.Now = Nine + Duration.FromHours(1);
        var again = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine + Duration.FromHours(1), "UnderReview");
        var foreign = await RiskSignalAdditionTests.PunchAsync(betoClient, Nine + Duration.FromHours(1));
        var created = await AddedExitAsync(identity, api, clock, ana, anaClient);
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", created);
        ((string?)row["Channel"], (string?)row["InitialStatus"], row["CorrectionId"] is Guid).ShouldBe(("Correction", "Valid", true));

        // The punches of a date are the ids the calculation put on it (RN-004), not the date of their time; a date with none counts zeros, never null, and an
        // id that is not a punch of the worker in the tenant counts nowhere.
        Dictionary<LocalDate, IReadOnlyCollection<Guid>> dates = new()
        {
            [Fifteenth] = [entry, again, created, again, foreign],
            [Fifteenth.PlusDays(1)] = [],
            [Fifteenth.PlusDays(-1)] = [Guid.NewGuid()],
        };
        var counts = await CountsAsync(api, TestDatabase.TenantA, ana, dates);
        counts.Keys.Order().ShouldBe([Fifteenth.PlusDays(-1), Fifteenth, Fifteenth.PlusDays(1)]);
        counts[Fifteenth].ShouldBe(new PunchCounts(Total: 3, Valid: 2, UnderReview: 1, InitialUnderReview: 1, Invalidated: 0, ByCorrection: 1));
        counts[Fifteenth.PlusDays(1)].ShouldBe(PunchCounts.None);
        counts[Fifteenth.PlusDays(-1)].ShouldBe(PunchCounts.None);

        // The view changes (06 ENT-PunchView is the projection the application keeps): the entry is invalidated and the second entry validated (RN-030).
        // Its initial status stays: it still counts as one that entered "en revisión".
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, entry, "CurrentStatus = 'Invalidated'");
            await PunchViewAsync(connection, again, "CurrentStatus = 'Valid'");
        }

        (await CountsAsync(api, TestDatabase.TenantA, ana, dates))[Fifteenth].ShouldBe(new PunchCounts(3, 2, 0, 1, 1, 1));

        // Reopened (RN-031): back "en revisión".
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, again, "CurrentStatus = 'UnderReview'");
        }

        var reopened = new PunchCounts(3, 1, 1, 1, 1, 1);
        (await CountsAsync(api, TestDatabase.TenantA, ana, dates))[Fifteenth].ShouldBe(reopened);

        // 3,000 ids in one read: one parameter, never one per id (SQL Server takes at most 2,100).
        List<Guid> many = [.. Enumerable.Range(0, ManyIds).Select(static _ => Guid.NewGuid()), entry, again, created];
        (await CountsAsync(api, TestDatabase.TenantA, ana, new() { [Fifteenth] = many }))[Fifteenth].ShouldBe(reopened);

        // SEC-002: from tenant B the same ids are no punches of Ana: every date counts zeros.
        var fromB = await CountsAsync(api, TestDatabase.TenantB, ana, dates);
        fromB.Keys.Order().ShouldBe(counts.Keys.Order());
        fromB.Values.ShouldAllBe(static value => value == PunchCounts.None);
    }

    [Fact]
    public async Task The_presence_of_many_workers_is_their_live_state_their_first_entry_and_their_punches_in_review_of_the_date_only_in_their_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (beto, betoClient) = await WorkerAsync(identity, api);
        var stranger = Guid.NewGuid();
        Guid[] board = [beto, stranger, ana, beto];

        // Ana clocks in at 09:00 and Beto at 09:30. Each worker comes once, in the order of the ids; an id that is no worker of the tenant, off and empty.
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        await RecordAsync(betoClient, clock, Nine + Duration.FromMinutes(30), "ClockIn");
        var morning = await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, Nine + Duration.FromHours(1));
        morning.Select(static row => row.Employee.Value).ShouldBe(new[] { ana, beto, stranger }.Order());
        Of(morning, ana).ShouldBe(new EmployeePresence(EmployeeId.From(ana), LiveWorkStateCode.Working, Nine, 0));
        Of(morning, beto).ShouldBe(new EmployeePresence(EmployeeId.From(beto), LiveWorkStateCode.Working, Nine + Duration.FromMinutes(30), 0));
        Of(morning, stranger).ShouldBe(new EmployeePresence(EmployeeId.From(stranger), LiveWorkStateCode.Off, null, 0));

        // A meal from 13:00: on break.
        await RecordAsync(anaClient, clock, Nine + Duration.FromHours(4), "BreakStart", "Meal");
        Of(await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, Nine + Duration.FromHours(4)), ana).State.ShouldBe(LiveWorkStateCode.OnBreak);

        // Back at 14:00 and a second entry at 14:05, out of sequence: working, the first entry still 09:00, one punch "en revisión".
        await RecordAsync(anaClient, clock, Nine + Duration.FromHours(5), "BreakEnd");
        await RecordAsync(anaClient, clock, Nine + Duration.FromMinutes(305), "ClockIn");
        Of(await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, Nine + Duration.FromMinutes(306)), ana)
            .ShouldBe(new EmployeePresence(EmployeeId.From(ana), LiveWorkStateCode.Working, Nine, 1));

        // The exit at 18:00 (00:00Z of the 16th): off. Its date is the 15th in Mexico City, so the 16th has no punch of Ana.
        await RecordAsync(anaClient, clock, Nine + Duration.FromHours(9), "ClockOut");
        var evening = await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, Nine + Duration.FromHours(9));
        Of(evening, ana).ShouldBe(new EmployeePresence(EmployeeId.From(ana), LiveWorkStateCode.Off, Nine, 1));
        Of(evening, beto).State.ShouldBe(LiveWorkStateCode.Working, "his open workday has not closed yet");
        Of(await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth.PlusDays(1), Nine + Duration.FromHours(9)), ana)
            .ShouldBe(new EmployeePresence(EmployeeId.From(ana), LiveWorkStateCode.Off, null, 0));

        // Two days later Beto never clocked out: his open workday closed without its exit (RN-005), so he is off; his entry of the 15th stays.
        var later = Nine + Duration.FromDays(2);
        Of(await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, later), beto)
            .ShouldBe(new EmployeePresence(EmployeeId.From(beto), LiveWorkStateCode.Off, Nine + Duration.FromMinutes(30), 0));

        // The entry of 09:00 invalidated (RN-020): the first entry is the one of 14:05, real although "en revisión" (D18).
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, entry, "CurrentStatus = 'Invalidated'");
        }

        var corrected = await PresenceAsync(api, TestDatabase.TenantA, board, Fifteenth, later);
        Of(corrected, ana).ShouldBe(new EmployeePresence(EmployeeId.From(ana), LiveWorkStateCode.Off, Nine + Duration.FromMinutes(305), 1));

        // 3,000 workers in one read: one parameter for the states and one for the punches, never one per id.
        List<Guid> many = [.. Enumerable.Range(0, ManyIds - 2).Select(static _ => Guid.NewGuid()), ana, beto];
        var all = await PresenceAsync(api, TestDatabase.TenantA, many, Fifteenth, later);
        all.Count.ShouldBe(ManyIds);
        all.Select(static row => row.Employee.Value).ShouldBe(many.Order());
        Of(all, ana).ShouldBe(Of(corrected, ana));
        Of(all, beto).ShouldBe(Of(corrected, beto));
        all.Count(static row => row.State == LiveWorkStateCode.Off && row.FirstClockIn == null && row.PunchesUnderReview == 0).ShouldBe(ManyIds - 2);

        // SEC-002: from tenant B, Ana and Beto are no workers: off, without an entry and without punches in review, although Beto is working in A.
        (await PresenceAsync(api, TestDatabase.TenantB, board, Fifteenth, Nine + Duration.FromHours(9)))
            .ShouldAllBe(static row => row.State == LiveWorkStateCode.Off && row.FirstClockIn == null && row.PunchesUnderReview == 0);
    }

    private static EmployeePresence Of(IReadOnlyList<EmployeePresence> presence, Guid employee) =>
        presence.Single(row => row.Employee == EmployeeId.From(employee));

    /// <summary>
    /// The exit at 18:00 of the 15th that Ana forgot: proposed at 20:00 by HR in her work site as an <c>AddPunch</c> and accepted by her five minutes later
    /// (RN-162, as in <see cref="CorrectionAcceptanceTests"/>); the punch it created.
    /// </summary>
    private static async Task<Guid> AddedExitAsync(IdentityServer identity, ApiServer api, FieldEncryptionTests.MutableClock clock, Guid employee, HttpClient worker)
    {
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "AddPunch",
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z" },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonText"] = "La trabajadora avisó que salió a las 18:00.",
        });
        clock.Now = Evening + Duration.FromMinutes(5);
        var (status, answer) = await CorrectionAcceptanceTests.AcceptAsync(worker, correction, content, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        return Guid.Parse((string)answer["createdPunchId"]!);
    }

    /// <summary>A web punch at <paramref name="at"/>, with the browser on time; its id.</summary>
    private static async Task<Guid> RecordAsync(HttpClient client, FieldEncryptionTests.MutableClock clock, Instant at, string type, string? breakType = null)
    {
        clock.Now = at;
        var request = Envelope(Guid.CreateVersion7(), type, WallClock(at));
        if (breakType is not null)
        {
            request["envelope"]!["breakType"] = breakType;
        }

        var (status, body) = await PostAsync(client, request);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["punch"]!["punchId"]!);
    }

    private static async Task PunchViewAsync(SqlConnection connection, Guid punch, string set)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE [time].PunchView SET {set} WHERE PunchId = @id;";
        command.Parameters.AddWithValue("@id", punch);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The counts through the public contract, in a tenant scope as Reporting reads them.</summary>
    private static async Task<IReadOnlyDictionary<LocalDate, PunchCounts>> CountsAsync(
        ApiServer api,
        TenantId tenant,
        Guid employee,
        Dictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>().CountPunchesByDateAsync(EmployeeId.From(employee), punchesByDate, Token);
    }

    /// <summary>The presence through the public contract, in a tenant scope as Reporting reads it.</summary>
    private static async Task<IReadOnlyList<EmployeePresence>> PresenceAsync(ApiServer api, TenantId tenant, IEnumerable<Guid> employees, LocalDate day, Instant asOf)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>()
            .GetPresenceAsync([.. employees.Select(EmployeeId.From)], day, asOf, Token);
    }
}
