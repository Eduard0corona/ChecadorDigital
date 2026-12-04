namespace Jornada.SharedKernel;

/// <summary>
/// A typed, expected failure returned inside a <see cref="Result"/> (never thrown). <see cref="Code"/> is the stable contract
/// (PascalCase, no spaces, e.g. <c>ValidationFailed</c>); <see cref="Message"/> is the text shown to the user, in Spanish
/// (es-MX, 07 §1.9). Neither may contain personal data or input values: errors end up in logs, metrics and responses.
/// </summary>
public sealed record Error
{
    /// <summary>Creates an error. <paramref name="code"/> must be PascalCase made of ASCII letters and digits.</summary>
    /// <param name="code">Stable code, e.g. <c>NotFound</c>.</param>
    /// <param name="message">User-facing text in es-MX, with no input values.</param>
    /// <param name="type">Category, used to map the error to an HTTP status.</param>
    /// <param name="fieldErrors">Only for <see cref="ErrorType.Validation"/>: messages per field (field name to messages, no input values).</param>
    public Error(string code, string message, ErrorType type, IReadOnlyDictionary<string, string[]>? fieldErrors = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (!IsStableCode(code))
        {
            throw new ArgumentException("An error code must be PascalCase: ASCII letters and digits, starting with an upper-case letter.", nameof(code));
        }

        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), "Unknown error type.");
        }

        if (fieldErrors is not null && type != ErrorType.Validation)
        {
            throw new ArgumentException("Per-field errors are only allowed on validation errors.", nameof(fieldErrors));
        }

        Code = code;
        Message = message;
        Type = type;
        FieldErrors = fieldErrors;
    }

    /// <summary>Stable machine-readable code. Clients decide on it, never on <see cref="Message"/>.</summary>
    public string Code { get; }

    /// <summary>Text shown to the user (es-MX).</summary>
    public string Message { get; }

    /// <summary>Category of the error.</summary>
    public ErrorType Type { get; }

    /// <summary>
    /// Messages per field for validation errors (<c>null</c> otherwise). Keys are field names, values are messages; input values are
    /// never included. Note that, as with any record, equality compares this dictionary by reference.
    /// </summary>
    public IReadOnlyDictionary<string, string[]>? FieldErrors { get; }

    /// <summary>
    /// The stable reason of the error when its code has several (07 §4: <c>PunchNotRecorded</c> with the reason <c>InactiveEmployment</c> or
    /// <c>ChannelNotAllowed</c>), or <c>null</c>. PascalCase like <see cref="Code"/>: the host answers it as the extension <c>reason</c>, and clients decide
    /// on it, never on <see cref="Message"/>.
    /// </summary>
    public string? Reason { get; private init; }

    /// <summary>A copy of this error with the stable <paramref name="reason"/> (PascalCase: ASCII letters and digits, starting with an upper-case letter).</summary>
    public Error WithReason(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!IsStableCode(reason))
        {
            throw new ArgumentException("A reason must be PascalCase: ASCII letters and digits, starting with an upper-case letter.", nameof(reason));
        }

        return this with { Reason = reason };
    }

    /// <summary>A failure that is not covered by another category; the host answers it as HTTP 500 (see <see cref="ErrorType.Failure"/>).</summary>
    public static Error Failure(string code, string message) => new(code, message, ErrorType.Failure);

    /// <summary>A validation error without per-field detail.</summary>
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    /// <summary>A validation error with messages per field (field name to messages).</summary>
    public static Error Validation(string code, string message, IReadOnlyDictionary<string, string[]> fieldErrors)
    {
        ArgumentNullException.ThrowIfNull(fieldErrors);
        return new(code, message, ErrorType.Validation, fieldErrors);
    }

    /// <summary>
    /// A validation error about one field. <paramref name="code"/> identifies the rule; <paramref name="message"/> must not
    /// contain the offending value.
    /// </summary>
    public static Error InvalidField(string field, string code, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        return new(code, message, ErrorType.Validation, new Dictionary<string, string[]> { [field] = [message] });
    }

    /// <summary>The resource does not exist or is not visible to the caller.</summary>
    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    /// <summary>The operation conflicts with the current state.</summary>
    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    /// <summary>The caller may not perform the action on a visible resource.</summary>
    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    /// <summary>The caller is not authenticated.</summary>
    public static Error Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);

    /// <summary>The version the caller sent is not the current one of the resource (412, 07 §1.6).</summary>
    public static Error PreconditionFailed(string code, string message) => new(code, message, ErrorType.PreconditionFailed);

    /// <summary>The request needs an <c>If-Match</c> it does not carry (428, 07 §1.6).</summary>
    public static Error PreconditionRequired(string code, string message) => new(code, message, ErrorType.PreconditionRequired);

    /// <summary>The request breaks a rule of the business that 07 §1.3 answers with 422 under <paramref name="code"/>.</summary>
    public static Error BusinessRule(string code, string message) => new(code, message, ErrorType.BusinessRule);

    /// <summary>Whether <paramref name="code"/> is a stable code: ASCII letters and digits, starting with an upper-case letter.</summary>
    internal static bool IsStableCode(string code)
    {
        if (!char.IsAsciiLetterUpper(code[0]))
        {
            return false;
        }

        foreach (var c in code)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
