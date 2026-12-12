using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Identity.Security;

/// <summary>
/// One account per mobile number, always in E.164, when the account has one: the sign-in with a code looks the account up by its exact number. The unique
/// filtered index and the CHECK of <c>identity.User</c> back this check in the database.
/// </summary>
internal sealed class UniquePhoneNumberValidator : IUserValidator<JornadaUser>
{
    /// <summary>The error of a number that is not in E.164.</summary>
    public static readonly IdentityError InvalidPhoneNumber = new()
    {
        Code = nameof(InvalidPhoneNumber),
        Description = "Escribe el celular con 10 dígitos, o con + y la clave del país.",
    };

    /// <summary>The error of a number that another account has.</summary>
    public static readonly IdentityError DuplicatePhoneNumber = new() { Code = nameof(DuplicatePhoneNumber), Description = "Ya hay una cuenta con ese celular." };

    public async Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);
        if (await manager.GetPhoneNumberAsync(user).ConfigureAwait(false) is not { } phoneNumber)
        {
            return IdentityResult.Success;
        }

        if (!PhoneNumbers.TryNormalize(phoneNumber, out var e164) || e164 != phoneNumber)
        {
            return IdentityResult.Failed(InvalidPhoneNumber);
        }

        var taken = await manager.Users.AnyAsync(other => other.PhoneNumber == phoneNumber && other.Id != user.Id).ConfigureAwait(false);
        return taken ? IdentityResult.Failed(DuplicatePhoneNumber) : IdentityResult.Success;
    }
}
