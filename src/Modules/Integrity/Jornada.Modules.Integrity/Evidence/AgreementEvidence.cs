using System.Buffers.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Integrity.Evidence;

/// <summary>
/// The entries <c>AgreementAccepted</c> of a page of workers for the package of an authority export (<see cref="IAgreementEvidence"/>; BLK-F1-030 part
/// 30f): one read of <c>integ.LedgerEntry</c> in the tenant of the scope (row-level security and the filter of the context), with the workers as one
/// parameter (<c>OPENJSON</c>), materialized before anything is given. Each entry is read back from its canonical bytes and checked against its row and its
/// stored hash; nothing is logged, and an exception names at most the UTC day and the <c>seq</c> of the entry, never the worker.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 30f): no index is added for this read, so there is no migration. The workers and the type go on the key of the table
/// (<c>TenantId, EmployeeId, Seq</c>) or on <c>UQ_LedgerEntry_TenantId_EntryType_SourceId</c>, whose rows carry the key; a worker has a handful of these
/// entries. If the measurement of RNF-012 asks for it, the index would be <c>(TenantId, EntryType, EmployeeId)</c>.
/// </remarks>
/// <param name="context">The context of the module.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
internal sealed partial class AgreementEvidence(IntegrityDbContext context, ITenantContext tenantContext) : IAgreementEvidence
{
    private const string Type = Contracts.Ledger.LedgerEntryTypes.AgreementAccepted;

    public async Task<IReadOnlyList<ChainedAgreementAct>> GetAgreementActsAsync(
        Guid employer, IReadOnlyDictionary<EmployeeId, ChainCut> chains, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chains);
        if (chains.Count > IAgreementEvidence.MaxEmployees)
        {
            throw new ArgumentException($"The acts on the agreement are read for at most {IAgreementEvidence.MaxEmployees} workers at once.", nameof(chains));
        }

        foreach (var cut in chains.Values)
        {
            if (cut is null || cut.LastSeq < 1)
            {
                throw new ArgumentException("The cut of a chain is its last seq, from 1.", nameof(chains));
            }
        }

        var tenant = tenantContext.TenantId
            ?? throw new InvalidOperationException("The evidence of a package needs a tenant scope and there is none (05 §4.3).");
        if (chains.Count == 0)
        {
            return [];
        }

        List<EmployeeId> workers = [.. chains.Keys];
        var last = chains.Values.Max(static cut => cut.LastSeq);
        var rows = await context.LedgerEntries.AsNoTracking()
            .Where(entry => EF.Parameter(workers).Contains(entry.EmployeeId)
                && entry.EntryType == Type
                && entry.EmployerId == employer
                && entry.Seq <= last)
            .Select(static entry => new { entry.EmployeeId, entry.Seq, entry.SourceId, entry.RecordedAtUtc, entry.CanonicalBytes, entry.PrevHash, entry.EntryHash })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byId = Comparer<Guid>.Create(AnchorV1.CompareIds);
        List<ChainedAgreementAct> acts = [];
        foreach (var row in rows.Where(row => row.Seq <= chains[row.EmployeeId].LastSeq)
                     .OrderBy(static row => row.EmployeeId.Value, byId)
                     .ThenBy(static row => row.Seq))
        {
            var recordedAt = DateTime.SpecifyKind(row.RecordedAtUtc, DateTimeKind.Utc);
            var day = LocalDate.FromDateTime(recordedAt);
            EvidenceIntegrityException Broken(string what) =>
                new($"The entry {row.Seq} of a chain on {AnchorDocumentV1.FormatDate(DateOnly.FromDateTime(recordedAt))} {what} (SEC-006).", day, row.EmployeeId, row.Seq);

            if (!LedgerV1.EntryHash(row.PrevHash, row.CanonicalBytes).AsSpan().SequenceEqual(row.EntryHash))
            {
                throw Broken("is not the one its stored hash says");
            }

            LedgerEntryV1 envelope;
            try
            {
                envelope = LedgerEntryV1.Parse(row.CanonicalBytes);
            }
            catch (FormatException)
            {
                throw Broken("is not an entry of jornada-ledger/v1");
            }

            if (envelope.Tenant != tenant.Value || envelope.Employee != row.EmployeeId.Value || envelope.Employer != employer || envelope.Seq != row.Seq
                || !string.Equals(envelope.Type, Type, StringComparison.Ordinal) || envelope.Source != row.SourceId
                || !string.Equals(envelope.RecordedAt, LedgerV1.FormatInstant(new DateTimeOffset(recordedAt)), StringComparison.Ordinal))
            {
                throw Broken("does not say what its row says");
            }

            acts.Add(Body(row.CanonicalBytes) is { } body
                ? new ChainedAgreementAct(
                    row.EmployeeId,
                    row.Seq,
                    Instant.FromDateTimeUtc(recordedAt),
                    row.EntryHash,
                    row.SourceId,
                    body.Version,
                    body.Action,
                    body.Channel,
                    body.ContentSha256)
                : throw Broken("does not have the body of an AgreementAccepted"));
        }

        return acts;
    }

    /// <summary>
    /// The fields of the body of an <c>AgreementAccepted</c> the package writes (06 §5.3; <c>AnswerAgreementHandler.Body</c> of Compliance): the version as a
    /// lowercase UUID, the action and the channel as names, and the SHA-256 of the text in base64url without padding; null when one of them is missing or
    /// out of that form. The other fields (<c>evidenceSha256</c>, <c>deviceId</c>, <c>ipCommitment</c>) are not read.
    /// </summary>
    internal static AgreementBody? Body(ReadOnlyMemory<byte> canonicalBytes)
    {
        using var document = JsonDocument.Parse(canonicalBytes);
        if (!document.RootElement.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Object
            || Text(body, "agreementVersionId") is not { } version || !Id().IsMatch(version)
            || Text(body, "action") is not { } action || !Name().IsMatch(action)
            || Text(body, "channel") is not { } channel || !Name().IsMatch(channel)
            || Text(body, "contentSha256") is not { } content)
        {
            return null;
        }

        var hash = new byte[LedgerV1.HashLength];
        return Base64Url.TryDecodeFromChars(content, hash, out var written) && written == LedgerV1.HashLength
            && string.Equals(Base64Url.EncodeToString(hash), content, StringComparison.Ordinal)
            ? new AgreementBody(Guid.ParseExact(version, "D"), action, channel, hash)
            : null;
    }

    private static string? Text(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // A name of the vocabulary of 06 (Accepted, Web, InternalRegulation): ASCII letters, as the body writes the names of its enums; nothing that could start
    // a formula in a CSV.
    [GeneratedRegex(@"^[A-Za-z]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>The fields of the body of an <c>AgreementAccepted</c> the package writes.</summary>
    internal sealed record AgreementBody(Guid Version, string Action, string Channel, byte[] ContentSha256);

    // An id as the canonical form writes it: a UUID in lowercase.
    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();
}
