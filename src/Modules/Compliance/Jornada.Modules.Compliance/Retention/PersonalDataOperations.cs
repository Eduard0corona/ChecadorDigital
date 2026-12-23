using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>What the pipeline asks the handlers of a category (BLK-F1-033 §2 item 3): the retention by term, or one operation of an ARCO resolution.</summary>
internal enum PersonalDataOperation
{
    /// <summary><see cref="IRetentionHandler.ExpireAsync"/>, for a run of retention.</summary>
    Expire,

    /// <summary><see cref="IPersonalDataHandler.AccessAsync"/> and <see cref="IPersonalDataHandler.DeliverAsync"/> (<c>Deliver</c>).</summary>
    Access,

    /// <summary><see cref="IPersonalDataHandler.BlockAsync"/> (<c>Block</c>).</summary>
    Block,

    /// <summary><see cref="IPersonalDataHandler.SuppressAsync"/> (<c>Suppress</c>).</summary>
    Suppress,
}

/// <summary>What a handler broke of the contract (the pipeline refuses its result and nothing of the operation commits, also in a dry run).</summary>
internal enum PersonalDataProblem
{
    /// <summary>It reported an action the operation does not order (a deletion when blocking, a truncation, a delivery when suppressing…).</summary>
    ActionNotOrdered,

    /// <summary>It deleted or dissociated without asking the filter of legal holds once (06 ENT-LegalHold: every handler asks <c>IsHeld()</c>; D28).</summary>
    ErasedWithoutAskingTheFilter,

    /// <summary>The filter answered "held" and it reported nothing as <see cref="PersonalDataAction.HeldSkipped"/>.</summary>
    HeldButNotSkipped,

    /// <summary>It reported something as held although the filter never answered "held".</summary>
    SkippedWithoutHold,

    /// <summary>
    /// The items it wrote to the package of an access are not the ones its outcome counts and digests (<see cref="IPersonalDataHandler.DeliverAsync"/>;
    /// part 33i-1a): more or fewer, others, or more than one outcome of delivery for the one titular.
    /// </summary>
    DeliveryDoesNotMatch,
}

/// <summary>What one handler answered, and what its filter of legal holds saw: how many times it asked and how many answers were "held".</summary>
/// <param name="Store">The store of the handler.</param>
/// <param name="Result">Its result.</param>
/// <param name="Asked">How many times it asked the filter.</param>
/// <param name="Held">How many answers were "held".</param>
internal sealed record StoreOutcome(PersonalDataStore Store, PersonalDataResult Result, int Asked, int Held);

/// <summary>
/// The pure rules of the pipeline (BLK-F1-033 part 33c-2a): which actions an operation orders, what a handler must have asked before erasing, the totals
/// and the canonical output whose SHA-256 is the verifiable result of an operation (<c>OutputSha256</c>).
/// </summary>
internal static class PersonalDataOperations
{
    /// <summary>The version of <see cref="Output"/>.</summary>
    public const int OutputVersion = 1;

