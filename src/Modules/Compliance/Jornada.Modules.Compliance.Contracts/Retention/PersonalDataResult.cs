namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// What a handler did with a set of items (06 ENT-PurgeLogEntry <c>Action</c>, and the delivery of an access). The first five are the values of the
/// purge log, in its order; <see cref="Delivered"/> is the access, which the pipeline records in the audit log and not in the purge log.
/// </summary>
public enum PersonalDataAction
{
    /// <summary>Part of each item was removed and the rest kept (06 forbids it for <c>Location</c>, which is deleted whole, D34).</summary>
    Truncated,

    /// <summary>Deleted.</summary>
    Deleted,

    /// <summary>Dissociated: the rows are kept without what identifies the person (06 §8).</summary>
    Dissociated,

    /// <summary>Blocked: kept only for the obligation that requires it, out of every ordinary use (LFPDPPP; D17).</summary>
    Blocked,

    /// <summary>Left untouched because a legal hold in force covers it (D28: every handler asks <c>IsHeld()</c> and skips).</summary>
    HeldSkipped,

    /// <summary>Delivered to the titular (the access, 33i-1).</summary>
    Delivered,
}

/// <summary>
/// One line of the verifiable result of an operation (BLK-F1-033 §2, item 3: the counts and the SHA-256 of the ids affected): what was done, to whom,
/// to how many items and the digest of their ids. Never the data itself.
/// </summary>
public sealed record PersonalDataOutcome
{
    /// <summary>The length of <see cref="ItemsSha256"/>.</summary>
    public const int DigestLength = 32;

    /// <summary>An outcome of <paramref name="itemCount"/> items.</summary>
    /// <param name="action">What was done.</param>
    /// <param name="subjectRef">The pseudonym of whom the items are about (06 <c>SubjectRef</c>: an <c>EmployeeId</c> or a <c>PunchId</c>); null for a set of several people.</param>
    /// <param name="itemCount">How many items.</param>
    /// <param name="itemsSha256">The SHA-256 of the ids of the items in their canonical form (fixed by the pipeline, part 33c-2), 32 bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The action is not a value of its type, or the count is negative.</exception>
    /// <exception cref="ArgumentException">The subject is the empty id, or the digest is not 32 bytes.</exception>
    public PersonalDataOutcome(PersonalDataAction action, Guid? subjectRef, int itemCount, ReadOnlyMemory<byte> itemsSha256)
    {
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "The action is one of PersonalDataAction.");
        }

        if (subjectRef == Guid.Empty)
        {
            throw new ArgumentException("The pseudonym of the subject is an id, never the empty one.", nameof(subjectRef));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(itemCount);
        if (itemsSha256.Length != DigestLength)
        {
            throw new ArgumentException($"The digest of the ids is a SHA-256 of {DigestLength} bytes.", nameof(itemsSha256));
        }

        Action = action;
        SubjectRef = subjectRef;
        ItemCount = itemCount;
        ItemsSha256 = itemsSha256.ToArray();
    }

    /// <summary>An outcome of the items <paramref name="ids"/>: their distinct count and the SHA-256 of their canonical form (<see cref="PersonalDataItems"/>).</summary>
    /// <param name="action">What was done.</param>
    /// <param name="subjectRef">The pseudonym of whom the items are about, or null for a set of several people.</param>
    /// <param name="ids">The ids of the items.</param>
    public static PersonalDataOutcome Of(PersonalDataAction action, Guid? subjectRef, IEnumerable<Guid> ids)
    {
        var texts = PersonalDataItems.Texts(ids);
        return new PersonalDataOutcome(action, subjectRef, texts.Count, PersonalDataItems.Digest(texts));
    }

    /// <summary>An outcome of the items with the integer keys <paramref name="ids"/> (the <c>bigint</c> identities of SQL).</summary>
    /// <param name="action">What was done.</param>
    /// <param name="subjectRef">The pseudonym of whom the items are about, or null for a set of several people.</param>
    /// <param name="ids">The keys of the items.</param>
    public static PersonalDataOutcome Of(PersonalDataAction action, Guid? subjectRef, IEnumerable<long> ids)
    {
        var texts = PersonalDataItems.Texts(ids);
        return new PersonalDataOutcome(action, subjectRef, texts.Count, PersonalDataItems.Digest(texts));
    }

    /// <summary>What was done.</summary>
    public PersonalDataAction Action { get; }

    /// <summary>The pseudonym of whom the items are about, or null.</summary>
    public Guid? SubjectRef { get; }

    /// <summary>How many items.</summary>
    public int ItemCount { get; }

    /// <summary>The SHA-256 of their ids in canonical form (a copy: nobody changes it after the handler returns it).</summary>
    public ReadOnlyMemory<byte> ItemsSha256 { get; }

    /// <summary>Equal when the action, the subject, the count and the bytes of the digest are.</summary>
    /// <param name="other">The other outcome.</param>
    public bool Equals(PersonalDataOutcome? other) =>
        other is not null && Action == other.Action && SubjectRef == other.SubjectRef && ItemCount == other.ItemCount
        && ItemsSha256.Span.SequenceEqual(other.ItemsSha256.Span);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Action, SubjectRef, ItemCount);
}

/// <summary>
/// The result of one operation of a handler (BLK-F1-033 §2): its outcomes, or the ground of 08 §4.10 for which the operation does not apply to the
/// category. The pipeline writes the purge log and the audit log from it; in a dry run the outcomes count what would be done and nothing was touched.
/// </summary>
public sealed record PersonalDataResult
{
    private PersonalDataResult(IReadOnlyList<PersonalDataOutcome> outcomes, PersonalDataGround? notApplicable)
    {
        Outcomes = outcomes;
        NotApplicableGround = notApplicable;
    }

    /// <summary>What was done (or, in a dry run, would be); empty when nothing matched or the operation does not apply.</summary>
    public IReadOnlyList<PersonalDataOutcome> Outcomes { get; }

    /// <summary>Why the operation does not apply to the category; null when it applies.</summary>
    public PersonalDataGround? NotApplicableGround { get; }

    /// <summary>Whether the operation applies to the category.</summary>
    public bool Applies => NotApplicableGround is null;

    /// <summary>The operation applied: <paramref name="outcomes"/> (none when nothing matched).</summary>
    /// <param name="outcomes">What was done.</param>
    public static PersonalDataResult Of(params IEnumerable<PersonalDataOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        PersonalDataOutcome[] copy = [.. outcomes];
        if (copy.Any(static outcome => outcome is null))
        {
            throw new ArgumentException("An outcome is never null.", nameof(outcomes));
        }

        return new PersonalDataResult(copy, null);
    }

    /// <summary>The operation does not apply to the category, because of <paramref name="ground"/> (declared instead of omitted, §2 item 2).</summary>
    /// <param name="ground">Why.</param>
    /// <exception cref="ArgumentOutOfRangeException">The ground is not a value of its type.</exception>
    public static PersonalDataResult NotApplicable(PersonalDataGround ground)
    {
        if (!Enum.IsDefined(ground))
        {
            throw new ArgumentOutOfRangeException(nameof(ground), ground, "The ground is one of PersonalDataGround.");
        }

        return new PersonalDataResult([], ground);
    }
}
