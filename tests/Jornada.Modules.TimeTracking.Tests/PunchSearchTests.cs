using Jornada.Application.Authorization;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The search of punches (BLK-F1-006 part 6f-3; 07 §4 <c>GET /punches</c>, RF-MAR-012 CA1): its business dates in the zone of reference of each punch
/// (07 §1.5 and §1.8), and the shape of its filters and of its cursor.
/// </summary>
public sealed class PunchSearchTests
{
    private static readonly LocalDate January15 = new(2027, 1, 15);

    [Fact]
    public void A_business_date_is_the_day_between_two_midnights_of_the_zone_of_reference()
    {
        // Mexico City has no daylight saving time since 2022: UTC−6 all year.
        BusinessDates.Window("America/Mexico_City", January15, January15)
            .ShouldBe((Utc(2027, 1, 15, 6), Utc(2027, 1, 16, 6)));

        // Tijuana follows the United States: the 14th of March of 2027 has 23 hours (UTC−8 until 2:00, then UTC−7).
        var march14 = new LocalDate(2027, 3, 14);
        BusinessDates.Window("America/Tijuana", march14, march14).ShouldBe((Utc(2027, 3, 14, 8), Utc(2027, 3, 15, 7)));

        // An open end has no bound.
        BusinessDates.Window("America/Mexico_City", January15, null).ShouldBe((Utc(2027, 1, 15, 6), (DateTime?)null));
        BusinessDates.Window("America/Mexico_City", null, January15).ShouldBe(((DateTime?)null, Utc(2027, 1, 16, 6)));
    }

    [Fact]
    public void The_window_around_the_dates_holds_every_offset()
    {
        BusinessDates.AnyZone(January15, January15).ShouldBe((Utc(2027, 1, 14, 10), Utc(2027, 1, 16, 12)));
        BusinessDates.AnyZone(null, null).ShouldBe(((DateTime?)null, (DateTime?)null));
    }

    [Fact]
    public void The_predicate_keeps_each_punch_by_the_midnights_of_its_own_zone()
    {
        // 23:30 of the 15th in Mexico City and in Tijuana, and 00:30 of the 16th in Mexico City.
        var mexico = Punch("America/Mexico_City", Utc(2027, 1, 16, 5, 30));
        var tijuana = Punch("America/Tijuana", Utc(2027, 1, 16, 7, 30));
        var nextDay = Punch("America/Mexico_City", Utc(2027, 1, 16, 6, 30));
        Punch[] punches = [mexico, tijuana, nextDay];

        var the15th = BusinessDates.Within(["America/Tijuana", "America/Mexico_City"], January15, January15).Compile();
        punches.Where(the15th).ShouldBe([mexico, tijuana]);

        var from16th = BusinessDates.Within(["America/Tijuana", "America/Mexico_City"], January15.PlusDays(1), null).Compile();
        punches.Where(from16th).ShouldBe([nextDay]);

        // A zone the search did not read keeps nothing of it; no zone, nothing.
        punches.Where(BusinessDates.Within(["America/Mexico_City"], January15, January15).Compile()).ShouldBe([mexico]);
        punches.Where(BusinessDates.Within([], January15, January15).Compile()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2027-01-15", true)]
    [InlineData("2027-1-15", false)]
    [InlineData("15/01/2027", false)]
    [InlineData("2027-02-30", false)]
    [InlineData("1970-01-01", false)]
    [InlineData("1970-01-02", true)]
    [InlineData("9999-12-31", false)]
    [InlineData("", false)]
    public void A_business_date_is_iso_and_inside_what_an_instant_can_hold(string text, bool valid) =>
        BusinessDates.TryParse(text, out _).ShouldBe(valid);

    [Fact]
    public void The_validator_names_each_field_that_is_not_in_its_form()
    {
        var validator = new SearchPunchesValidator();
        validator.Validate(Query()).ShouldBeEmpty();
        validator.Validate(Query(from: "2027-01-15", to: "2027-01-15", status: ["Valid", "UnderReview", "Invalidated"], folio: "j 9p273 x01wk"))
            .ShouldBeEmpty("a folio as a person writes it");

        Fields(validator.Validate(Query(from: "2027-13-01"))).ShouldBe(["from"]);
        Fields(validator.Validate(Query(to: "mañana"))).ShouldBe(["to"]);
        Fields(validator.Validate(Query(from: "2027-01-16", to: "2027-01-15"))).ShouldBe(["to"]);
        Fields(validator.Validate(Query(status: ["Valid", "Pending"]))).ShouldBe(["status"]);
        Fields(validator.Validate(Query(status: ["valid"]))).ShouldBe(["status"], "the names of 07, as written");
        Fields(validator.Validate(Query(folio: "J-9P273"))).ShouldBe(["folio"]);
        Fields(validator.Validate(Query(limit: 0))).ShouldBe(["limit"]);
        Fields(validator.Validate(Query(limit: 201))).ShouldBe(["limit"]);
        Fields(validator.Validate(Query(cursor: "no es un cursor"))).ShouldBe(["cursor"]);
    }

    [Fact]
    public void A_cursor_belongs_to_the_filters_of_its_search_in_their_canonical_form()
    {
        var mark = new Jornada.Infrastructure.Http.NameCursor(Utc(2027, 1, 15, 15).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), Guid.CreateVersion7());
        var cursor = mark.Encode(SearchPunchesHandler.Filters(Query(status: ["UnderReview", "Valid"], folio: "J-9P273-X01WK")));

        // The same search, written another way: the statuses in another order and repeated, the folio in lower case and without hyphens.
        var after = SearchPunchesHandler.After(Query(status: ["Valid", "UnderReview", "Valid"], folio: "j9p273x01wk", cursor: cursor));
        after.ShouldNotBeNull();
        after.OccurredAtUtc.ShouldBe(Utc(2027, 1, 15, 15));
        after.Id.ShouldBe(mark.Id);

        // Another search: another status, another worker.
        SearchPunchesHandler.After(Query(status: ["Valid"], folio: "J-9P273-X01WK", cursor: cursor)).ShouldBeNull();
        SearchPunchesHandler.After(Query(employeeId: Guid.CreateVersion7(), status: ["UnderReview", "Valid"], folio: "J-9P273-X01WK", cursor: cursor))
            .ShouldBeNull();
    }

    private static SearchPunchesQuery Query(
        Guid? employeeId = null, string? from = null, string? to = null, string[]? status = null, string? folio = null, int? limit = null, string? cursor = null) =>
        new(EmployeeScope.WholeTenant, employeeId, WorkSiteId: null, from, to, status ?? [], folio, limit, cursor);

    private static string[] Fields(IReadOnlyList<Jornada.SharedKernel.Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors!.Keys)];

    private static Punch Punch(string zone, DateTime occurredAt) => new() { Id = Guid.CreateVersion7(), ReferenceTimeZone = zone, TrustedOccurredAtUtc = occurredAt };

    private static DateTime Utc(int year, int month, int day, int hour, int minute = 0) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
