using System.Collections.ObjectModel;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Reporting.Contracts.Exports;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// The access of an authorized resolution asks the export engine for its package (BLK-F1-033 part 33i-1a; 07 <c>/arco-requests/{id}/respond</c>: "acceso
/// genera <c>ExportJob</c> <c>ArcoAccess</c>"): the request names the new export (06 <c>ResponseExportJobId</c>), and <see cref="RequestExportV1"/> goes
/// to Reporting through the outbox, in one transaction with the audit entry <see cref="RequestArcoAccessHandler.ArcoAccessRequested"/>.
/// </summary>
/// <param name="Tenant">The tenant of the request.</param>
/// <param name="ArcoRequestId">The request.</param>
/// <param name="ResolutionSha256">The SHA-256 of the authorized resolution the operator executes.</param>
/// <param name="Operator">Who asks: the requester of the export, who sees it and issues its links (with the administrators, <c>ExportJobs.CanSee</c>).</param>
internal sealed record RequestArcoAccessCommand(TenantId Tenant, Guid ArcoRequestId, ReadOnlyMemory<byte> ResolutionSha256, UserId Operator)
    : ICommand<ArcoAccessRequested>;

/// <summary>The export that will deliver the access.</summary>
/// <param name="ExportId">Its id (06 ENT-ExportJob), the one the request names now.</param>
internal sealed record ArcoAccessRequested(Guid ExportId);

/// <summary>
/// What the authorized resolution of an ARCO request orders to deliver, checked as the pipeline checks a measure (<see cref="PersonalDataPipeline"/>):
/// the request of the tenant, its resolution intact (its SHA-256 over JCS) and, when given, the one the operator names; at least one category whose
/// measure is <c>Deliver</c>; not delivered yet; answered; and about a worker.
/// </summary>
internal static class ArcoAccessOrders
{
    /// <summary>The request already names another export: this one is not the export of its access.</summary>
    public const string ArcoAccessExportSuperseded = nameof(ArcoAccessExportSuperseded);

    /// <summary>The access of the request was already delivered (an execution of <c>Deliver</c> that is not a dry run).</summary>
    public const string ArcoAccessAlreadyDelivered = nameof(ArcoAccessAlreadyDelivered);

    private static readonly string Deliver = nameof(ArcoMeasure.Deliver);
    private static readonly string Answered = nameof(ArcoRequestStatus.Answered);

