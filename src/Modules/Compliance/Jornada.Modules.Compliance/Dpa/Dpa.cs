using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Dpa;

/// <summary>The agreement in force and its acceptance by the tenant (07: <c>GET /dpa</c>).</summary>
internal sealed record GetDpaQuery : IQuery<DpaView>;

/// <summary>The administrator accepts the version in force on behalf of the tenant (07: <c>POST /dpa/accept</c>, PRV-001).</summary>
/// <param name="Author">The administrator.</param>
/// <param name="Draft">What they read and how they sign.</param>
internal sealed record AcceptDpaCommand(UserId Author, AcceptDpaDraft Draft) : ICommand<AcceptedDpa>;

/// <summary>The acceptance, and whether this request wrote it (201) or it already existed (200).</summary>
/// <param name="View">The acceptance.</param>
/// <param name="Created">Whether this request wrote it.</param>
internal sealed record AcceptedDpa(DpaAcceptanceView View, bool Created);

/// <summary>The shape of an acceptance and the answers of the agreement. Messages in es-MX (05 §14).</summary>
internal static class DpaRules
{
    /// <summary>
    /// The version or the text sent is not the one in force (409). <c>SUPUESTO</c> (BLK-F1-020 part 20c): 07 has no code for it; it is the
    /// <c>CorrectionContentMismatch</c> of the agreement: what the administrator read changed, so they read it again before accepting.
    /// </summary>
    public const string DpaContentMismatch = "DpaContentMismatch";

    /// <summary>Two administrators accepted the same version at the same instant (07 §1.2: a transition another request already made).</summary>
    public const string InvalidStateTransition = nameof(InvalidStateTransition);

    /// <summary>The audited action (06 ENT-AuditEntry): the tenant accepted a version.</summary>
    public const string DpaAccepted = nameof(DpaAccepted);

    /// <summary>The kind of entity of the audit log: the row of the acceptance.</summary>
    public const string DpaAcceptanceEntity = nameof(Persistence.DpaAcceptance);

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public static List<Error> Errors(AcceptDpaDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la aceptación del contrato.")];
        }

        List<Error> errors = [];
        if (string.IsNullOrWhiteSpace(draft.Version))
        {
            errors.Add(Invalid("version", "Falta la versión del contrato que leíste."));
        }

        if (Hash(draft.ContentSha256) is null)
        {
            errors.Add(Invalid("contentSha256", "El hash del contrato que leíste son 64 caracteres hexadecimales."));
        }

        Text(errors, "signatoryName", draft.SignatoryName, ComplianceDbContext.SignatoryNameMaxLength, "El nombre de quien firma");
        Text(errors, "signatoryRole", draft.SignatoryRole, ComplianceDbContext.SignatoryRoleMaxLength, "El cargo de quien firma");
        return errors;
    }

    /// <summary>The bytes of a SHA-256 in hexadecimal (either case); null when it is not one.</summary>
    public static byte[]? Hash(string? text)
    {
        if (text is not { Length: 64 })
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static Error ContentMismatch() =>
        Error.Conflict(DpaContentMismatch, "El contrato cambió desde que lo leíste: vuelve a leer la versión vigente antes de aceptarla.");

    public static DpaAcceptanceView View(DpaAcceptance acceptance) => new(
        acceptance.Id,
        acceptance.DpaVersion,
        Convert.ToHexStringLower(acceptance.ContentSha256),
        InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(acceptance.RecordedAtUtc, DateTimeKind.Utc))),
        acceptance.AcceptedByUserId.Value,
        acceptance.SignatoryName,
        acceptance.SignatoryRole);

    private static void Text(List<Error> errors, string field, string? value, int maxLength, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(Invalid(field, $"{label} es obligatorio."));
        }
        else if (value.Trim().Length > maxLength)
        {
            errors.Add(Invalid(field, string.Create(CultureInfo.InvariantCulture, $"{label} tiene a lo más {maxLength} caracteres.")));
        }
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

