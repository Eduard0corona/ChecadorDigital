using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Regulatory;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>
/// RN-243 treats the instrument of the STPS as one version: <see cref="RegistrationRules"/> reads its keys from one snapshot of the catalogue, so a
/// refresh or a publication between two reads never mixes two versions into an answer that was never in force (MAJOR of #100; RN-222).
/// </summary>
public sealed class RegistrationRulesTests
{
    private static readonly LocalDate Day = new(2028, 1, 15);

    private static readonly EmployerRegistrationProfile Micro = new(8, null, "461110", LaborJurisdiction.Federal);

    /// <summary>The seed of 01 §5.3: no instrument yet, the default date and the legal minimum of concepts.</summary>
    private static readonly IReadOnlyList<LegalParameterValue> Seed =
    [
        Value("stps_rules_version", "null", "LFT-2026-05"),
        Value("registration_mandatory_from", "\"2027-01-01\"", "LFT-2026-05"),
        Value("registration_size_band_schedule", "null", "LFT-2026-05"),
        Value("registration_grace_period_days", "null", "LFT-2026-05"),
        Value("registration_min_fields", """["start","end"]""", "LFT-2026-05"),
    ];

    /// <summary>The instrument of CP-37 published over the seed: micro employers obliged from 2028-01-01 with 60 days of grace.</summary>
    private static readonly IReadOnlyList<LegalParameterValue> Instrument =
    [
        Value("stps_rules_version", "\"DOF-PRUEBA-2027-10-01\"", "STPS-PRUEBA-CP37"),
        Value("registration_mandatory_from", "\"2027-01-01\"", "STPS-PRUEBA-CP37"),
        Value(
            "registration_size_band_schedule",
            """{"sizeBands":[{"band":"micro","maxWorkers":10},{"band":"large","maxWorkers":null}],"schedule":[{"sizeBands":["micro"],"scianPrefixes":null,"jurisdiction":null,"mandatoryFrom":"2028-01-01"}]}""",
            "STPS-PRUEBA-CP37"),
        Value("registration_grace_period_days", "60", "STPS-PRUEBA-CP37"),
        Value("registration_min_fields", """["start","end","breaks"]""", "STPS-PRUEBA-CP37"),
    ];

    [Fact]
    [Trait("TST", "TST-037")]
    public async Task RN_243_the_instrument_is_read_from_one_snapshot_even_when_the_catalogue_is_published_between_two_reads()
    {
        // The catalogue serves the seed on its first read and the instrument afterwards: a read per key would take the reference of one and the
        // schedule of the other.
        var before = await new RegistrationRules(new ReloadingCatalog(Seed, Instrument)).GetObligationAsync(Micro, Day, CancellationToken.None);

        before.StpsRulesVersion.ShouldBeNull();
        before.MandatoryFrom.ShouldBe(new LocalDate(2027, 1, 1));
        before.MinFields.ShouldBe(["start", "end"]);
        before.ParameterIds.ShouldBe(Seed.Select(static value => value.ParameterId), ignoreOrder: true);

        var after = await new RegistrationRules(new ReloadingCatalog(Instrument, Seed)).GetObligationAsync(Micro, Day, CancellationToken.None);

        after.StpsRulesVersion.ShouldBe("DOF-PRUEBA-2027-10-01");
        after.MandatoryFrom.ShouldBe(new LocalDate(2028, 1, 1), "the schedule of the same version as the reference");
        after.Phase.ShouldBe(RegistrationPhase.Grace);
        after.MinFields.ShouldBe(["start", "end", "breaks"]);
        after.ParameterIds.ShouldBe(Instrument.Select(static value => value.ParameterId), ignoreOrder: true);
    }

    private static LegalParameterValue Value(string key, string json, string set) =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement.Clone(), new LocalDate(2026, 5, 1), null, LegalLevel.Stps, ImprovementDirection.None, "LFT 132 fr. XXXIV", set);

    /// <summary>A catalogue whose first read (of any kind) sees <paramref name="first"/> and every later read <paramref name="then"/>: a publication in between.</summary>
    private sealed class ReloadingCatalog(IReadOnlyList<LegalParameterValue> first, IReadOnlyList<LegalParameterValue> then) : ILegalParameters
    {
        private int _reads;

        public Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken) =>
            Task.FromResult(Next().SingleOrDefault(value => value.Key == key));

        public Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken) => Task.FromResult(Next());

        public Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken) => throw new NotSupportedException();

        private IReadOnlyList<LegalParameterValue> Next() => Interlocked.Increment(ref _reads) == 1 ? first : then;
    }
}
