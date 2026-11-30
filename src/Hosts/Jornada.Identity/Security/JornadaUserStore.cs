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
    // Where Identity's store keeps the recovery codes (UserStoreBase: login provider and token name).
    private const string InternalLoginProvider = "[AspNetUserStore]";
    private const string RecoveryCodeTokenName = "RecoveryCodes";

    public override Task ReplaceCodesAsync(JornadaUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recoveryCodes);
        return base.ReplaceCodesAsync(user, [.. recoveryCodes.Select(Hash)], cancellationToken);
    }

    // Not delegated to the base: it saves the codes left through ReplaceCodesAsync, which would hash the stored hashes again and break every other code.
    public override async Task<bool> RedeemCodeAsync(JornadaUser user, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(code);
        var stored = await GetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var codes = stored.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!codes.Remove(Hash(code)))
        {
            return false;
        }

        await base.ReplaceCodesAsync(user, codes, cancellationToken).ConfigureAwait(false);
        return true;
    }

    // Case and separators do not matter to whoever types the code.
    private static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(new string([.. code.Where(char.IsAsciiLetterOrDigit)]).ToUpperInvariant())));
}
