using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Persistence;

/// <summary>
/// The check constraints of the legal holds, the retention runs and the purge log come from the domain of part 33a-1 and the vocabulary of 06 (BLK-F1-033
/// part 33b-1), so the database and the domain keep one rule: what the domain produces fits the table, and what the domain refuses the table refuses too.
/// </summary>
public sealed class RetentionVocabularyTests
{
    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f2"));
    private static readonly UserId Admin = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f3"));
    private static readonly Instant PlacedAt = Instant.FromUtc(2027, 7, 1, 16, 0);

    [Fact]
    public void D56_the_values_of_the_columns_are_exactly_those_of_06_in_its_order()
    {
        RetentionVocabulary.ScopeTypes.ShouldBe(["Employee", "WorkSite", "Employer", "Tenant"]);
        RetentionVocabulary.HoldStatuses.ShouldBe(["Active", "Released"]);
        RetentionVocabulary.DataCategories.ShouldBe(
        [
            "TimeRecord", "Requests", "Location", "Selfie", "Network", "RiskSignals", "HealthDocuments", "Audit", "Account", "Notifications",
        ]);
        RetentionVocabulary.Stores.ShouldBe(["Sql", "Blob"], "06 ENT-PurgeLogEntry; the cache and the device are a proposed change to 06 first");
        RetentionVocabulary.Actions.ShouldBe(["Truncated", "Deleted", "Dissociated", "Blocked", "HeldSkipped"]);

        // SUPUESTO of part 33b-1: 06 gives no values for the status of a run.
        RetentionVocabulary.RunStatuses.ShouldBe(["Running", "Completed", "Failed"]);
        RetentionVocabulary.OpenRunStatuses.ShouldBe(["Running"]);
        RetentionVocabulary.OpenRunStatuses.ShouldBeSubsetOf(RetentionVocabulary.RunStatuses);
    }

    [Fact]
    public void Every_value_fits_its_column_and_the_lengths_of_the_free_text_are_those_the_domain_checks()
    {
        foreach (var (values, length, column) in new (IReadOnlyList<string> Values, int Length, string Column)[]
        {
            (RetentionVocabulary.ScopeTypes, RetentionVocabulary.ScopeTypeLength, "LegalHold.ScopeType"),
            (RetentionVocabulary.HoldStatuses, RetentionVocabulary.StatusLength, "LegalHold.Status"),
            (RetentionVocabulary.RunStatuses, RetentionVocabulary.StatusLength, "RetentionRun.Status"),
            (RetentionVocabulary.DataCategories, RetentionVocabulary.DataCategoryLength, "DataCategory"),
            (RetentionVocabulary.Stores, RetentionVocabulary.StoreLength, "PurgeLogEntry.Store"),
            (RetentionVocabulary.Actions, RetentionVocabulary.ActionLength, "PurgeLogEntry.Action"),
        })
        {
            foreach (var value in values)
            {
                value.Length.ShouldBeLessThanOrEqualTo(length, $"{column}: {value}");
                value.ShouldMatch("^[A-Za-z]+$", $"{column}: a name of an enum, stored as varchar with a binary collation");
            }
        }

        // 06: vc(16), vc(32), vc(8), vc(16); nvc(120) and nvc(400).
        (RetentionVocabulary.ScopeTypeLength, RetentionVocabulary.StatusLength, RetentionVocabulary.DataCategoryLength, RetentionVocabulary.StoreLength,
            RetentionVocabulary.ActionLength).ShouldBe((16, 16, 32, 8, 16));
        RetentionVocabulary.CaseReferenceLength.ShouldBe(LegalHolds.CaseReferenceMaxLength);
        RetentionVocabulary.ReasonLength.ShouldBe(LegalHolds.ReasonMaxLength);
        (RetentionVocabulary.CaseReferenceLength, RetentionVocabulary.ReasonLength).ShouldBe((120, 400));
    }

    [Fact]
    public void D56_every_hold_the_domain_places_or_releases_fits_the_shape_of_its_status_and_every_status_has_one()
    {
        var placed = LegalHolds.Place(Guid.CreateVersion7(), Draft(), Hr, PlacedAt);
        var released = LegalHolds.Release(placed, Admin, PlacedAt, "Sentencia firme");
        var later = LegalHolds.Release(placed, Admin, PlacedAt.Plus(Duration.FromDays(62)), new string('z', LegalHolds.ReasonMaxLength));
        foreach (var hold in new[] { placed, released, later })
        {
            var shape = RetentionVocabulary.ReleaseShapes.Single(shape => shape.Status == hold.Status);
            (hold.Release is not null).ShouldBe(shape.Released, $"{hold.Status}: CK_LegalHold_Release");
            if (hold.Release is { } release)
            {
                (release.At >= hold.PlacedAt).ShouldBeTrue("never released before its placement");
                release.Reason.Length.ShouldBeInRange(1, RetentionVocabulary.ReasonLength);
            }
        }

        RetentionVocabulary.ReleaseShapes.Select(static shape => shape.Status).ShouldBe(Enum.GetValues<LegalHoldStatus>(), ignoreOrder: true);
        LegalHolds.DecideRelease(placed, PlacedAt.Minus(Duration.FromMilliseconds(1)), "Sentencia firme")
            .ShouldBe(LegalHoldRefusal.BeforePlacement, "the domain refuses what CK_LegalHold_Release refuses");
        LegalHolds.DecideRelease(placed, PlacedAt, string.Empty).ShouldBe(LegalHoldRefusal.ReasonMissing, "and a release without its reason");
    }