    /// <summary>The order of <paramref name="arcoRequestId"/>, or why there is none (in the order the pipeline answers).</summary>
    /// <param name="context">The context of the module, in the scope of the tenant.</param>
    /// <param name="canonical">The canonical JSON of the resolutions.</param>
    /// <param name="arcoRequestId">The request.</param>
    /// <param name="resolutionSha256">The SHA-256 the operator names; null to take the one recorded (the generation of the export).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<ArcoAccessOrder> ReadAsync(
        ComplianceDbContext context, ICanonicalJson canonical, Guid arcoRequestId, ReadOnlyMemory<byte>? resolutionSha256, CancellationToken cancellationToken)
    {
        var request = await context.ArcoRequests.AsNoTracking()
            .Where(row => row.Id == arcoRequestId)
            .Select(static row => new { row.Status, row.SubjectEmployeeId, row.Folio, row.ResponseExportJobId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            return ArcoAccessOrder.Refused(PersonalDataPipeline.ArcoRequestNotFound, "There is no such ARCO request in the tenant.");
        }

        var resolution = await context.ArcoResolutions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.ArcoRequestId == arcoRequestId, cancellationToken).ConfigureAwait(false);
        var content = resolution is null ? null : PersonalDataPipeline.Parse(resolution.CanonicalJson);
        if (resolution is null || content is null
            || (resolutionSha256 is { } named && (named.Length != PersonalDataOutcome.DigestLength
                || !CryptographicOperations.FixedTimeEquals(resolution.ResolutionSha256, named.Span)))
            || !CryptographicOperations.FixedTimeEquals(canonical.Sha256(content), resolution.ResolutionSha256)
            || PersonalDataPipeline.Text(content["requestId"]) != arcoRequestId.ToString("D"))
        {
            return ArcoAccessOrder.Refused(PersonalDataPipeline.ArcoResolutionMismatch, "The resolution is not the intact authorized resolution of the request.");
        }

        var categories = Enum.GetValues<DataCategory>()
            .Where(category => PersonalDataPipeline.ResolvedMeasure(content, category) == Deliver)
            .OrderBy(static category => category.ToString(), StringComparer.Ordinal)
            .ToList();
        if (categories.Count == 0)
        {
            return ArcoAccessOrder.Refused(PersonalDataPipeline.ArcoMeasureNotResolved, "The authorized resolution orders no category to be delivered.");
        }

        if (await context.ArcoCommandRuns.AsNoTracking()
            .AnyAsync(run => run.ArcoRequestId == arcoRequestId && run.Measure == Deliver && !run.IsDryRun, cancellationToken).ConfigureAwait(false))
        {
            return ArcoAccessOrder.Refused(ArcoAccessAlreadyDelivered, "The access of the request was already delivered.");
        }

        if (request.Status != Answered)
        {
            return ArcoAccessOrder.Refused(PersonalDataPipeline.ArcoRequestNotAnswered, "The ARCO request is not answered.");
        }

        if (request.SubjectEmployeeId is not { } subject)
        {
            return ArcoAccessOrder.Refused(PersonalDataPipeline.ArcoSubjectUnknown, "The ARCO request names no worker of the tenant.");
        }

        return new ArcoAccessOrder(null, null, request.Folio, subject, resolution.ResolutionSha256, categories, request.ResponseExportJobId);
    }
}

/// <summary>What an authorized resolution orders to deliver, or why it orders nothing now.</summary>
/// <param name="Refusal">Why it orders nothing now (a code); null when it orders the access.</param>
/// <param name="Reason">The reason of the refusal, in English and without personal data.</param>
/// <param name="Folio">The folio of the request.</param>
/// <param name="Subject">The worker it is about.</param>
/// <param name="ResolutionSha256">The SHA-256 of its authorized resolution.</param>
/// <param name="Categories">The categories to deliver, in ordinal order of their names.</param>
/// <param name="ResponseExportJobId">The export the request names now, if any.</param>
internal sealed record ArcoAccessOrder(
    string? Refusal, string? Reason, string Folio, EmployeeId Subject, byte[] ResolutionSha256, IReadOnlyList<DataCategory> Categories, Guid? ResponseExportJobId)
{
    /// <summary>A refusal.</summary>
    public static ArcoAccessOrder Refused(string code, string reason) => new(code, reason, string.Empty, default, [], [], null);
}

