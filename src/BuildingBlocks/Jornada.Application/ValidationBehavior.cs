using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Third decorator, commands and queries: runs every <see cref="IValidator{T}"/> registered for the request and, if any rule is
/// broken, returns one <c>ValidationFailed</c> error with the messages per field WITHOUT calling the rest of the pipeline.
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
                foreach (var (field, messages) in error.FieldErrors ?? new Dictionary<string, string[]> { [GeneralField] = [error.Message] })
                {
                    if (!byField.TryGetValue(field, out var list))
                    {
                        byField[field] = list = [];
                    }

                    list.AddRange(messages);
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
}
