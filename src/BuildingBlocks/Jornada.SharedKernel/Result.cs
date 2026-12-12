using System.Diagnostics.CodeAnalysis;

namespace Jornada.SharedKernel;

/// <summary>
/// Outcome of an operation that can fail in an expected way: success, or failure with an <see cref="Error"/>. Expected
/// failures are values, not exceptions; exceptions are reserved for bugs and infrastructure faults.
/// </summary>
public class Result
{
    private protected Result(Error? error) => Error = error;

    /// <summary><c>true</c> when the operation succeeded.</summary>
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    /// <summary><c>true</c> when the operation failed; <see cref="Error"/> is then set.</summary>
    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    /// <summary>The error of a failed result; <c>null</c> on success.</summary>
    public Error? Error { get; }

    /// <summary>A successful result without a value.</summary>
    public static Result Success() => new(null);

    /// <summary>A failed result.</summary>
    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(error);
    }

    /// <summary>A successful result carrying <paramref name="value"/>.</summary>
    public static Result<TValue> Success<TValue>(TValue value) => new(value, null);

    /// <summary>A failed result of a value-returning operation.</summary>
    public static Result<TValue> Failure<TValue>(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error);
    }
}

/// <summary>A <see cref="Result"/> that carries a value when it succeeds.</summary>
/// <typeparam name="TValue">The type of the value.</typeparam>
public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    internal Result(TValue? value, Error? error)
        : base(error) => _value = value;

    /// <summary>The value of a successful result. Throws <see cref="InvalidOperationException"/> when the result is a failure.</summary>
    public TValue Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value. Check IsSuccess before reading Value.");

    /// <summary>Wraps a value as a successful result. Named alternate: <see cref="Result.Success{TValue}(TValue)"/>.</summary>
    public static implicit operator Result<TValue>(TValue value) => Success(value);

    /// <summary>Wraps an error as a failed result. Named alternate: <see cref="Result.Failure{TValue}(Error)"/>.</summary>
    public static implicit operator Result<TValue>(Error error) => Failure<TValue>(error);
}