/// <summary>
/// Queues the access of an authorized resolution in the export engine (BLK-F1-033 part 33i-1a). See <see cref="RequestArcoAccessCommand"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (33i-1a): no endpoint sends it yet. The resolution is given by <c>respond</c> (33e-2) and the tool asks for the access with
/// <c>jornada-admin arco acceso</c> (33i-2); both will send this command, and authorize who sends it (07: HR or ADM for <c>respond</c>; the identity of the
/// tool, D56). What the API serves of the export, its links and its download, is authorized as for any export (<c>ExportJobs.CanSee</c>: its requester or
/// a <c>TenantAdmin</c>), with the row-level security of <c>rep</c>.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (33i-1a): an access delivered once is not asked for again (409 <see cref="ArcoAccessOrders.ArcoAccessAlreadyDelivered"/>): one execution
/// of <c>Deliver</c> per category (<c>compl.ArcoCommandRun</c>). An export that did not complete (it failed, or its file expired before it was delivered)
/// may be asked for again: the request then names the new one, and the earlier one, if it still completes, is refused
/// (<see cref="ArcoAccessOrders.ArcoAccessExportSuperseded"/>). Asking again for a package already delivered whose file expired is
/// <c>PREGUNTA ABIERTA</c> 34 of the note of the block (§16).
/// </para>
/// <para>
/// A legal hold does not apply: it keeps data from being erased, never from its titular (D28 asks <c>IsHeld()</c> before suppressing).
/// </para>
/// </remarks>
internal sealed class RequestArcoAccessHandler(
    ComplianceDbContext context,
    ITenantContext tenantContext,
    ICanonicalJson canonical,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider) : ICommandHandler<RequestArcoAccessCommand, ArcoAccessRequested>
{
    /// <summary>The audit action of the request of the package of an access.</summary>
    public const string ArcoAccessRequested = nameof(ArcoAccessRequested);

    /// <inheritdoc />
    public async Task<Result<ArcoAccessRequested>> Handle(RequestArcoAccessCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (tenantContext.TenantId != command.Tenant)
        {
            throw new InvalidOperationException("The access runs in the scope of the tenant of its request (05 §4.3), and this one is not.");
        }

        var order = await ArcoAccessOrders.ReadAsync(context, canonical, command.ArcoRequestId, command.ResolutionSha256, cancellationToken).ConfigureAwait(false);
        switch (order.Refusal)
        {
            case null:
                break;
            case PersonalDataPipeline.ArcoRequestNotFound:
                return Error.NotFound(order.Refusal, "No existe esa solicitud ARCO en esta organización.");
            case PersonalDataPipeline.ArcoMeasureNotResolved:
                return Error.Forbidden(order.Refusal, "La resolución autorizada no ordena entregar ninguna categoría de datos: no se genera nada.");
            case ArcoAccessOrders.ArcoAccessAlreadyDelivered:
                return Error.Conflict(order.Refusal, "El acceso de esta solicitud ya se entregó.");
            case PersonalDataPipeline.ArcoResolutionMismatch:
                return Error.Conflict(order.Refusal, "La resolución indicada no es la resolución autorizada de esta solicitud: no se genera nada.");
            case PersonalDataPipeline.ArcoRequestNotAnswered:
                return Error.Conflict(order.Refusal, "La solicitud ARCO no está respondida: solo se ejecuta su resolución autorizada.");
            default:
                return Error.Conflict(order.Refusal, "La solicitud ARCO no identifica a un trabajador de esta organización: no se entrega ningún dato.");
        }

        var request = await context.ArcoRequests.SingleAsync(row => row.Id == command.ArcoRequestId, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var exportId = Guid.CreateVersion7(now);
        var previous = request.ResponseExportJobId;
        request.ResponseExportJobId = exportId;
        request.UpdatedAtUtc = Instant.FromDateTimeOffset(now).ToDateTimeUtc();
        request.UpdatedByUserId = command.Operator;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict(ErrorCodes.ConcurrencyConflict, "La solicitud ARCO cambió mientras se pedía su acceso: vuelve a intentarlo.");
        }

        // To Reporting if and only if the request names the export: it creates the export by this id, once, and queues it.
        outbox.Add(new RequestExportV1(exportId, RequestedExportKind.ArcoAccess, command.ArcoRequestId, command.Operator.Value));

        // IAuditTrail: last. Ids, the digest of the resolution and the categories; nothing of the titular.
        await audit.RecordAsync(
            new AuditRecord(ArcoAccessRequested, ArcoAccessPackages.ArcoRequestEntity, command.ArcoRequestId.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["exportId"] = exportId.ToString("D"),
                    ["resolutionSha256"] = Convert.ToHexStringLower(order.ResolutionSha256),
                    ["categories"] = new JsonArray([.. order.Categories.Select(static category => JsonValue.Create(category.ToString()))]),
                },
                Changes =
                [
                    AuditChange.Plain("responseExportJobId", previous is { } earlier ? JsonValue.Create(earlier.ToString("D")) : null, JsonValue.Create(exportId.ToString("D"))),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return new ArcoAccessRequested(exportId);
    }
}

/// <summary>
/// The package of the access of an ARCO request (<see cref="IArcoAccessPackages"/>; BLK-F1-033 part 33i-1a): the canonical JSON
/// <c>jornada-arco-access/v1</c> with the data of the titular that every store of each category the resolution orders to deliver holds, and the record of
/// its delivery when its export completes.
/// </summary>
/// <remarks>
/// <para>
/// The form (<c>SUPUESTO</c>, 33i-1a; 07 and 08 fix none): <c>schema</c>, <c>tenantId</c>, <c>arcoRequestId</c>, <c>folio</c>, <c>exportId</c>,
/// <c>subjectEmployeeId</c>, <c>resolutionSha256</c>, <c>readAt</c> (RFC 3339 in UTC to the millisecond), <c>complete</c>, <c>items</c> and
/// <c>categories</c>; each category with <c>category</c>, <c>items</c>, <c>outputSha256</c> (the SHA-256 of the verifiable output of the pipeline, the one
/// <c>compl.ArcoCommandRun</c> records) and <c>stores</c>, in ordinal order of their names; each store with <c>store</c> (<c>Sql:notif.Notification</c>)
/// and <c>status</c>: <c>Delivered</c> with <c>items</c>, <c>itemsSha256</c> (<see cref="PersonalDataItems"/>) and <c>records</c> (<c>id</c> and
/// <c>fields</c>, in ordinal order of their ids), <c>NotApplicable</c> with its <c>ground</c>, or, for a store of the inventory whose handler is still to be
/// written, <c>HandlerPending</c> or <c>StorePending</c> with <c>pendingIn</c>. A pending store is never "no data": the package says it was not delivered
/// and <c>complete</c> is false (D56: the partial delivery names what is pending; <c>PREGUNTA ABIERTA</c> 35 of the note). The file is the canonical bytes (JCS) of the
/// content, so its SHA-256 is the one of the content.
/// </para>
/// <para>
/// It fails closed: a handler that breaks the contract (a result the pipeline refuses, items that do not match its outcome) or a store the inventory
/// says is handled without a registered handler makes the read throw, and the export is retried and then fails; nothing is delivered in part.
/// </para>
/// </remarks>
internal sealed class ArcoAccessPackages(
    ComplianceDbContext context,
    ITenantContext tenantContext,
    ILegalHoldQueries legalHolds,
    IEnumerable<IPersonalDataHandler> handlers,
    ICanonicalJson canonical,
    IAuditTrail audit,
    TimeProvider timeProvider,
    ILogger<ArcoAccessPackages> logger) : IArcoAccessPackages
{
    /// <summary>The name and version of the form of the package.</summary>
    public const string Schema = "jornada-arco-access/v1";

    /// <summary>The entity of the audit entries of an access.</summary>
    public const string ArcoRequestEntity = "ArcoRequest";

    /// <summary>How long a completion waits for another one of the access of the same request (as the locks of the other modules).</summary>
    public const int DeliveryLockTimeoutMilliseconds = 10_000;

    private const string Delivered = nameof(PersonalDataAction.Delivered);

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");
    private static readonly string Deliver = nameof(ArcoMeasure.Deliver);
    private static readonly string Answered = nameof(ArcoRequestStatus.Answered);

    /// <inheritdoc />
    public async Task<ArcoAccessPackage> ReadAsync(Guid arcoRequestId, Guid exportId, CancellationToken cancellationToken)
    {
        var tenant = Tenant();
        var order = await ArcoAccessOrders.ReadAsync(context, canonical, arcoRequestId, null, cancellationToken).ConfigureAwait(false);
        if (order.Refusal is { } refusal)
        {
            throw new ArcoAccessRefusedException(refusal, order.Reason!);
        }

        if (order.ResponseExportJobId != exportId)
        {
            throw new ArcoAccessRefusedException(ArcoAccessOrders.ArcoAccessExportSuperseded, "The ARCO request names another export for its access.");
        }

        var readAt = Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        var subject = PersonalDataSubject.Of(order.Subject);
        var categories = new JsonArray();
        var delivered = new List<ArcoAccessCategory>(order.Categories.Count);
        var items = 0;
        var complete = true;
        foreach (var category in order.Categories)
        {
            var (node, summary, whole) = await CategoryAsync(tenant, arcoRequestId, order.ResolutionSha256, subject, category, cancellationToken)
                .ConfigureAwait(false);
            categories.Add(node);
            delivered.Add(summary);
            items = checked(items + summary.ItemCount);
            complete &= whole;
        }

        var content = new JsonObject
        {
            ["schema"] = Schema,
            ["tenantId"] = tenant.Value.ToString("D"),
            ["arcoRequestId"] = arcoRequestId.ToString("D"),
            ["folio"] = order.Folio,
            ["exportId"] = exportId.ToString("D"),
            ["subjectEmployeeId"] = order.Subject.Value.ToString("D"),
            ["resolutionSha256"] = Convert.ToHexStringLower(order.ResolutionSha256),
            ["readAt"] = InstantText.Format(readAt),
            ["complete"] = complete,
            ["items"] = items,
            ["categories"] = categories,
        };
        var packageSha256 = canonical.Sha256(content);
        return new ArcoAccessPackage(
            content, new ArcoAccessDelivery(arcoRequestId, exportId, order.Subject, order.ResolutionSha256, packageSha256, items, readAt, delivered));
    }

    /// <inheritdoc />
    public async Task RecordDeliveredAsync(ArcoAccessDelivery delivery, UserId operatorUser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var tenant = Tenant();

        // In the transaction of the caller, the completion of the export (the lock below is held until that transaction ends): outside one, nothing is read.
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The delivery of an access is recorded in the transaction that completes its export.");
        }

        // One completion of the access of a request at a time, before it reads anything: the other one reads, after it commits, the executions it recorded
        // and ends refused below. Without it, both read none and insert theirs, each taking the keys of its categories in the unique index
        // (request, measure, category) in the order of their ids, which within one millisecond is random: in opposite orders, each one waits on a key of the
        // other, and SQL Server ends one as the victim of a deadlock (1205) instead of the refusal.
        if (!await LockDeliveryAsync(delivery.ArcoRequestId, cancellationToken).ConfigureAwait(false))
        {
            throw new TimeoutException("Another completion of the access of the request held its lock beyond the wait: nothing was recorded.");
        }

        var request = await context.ArcoRequests.AsNoTracking()
            .Where(row => row.Id == delivery.ArcoRequestId)
            .Select(static row => new { row.Status, row.ResponseExportJobId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            throw new ArcoAccessRefusedException(PersonalDataPipeline.ArcoRequestNotFound, "There is no such ARCO request in the tenant.");
        }

        if (request.ResponseExportJobId != delivery.ExportId)
        {
            throw new ArcoAccessRefusedException(ArcoAccessOrders.ArcoAccessExportSuperseded, "The ARCO request names another export for its access.");
        }

        if (request.Status != Answered)
        {
            throw new ArcoAccessRefusedException(PersonalDataPipeline.ArcoRequestNotAnswered, "The ARCO request is no longer answered.");
        }

        if (await context.ArcoCommandRuns.AsNoTracking()
            .AnyAsync(run => run.ArcoRequestId == delivery.ArcoRequestId && run.Measure == Deliver && !run.IsDryRun, cancellationToken).ConfigureAwait(false))
        {
            throw new ArcoAccessRefusedException(ArcoAccessOrders.ArcoAccessAlreadyDelivered, "The access of the request was already delivered.");
        }

        var now = timeProvider.GetUtcNow();
        var started = delivery.ReadAt.ToDateTimeUtc();
        var completed = Instant.FromDateTimeOffset(now).ToDateTimeUtc();
        if (completed < started)
        {
            completed = started;
        }

        foreach (var category in delivery.Categories)
        {
            context.ArcoCommandRuns.Add(new ArcoCommandRun
            {
                Id = Guid.CreateVersion7(now),
                TenantId = tenant,
                ArcoRequestId = delivery.ArcoRequestId,
                ResolutionSha256 = delivery.ResolutionSha256.ToArray(),
                Measure = Deliver,
                DataCategory = category.Category.ToString(),
                IsDryRun = false,
                OperatorUserId = operatorUser,
                StartedAtUtc = started,
                CompletedAtUtc = completed,
                ItemCount = category.ItemCount,
                HeldCount = 0,
                OutputSha256 = category.OutputSha256.ToArray(),
            });
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // A writer that did not take the lock of the delivery recorded the same execution first (none does: the lock above serializes the completions):
            // the unique key (request, measure, category) still decides, and this one ends as the check above would have ended it had it read after the
            // other (its transaction rolls back with nothing of it).
            throw new ArcoAccessRefusedException(ArcoAccessOrders.ArcoAccessAlreadyDelivered, "The access of the request was already delivered.");
        }

        // IAuditTrail: last, one entry per category as the pipeline writes it, with the export and the SHA-256 of its file; counts, never the data.
        foreach (var category in delivery.Categories)
        {
            await audit.RecordAsync(
                new AuditRecord(PersonalDataPipeline.Processed, ArcoRequestEntity, delivery.ArcoRequestId.ToString("D"))
                {
                    Scope = new JsonObject
                    {
                        ["category"] = category.Category.ToString(),
                        ["operation"] = nameof(PersonalDataOperation.Access),
                        ["measure"] = Deliver,
                        ["dryRun"] = false,
                        ["items"] = category.ItemCount,
                        ["held"] = 0,
                        ["outputSha256"] = Convert.ToHexStringLower(category.OutputSha256.Span),
                        ["exportId"] = delivery.ExportId.ToString("D"),
                        ["packageSha256"] = Convert.ToHexStringLower(delivery.PackageSha256.Span),
                    },
                },
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The value of a field as the package writes it.</summary>
    internal static JsonNode? Node(PersonalDataValue value) => value.Written switch
    {
        null => null,
        string text => JsonValue.Create(text),
        long integer => JsonValue.Create(integer),
        bool flag => JsonValue.Create(flag),
        ReadOnlyDictionary<string, PersonalDataValue> fields => Fields(fields),
        _ => throw new InvalidOperationException($"A value of kind {value.Kind} is not written by the package."),
    };

    /// <summary>The node of a store whose handler answered: what it delivered, or why the access does not apply.</summary>
    internal static JsonObject StoreNode(PersonalDataStore store, PersonalDataResult result, IReadOnlyList<PersonalDataRecord> records)
    {
        var node = new JsonObject { ["store"] = store.ToString() };
        if (result.NotApplicableGround is { } ground)
        {
            node["status"] = nameof(PersonalDataResult.NotApplicable);
            node["ground"] = ground.ToString();
            return node;
        }

        var written = new JsonArray();
        foreach (var record in records.OrderBy(static record => record.Id, StringComparer.Ordinal))
        {
            written.Add(new JsonObject { ["id"] = record.Id, ["fields"] = Fields(record.Fields) });
        }

        node["status"] = Delivered;
        node["items"] = records.Count;
        node["itemsSha256"] = Convert.ToHexStringLower(PersonalDataItems.Sha256(records.Select(static record => record.Id)));
        node["records"] = written;
        return node;
    }

    private static JsonObject Fields(IReadOnlyDictionary<string, PersonalDataValue> fields)
    {
        var node = new JsonObject();
        foreach (var (name, value) in fields.OrderBy(static field => field.Key, StringComparer.Ordinal))
        {
            node[name] = Node(value);
        }

        return node;
    }

    /// <summary>The name of the lock of the delivery of the access of <paramref name="arcoRequestId"/>.</summary>
    /// <param name="arcoRequestId">The request.</param>
    internal static string DeliveryLockResource(Guid arcoRequestId) => $"compl.ArcoDelivery/{arcoRequestId:N}";

    /// <summary>
    /// Takes the lock of the delivery of <paramref name="arcoRequestId"/> (<c>sp_getapplock</c>, exclusive) until the transaction of the caller ends. True
    /// with the lock held; false when the wait ran out, the call was cancelled or the session was the victim of a deadlock, and nothing was touched.
    /// </summary>
    private async Task<bool> LockDeliveryAsync(Guid arcoRequestId, CancellationToken cancellationToken)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {DeliveryLockResource(arcoRequestId)}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {DeliveryLockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) does not.
        return result.Value is int granted && granted >= 0;
    }

    private TenantId Tenant() =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The access of an ARCO request is read and recorded in the scope of its tenant (05 §4.3).");

    private async Task<(JsonObject Node, ArcoAccessCategory Summary, bool Whole)> CategoryAsync(
        TenantId tenant, Guid arcoRequestId, byte[] resolutionSha256, PersonalDataSubject subject, DataCategory category, CancellationToken cancellationToken)
    {
        var selected = PersonalDataPipeline.Of(handlers, category);
        var stores = new List<JsonObject>();
        var outcomes = new List<StoreOutcome>(selected.Count);
        foreach (var handler in selected)
        {
            var filter = new LegalHoldFilter(legalHolds, tenant, category, logger);
            var written = new DeliveredRecords();
            var result = await handler.DeliverAsync(new PersonalDataContext(tenant, arcoRequestId, subject, dryRun: false, filter), written, cancellationToken)
                .ConfigureAwait(false) ?? throw new InvalidOperationException($"The handler of {category} in {handler.Store} returned no result.");
            var outcome = new StoreOutcome(handler.Store, result, filter.Asked, filter.Held);
            List<PersonalDataProblem> problems =
            [
                .. PersonalDataOperations.Check(PersonalDataOperation.Access, null, outcome),
                .. PersonalDataOperations.CheckDelivery(outcome, written.Ids),
            ];
            if (problems.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The handler of {category} in {handler.Store} broke the contract of the access ({string.Join(", ", problems)}): nothing is delivered.");
            }

            outcomes.Add(outcome);
            stores.Add(StoreNode(handler.Store, result, written.Records));
        }

        // The stores of the inventory without a registered handler: said, never "no data" (D56). One the inventory says is handled has to have one.
        var whole = true;
        var covered = selected.Select(static handler => handler.Store).ToHashSet();
        foreach (var entry in PersonalDataInventory.Of(category).Where(entry => !covered.Contains(entry.Store)))
        {
            if (entry.Status == PersonalDataStoreStatus.Handled)
            {
                throw new InvalidOperationException($"The inventory says a handler covers {category} in {entry.Store}, and none is registered: nothing is delivered.");
            }

            stores.Add(new JsonObject { ["store"] = entry.Store.ToString(), ["status"] = entry.Status.ToString(), ["pendingIn"] = entry.PendingIn });
            whole = false;
        }

        var totals = PersonalDataOperations.Totals(outcomes);
        var output = canonical.Sha256(PersonalDataOperations.Output(
            tenant, ArcoRequestEntity, arcoRequestId, resolutionSha256, PersonalDataOperation.Access, Deliver, category, false, outcomes));
        var node = new JsonObject
        {
            ["category"] = category.ToString(),
            ["items"] = totals.Items,
            ["outputSha256"] = Convert.ToHexStringLower(output),
            ["stores"] = new JsonArray([.. stores.OrderBy(static store => (string)store["store"]!, StringComparer.Ordinal)]),
        };
        return (node, new ArcoAccessCategory(category, totals.Items, output), whole);
    }

    /// <summary>What one handler writes to the package: its records by id, each once.</summary>
    private sealed class DeliveredRecords : IPersonalDataDelivery
    {
        private readonly Dictionary<string, PersonalDataRecord> _records = new(StringComparer.Ordinal);

        public IReadOnlyList<PersonalDataRecord> Records => [.. _records.Values];

        public IReadOnlyCollection<string> Ids => _records.Keys;

        public void Write(PersonalDataRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            if (!_records.TryAdd(record.Id, record))
            {
                throw new ArgumentException("An item of a store is written once.", nameof(record));
            }
        }
    }
}
