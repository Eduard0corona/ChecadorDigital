using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// The person the data is about (the titular of LFPDPPP), by their ids only: the worker, the user, or both when the user is a worker. The data of a
/// worker hangs from their <c>EmployeeId</c> (punches, workdays, requests); that of an account, from the <c>UserId</c> (06 §8 <c>Account</c>,
/// <c>Audit</c>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> one subject for both kinds of data, so that a handler of <c>Account</c> and one of <c>TimeRecord</c> receive the same person. The
/// legal hold is evaluated on the worker (D56: "persona, unidad, razón social"): a subject with only a user is resolved to their worker by
/// <see cref="ILegalHoldQueries"/>, and one that cannot be resolved is held (it fails closed).
/// </remarks>
public sealed record PersonalDataSubject
{
    /// <summary>A subject with <paramref name="employee"/>, <paramref name="user"/> or both.</summary>
    /// <param name="employee">The worker; null when the person is not one (or is not known to be).</param>
    /// <param name="user">The user; null when the person has none (a worker who only punches at a kiosk).</param>
    /// <exception cref="ArgumentException">Neither is given: data is always about someone.</exception>
    public PersonalDataSubject(EmployeeId? employee, UserId? user)
    {
        if (employee is null && user is null)
        {
            throw new ArgumentException("The subject of personal data is a worker, a user or both.", nameof(employee));
        }

        Employee = employee;
        User = user;
    }

    /// <summary>The worker, or null.</summary>
    public EmployeeId? Employee { get; }

    /// <summary>The user, or null.</summary>
    public UserId? User { get; }

    /// <summary>The worker <paramref name="employee"/>.</summary>
    /// <param name="employee">The worker.</param>
    public static PersonalDataSubject Of(EmployeeId employee) => new(employee, null);

    /// <summary>The user <paramref name="user"/>.</summary>
    /// <param name="user">The user.</param>
    public static PersonalDataSubject Of(UserId user) => new(null, user);
}
