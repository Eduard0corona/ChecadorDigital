using System.Collections.ObjectModel;
using NodaTime;
using NodaTime.TimeZones;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// TST-116 (RNF-010, 05 §12): a new time-zone database is loaded only if the suite of the zones of Mexico passes with it; otherwise it is rejected with the
/// reasons. The database embedded in NodaTime is the one in use today, so it passes; each variant below breaks one rule of the table of TST-078.
/// </summary>
public sealed class TzdbValidationTests
{
    private static readonly IDateTimeZoneProvider Embedded = DateTimeZoneProviders.Tzdb;

    [Fact]
    [Trait("TST", "TST-116")]
    public void The_database_in_use_passes_the_suite_of_the_zones_of_Mexico()
    {
        TzdbValidation.Check(TzdbDateTimeZoneSource.Default, 2026, 5).ShouldBeEmpty();
        TzdbValidation.Check(JornadaTzdb.Source, 2026, 5).ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public void The_table_of_the_suite_is_the_table_of_TST_078_and_the_zones_of_Mexico_of_the_database_in_use()
    {
        TzdbValidation.Rules.Keys.Order(StringComparer.Ordinal).ShouldBe(MexicoTimeZones.All.Order(StringComparer.Ordinal));
        TzdbValidation.Rules.Count.ShouldBe(12);
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public void A_database_where_a_border_zone_loses_its_daylight_saving_time_is_rejected()
    {
        var failures = Check(new() { ["America/Tijuana"] = DateTimeZone.ForOffset(Offset.FromHours(-8)) });

        failures.Count.ShouldBe(5, "one failure for each year checked");
        failures.ShouldAllBe(static failure => failure.StartsWith("America/Tijuana ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public void A_database_where_a_zone_without_daylight_saving_time_gets_it_back_is_rejected()
    {
        // Mexico City as it was until 2022: the daylight saving time of Mexico, from the first Sunday of April to the last of October.
        var failures = Check(new() { ["America/Mexico_City"] = Embedded["America/Chicago"] });

        failures.ShouldNotBeEmpty();
        failures.ShouldAllBe(static failure => failure.StartsWith("America/Mexico_City ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public void A_database_where_a_border_zone_changes_on_other_dates_or_with_another_offset_is_rejected()
    {
        // Matamoros with the offsets of Ciudad Juárez: same dates, one hour less.
        Check(new() { ["America/Matamoros"] = Embedded["America/Ciudad_Juarez"] }).ShouldContain(static failure => failure.StartsWith("America/Matamoros 2026", StringComparison.Ordinal));

        // Ojinaga with the dates of Europe (last Sunday of March and of October), on its offsets.
        var europe = Check(new() { ["America/Ojinaga"] = new ShiftedZone(Embedded["Europe/Paris"], Offset.FromHours(-7)) });
        europe.ShouldNotBeEmpty();
        europe.ShouldAllBe(static failure => failure.StartsWith("America/Ojinaga ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public void A_database_with_a_zone_of_Mexico_missing_or_one_not_in_the_table_is_rejected_until_a_person_reviews_it()
    {
        var mexican = MexicoTimeZones.All.Where(static id => id != "America/Bahia_Banderas").Append("America/Nueva_Zona").ToHashSet(StringComparer.Ordinal);
        var failures = TzdbValidation.Check(new Overridden(Embedded, new() { ["America/Bahia_Banderas"] = null }), mexican, 2026, 5);

        failures.ShouldBe(
        [
            "America/Nueva_Zona: a zone of Mexico not in the table of TST-078.",
            "America/Bahia_Banderas: no longer a zone of Mexico in zone1970.tab.",
            "America/Bahia_Banderas: missing.",
        ]);
    }

    private static IReadOnlyList<string> Check(Dictionary<string, DateTimeZone?> overrides) =>
        TzdbValidation.Check(new Overridden(Embedded, overrides), MexicoTimeZones.All, 2026, 5);

    /// <summary>The zones of the database in use with some of them replaced or removed (null).</summary>
    private sealed class Overridden(IDateTimeZoneProvider inner, Dictionary<string, DateTimeZone?> overrides) : IDateTimeZoneProvider
    {
        public string VersionId => inner.VersionId + " (test)";

        public ReadOnlyCollection<string> Ids => new([.. inner.Ids.Where(id => !overrides.TryGetValue(id, out var zone) || zone is not null)]);

        public DateTimeZone this[string id] => GetZoneOrNull(id) ?? throw new DateTimeZoneNotFoundException(id);

        public DateTimeZone GetSystemDefault() => inner.GetSystemDefault();

        public DateTimeZone? GetZoneOrNull(string id) => overrides.TryGetValue(id, out var zone) ? zone : inner.GetZoneOrNull(id);
    }

    /// <summary>A zone with the transitions of another one and its offsets moved by a fixed amount.</summary>
    private sealed class ShiftedZone(DateTimeZone inner, Offset shift) : DateTimeZone(inner.Id + " shifted", false, inner.MinOffset + shift, inner.MaxOffset + shift)
    {
        public override ZoneInterval GetZoneInterval(Instant instant)
        {
            var interval = inner.GetZoneInterval(instant);
            return new ZoneInterval(
                interval.Name,
                interval.HasStart ? interval.Start : null,
                interval.HasEnd ? interval.End : null,
                interval.WallOffset + shift,
                interval.Savings);
        }
    }
}
