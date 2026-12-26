using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The page and the cursor of <c>GET /imports/{id}/errors</c> (07 §1.5; BLK-F1-009 part 9f-2b-2): <c>limit</c> from 1 to 200, and a cursor that is one
/// this list wrote for this import, or a 400 on its field.
/// </summary>
public sealed class ImportErrorsQueryTests
{
    private static readonly Guid Import = new("0199d000-0000-7000-8000-0000000000e1");
    private static readonly Guid Other = new("0199d000-0000-7000-8000-0000000000e2");

    [Fact]
    public void RF_ADM_007_a_page_of_the_errors_takes_its_limit_and_only_a_cursor_written_for_this_import()
    {
        Fields(Query(limit: null, cursor: null)).ShouldBeEmpty();
        Fields(Query(limit: 1, cursor: Cursor("3", Import))).ShouldBeEmpty();
        Fields(Query(limit: 200, cursor: null)).ShouldBeEmpty();
        Fields(Query(limit: 0, cursor: null)).ShouldBe(["limit"]);
        Fields(Query(limit: 201, cursor: null)).ShouldBe(["limit"]);
        Fields(Query(limit: null, cursor: "no-es-un-cursor")).ShouldBe(["cursor"]);

        // The fingerprint of this import, but written by hand: the id of another import, or a name that is not a row number this list writes.
        Fields(Query(limit: null, cursor: Cursor("3", Other))).ShouldBe(["cursor"], "the id of the cursor is the import of the page");
        Fields(Query(limit: null, cursor: Cursor("03", Import))).ShouldBe(["cursor"]);
        Fields(Query(limit: null, cursor: Cursor("0", Import))).ShouldBe(["cursor"]);
        Fields(Query(limit: null, cursor: Cursor("-1", Import))).ShouldBe(["cursor"]);
        Fields(Query(limit: null, cursor: Cursor("Ana", Import))).ShouldBe(["cursor"]);

        // A cursor of another import, with its own fingerprint, is not one of this page either.
        Fields(Query(limit: null, cursor: new NameCursor("3", Other).Encode(ListImportErrorsHandler.Filters(Other)))).ShouldBe(["cursor"]);
    }

    private static string Cursor(string name, Guid id) => new NameCursor(name, id).Encode(ListImportErrorsHandler.Filters(Import));

    private static ListImportErrorsQuery Query(int? limit, string? cursor) =>
        new(UserId.From(Guid.NewGuid()), EmployeeScope.WholeTenant, Import, limit, cursor);

    private static List<string?> Fields(ListImportErrorsQuery query) =>
        [.. new ListImportErrorsValidator().Validate(query).Select(static error => error.FieldErrors?.Keys.SingleOrDefault())];
}
