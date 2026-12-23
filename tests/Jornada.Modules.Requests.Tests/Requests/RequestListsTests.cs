using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Requests;
using Jornada.SharedKernel;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Requests;

/// <summary>
/// The shape of the reads of API-Requests (BLK-F2-004 part 4e-2a): the filters of 07 by their exact values, the days of a range, the size of a page, the
/// cursor bound to its list and its filters, and the item of a row, which never carries its reason nor its note.
/// </summary>
public sealed class RequestListsTests
{
    private static ListRequestsQuery Scope(
        IReadOnlyList<string>? type = null, IReadOnlyList<string>? status = null, string? from = null, string? to = null, int? limit = null, string? cursor = null, Guid? employee = null) =>
        new(EmployeeScope.WholeTenant, employee, type ?? [], status ?? [], from, to, limit, cursor);

    private static ListMyRequestsQuery Mine(IReadOnlyList<string>? type = null, IReadOnlyList<string>? status = null, int? limit = null, string? cursor = null) =>
        new(User(1), type ?? [], status ?? [], limit, cursor);

    private static IReadOnlyList<string> Fields(ListRequestsQuery query) =>
        [.. new ListRequestsValidator().Validate(query).SelectMany(static error => error.FieldErrors?.Keys ?? [])];

    private static IReadOnlyList<string> Fields(ListMyRequestsQuery query) =>
        [.. new ListMyRequestsValidator().Validate(query).SelectMany(static error => error.FieldErrors?.Keys ?? [])];

    private static string Cursor(string day, string filters) => new NameCursor(day, Guid.CreateVersion7()).Encode(filters);

    [Fact]
    public void The_filters_take_the_types_and_statuses_of_06_by_their_exact_names_several_at_once()
    {
        Fields(Scope(type: ["Vacation", "Leave"], status: ["Pending", "CancellationRequested"])).ShouldBeEmpty();
        Fields(Mine(type: [.. RequestsVocabulary.RequestTypes], status: [.. RequestsVocabulary.RequestStatuses])).ShouldBeEmpty();

        Fields(Scope(type: ["vacation"])).ShouldBe(["type"], "no other case");
        Fields(Scope(type: ["PunchCorrection"])).ShouldBe(["type"], "a correction is not a request of this API");
        Fields(Mine(status: ["Pending", "Open"])).ShouldBe(["status"]);
        Fields(Mine(status: ["0"])).ShouldBe(["status"], "never the number of an enum");
        new ListRequestsValidator().Validate(Scope(type: ["<script>"])).Single().FieldErrors!["type"].ShouldAllBe(
            static message => !message.Contains("<script>", StringComparison.Ordinal), "a message never repeats what was sent");
    }

    [Fact]
    public void The_range_is_two_days_of_07_in_order_and_the_year_0_is_refused_instead_of_failing()
    {
        Fields(Scope(from: "2027-03-01", to: "2027-03-01")).ShouldBeEmpty("the same day");
        Fields(Scope(from: "2027-03-01")).ShouldBeEmpty("an open range");
        Fields(Scope(from: "2027-03-02", to: "2027-03-01")).ShouldBe(["to"]);
        Fields(Scope(from: "2027-3-1")).ShouldBe(["from"], "exactly YYYY-MM-DD");
        Fields(Scope(to: "2027-02-30")).ShouldBe(["to"]);
        Fields(Scope(from: "0000-01-01")).ShouldBe(["from"], "the year 0 has no DateOnly: 400, not 500");
        RequestLists.Day("2027-03-01").ShouldNotBeNull();
        RequestLists.Day("0000-12-31").ShouldBeNull();
    }

