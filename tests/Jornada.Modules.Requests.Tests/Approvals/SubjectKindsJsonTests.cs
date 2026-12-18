using Jornada.Modules.Requests.Domain.Approvals;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The canonical text of <c>SubjectKindsJson</c> of <c>req.ApprovalDelegation</c> (06 ENT-ApprovalDelegation; RN-202; BLK-F2-004 part 4b): what is written
/// is read back as the same kinds, and only that text is read.
/// </summary>
public sealed class SubjectKindsJsonTests
{
    [Fact]
    public void RN_202_a_delegation_keeps_each_kind_once_in_ordinal_order_whatever_the_order_and_the_repetitions_it_comes_in()
    {
        var written = SubjectKindsJson.Write([RouteSubjectKind.Vacation, RouteSubjectKind.LateArrivalPermission, RouteSubjectKind.Vacation, RouteSubjectKind.BusinessTrip]);

        written.ShouldBe("""["BusinessTrip","LateArrivalPermission","Vacation"]""");
        SubjectKindsJson.Write([RouteSubjectKind.LateArrivalPermission, RouteSubjectKind.BusinessTrip, RouteSubjectKind.Vacation]).ShouldBe(written);
        SubjectKindsJson.Read(written).ShouldBe([RouteSubjectKind.BusinessTrip, RouteSubjectKind.LateArrivalPermission, RouteSubjectKind.Vacation], ignoreOrder: true);
    }

    [Fact]
    public void The_names_are_the_values_of_SubjectKind_of_06_exactly_as_written_and_the_order_is_ordinal_not_the_order_of_the_enum()
    {
        // "LateArrivalPermission" before "Leave" and "Overtime" before "OvertimeRatification", by their characters; the enum declares Leave after Vacation.
        SubjectKindsJson.Write(Enum.GetValues<RouteSubjectKind>()).ShouldBe(
            """["BusinessTrip","EarlyDeparture","HourlyLeave","Justification","LateArrivalPermission","Leave","MedicalLeave","Overtime","OvertimeRatification","PunchCorrection","Vacation","WorkModeException"]""");
    }

    [Fact]
    public void Every_set_of_kinds_goes_and_comes_back_as_it_was_and_its_text_passes_the_check_of_the_table()
    {
        var all = Enum.GetValues<RouteSubjectKind>();
        var texts = new HashSet<string>(StringComparer.Ordinal);
        for (var mask = 1; mask < 1 << all.Length; mask++)
        {
            var kinds = all.Where((_, index) => (mask & (1 << index)) != 0).ToHashSet();
            var text = SubjectKindsJson.Write(kinds);

            SubjectKindsJson.Read(text).ShouldNotBeNull(text).SetEquals(kinds).ShouldBeTrue(text);
            SubjectKindsJson.Write(SubjectKindsJson.Read(text)!).ShouldBe(text);
            (text.StartsWith("[\"", StringComparison.Ordinal) && text.EndsWith("\"]", StringComparison.Ordinal))
                .ShouldBeTrue($"CK_ApprovalDelegation_SubjectKindsJson takes it: {text}");
            texts.Add(text).ShouldBeTrue($"two sets of kinds never share a text: {text}");
        }

        texts.Count.ShouldBe((1 << all.Length) - 1, "every non-empty set of the twelve kinds");
    }

    [Fact]
    public void RN_202_writing_refuses_a_delegation_without_kinds_and_a_value_that_is_not_a_kind()
    {
        Should.Throw<ArgumentException>(() => SubjectKindsJson.Write([]));
        Should.Throw<ArgumentException>(() => SubjectKindsJson.Write([RouteSubjectKind.Vacation, (RouteSubjectKind)99]));
        Should.Throw<ArgumentNullException>(() => SubjectKindsJson.Write(null!));
        Should.Throw<ArgumentNullException>(() => SubjectKindsJson.Read(null!));
    }

    [Theory]
    [InlineData("", "not JSON")]
    [InlineData("Vacation", "not JSON")]
    [InlineData("null", "not an array")]
    [InlineData("{\"kinds\":[\"Vacation\"]}", "not an array")]
    [InlineData("\"Vacation\"", "not an array")]
    [InlineData("[]", "no kind (RN-202: at least one)")]
    [InlineData("[\"vacation\"]", "another case")]
    [InlineData("[\"VACATION\"]", "another case")]
    [InlineData("[\"Payroll\"]", "a kind no route has")]
    [InlineData("[\"\"]", "an empty name")]
    [InlineData("[\"10\"]", "the number of a kind as text")]
    [InlineData("[10]", "the number of a kind")]
    [InlineData("[null]", "null")]
    [InlineData("[true]", "a boolean")]
    [InlineData("[[\"Vacation\"]]", "an array in the array")]
    [InlineData("[\"Vacation\",\"Vacation\"]", "a repeated kind")]
    [InlineData("[\"Vacation\",\"LateArrivalPermission\"]", "another order")]
    [InlineData("[ \"Vacation\" ]", "spacing")]
    [InlineData("[\"Vacation\"]\n", "a line after it")]
    [InlineData("[\"Vacation\",]", "a trailing comma")]
    [InlineData("[\"Vacation\" /* note */]", "a comment")]
    [InlineData("[\"Vacation\"]x", "text after it")]
    [InlineData("[\"\\u0056acation\"]", "an escaped character of a kind")]
    [InlineData("[\"\\uD800\"]", "a lone surrogate, escaped: valid JSON whose string has no UTF-16 form (MINOR of the review of #472)")]
    [InlineData("[\"Vacation\\uDC00\"]", "a kind followed by a lone low surrogate, escaped")]
    public void Reading_refuses_any_text_that_is_not_exactly_the_canonical_one(string json, string why)
    {
        SubjectKindsJson.Read(json).ShouldBeNull(why);
    }

    [Fact]
    public void Reading_refuses_a_text_with_a_lone_surrogate_and_never_throws()
    {
        // An nvarchar column keeps a lone surrogate as it was written by hand; the text is then not even well-formed UTF-16 (the theory above cannot carry it,
        // its data are serialized as text).
        foreach (var json in new[] { "[\"\uD800\"]", "[\"Vacation\uDC00\"]", "[\"Vacation\"]\uD800" })
        {
            Should.NotThrow(() => SubjectKindsJson.Read(json)).ShouldBeNull();
        }
    }
}
