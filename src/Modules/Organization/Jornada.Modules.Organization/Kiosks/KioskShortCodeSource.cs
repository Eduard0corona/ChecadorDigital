using Jornada.Modules.Organization.Domain.Kiosks;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Kiosks;

/// <summary>
/// Where the creation of a kiosk draws the candidate short codes. The host uses <see cref="RandomKioskShortCodeSource"/>; a test replaces it to draw a code
/// that is taken on purpose, which a random source of 32⁴ codes almost never does (as <c>IShortCodeSource</c> of the tenants, BLK-F1-002).
/// </summary>
internal interface IKioskShortCodeSource
{
    /// <summary>The next candidate: a short code of <see cref="KioskShortCodes"/>, free in the tenant or not.</summary>
    string Next();
}

/// <summary>The candidates of the product: random codes from a cryptographic source (<see cref="KioskShortCodes.New"/>).</summary>
internal sealed class RandomKioskShortCodeSource : IKioskShortCodeSource
{
    public string Next() => KioskShortCodes.New();
}

/// <summary>
/// A short code that no kiosk of the tenant has (06 ENT-Kiosk: <c>UQ (TenantId, ShortCode)</c>; BLK-F1-024 part 24b). The creation of a kiosk (part 24c)
/// asks for one inside its transaction and saves the kiosk in it.
/// </summary>
internal static class KioskShortCodeAllocator
{
    /// <summary>How many candidates are drawn before giving up: with a million codes per tenant, 16 taken in a row means the space is nearly full.</summary>
    internal const int MaxTries = 16;

    /// <summary>
    /// A candidate of <paramref name="source"/> that no kiosk of <paramref name="tenantId"/> has. The check holds the range of the code in
    /// <c>UQ_Kiosk_TenantId_ShortCode</c> until the transaction ends (UPDLOCK, HOLDLOCK), so another creation in the same tenant that draws the same code
    /// waits for this one and then sees it taken: two kiosks never race for one code, and the unique index refuses the one that would.
    /// </summary>
    /// <param name="context">The context of the transaction that saves the kiosk, in the scope of the tenant (row-level security also filters the count).</param>
    /// <param name="source">Where the candidates come from.</param>
    /// <param name="tenantId">The tenant of the scope.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="InvalidOperationException">No free code after <see cref="MaxTries"/> candidates.</exception>
    public static Task<string> FreeAsync(OrganizationDbContext context, IKioskShortCodeSource source, TenantId tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var tenant = tenantId.Value;
        return FirstFreeAsync(
            source,
            async (candidate, token) => await context.Database
                .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM org.Kiosk WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = {tenant} AND ShortCode = {candidate}")
                .SingleAsync(token)
                .ConfigureAwait(false) > 0,
            cancellationToken);
    }

    /// <summary>
    /// The first candidate of <paramref name="source"/> that <paramref name="isTakenAsync"/> says is free, after at most <see cref="MaxTries"/> candidates.
    /// A candidate that is not a short code of <see cref="KioskShortCodes"/> is a fault of the source, never stored.
    /// </summary>
    /// <exception cref="InvalidOperationException">A candidate that is not a short code, or no free code after <see cref="MaxTries"/> candidates.</exception>
    internal static async Task<string> FirstFreeAsync(
        IKioskShortCodeSource source, Func<string, CancellationToken, Task<bool>> isTakenAsync, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(isTakenAsync);
        for (var attempt = 0; attempt < MaxTries; attempt++)
        {
            var candidate = source.Next();
            if (!RotatingQrKiosk.IsShortCode(candidate))
            {
                throw new InvalidOperationException("The source of the short codes of the kiosks drew a candidate that is not 4 symbols of Crockford's base32.");
            }

            if (!await isTakenAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"No free short code of a kiosk after {MaxTries} tries: the space of {RotatingQrKiosk.ShortCodeLength} characters of the tenant is nearly full.");
    }
}
