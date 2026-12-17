using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// What a run of retention does to what it selects (06 ENT-RetentionPolicy: blocked after the active term, then <c>FinalAction</c>
/// <c>Dissociate</c> or <c>Delete</c>; 08 §4.4).
/// </summary>
public enum RetentionMeasure
{
    /// <summary>Blocked while the obligation to keep it runs (<c>BlockedUntilYearsAfterTermination</c>).</summary>
    Block,

    /// <summary>Dissociated: kept without what identifies the person (<c>FinalAction = Dissociate</c>).</summary>
    Dissociate,

    /// <summary>Deleted (<c>FinalAction = Delete</c>).</summary>
    Delete,
}

/// <summary>
/// What a run of retention selects in a store (06 ENT-RetentionPolicy): by the age of the data (<c>FixedDays</c>) or by the people whose term after their
/// termination ended (<c>ActiveAfterTerminationDays</c>, <c>BlockedUntilYearsAfterTermination</c>). The pipeline computes it from the policy in force and
/// the terminations of Organization; a handler never reads the policy.
/// </summary>
public abstract record RetentionSelection
{
    private protected RetentionSelection()
    {
    }

    /// <summary>The data recorded before <see cref="Cutoff"/> (a category with a fixed term: <c>Location</c>, <c>Selfie</c>, <c>Network</c>…).</summary>
    public sealed record RecordedBefore : RetentionSelection
    {
        /// <summary>The data recorded before <paramref name="cutoff"/>.</summary>
        /// <param name="cutoff">The first instant that is kept (exclusive end of what is selected).</param>
        public RecordedBefore(Instant cutoff) => Cutoff = cutoff;

        /// <summary>The first instant that is kept.</summary>
        public Instant Cutoff { get; }
    }

    /// <summary>The data of <see cref="Subjects"/> (a category with a term after the termination: <c>TimeRecord</c>, <c>Requests</c>, <c>Account</c>…).</summary>
    public sealed record OfSubjects : RetentionSelection
    {
        /// <summary>The data of <paramref name="subjects"/>, at least one.</summary>
        /// <param name="subjects">The people whose term ended.</param>
        /// <exception cref="ArgumentException">No subject, or a null one.</exception>
        public OfSubjects(params IEnumerable<PersonalDataSubject> subjects)
        {
            ArgumentNullException.ThrowIfNull(subjects);
            PersonalDataSubject[] copy = [.. subjects];
            if (copy.Length == 0 || copy.Any(static subject => subject is null))
            {
                throw new ArgumentException("A selection by people names at least one.", nameof(subjects));
            }

            Subjects = copy;
        }

        /// <summary>The people whose term ended.</summary>
        public IReadOnlyList<PersonalDataSubject> Subjects { get; }
    }
}

/// <summary>
/// What the pipeline gives <see cref="IRetentionHandler.ExpireAsync"/> (BLK-F1-033 §2, item 3): the tenant (the handler runs in its scope and under its
/// row-level security), the run, the measure, what it selects, whether it is a dry run and the filter of legal holds. The policy, the lock, the
/// idempotency, the purge log and the audit log stay in the pipeline.
/// </summary>
public sealed record RetentionContext
{
    /// <summary>The context of one operation of the run <paramref name="retentionRunId"/>.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="retentionRunId">The run (06 ENT-RetentionRun).</param>
    /// <param name="measure">What is done to what is selected.</param>
    /// <param name="selection">What is selected.</param>
    /// <param name="dryRun">Whether it only counts, touching nothing (the first step of every run, §2 item 3).</param>
    /// <param name="legalHolds">The filter of legal holds, bound to the tenant and the category.</param>
    /// <exception cref="ArgumentException">The run is the empty id.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The measure is not a value of its type.</exception>
    public RetentionContext(
        TenantId tenant, Guid retentionRunId, RetentionMeasure measure, RetentionSelection selection, bool dryRun, ILegalHoldFilter legalHolds)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(legalHolds);
        if (retentionRunId == Guid.Empty)
        {
            throw new ArgumentException("A run of retention has an id.", nameof(retentionRunId));
        }

        if (!Enum.IsDefined(measure))
        {
            throw new ArgumentOutOfRangeException(nameof(measure), measure, "The measure is one of RetentionMeasure.");
        }

        Tenant = tenant;
        RetentionRunId = retentionRunId;
        Measure = measure;
        Selection = selection;
        DryRun = dryRun;
        LegalHolds = legalHolds;
    }

    /// <summary>The tenant.</summary>
    public TenantId Tenant { get; }

    /// <summary>The run.</summary>
    public Guid RetentionRunId { get; }

    /// <summary>What is done to what is selected.</summary>
    public RetentionMeasure Measure { get; }

    /// <summary>What is selected.</summary>
    public RetentionSelection Selection { get; }

    /// <summary>Whether it only counts.</summary>
    public bool DryRun { get; }

    /// <summary>The filter of legal holds.</summary>
    public ILegalHoldFilter LegalHolds { get; }
}
