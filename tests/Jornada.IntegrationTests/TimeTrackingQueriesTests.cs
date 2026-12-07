using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The punches in force of a worker for other modules (BLK-F1-017 part 17a-2; <see cref="ITimeTrackingQueries.GetPunchesInForceAsync"/>): the values in
/// force of 06 ENT-PunchView with when the server received each punch and its type of break, in an interval, read through the public contract in a tenant
/// scope, as the calculation of the workday reads them.
/// </summary>
public sealed class TimeTrackingQueriesTests(SqlServerFixture sql)
{
    // Tuesday 9 September 2031 in Mexico City (UTC−6): 09:00 is 15:00Z.
    private static readonly Instant Nine = Instant.FromUtc(2031, 9, 9, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_punches_of_a_worker_come_with_their_values_in_force_in_the_order_of_their_time_inside_the_interval_and_only_in_his_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (_, otherClient) = await WorkerAsync(identity, api);

        // Ana: entry at 09:00, a meal from 13:00 to 14:00, a second entry at 14:05 (out of sequence: "en revisión") and the exit at 18:00, 00:00Z.
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        var meal = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(4), "BreakStart", "Meal");
        var back = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(5), "BreakEnd");
        var again = await RecordAsync(anaClient, clock, Nine + Duration.FromMinutes(305), "ClockIn");
        var exit = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(9), "ClockOut");
        await RecordAsync(otherClient, clock, Nine + Duration.FromMinutes(30), "ClockIn");
        var day = new Interval(Nine, Nine + Duration.FromHours(9));

        // The start is included and the end is not: the exit at 00:00Z falls out. The other worker never comes.
        (await PunchesAsync(api, TestDatabase.TenantA, ana, day)).ShouldBe([
            new PunchInForce(entry, PunchTypeCode.ClockIn, Nine, Nine, PunchStatusCode.Valid, false, false, null),
            new PunchInForce(meal, PunchTypeCode.BreakStart, At(4, 0), At(4, 0), PunchStatusCode.Valid, false, false, PunchBreakTypeCode.Meal),
            new PunchInForce(back, PunchTypeCode.BreakEnd, At(5, 0), At(5, 0), PunchStatusCode.Valid, false, false, null),
            new PunchInForce(again, PunchTypeCode.ClockIn, At(5, 5), At(5, 5), PunchStatusCode.UnderReview, false, false, null),
        ]);

        // The view changes (06 ENT-PunchView is a projection the application keeps): the return from the meal is invalidated and the exit is corrected to
        // 17:30 by an EmployerResolved correction. The query reads the time in force, so the exit enters the interval with the instant it was received.
        // The start of the meal is corrected to an exit: without a BreakStart in force it has no type of break (RN-026). The entry is reassigned to the
        // workday of the day before (RN-160): the query carries that date.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, back, "CurrentStatus = 'Invalidated'");
            await PunchViewAsync(connection, exit, "EffectiveOccurredAtUtc = '2031-09-09T23:30:00', IsCorrected = 1, IsDisputed = 1");
            await PunchViewAsync(connection, meal, "EffectivePunchType = 'ClockOut', IsCorrected = 1");
            await PunchViewAsync(connection, entry, "WorkdayDate = '2031-09-08', IsCorrected = 1");
        }

        var corrected = await PunchesAsync(api, TestDatabase.TenantA, ana, day);
        corrected.Select(static punch => punch.PunchId).ShouldBe([entry, meal, back, again, exit]);
        corrected[0].ShouldBe(
            new PunchInForce(entry, PunchTypeCode.ClockIn, Nine, Nine, PunchStatusCode.Valid, true, false, null, new LocalDate(2031, 9, 8)),
            "the workday an accepted ReassignWorkdayDate gave it (BLK-F1-019 part 19e-3)");
        corrected[1].ShouldBe(new PunchInForce(meal, PunchTypeCode.ClockOut, At(4, 0), At(4, 0), PunchStatusCode.Valid, true, false, null));
        corrected[2].Status.ShouldBe(PunchStatusCode.Invalidated, "the invalidated ones come too: the calculation leaves them out of the hours (RN-020)");
        corrected[4].ShouldBe(new PunchInForce(exit, PunchTypeCode.ClockOut, At(8, 30), At(9, 0), PunchStatusCode.Valid, true, true, null));

        // An interval that starts after the entry leaves it out; tenant B does not see the punches of Ana; an interval without an end is refused.
        (await PunchesAsync(api, TestDatabase.TenantA, ana, new Interval(Nine + Duration.FromMilliseconds(1), At(4, 1))))
            .Select(static punch => punch.PunchId).ShouldBe([meal]);
        (await PunchesAsync(api, TestDatabase.TenantB, ana, day)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(async () => await PunchesAsync(api, TestDatabase.TenantA, ana, new Interval(Nine, null)));
    }

    private static Instant At(int hours, int minutes) => Nine + Duration.FromHours(hours) + Duration.FromMinutes(minutes);

    /// <summary>A worker of tenant A in Mexico City, remote (the default rule lets the web through).</summary>
    private static async Task<(Guid Employee, HttpClient Client)> WorkerAsync(IdentityServer identity, ApiServer api)
    {
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, worker, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, worker, zone: "America/Mexico_City");
        return (employee, api.CreateClient(await TokenAsync(identity, worker)));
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

    /// <summary>The punches in force through the public contract, in a tenant scope as another module or a job reads them.</summary>
    private static async Task<IReadOnlyList<PunchInForce>> PunchesAsync(ApiServer api, TenantId tenant, Guid employee, Interval interval)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>().GetPunchesInForceAsync(EmployeeId.From(employee), interval, Token);
    }
}
