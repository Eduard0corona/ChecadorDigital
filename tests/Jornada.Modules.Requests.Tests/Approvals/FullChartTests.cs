using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The chart the opening reads after the cutover (BLK-F2-004 part 4i-3b-1, <c>SUPUESTO</c> 224 and 271; MAJOR 5107336722 of the review of #599,
/// recommendations of the authorized assistant 8248616210, 8249225527 and 8251795516): the whole chain above the worker, never cut at the first manager
/// without a conflict, over the reading of Organization for each link. A person placed without a manager ends it (A-2); a person the reading does not place
/// (no adscription in force at the instant, outside the tenant), a cycle or a failed read fails closed instead of being read as A-2. Which adscription is
/// in force and on which local date is the rule of Organization (<c>DirectManagerReadingTests</c>, <c>AdscriptionInForceTests</c>), not of Requests.
/// </summary>
public sealed class FullChartTests
{
    private static readonly Guid Adscription = Guid.NewGuid();
    private static readonly LocalDate Day = new(2027, 1, 17);

    [Fact]
    public async Task SUPUESTO_224_the_chart_is_the_whole_chain_up_to_a_person_placed_that_day_without_a_manager()
    {
        var chart = await ChartAsync(new() { [W] = Boss(M), [M] = Boss(G), [G] = Alone() });

        (chart.ManagerOf(W), chart.ManagerOf(M), chart.ManagerOf(G)).ShouldBe((M, G, null), "G is placed that day and has no manager: A-2 above G");

        // The worker placed that day without a manager has an empty chart (A-2: HR), as before.
        (await ChartAsync(new() { [W] = Alone() })).ManagerOf(W).ShouldBeNull();
    }

    [Fact]
    public async Task SUPUESTO_271_a_link_the_reading_does_not_place_fails_closed_and_is_never_read_as_HR()
    {
        // Each link in turn: the worker, the manager and the one above. Nothing accredited is unknown data, not A-2 (an adscription that ended or has not
        // started, a real gap between two, a person outside the tenant: Organization folds them into NotPlaced).
        foreach (var unknown in new[] { W, M, G })
        {
            var readings = new Dictionary<EmployeeId, DirectManagerReading> { [W] = Boss(M), [M] = Boss(G), [G] = Alone(), [unknown] = DirectManagerReading.NotPlaced };
            var refused = await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(readings), $"{unknown} not placed");
            refused.Message.ShouldBe("A person of the chain of managers has no adscription that resolves at the instant of the subject; the route is not frozen.");
        }

        // A person the reading never gives (outside the tenant, no row at all) is the same.
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = Boss(M) }));

        // A reading that says Manager without naming one is not trusted either.
        await Should.ThrowAsync<InvalidOperationException>(
            () => ChartAsync(new() { [W] = new DirectManagerReading(DirectManagerStanding.Manager, Adscription, Day, Guid.NewGuid(), null) }));

        // Control of the same shape: the same chain with every link placed opens W→M→G, A-2 above G.
        var chart = await ChartAsync(new() { [W] = Boss(M), [M] = Boss(G), [G] = Alone() });
        (chart.ManagerOf(W), chart.ManagerOf(M), chart.ManagerOf(G)).ShouldBe((M, G, null));
    }

    [Fact]
    public async Task SUPUESTO_271_each_link_is_read_once_and_the_edge_is_the_one_of_that_same_reading()
    {
        // The compuerta (p) of #599, per person: the edge and its accreditation come from one reading (one statement in Organization), never from a second
        // read of the placements that could see another version. Each person is read exactly once.
        var reads = new List<EmployeeId>();
        var readings = new Dictionary<EmployeeId, DirectManagerReading> { [W] = Boss(M), [M] = Boss(G), [G] = Alone() };
        await OpenApprovalConsumer.FullChartAsync(W, person =>
        {
            reads.Add(person);
            return ValueTask.FromResult(readings[person]);
        });

        reads.ShouldBe([W, M, G]);
    }

    [Fact]
    public async Task SUPUESTO_224_a_chain_that_closes_a_cycle_or_a_failed_read_fails_closed()
    {
        var cycle = await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = Boss(M), [M] = Boss(G), [G] = Boss(M) }));
        cycle.Message.ShouldBe("The chain of managers closes a cycle at the instant of the subject; the route is not frozen.");
        await Should.ThrowAsync<InvalidOperationException>(() => ChartAsync(new() { [W] = Boss(M), [M] = Boss(W) }), "back to the worker");

        // A read that fails is not a chart without a manager: it throws, and the delivery is retried.
        await Should.ThrowAsync<TimeoutException>(() => OpenApprovalConsumer.FullChartAsync(
            W, person => person == M ? throw new TimeoutException() : ValueTask.FromResult(Boss(M))));
    }

    private static Task<OrgChart> ChartAsync(Dictionary<EmployeeId, DirectManagerReading> readings) =>
        OpenApprovalConsumer.FullChartAsync(W, person => ValueTask.FromResult(readings.GetValueOrDefault(person, DirectManagerReading.NotPlaced)));

    private static DirectManagerReading Boss(EmployeeId manager) => DirectManagerReading.WithManager(Adscription, Day, Guid.NewGuid(), manager);

    private static DirectManagerReading Alone() => DirectManagerReading.WithoutManager(Adscription, Day);
}
