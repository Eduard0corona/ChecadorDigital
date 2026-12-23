using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The legal hold in the API (BLK-F1-033 part 33d): what a body to place or release a hold needs, the filters of the list, and how a row reads back. The
/// rules of the hold itself are of <see cref="LegalHolds"/> (LegalHoldsTests); here, that each problem lands on the field of the body it comes from.
/// </summary>
public sealed class LegalHoldApiTests
{
    private static readonly Guid Site = Guid.Parse("0193b7a0-0000-7000-8000-00000000a001");
    private static readonly UserId Admin = UserId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000c002"));

    private static readonly PlaceLegalHoldDraft Valid = new("WorkSite", Site, ["Location", "TimeRecord"], "2026-01-01", "2026-06-30", "JL-123/2026", "Demanda laboral");

    [Fact]
    public void A_draft_with_a_kind_a_subject_categories_a_period_a_case_and_a_reason_is_valid()
    {
        Validate(Valid).ShouldBeEmpty();
        Validate(Valid with { PeriodFrom = null, PeriodTo = null }).ShouldBeEmpty("the period is optional");
        Validate(Valid with { PeriodFrom = "2026-03-01", PeriodTo = "2026-03-01" }).ShouldBeEmpty("a period of one day");
    }

    [Fact]
    public void A_hold_of_the_tenant_may_omit_its_subject_but_a_hold_of_a_worker_a_site_or_an_employer_may_not()
    {
        Validate(Valid with { ScopeType = "Tenant", ScopeId = null }).ShouldBeEmpty();

        Fields(Validate(Valid with { ScopeId = null })).ShouldBe(["scopeId"]);
        Fields(Validate(Valid with { ScopeType = "Employee", ScopeId = Guid.Empty })).ShouldBe(["scopeId"]);
        Fields(Validate(Valid with { ScopeType = "Employer", ScopeId = null })).ShouldBe(["scopeId"]);
    }