    [Fact]
    public void D56_what_the_domain_refuses_in_a_draft_the_checks_of_the_table_refuse_too()
    {
        // Each problem of a draft that a single row can show has its check constraint; "at least one category" spans rows, so the domain and the writer of
        // part 33d hold it (a hold and its categories in one transaction).
        LegalHolds.Check(Draft() with { Scope = Draft().Scope with { ScopeId = Guid.Empty } }).ShouldBe([LegalHoldProblem.ScopeMissing]);
        RetentionVocabulary.ScopeIdCheck.ShouldBe($"[ScopeId] <> '{Guid.Empty}'");
        LegalHolds.Check(Draft() with { Scope = Draft().Scope with { PeriodFrom = new LocalDate(2027, 12, 31), PeriodTo = new LocalDate(2027, 1, 1) } })
            .ShouldBe([LegalHoldProblem.PeriodInverted]);
        RetentionVocabulary.PeriodCheck.ShouldBe("[PeriodFrom] IS NULL OR [PeriodTo] IS NULL OR [PeriodTo] >= [PeriodFrom]");
        LegalHolds.Check(Draft() with { CaseReference = string.Empty }).ShouldBe([LegalHoldProblem.CaseReferenceMissing]);
        RetentionVocabulary.CaseReferenceCheck.ShouldBe("LEN([CaseReference]) > 0");
        LegalHolds.Check(Draft() with { Reason = string.Empty }).ShouldBe([LegalHoldProblem.ReasonMissing]);
        RetentionVocabulary.ReasonCheck.ShouldBe("LEN([Reason]) > 0");
        LegalHolds.Check(Draft() with { Scope = Draft().Scope with { Categories = new HashSet<DataCategory>() } }).ShouldBe([LegalHoldProblem.CategoriesMissing]);
        LegalHolds.Check(Draft() with { Scope = Draft().Scope with { Type = (LegalHoldScopeType)99 } }).ShouldBe([LegalHoldProblem.ScopeTypeUnknown]);
        RetentionVocabulary.ScopeTypeCheck.ShouldBe("[ScopeType] IN ('Employee', 'WorkSite', 'Employer', 'Tenant')");
        RetentionVocabulary.TenantScopeCheck.ShouldBe("[ScopeType] <> 'Tenant' OR [ScopeId] = [TenantId]");
    }

    [Fact]
    public void The_check_constraints_are_written_from_the_vocabulary_and_each_lets_through_what_another_check_refuses()
    {
        RetentionVocabulary.HoldStatusCheck.ShouldBe("[Status] IN ('Active', 'Released')");
        RetentionVocabulary.ReleaseCheck.ShouldBe(
            "[Status] NOT IN ('Active', 'Released') OR "
            + "([Status] = 'Active' AND [ReleasedByUserId] IS NULL AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL) OR "
            + "([Status] = 'Released' AND [ReleasedByUserId] IS NOT NULL AND [ReleasedAtUtc] IS NOT NULL AND [ReleasedAtUtc] >= [PlacedAtUtc] "
            + "AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0)");
        RetentionVocabulary.DataCategoryCheck.ShouldBe(
            "[DataCategory] IN ('TimeRecord', 'Requests', 'Location', 'Selfie', 'Network', 'RiskSignals', 'HealthDocuments', 'Audit', 'Account', 'Notifications')");
        RetentionVocabulary.RunStatusCheck.ShouldBe("[Status] IN ('Running', 'Completed', 'Failed')");
        RetentionVocabulary.RunCompletedCheck.ShouldBe(
            "[Status] NOT IN ('Running', 'Completed', 'Failed') "
            + "OR ([Status] IN ('Running') AND [CompletedAtUtc] IS NULL) "
            + "OR ([Status] NOT IN ('Running') AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [StartedAtUtc])");
        RetentionVocabulary.SummaryJsonCheck.ShouldBe("ISJSON([SummaryJson], OBJECT) = 1");
        RetentionVocabulary.StoreCheck.ShouldBe("[Store] IN ('Sql', 'Blob')");
        RetentionVocabulary.ActionCheck.ShouldBe("[Action] IN ('Truncated', 'Deleted', 'Dissociated', 'Blocked', 'HeldSkipped')");
        RetentionVocabulary.ItemCountCheck.ShouldBe("[ItemCount] >= 0");
        RetentionVocabulary.OriginCheck.ShouldBe(
            "([RetentionRunId] IS NOT NULL AND [ArcoRequestId] IS NULL) OR ([RetentionRunId] IS NULL AND [ArcoRequestId] IS NOT NULL)");
    }

    // A hold on a worker for 2027, of their punches and locations.
    private static LegalHoldDraft Draft() => new(
        new LegalHoldScope(
            LegalHoldScopeType.Employee,
            Guid.Parse("0199c000-0000-7000-8000-0000000000f1"),
            new HashSet<DataCategory> { DataCategory.TimeRecord, DataCategory.Location },
            new LocalDate(2027, 1, 1),
            new LocalDate(2027, 12, 31)),
        "JL-123/2027",
        "Demanda laboral en curso");
}
