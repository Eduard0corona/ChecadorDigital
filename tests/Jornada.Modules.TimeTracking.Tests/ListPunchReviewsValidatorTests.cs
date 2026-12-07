using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The shape of the filters of the review inbox (BLK-F1-018 part 18c-2; 07 API-PunchReviews) and its cursor: the rank of the severity, the original time
/// and the id where a page ended, bound to the filters it was given with in their canonical form.
/// </summary>
public sealed class ListPunchReviewsValidatorTests
{
    private static readonly Guid Last = Guid.CreateVersion7();

    [Fact]
    public void The_inbox_without_filters_and_with_every_filter_is_valid()
    {
        Errors(Query()).ShouldBeEmpty();
        Errors(Query(
            status: ["UnderReview", "Valid", "Invalidated"],
            severity: ["Info", "Low", "Medium", "High"],
            signal: ["PunchDuringAbsence", "ImpossibleTravel", "OutOfSequence"],
            from: "2027-01-15",
            to: "2027-01-15",
            limit: 200)).ShouldBeEmpty();
        Errors(Query(limit: 1)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("status", "Pending", "El estado debe ser Valid, UnderReview o Invalidated.")]
    [InlineData("status", "underreview", "El estado debe ser Valid, UnderReview o Invalidated.")]
    [InlineData("severity", "Critical", "La severidad debe ser Info, Low, Medium o High.")]
    [InlineData("severity", "high", "La severidad debe ser Info, Low, Medium o High.")]
    [InlineData("signal", "Teleport", "La señal no es una del catálogo.")]
    [InlineData("signal", "punchDuringAbsence", "La señal no es una del catálogo.")]
    public void A_value_outside_its_vocabulary_is_refused_and_the_message_does_not_repeat_it(string field, string value, string message)
    {
        var query = field switch
        {
            "status" => Query(status: [value]),
            "severity" => Query(severity: [value]),
            _ => Query(signal: [value]),
        };
        Errors(query).ShouldHaveSingleItem().ShouldBe((field, message));
    }

    [Fact]
    public void The_dates_are_business_dates_in_order_and_the_page_has_1_to_200()
    {
        Errors(Query(from: "15-01-2027")).ShouldHaveSingleItem().ShouldBe(("from", "La fecha inicial debe ser una fecha AAAA-MM-DD."));
        Errors(Query(to: "2027-02-30")).ShouldHaveSingleItem().ShouldBe(("to", "La fecha final debe ser una fecha AAAA-MM-DD."));
        Errors(Query(from: "2027-01-16", to: "2027-01-15")).ShouldHaveSingleItem().ShouldBe(("to", "La fecha final no puede ser anterior a la inicial."));
        Errors(Query(limit: 0)).ShouldHaveSingleItem().ShouldBe(("limit", "El tamaño de la página debe estar entre 1 y 200."));
        Errors(Query(limit: 201)).ShouldHaveSingleItem().ShouldBe(("limit", "El tamaño de la página debe estar entre 1 y 200."));
    }

    [Fact]
    public void The_cursor_keeps_the_rank_the_time_and_the_id_where_the_page_ended()
    {
        var ticks = new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc).Ticks;
        var query = Query(severity: ["High", "Medium"]);
        var cursor = new NameCursor($"4:{ticks}", Last).Encode(ListPunchReviewsHandler.Filters(query));
        ListPunchReviewsHandler.After(query with { Cursor = cursor })
            .ShouldBe(new ListPunchReviewsHandler.PageMark(4, new DateTime(ticks, DateTimeKind.Utc), Last));
        Errors(query with { Cursor = cursor }).ShouldBeEmpty();

        // The filters in their canonical form: no status is "en revisión", and the order and the repetitions of a filter do not matter.
        var inbox = new NameCursor("0:0", Last).Encode(ListPunchReviewsHandler.Filters(Query()));
        ListPunchReviewsHandler.After(Query(status: ["UnderReview", "UnderReview"]) with { Cursor = inbox }).ShouldNotBeNull();
        ListPunchReviewsHandler.After(Query(severity: ["Medium", "High", "High"]) with { Cursor = cursor }).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("5:0")]
    [InlineData("10:0")]
    [InlineData("-1:0")]
    [InlineData("4")]
    [InlineData("4:")]
    [InlineData("4:1:2")]
    [InlineData(":0")]
    [InlineData("4:+1")]
    [InlineData("4:12345678901234567890")]
    [InlineData("4:9999999999999999999")]
    [InlineData("4:3155378976000000000")] // a tick past DateTime.MaxValue: a long, yet no time
    public void A_cursor_whose_mark_is_not_a_rank_and_a_time_is_refused(string mark)
    {
        var query = Query();
        var cursor = new NameCursor(mark, Last).Encode(ListPunchReviewsHandler.Filters(query));
        ListPunchReviewsHandler.After(query with { Cursor = cursor }).ShouldBeNull();
        Errors(query with { Cursor = cursor }).ShouldHaveSingleItem().ShouldBe(("cursor", "El cursor no es válido o es de una búsqueda con otros filtros."));
    }

    [Fact]
    public void A_cursor_of_other_filters_or_that_is_not_one_is_refused()
    {
        var cursor = new NameCursor("2:0", Last).Encode(ListPunchReviewsHandler.Filters(Query()));
        foreach (var other in new[]
        {
            Query(status: ["Valid"]),
            Query(severity: ["High"]),
            Query(signal: ["PunchDuringAbsence"]),
            Query(workSite: Guid.CreateVersion7()),
            Query(from: "2027-01-15"),
            Query(to: "2027-01-15"),
        })
        {
            ListPunchReviewsHandler.After(other with { Cursor = cursor }).ShouldBeNull();
        }

        ListPunchReviewsHandler.After(Query() with { Cursor = "not-a-cursor" }).ShouldBeNull();
    }

    private static ListPunchReviewsQuery Query(
        string[]? status = null,
        string[]? severity = null,
        string[]? signal = null,
        Guid? workSite = null,
        string? from = null,
        string? to = null,
        int? limit = null) =>
        new(EmployeeScope.WholeTenant, status ?? [], severity ?? [], signal ?? [], workSite, from, to, limit, Cursor: null);

    private static IEnumerable<(string Field, string Message)> Errors(ListPunchReviewsQuery query) =>
        new ListPunchReviewsValidator().Validate(query).SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
