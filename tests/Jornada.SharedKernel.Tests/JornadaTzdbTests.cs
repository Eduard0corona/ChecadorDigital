using NodaTime;
using NodaTime.TimeZones;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The time-zone database of a process (05 §12): the embedded one unless the host chose another before the first read, and then fixed. Each test uses its
/// own selection, so the database of the process running the tests never changes.
/// </summary>
public sealed class JornadaTzdbTests
{
    [Fact]
    public void Without_a_choice_the_first_read_fixes_the_embedded_database_with_the_cache_NodaTime_shares()
    {
        var selection = new JornadaTzdb.TzdbSelection(static () => TzdbDateTimeZoneSource.Default);

        selection.Provider.ShouldBeSameAs(DateTimeZoneProviders.Tzdb);
        selection.Source.ShouldBeSameAs(TzdbDateTimeZoneSource.Default);
        selection.Use(TzdbDateTimeZoneSource.Default);
        selection.Source.ShouldBeSameAs(TzdbDateTimeZoneSource.Default, "choosing the same database again does nothing");
    }

    [Fact]
    public void A_database_chosen_before_the_first_read_is_the_one_every_zone_comes_from()
    {
        var loaded = LoadEmbeddedCopy();
        var selection = new JornadaTzdb.TzdbSelection(static () => TzdbDateTimeZoneSource.Default);

        selection.Use(loaded);

        selection.Source.ShouldBeSameAs(loaded);
        selection.Provider.ShouldNotBeSameAs(DateTimeZoneProviders.Tzdb);
        selection.Provider.VersionId.ShouldBe(loaded.VersionId);
        selection.Provider["America/Tijuana"].GetUtcOffset(Instant.FromUtc(2027, 7, 1, 0, 0)).ShouldBe(Offset.FromHours(-7));
        selection.Provider.ShouldBeSameAs(selection.Provider, "one cache for the process");
    }

    [Fact]
    public void The_zones_come_from_the_chosen_database_and_not_from_the_embedded_one()
    {
        // The tzdb 2022a is from before the law of 2022: Mexico City still had daylight saving time in it, and Ciudad Juárez did not exist.
        var old = LoadFixture2022a();
        old.TzdbVersion.ShouldBe("2022a");
        var july2027 = Instant.FromUtc(2027, 7, 1, 0, 0);
        var selection = new JornadaTzdb.TzdbSelection(static () => TzdbDateTimeZoneSource.Default);

        selection.Use(old);

        selection.Provider.VersionId.ShouldBe(old.VersionId);
        selection.Provider.VersionId.ShouldNotBe(DateTimeZoneProviders.Tzdb.VersionId);
        selection.Provider["America/Mexico_City"].GetUtcOffset(july2027).ShouldBe(Offset.FromHours(-5), "the daylight saving time of the tzdb 2022a");
        DateTimeZoneProviders.Tzdb["America/Mexico_City"].GetUtcOffset(july2027).ShouldBe(Offset.FromHours(-6), "the embedded tzdb, after the law of 2022");
        selection.Provider.GetZoneOrNull("America/Ciudad_Juarez").ShouldBeNull();
        selection.Provider.Ids.ShouldBe(old.GetIds(), ignoreOrder: true);
    }

    [Fact]
    public void Another_database_after_one_is_in_use_is_refused_and_the_one_in_use_stays()
    {
        var selection = new JornadaTzdb.TzdbSelection(static () => TzdbDateTimeZoneSource.Default);
        _ = selection.Provider["America/Mexico_City"];

        Should.Throw<InvalidOperationException>(() => selection.Use(LoadEmbeddedCopy())).Message.ShouldContain("restarts");
        selection.Source.ShouldBeSameAs(TzdbDateTimeZoneSource.Default);

        var chosen = new JornadaTzdb.TzdbSelection(static () => TzdbDateTimeZoneSource.Default);
        chosen.Use(LoadEmbeddedCopy());
        Should.Throw<InvalidOperationException>(() => chosen.Use(TzdbDateTimeZoneSource.Default));
    }

    /// <summary>The <c>.nzd</c> embedded in NodaTime, read again: a database with the same data and another identity, as one loaded from a file.</summary>
    private static TzdbDateTimeZoneSource LoadEmbeddedCopy()
    {
        using var stream = typeof(DateTimeZoneProviders).Assembly.GetManifestResourceStream("NodaTime.TimeZones.Tzdb.nzd").ShouldNotBeNull();
        return TzdbDateTimeZoneSource.FromStream(stream);
    }

    /// <summary>The real tzdb 2022a of NodaTime (tests/fixtures/tzdb): another version, with other offsets in Mexico, than the embedded one.</summary>
    private static TzdbDateTimeZoneSource LoadFixture2022a()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tzdb2022a.nzd"));
        return TzdbDateTimeZoneSource.FromStream(stream);
    }
}
