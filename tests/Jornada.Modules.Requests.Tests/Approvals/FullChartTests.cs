using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The chart the opening reads after the cutover (BLK-F2-004 part 4i-3b-1, <c>SUPUESTO</c> 224; MAJOR 5107336722 of the review of #599 and recommendation
/// of the authorized assistant, comment 8248616210): the whole chain above the worker, never cut at the first manager without a conflict, and unknown data
/// (an adscription that does not resolve, a person outside the tenant, a cycle, a failed read) fails closed instead of being read as A-2.
/// </summary>
public sealed class FullChartTests
{
    // 12:00 of 17 January 2027 in Mexico City.
    private static readonly Instant At = Instant.FromUtc(2027, 1, 17, 18, 0);

    private static readonly Dictionary<EmployeeId, EmployeePlacements?> Placed = new()
    {
        [W] = Placement(W, new LocalDate(2026, 1, 1)),
        [M] = Placement(M, new LocalDate(2026, 1, 1)),
        [G] = Placement(G, new LocalDate(2026, 1, 1)),
    };

    [Fact]
    public async Task SUPUESTO_224_the_chart_is_the_whole_chain_up_to_a_person_placed_that_day_without_a_manager()
    {
        var chart = await ChartAsync(new() { [W] = M, [M] = G }, Placed);

        (chart.ManagerOf(W), chart.ManagerOf(M), chart.ManagerOf(G)).ShouldBe((M, G, null), "G is placed that day and has no manager: A-2 above G");

        // The worker placed that day without a manager has an empty chart (A-2: HR), as before.
        (await ChartAsync([], Placed)).ManagerOf(W).ShouldBeNull();
    }

    [Fact]
    public async Task SUPUESTO_224_a_person_without_a_manager_whose_adscription_does_not_resolve_fails_closed_and_is_never_read_as_HR()
    {
        // Control of the same shape: G placed since 2026 ends the chain (above).
        // An adscription that ended before the day (ValidTo exclusive, on the day itself too) is unknown as well (MAJOR 5107485168 and 5107487169 of #599).
        foreach (var unknown in new EmployeePlacements?[]
                 {
                     null, Placement(G, new LocalDate(2027, 1, 18)), Placement(G), Placement(G, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 10)),
                     Placement(G, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 17)),
                 })
        {
            var placements = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [G] = unknown };
            var refused = await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = M, [M] = G }, placements));
            refused.Message.ShouldBe("A person of the chain of managers has no adscription that resolves at the instant of the subject; the route is not frozen.");
        }

        // The worker too: a worker whose adscription does not resolve is unknown, not A-2.
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync([], new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [W] = Placement(W) }));
        await Should.ThrowAsync<InvalidOperationException>(
            () => ChartAsync([], new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [W] = Placement(W, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 10)) }),
            "the adscription of the worker ended before the day");

        // Control of the same shape: an adscription that ends after the day still covers it, so G ends the chain (A-2 above G).
        var open = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [G] = Placement(G, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 18)) };
        (await ChartAsync(new() { [W] = M, [M] = G }, open)).ManagerOf(G).ShouldBeNull();
    }

    [Fact]
    public async Task SUPUESTO_224_the_day_of_an_adscription_is_the_local_date_in_its_zone_not_the_UTC_date()
    {
        // Review 5107519218 of #599: 21:00 of 17 January in Mexico City is 03:00 UTC of the 18th. G adscribed until the 18th (exclusive) still is on the
        // 17th in its zone, so the chain ends at G (A-2 above G); the UTC date would read it as ended and fail closed.
        var evening = Instant.FromUtc(2027, 1, 18, 3, 0);
        var managers = new Dictionary<EmployeeId, EmployeeId> { [W] = M, [M] = G };
        var untilEighteenth = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [G] = Placement(G, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 18)) };
        (await ChartAsync(managers, untilEighteenth, evening)).ManagerOf(G).ShouldBeNull();

        // Control of the same shape: until the 17th (exclusive) it ended before the local day, and fails closed.
        var untilSeventeenth = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [G] = Placement(G, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 17)) };
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(managers, untilSeventeenth, evening));
    }

    [Fact]
    public async Task SUPUESTO_224_every_link_is_accredited_before_its_edge_a_manager_or_worker_with_an_ended_adscription_and_a_manager_fails_closed()
    {
        // Recommendation of the authorized assistant, comment 8249225527: GetDirectManagerAsync may answer a manager for a person whose adscription ended
        // (it reads the latest one that started); the edge is accepted only when that person is placed that day. M ended before the day with M→G in force:
        var managers = new Dictionary<EmployeeId, EmployeeId> { [W] = M, [M] = G };
        var endedM = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [M] = Placement(M, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 10)) };
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(managers, endedM));

        // The worker ended too, with a manager in force:
        var endedW = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [W] = Placement(W, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 10)) };
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(managers, endedW));

        // A later adscription that already started covers the day even if an earlier one ended: the latest one counts, as GetDirectManagerAsync reads it.
        var moved = new Dictionary<EmployeeId, EmployeePlacements?>(Placed)
        {
            [M] = new EmployeePlacements(M, [], [
                new AdscriptionPeriod(Guid.NewGuid(), "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 6, 1)),
                new AdscriptionPeriod(Guid.NewGuid(), "America/Mexico_City", new LocalDate(2026, 6, 1), null)], [], [], []),
        };
        (await ChartAsync(managers, moved)).ManagerOf(M).ShouldBe(G);

        // Controls of the same shape: in force (until after the day, and at the local limit 21:00 of the 17th = 03:00 UTC of the 18th), the chain is W→M→G.
        var inForce = new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [M] = Placement(M, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 18)) };
        var chart = await ChartAsync(managers, inForce);
        (chart.ManagerOf(W), chart.ManagerOf(M), chart.ManagerOf(G)).ShouldBe((M, G, null));
        (await ChartAsync(managers, inForce, Instant.FromUtc(2027, 1, 18, 3, 0))).ManagerOf(M).ShouldBe(G, "the local day is still the 17th");
        await Should.ThrowAsync<InvalidOperationException>(
            () => ChartAsync(managers, new Dictionary<EmployeeId, EmployeePlacements?>(Placed) { [M] = Placement(M, new LocalDate(2026, 1, 1), new LocalDate(2027, 1, 17)) }, Instant.FromUtc(2027, 1, 18, 3, 0)),
            "ended the 17th in the local day");
    }

    [Fact]
    public async Task SUPUESTO_224_a_chain_that_closes_a_cycle_or_a_failed_read_fails_closed()
    {
        var cycle = await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = M, [M] = G, [G] = M }, Placed));
        cycle.Message.ShouldBe("The chain of managers closes a cycle at the instant of the subject; the route is not frozen.");
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = M, [M] = W }, Placed), "back to the worker");

        // A read that fails is not a chart without a manager: it throws, and the delivery is retried.
        await Should.ThrowAsync<TimeoutException>(() => OpenApprovalConsumer.FullChartAsync(
            W, At, person => person == M ? throw new TimeoutException() : ValueTask.FromResult<EmployeeId?>(M), person => ValueTask.FromResult(Placed[person])));
    }

    private static Task<OrgChart> ChartAsync(
        Dictionary<EmployeeId, EmployeeId> managers, Dictionary<EmployeeId, EmployeePlacements?> placements, Instant? at = null) =>
        OpenApprovalConsumer.FullChartAsync(
            W,
            at ?? At,
            person => ValueTask.FromResult<EmployeeId?>(managers.TryGetValue(person, out var manager) ? manager : null),
            person => ValueTask.FromResult(placements.GetValueOrDefault(person)));

    // A person adscribed in Mexico City from the date given until the end given (exclusive); without a start, never adscribed.
    private static EmployeePlacements Placement(EmployeeId employee, LocalDate? from = null, LocalDate? to = null) =>
        new(employee, [], from is { } first ? [new AdscriptionPeriod(Guid.NewGuid(), "America/Mexico_City", first, to)] : [], [], [], []);
}
