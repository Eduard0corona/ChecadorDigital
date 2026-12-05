using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The comment of the envelope (RF-MAR-001, 07 <c>PunchEnvelope.comment</c>): its shape, its place in the canonical envelope (RN-023) and its commitment in
/// the body of <c>PunchRecorded</c> (06 §5.3, 05 §5.3).
/// </summary>
public sealed class PunchCommentTests
{
    private static readonly Guid Key = Guid.Parse("0193F2A9-0A1B-7C2D-8E3F-405162738495");

    [Fact]
    public void An_envelope_without_a_comment_or_with_a_null_one_is_valid()
    {
        Errors(null).ShouldBeEmpty();
        Errors("Salí por la puerta norte").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void A_blank_comment_is_refused_instead_of_kept(string comment) =>
        Errors(comment).ShouldHaveSingleItem().ShouldBe(("envelope.comment", "El comentario está en blanco: escríbelo o quítalo."));

    [Fact]
    public void A_comment_has_at_most_280_UTF16_code_units()
    {
        Errors(new string('a', PunchNoteKinds.CommentMaxLength)).ShouldBeEmpty();
        Errors(new string('a', PunchNoteKinds.CommentMaxLength + 1)).ShouldHaveSingleItem().ShouldBe(("envelope.comment", "El comentario tiene más de 280 caracteres."));

        // As the note of the worker: an emoji outside the basic plane takes two code units.
        Errors(string.Concat(Enumerable.Repeat("🚪", 140))).ShouldBeEmpty();
        Errors(string.Concat(Enumerable.Repeat("🚪", 140)) + "a").ShouldHaveSingleItem();
    }

    [Fact]
    public void A_comment_with_a_lone_surrogate_is_refused_because_it_has_no_UTF8() =>
        Errors("antes \uD83D después").ShouldHaveSingleItem().ShouldBe(("envelope.comment", "El comentario tiene caracteres que no son válidos."));

    [Fact]
    public void The_comment_enters_the_canonical_envelope_exactly_as_written_and_an_absent_one_leaves_it_as_before()
    {
        var bare = Envelope(null);
        PunchLedger.WebEnvelope(bare).ContainsKey("comment").ShouldBeFalse("an envelope without a comment keeps the hash it had before part 6h-2");

        var commented = PunchLedger.WebEnvelope(bare with { Comment = " Salí por la puerta norte " });
        ((string?)commented["comment"]).ShouldBe(" Salí por la puerta norte ", "no trimming: the hash covers what the client sent");
        commented.Count.ShouldBe(7, "the five fields, the version of the client and the comment");
    }

    [Fact]
    public void The_body_of_PunchRecorded_carries_the_commitment_of_the_comment_in_base64url_without_padding()
    {
        var punch = new Punch
        {
            ClientPunchId = Key,
            PunchType = "ClockIn",
            Channel = "Web",
            TrustedTimeSource = "ServerReceipt",
            TimeEvidenceStatus = "ServerObserved",
            CaptureTimeZone = "America/Mexico_City",
            InitialStatus = "Valid",
            EnvelopeSha256 = new byte[32],
            CommentCommitment = [.. Enumerable.Range(224, 32).Select(static value => (byte)value)],
        };
        var verification = PunchVerification.Of(new MethodRequirement([[VerificationMethod.WebIp]]), new Dictionary<VerificationMethod, MethodOutcome>());

        var body = PunchLedger.PunchRecordedBody(punch, verification, [], ipCheck: null);

        // 05 §5.3: every binary in base64url without padding (the URL alphabet: '-' and '_'), as locationCommitment in the golden vectors.
        ((string?)body["commentCommitment"]).ShouldBe("4OHi4-Tl5ufo6err7O3u7_Dx8vP09fb3-Pn6-_z9_v8");
        body["locationCommitment"].ShouldBeNull();
        body["ipCommitment"].ShouldBeNull();
    }

    private static PunchEnvelope Envelope(string? comment) =>
        new(1, Key, "ClockIn", new EnvelopeTime("2027-01-15T09:02:30.000-06:00"), "America/Mexico_City", AppVersion: "1.0.0", Comment: comment);

    private static IEnumerable<(string Field, string Message)> Errors(string? comment) =>
        new RecordPunchValidator()
            .Validate(new RecordPunchCommand(UserId.From(Guid.CreateVersion7()), new PunchSubmission(Envelope(comment), null), ClientNetwork.Unknown))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
