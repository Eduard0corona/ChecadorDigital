using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>The body of <c>POST /punches/{punchId}/annotations</c> (07 §3, D30): the note, at most 1,000 characters.</summary>
/// <param name="Text">The note, as the worker writes it.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchAnnotationRequest(string? Text);

/// <summary>A note of the worker about a punch (D30).</summary>
/// <param name="AnnotationId">Its id.</param>
/// <param name="PunchId">The punch it is about.</param>
/// <param name="Text">The note as the worker wrote it; null once the retention suppressed it (its commitment stays in the chain).</param>
/// <param name="RecordedAt">When it was saved (RFC 3339 UTC with milliseconds).</param>
internal sealed record PunchAnnotationView(Guid AnnotationId, Guid PunchId, string? Text, string RecordedAt);

/// <summary>The notes of a punch, oldest first.</summary>
/// <param name="Items">The notes.</param>
internal sealed record PunchAnnotationList(IReadOnlyList<PunchAnnotationView> Items);

/// <summary>
/// A worker adds a note to one of their punches (07 §3 <c>POST /punches/{punchId}/annotations</c>, D30). The punch is never touched: the note is a new
/// fact beside it.
/// </summary>
/// <param name="Person">The authenticated person.</param>
/// <param name="PunchId">The punch of the path.</param>
/// <param name="Text">The note.</param>
internal sealed record AnnotatePunchCommand(UserId Person, Guid PunchId, string? Text) : ICommand<PunchAnnotationView>;

/// <summary>The shape of the note; never its text in the messages.</summary>
internal sealed class AnnotatePunchValidator : IValidator<AnnotatePunchCommand>
{
    public IReadOnlyList<Error> Validate(AnnotatePunchCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (string.IsNullOrWhiteSpace(instance.Text))
        {
            return [Invalid("Escribe la nota.")];
        }

        // 06: nvc(1000), so 1,000 UTF-16 code units, as the column counts them (an emoji outside the basic plane counts two).
        if (instance.Text.Length > PunchNoteKinds.TextMaxLength)
        {
            return [Invalid("La nota tiene más de 1,000 caracteres.")];
        }

        // A lone surrogate has no UTF-8: the commitment could not prove the text the column keeps.
        return PunchNotes.IsWellFormed(instance.Text) ? [] : [Invalid("La nota tiene caracteres que no son válidos.")];
    }

    private static Error Invalid(string message) => Error.InvalidField("text", ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Keeps the note of the worker (D30) in one transaction: the <c>PunchNote</c> with its text, its salt and its commitment; the entry
/// <c>PunchAnnotationAdded</c> in the chain of the worker, under the employer of the punch; and the <c>PunchAnnotation</c> with its <c>LedgerSeq</c>. Only
/// for a canonical punch of the worker of the person: any other punch, of another worker, a provisional row of the walking skeleton or one that does not
/// exist, answers 404, so the endpoint never says whether a punch of someone else exists. The note does not change the punch, its view, its status nor
/// the state of the worker, and no calculation reads it: no integration event.
/// </summary>
internal sealed class AnnotatePunchHandler(
    TimeTrackingDbContext context, ITenantMembers members, IIntegrityLedger ledger, IClock clock, TimeProvider timeProvider)
    : ICommandHandler<AnnotatePunchCommand, PunchAnnotationView>
{
    public async Task<Result<PunchAnnotationView>> Handle(AnnotatePunchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return PunchNotes.NotFound();
        }

        var punch = await context.Punches.AsNoTracking()
            .Where(row => row.Id == command.PunchId && row.EmployeeId == employee && row.LedgerSeq != null)
            .Select(static row => new { row.Id, row.EmployerId })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (punch?.EmployerId is not { } employer)
        {
            return PunchNotes.NotFound();
        }

        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        var recordedAt = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var text = command.Text!;
        var salt = RandomNumberGenerator.GetBytes(PunchNotes.SaltLength);
        var commitment = PunchNotes.Commitment(salt, text);
        var note = new PunchNote
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            EmployeeId = employee,
            Kind = PunchNoteKinds.PunchAnnotation,
            SubjectId = punch.Id,
            Text = text,
            Salt = salt,
            Commitment = commitment,
            AuthorUserId = command.Person,
            CreatedAtUtc = recordedAt,
        };
        var annotation = new PunchAnnotation
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            PunchId = punch.Id,
            EmployeeId = employee,
            NoteId = note.Id,
            Commitment = commitment,
            RecordedAtUtc = recordedAt,
            ActorUserId = command.Person,
            ActorKind = PunchVocabulary.UserActor,
        };

