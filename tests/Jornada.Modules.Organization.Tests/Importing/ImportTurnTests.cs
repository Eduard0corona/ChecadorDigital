using Jornada.Modules.Organization.Importing;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The turn of the imports of a tenant (06 ENT-ImportJob, Turno por tenant and Orden de toma; 07 §1.7; 05 §9.2; BLK-F1-009 part 9f-2b): at most one in
/// progress; what waits since earlier goes first, across kinds and resumptions; among the confirmations never taken, the lowest <c>AdmissionSequence</c>,
/// whatever their clocks say; a fallen attempt waits again; a halted confirmation neither holds nor waits.
/// </summary>
public sealed class ImportTurnTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 18, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(10);

    [Fact]
    public void RF_ADM_007_one_import_in_progress_holds_the_turn_of_the_tenant_and_nobody_else_takes_it()
    {
        var validating = Job("Validating", queued: -60, attempt: Guid.NewGuid(), progress: -9);
        var waiting = Job("Uploaded", queued: -120);

        ImportTurn.IsInProgress(validating, Now, Deadline).ShouldBeTrue();
        ImportTurn.Next([validating, waiting], Now, Deadline).ShouldBeNull("one in progress: the older upload waits");

        // A confirmation taken and advancing holds it too; a halted one neither holds nor waits.
        var committing = Job("Committing", queued: -30, attempt: Guid.NewGuid(), progress: -1, admission: 4);
        ImportTurn.Next([committing, waiting], Now, Deadline).ShouldBeNull();
        var halted = Job("Committing", queued: -300, attempt: null, halted: -200, admission: 1);
        ImportTurn.IsWaiting(halted, Now, Deadline).ShouldBeFalse();
        ImportTurn.Next([halted, waiting], Now, Deadline).ShouldBe(waiting, "the halted one releases the turn (P-04)");
    }

    [Fact]
    public void RF_ADM_007_an_attempt_without_progress_past_its_deadline_or_given_up_waits_again_and_is_taken_back_in_its_turn()
    {
        var fallen = Job("Validating", queued: -60, attempt: Guid.NewGuid(), progress: -10);
        var givenUp = Job("Validating", queued: -50, attempt: Guid.NewGuid(), progress: null);
        var later = Job("Uploaded", queued: -5);

        ImportTurn.IsInProgress(fallen, Now, Deadline).ShouldBeFalse("its deadline is exactly now");
        ImportTurn.IsWaiting(givenUp, Now, Deadline).ShouldBeTrue();
        ImportTurn.Next([later, givenUp, fallen], Now, Deadline).ShouldBe(fallen, "it waits since earlier");
        ImportTurn.Next([later, givenUp], Now, Deadline).ShouldBe(givenUp);
    }

    [Fact]
    public void RF_ADM_007_what_waits_since_earlier_goes_first_across_kinds_with_the_id_breaking_a_tie()
    {
        var resumed = Job("Committing", queued: -40, resumedBy: Guid.NewGuid(), admission: 9);
        var upload = Job("Uploaded", queued: -30);
        ImportTurn.Next([upload, resumed], Now, Deadline).ShouldBe(resumed, "a resumption competes with the QueuedAtUtc it got");

        var first = Job("Uploaded", queued: -10, id: new Guid("00000000-0000-0000-0000-000000000001"));
        var second = Job("Uploaded", queued: -10, id: new Guid("00000000-0000-0000-0000-000000000002"));
        ImportTurn.Next([second, first], Now, Deadline).ShouldBe(first);

        ImportTurn.Next([Job("Validated", queued: -99), Job("Committed", queued: -98), Job("Failed", queued: -97)], Now, Deadline)
            .ShouldBeNull("finished or validated jobs never wait");
    }

    [Fact]
    public void RF_ADM_007_among_the_confirmations_never_taken_the_lowest_admission_sequence_goes_first_whatever_their_clocks_say()
    {
        // Resolution of the owner of 22-dic-2026 (option A): the clock of the instance that admitted the second ran behind, so it waits "since earlier".
        var admittedFirst = Job("Committing", queued: -10, admission: 7);
        var admittedSecond = Job("Committing", queued: -20, admission: 8);
        var upload = Job("Uploaded", queued: -15);

        ImportTurn.Next([admittedSecond, upload, admittedFirst], Now, Deadline)
            .ShouldBe(admittedFirst, "the set competes with its earliest wait (-20 min), and inside it the lowest sequence goes");

        // The set never jumps ahead of what waits since before its earliest member.
        var older = Job("Uploaded", queued: -25);
        ImportTurn.Next([admittedSecond, older, admittedFirst], Now, Deadline).ShouldBe(older);
    }

    private static ImportTurnJob Job(
        string status,
        int queued,
        Guid? attempt = null,
        int? progress = null,
        int? halted = null,
        Guid? resumedBy = null,
        long? admission = null,
        Guid? id = null) =>
        new(
            id ?? Guid.NewGuid(),
            status,
            Now.AddMinutes(queued),
            attempt,
            progress is { } minutes ? Now.AddMinutes(minutes) : null,
            halted is { } stop ? Now.AddMinutes(stop) : null,
            resumedBy,
            admission);
}
