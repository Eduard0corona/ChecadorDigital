using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Importing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Jornada.Modules.Organization.Structure.StructureEndpoints;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// API-Admin-Organization, the CSV imports (07 §1.11, RF-ADM-007; D57, BLK-F1-009 part 9f-2a): upload the file in one streamed multipart request and
/// read the state of the import and its errors by row (9f-2b-2), and ask for its confirmation (the admission, 9g-1). <c>Organization.Manage</c> (07: "HR,
/// ADM"). The confirmation itself (9g-3) follows.
/// </summary>
internal static class ImportEndpoints
{
    /// <summary>The <c>Retry-After</c> of a key in progress or a reservation lost, as the middleware of the keys answers it (07 §1.4).</summary>
    private const string RetryAfterInProgress = "1";

    // The Retry-After of the 503 when uploads are off or there is no container (07: a 503 carries one).
    private const string NotAvailableRetryAfter = "60";

    // The headers of the draft of IETF that 07 §1.7 names, as the host writes them (RateLimitResponse).
    private const string RateLimitPolicyHeader = "RateLimit-Policy";
    private const string RateLimitHeader = "RateLimit";

    private static readonly ContractExtensions Contract = new(["RF-ADM-007"], ["SEC-027", "SEC-029"], ["HR", "ADM"]);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Organization");

