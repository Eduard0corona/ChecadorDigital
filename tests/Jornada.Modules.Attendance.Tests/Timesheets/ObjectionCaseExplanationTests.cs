using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The explanation of the close of a case as HR reads it in the detail (BLK-F1-028 part 28g-2b-1, <c>PA-028-52</c>): its text only from the note its event
/// names when it is the <c>CaseResolution</c> of this case and worker; a suppressed one says so, and a missing or foreign one is an inconsistency
/// (<c>Missing</c>), never "without explanation" nor the text of another case.
/// </summary>
public sealed class ObjectionCaseExplanationTests
{
    private const string Text = "Los marcajes coinciden con la bitácora de vigilancia.";

    private static readonly EmployeeId Worker = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e3"));

    private static readonly TimesheetObjectionCaseRecord Case = new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-0000000000c1"),
        EmployeeId = Worker,
        Status = "Resolved",
    };

    [Fact]
    public void The_explanation_of_this_case_comes_with_its_text()
    {
        ObjectionCaseReadHandler.Explanation(Case, Note()).ShouldBe(new CaseExplanationView("Available", Text));
    }

    [Fact]
    public void A_suppressed_explanation_says_so_without_text()
    {
        var suppressed = Note();
        suppressed.Text = null;
        suppressed.Salt = null;
        suppressed.SuppressedAtUtc = new DateTime(2034, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        ObjectionCaseReadHandler.Explanation(Case, suppressed).ShouldBe(new CaseExplanationView("Suppressed", null));
    }

    [Fact]
    public void A_note_that_is_not_there_or_not_the_explanation_of_this_case_is_missing_never_its_text()
    {
        ObjectionCaseReadHandler.Explanation(Case, note: null).ShouldBe(new CaseExplanationView("Missing", null), "the event names a note that is not there");

        var otherCase = Note();
        otherCase.SubjectId = Guid.Parse("0199c000-0000-7000-8000-0000000000c2");
        var otherWorker = Note();
        otherWorker.EmployeeId = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000e4"));
        var otherKind = Note();
        otherKind.Kind = "TimesheetComment";
        var noText = Note();
        noText.Text = null;
        foreach (var note in new[] { otherCase, otherWorker, otherKind, noText })
        {
            ObjectionCaseReadHandler.Explanation(Case, note).ShouldBe(new CaseExplanationView("Missing", null));
        }
    }

    private static AttendanceNoteRecord Note() => new()
    {
        Id = Guid.Parse("0199c000-0000-7000-8000-0000000000a1"),
        EmployeeId = Worker,
        Kind = AttendanceVocabulary.CaseResolutionNote,
        SubjectId = Case.Id,
        Text = Text,
        Salt = new byte[32],
        Commitment = new byte[32],
        AuthorUserId = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f4")),
        CreatedAtUtc = new DateTime(2027, 1, 19, 18, 34, 0, DateTimeKind.Utc),
    };
}

/// <summary>
/// The name of who acted on a case or took it (BLK-F1-028 part 28g-2b-1, <c>PA-028-52</c>, recommendation 8180662061 point 1): only for the memberships
/// listed one by one, <c>Active</c> and <c>Suspended</c>; every other state, and a person not in the tenant, has no name.
/// </summary>
public sealed class ObjectionCaseActorNameTests
{
    private static readonly UserId Person = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f5"));

    [Theory]
    [InlineData(Jornada.Application.Authorization.TenantMemberStatus.Active, "Hilda")]
    [InlineData(Jornada.Application.Authorization.TenantMemberStatus.Suspended, "Hilda")]
    [InlineData(Jornada.Application.Authorization.TenantMemberStatus.Invited, null)]
    [InlineData(Jornada.Application.Authorization.TenantMemberStatus.Revoked, null)]
    [InlineData(Jornada.Application.Authorization.TenantMemberStatus.None, null)]
    public void Only_a_member_who_still_belongs_to_the_tenant_has_a_name(Jornada.Application.Authorization.TenantMemberStatus status, string? name)
    {
        var people = new Dictionary<UserId, Jornada.Application.Authorization.TenantMember>
        {
            [Person] = new(Person, "Hilda", status, HasMfa: false, Employee: null),
        };

        ObjectionCaseReadHandler.NameOf(people, Person).ShouldBe(name);
    }

    [Fact]
    public void Every_state_of_a_membership_is_decided_one_by_one()
    {
        // A state added later fails here until someone decides whether it shows the name (no open negative rule).
        Enum.GetValues<Jornada.Application.Authorization.TenantMemberStatus>().ShouldBe(
        [
            Jornada.Application.Authorization.TenantMemberStatus.None,
            Jornada.Application.Authorization.TenantMemberStatus.Invited,
            Jornada.Application.Authorization.TenantMemberStatus.Active,
            Jornada.Application.Authorization.TenantMemberStatus.Suspended,
            Jornada.Application.Authorization.TenantMemberStatus.Revoked,
        ]);
        ObjectionCaseReadHandler.NamedStatuses.ShouldBe(
            [Jornada.Application.Authorization.TenantMemberStatus.Active, Jornada.Application.Authorization.TenantMemberStatus.Suspended], ignoreOrder: true);
    }

    [Fact]
    public void A_person_not_in_the_tenant_has_no_name() =>
        ObjectionCaseReadHandler.NameOf(new Dictionary<UserId, Jornada.Application.Authorization.TenantMember>(), Person).ShouldBeNull();
}
