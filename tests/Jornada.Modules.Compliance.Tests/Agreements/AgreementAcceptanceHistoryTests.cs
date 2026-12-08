using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Domain.Agreements;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Agreements;

/// <summary>
/// The acceptances of a worker as the contract of Compliance gives them to Attendance (<see cref="AgreementAcceptanceHistory"/>, BLK-F1-020 part 20h): their
/// order and the version in force at an instant (RN-168), the same rule the standings of Compliance read.
/// </summary>
public sealed class AgreementAcceptanceHistoryTests
{
    private static readonly Guid V1 = Guid.Parse("00000001-0000-0000-0000-0000000000a1");
    private static readonly Guid V2 = Guid.Parse("00000002-0000-0000-0000-0000000000a2");
    private static readonly Instant January = Instant.FromUtc(2027, 1, 7, 16, 0);
    private static readonly Instant February = Instant.FromUtc(2027, 2, 3, 16, 0);

    [Fact]
    public void RN_168_the_version_in_force_is_the_last_accepted_at_or_before_the_instant_whatever_the_order_given()
    {
        var history = new AgreementAcceptanceHistory([new(V2, 2, February), new(V1, 1, January)]);

        history.Accepted.Select(static item => item.AgreementVersionId).ShouldBe([V1, V2], "in the order they were recorded");
        history.InForceAt(January - Duration.FromMilliseconds(1)).ShouldBeNull("before the first acceptance: NoAgreement");
        history.InForceAt(January)!.AgreementVersionId.ShouldBe(V1, "an acceptance counts from its own instant");
        history.InForceAt(February - Duration.FromMilliseconds(1))!.AgreementVersionId.ShouldBe(V1, "with v2 pending, the records stay tied to v1");
        history.InForceAt(February)!.AgreementVersionId.ShouldBe(V2);
        AgreementAcceptanceHistory.None.InForceAt(February).ShouldBeNull();
    }

    [Fact]
    public void Two_acceptances_recorded_at_the_same_instant_are_ordered_by_their_number()
    {
        var history = new AgreementAcceptanceHistory([new(V2, 2, January), new(V1, 1, January)]);

        history.InForceAt(January)!.AgreementVersionId.ShouldBe(V2);
    }

    [Fact]
    public void A_null_acceptance_is_rejected()
    {
        Should.Throw<ArgumentException>(() => new AgreementAcceptanceHistory([new(V1, 1, January), null!]));
        Should.Throw<ArgumentNullException>(() => new AgreementAcceptanceHistory(null!));
    }

    [Fact]
    public void Two_histories_with_the_same_acceptances_are_equal_whatever_the_order_they_were_given_in()
    {
        var one = new AgreementAcceptanceHistory([new(V1, 1, January), new(V2, 2, February)]);
        var other = new AgreementAcceptanceHistory([new(V2, 2, February), new(V1, 1, January)]);

        one.ShouldBe(other);
        one.GetHashCode().ShouldBe(other.GetHashCode());
        one.ShouldNotBe(new AgreementAcceptanceHistory([new(V1, 1, January)]));
        new AgreementAcceptanceHistory([]).ShouldBe(AgreementAcceptanceHistory.None);
    }

    [Fact]
    public void RN_168_the_history_of_the_acts_of_a_person_leaves_out_their_declines_which_never_undo_an_acceptance()
    {
        var acts = new[]
        {
            new AgreementAct(V1, 1, AgreementAction.Accepted, January),
            new AgreementAct(V2, 2, AgreementAction.Declined, February),
        };

        var history = AgreementStandings.History(acts);

        history.ShouldBe(new AgreementAcceptanceHistory([new(V1, 1, January)]));
        history.InForceAt(February + Duration.FromDays(1))!.AgreementVersionId.ShouldBe(V1);
    }
}
