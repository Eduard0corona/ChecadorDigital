using System.Collections.Frozen;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Retention;

/// <summary>
/// The legal hold of D28 as D56 limits it (06 ENT-LegalHold, PRV-025, RF-AUT-008): what a draft must carry, its life (placed active, reviewed, released
/// once) and the pure rule <see cref="Covers"/> that <c>IsHeld()</c> evaluates before any suppression, dissociation or archive (D28, 06 §8: every
/// <c>IRetentionHandler</c> asks and skips with <c>HeldSkipped</c>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> a hold names its categories, at least one, and covers only those. D56 limits the hold to the necessary, authorized scope ("persona,
/// unidad, razón social, periodo o categoría") and never to all of the information of a person by default, while 06 ENT-LegalHold has no column for the
/// categories and 08 §4.4 still says "toda supresión … del alcance". A draft without categories is refused (<see cref="LegalHoldProblem.CategoriesMissing"/>)
/// instead of meaning "nothing" (it would let the suppression run, losing data) or "everything" (D56 forbids it). Whoever needs every category names
/// all of them, an explicit and authorized choice. The column is a proposed change to 06.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the states are the two of 06 (<see cref="LegalHoldStatus.Active"/>, <see cref="LegalHoldStatus.Released"/>): a hold freezes from the
/// instant it is placed, with no draft that would leave the data unprotected while it waits. The review that D56 asks for ("crear, revisar y levantar
/// exige autorización y bitácora") is an act recorded in the audit log that changes nothing (<see cref="DecideReview"/>); a different scope is a release
/// and a new hold.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the period of the hold and the days of a datum are inclusive at both ends. A datum is covered when any of its days falls in the
/// period and, for a work site or a legal entity, the person was adscribed to it or had a labour relation with it on one of those days. A datum without a
/// day of its own (an account, an undated document) is taken to be about every day: any period meets it, and a work site or a legal entity covers it when
/// the person was there on a day of the period (on any day, without a period). What cannot be placed outside the scope is not suppressed.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the rule receives the person as Organization places them over time (<see cref="EmployeePlacements"/>); whoever cannot resolve the
/// person (no placements, a user who is not a worker) treats the datum as held, never as free (BLK-F1-033 part 33c, <c>ILegalHoldQueries</c>).
/// </para>
/// </remarks>
internal static class LegalHolds
{
    /// <summary>The length of 06 <c>CaseReference</c> nvc(120).</summary>
    public const int CaseReferenceMaxLength = 120;

    /// <summary>The length of 06 <c>Reason</c> and <c>ReleaseReason</c> nvc(400).</summary>
    public const int ReasonMaxLength = 400;

    /// <summary>What is wrong with <paramref name="draft"/>, in the order of <see cref="LegalHoldProblem"/>; empty when it may be placed.</summary>
    /// <param name="draft">The draft of the hold.</param>
    public static IReadOnlyList<LegalHoldProblem> Check(LegalHoldDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(draft.Scope);
        var scope = draft.Scope;
        var problems = new List<LegalHoldProblem>();
        if (scope.ScopeId == Guid.Empty)
        {
            problems.Add(LegalHoldProblem.ScopeMissing);
        }

        if (!Enum.IsDefined(scope.Type))
        {
            problems.Add(LegalHoldProblem.ScopeTypeUnknown);
        }

        if (scope.Categories is not { Count: > 0 })
        {
            problems.Add(LegalHoldProblem.CategoriesMissing);
        }
        else if (scope.Categories.Any(static category => !Enum.IsDefined(category)))
        {
            problems.Add(LegalHoldProblem.CategoryUnknown);
        }

        if (scope.PeriodFrom is { } from && scope.PeriodTo is { } to && to < from)
        {
            problems.Add(LegalHoldProblem.PeriodInverted);
        }

        AddTextProblem(problems, draft.CaseReference, CaseReferenceMaxLength, LegalHoldProblem.CaseReferenceMissing, LegalHoldProblem.CaseReferenceTooLong);
        AddTextProblem(problems, draft.Reason, ReasonMaxLength, LegalHoldProblem.ReasonMissing, LegalHoldProblem.ReasonTooLong);
        return problems;
    }

    /// <summary>Places the hold of <paramref name="draft"/>: active from <paramref name="placedAt"/>, with a copy of its categories that nobody can change.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="draft">A draft without problems (<see cref="Check"/>).</param>
    /// <param name="placedBy">Who places it.</param>
    /// <param name="placedAt">When, by the trusted time.</param>
    /// <exception cref="ArgumentException">The id is empty or the draft has problems: the caller checks it first.</exception>
    public static LegalHold Place(Guid id, LegalHoldDraft draft, UserId placedBy, Instant placedAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A legal hold needs an id.", nameof(id));
        }

