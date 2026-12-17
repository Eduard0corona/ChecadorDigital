using System.Collections.Frozen;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// A legal hold that is not released as <c>compl.LegalHold</c> and <c>compl.LegalHoldCategory</c> store it, with what <c>IsHeld()</c> needs and nothing
/// else: neither the case file nor the reason (free text that may carry personal data) are read.
/// </summary>
/// <param name="Id">The hold.</param>
/// <param name="ScopeType">Its <c>ScopeType</c>, as stored.</param>
/// <param name="ScopeId">Its subject.</param>
/// <param name="PeriodFrom">The first day of its period, or null.</param>
/// <param name="PeriodTo">The last day of its period, or null.</param>
/// <param name="Status">Its <c>Status</c>, as stored (never <c>Released</c>: the query leaves those out).</param>
/// <param name="PlacedBy">Who placed it.</param>
/// <param name="PlacedAtUtc">When (UTC).</param>
/// <param name="Categories">Its rows of <c>compl.LegalHoldCategory</c>, as stored.</param>
internal sealed record LegalHoldRow(
    Guid Id,
    string ScopeType,
    Guid ScopeId,
    DateOnly? PeriodFrom,
    DateOnly? PeriodTo,
    string Status,
    UserId PlacedBy,
    DateTime PlacedAtUtc,
    IReadOnlyList<string> Categories);

/// <summary>Something <c>IsHeld()</c> could not read as it should, and resolved by holding (it fails closed). Reported without ids or personal data.</summary>
internal enum LegalHoldAnomaly
{
    /// <summary>The person is not a worker of the tenant, or their user has no worker: where they were placed cannot be told.</summary>
    SubjectUnresolved,

    /// <summary>A hold in force names no category (the API refuses it, 33a-1; the schema cannot forbid it, the categories are rows of their own).</summary>
    HoldWithoutCategories,

    /// <summary>A hold names a category this code does not know.</summary>
    CategoryUnknown,

    /// <summary>A hold has a kind of scope this code does not know.</summary>
    ScopeTypeUnknown,

    /// <summary>A hold has a state this code does not know: it is taken as active.</summary>
    StatusUnknown,
}

/// <summary>The answer of <c>IsHeld()</c> and what it had to resolve by holding.</summary>
/// <param name="Verdict">The answer.</param>
/// <param name="Anomalies">One for each hold (or for the person) read with something wrong, in the order of the holds.</param>
internal sealed record LegalHoldEvaluation(LegalHoldVerdict Verdict, IReadOnlyList<LegalHoldAnomaly> Anomalies);

/// <summary>
/// <c>IsHeld()</c> over the stored holds (BLK-F1-033 part 33c-1): the rows become the holds of the domain and the pure rule of 33a-1
/// (<see cref="LegalHolds.Covering"/>) decides with the placements of Organization. Whatever cannot be read as it should holds the datum instead of
/// letting the suppression run (D28): a person who cannot be resolved, a hold without categories or with one this code does not know (it covers every
/// category), a kind of scope this code does not know (it covers everyone, <see cref="LegalHolds.Covers"/>) and a state this code does not know (active).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the evaluation instant is now, by the clock of the server, or the latest placement read when that is later: every hold read is not
/// released, so it freezes from its placement on, and a clock of this server behind the one that placed it must not leave it out (that would fail open).
/// </remarks>
internal static class LegalHoldVerdicts
{
    private static readonly FrozenSet<string> ScopeTypes = Enum.GetNames<LegalHoldScopeType>().ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> Statuses = Enum.GetNames<LegalHoldStatus>().ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> Categories = Enum.GetNames<DataCategory>().ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<DataCategory> EveryCategory = Enum.GetValues<DataCategory>().ToFrozenSet();

    /// <summary>A kind of scope no value of <see cref="LegalHoldScopeType"/> has: the rule covers everyone with it.</summary>
    private const LegalHoldScopeType UnknownScope = (LegalHoldScopeType)(-1);

    /// <summary>Whether the datum of <paramref name="category"/> of <paramref name="subject"/> about <paramref name="dataDays"/> is held now.</summary>
    /// <param name="holds">The holds of the tenant that are not released, in the order they were placed.</param>
    /// <param name="subject">The person as Organization places them; null when they cannot be resolved.</param>
    /// <param name="category">The category of the datum.</param>
    /// <param name="dataDays">The days the datum is about, both ends included; null when it has none of its own.</param>
    /// <param name="now">Now, by the clock of the server.</param>
    /// <exception cref="ArgumentOutOfRangeException">The category is not one of <see cref="DataCategory"/>: no hold would name it, so it would never be held.</exception>
    public static LegalHoldEvaluation Evaluate(
        IReadOnlyList<LegalHoldRow> holds, EmployeePlacements? subject, DataCategory category, DateInterval? dataDays, Instant now)
    {
        ArgumentNullException.ThrowIfNull(holds);
        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "The category of the datum is one of DataCategory.");
        }

        if (subject is null)
        {
            return new LegalHoldEvaluation(LegalHoldVerdict.Unresolved, [LegalHoldAnomaly.SubjectUnresolved]);
        }

        var anomalies = new List<LegalHoldAnomaly>();
        var domain = holds.Select(row => ToDomain(row, anomalies)).ToList();
        var at = domain.Count == 0 ? now : Instant.Max(now, domain.Max(static hold => hold.PlacedAt));
        var covering = LegalHolds.Covering(domain, subject, category, dataDays, at);
        var verdict = covering.Count == 0 ? LegalHoldVerdict.NotHeld : LegalHoldVerdict.CoveredBy(covering.Select(static hold => hold.Id));
        return new LegalHoldEvaluation(verdict, anomalies);
    }

    private static LegalHold ToDomain(LegalHoldRow row, List<LegalHoldAnomaly> anomalies)
    {
        ArgumentNullException.ThrowIfNull(row);
        var scopeType = UnknownScope;
        if (ScopeTypes.Contains(row.ScopeType))
        {
            scopeType = Enum.Parse<LegalHoldScopeType>(row.ScopeType);
        }
        else
        {
            anomalies.Add(LegalHoldAnomaly.ScopeTypeUnknown);
        }

        if (!Statuses.Contains(row.Status))
        {
            anomalies.Add(LegalHoldAnomaly.StatusUnknown);
        }

        IReadOnlySet<DataCategory> categories;
        if (row.Categories.Count == 0)
        {
            anomalies.Add(LegalHoldAnomaly.HoldWithoutCategories);
            categories = EveryCategory;
        }
        else if (!row.Categories.All(Categories.Contains))
        {
            anomalies.Add(LegalHoldAnomaly.CategoryUnknown);
            categories = EveryCategory;
        }
        else
        {
            categories = row.Categories.Select(static name => Enum.Parse<DataCategory>(name)).ToFrozenSet();
        }

        var scope = new LegalHoldScope(scopeType, row.ScopeId, categories, Date(row.PeriodFrom), Date(row.PeriodTo));
        var placedAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(row.PlacedAtUtc, DateTimeKind.Utc));

        // Not released (the query leaves those out), so without a release; the case file and the reason are not read, and the rule never looks at them.
        return new LegalHold(row.Id, scope, CaseReference: string.Empty, Reason: string.Empty, row.PlacedBy, placedAt);
    }

    private static LocalDate? Date(DateOnly? date) => date is { } value ? LocalDate.FromDateOnly(value) : null;
}