        // 05 §5.5: the entry first, so the annotation carries its seq; the note, the entry and the annotation commit together or not at all.
        var receipt = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.PunchAnnotationAdded, annotation.Id, PunchLedger.PunchAnnotationAddedBody(annotation)),
            cancellationToken).ConfigureAwait(false);
        annotation.LedgerSeq = receipt.Seq;
        context.PunchNotes.Add(note);
        context.PunchAnnotations.Add(annotation);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return PunchNotes.View(annotation, note.Text);
    }
}

/// <summary>
/// The notes of one punch (07 §3 <c>GET /punches/{punchId}/annotations</c>, D30). The scope of the caller for <c>Punch.View</c> bounds its worker, as the
/// detail of the punch: outside it, 404.
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Punch.View</c>.</param>
/// <param name="PunchId">The punch.</param>
internal sealed record ListPunchAnnotationsQuery(EmployeeScope Scope, Guid PunchId) : IQuery<PunchAnnotationList>;

/// <summary>Reads the notes of a canonical punch in the reach of the caller, oldest first, each with its text unless the retention suppressed it.</summary>
internal sealed class ListPunchAnnotationsHandler(TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter)
    : IQueryHandler<ListPunchAnnotationsQuery, PunchAnnotationList>
{
    public async Task<Result<PunchAnnotationList>> Handle(ListPunchAnnotationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var worker = await context.Punches.AsNoTracking()
            .Where(row => row.Id == query.PunchId && row.LedgerSeq != null)
            .Select(static row => (EmployeeId?)row.EmployeeId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (worker is not { } employee || !await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return PunchNotes.NotFound();
        }

        var rows = await context.PunchAnnotations.AsNoTracking()
            .Where(annotation => annotation.PunchId == query.PunchId)
            .Join(context.PunchNotes.AsNoTracking(), static annotation => annotation.NoteId, static note => note.Id, static (annotation, note) => new { annotation, note.Text })
            .OrderBy(static row => row.annotation.RecordedAtUtc)
            .ThenBy(static row => row.annotation.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new PunchAnnotationList([.. rows.Select(static row => PunchNotes.View(row.annotation, row.Text))]);
    }
}

/// <summary>What the note of a punch shares between writing it and reading it: its commitment, its view and the 404.</summary>
internal static class PunchNotes
{
    /// <summary>The length of the salt of a commitment (06: b32).</summary>
    public const int SaltLength = 32;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// <c>HMAC-SHA256(key = salt, msg = UTF-8(text))</c> (05 §5.3, ADR-004): the commitment of a note, over its text exactly as kept (no trimming nor
    /// normalization), so the text and the salt of the row prove it while they exist.
    /// </summary>
    /// <exception cref="ArgumentException">The text is not well-formed UTF-16 (a lone surrogate).</exception>
    public static byte[] Commitment(byte[] salt, string text)
    {
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return HMACSHA256.HashData(salt, StrictUtf8.GetBytes(text));
        }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("A note is well-formed UTF-16.", nameof(text), exception);
        }
    }

    /// <summary>Whether the text has a UTF-8 form (no lone surrogate).</summary>
    public static bool IsWellFormed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            _ = StrictUtf8.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static PunchAnnotationView View(PunchAnnotation annotation, string? text) =>
        new(annotation.Id, annotation.PunchId, text, PunchViews.InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(annotation.RecordedAtUtc, DateTimeKind.Utc))));

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id a tu alcance.");
}