        group.MapPost("/imports", CreateAsync).WithName("Imports_Create")
            .WithSummary("Subir un archivo CSV para importarlo")
            .WithDescription(
                "Una sola petición multipart/form-data con el campo kind (Employees) y una sola parte de archivo (file), leída en streaming. Responde 202 "
                + "con Location y la importación en Uploaded; la validación es asíncrona y no hay paso complete. 413 PayloadTooLarge si el archivo pasa de "
                + "20 MB (20,971,520 bytes) o el cuerpo de 25 MB (26,214,400 bytes); 400 ValidationFailed si el multipart no es válido, falta una parte, "
                + "sobra una, el archivo está vacío o kind no es uno admitido; 415 si no es multipart/form-data. 409 ImportAlreadyExists si el mismo "
                + "archivo (mismo kind y SHA-256) ya tiene una importación viva o confirmada, o su recibo: existingImportId solo si puedes consultarla. "
                + "429 RateLimited (política imports: 10 subidas por hora y 2 a la vez por organización, 4 por instancia) con Retry-After antes de leer el "
                + "cuerpo. Pide Idempotency-Key: su hash es el de la operación, la persona, kind y el SHA-256 del archivo; la misma clave con el mismo "
                + "archivo repite la respuesta (Idempotent-Replayed: true), con otro archivo 422 IdempotencyKeyReused, y en curso 409 con Retry-After. "
                + "Mientras la organización no acepte el contrato de encargo vigente (GET /dpa), 409 DpaNotAccepted (PRV-001). Mientras las importaciones no "
                + "estén habilitadas en el ambiente, o sin almacenamiento de archivos, 503 con Retry-After antes de leer nada.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .RequireStreamedIdempotencyKey()
            .RequireRateLimiting(RateLimitPolicies.Imports)
            .Accepts<ImportUploadForm>("multipart/form-data")
            .Produces<ImportView>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .DisableAntiforgery();
        group.MapGet("/imports/{importId:guid}", GetAsync).WithName("Imports_Get")
            .WithSummary("Estado y conteos de una importación")
            .WithDescription(
                "Estado (Uploaded, Validating, Validated, Committing, Committed, Failed o Expired), conteos de filas (totales, válidas, con error y "
                + "aplicadas), modo y motivo de detención de la confirmación. Los conteos valen desde Validated; mientras no, y en el Failed de una "
                + "validación, son 0 y no son un resultado; el Failed de una confirmación (con su modo) conserva los conteos de sus filas, con 0 aplicadas. En Failed, failureCode dice por qué (un código estable: ImportFileMissing, ImportFileChanged, ImportFileTooLarge, "
                + "ImportUnknownColumn, RetriesExhausted…; nulo en una falla anterior a los códigos) y failureMessage lo explica sin datos del archivo; "
                + "fuera de Failed ambos son nulos. Los errores por fila están en GET /imports/{id}/errors. La ve quien la subió y quien alcanza toda la "
                + "organización; nunca el nombre del archivo ni sus valores.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<ImportView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/imports/{importId:guid}/errors", ListErrorsAsync).WithName("Imports_ListErrors")
            .WithSummary("Errores por fila y columna de una importación")
            .WithDescription(
                "Las filas con errores en el orden del archivo (rowNumber como la hoja de cálculo: el encabezado es la fila 1), cada una con la columna de la "
                + "plantilla (nula para toda la fila) y el mensaje de cada error; nunca el valor de la celda. Paginación por cursor (limit de 1 a 200, 50 "
                + "por defecto; un cursor de otra importación o mal formado es 400). Solo hay filas cuando la validación terminó (Validated, Committing o "
                + "Committed); mientras no, items viene vacío. En el Failed de una validación, items viene vacío y fileProblem lleva el problema del archivo "
                + "entero (code y message, como failureCode y failureMessage de GET /imports/{id}), sin una fila inventada; en el Failed de una confirmación, "
                + "items lista sus filas con errores (por qué no se aplicó ninguna) y fileProblem es nulo; fuera de Failed fileProblem es nulo. La ve "
                + "quien subió la importación y quien alcanza toda la organización; de otro modo, o de otra organización, 404.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .RequireRateLimiting(RateLimitPolicies.Read)
            .Produces<ImportErrorPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/imports/{importId:guid}/commit", CommitAsync).WithName("Imports_Commit")
            .WithSummary("Pedir la confirmación de una importación validada o reanudar una detenida")
            .WithDescription(
                "mode es ValidOnly (solo las filas válidas) o AllOrNothing (todas o ninguna); otro valor, o sin él, 400 ValidationFailed en mode. Es la "
                + "admisión: en esta petición la importación pasa de Validated a Committing con el modo, la hora real de la solicitud y su posición de "
                + "admisión en la organización, y responde 202 con Location y la importación en Committing. Si la confirmación está detenida en "
                + "Committing (haltReason), la misma petición con el mismo mode la reanuda: vuelve a esperar turno con quien reanuda, conserva su "
                + "posición de admisión, a quien la pidió y su modo, limpia la detención y responde 202 igual; reanudar no depende de las 24 horas de "
                + "la subida. 409 InvalidStateTransition si no está Validated (Uploaded, Validating, Failed o Expired), si ya se está confirmando sin "
                + "detención o ya se confirmó, si está detenida con otro modo (o ya la reanudó otra petición), o si pasaron 24 horas desde la subida "
                + "aunque el mantenimiento todavía no la haya vencido; entonces no cambia nada. 404 si no existe, es de otra organización o no la subiste "
                + "y no alcanzas toda la organización. Pide Idempotency-Key: la misma clave con el mismo cuerpo repite la respuesta "
                + "(Idempotent-Replayed: true) sin pedir otra confirmación ni otra reanudación, con otro cuerpo 422 IdempotencyKeyReused. Mientras la "
                + "organización no acepte el contrato de encargo vigente (GET /dpa), 409 DpaNotAccepted (PRV-001). Mientras las importaciones no estén "
                + "habilitadas en el ambiente, 503 con Retry-After antes de todo; si el turno de las importaciones de la organización no se pudo tomar a "
                + "tiempo, 503 con Retry-After y la misma clave sirve para reintentar. La admisión y la reanudación encolan la confirmación, que toma el "
                + "turno de la organización en su orden. Al tomarlo revalida a quien confirma, el archivo y cada fila contra la organización vigente, da "
                + "de alta a los trabajadores (ValidOnly: cada fila por separado, y la que dejó de ser válida queda como error; AllOrNothing: todas o "
                + "ninguna) y termina en Committed con su recibo. En este corte, una fila que actualizaría a un trabajador vigente o que nombra a un jefe "
                + "directo, una fila en conflicto con una confirmación anterior y cualquier fallo definitivo dejan la importación detenida en Committing "
                + "con su haltReason, nunca en Failed, y se puede reanudar con el mismo mode.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.OrganizationManage), Contract)
            .RequireIdempotencyKey()
            .Produces<ImportView>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return endpoints;
    }

    // The admission of the confirmation, or the resumption of a halted one (07 POST /imports/{id}/commit; 06 ENT-ImportJob, Admisión and Concurrencia de la
    // reanudación; BLK-F1-009 parts 9g-1 and 9g-2). The middleware of the keys keeps and repeats the answer (07 §1.4); the handler runs in the
    // transaction of the dispatcher.
    private static async Task<IResult> CommitAsync(
        Guid importId,
        ImportCommitDraft draft,
        HttpContext http,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        // Off (the default, PA 8 of the owner): the same 503 as POST /imports, before anything else.
        if (!http.RequestServices.GetRequiredService<IOptions<ImportOptions>>().Value.Enabled)
        {
            http.Response.Headers.RetryAfter = NotAvailableRetryAfter;
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CommitImportCommand(Person(user), scope, importId, draft), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure && result.Error.Code == ImportCommitRules.LockNotGrantedCode)
        {
            // SUPUESTO: a lock of the tenant that did not come in time decided nothing, and the contention is transient: a 503 with Retry-After says to try
            // again in a moment (ImportCommitRules.LockNotGrantedCode). 07 names no code for it.
            http.Response.Headers.RetryAfter = RetryAfterInProgress;
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // SUPUESTO: 07 does not name the success code of the commit; 202 like POST /imports, the confirmation being asynchronous.
        return result.ToHttpResult(static view => TypedResults.Accepted(ImportView.Location(view.Id), view));
    }

    private static async Task<IResult> ListErrorsAsync(
        Guid importId, int? limit, string? cursor, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new ListImportErrorsQuery(Person(user), scope, importId, limit, cursor), cancellationToken).ConfigureAwait(false))
            .ToHttpResult();
    }

    private static async Task<IResult> GetAsync(
        Guid importId, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        return (await dispatcher.Query(new GetImportQuery(Person(user), scope, importId), cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    // The order of 07 §1.11: (1) authorization and the limit of the instance (before the endpoint); the cheap refusals without reading anything; (2) the
    // key, then the reservation with the limits of the tenant; (3) the body to the blob; (4) one transaction that closes both and creates the job.
    private static async Task<IResult> CreateAsync(
        HttpContext http, ClaimsPrincipal user, IScopeResolver scopes, IDispatcher dispatcher, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var request = http.Request;
        var services = http.RequestServices;

        // Off (the default, PA 8 of the owner, comment 8066714140): the 503 of a dependency that is not there, as without the container, before anything
        // else: no body read, no key nor reservation, no admission counted, no Blob. SUPUESTO: 07 has no code for a function not enabled, and a 404 would
        // hide a route that the contract declares.
        if (!services.GetRequiredService<IOptions<ImportOptions>>().Value.Enabled)
        {
            http.Response.Headers.RetryAfter = NotAvailableRetryAfter;
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (ImportMultipart.Boundary(request.ContentType) is not { } boundary)
        {
            return TypedResults.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (request.ContentLength > ImportVocabulary.MaxBodyBytes)
        {
            return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (services.GetService<IImportBlobStore>() is not { } store)
        {
            // No container in this environment (Development, the tests): a dependency that is not there.
            http.Response.Headers.RetryAfter = NotAvailableRetryAfter;
            return TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // The middleware already checked that there is exactly one UUID.
        var key = Guid.ParseExact(request.Headers[IdempotencyKeyHeader].ToString(), "D");
        var person = Person(user);
        var scope = await scopes.ResolveAsync(user, Permissions.OrganizationManage, cancellationToken).ConfigureAwait(false);
        var limits = services.GetRequiredService<IOptions<ImportUploadLimits>>().Value;
        var keys = services.GetRequiredService<IUploadIdempotencyKeys>();

        var now = ImportClock.Now(timeProvider);
        var found = await keys.ReserveAsync(key, person.Value, now, now + limits.Lease, cancellationToken).ConfigureAwait(false);
        switch (found.State)
        {
            case UploadKeyState.InProgress:
                http.Response.Headers.RetryAfter = RetryAfterInProgress;
                return Error.Conflict(ConflictCode, "Otra solicitud con la misma clave de idempotencia sigue en curso; reintenta en unos segundos.")
                    .ToProblem();
            case UploadKeyState.OtherPerson:
                return KeyReused();
        }

        // Only a key this request reserved is released or confirmed; a confirmed one is only compared.
        var reserved = found.State == UploadKeyState.Reserved;
        var path = store.NewPath();
        var admission = await dispatcher.Send(new ReserveImportUploadCommand(person, path), cancellationToken).ConfigureAwait(false);
        if (admission.IsFailure || admission.Value.Reservation is null)
        {
            if (reserved)
            {
                await keys.ReleaseAsync(key, found.StartedAtUtc, CancellationToken.None).ConfigureAwait(false);
            }

            return admission.IsFailure ? Refusal(http, admission.Error) : RateLimited(http, admission.Value, limits);
        }

        var upload = admission.Value.Reservation;
        var completed = false;
        IImportBlobUpload? started = null;
        try
        {
            ImportBody body;
            var renewal = new Renewal(dispatcher, timeProvider, limits, upload.UploadId, reserved ? key : null, found.StartedAtUtc);

            // The writer: every call to Storage is awaited here (each block as it fills, then the commit), and the renewal of the lease ticks inside the
            // reading. Once this block ends the upload is disposed and nothing of this request writes to the path again.
            await using (var blob = store.Start(path))
            {
                started = blob;
                try
                {
                    body = await ImportMultipart.ReadAsync(request.Body, boundary, blob.Content, renewal.TickAsync, cancellationToken).ConfigureAwait(false);
                }
                catch (ImportBodyTooLargeException)
                {
                    return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }
                catch (ImportBodyMalformedException)
                {
                    return Malformed();
                }
                catch (ImportLeaseLostException)
                {
                    return Lost(http);
                }

                if (!ImportVocabulary.AcceptedKinds.Contains(body.Kind, StringComparer.Ordinal))
                {
                    return UnknownKind();
                }

                // The blob is committed before the job exists (07 §1.11 step 3): the job never points at a file that is not there. The path counts as
                // populated from the first block sent, not from the commit (IImportBlobUpload.SentAny).
                await blob.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            var requestHash = ImportRequestHash.Compute(person.Value, body.Kind, body.FileSha256);
            if (!reserved)
            {
                // A key already confirmed: the same request is its response again, another is a 422; neither creates a job (07 §1.4).
                return found.Matches(requestHash) ? Replay(found.Response!) : KeyReused();
            }

            var jobId = Guid.CreateVersion7();
            var uploadedAt = ImportClock.Now(timeProvider);
            var view = ImportView.Of(new ImportJob
            {
                Id = jobId,
                Kind = body.Kind,
                Status = ImportVocabulary.Uploaded,
                FileSha256 = body.FileSha256,
                CreatedAtUtc = uploadedAt,
            });
            var bytes = JsonSerializer.SerializeToUtf8Bytes(view, Json);
            var location = ImportView.Location(jobId);
            var response = new StoredResponse(
                StatusCodes.Status202Accepted,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = JsonContentType, ["Location"] = location },
                bytes);
            var completion = await dispatcher.Send(
                    new CompleteImportUploadCommand(
                        person, scope, upload.UploadId, jobId, body.Kind, body.FileSha256, key, found.StartedAtUtc, requestHash, response, uploadedAt),
                    cancellationToken)
                .ConfigureAwait(false);
            if (completion.IsFailure)
            {
                if (completion.Error.Reason == ImportUploadRules.LostReason)
                {
                    http.Response.Headers.RetryAfter = RetryAfterInProgress;
                }

                return completion.Error.ToProblem();
            }

            completed = true;
            return new StoredResult(response, Replayed: false);
        }
        finally
        {
            if (!completed)
            {
                // Not known to have ended in its job (413, 400, 409, 422, replay, lease lost, disconnection, or a completion that threw and may have been
                // committed all the same): the reservation is adjudicated first, and only a confirmed abort without a job cleans the file and frees the key
                // (resolution of the owner 8067920878; comments 5055336302, 5055339165 and 5055351625). None of it waits for a client that left.
                await services.GetRequiredService<ImportUploadCleanup>()
                    .AbandonAsync(store, upload.UploadId, path, started, reserved ? key : null, found.StartedAtUtc)
                    .ConfigureAwait(false);
            }
        }
    }

    private const string IdempotencyKeyHeader = "Idempotency-Key";

    // The code of a key in progress, as the middleware of the keys answers it (07 §1.3: Conflict).
    private const string ConflictCode = "Conflict";

    private const string JsonContentType = "application/json; charset=utf-8";

    private static IResult Refusal(HttpContext http, Error error)
    {
        if (error.Reason == ImportUploadRules.LostReason)
        {
            http.Response.Headers.RetryAfter = RetryAfterInProgress;
        }

        return error.ToProblem();
    }

    // The 429 of a limit of the tenant (07 §1.7), with the seconds the admission computed under the lock. The headers tell the window from the concurrency:
    // the quota of the hour with its window (w=3600), the uploads in progress with none, as the limit of each instance says it (ImportsPolicy).
    private static IResult RateLimited(HttpContext http, ImportUploadAdmission refused, ImportUploadLimits limits)
    {
        var error = refused.Refusal!;
        var seconds = refused.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        var headers = http.Response.Headers;
        headers.RetryAfter = seconds;
        headers[RateLimitPolicyHeader] = error.Reason == ImportUploadRules.PerHourReason
            ? string.Create(CultureInfo.InvariantCulture, $"\"{RateLimitPolicies.Imports}\";q={limits.UploadsPerHour};w={(int)ImportUploadLimits.Window.TotalSeconds}")
            : string.Create(CultureInfo.InvariantCulture, $"\"{RateLimitPolicies.Imports}\";q={limits.UploadsInProgress}");
        headers[RateLimitHeader] = $"\"{RateLimitPolicies.Imports}\";r=0;t={seconds}";
        return error.ToProblem();
    }

    private static IResult Lost(HttpContext http)
    {
        http.Response.Headers.RetryAfter = RetryAfterInProgress;
        return ImportUploadRules.Lost().ToProblem();
    }

    private static StoredResult Replay(StoredResponse response) => new(response, Replayed: true);

    private static IResult KeyReused() =>
        Error.BusinessRule("IdempotencyKeyReused", "La cabecera Idempotency-Key ya se usó con otra solicitud; usa un UUID nuevo para otra operación.")
            .ToProblem();

    private static IResult Malformed() =>
        Error.Validation(
                ErrorCodes.ValidationFailed,
                "El cuerpo no es un multipart/form-data válido con el campo kind y un solo archivo con contenido.",
                new Dictionary<string, string[]> { [ImportVocabulary.FileField] = ["Envía el campo kind y una sola parte de archivo, no vacía."] })
            .ToProblem();

    // A kind of the contract not enabled yet, or any other value: 400 on the field kind with the kinds supported, and no job nor any other effect (resolution
    // of the owner on PA 8, comment 8066714140). The reservation already taken counts as an admission (PA 9) and is closed with its blob deleted.
    private static IResult UnknownKind() =>
        Error.Validation(
                ErrorCodes.ValidationFailed,
                "El tipo de importación no es válido.",
                new Dictionary<string, string[]>
                {
                    [ImportVocabulary.KindField] = [$"Tipos admitidos: {string.Join(", ", ImportVocabulary.AcceptedKinds)}."],
                })
            .ToProblem();

    /// <summary>The fields of the multipart of <c>POST /imports</c>, for the contract only: the endpoint reads the body itself, in streaming.</summary>
    /// <param name="Kind">The kind of import: <c>Employees</c>.</param>
    /// <param name="File">The CSV file, up to 20 MB.</param>
    internal sealed record ImportUploadForm(string Kind, IFormFile File);

    /// <summary>
    /// The response a key keeps, written byte for byte: the 202 of the upload, and the same again on a replay with <c>Idempotent-Replayed: true</c>
    /// (07 §1.4).
    /// </summary>
    private sealed record StoredResult(StoredResponse Response, bool Replayed) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.StatusCode = Response.Status;
            foreach (var (name, value) in Response.Headers)
            {
                httpContext.Response.Headers[name] = value;
            }

            if (Replayed)
            {
                httpContext.Response.Headers["Idempotent-Replayed"] = "true";
            }

            await httpContext.Response.Body.WriteAsync(Response.Body, httpContext.RequestAborted).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Renews the leases of the reservation and of the key while the file is read: every quarter of the lease, so a pause of a few seconds of the client
    /// never loses them. A failed renewal stops the reading (409 with <c>Retry-After</c>).
    /// </summary>
    private sealed class Renewal(IDispatcher dispatcher, TimeProvider timeProvider, ImportUploadLimits limits, Guid uploadId, Guid? key, DateTime keyStartedAtUtc)
    {
        private long _last = timeProvider.GetTimestamp();

        public async ValueTask TickAsync(CancellationToken cancellationToken)
        {
            if (timeProvider.GetElapsedTime(_last) < limits.Lease / 4)
            {
                return;
            }

            var renewed = await dispatcher.Send(new RenewImportUploadCommand(uploadId, key, keyStartedAtUtc), cancellationToken).ConfigureAwait(false);
            if (renewed.IsFailure)
            {
                throw new ImportLeaseLostException();
            }

            _last = timeProvider.GetTimestamp();
        }
    }
}

/// <summary>The reservation of an upload or its key is no longer this request's (07 §1.4: 409 with <c>Retry-After</c>).</summary>
internal sealed class ImportLeaseLostException : Exception
{
    public ImportLeaseLostException()
        : base("The reservation of the upload is no longer this request's.")
    {
    }

    public ImportLeaseLostException(string message)
        : base(message)
    {
    }

    public ImportLeaseLostException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