    [Fact]
    public void A_page_is_1_to_200_and_its_cursor_is_one_of_the_same_list_with_the_same_filters()
    {
        Fields(Scope(limit: 1)).ShouldBeEmpty();
        Fields(Scope(limit: 200)).ShouldBeEmpty();
        Fields(Scope(limit: 0)).ShouldBe(["limit"]);
        Fields(Mine(limit: 201)).ShouldBe(["limit"]);

        var query = Scope(type: ["Leave", "Vacation"], status: ["Pending"], from: "2027-03-01", employee: W.Value);
        var cursor = Cursor("2027-03-05", ListRequestsHandler.Filters(query));
        Fields(query with { Cursor = cursor }).ShouldBeEmpty();
        Fields(query with { Type = ["Vacation", "Leave", "Vacation"], Cursor = cursor }).ShouldBeEmpty("the same filters in another order");
        Fields(query with { Status = ["Approved"], Cursor = cursor }).ShouldBe(["cursor"], "07 §1.5: other filters with an old cursor");
        Fields(query with { EmployeeId = M.Value, Cursor = cursor }).ShouldBe(["cursor"]);
        Fields(query with { To = "2027-04-01", Cursor = cursor }).ShouldBe(["cursor"]);
        Fields(Mine(type: ["Leave", "Vacation"], status: ["Pending"], cursor: cursor)).ShouldBe(["cursor"], "a cursor of the other list");
        Fields(Mine(cursor: Cursor("2027-03-05", ListRequestsHandler.Filters(Mine())))).ShouldBeEmpty();
        Fields(Mine(cursor: Cursor("0000-03-05", ListRequestsHandler.Filters(Mine())))).ShouldBe(["cursor"], "a hand-made cursor with the year 0");
        Fields(Mine(cursor: Cursor("2027-03-05T00:00", ListRequestsHandler.Filters(Mine())))).ShouldBe(["cursor"]);
        Fields(Mine(cursor: "not a cursor")).ShouldBe(["cursor"]);

        RequestLists.After(cursor, ListRequestsHandler.Filters(query))!.Value.EffectiveFrom.ShouldBe(new DateOnly(2027, 3, 5));
    }

    [Fact]
    public void An_item_shows_the_row_in_the_text_of_07_with_the_name_of_its_worker_and_never_its_reason_nor_its_note()
    {
        var row = new RequestRecord
        {
            Id = Guid.CreateVersion7(),
            RequestType = "Leave",
            EmployeeId = W,
            RequesterUserId = User(9),
            Origin = "Hr",
            Status = "Approved",
            EffectiveFrom = new DateOnly(2027, 3, 1),
            EffectiveTo = new DateOnly(2027, 3, 5),
            SubmittedAtUtc = new DateTime(2027, 2, 20, 15, 2, 11, 482, DateTimeKind.Unspecified),
            ResolvedAtUtc = new DateTime(2027, 2, 21, 9, 0, 0, DateTimeKind.Unspecified),
            CurrentLevel = 0,
            RouteSnapshotJson = "[]",
            ReasonCode = "Illness",
            NoteId = Guid.CreateVersion7(),
            RowVersion = [0, 0, 0, 0, 0, 0, 0, 7],
        };

        var item = RequestLists.Summary(row, new Dictionary<EmployeeId, string> { [W] = "Ana López" });

        (item.Type, item.Employee, item.Origin, item.Status).ShouldBe(("Leave", new RequestEmployee(W.Value, "Ana López"), "Hr", "Approved"));
        (item.EffectiveFrom, item.EffectiveTo, item.SubmittedAt, item.ResolvedAt, item.ExpiresAt).ShouldBe(
            ("2027-03-01", "2027-03-05", "2027-02-20T15:02:11.482Z", "2027-02-21T09:00:00.000Z", null));
        (item.CurrentLevel, item.ETag).ShouldBe((0, EntityTags.Format(row.RowVersion)));
        RequestLists.Summary(row, new Dictionary<EmployeeId, string>()).Employee.DisplayName.ShouldBeNull("a worker without a name in Organization");
        typeof(RequestSummary).GetProperties().Select(static property => property.Name)
            .Where(static name => name.Contains("Reason", StringComparison.Ordinal) || name.Contains("Note", StringComparison.Ordinal) || name.Contains("Payload", StringComparison.Ordinal))
            .ShouldBeEmpty("the reason and the note may be health data (RN-185): the list shows neither");
    }
}
