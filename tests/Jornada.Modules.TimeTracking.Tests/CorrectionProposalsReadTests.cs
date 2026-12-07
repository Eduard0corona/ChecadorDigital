using Jornada.Modules.TimeTracking.Corrections;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The kind of a correction and the type of a proposed punch are read by their exact name (07 §5, BLK-F1-019 part 19c-1): <see cref="Enum.TryParse{TEnum}(string?, bool, out TEnum)"/>
/// also reads a number, spaces around the name and a list separated by commas (the OR of its members, which can be another defined member), and a
/// correction of a kind that nobody sent would reach the worker (RN-161).
/// </summary>
public sealed class CorrectionProposalsReadTests
{
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Guid Employee = Guid.CreateVersion7();
    private static readonly Guid Punch = Guid.CreateVersion7();

    [Theory]
    [InlineData("AddPunch")]
    [InlineData("ChangeTime")]
    [InlineData("ChangeType")]
    [InlineData("InvalidatePunch")]
    [InlineData("ReassignWorkdayDate")]
    public void Each_kind_is_read_by_its_name(string kind)
    {
        var (_, errors) = CorrectionProposals.Read(new CorrectionSimulationRequest(Employee, "2027-01-15", kind, Punch, null), Evening);
        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldNotContain("kind");
    }

    [Theory]
    [InlineData("ChangeTime,ChangeType")]
    [InlineData("AddPunch,ChangeTime")]
    [InlineData("ChangeTime, ChangeType")]
    [InlineData(" InvalidatePunch")]
    [InlineData("InvalidatePunch ")]
    [InlineData("3")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("invalidatepunch")]
    public void A_kind_that_is_not_the_exact_name_of_one_member_is_refused(string kind)
    {
        var (target, errors) = CorrectionProposals.Read(new CorrectionSimulationRequest(Employee, "2027-01-15", kind, Punch, null), Evening);
        target.ShouldBeNull();
        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["kind"]);
    }

    [Theory]
    [InlineData("BreakEnd,BreakStart")]
    [InlineData("ClockIn,BreakStart")]
    [InlineData(" ClockIn")]
    [InlineData("1")]
    [InlineData("clockout")]
    public void A_proposed_type_that_is_not_the_exact_name_of_one_member_is_refused(string type)
    {
        var request = new CorrectionSimulationRequest(Employee, "2027-01-15", "ChangeType", Punch, new ProposedValues(type, null, null));
        var (target, errors) = CorrectionProposals.Read(request, Evening);
        target.ShouldBeNull();
        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["proposed.punchType"]);
    }
}