        if (Check(draft).Count > 0)
        {
            throw new ArgumentException("The draft of the legal hold has problems; check it before placing it.", nameof(draft));
        }

        var scope = draft.Scope with { Categories = draft.Scope.Categories.ToFrozenSet() };
        return new LegalHold(id, scope, draft.CaseReference, draft.Reason, placedBy, placedAt);
    }

    /// <summary>Whether <paramref name="hold"/> may be reviewed at <paramref name="at"/>: only an active hold, and never before its placement.</summary>
    /// <param name="hold">The hold.</param>
    /// <param name="at">The instant of the review.</param>
    public static LegalHoldRefusal DecideReview(LegalHold hold, Instant at)
    {
        ArgumentNullException.ThrowIfNull(hold);
        if (hold.Status == LegalHoldStatus.Released)
        {
            return LegalHoldRefusal.AlreadyReleased;
        }

        return at < hold.PlacedAt ? LegalHoldRefusal.BeforePlacement : LegalHoldRefusal.None;
    }

    /// <summary>Whether <paramref name="hold"/> may be released at <paramref name="at"/> with <paramref name="reason"/>.</summary>
    /// <param name="hold">The hold.</param>
    /// <param name="at">The instant of the release.</param>
    /// <param name="reason">Why it is released.</param>
    public static LegalHoldRefusal DecideRelease(LegalHold hold, Instant at, string? reason)
    {
        var review = DecideReview(hold, at);
        if (review != LegalHoldRefusal.None)
        {
            return review;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return LegalHoldRefusal.ReasonMissing;
        }

        return reason.Length > ReasonMaxLength ? LegalHoldRefusal.ReasonTooLong : LegalHoldRefusal.None;
    }

    /// <summary>Releases <paramref name="hold"/>: from <paramref name="at"/> on it freezes nothing.</summary>
    /// <param name="hold">An active hold.</param>
    /// <param name="by">Who releases it.</param>
    /// <param name="at">When, by the trusted time.</param>
    /// <param name="reason">Why.</param>
    /// <exception cref="InvalidOperationException">The release is refused (<see cref="DecideRelease"/>): the caller decides first.</exception>
    public static LegalHold Release(LegalHold hold, UserId by, Instant at, string reason)
    {
        var refusal = DecideRelease(hold, at, reason);
        if (refusal != LegalHoldRefusal.None)
        {
            throw new InvalidOperationException($"The legal hold cannot be released: {refusal}.");
        }

        return hold with { Release = new LegalHoldRelease(by, at, reason) };
    }

    /// <summary>
    /// Whether <paramref name="hold"/> covers, at <paramref name="at"/>, the datum of <paramref name="category"/> of <paramref name="subject"/> about
    /// <paramref name="dataDays"/>: the rule of <c>IsHeld()</c> (D28). A hold covers when it is in force at that instant, names the category, its period
    /// meets the days of the datum and its subject is the person, a work site or legal entity where the person was on one of those days, or the tenant.
    /// A hold on a work site or legal entity also covers a person Organization cannot place on a day of the datum (no adscription or employment that
    /// day, or none at all): it fails closed.
    /// </summary>
    /// <param name="hold">The hold.</param>
    /// <param name="subject">The person the datum is about, with where they were placed over time (Organization).</param>
    /// <param name="category">The category of the datum.</param>
    /// <param name="dataDays">
    /// The days the datum is about, in the zone of its record (the day of a punch, the days of a request); null when it has none of its own, which any
    /// period and any placement cover.
    /// </param>
    /// <param name="at">The instant of the decision to suppress.</param>
    public static bool Covers(LegalHold hold, EmployeePlacements subject, DataCategory category, DateInterval? dataDays, Instant at)
    {
        ArgumentNullException.ThrowIfNull(hold);
        ArgumentNullException.ThrowIfNull(subject);
        var scope = hold.Scope;
        if (!hold.IsInForceAt(at) || !scope.Categories.Contains(category))
        {
            return false;
        }

        var days = Days.Of(dataDays).Intersect(new Days(scope.PeriodFrom, scope.PeriodTo));
        if (days.IsEmpty)
        {
            return false;
        }

        // A person Organization cannot place on a day of the datum (no adscriptions or employments at all, or none on that day: an incomplete history,
        // a gap, a punch after the termination, which D18 never discards) cannot be told apart from one who was in the work site or legal entity, so a
        // hold on either freezes the datum instead of letting it be suppressed (D28, D56). Only a person placed somewhere else on every day is free.
        return scope.Type switch
        {
            LegalHoldScopeType.Employee => subject.Employee.Value == scope.ScopeId,
            LegalHoldScopeType.WorkSite =>
                HasUnplacedDay(days, dataDays is not null, subject.Adscriptions.Select(adscription => new Days(adscription.ValidFrom, adscription.ValidTo?.PlusDays(-1))))
                || subject.Adscriptions.Any(adscription =>
                    adscription.WorkSiteId == scope.ScopeId && days.Meets(adscription.ValidFrom, adscription.ValidTo?.PlusDays(-1))),
            LegalHoldScopeType.Employer =>
                HasUnplacedDay(days, dataDays is not null, subject.Employments.Select(employment => new Days(employment.HireDate, employment.TerminationDate)))
                || subject.Employments.Any(employment =>
                    employment.EmployerId == scope.ScopeId && days.Meets(employment.HireDate, employment.TerminationDate)),
            LegalHoldScopeType.Tenant => true,

            // Fails closed: a kind of scope this code does not know freezes rather than lets a suppression through.
            _ => true,
        };
    }

    /// <summary>The holds of <paramref name="holds"/> that cover the datum (<see cref="Covers"/>), in their order: what a <c>HeldSkipped</c> reports.</summary>
    /// <param name="holds">The holds of the tenant, in any state.</param>
    /// <param name="subject">The person the datum is about.</param>
    /// <param name="category">The category of the datum.</param>
    /// <param name="dataDays">The days the datum is about; null when it has none of its own.</param>
    /// <param name="at">The instant of the decision to suppress.</param>
    public static IReadOnlyList<LegalHold> Covering(
        IEnumerable<LegalHold> holds, EmployeePlacements subject, DataCategory category, DateInterval? dataDays, Instant at)
    {
        ArgumentNullException.ThrowIfNull(holds);
        return [.. holds.Where(hold => Covers(hold, subject, category, dataDays, at))];
    }

    /// <summary><c>IsHeld()</c> (D28): whether any of <paramref name="holds"/> covers the datum, so it must not be suppressed, dissociated or archived.</summary>
    /// <param name="holds">The holds of the tenant, in any state.</param>
    /// <param name="subject">The person the datum is about.</param>
    /// <param name="category">The category of the datum.</param>
    /// <param name="dataDays">The days the datum is about; null when it has none of its own.</param>
    /// <param name="at">The instant of the decision to suppress.</param>
    public static bool IsHeld(IEnumerable<LegalHold> holds, EmployeePlacements subject, DataCategory category, DateInterval? dataDays, Instant at)
    {
        ArgumentNullException.ThrowIfNull(holds);
        return holds.Any(hold => Covers(hold, subject, category, dataDays, at));
    }

    private static void AddTextProblem(List<LegalHoldProblem> problems, string? text, int maxLength, LegalHoldProblem missing, LegalHoldProblem tooLong)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add(missing);
        }
        else if (text.Length > maxLength)
        {
            problems.Add(tooLong);
        }
    }

    /// <summary>A range of days, inclusive at both ends; a null end is unbounded.</summary>
    /// <summary>
    /// Whether the person cannot be placed by <paramref name="periods"/> (inclusive days, each <see cref="Days.First"/> set) on some day of
    /// <paramref name="days"/>: with no period at all, always; for a datum with days of its own (<paramref name="dated"/>), when one of them is in no period;
    /// for a datum without days of its own, never otherwise (it is placed wherever the person ever was).
    /// </summary>
    private static bool HasUnplacedDay(Days days, bool dated, IEnumerable<Days> periods)
    {
        var placed = periods.Where(period => !period.IsEmpty).OrderBy(period => period.First).ToList();
        if (placed.Count == 0)
        {
            return true;
        }

        if (!dated || days.First is not { } cursor)
        {
            return false;
        }

        foreach (var period in placed)
        {
            if (period.Last is { } periodLast && periodLast < cursor)
            {
                continue;
            }

            if (period.First!.Value > cursor)
            {
                return true;
            }

            if (period.Last is not { } last)
            {
                return false;
            }

            cursor = last.PlusDays(1);
            if (days.Last is { } daysLast && cursor > daysLast)
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct Days(LocalDate? First, LocalDate? Last)
    {
        public bool IsEmpty => First is { } first && Last is { } last && last < first;

        public static Days Of(DateInterval? interval) => interval is null ? default : new Days(interval.Start, interval.End);

        public Days Intersect(Days other) => new(Later(First, other.First), Earlier(Last, other.Last));

        /// <summary>Whether this range shares a day with <c>[first, last]</c> (<paramref name="last"/> null: unbounded; before <paramref name="first"/>: no day).</summary>
        public bool Meets(LocalDate first, LocalDate? last) => !Intersect(new Days(first, last)).IsEmpty;

        private static LocalDate? Later(LocalDate? a, LocalDate? b) => a is null ? b : b is null ? a : LocalDate.Max(a.Value, b.Value);

        private static LocalDate? Earlier(LocalDate? a, LocalDate? b) => a is null ? b : b is null ? a : LocalDate.Min(a.Value, b.Value);
    }
}
