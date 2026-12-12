using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Retention;

/// <summary>What a legal hold freezes (06 ENT-LegalHold <c>ScopeType</c>; D28, D56, PRV-025).</summary>
internal enum LegalHoldScopeType
{
    /// <summary>One person (<c>ScopeId</c> is the <c>EmployeeId</c>).</summary>
    Employee,

    /// <summary>
    /// Whoever was adscribed to a work site on the days of the datum (<c>ScopeId</c> is the <c>WorkSiteId</c>). The "unidad" of D56; 06 offers the work
    /// site and no department or team.
    /// </summary>
    WorkSite,

    /// <summary>Whoever had a labour relation with a legal entity (razón social) on the days of the datum (<c>ScopeId</c> is the <c>EmployerId</c>).</summary>
    Employer,

    /// <summary>Every person of the tenant (<c>ScopeId</c> is the <c>TenantId</c>), still limited to its categories and its period.</summary>
    Tenant,
}

/// <summary>The state of a legal hold (06 ENT-LegalHold <c>Status</c>: "mutable solo en estado").</summary>
internal enum LegalHoldStatus
{
    /// <summary>In force: no suppression, dissociation or archive of its scope (D28).</summary>
    Active,

    /// <summary>Released, with who, when and why; it no longer freezes anything. Terminal.</summary>
    Released,
}

/// <summary>
/// The scope of a legal hold, as D56 limits it: a subject (person, work site, legal entity or the tenant), the categories of data it freezes (never
/// "everything" by default) and an optional period of the data. Immutable once placed: a different scope is a release and a new hold.
/// </summary>
/// <param name="Type">The kind of subject.</param>
/// <param name="ScopeId">The subject (an <c>EmployeeId</c>, <c>WorkSiteId</c>, <c>EmployerId</c> or <c>TenantId</c>, by <paramref name="Type"/>).</param>
/// <param name="Categories">The categories of data it freezes; at least one, each named explicitly.</param>
/// <param name="PeriodFrom">The first day of the data it freezes (inclusive); null for no lower bound.</param>
/// <param name="PeriodTo">The last day of the data it freezes (inclusive); null for no upper bound.</param>
internal sealed record LegalHoldScope(
    LegalHoldScopeType Type,
    Guid ScopeId,
    IReadOnlySet<DataCategory> Categories,
    LocalDate? PeriodFrom = null,
    LocalDate? PeriodTo = null);

/// <summary>What the person who places a hold asks for, before it is checked (<see cref="LegalHolds.Check"/>).</summary>
/// <param name="Scope">Its scope.</param>
/// <param name="CaseReference">The reference of the case file (expediente; 06 <c>CaseReference</c> nvc(120)).</param>
/// <param name="Reason">Why (06 <c>Reason</c> nvc(400)). Free text: it may carry personal data and is never logged.</param>
internal sealed record LegalHoldDraft(LegalHoldScope Scope, string CaseReference, string Reason);

/// <summary>The release of a hold (06 <c>ReleasedByUserId</c>, <c>ReleasedAtUtc</c>, <c>ReleaseReason</c>).</summary>
/// <param name="By">Who released it.</param>
/// <param name="At">When, by the trusted time.</param>
/// <param name="Reason">Why. Free text: it may carry personal data and is never logged.</param>
internal sealed record LegalHoldRelease(UserId By, Instant At, string Reason);

/// <summary>A legal hold (06 ENT-LegalHold), placed and, maybe, released.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Scope">What it freezes.</param>
/// <param name="CaseReference">The reference of the case file.</param>
/// <param name="Reason">Why it was placed.</param>
/// <param name="PlacedBy">Who placed it.</param>
/// <param name="PlacedAt">When, by the trusted time: it freezes from this instant on.</param>
/// <param name="Release">Its release; null while it is active.</param>
internal sealed record LegalHold(
    Guid Id,
    LegalHoldScope Scope,
    string CaseReference,
    string Reason,
    UserId PlacedBy,
    Instant PlacedAt,
    LegalHoldRelease? Release = null)
{
    /// <summary>Its state: <see cref="LegalHoldStatus.Released"/> once it has a <see cref="Release"/>.</summary>
    public LegalHoldStatus Status => Release is null ? LegalHoldStatus.Active : LegalHoldStatus.Released;

    /// <summary>Whether it freezes at <paramref name="at"/>: from its placement (inclusive) to its release (exclusive).</summary>
    /// <param name="at">The instant of the decision to suppress.</param>
    public bool IsInForceAt(Instant at) => PlacedAt <= at && (Release is null || at < Release.At);
}

/// <summary>What is wrong with a draft of a hold (400 <c>ValidationFailed</c>); a draft may have several.</summary>
internal enum LegalHoldProblem
{
    /// <summary>The subject is missing (an empty id).</summary>
    ScopeMissing,

    /// <summary>The kind of subject is not one of <see cref="LegalHoldScopeType"/>.</summary>
    ScopeTypeUnknown,

    /// <summary>No category is named: a hold never freezes "everything" by default (D56).</summary>
    CategoriesMissing,

    /// <summary>A category is not one of <see cref="DataCategory"/>.</summary>
    CategoryUnknown,

    /// <summary>The period ends before it starts.</summary>
    PeriodInverted,

    /// <summary>The reference of the case file is missing (D28: "con referencia de expediente").</summary>
    CaseReferenceMissing,

    /// <summary>The reference of the case file is longer than its column.</summary>
    CaseReferenceTooLong,

    /// <summary>The reason is missing (D56: placing a hold needs an authorized, recorded reason).</summary>
    ReasonMissing,

    /// <summary>The reason is longer than its column.</summary>
    ReasonTooLong,
}

/// <summary>Why an act on a placed hold is refused.</summary>
internal enum LegalHoldRefusal
{
    /// <summary>The act may be done.</summary>
    None,

    /// <summary>The hold is already released (409 <c>InvalidStateTransition</c>): a released hold is neither reviewed nor released again.</summary>
    AlreadyReleased,

    /// <summary>The act is dated before the placement of the hold (a clock that went back): refused rather than recorded out of order.</summary>
    BeforePlacement,

    /// <summary>The release has no reason (D56: releasing needs authorization and a record).</summary>
    ReasonMissing,

    /// <summary>The reason of the release is longer than its column.</summary>
    ReasonTooLong,
}