    [Theory]
    [InlineData("worksite")]
    [InlineData("Site")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0")]
    public void A_kind_of_scope_not_written_exactly_is_reported_once_on_the_kind(string? scopeType)
    {
        // Only on scopeType: a kind that is unknown says nothing of its subject.
        Fields(Validate(Valid with { ScopeType = scopeType, ScopeId = null })).ShouldBe(["scopeType"]);
    }

    [Fact]
    public void A_category_that_does_not_exist_or_that_comes_twice_is_reported_once_on_the_categories()
    {
        Fields(Validate(Valid with { Categories = ["Location", "location"] })).ShouldBe(["categories"]);
        Fields(Validate(Valid with { Categories = ["Location", "2"] })).ShouldBe(["categories"]);
        Fields(Validate(Valid with { Categories = ["Location", null!] })).ShouldBe(["categories"]);
        Fields(Validate(Valid with { Categories = ["Location", "Location"] })).ShouldBe(["categories"]);
    }

    [Fact]
    public void A_hold_without_categories_freezes_nothing_and_is_refused()
    {
        Fields(Validate(Valid with { Categories = null })).ShouldBe(["categories"]);
        Fields(Validate(Valid with { Categories = [] })).ShouldBe(["categories"]);
    }

    [Theory]
    [InlineData("2026-13-01", "2026-06-30", "periodFrom")]
    [InlineData("01/01/2026", "2026-06-30", "periodFrom")]
    [InlineData("2026-01-01", "2026-06-31", "periodTo")]
    [InlineData("2026-01-01", "2026-06-30T00:00:00", "periodTo")]
    [InlineData("2026-07-01", "2026-06-30", "periodTo")]
    public void A_day_not_written_yyyy_MM_dd_or_a_period_that_ends_before_it_starts_is_reported_on_its_field(string from, string to, string field)
    {
        Fields(Validate(Valid with { PeriodFrom = from, PeriodTo = to })).ShouldBe([field]);
    }

    [Fact]
    public void The_case_and_the_reason_are_required_and_bounded_once_trimmed()
    {
        Fields(Validate(Valid with { CaseReference = null })).ShouldBe(["caseReference"]);
        Fields(Validate(Valid with { CaseReference = "   " })).ShouldBe(["caseReference"]);
        Fields(Validate(Valid with { CaseReference = new string('x', LegalHolds.CaseReferenceMaxLength + 1) })).ShouldBe(["caseReference"]);
        Validate(Valid with { CaseReference = "  " + new string('x', LegalHolds.CaseReferenceMaxLength) + "  " }).ShouldBeEmpty("the spaces at the ends are not kept");

        Fields(Validate(Valid with { Reason = null })).ShouldBe(["reason"]);
        Fields(Validate(Valid with { Reason = "\t" })).ShouldBe(["reason"]);
        Fields(Validate(Valid with { Reason = new string('x', LegalHolds.ReasonMaxLength + 1) })).ShouldBe(["reason"]);
        Validate(Valid with { Reason = new string('x', LegalHolds.ReasonMaxLength) }).ShouldBeEmpty();
    }

    [Fact]
    public void Every_problem_of_a_body_is_reported_at_once()
    {
        var errors = Validate(new PlaceLegalHoldDraft("Employee", null, null, "2026-02-30", "2026-01-01", null, null));

        Fields(errors).ShouldBe(["scopeId", "categories", "periodFrom", "caseReference", "reason"], ignoreOrder: true);
        errors.ShouldAllBe(error => error.Type == ErrorType.Validation && error.Code == ErrorCodes.ValidationFailed);
        Fields(Validate(null)).ShouldBe(["body"]);
    }

    [Fact]
    public void Every_problem_of_the_domain_has_a_field_of_the_body()
    {
        foreach (var problem in Enum.GetValues<LegalHoldProblem>())
        {
            var error = LegalHoldRules.ErrorOf(problem);
            error.FieldErrors.ShouldNotBeNull(problem.ToString());
            error.FieldErrors.Keys.Single().ShouldBeOneOf("scopeType", "scopeId", "categories", "periodFrom", "periodTo", "caseReference", "reason");
        }
    }

    [Fact]
    public void A_release_needs_a_reason_of_at_most_four_hundred_characters()
    {
        var validator = new ReleaseLegalHoldValidator();
        Release(validator, null).ShouldBe(["reason"]);
        Release(validator, "  ").ShouldBe(["reason"]);
        Release(validator, new string('x', LegalHolds.ReasonMaxLength + 1)).ShouldBe(["reason"]);
        Release(validator, " " + new string('x', LegalHolds.ReasonMaxLength) + " ").ShouldBeEmpty();
        Fields(LegalHoldRules.ReleaseErrors(null)).ShouldBe(["reason"]);
    }

    [Fact]
    public void The_filters_of_the_list_are_written_exactly_and_a_subject_needs_its_kind()
    {
        var validator = new ListLegalHoldsValidator();

        Fields(validator.Validate(List())).ShouldBeEmpty();
        Fields(validator.Validate(List() with { Status = "Active", ScopeType = "Tenant", Limit = 200 })).ShouldBeEmpty();
        Fields(validator.Validate(List() with { Status = "active" })).ShouldBe(["status"]);
        Fields(validator.Validate(List() with { ScopeType = "Worker" })).ShouldBe(["scopeType"]);
        Fields(validator.Validate(List() with { ScopeId = Site })).ShouldBe(["scopeType"]);
        Fields(validator.Validate(List() with { Limit = 0 })).ShouldBe(["limit"]);
        Fields(validator.Validate(List() with { Limit = 201 })).ShouldBe(["limit"]);
    }

    [Fact]
    public void A_cursor_is_accepted_only_for_the_list_and_the_filters_that_made_it()
    {
        var validator = new ListLegalHoldsValidator();
        var filtered = List() with { Status = "Active", ScopeType = "WorkSite", ScopeId = Site };
        var placedAt = new DateTime(2027, 2, 1, 17, 0, 0, DateTimeKind.Utc);
        var last = Guid.Parse("0193b7a0-0000-7000-8000-0000000000f1");
        var cursor = new NameCursor(placedAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), last).Encode(ListLegalHoldsHandler.Filters(filtered));

        Fields(validator.Validate(filtered with { Cursor = cursor })).ShouldBeEmpty();
        ListLegalHoldsHandler.After(filtered with { Cursor = cursor }).ShouldBe((placedAt, last));

        Fields(validator.Validate(filtered with { Status = "Released", Cursor = cursor })).ShouldBe(["cursor"], "a cursor of other filters");
        Fields(validator.Validate(List() with { Cursor = cursor })).ShouldBe(["cursor"]);
        Fields(validator.Validate(List() with { Cursor = "not-a-cursor" })).ShouldBe(["cursor"]);

        var notTicks = new NameCursor("Location", last).Encode(ListLegalHoldsHandler.Filters(List()));
        Fields(validator.Validate(List() with { Cursor = notTicks })).ShouldBe(["cursor"], "the name of the cursor is the moment of placement");
    }

