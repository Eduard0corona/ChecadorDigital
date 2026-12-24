using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// One category of a run of retention: <paramref name="Measure"/> over what <paramref name="Selection"/> selects, in every store of the category (05 §9.2
/// <c>RetentionJob</c>, BLK-F2-001). A dry run counts and touches nothing.
/// </summary>
internal sealed record ExpirePersonalDataCommand(
    TenantId Tenant, Guid RetentionRunId, DataCategory Category, RetentionMeasure Measure, RetentionSelection Selection, bool DryRun) : ICommand<PersonalDataReport>;

/// <summary>
/// One measure of the authorized resolution of an ARCO request over one category, in every store of the category (<c>jornada-admin arco
/// acceso|bloquear|suprimir</c>, part 33h): executed only when the resolution is the one given by its SHA-256 and orders that measure for that category.
/// An access is only simulated here (<paramref name="DryRun"/>): its delivery goes with its package (<see cref="RequestArcoAccessCommand"/>).
/// </summary>
internal sealed record ExecuteArcoMeasureCommand(
    TenantId Tenant, Guid ArcoRequestId, ReadOnlyMemory<byte> ResolutionSha256, DataCategory Category, PersonalDataOperation Operation, UserId Operator,
    bool DryRun) : ICommand<PersonalDataReport>;

/// <summary>What an operation did (or, in a dry run, would do): its totals, the SHA-256 of its canonical output and what each store answered.</summary>
/// <param name="AlreadyDone">The operation had already been executed: nothing ran again, and the totals and the digest are those it recorded then.</param>
/// <param name="ItemCount">The items touched or delivered.</param>
/// <param name="HeldCount">The items a legal hold kept (D28).</param>
/// <param name="OutputSha256">The SHA-256 of <see cref="PersonalDataOperations.Output"/> over JCS.</param>
/// <param name="Stores">What each store answered; empty when <paramref name="AlreadyDone"/>.</param>
internal sealed record PersonalDataReport(bool AlreadyDone, int ItemCount, int HeldCount, ReadOnlyMemory<byte> OutputSha256, IReadOnlyList<StoreOutcome> Stores);

