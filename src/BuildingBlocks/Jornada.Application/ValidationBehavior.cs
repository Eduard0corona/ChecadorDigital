using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Third decorator, commands and queries: runs every <see cref="IValidator{T}"/> registered for the request and, if any rule is
/// broken, returns one <c>ValidationFailed</c> error with the messages per field WITHOUT calling the rest of the pipeline.
/// An error that brings no message for any field (no <see cref="Error.FieldErrors"/>, an empty dictionary or only empty lists)
/// goes under the general field with its own message, so a rejected request always says why.
/// </summary>
internal sealed class ValidationBehavior<TRequest, TResult>(IEnumerable<IValidator<TRequest>> validators)
{
    /// <summary>Field name used for errors that are not about one field (the Problem Details convention for model-level errors).</summary>
    private const string GeneralField = "";

    private const string FailedMessage = "Uno o más campos no son válidos.";

    public Task<Result<TResult>> Handle(TRequest request, Func<Task<Result<TResult>>> next)
    {
        Dictionary<string, List<string>>? byField = null;
        foreach (var validator in validators)
        {
            foreach (var error in validator.Validate(request))
            {
                byField ??= [];
                var addedAny = false;
                foreach (var (field, messages) in error.FieldErrors ?? EmptyFieldErrors)
                {
                    if (messages is { Length: > 0 })
                    {
                        Add(byField, field, messages);
                        addedAny = true;
                    }
                }

                if (!addedAny)
                {
                    Add(byField, GeneralField, [error.Message]);
                }
            }
        }

        if (byField is null)
        {
            return next();
        }

        var fieldErrors = byField.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        return Task.FromResult(Result.Failure<TResult>(Error.Validation(ErrorCodes.ValidationFailed, FailedMessage, fieldErrors)));
    }

    private static readonly Dictionary<string, string[]> EmptyFieldErrors = [];

    private static void Add(Dictionary<string, List<string>> byField, string field, string[] messages)
    {
        if (!byField.TryGetValue(field, out var list))
        {
            byField[field] = list = [];
        }

        list.AddRange(messages);
    }
}
