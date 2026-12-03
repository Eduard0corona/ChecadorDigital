using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>
/// RN-240–243 over the fictitious instrument of CP-37 (<c>tests/fixtures/regulatory/stps-prueba-cp37.json</c>): micro employers (≤ 10) obliged from
/// 1-ene-2028 with 60 days of grace, and the total exemption of one position with its legal basis. TST-037 publishes the same file through the API.
/// </summary>
public sealed class RegistrationInstrumentTests
{
    private static readonly LocalDate Default = new(2027, 1, 1);

    private static readonly JsonElement Fixture = JsonDocument.Parse(File.ReadAllText(FixturePath())).RootElement.Clone();

    private static readonly RegistrationInstrument.Schedule Schedule = RegistrationInstrument.ParseSchedule(Value("registration_size_band_schedule"), out _).ShouldNotBeNull();

    private static readonly IReadOnlyList<RegistrationExemptionRule> Exemptions = RegistrationInstrument.ParseExemptions(Value("registration_exemptions"), out _).ShouldNotBeNull();

    [Theory]
    [Trait("TST", "TST-037")]
    [InlineData("2027-12-31", RegistrationPhase.NotYetMandatory)]
    [InlineData("2028-01-01", RegistrationPhase.Grace)]
    [InlineData("2028-02-29", RegistrationPhase.Grace)]
    [InlineData("2028-03-01", RegistrationPhase.Mandatory)]
    public void CP_37_a_micro_employer_with_8_workers_is_obliged_from_2028_01_01_with_its_alerts_as_info_until_the_grace_ends(string day, RegistrationPhase phase)
    {
        var obligation = Obligation(new EmployerRegistrationProfile(8, null, "461110", LaborJurisdiction.Federal), Date(day));

        obligation.MandatoryFrom.ShouldBe(new LocalDate(2028, 1, 1));
        obligation.GraceEndsOn.ShouldBe(new LocalDate(2028, 3, 1), "60 days of 2028, a leap year: January and February");
        obligation.SizeBand.ShouldBe("micro");
        obligation.Phase.ShouldBe(phase);
    }

    [Fact]
    public void RN_240_an_employer_without_a_row_of_the_schedule_keeps_the_default_and_the_band_captured_by_HR_wins()
    {
        Obligation(new EmployerRegistrationProfile(11, null, null, LaborJurisdiction.Local), Date("2027-06-01"))
            .ShouldSatisfyAllConditions(
                static obligation => obligation.SizeBand.ShouldBe("small"),
                static obligation => obligation.MandatoryFrom.ShouldBe(Default),
                static obligation => obligation.GraceEndsOn.ShouldBe(new LocalDate(2027, 3, 2)),
                static obligation => obligation.Phase.ShouldBe(RegistrationPhase.Mandatory));
        Obligation(new EmployerRegistrationProfile(300, "micro", null, LaborJurisdiction.Federal), Date("2027-06-01")).MandatoryFrom.ShouldBe(new LocalDate(2028, 1, 1));
        Obligation(new EmployerRegistrationProfile(300, null, null, LaborJurisdiction.Federal), Date("2027-06-01")).SizeBand.ShouldBe("large");
    }

    [Fact]
    public void RN_240_without_the_instrument_every_employer_is_obliged_from_the_default_date()
    {
        var obligation = RegistrationInstrument.Obligation(null, Default, Schedule, null, new EmployerRegistrationProfile(8, null, null, LaborJurisdiction.Federal), Date("2026-12-31"));

        obligation.ShouldBe((Default, (LocalDate?)null, RegistrationPhase.NotYetMandatory, (string?)null, false));
    }

    [Theory]
    [InlineData("Micro", 8, "micro", "2028-01-01")]
    [InlineData("tiny", 8, "micro", "2028-01-01")]
    [InlineData("tiny", 300, "large", "2027-01-01")]
    public void RN_240_a_band_captured_by_HR_that_the_instrument_does_not_declare_never_falls_to_the_default_in_silence(
        string captured, int workers, string band, string mandatoryFrom)
    {
        var obligation = Obligation(new EmployerRegistrationProfile(workers, captured, null, LaborJurisdiction.Federal), Date("2027-06-01"));

        obligation.SizeBand.ShouldBe(band, "derived from the active workers with the thresholds of the instrument in force");
        obligation.MandatoryFrom.ShouldBe(Date(mandatoryFrom));
        obligation.CapturedSizeBandIgnored.ShouldBeTrue("HR is asked to capture the band again");
        Obligation(new EmployerRegistrationProfile(workers, band, null, LaborJurisdiction.Federal), Date("2027-06-01")).CapturedSizeBandIgnored.ShouldBeFalse();
    }

