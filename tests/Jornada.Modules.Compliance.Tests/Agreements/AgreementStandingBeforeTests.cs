using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Agreements;

/// <summary>
/// The standing of a person before the agreement just before a moment (04 §2.2 <c>AgreementStatus</c>, MET-045; BLK-F1-032 part 32b-1): only what was
/// published and recorded before it counts, by the same rule as the standing now.
/// </summary>
public sealed class AgreementStandingBeforeTests
{
    private static readonly Instant January = Instant.FromUtc(2027, 1, 4, 16, 0);
    private static readonly Instant February = Instant.FromUtc(2027, 2, 1, 16, 0);

    private static readonly PublishedVersion V1 = new(Guid.Parse("00000001-0000-0000-0000-000000000000"), 1, DocumentVersionStatus.Superseded, true, January);
    private static readonly PublishedVersion V2 = new(Guid.Parse("00000002-0000-0000-0000-000000000000"), 2, DocumentVersionStatus.Published, true, February);

    private static readonly AgreementAct[] Acts =
    [
        new(V1.Id, 1, AgreementAction.Accepted, January.Plus(Duration.FromDays(3))),
        new(V2.Id, 2, AgreementAction.Declined, February.Plus(Duration.FromHours(1))),
    ];

    [Fact]
    public void MET_045_before_a_moment_only_the_versions_published_and_the_acts_recorded_before_it_count()
    {
        var inForceV1 = V1 with { Status = DocumentVersionStatus.Published };

        Before(January).ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, null), "v1 is published at that very moment, not before");
        Before(January.Plus(Duration.FromDays(1))).ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, inForceV1), "v1 in force then, not superseded");
        Before(January.Plus(Duration.FromDays(3))).ShouldBe(new(EmployeeAgreementStatus.WithoutAgreement, null, inForceV1), "the act at that moment does not count");
        Before(January.Plus(Duration.FromDays(4))).ShouldBe(new(EmployeeAgreementStatus.Accepted, V1.Id, null));
        Before(February.Plus(Duration.FromMinutes(30))).ShouldBe(new(EmployeeAgreementStatus.PendingReacceptance, V1.Id, V2), "v2 pending, not declined yet");
        Before(February.Plus(Duration.FromDays(1))).ShouldBe(new(EmployeeAgreementStatus.Declined, V1.Id, V2));
        Before(February.Plus(Duration.FromDays(1))).ShouldBe(AgreementStandings.Of(Acts, [V1, V2]), "after the last act and version, the standing now");
    }

    [Fact]
    public void A_version_retired_now_counts_as_retired_at_every_moment_since_06_does_not_keep_when()
    {
        var retired = V2 with { Status = DocumentVersionStatus.Retired };

        AgreementStandings.Before([Acts[0]], [V1, retired], February.Plus(Duration.FromDays(1)))
            .ShouldBe(new(EmployeeAgreementStatus.Accepted, V1.Id, null), "nothing is pending once the version in force is retired");
        AgreementStandings.Before([Acts[0]], [V1, retired], February.Plus(Duration.FromMinutes(30)))
            .ShouldBe(new(EmployeeAgreementStatus.Accepted, V1.Id, null), "SUPUESTO: before it was retired, it reads as retired too");
    }

    [Fact]
    public void Each_status_has_the_same_name_in_the_contract()
    {
        Enum.GetNames<AgreementStatus>().ShouldBe(Enum.GetNames<EmployeeAgreementStatus>(), ignoreOrder: true);
        foreach (var status in Enum.GetValues<EmployeeAgreementStatus>())
        {
            AgreementStandings.Contract(status).ToString().ShouldBe(status.ToString());
        }

        Should.Throw<ArgumentOutOfRangeException>(() => AgreementStandings.Contract((EmployeeAgreementStatus)99));
    }

    private static AgreementStanding Before(Instant moment) => AgreementStandings.Before(Acts, [V1, V2], moment);
}