    /// <summary>
    /// The actions <paramref name="operation"/> orders: the access delivers; a block blocks; the retention deletes or dissociates as its measure says, and
    /// the suppression of a resolution does either, as 06 §8 says for the category. Whatever erases or blocks may also keep what a hold covers.
    /// <see cref="PersonalDataAction.Truncated"/> is never ordered (06 leaves no truncation as a final action, D34; question 12 of the note).
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="measure">The measure of a run of retention; ignored for the other operations.</param>
    public static IReadOnlySet<PersonalDataAction> Allowed(PersonalDataOperation operation, RetentionMeasure? measure) => (operation, measure) switch
    {
        (PersonalDataOperation.Access, _) => new HashSet<PersonalDataAction> { PersonalDataAction.Delivered },
        (PersonalDataOperation.Block, _) or (PersonalDataOperation.Expire, RetentionMeasure.Block) =>
            new HashSet<PersonalDataAction> { PersonalDataAction.Blocked, PersonalDataAction.HeldSkipped },
        (PersonalDataOperation.Expire, RetentionMeasure.Delete) => new HashSet<PersonalDataAction> { PersonalDataAction.Deleted, PersonalDataAction.HeldSkipped },
        (PersonalDataOperation.Expire, RetentionMeasure.Dissociate) =>
            new HashSet<PersonalDataAction> { PersonalDataAction.Dissociated, PersonalDataAction.HeldSkipped },
        (PersonalDataOperation.Suppress, _) =>
            new HashSet<PersonalDataAction> { PersonalDataAction.Deleted, PersonalDataAction.Dissociated, PersonalDataAction.HeldSkipped },
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "The operation is one of PersonalDataOperation; a run of retention has a measure."),
    };

    /// <summary>
    /// What <paramref name="outcome"/> broke of the contract, if anything. An operation that does not apply (<see cref="PersonalDataResult.NotApplicable"/>)
    /// breaks nothing. A handler that deletes or dissociates must have asked the filter (it fails closed: an answer it could not get is "held"); one told
    /// "held" must report what it kept; and only what the filter held may be reported as kept.
    /// </summary>
    public static IReadOnlyList<PersonalDataProblem> Check(PersonalDataOperation operation, RetentionMeasure? measure, StoreOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var problems = new List<PersonalDataProblem>();
        if (!outcome.Result.Applies)
        {
            return problems;
        }

        var allowed = Allowed(operation, measure);
        var lines = outcome.Result.Outcomes;
        if (lines.Any(line => !allowed.Contains(line.Action)))
        {
            problems.Add(PersonalDataProblem.ActionNotOrdered);
        }

        if (outcome.Asked == 0 && lines.Any(static line => line.ItemCount > 0 && line.Action is PersonalDataAction.Deleted or PersonalDataAction.Dissociated))
        {
            problems.Add(PersonalDataProblem.ErasedWithoutAskingTheFilter);
        }

        var skipped = lines.Any(static line => line.Action == PersonalDataAction.HeldSkipped && line.ItemCount > 0);
        if (operation != PersonalDataOperation.Access && outcome.Held > 0 && !skipped)
        {
            problems.Add(PersonalDataProblem.HeldButNotSkipped);
        }

        if (outcome.Held == 0 && skipped)
        {
            problems.Add(PersonalDataProblem.SkippedWithoutHold);
        }

        return problems;
    }

    /// <summary>
    /// Whether the items a handler wrote to the package of an access (<paramref name="written"/>, by their ids) are exactly those its outcome delivers: at
    /// most one outcome <see cref="PersonalDataAction.Delivered"/> (one titular), with the count and the SHA-256 of the ids (<see cref="PersonalDataItems"/>)
    /// of what was written; nothing written when nothing is delivered or the access does not apply (BLK-F1-033 part 33i-1a).
    /// </summary>
    public static IReadOnlyList<PersonalDataProblem> CheckDelivery(StoreOutcome outcome, IReadOnlyCollection<string> written)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(written);
        var delivered = outcome.Result.Outcomes.Where(static line => line.Action == PersonalDataAction.Delivered).ToList();
        var matches = delivered switch
        {
            [] => written.Count == 0,
            [var line] => outcome.Result.Applies && line.ItemCount == written.Count
                && line.ItemsSha256.Span.SequenceEqual(PersonalDataItems.Sha256(written)),
            _ => false,
        };
        return matches ? [] : [PersonalDataProblem.DeliveryDoesNotMatch];
    }

    /// <summary>The items touched (or, in a dry run, that would be) and the items a hold kept, over every store.</summary>
    /// <exception cref="OverflowException">More than <see cref="int.MaxValue"/> items.</exception>
    public static (int Items, int Held) Totals(IEnumerable<StoreOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        int items = 0, held = 0;
        foreach (var line in outcomes.SelectMany(static outcome => outcome.Result.Outcomes))
        {
            if (line.Action == PersonalDataAction.HeldSkipped)
            {
                held = checked(held + line.ItemCount);
            }
            else
            {
                items = checked(items + line.ItemCount);
            }
        }

        return (items, held);
    }

    /// <summary>
    /// The canonical output of an operation (version 1), whose SHA-256 over JCS is its verifiable result: <c>v</c>, <c>tenant</c>, <c>origin</c>
    /// (<c>RetentionRun</c> or <c>ArcoRequest</c>), <c>originId</c>, <c>resolutionSha256</c> (an ARCO request only), <c>operation</c>, <c>measure</c>,
    /// <c>category</c>, <c>dryRun</c> and <c>stores</c>, each with <c>store</c> (<c>Sql:time.PunchLocation</c>), <c>notApplicable</c> (its ground, when the
    /// operation does not apply) and <c>outcomes</c>, each with <c>action</c>, <c>subjectRef</c> (when it has one), <c>items</c> and <c>itemsSha256</c>
    /// (lower-case hex). Ids, codes, counts and digests only; no instant, so a replay of the same data gives the same digest. Stores and outcomes are
    /// sorted (ordinal), so the order in which the handlers ran or reported changes nothing.
    /// </summary>
    public static JsonObject Output(
        TenantId tenant, string origin, Guid originId, ReadOnlyMemory<byte>? resolutionSha256, PersonalDataOperation operation, string measure,
        DataCategory category, bool dryRun, IEnumerable<StoreOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var stores = new JsonArray();
        foreach (var outcome in outcomes.OrderBy(static outcome => outcome.Store.ToString(), StringComparer.Ordinal))
        {
            var lines = new JsonArray();
            foreach (var line in outcome.Result.Outcomes
                .OrderBy(static line => line.Action.ToString(), StringComparer.Ordinal)
                .ThenBy(static line => line.SubjectRef?.ToString("D") ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(static line => Convert.ToHexStringLower(line.ItemsSha256.Span), StringComparer.Ordinal)
                .ThenBy(static line => line.ItemCount))
            {
                var node = new JsonObject { ["action"] = line.Action.ToString() };
                if (line.SubjectRef is { } subject)
                {
                    node["subjectRef"] = subject.ToString("D");
                }

                node["items"] = line.ItemCount;
                node["itemsSha256"] = Convert.ToHexStringLower(line.ItemsSha256.Span);
                lines.Add(node);
            }

            var store = new JsonObject { ["store"] = outcome.Store.ToString() };
            if (outcome.Result.NotApplicableGround is { } ground)
            {
                store["notApplicable"] = ground.ToString();
            }

            store["outcomes"] = lines;
            stores.Add(store);
        }

        var output = new JsonObject
        {
            ["v"] = OutputVersion,
            ["tenant"] = tenant.Value.ToString("D"),
            ["origin"] = origin,
            ["originId"] = originId.ToString("D"),
        };
        if (resolutionSha256 is { } resolution)
        {
            output["resolutionSha256"] = Convert.ToHexStringLower(resolution.Span);
        }

        output["operation"] = operation.ToString();
        output["measure"] = measure;
        output["category"] = category.ToString();
        output["dryRun"] = dryRun;
        output["stores"] = stores;
        return output;
    }

    /// <summary>The counts by action of one store, as the summary of a run keeps them (<c>{"Deleted":12,"HeldSkipped":3}</c>).</summary>
    public static JsonObject Counts(StoreOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var counts = new JsonObject();
        foreach (var group in outcome.Result.Outcomes.GroupBy(static line => line.Action).OrderBy(static group => group.Key.ToString(), StringComparer.Ordinal))
        {
            counts[group.Key.ToString()] = group.Sum(static line => line.ItemCount);
        }

        return counts;
    }
}
