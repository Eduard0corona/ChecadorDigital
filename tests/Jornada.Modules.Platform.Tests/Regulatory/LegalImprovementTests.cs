using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>RN-221: a value of a tenant for a level M key only improves the legal one; F, S and I are not the tenant's.</summary>
public sealed class LegalImprovementTests
{
    private const string LftVacationTable = """{"1":12,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}""";

    [Fact]
    [Trait("TST", "TST-079")]
    public void RN_221_a_vacation_table_with_10_days_the_first_year_is_rejected_with_the_legal_minimum_and_its_article()
    {
        var legal = Legal(LegalParameterKeys.VacationDaysBySeniority, LftVacationTable, ImprovementDirection.Higher, basis: "LFT 76");
        var worse = """{"1":10,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}""";

        var check = LegalImprovement.Check(legal, Json(worse));

        check.Outcome.ShouldBe(LegalImprovementOutcome.BelowLegalMinimum);
        check.ErrorCode.ShouldBe("LegalMinimumViolation");
        check.Message.ShouldBe("Inferior al mínimo legal en el año 1 de antigüedad (12 días, LFT 76): la empresa solo puede mejorarlo (RN-221).");
        check.Legal.ShouldBeSameAs(legal, "the version checked against goes with the saved value (RN-222)");
    }

    [Theory]
    [InlineData(LftVacationTable, true)]
    [InlineData("""{"1-35":32,"thereafter":{"everyYears":5,"addDays":2}}""", true)]
    [InlineData("""{"1":15,"2":15,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":4,"addDays":2}}""", true)]
    [InlineData("""{"1":12,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32}""", false)]
    [InlineData("""{"1":12,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":6,"addDays":3}}""", false)]
    [InlineData("""{"1":40}""", false)]
    [InlineData("""{"1":12,"3":16}""", false)]
    [InlineData("""[12,14]""", false)]
    public void RN_221_a_vacation_table_improves_when_every_year_of_seniority_has_at_least_the_legal_days(string table, bool accepted)
    {
        var check = LegalImprovement.Check(Legal(LegalParameterKeys.VacationDaysBySeniority, LftVacationTable, ImprovementDirection.Higher, basis: "LFT 76"), Json(table));

        check.Outcome.ShouldBe(accepted ? LegalImprovementOutcome.Accepted : LegalImprovementOutcome.BelowLegalMinimum, check.Message);
    }

    [Theory]
    [InlineData("48", ImprovementDirection.Lower, "40", true)]
    [InlineData("48", ImprovementDirection.Lower, "48", true)]
    [InlineData("48", ImprovementDirection.Lower, "50", false)]
    [InlineData("48", ImprovementDirection.Lower, "null", false)]
    [InlineData("25", ImprovementDirection.Higher, "30", true)]
    [InlineData("25", ImprovementDirection.Higher, "24.5", false)]
    [InlineData("25", ImprovementDirection.Higher, "\"30\"", false)]
    [InlineData("25", ImprovementDirection.Higher, "1e400", false)]
    [InlineData("null", ImprovementDirection.Lower, "60", true)]
    [InlineData("""{"payPct":50,"maxDays":60}""", ImprovementDirection.Higher, """{"maxDays":60,"payPct":100}""", true)]
    [InlineData("""{"payPct":50,"maxDays":60}""", ImprovementDirection.Higher, """{"payPct":100}""", false)]
    [InlineData("""{"payPct":50,"maxDays":60}""", ImprovementDirection.Higher, """{"payPct":100,"maxDays":60,"extra":1}""", false)]
    [InlineData("""{"payPct":50,"maxDays":60}""", ImprovementDirection.Higher, """{"payPct":100,"payPct":50}""", false)]
    [InlineData("""{"payPct":50,"maxDays":60}""", ImprovementDirection.Higher, """{"payPct":100,"maxDays":60,"maxDays":90}""", false)]
    [InlineData("\"Monday\"", ImprovementDirection.None, "\"Sunday\"", true)]
    [InlineData("\"most_favorable\"", ImprovementDirection.None, "48", false)]
    public void RN_221_a_number_improves_in_the_direction_of_its_key_and_a_composite_value_in_each_of_its_numbers(
        string legal, ImprovementDirection direction, string value, bool accepted)
    {
        var check = LegalImprovement.Check(Legal("some_key", legal, direction), Json(value));

        check.Outcome.ShouldBe(accepted ? LegalImprovementOutcome.Accepted : LegalImprovementOutcome.BelowLegalMinimum);
        (check.Message is null).ShouldBe(accepted);
    }

    [Fact]
    public void RN_221_the_message_names_the_legal_value_and_its_article_and_never_the_value_of_the_tenant()
    {
        LegalImprovement.Check(Legal(LegalParameterKeys.WeeklyMaxOrdinaryHours, "46", ImprovementDirection.Lower), Json("47.25")).Message
            .ShouldBe("Supera el máximo legal (46, LFT 59; T2): la empresa solo puede mejorarlo para el trabajador (RN-221).");
        LegalImprovement.Check(Legal("sunday_premium_min_pct", "25", ImprovementDirection.Higher, basis: "LFT 71"), Json("12")).Message
            .ShouldBe("Es inferior al mínimo legal (25, LFT 71): la empresa solo puede mejorarlo para el trabajador (RN-221).");
    }

    [Theory]
    [InlineData(LegalLevel.Fixed, "Lo fija la ley")]
    [InlineData(LegalLevel.Stps, "Lo fijan las disposiciones de la STPS")]
    [InlineData(LegalLevel.Informative, "Es informativo")]
    public void RN_221_a_fixed_an_stps_or_an_informative_key_is_not_the_tenants_even_with_a_better_value(LegalLevel level, string message)
    {
        var check = LegalImprovement.Check(Legal("overtime_double_weekly_cap_hours", "9", ImprovementDirection.Lower, level), Json("5"));

        check.Outcome.ShouldBe(LegalImprovementOutcome.Locked);
        check.ErrorCode.ShouldBe("RegulatoryParameterLocked");
        check.Message.ShouldNotBeNull().ShouldStartWith(message);
    }

    [Fact]
    public void The_days_of_the_legal_table_follow_art_76_after_the_last_range()
    {
        var table = VacationTable.TryParse(Json(LftVacationTable), out var problem).ShouldNotBeNull(problem);

        int[] years = [1, 2, 5, 6, 10, 11, 35, 36, 40, 41, 46, 100];
        years.Select(table.DaysFor).ShouldBe([12, 14, 20, 22, 22, 24, 32, 34, 34, 36, 38, 58]);
    }

    private static LegalParameterValue Legal(string key, string json, ImprovementDirection direction, LegalLevel level = LegalLevel.Minimum, string basis = "LFT 59; T2") =>
        new(Guid.NewGuid(), key, Json(json), new LocalDate(1970, 1, 1), null, level, direction, basis, "LFT-2026-05");

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