    [Fact]
    public void A_row_reads_back_with_its_categories_in_the_order_of_the_categories_and_its_version_as_entity_tag()
    {
        var record = Record();

        var view = LegalHoldRules.View(record, ["Selfie", "TimeRecord", "Location"]);

        view.Categories.ShouldBe(["TimeRecord", "Location", "Selfie"]);
        view.PeriodFrom.ShouldBe("2026-01-01");
        view.PeriodTo.ShouldBeNull();
        view.PlacedAt.ShouldBe("2027-02-01T17:00:00.000Z");
        view.ReleasedAt.ShouldBeNull();
        view.Etag.ShouldBe(EntityTags.Format(record.RowVersion));

        var domain = LegalHoldRules.Domain(record, ["Location"]);
        domain.Status.ShouldBe(LegalHoldStatus.Active);
        domain.Scope.Type.ShouldBe(LegalHoldScopeType.WorkSite);
        domain.Scope.Categories.ShouldBe([DataCategory.Location]);
    }

    [Fact]
    public void A_released_row_reads_back_released()
    {
        var record = Record();
        record.Status = nameof(LegalHoldStatus.Released);
        record.ReleasedByUserId = Admin;
        record.ReleasedAtUtc = new DateTime(2027, 3, 1, 18, 30, 0, DateTimeKind.Utc);
        record.ReleaseReason = "Sentencia firme";

        LegalHoldRules.View(record, ["Location"]).ReleasedAt.ShouldBe("2027-03-01T18:30:00.000Z");
        var domain = LegalHoldRules.Domain(record, ["Location"]);
        domain.Status.ShouldBe(LegalHoldStatus.Released);
        domain.Release.ShouldNotBeNull().By.ShouldBe(Admin);
        domain.Release.Reason.ShouldBe("Sentencia firme");
    }

    [Fact]
    public void A_release_without_the_version_read_or_with_another_is_refused_as_stale()
    {
        var record = Record();

        LegalHoldRules.Expect(record, EntityTags.Format(record.RowVersion)).ShouldBeNull();
        LegalHoldRules.Expect(record, null).ShouldNotBeNull().Type.ShouldBe(ErrorType.PreconditionFailed);
        LegalHoldRules.Expect(record, EntityTags.Format([0, 0, 0, 0, 0, 0, 0, 9])).ShouldNotBeNull().Code.ShouldBe(ErrorCodes.ConcurrencyConflict);
        LegalHoldRules.AlreadyReleased().Type.ShouldBe(ErrorType.Conflict);
        LegalHoldRules.AlreadyReleased().Code.ShouldBe(LegalHoldRules.InvalidStateTransition);
    }

    [Fact]
    public void Every_kind_of_scope_has_the_code_of_the_same_name_in_the_events()
    {
        foreach (var type in Enum.GetValues<LegalHoldScopeType>())
        {
            LegalHoldRules.Code(type).ToString().ShouldBe(type.ToString());
            LegalHoldRules.ScopeType(type.ToString()).ShouldBe(type);
        }

        Enum.GetValues<LegalHoldScopeCode>().Length.ShouldBe(Enum.GetValues<LegalHoldScopeType>().Length);
    }

    private static IReadOnlyList<Error> Validate(PlaceLegalHoldDraft? draft) =>
        new PlaceLegalHoldValidator().Validate(new PlaceLegalHoldCommand(Admin, EmployeeScope.WholeTenant, draft!));

    private static List<string> Release(ReleaseLegalHoldValidator validator, string? reason) =>
        Fields(validator.Validate(new ReleaseLegalHoldCommand(Admin, Guid.NewGuid(), "\"AAAAAAAAB9E=\"", new ReleaseLegalHoldDraft(reason))));

    private static ListLegalHoldsQuery List() => new(EmployeeScope.WholeTenant, null, null, null, null, null);

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];

    private static LegalHoldRecord Record() => new()
    {
        Id = Guid.Parse("0193b7a0-0000-7000-8000-0000000000e1"),
        ScopeType = nameof(LegalHoldScopeType.WorkSite),
        ScopeId = Site,
        PeriodFrom = new DateOnly(2026, 1, 1),
        CaseReference = "JL-123/2026",
        Reason = "Demanda laboral",
        Status = nameof(LegalHoldStatus.Active),
        PlacedByUserId = Admin,
        PlacedAtUtc = new DateTime(2027, 2, 1, 17, 0, 0, DateTimeKind.Utc),
        CreatedAtUtc = new DateTime(2027, 2, 1, 17, 0, 0, DateTimeKind.Utc),
        RowVersion = [0, 0, 0, 0, 0, 0, 7, 209],
    };
}
