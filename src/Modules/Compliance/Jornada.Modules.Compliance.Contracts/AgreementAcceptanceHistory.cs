using NodaTime;

namespace Jornada.Modules.Compliance.Contracts;

/// <summary>A version of the agreement of register of an employer that a worker accepted (06 ENT-AgreementAcceptance with <c>Action = Accepted</c>).</summary>
/// <param name="AgreementVersionId">The version (06 ENT-TimeRecordingAgreementVersion).</param>
/// <param name="VersionNumber">Its number.</param>
/// <param name="AcceptedAt">When the acceptance was recorded (<c>RecordedAtUtc</c>).</param>
public sealed record AcceptedAgreementVersion(Guid AgreementVersionId, int VersionNumber, Instant AcceptedAt);

/// <summary>
/// The acceptances by a worker of the agreement of register of an employer (RN-168, RN-189), in the order they were recorded, and the rule that ties a
/// record to one of them: the version in force for the worker at an instant is the last one they accepted at or before it, whatever came after. Declining
/// a later version, or a new version pending, leaves their records tied to the last one accepted (RN-168: "sus registros siguen ligados a la última
/// versión aceptada", <c>NewerVersionPending</c>); before their first acceptance there is none, and their records of that moment carry
/// <c>NoAgreement</c> (RN-031).
/// </summary>
public sealed class AgreementAcceptanceHistory : IEquatable<AgreementAcceptanceHistory>
{
    /// <summary>The acceptances of a worker of the agreement of an employer.</summary>
    /// <param name="accepted">The accepted versions, in any order.</param>
    /// <exception cref="ArgumentException">An item is null.</exception>
    public AgreementAcceptanceHistory(IEnumerable<AcceptedAgreementVersion> accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        var items = accepted.ToList();
        if (items.Contains(null!))
        {
            throw new ArgumentException("An accepted version of the agreement is null.", nameof(accepted));
        }

        Accepted = [.. items.OrderBy(static item => item.AcceptedAt).ThenBy(static item => item.VersionNumber)];
    }

    /// <summary>No acceptance (a worker who accepted no version, or an employer without an agreement): every record carries <c>NoAgreement</c>.</summary>
    public static AgreementAcceptanceHistory None { get; } = new([]);

    /// <summary>The accepted versions in the order they were recorded (two at the same instant, by their number).</summary>
    public IReadOnlyList<AcceptedAgreementVersion> Accepted { get; }

    /// <summary>The version in force at <paramref name="instant"/>: the last one accepted at or before it; null before the first acceptance.</summary>
    /// <param name="instant">The moment of the record.</param>
    public AcceptedAgreementVersion? InForceAt(Instant instant) => Accepted.LastOrDefault(item => item.AcceptedAt <= instant);

    /// <summary>Whether <paramref name="other"/> has the same acceptances, in the same order.</summary>
    /// <param name="other">The other history.</param>
    public bool Equals(AgreementAcceptanceHistory? other) => other is not null && Accepted.SequenceEqual(other.Accepted);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as AgreementAcceptanceHistory);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var item in Accepted)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}
