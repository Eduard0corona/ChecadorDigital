namespace Jornada.Modules.Compliance.Retention;

/// <summary>A legal hold as the person who places it writes it (07: <c>POST /legal-holds</c>; 06 ENT-LegalHold; D28, D56).</summary>
/// <param name="ScopeType">
/// Whose data it freezes, written exactly: <c>Employee</c> (a worker), <c>WorkSite</c> (who was assigned to a work site on the days of the datum),
/// <c>Employer</c> (who had an employment with a legal entity on those days) or <c>Tenant</c> (the whole organization).
/// </param>
/// <param name="ScopeId">The worker, the work site or the employer, of the organization; for <c>Tenant</c>, absent or the organization itself.</param>
/// <param name="Categories">
/// The categories of data it freezes, at least one and each once, written exactly (<c>TimeRecord</c>, <c>Requests</c>, <c>Location</c>, <c>Selfie</c>,
/// <c>Network</c>, <c>RiskSignals</c>, <c>HealthDocuments</c>, <c>Audit</c>, <c>Account</c>, <c>Notifications</c>): a hold without categories freezes
/// nothing nor everything (D56).
/// </param>
/// <param name="PeriodFrom">The first day of the data it freezes, ISO (<c>yyyy-MM-dd</c>); absent for no lower bound.</param>
/// <param name="PeriodTo">The last day of the data it freezes, ISO, inclusive and not before <paramref name="PeriodFrom"/>; absent for no upper bound.</param>
/// <param name="CaseReference">The case or file it answers (an expediente, a request of an authority), 1 to 120 characters.</param>
/// <param name="Reason">Why the data must be kept, 1 to 400 characters.</param>
internal sealed record PlaceLegalHoldDraft(
    string? ScopeType,
    Guid? ScopeId,
    IReadOnlyList<string>? Categories,
    string? PeriodFrom,
    string? PeriodTo,
    string? CaseReference,
    string? Reason);

/// <summary>Why a legal hold is released (07: <c>POST /legal-holds/{id}/release</c>, "Liberar con motivo").</summary>
/// <param name="Reason">The reason, 1 to 400 characters.</param>
internal sealed record ReleaseLegalHoldDraft(string? Reason);

/// <summary>A legal hold (06 ENT-LegalHold) with its categories.</summary>
/// <param name="Id">The hold.</param>
/// <param name="ScopeType"><c>Employee</c>, <c>WorkSite</c>, <c>Employer</c> or <c>Tenant</c>.</param>
/// <param name="ScopeId">The worker, the work site, the employer or the organization.</param>
/// <param name="Categories">The categories it freezes, in the order of 06 ENT-RetentionPolicy.</param>
/// <param name="PeriodFrom">The first day of the data it freezes, or null.</param>
/// <param name="PeriodTo">The last day of the data it freezes (inclusive), or null.</param>
/// <param name="CaseReference">The case or file it answers.</param>
/// <param name="Reason">Why it was placed.</param>
/// <param name="Status"><c>Active</c> or <c>Released</c>.</param>
/// <param name="PlacedByUserId">Who placed it.</param>
/// <param name="PlacedAt">When it was placed (UTC, RFC 3339).</param>
/// <param name="ReleasedByUserId">Who released it, or null.</param>
/// <param name="ReleasedAt">When it was released (UTC, RFC 3339), or null.</param>
/// <param name="ReleaseReason">Why it was released, or null.</param>
/// <param name="Etag">Its version, for the <c>If-Match</c> of its release.</param>
internal sealed record LegalHoldView(
    Guid Id,
    string ScopeType,
    Guid ScopeId,
    IReadOnlyList<string> Categories,
    string? PeriodFrom,
    string? PeriodTo,
    string CaseReference,
    string Reason,
    string Status,
    Guid PlacedByUserId,
    string PlacedAt,
    Guid? ReleasedByUserId,
    string? ReleasedAt,
    string? ReleaseReason,
    string Etag);

/// <summary>A page of legal holds, the newest first (07 §1.5).</summary>
/// <param name="Items">The holds.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record LegalHoldPage(IReadOnlyList<LegalHoldView> Items, string? NextCursor);
