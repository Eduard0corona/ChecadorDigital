using Jornada.Modules.Organization.Employees;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>
/// The adscription in force at an instant and its local date (<c>OrganizationQueries.InForce</c>), the one rule of <c>GetPunchContextAsync</c> and
/// <c>GetDirectManagerAsync</c> (SUPUESTO 271; D18): the last one started in its own zone; one ended in its zone only with a successor from that day that
/// has not started in its own zone yet, on its last day; otherwise none.
/// </summary>
public sealed class AdscriptionInForceTests
{
    private const string Cancun = "America/Cancun";
    private const string Tijuana = "America/Tijuana";
    private const string MexicoCity = "America/Mexico_City";

    [Fact]
    public void SUPUESTO_271_without_any_adscription_or_with_none_started_yet_there_is_none_and_nothing_throws()
    {
        OrganizationQueries.InForce([], Instant.FromUtc(2026, 12, 3, 18, 0)).ShouldBeNull("CI 28255c3: an empty sequence of value tuples made MaxBy throw");
        OrganizationQueries.InForce([Of(MexicoCity, 2027, 1, 1, null)], Instant.FromUtc(2026, 12, 3, 18, 0)).ShouldBeNull("it starts later");
    }

    [Fact]
    public void SUPUESTO_271_an_adscription_ended_in_its_zone_without_a_successor_gives_none_with_ValidTo_exclusive_in_the_local_day()
    {
        var ended = Of(MexicoCity, 2026, 1, 5, new LocalDate(2026, 12, 3));
        OrganizationQueries.InForce([ended], Instant.FromUtc(2026, 12, 3, 5, 30)).ShouldBe((ended, new LocalDate(2026, 12, 2)), "23:30 of the 2nd in Mexico City");
        OrganizationQueries.InForce([ended], Instant.FromUtc(2026, 12, 3, 6, 30)).ShouldBeNull("00:30 of the 3rd: ValidTo is exclusive");
        OrganizationQueries.InForce([Of(MexicoCity, 2026, 1, 5, new LocalDate(2026, 11, 20))], Instant.FromUtc(2026, 12, 3, 18, 0)).ShouldBeNull("ended before");
    }

    [Fact]
    public void D18_between_the_two_midnights_of_a_change_toward_the_west_the_old_one_goes_on_on_its_last_day_and_toward_the_east_the_new_one_counts()
    {
        var oldCancun = Of(Cancun, 2026, 1, 5, new LocalDate(2026, 12, 1));
        var newTijuana = Of(Tijuana, 2026, 12, 1, null);
        var betweenMidnights = Instant.FromUtc(2026, 12, 1, 5, 30);
        OrganizationQueries.InForce([oldCancun, newTijuana], betweenMidnights).ShouldBe((oldCancun, new LocalDate(2026, 11, 30)));
        OrganizationQueries.InForce([oldCancun, newTijuana], Instant.FromUtc(2026, 12, 1, 8, 30)).ShouldBe((newTijuana, new LocalDate(2026, 12, 1)));

        // Control of the same shape without the successor: a real gap, none.
        OrganizationQueries.InForce([oldCancun], betweenMidnights).ShouldBeNull();

        var oldTijuana = Of(Tijuana, 2026, 1, 5, new LocalDate(2026, 12, 1));
        var newCancun = Of(Cancun, 2026, 12, 1, null);
        OrganizationQueries.InForce([oldTijuana, newCancun], betweenMidnights).ShouldBe((newCancun, new LocalDate(2026, 12, 1)));
    }

    private static OrganizationQueries.Adscription Of(string zone, int year, int month, int day, LocalDate? validTo) =>
        new(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(year, month, day), validTo?.ToDateOnly(), zone, "Centro", null);
}
