using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Security;

/// <summary>
/// One account per e-mail, when the account has one: the sign-in looks the account up by its e-mail. Identity checks uniqueness only together with requiring
/// an e-mail, and workers often have none (05 §8.4); the unique filtered index of <c>identity.User</c> backs this check in the database.
/// </summary>
internal sealed class UniqueEmailValidator : IUserValidator<JornadaUser>
{
    public async Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);
        if (await manager.GetEmailAsync(user).ConfigureAwait(false) is not { Length: > 0 } email)
        {
            return IdentityResult.Success;
        }

        var owner = await manager.FindByEmailAsync(email).ConfigureAwait(false);
        return owner is null || owner.Id == user.Id
            ? IdentityResult.Success
            : IdentityResult.Failed(manager.ErrorDescriber.DuplicateEmail(email));
    }
}
