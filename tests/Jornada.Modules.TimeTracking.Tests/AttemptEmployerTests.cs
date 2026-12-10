using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The employer an attempt without a labour relation in force is chained under (RF-MAR-001 CA3, SUPUESTO of Q8): the relation nearest the attempt, on the
/// date of the zone of the work site.
/// </summary>
public sealed class AttemptEmployerTests
{
    private static readonly Guid Alfa = Guid.CreateVersion7();

    private static readonly Guid Beta = Guid.CreateVersion7();

    private static readonly Guid Site = Guid.CreateVersion7();

    [Fact]
    public void After_a_termination_the_attempt_is_of_the_employer_the_worker_was_terminated_from()
    {
        var placements = Placements(
            [new EmploymentPeriod(Guid.CreateVersion7(), Alfa, new LocalDate(2026, 1, 1), new LocalDate(2026, 11, 15))],
            [new AdscriptionPeriod(Site, "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 11, 16))]);

        AttemptEmployer.Of(placements, Instant.FromUtc(2026, 11, 20, 15, 0)).ShouldBe(Alfa);
    }

    [Fact]
    public void Between_two_relations_it_is_of_the_last_one_that_started_and_before_the_first_hire_of_the_first_one()
    {
        var placements = Placements(
            [
                new EmploymentPeriod(Guid.CreateVersion7(), Alfa, new LocalDate(2026, 1, 1), new LocalDate(2026, 5, 31)),
                new EmploymentPeriod(Guid.CreateVersion7(), Beta, new LocalDate(2026, 9, 1), null),
            ],
            [
                new AdscriptionPeriod(Site, "America/Mexico_City", new LocalDate(2026, 1, 1), new LocalDate(2026, 6, 1)),
                new AdscriptionPeriod(Site, "America/Mexico_City", new LocalDate(2026, 9, 1), null),
            ]);

        AttemptEmployer.Of(placements, Instant.FromUtc(2026, 7, 15, 15, 0)).ShouldBe(Alfa, "the gap between the two: the one that ended");
        AttemptEmployer.Of(placements, Instant.FromUtc(2025, 12, 31, 15, 0)).ShouldBe(Alfa, "before the first hire: the first one");
        AttemptEmployer.Of(placements, Instant.FromUtc(2026, 9, 1, 15, 0)).ShouldBe(Beta);
    }

    [Fact]
    public void The_date_is_the_one_of_the_zone_of_the_work_site()
    {
        // Hired by Beta on 1-sep at a work site in Tijuana (UTC−7 in September, with daylight time): at 06:30 UTC of that day it is still 31-aug there.
        var placements = Placements(
            [
                new EmploymentPeriod(Guid.CreateVersion7(), Alfa, new LocalDate(2026, 1, 1), new LocalDate(2026, 5, 31)),
                new EmploymentPeriod(Guid.CreateVersion7(), Beta, new LocalDate(2026, 9, 1), null),
            ],
            [
                new AdscriptionPeriod(Site, "America/Tijuana", new LocalDate(2026, 1, 1), new LocalDate(2026, 6, 1)),
                new AdscriptionPeriod(Site, "America/Tijuana", new LocalDate(2026, 9, 1), null),
            ]);

        AttemptEmployer.Of(placements, Instant.FromUtc(2026, 9, 1, 6, 30)).ShouldBe(Alfa);
        AttemptEmployer.Of(placements, Instant.FromUtc(2026, 9, 1, 7, 30)).ShouldBe(Beta);
    }

    [Fact]
    public void Without_a_relation_or_an_adscription_there_is_no_employer()
    {
        AttemptEmployer.Of(Placements([], [new AdscriptionPeriod(Site, "America/Mexico_City", new LocalDate(2026, 1, 1), null)]), Instant.FromUtc(2026, 3, 1, 0, 0))
            .ShouldBeNull();
        AttemptEmployer.Of(Placements([new EmploymentPeriod(Guid.CreateVersion7(), Alfa, new LocalDate(2026, 1, 1), null)], []), Instant.FromUtc(2026, 3, 1, 0, 0))
            .ShouldBeNull();
    }

    private static EmployeePlacements Placements(IReadOnlyList<EmploymentPeriod> employments, IReadOnlyList<AdscriptionPeriod> adscriptions) =>
        new(EmployeeId.From(Guid.CreateVersion7()), employments, adscriptions, [], [], []);
}
