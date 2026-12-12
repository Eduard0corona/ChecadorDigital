using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Agreements;

/// <summary>The standing of a person before the agreement (RN-168), the machine of the acceptance (RN-189) and the version in force at an instant.</summary>
public sealed class AgreementStandingTests
{
    private static readonly Instant January = Instant.FromUtc(2027, 1, 4, 16, 0);
    private static readonly Instant February = Instant.FromUtc(2027, 2, 1, 16, 0);

    private static readonly PublishedVersion V1 = new(Guid.Parse("00000001-0000-0000-0000-000000000000"), 1, DocumentVersionStatus.Superseded, true, January);
    private static readonly PublishedVersion V2 = new(Guid.Parse("00000002-0000-0000-0000-000000000000"), 2, DocumentVersionStatus.Published, true, February);

    [Fact]
    public void CP_40_with_v2_published_whoever_accepted_v1_stays_tied_to_it_pending_v2_and_a_new_worker_has_no_agreement()
    {
        var withV1 = AgreementStandings.Of([Accepted(V1, January.Plus(Duration.FromDays(3)))], [V1, V2]);
        withV1.ShouldBe(new(EmployeeAgreementStatus.PendingReacceptance, V1.Id, V2), "NewerVersionPending: records stay tied to v1");

        var newcomer = AgreementStandings.Of([], [V1, V2]);
        newcomer.ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, V2));

        AgreementStandings.InForceAt([Accepted(V1, January.Plus(Duration.FromDays(3)))], February.Plus(Duration.FromDays(1))).ShouldBe(V1.Id);
        AgreementStandings.InForceAt([], February.Plus(Duration.FromDays(1))).ShouldBeNull("NoAgreement");
    }

    [Fact]
    public void RN_189_accepting_the_version_pending_leaves_nothing_pending()
    {
        var acts = new[] { Accepted(V1, January), Accepted(V2, February.Plus(Duration.FromHours(1))) };

        AgreementStandings.Of(acts, [V1, V2]).ShouldBe(new(EmployeeAgreementStatus.Accepted, V2.Id, null));
    }

    [Fact]
    public void D15_declining_is_recorded_without_undoing_an_earlier_acceptance_and_is_not_terminal()
    {
        var declinedOnly = new[] { Declined(V2, February.Plus(Duration.FromHours(1))) };
        AgreementStandings.Of(declinedOnly, [V1, V2]).ShouldBe(new(EmployeeAgreementStatus.Declined, null, V2));

        var acceptedThenDeclined = new[] { Accepted(V1, January), Declined(V2, February.Plus(Duration.FromHours(1))) };
        AgreementStandings.Of(acceptedThenDeclined, [V1, V2]).ShouldBe(new(EmployeeAgreementStatus.Declined, V1.Id, V2), "records stay tied to v1");
        AgreementStandings.InForceAt(acceptedThenDeclined, February.Plus(Duration.FromDays(2))).ShouldBe(V1.Id);

        var declinedThenAccepted = new[] { Declined(V2, February.Plus(Duration.FromHours(1))), Accepted(V2, February.Plus(Duration.FromDays(4))) };
        AgreementStandings.Of(declinedThenAccepted, [V1, V2]).ShouldBe(new(EmployeeAgreementStatus.Accepted, V2.Id, null));
    }

    [Fact]
    public void A_decline_of_an_earlier_version_does_not_count_once_a_new_substantial_one_is_pending()
    {
        var v2 = V2 with { Status = DocumentVersionStatus.Superseded };
        var v3 = new PublishedVersion(Guid.Parse("00000003-0000-0000-0000-000000000000"), 3, DocumentVersionStatus.Published, true, February.Plus(Duration.FromDays(30)));

        var standing = AgreementStandings.Of([Accepted(V1, January), Declined(v2, February.Plus(Duration.FromHours(1)))], [V1, v2, v3]);

        standing.ShouldBe(new(EmployeeAgreementStatus.PendingReacceptance, V1.Id, v3));
    }

    [Fact]
    public void PRV_007_after_a_minor_version_whoever_accepted_keeps_their_acceptance_and_a_newcomer_is_asked_for_the_new_one()
    {
        var minor = V2 with { IsSubstantial = false };

        AgreementStandings.Of([Accepted(V1, January)], [V1, minor]).ShouldBe(new(EmployeeAgreementStatus.Accepted, V1.Id, null));
        AgreementStandings.Of([], [V1, minor]).ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, minor));
    }

    [Fact]
    public void A_retired_agreement_leaves_nothing_pending_and_keeps_the_acceptances_given()
    {
        var retired = V2 with { Status = DocumentVersionStatus.Retired };

        AgreementStandings.Of([Accepted(V1, January)], [V1, retired]).ShouldBe(new(EmployeeAgreementStatus.Accepted, V1.Id, null));
        AgreementStandings.Of([], [V1, retired]).ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, null));
    }

    [Fact]
    public void RN_189_only_the_exact_version_pending_is_accepted_or_declined_and_HR_only_registers_acceptances()
    {
        var newcomer = AgreementStandings.Of([], [V1, V2]);

        AgreementStandings.Decide(newcomer, AgreementAction.Accepted, AgreementChannel.Web, V2.Id).ShouldBe(AgreementRefusal.None);
        AgreementStandings.Decide(newcomer, AgreementAction.Declined, AgreementChannel.App, V2.Id).ShouldBe(AgreementRefusal.None);
        AgreementStandings.Decide(newcomer, AgreementAction.Accepted, AgreementChannel.Paper, V2.Id).ShouldBe(AgreementRefusal.None);
        AgreementStandings.Decide(newcomer, AgreementAction.Accepted, AgreementChannel.Cct, V2.Id).ShouldBe(AgreementRefusal.None);
        AgreementStandings.Decide(newcomer, AgreementAction.Accepted, AgreementChannel.InternalRegulation, V2.Id).ShouldBe(AgreementRefusal.None);
        AgreementStandings.Decide(newcomer, AgreementAction.Accepted, AgreementChannel.Web, V1.Id).ShouldBe(AgreementRefusal.NotThePendingVersion);
        AgreementStandings.Decide(newcomer, AgreementAction.Declined, AgreementChannel.Paper, V2.Id).ShouldBe(AgreementRefusal.ChannelNotForAction);
        AgreementStandings.Decide(newcomer, AgreementAction.Declined, AgreementChannel.Cct, V2.Id).ShouldBe(AgreementRefusal.ChannelNotForAction);
        AgreementStandings.Decide(newcomer, AgreementAction.Declined, AgreementChannel.InternalRegulation, V2.Id).ShouldBe(AgreementRefusal.ChannelNotForAction);

        var current = AgreementStandings.Of([Accepted(V2, February.Plus(Duration.FromHours(1)))], [V1, V2]);
        AgreementStandings.Decide(current, AgreementAction.Accepted, AgreementChannel.Web, V2.Id).ShouldBe(AgreementRefusal.NothingPending);
        AgreementStandings.Decide(current, AgreementAction.Declined, AgreementChannel.Web, V2.Id).ShouldBe(AgreementRefusal.NothingPending);

        var declined = AgreementStandings.Of([Declined(V2, February.Plus(Duration.FromHours(1)))], [V1, V2]);
        AgreementStandings.Decide(declined, AgreementAction.Declined, AgreementChannel.Web, V2.Id).ShouldBe(AgreementRefusal.AlreadyDeclined);
        AgreementStandings.Decide(declined, AgreementAction.Accepted, AgreementChannel.Web, V2.Id).ShouldBe(AgreementRefusal.None);
    }

    [Fact]
    public void RN_168_the_version_in_force_at_an_instant_is_the_last_accepted_at_or_before_it()
    {
        var acceptedV1 = January.Plus(Duration.FromDays(3));
        var acceptedV2 = February.Plus(Duration.FromDays(2));
        var acts = new[] { Accepted(V2, acceptedV2), Accepted(V1, acceptedV1), Declined(V2, February.Plus(Duration.FromHours(1))) };

        AgreementStandings.InForceAt(acts, acceptedV1.Minus(Duration.FromMilliseconds(1))).ShouldBeNull();
        AgreementStandings.InForceAt(acts, acceptedV1).ShouldBe(V1.Id);
        AgreementStandings.InForceAt(acts, acceptedV2.Minus(Duration.FromMilliseconds(1))).ShouldBe(V1.Id);
        AgreementStandings.InForceAt(acts, acceptedV2).ShouldBe(V2.Id);
    }

    private static AgreementAct Accepted(PublishedVersion version, Instant at) => new(version.Id, version.Number, AgreementAction.Accepted, at);

    private static AgreementAct Declined(PublishedVersion version, Instant at) => new(version.Id, version.Number, AgreementAction.Declined, at);
}
