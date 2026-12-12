using Jornada.SharedKernel;

namespace Jornada.Application;

/// <summary>
/// Checks the shape of a command or query before its handler runs (own contract, no FluentValidation). Synchronous and without
/// I/O on purpose: business rules that need data belong in the handler (05 §14.6). Every validator registered for a type
/// runs, and their errors are merged into one <c>ValidationFailed</c> error.
/// </summary>
/// <typeparam name="T">The command or query type.</typeparam>
public interface IValidator<in T>
{
    /// <summary>
    /// Returns one error per broken rule (empty when valid). Build them with <see cref="Error.InvalidField"/>; messages and codes
    /// must not contain the input values.
    /// </summary>
    IReadOnlyList<Error> Validate(T instance);
}
