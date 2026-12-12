using Jornada.Modules.Compliance.Domain.Documents;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Documents;

/// <summary>The life of a version (RN-189) and which version a person still has to accept or see (PRV-007).</summary>
public sealed class DocumentVersionsTests
{
    private static readonly Instant Start = Instant.FromUtc(2027, 1, 4, 16, 0);

    [Fact]
    public void RN_189_only_a_draft_is_edited_or_published_and_only_the_version_in_force_is_superseded_or_retired()
    {
        var allowed = new List<(DocumentVersionStatus, DocumentVersionAction, DocumentVersionStatus)>();
        foreach (var status in Enum.GetValues<DocumentVersionStatus>())
        {
            foreach (var action in Enum.GetValues<DocumentVersionAction>())
            {
                if (DocumentVersions.Allows(status, action))
                {
                    allowed.Add((status, action, DocumentVersions.After(status, action)));
                }
                else
                {
                    Should.Throw<InvalidOperationException>(() => DocumentVersions.After(status, action));
                }
            }
        }

        allowed.ShouldBe(
        [
            (DocumentVersionStatus.Draft, DocumentVersionAction.Edit, DocumentVersionStatus.Draft),
            (DocumentVersionStatus.Draft, DocumentVersionAction.Publish, DocumentVersionStatus.Published),
            (DocumentVersionStatus.Published, DocumentVersionAction.Supersede, DocumentVersionStatus.Superseded),
            (DocumentVersionStatus.Published, DocumentVersionAction.Retire, DocumentVersionStatus.Retired),
        ]);
    }

    [Fact]
    public void PRV_007_whoever_accepted_an_earlier_version_is_asked_again_only_after_a_substantial_one()
    {
        var v1 = Version(1, DocumentVersionStatus.Superseded, substantial: true);
        var v2Minor = Version(2, DocumentVersionStatus.Published, substantial: false);

        DocumentVersions.Pending([v1, v2Minor], lastNumber: 1).ShouldBeNull("a minor change is notified, not accepted again");
        DocumentVersions.Pending([v1, v2Minor], lastNumber: null).ShouldBe(v2Minor, "whoever never accepted is asked for the version in force");

        var v2Substantial = v2Minor with { IsSubstantial = true };
        DocumentVersions.Pending([v1, v2Substantial], lastNumber: 1).ShouldBe(v2Substantial);
        DocumentVersions.Pending([v1, v2Substantial], lastNumber: 2).ShouldBeNull();
    }

    [Fact]
    public void A_substantial_version_already_superseded_by_a_minor_one_still_asks_for_the_version_in_force()
    {
        var v1 = Version(1, DocumentVersionStatus.Superseded, substantial: true);
        var v2 = Version(2, DocumentVersionStatus.Superseded, substantial: true);
        var v3 = Version(3, DocumentVersionStatus.Published, substantial: false);

        DocumentVersions.Pending([v3, v1, v2], lastNumber: 1).ShouldBe(v3);
        DocumentVersions.Pending([v3, v1, v2], lastNumber: 2).ShouldBeNull();
    }

    [Fact]
    public void Without_a_version_in_force_there_is_nothing_to_accept()
    {
        var v1 = Version(1, DocumentVersionStatus.Retired, substantial: true);

        DocumentVersions.InForce([v1]).ShouldBeNull();
        DocumentVersions.Pending([v1], lastNumber: null).ShouldBeNull();
        DocumentVersions.Pending([], lastNumber: null).ShouldBeNull();
    }

    private static PublishedVersion Version(int number, DocumentVersionStatus status, bool substantial) =>
        new(new Guid(number, 0, 0, new byte[8]), number, status, substantial, Start.Plus(Duration.FromDays(30 * number)));
}
