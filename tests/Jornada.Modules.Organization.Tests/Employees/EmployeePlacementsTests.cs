using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>The direct manager of a worker on a date (ENT-ManagerAssignment, D38; BLK-F1-032 part 32b-1): first day inclusive, last day exclusive.</summary>
public sealed class EmployeePlacementsTests
{
    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    private static readonly EmployeeId Bruno = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000b1"));

    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));

    [Fact]
    public void D38_the_manager_of_a_date_is_the_one_whose_validity_covers_it_and_none_before_the_first_or_in_a_gap()
    {
        var placements = new EmployeePlacements(
            Ana,
            [],
            [],
            [],
            [],
            [
                new ManagerPeriod(Bruno, new LocalDate(2027, 1, 4), new LocalDate(2027, 3, 9)),
                new ManagerPeriod(Carla, new LocalDate(2027, 3, 15), null),
            ]);

        placements.ManagerOn(new LocalDate(2027, 1, 3)).ShouldBeNull("before the first assignment");
        placements.ManagerOn(new LocalDate(2027, 1, 4)).ShouldBe(Bruno, "the first day counts");
        placements.ManagerOn(new LocalDate(2027, 3, 8)).ShouldBe(Bruno);
        placements.ManagerOn(new LocalDate(2027, 3, 9)).ShouldBeNull("the last day of a validity does not count, and nobody follows until the 15th");
        placements.ManagerOn(new LocalDate(2027, 3, 15)).ShouldBe(Carla);
        placements.ManagerOn(new LocalDate(2030, 1, 1)).ShouldBe(Carla, "an open validity has no end");
    }

    [Fact]
    public void A_worker_without_assignments_has_no_manager()
    {
        new EmployeePlacements(Ana, [], [], [], [], []).ManagerOn(new LocalDate(2027, 3, 10)).ShouldBeNull();
    }
}