    [Fact]
    public void RN_240_the_earliest_date_of_the_rows_that_match_the_band_the_sector_and_the_jurisdiction_counts()
    {
        var schedule = RegistrationInstrument.ParseSchedule(Json("""
            {"sizeBands":[{"band":"micro","maxWorkers":10},{"band":"large","maxWorkers":null}],
             "schedule":[{"sizeBands":["micro"],"mandatoryFrom":"2028-06-01"},
                         {"sizeBands":["micro"],"scianPrefixes":["46"],"jurisdiction":"Federal","mandatoryFrom":"2028-03-01"},
                         {"scianPrefixes":["11"],"mandatoryFrom":"2029-01-01"}]}
            """), out var problem).ShouldNotBeNull(problem);

        schedule.MandatoryFrom("micro", "461110", LaborJurisdiction.Federal).ShouldBe(new LocalDate(2028, 3, 1));
        schedule.MandatoryFrom("micro", "461110", LaborJurisdiction.Local).ShouldBe(new LocalDate(2028, 6, 1));
        schedule.MandatoryFrom("large", "111110", LaborJurisdiction.Local).ShouldBe(new LocalDate(2029, 1, 1));
        schedule.MandatoryFrom("large", null, LaborJurisdiction.Local).ShouldBeNull("no row for every sector of a large employer: the default");
    }

    [Fact]
    [Trait("TST", "TST-037")]
    public void CP_37_the_exempt_position_is_not_subject_from_the_validity_of_its_exemption_and_the_others_are()
    {
        var guard = Employee("vigilante nocturno ");

        RegistrationInstrument.Subjection(guard, Exemptions, Date("2028-01-15"))
            .ShouldBe((true, (IReadOnlyList<string>)[], (IReadOnlyList<string>)["Disposiciones STPS de prueba, art. 7, DOF ficticio del 1-oct-2027"]), new TupleListComparer());
        RegistrationInstrument.Subjection(guard, Exemptions, Date("2027-12-31")).Exempt.ShouldBeFalse("no retroactive effect before its validity");
        RegistrationInstrument.Subjection(Employee("Cajero"), Exemptions, Date("2028-01-15")).Exempt.ShouldBeFalse();
    }

    [Fact]
    [Trait("TST", "TST-037")]
    public void CP_37_an_exemption_without_a_legal_basis_is_rejected_and_never_counts()
    {
        var withoutBasis = Exemptions[0] with { LegalBasis = null };
        withoutBasis.Problems().ShouldHaveSingleItem().ShouldContain("fundamento");
        RegistrationInstrument.Subjection(Employee("Vigilante nocturno"), [withoutBasis], Date("2028-01-15")).Exempt.ShouldBeFalse();

        var instrument = Value("registration_exemptions").GetRawText().Replace("\"legalBasis\": \"Disposiciones STPS de prueba, art. 7, DOF ficticio del 1-oct-2027\",", string.Empty, StringComparison.Ordinal);
        RegulatoryShapes.Problem(LegalParameterKeys.RegistrationExemptions, Json(instrument)).ShouldNotBeNull().ShouldContain("fundamento");
    }

    [Fact]
    public void RN_241_a_total_exemption_wins_and_the_partial_ones_waive_only_what_they_name()
    {
        var employee = Employee("Chofer") with { WorkSiteId = Guid.CreateVersion7(), PolicyGroupIds = [Guid.CreateVersion7()] };
        var partialSite = new RegistrationExemptionRule(RegistrationExemptionScope.WorkSite, employee.WorkSiteId, null, RegistrationExemptionKind.Partial, ["breaks"], "Acuerdo de prueba, art. 2, 1-ene-2028", Date("2028-01-01"), null);
        var partialGroup = partialSite with { Scope = RegistrationExemptionScope.PolicyGroup, ScopeId = employee.PolicyGroupIds.Single(), WaivedConcepts = ["breaks", "location"] };
        var total = partialSite with { Scope = RegistrationExemptionScope.Employee, ScopeId = employee.EmployeeId, Kind = RegistrationExemptionKind.Total, WaivedConcepts = [], LegalBasis = "Otra disposición, art. 9, 1-ene-2028" };

        var partial = RegistrationInstrument.Subjection(employee, [partialSite, partialGroup], Date("2028-02-01"));
        partial.Exempt.ShouldBeFalse();
        partial.Waived.ShouldBe(["breaks", "location"]);

        var exempt = RegistrationInstrument.Subjection(employee, [partialSite, total], Date("2028-02-01"));
        exempt.Exempt.ShouldBeTrue();
        exempt.Waived.ShouldBeEmpty();
        exempt.Bases.ShouldBe(["Otra disposición, art. 9, 1-ene-2028"]);
    }