internal sealed class AcceptDpaValidator : IValidator<AcceptDpaCommand>
{
    public IReadOnlyList<Error> Validate(AcceptDpaCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return DpaRules.Errors(instance.Draft);
    }
}

/// <summary>The text in force with its hash, and the acceptance of that version by the tenant, if any.</summary>
internal sealed class GetDpaHandler(ComplianceDbContext context) : IQueryHandler<GetDpaQuery, DpaView>
{
    public async Task<Result<DpaView>> Handle(GetDpaQuery query, CancellationToken cancellationToken)
    {
        var acceptance = await context.DpaAcceptances.AsNoTracking()
            .SingleOrDefaultAsync(row => row.DpaVersion == DpaDocument.Version, cancellationToken)
            .ConfigureAwait(false);
        return new DpaView(
            DpaDocument.Version,
            DpaDocument.Content,
            Convert.ToHexStringLower(DpaDocument.ContentSha256.AsSpan()),
            acceptance is null ? null : DpaRules.View(acceptance));
    }
}

/// <summary>
/// Writes the acceptance of the version in force, with the hash of the exact text, the administrator who signs and the instant, and its entry in the
/// audit log, which keeps the IP of the request (PRV-001: user, version, hash, date and IP). The version and the hash must be those in force (409
/// <c>DpaContentMismatch</c>). A version already accepted by the tenant is answered with that acceptance and nothing is written: a tenant accepts each
/// version once (<c>CIX_DpaAcceptance</c>), whoever of its administrators accepts it.
/// </summary>
internal sealed class AcceptDpaHandler(ComplianceDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<AcceptDpaCommand, AcceptedDpa>
{
    // The actor of an acceptance (06 §1.4, block [E]): the administrator, never the system (CK_DpaAcceptance_Actor).
    private const string UserActor = "User";

    public async Task<Result<AcceptedDpa>> Handle(AcceptDpaCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (!string.Equals(draft.Version, DpaDocument.Version, StringComparison.Ordinal)
            || !DpaRules.Hash(draft.ContentSha256)!.AsSpan().SequenceEqual(DpaDocument.ContentSha256.AsSpan()))
        {
            return DpaRules.ContentMismatch();
        }

        var existing = await context.DpaAcceptances.AsNoTracking()
            .SingleOrDefaultAsync(row => row.DpaVersion == DpaDocument.Version, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return new AcceptedDpa(DpaRules.View(existing), Created: false);
        }

        var now = timeProvider.GetUtcNow();
        var acceptance = new DpaAcceptance
        {
            Id = Guid.CreateVersion7(now),
            DpaVersion = DpaDocument.Version,
            ContentSha256 = [.. DpaDocument.ContentSha256],
            AcceptedByUserId = command.Author,
            SignatoryName = draft.SignatoryName!.Trim(),
            SignatoryRole = draft.SignatoryRole!.Trim(),
            RecordedAtUtc = now.UtcDateTime,
            ActorUserId = command.Author,
            ActorKind = UserActor,
        };
        context.DpaAcceptances.Add(acceptance);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Two administrators accepted at the same instant: the unique key of the version kept the first one.
            return Error.Conflict(
                DpaRules.InvalidStateTransition, "Otra persona administradora aceptó esta versión al mismo tiempo: vuelve a consultar el contrato.");
        }

        await audit.RecordAsync(
            new AuditRecord(DpaRules.DpaAccepted, DpaRules.DpaAcceptanceEntity, acceptance.Id.ToString("D"))
            {
                Changes =
                [
                    AuditChange.Plain("dpaVersion", null, JsonValue.Create(acceptance.DpaVersion)),
                    AuditChange.Plain("contentSha256", null, JsonValue.Create(Convert.ToHexStringLower(acceptance.ContentSha256))),
                    AuditChange.Personal("signatoryName", null, acceptance.SignatoryName),
                    AuditChange.Plain("signatoryRole", null, JsonValue.Create(acceptance.SignatoryRole)),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return new AcceptedDpa(DpaRules.View(acceptance), Created: true);
    }
}