/// <summary>
/// The single pipeline of personal data (BLK-F1-033 §2 item 3, part 33c-2a): the only entry to the operations of the <see cref="IPersonalDataHandler"/>s
/// of every module, the same for the retention by term and for an ARCO resolution (§2 item 4 (b)). In the transaction of the command, it takes the lock of
/// the legal holds of the tenant (<see cref="RetentionLocks"/>), checks the run or the authorized resolution, skips what was already executed, calls every
/// handler of the category with its own recording filter of legal holds (<see cref="LegalHoldFilter"/>), refuses a result that breaks the contract
/// (<see cref="PersonalDataOperations.Check"/>), and writes the purge log, the record of the run or of the tool, and the audit entry, in that order.
/// </summary>
/// <remarks>
/// It fails closed (D28): a hold it cannot evaluate holds the datum; a run, a summary or a resolution it cannot read touches nothing; and a handler that
/// breaks the contract makes the whole operation roll back, also in a dry run. Nothing of it names a person: the purge log and the output carry
/// pseudonymous ids, counts and digests, and the errors and logs carry codes only.
/// </remarks>
internal sealed class PersonalDataPipeline(
    ComplianceDbContext context,
    IRetentionReads reads,
    ITenantContext tenantContext,
    ILegalHoldQueries legalHolds,
    IEnumerable<IPersonalDataHandler> handlers,
    ICanonicalJson canonical,
    IAuditTrail audit,
    TimeProvider timeProvider,
    ILogger<PersonalDataPipeline> logger)
    : ICommandHandler<ExpirePersonalDataCommand, PersonalDataReport>, ICommandHandler<ExecuteArcoMeasureCommand, PersonalDataReport>
{
    public const string RetentionBusy = nameof(RetentionBusy);
    public const string RetentionRunNotFound = nameof(RetentionRunNotFound);
    public const string RetentionRunClosed = nameof(RetentionRunClosed);
    public const string RetentionRunSummaryUnreadable = nameof(RetentionRunSummaryUnreadable);
    public const string ArcoRequestNotFound = nameof(ArcoRequestNotFound);
    public const string ArcoRequestNotAnswered = nameof(ArcoRequestNotAnswered);
    public const string ArcoSubjectUnknown = nameof(ArcoSubjectUnknown);
    public const string ArcoResolutionMismatch = nameof(ArcoResolutionMismatch);
    public const string ArcoMeasureNotResolved = nameof(ArcoMeasureNotResolved);

    /// <summary>
    /// An access executed for real outside its package (BLK-F1-033 part 33i-1c-1, MINOR of the review of #449): the delivery of an access is recorded only
    /// with the package that carries it (<see cref="ArcoAccessPackages.RecordDeliveredAsync"/>); the pipeline only simulates it.
    /// </summary>
    public const string ArcoAccessOnlyByPackage = nameof(ArcoAccessOnlyByPackage);

    /// <summary>The audit action of an operation that touched or delivered data.</summary>
    public const string Processed = "PersonalDataProcessed";

    /// <summary>The audit action of a dry run.</summary>
    public const string Simulated = "PersonalDataSimulated";

    private static readonly string RunOrigin = nameof(RetentionRun);
    private static readonly string ArcoOrigin = "ArcoRequest";
    private static readonly string Running = nameof(RetentionRunStatus.Running);
    private static readonly string Answered = nameof(ArcoRequestStatus.Answered);

    /// <inheritdoc />
    public async Task<Result<PersonalDataReport>> Handle(ExpirePersonalDataCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Guard(command.Tenant, command.Category);
        if (!await RetentionLocks.AcquireAsync(context, command.Tenant, cancellationToken).ConfigureAwait(false))
        {
            return Busy();
        }

        var run = await reads.FindRunAsync(command.Tenant, command.RetentionRunId, cancellationToken).ConfigureAwait(false);
        if (run is null)
        {
            return Error.NotFound(RetentionRunNotFound, "No existe esa corrida de retención en esta organización.");
        }

        if (run.Status != Running)
        {
            return Error.Conflict(RetentionRunClosed, "La corrida de retención ya terminó: no se ejecuta nada más sobre ella.");
        }

        var category = command.Category.ToString();
        var measure = command.Measure.ToString();
        if (Parse(run.SummaryJson) is not { } summary || (summary[category] is { } node && node is not JsonObject))
        {
            return SummaryUnreadable();
        }

        if (!command.DryRun && summary[category]?[measure] is { } recorded)
        {
            if (Recorded(recorded) is not { } done)
            {
                return SummaryUnreadable();
            }

            return done;
        }

        var operation = new Operation(
            command.Tenant, RunOrigin, command.RetentionRunId, null, PersonalDataOperation.Expire, command.Measure, measure, command.Category, command.DryRun);
        return await ProcessAsync(
            operation,
            (handler, filter) => handler.ExpireAsync(
                new RetentionContext(command.Tenant, command.RetentionRunId, command.Measure, command.Selection, command.DryRun, filter), cancellationToken),
            (outcomes, totals, output, _) =>
            {
                if (operation.DryRun)
                {
                    return;
                }

                var stores = new JsonObject();
                foreach (var outcome in outcomes)
                {
                    stores[outcome.Store.ToString()] = PersonalDataOperations.Counts(outcome);
                }

                if (summary[category] is not JsonObject entry)
                {
                    entry = new JsonObject();
                    summary[category] = entry;
                }

                entry[measure] = new JsonObject
                {
                    ["items"] = totals.Items,
                    ["held"] = totals.Held,
                    ["outputSha256"] = Convert.ToHexStringLower(output),
                    ["stores"] = stores,
                };

                // The run was read without tracking (IRetentionReads): only its summary is written, by its key, in the transaction of the command. An earlier
                // command of the same scope may have left the run tracked (the unit of work keeps what it committed): that entry is reused, never a second
                // instance with the same key.
                var recorded = context.RetentionRuns.Local.FirstOrDefault(tracked => tracked.Id == command.RetentionRunId);
                if (recorded is null)
                {
                    recorded = new RetentionRun { Id = command.RetentionRunId, TenantId = command.Tenant, Status = run.Status, SummaryJson = run.SummaryJson };
                    context.RetentionRuns.Attach(recorded);
                }

                recorded.SummaryJson = summary.ToJsonString();
                context.Entry(recorded).Property(static tracked => tracked.SummaryJson).IsModified = true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<PersonalDataReport>> Handle(ExecuteArcoMeasureCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Guard(command.Tenant, command.Category);

        // A real delivery here would record the measure Deliver with no package (AccessAsync only counts), and the request could no longer ask for its
        // package (ArcoAccessAlreadyDelivered): the titular would never receive it. The access is delivered only through RequestArcoAccessCommand and its
        // export, which records the execution with the package in the same transaction; here it is only simulated. Refused before reading anything.
        if (command.Operation == PersonalDataOperation.Access && !command.DryRun)
        {
            return Error.Forbidden(
                ArcoAccessOnlyByPackage, "El acceso ARCO se entrega solo con su paquete (la exportación de la solicitud); aquí solo se simula: no se registra nada.");
        }

        var measure = command.Operation switch
        {
            PersonalDataOperation.Access => nameof(ArcoMeasure.Deliver),
            PersonalDataOperation.Block => nameof(ArcoMeasure.Block),
            PersonalDataOperation.Suppress => nameof(ArcoMeasure.Suppress),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command.Operation, "An ARCO resolution delivers, blocks or suppresses."),
        };
        if (!await RetentionLocks.AcquireAsync(context, command.Tenant, cancellationToken).ConfigureAwait(false))
        {
            return Busy();
        }

        var request = await reads.FindArcoRequestAsync(command.Tenant, command.ArcoRequestId, cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            return Error.NotFound(ArcoRequestNotFound, "No existe esa solicitud ARCO en esta organización.");
        }

        var content = request.ResolutionJson is { } json ? Parse(json) : null;
        if (request.ResolutionSha256 is not { } resolutionSha256 || content is null || command.ResolutionSha256.Length != PersonalDataOutcome.DigestLength
            || !CryptographicOperations.FixedTimeEquals(resolutionSha256, command.ResolutionSha256.Span)
            || !CryptographicOperations.FixedTimeEquals(canonical.Sha256(content), resolutionSha256)
            || Text(content["requestId"]) != command.ArcoRequestId.ToString("D"))
        {
            return Error.Conflict(ArcoResolutionMismatch, "La resolución indicada no es la resolución autorizada de esta solicitud: no se ejecuta nada.");
        }

        if (ResolvedMeasure(content, command.Category) != measure)
        {
            return Error.Forbidden(ArcoMeasureNotResolved, "La resolución autorizada no ordena esa medida para esa categoría de datos: no se ejecuta nada.");
        }

        var category = command.Category.ToString();
        if (!command.DryRun)
        {
            var executed = await reads.FindExecutionAsync(command.Tenant, command.ArcoRequestId, measure, category, cancellationToken).ConfigureAwait(false);
            if (executed is not null)
            {
                return new PersonalDataReport(AlreadyDone: true, executed.ItemCount, executed.HeldCount, executed.OutputSha256, []);
            }
        }

        if (request.Status != Answered)
        {
            return Error.Conflict(ArcoRequestNotAnswered, "La solicitud ARCO no está respondida: solo se ejecuta su resolución autorizada.");
        }

        if (request.SubjectEmployeeId is not { } employee)
        {
            return Error.Conflict(ArcoSubjectUnknown, "La solicitud ARCO no identifica a un trabajador de esta organización: no se toca ningún dato.");
        }

        var started = Now();
        var subject = PersonalDataSubject.Of(employee);
        var operation = new Operation(
            command.Tenant, ArcoOrigin, command.ArcoRequestId, command.ResolutionSha256, command.Operation, null, measure, command.Category, command.DryRun);
        return await ProcessAsync(
            operation,
            (handler, filter) =>
            {
                var personal = new PersonalDataContext(command.Tenant, command.ArcoRequestId, subject, command.DryRun, filter);
                return command.Operation switch
                {
                    PersonalDataOperation.Access => handler.AccessAsync(personal, cancellationToken),
                    PersonalDataOperation.Block => handler.BlockAsync(personal, cancellationToken),
                    _ => handler.SuppressAsync(personal, cancellationToken),
                };
            },
            (_, totals, output, completed) => context.ArcoCommandRuns.Add(new ArcoCommandRun
            {
                Id = Guid.CreateVersion7(started),
                TenantId = command.Tenant,
                ArcoRequestId = command.ArcoRequestId,
                ResolutionSha256 = command.ResolutionSha256.ToArray(),
                Measure = measure,
                DataCategory = category,
                IsDryRun = command.DryRun,
                OperatorUserId = command.Operator,
                StartedAtUtc = Utc(started),
                CompletedAtUtc = Utc(completed),
                ItemCount = totals.Items,
                HeldCount = totals.Held,
                OutputSha256 = output,
            }),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The handlers of <paramref name="category"/>, in the ordinal order of the names of their stores: the order in which every operation calls them.</summary>
    /// <exception cref="InvalidOperationException">Two handlers of the category declare the same store.</exception>
    internal static List<IPersonalDataHandler> Of(IEnumerable<IPersonalDataHandler> handlers, DataCategory category)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        var selected = handlers.Where(handler => handler.Category == category)
            .OrderBy(static handler => handler.Store.ToString(), StringComparer.Ordinal)
            .ToList();
        if (selected.GroupBy(static handler => handler.Store).FirstOrDefault(static group => group.Count() > 1) is { } twice)
        {
            throw new InvalidOperationException($"Two handlers of {category} declare the store {twice.Key}: one per category and store (D56).");
        }

        return selected;
    }

    /// <summary>The measure the resolution orders for <paramref name="category"/>, or null when it decides nothing on it or cannot be read.</summary>
    internal static string? ResolvedMeasure(JsonObject resolution, DataCategory category)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        var measures = resolution["decisions"] is JsonArray decisions
            ? decisions.Select(decision => decision is JsonObject one && Text(one["category"]) == category.ToString() ? Text(one["measure"]) : null)
                .OfType<string>().ToList()
            : [];
        return measures.Count == 1 ? measures[0] : null;
    }

    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    internal static JsonObject? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Error Busy() => RetentionLocks.Busy();

    private static Error SummaryUnreadable() =>
        Error.Conflict(RetentionRunSummaryUnreadable, "El resumen de la corrida de retención no se puede leer: no se toca ningún dato hasta revisarlo.");

    /// <summary>The report of what a run recorded for the category and measure, or null when the entry cannot be read.</summary>
    private static PersonalDataReport? Recorded(JsonNode entry)
    {
        if (entry is not JsonObject recorded || Text(recorded["outputSha256"]) is not { Length: 2 * PersonalDataOutcome.DigestLength } hex
            || recorded["items"] is not JsonValue items || !items.TryGetValue<int>(out var itemCount)
            || recorded["held"] is not JsonValue held || !held.TryGetValue<int>(out var heldCount))
        {
            return null;
        }

        try
        {
            return new PersonalDataReport(AlreadyDone: true, itemCount, heldCount, Convert.FromHexString(hex), []);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static DateTime Utc(DateTimeOffset instant) => Instant.FromDateTimeOffset(instant).ToDateTimeUtc();

    private DateTimeOffset Now() => timeProvider.GetUtcNow();

    private void Guard(TenantId tenant, DataCategory category)
    {
        if (tenantContext.TenantId != tenant)
        {
            throw new InvalidOperationException("The pipeline runs in the scope of the tenant of its operation (05 §4.3), and this one is not.");
        }

        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "The category is one of DataCategory.");
        }
    }

    private async Task<Result<PersonalDataReport>> ProcessAsync(
        Operation operation,
        Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call,
        Action<IReadOnlyList<StoreOutcome>, (int Items, int Held), byte[], DateTimeOffset> record,
        CancellationToken cancellationToken)
    {
        var selected = Of(handlers, operation.Category);
        var outcomes = new List<StoreOutcome>(selected.Count);
        foreach (var handler in selected)
        {
            var filter = new LegalHoldFilter(legalHolds, operation.Tenant, operation.Category, logger);
            var result = await call(handler, filter).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The handler of {operation.Category} in {handler.Store} returned no result.");
            var outcome = new StoreOutcome(handler.Store, result, filter.Asked, filter.Held);
            var problems = PersonalDataOperations.Check(operation.Kind, operation.RetentionMeasure, outcome);
            if (problems.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The handler of {operation.Category} in {handler.Store} broke the contract of the pipeline ({string.Join(", ", problems)}): nothing of the "
                    + "operation is kept.");
            }

            outcomes.Add(outcome);
        }

        var totals = PersonalDataOperations.Totals(outcomes);
        var output = canonical.Sha256(PersonalDataOperations.Output(
            operation.Tenant, operation.Origin, operation.OriginId, operation.ResolutionSha256, operation.Kind, operation.Measure, operation.Category,
            operation.DryRun, outcomes));
        var now = Now();
        if (!operation.DryRun)
        {
            context.PurgeLogEntries.AddRange(PurgeLog(operation, outcomes, Utc(now)));
        }

        record(outcomes, totals, output, now);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // IAuditTrail: last, in the same transaction (a dry run is audited too: it read the data of a person).
        await audit.RecordAsync(
            new AuditRecord(operation.DryRun ? Simulated : Processed, operation.Origin, operation.OriginId.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["category"] = operation.Category.ToString(),
                    ["operation"] = operation.Kind.ToString(),
                    ["measure"] = operation.Measure,
                    ["dryRun"] = operation.DryRun,
                    ["items"] = totals.Items,
                    ["held"] = totals.Held,
                    ["outputSha256"] = Convert.ToHexStringLower(output),
                },
            },
            cancellationToken).ConfigureAwait(false);
        return new PersonalDataReport(AlreadyDone: false, totals.Items, totals.Held, output, outcomes);
    }

    /// <summary>One entry per outcome that touched or kept something; a delivery is in the audit log only.</summary>
    private static IEnumerable<PurgeLogEntry> PurgeLog(Operation operation, IEnumerable<StoreOutcome> outcomes, DateTime recordedAt) =>
        from outcome in outcomes
        from line in outcome.Result.Outcomes
        where line.ItemCount > 0 && line.Action != PersonalDataAction.Delivered
        select new PurgeLogEntry
        {
            TenantId = operation.Tenant,
            RetentionRunId = operation.Origin == RunOrigin ? operation.OriginId : null,
            ArcoRequestId = operation.Origin == ArcoOrigin ? operation.OriginId : null,
            DataCategory = operation.Category.ToString(),
            Store = outcome.Store.Medium.ToString(),
            Action = line.Action.ToString(),
            SubjectRef = line.SubjectRef,
            ItemCount = line.ItemCount,
            ItemsSha256 = line.ItemsSha256.ToArray(),
            RecordedAtUtc = recordedAt,
        };

    private sealed record Operation(
        TenantId Tenant, string Origin, Guid OriginId, ReadOnlyMemory<byte>? ResolutionSha256, PersonalDataOperation Kind, RetentionMeasure? RetentionMeasure,
        string Measure, DataCategory Category, bool DryRun);
}
