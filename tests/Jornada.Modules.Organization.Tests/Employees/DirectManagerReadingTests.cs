using Jornada.Application;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>
/// The reading of the direct manager with what accredits it (<see cref="IOrganizationQueries.ReadDirectManagerAsync"/>; <c>SUPUESTO</c> 271; RN-200, A-2;
/// comment 8251795516 on #600): one statement for the adscriptions and the assignments of one person, and three answers that are never folded together:
/// a manager, placed without one (A-2), and nothing accredited.
/// </summary>
public sealed class DirectManagerReadingTests
{
    private static readonly EmployeeId Bruno = EmployeeId.From(Guid.Parse("0193a1b2-0000-7000-8000-0000000000b1"));
    private static readonly EmployeeId Carla = EmployeeId.From(Guid.Parse("0193a1b2-0000-7000-8000-0000000000c1"));

    [Fact]
    public void SUPUESTO_271_the_adscriptions_and_the_assignments_of_the_person_are_read_in_one_statement_of_the_tenant()
    {
        using var context = new OrganizationDbContext(
            new DbContextOptionsBuilder<OrganizationDbContext>().UseSqlServer("Server=unreachable.invalid;Connect Timeout=1").Options, new Tenant());
        var sql = OrganizationQueries.DirectManagerRows(context, Guid.NewGuid()).ToQueryString();

        // One statement (compuerta (p) of #599, per person): under RCSI it reads one version of both tables, so the date of the adscription and the
        // assignment of that date cannot come from two moments. A split query would be two statements.
        sql.Split(';', StringSplitOptions.RemoveEmptyEntries).Count(static part => part.Contains("SELECT", StringComparison.Ordinal)).ShouldBe(1, sql);
        sql.ShouldContain("[EmployeeAssignment]", Case.Sensitive);
        sql.ShouldContain("[ManagerAssignment]", Case.Sensitive);
        sql.ShouldContain("[WorkSite]", Case.Sensitive);
        sql.ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
    }

    [Fact]
    public void SUPUESTO_271_without_an_adscription_in_force_nothing_is_accredited_even_with_an_assignment_in_force()
    {
        var ended = Adscription("America/Mexico_City", new(2026, 1, 5), new LocalDate(2026, 11, 20));
        var managers = new[] { Manager(Bruno, new(2026, 3, 1), null) };

        OrganizationQueries.DirectManagerOn([], managers, Noon).ShouldBe(DirectManagerReading.NotPlaced, "no adscription");
        OrganizationQueries.DirectManagerOn([ended], managers, Noon).ShouldBe(DirectManagerReading.NotPlaced, "ended before the day: never read as A-2");
        OrganizationQueries.DirectManagerOn([Adscription("America/Mexico_City", new(2027, 1, 1), null)], managers, Noon)
            .ShouldBe(DirectManagerReading.NotPlaced, "not started yet");
    }

    [Fact]
    public void SUPUESTO_271_placed_without_a_manager_is_A_2_with_the_adscription_and_the_date_and_with_one_it_carries_the_assignment()
    {
        var placed = Adscription("America/Mexico_City", new(2026, 1, 5), null);
        var bruno = Manager(Bruno, new(2026, 3, 1), new DateOnly(2026, 12, 3));
        var carla = Manager(Carla, new(2026, 12, 3), null);

        OrganizationQueries.DirectManagerOn([placed], [], Noon).ShouldBe(DirectManagerReading.WithoutManager(placed.Id, new LocalDate(2026, 12, 3)));
        OrganizationQueries.DirectManagerOn([placed], [bruno, carla], Noon).ShouldBe(DirectManagerReading.WithManager(placed.Id, new LocalDate(2026, 12, 3), carla.Id, Carla));

        // The day is the local one: at 05:30 UTC of the 3rd it is still the 2nd in Mexico City, Bruno's last day.
        OrganizationQueries.DirectManagerOn([placed], [bruno, carla], Instant.FromUtc(2026, 12, 3, 5, 30))
            .ShouldBe(DirectManagerReading.WithManager(placed.Id, new LocalDate(2026, 12, 2), bruno.Id, Bruno));

        // An assignment that ended before the day (ValidTo exclusive) is no manager: placed, A-2.
        OrganizationQueries.DirectManagerOn([placed], [bruno], Noon).ShouldBe(DirectManagerReading.WithoutManager(placed.Id, new LocalDate(2026, 12, 3)));
    }

    [Fact]
    public void D18_between_the_two_midnights_of_a_change_toward_the_west_the_reading_is_the_one_of_the_last_day_of_the_old_adscription()
    {
        // Cancún (UTC−5) → Tijuana (UTC−8) from 1-dec; Bruno until 30-nov, Carla from 1-dec. At 05:30 UTC: 00:30 of the 1st in Cancún, 21:30 of 30-nov in
        // Tijuana: the old one goes on, on 30-nov, with Bruno. A check of "covers the day" alone would accredit nothing here.
        var cancun = Adscription("America/Cancun", new(2026, 1, 5), new LocalDate(2026, 12, 1));
        var tijuana = Adscription("America/Tijuana", new(2026, 12, 1), null);
        var bruno = Manager(Bruno, new(2026, 3, 1), new DateOnly(2026, 12, 1));
        var carla = Manager(Carla, new(2026, 12, 1), null);

        OrganizationQueries.DirectManagerOn([cancun, tijuana], [bruno, carla], Instant.FromUtc(2026, 12, 1, 5, 30))
            .ShouldBe(DirectManagerReading.WithManager(cancun.Id, new LocalDate(2026, 11, 30), bruno.Id, Bruno));
        OrganizationQueries.DirectManagerOn([cancun, tijuana], [bruno, carla], Instant.FromUtc(2026, 12, 1, 8, 0))
            .ShouldBe(DirectManagerReading.WithManager(tijuana.Id, new LocalDate(2026, 12, 1), carla.Id, Carla), "exactly 00:00 of the 1st in Tijuana");
        OrganizationQueries.DirectManagerOn([cancun, tijuana], [bruno, carla], Instant.FromUtc(2026, 12, 1, 7, 59, 59))
            .ShouldBe(DirectManagerReading.WithManager(cancun.Id, new LocalDate(2026, 11, 30), bruno.Id, Bruno), "one second before");

        // Control of the same shape without the successor: a real gap accredits nothing.
        OrganizationQueries.DirectManagerOn([cancun], [bruno, carla], Instant.FromUtc(2026, 12, 1, 5, 30)).ShouldBe(DirectManagerReading.NotPlaced);
    }

    // Noon of 3 December 2026 in Mexico City.
    private static Instant Noon => Instant.FromUtc(2026, 12, 3, 18, 0);

    private static OrganizationQueries.Adscription Adscription(string zone, DateOnly from, LocalDate? to) =>
        new(Guid.NewGuid(), Guid.NewGuid(), from, to?.ToDateOnly(), zone, "Centro", null);

    private static OrganizationQueries.ManagerRow Manager(EmployeeId manager, DateOnly from, DateOnly? to) => new(Guid.NewGuid(), manager.Value, from, to);

    private sealed class Tenant : ITenantContext
    {
        public TenantId? TenantId => Jornada.SharedKernel.TenantId.From(Guid.Parse("0193a1b2-0000-7000-8000-00000000000a"));
    }
}