    [Theory]
    [InlineData("registration_min_fields", """["start"]""")]
    [InlineData("registration_min_fields", """["start","end","start"]""")]
    [InlineData("registration_grace_period_days", "-1")]
    [InlineData("registration_grace_period_days", "\"60\"")]
    [InlineData("registration_mandatory_from", "\"2027-13-01\"")]
    [InlineData("stps_rules_version", "42")]
    [InlineData("registration_size_band_schedule", """{"sizeBands":[{"band":"micro","maxWorkers":10}],"schedule":[]}""")]
    [InlineData("registration_size_band_schedule", """{"sizeBands":[{"band":"micro","maxWorkers":null}],"schedule":[{"sizeBands":["tiny"],"mandatoryFrom":"2028-01-01"}]}""")]
    [InlineData("registration_exemptions", """[{"scope":"Employee","value":"x","kind":"Total","waives":[],"legalBasis":"b","validFrom":"2028-01-01"}]""")]
    [InlineData("registration_exemptions", """[{"scope":"Position","value":"x","kind":"Partial","waives":[],"legalBasis":"b","validFrom":"2028-01-01"}]""")]
    [InlineData("vacation_days_by_seniority", """{"2":14}""")]
    [InlineData("vacation_days_by_seniority", """{"1":"12"}""")]
    [InlineData("vacation_days_by_seniority", """{"1":12,"thereafter":{"everyYears":"5","addDays":2}}""")]
    [InlineData("registration_size_band_schedule", """{"sizeBands":[{"band":"micro","maxWorkers":"10"}],"schedule":[{"sizeBands":["micro"],"mandatoryFrom":"2028-01-01"}]}""")]
    public void The_values_the_code_reads_must_fit_their_shape(string key, string value)
    {
        RegulatoryShapes.Problem(key, Json(value)).ShouldNotBeNull();
    }

    [Fact]
    public void The_values_of_the_fixture_and_of_the_seed_fit_their_shapes()
    {
        foreach (var parameter in Fixture.GetProperty("parameters").EnumerateArray())
        {
            RegulatoryShapes.Problem(parameter.GetProperty("key").GetString()!, parameter.GetProperty("value")).ShouldBeNull(parameter.GetProperty("key").GetString());
        }

        RegulatoryShapes.Problem("registration_min_fields", Json("""["start","end"]""")).ShouldBeNull();
        RegulatoryShapes.Problem("registration_mandatory_from", Json("\"2027-01-01\"")).ShouldBeNull();
        foreach (var key in new[] { "stps_rules_version", "registration_size_band_schedule", "registration_exemptions", "registration_grace_period_days" })
        {
            RegulatoryShapes.Problem(key, Json("null")).ShouldBeNull(key);
        }
    }

    private static RegistrationObligationParts Obligation(EmployerRegistrationProfile employer, LocalDate day)
    {
        var (mandatoryFrom, graceEndsOn, phase, band, ignored) = RegistrationInstrument.Obligation(
            Value("stps_rules_version").GetString(), Default, Schedule, Value("registration_grace_period_days").GetInt32(), employer, day);
        return new RegistrationObligationParts(mandatoryFrom, graceEndsOn, phase, band, ignored);
    }

    private static EmployeeRegistrationProfile Employee(string position) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), "561610", null, [], position);

    private static JsonElement Value(string key) =>
        Fixture.GetProperty("parameters").EnumerateArray().Single(parameter => parameter.GetProperty("key").GetString() == key).GetProperty("value");

    private static LocalDate Date(string text) => NodaTime.Text.LocalDatePattern.Iso.Parse(text).Value;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string FixturePath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jornada.slnx")))
        {
            root = root.Parent;
        }

        return Path.Combine(root.ShouldNotBeNull().FullName, "tests", "fixtures", "regulatory", "stps-prueba-cp37.json");
    }

    private sealed record RegistrationObligationParts(LocalDate MandatoryFrom, LocalDate? GraceEndsOn, RegistrationPhase Phase, string? SizeBand, bool CapturedSizeBandIgnored);

    private sealed class TupleListComparer : IEqualityComparer<(bool, IReadOnlyList<string>, IReadOnlyList<string>)>
    {
        public bool Equals((bool, IReadOnlyList<string>, IReadOnlyList<string>) x, (bool, IReadOnlyList<string>, IReadOnlyList<string>) y) =>
            x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2) && x.Item3.SequenceEqual(y.Item3);

        public int GetHashCode((bool, IReadOnlyList<string>, IReadOnlyList<string>) obj) => obj.Item1.GetHashCode();
    }
}
