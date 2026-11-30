using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Jornada.Identity.Security;

/// <summary>
/// The user store of Identity with the recovery codes hashed: Identity keeps them as plain text in <c>identity.UserToken</c>, and they are a second factor
/// (whoever reads the table could pass the second step with the password alone). Each code is stored as its SHA-256; the codes are random (Identity
/// generates them), so a plain hash is enough. The authenticator key stays as Identity stores it: the code check needs it back.
/// </summary>
internal sealed class JornadaUserStore(JornadaIdentityDbContext context, IdentityErrorDescriber? describer = null)
    : UserOnlyStore<JornadaUser, JornadaIdentityDbContext, Guid, IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>, IdentityUserPasskey<Guid>>(
        context, describer)
{
    public override Task ReplaceCodesAsync(JornadaUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recoveryCodes);
        return base.ReplaceCodesAsync(user, [.. recoveryCodes.Select(Hash)], cancellationToken);
    }

    public override Task<bool> RedeemCodeAsync(JornadaUser user, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        return base.RedeemCodeAsync(user, Hash(code), cancellationToken);
    }

    // Case and separators do not matter to whoever types the code.
    private static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new string([.. code.Where(char.IsAsciiLetterOrDigit)]).ToUpperInvariant())));
}
