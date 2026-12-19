using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jornada.Modules.Requests.Domain.Requests;

/// <summary>
/// The cancellation and the revocation of the common base (07 API-Requests <c>POST /requests/{requestId}/cancel</c> and <c>/revoke</c>; RN-182 to
/// RN-186, RN-108; BLK-F2-004 part 4e-2b), pure: what <see cref="RequestMachine"/> admits, without the rows the base cannot do yet.
/// </summary>
internal static class RequestWithdrawals
{
    /// <summary>
    /// Whether someone who plays <paramref name="parts"/> may cancel or revoke a request of <paramref name="type"/> in <paramref name="from"/>, and with
    /// which row: the decision of the machine, except an approved vacation or leave, which the base refuses with
    /// <see cref="RequestRefusal.InvalidStateTransition"/> until its subtype reads <c>P.Vacation.auto_cancel_min_days_before</c> and gives the days back
    /// (RN-108; BLK-F2-008 and BLK-F2-010; <c>SUPUESTO</c> 82 of the note).
    /// </summary>
    /// <param name="type">The type of the request.</param>
    /// <param name="from">Its status.</param>
    /// <param name="act"><see cref="RequestAct.Cancel"/> or <see cref="RequestAct.Revoke"/>.</param>
    /// <param name="parts">Every part the person plays towards the request.</param>
    /// <param name="hasStarted">Whether what it asks for already started (RN-182: the authorized time of a permission).</param>
    public static (RequestRefusal Refusal, RequestTransition? Transition) Decide(
        RequestType type, RequestStatus from, RequestAct act, RequestParts parts, bool hasStarted)
    {
        if (act is not (RequestAct.Cancel or RequestAct.Revoke))
        {
            throw new ArgumentOutOfRangeException(nameof(act), act, "Only a cancellation or a revocation.");
        }

        var (refusal, transition) = RequestMachine.Decide(type, from, act, parts, new RequestFacts(HasStarted: hasStarted));
        return transition?.Guard is RequestGuard.NotStartedWithoutApproval or RequestGuard.NotStartedWithApproval
            ? (RequestRefusal.InvalidStateTransition, null)
            : (refusal, transition);
    }

    /// <summary>The value of a column of text as its enumeration; a damaged row (one the checks of the table never admit) fails.</summary>
    /// <typeparam name="TEnum">The enumeration.</typeparam>
    /// <param name="text">The stored name.</param>
    /// <exception cref="InvalidOperationException">The text is not one of its names.</exception>
    public static TEnum Of<TEnum>(string text)
        where TEnum : struct, Enum
    {
        foreach (var value in Enum.GetValues<TEnum>())
        {
            if (string.Equals(value.ToString(), text, StringComparison.Ordinal))
            {
                return value;
            }
        }

        throw new InvalidOperationException($"A request of req.Request holds a value outside {typeof(TEnum).Name}.");
    }
}

/// <summary>
/// Why HR revokes an approved permission (RN-182; 07 <c>/revoke</c>: <c>{ reasonCode }</c>): a closed catalog, never free text, kept in the
/// <c>PayloadJson</c> of its <see cref="RequestEventType.Revoked"/> event as <c>{"reasonCode":"…"}</c> (<c>SUPUESTO</c> 80 of the note of BLK-F2-004;
/// PREGUNTA ABIERTA PA-F2-004-26).
/// </summary>
internal static class RequestRevocationReasons
{
    /// <summary>The name of the only property of the payload, and of the field of the body.</summary>
    public const string Property = "reasonCode";

    /// <summary>The operation of the work center needs the worker in the time of the permission.</summary>
    public const string OperationalNeed = "OperationalNeed";

    /// <summary>The worker asked for it once the permission had started, when they can no longer cancel it.</summary>
    public const string WorkerRequest = "WorkerRequest";

    /// <summary>The permission was approved by mistake.</summary>
    public const string ApprovedInError = "ApprovedInError";

    /// <summary>Another reason of the catalog of the company, without free text.</summary>
    public const string Other = "Other";

    /// <summary>The codes of the catalog, in the order the contract lists them.</summary>
    public static IReadOnlyList<string> Codes { get; } = [OperationalNeed, WorkerRequest, ApprovedInError, Other];

    /// <summary>Whether <paramref name="code"/> is a code of the catalog (case and spelling as written here).</summary>
    /// <param name="code">The code, or null.</param>
    public static bool IsCode(string? code) => code is not null && Codes.Contains(code, StringComparer.Ordinal);

    /// <summary>The <c>PayloadJson</c> of a revocation: <c>{"reasonCode":"…"}</c>, and nothing else.</summary>
    /// <param name="code">A code of the catalog.</param>
    /// <exception cref="ArgumentException">The code is not of the catalog.</exception>
    public static string Payload(string code) =>
        IsCode(code)
            ? new JsonObject { [Property] = code }.ToJsonString()
            : throw new ArgumentException("The reason of a revocation is a code of its catalog.", nameof(code));

    /// <summary>
    /// The code of a revocation read back from its event: only for <see cref="RequestEventType.Revoked"/>, and only when what it carries is exactly the
    /// object <see cref="Payload"/> writes, one property of the catalog. Any other event or shape gives null.
    /// </summary>
    /// <param name="eventType">The type of the event.</param>
    /// <param name="payload">What it carries, already read as JSON; null when it carries nothing.</param>
    public static string? Of(string eventType, JsonElement? payload)
    {
        if (!string.Equals(eventType, nameof(RequestEventType.Revoked), StringComparison.Ordinal)
            || payload is not { ValueKind: JsonValueKind.Object } value)
        {
            return null;
        }

        using var properties = value.EnumerateObject();
        string? code = null;
        var count = 0;
        foreach (var property in properties)
        {
            count++;
            if (string.Equals(property.Name, Property, StringComparison.Ordinal) && property.Value.ValueKind == JsonValueKind.String)
            {
                code = property.Value.GetString();
            }
        }

        return count == 1 && IsCode(code) ? code : null;
    }

    /// <summary>
    /// <see cref="Of(string, JsonElement?)"/> over the stored text, read strictly (one value, no property twice); null when it does not read so.
    /// </summary>
    /// <param name="eventType">The type of the event.</param>
    /// <param name="payloadJson">The stored <c>PayloadJson</c>, or null.</param>
    public static string? Of(string eventType, string? payloadJson)
    {
        if (payloadJson is null || !string.Equals(eventType, nameof(RequestEventType.Revoked), StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payloadJson, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return Of(eventType, document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
