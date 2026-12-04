using Jornada.Application.Auditing;
using Jornada.Modules.TimeTracking.Punches;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The entry of an attempt to edit or delete a punch (BLK-F1-006 part 6f-4; RF-MAR-017 CA1, 06 ENT-AuditEntry <c>PunchEditAttempted</c>): the punch by its
/// id and the method, nothing of what the caller sent.
/// </summary>
public sealed class PunchEditAttemptTests
{
    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task An_attempt_is_one_entry_with_the_punch_and_the_method(string method)
    {
        var trail = new RecordingTrail();
        var punch = Guid.CreateVersion7();

        var result = await new RecordPunchEditAttemptHandler(trail).Handle(new RecordPunchEditAttemptCommand(punch, method), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var entry = trail.Records.ShouldHaveSingleItem();
        (entry.Action, entry.EntityType, entry.EntityId).ShouldBe(("PunchEditAttempted", "Punch", punch.ToString("D")));
        entry.Scope.ShouldNotBeNull().ToJsonString().ShouldBe($$"""{"method":"{{method}}"}""");
        entry.Changes.ShouldBeEmpty();
        entry.Reason.ShouldBeNull();
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("put")]
    public async Task Only_an_edit_or_a_deletion_is_an_attempt(string method)
    {
        var trail = new RecordingTrail();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() =>
            new RecordPunchEditAttemptHandler(trail).Handle(new RecordPunchEditAttemptCommand(Guid.CreateVersion7(), method), TestContext.Current.CancellationToken));
        trail.Records.ShouldBeEmpty();
    }

    private sealed class RecordingTrail : IAuditTrail
    {
        public List<AuditRecord> Records { get; } = [];

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return Task.FromResult((long)Records.Count);
        }
    }
}
