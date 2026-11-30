using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel.Privacy;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Jornada.Identity.Oidc;

/// <summary>
/// SEC-026 ("se revoca toda la familia y se alerta"): a refresh token presented again after it was redeemed is a stolen or replayed token. OpenIddict
/// rejects it and revokes its authorization with every token of the family (no reuse leeway, <see cref="IdentityServerSetup"/>); this handler runs right
/// before that check and raises the security alert. The event carries the client and the pseudonymized authorization, never the person.
/// </summary>
internal sealed partial class RefreshTokenReuseAlert(IOpenIddictTokenManager tokens, ILogger<RefreshTokenReuseAlert> logger)
    : IOpenIddictServerHandler<ValidateTokenContext>
{
    /// <summary>Runs just before <see cref="OpenIddictServerHandlers.Protection.ValidateTokenEntry"/>, which revokes the family of a redeemed token.</summary>
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } = OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenContext>()
        .UseScopedHandler<RefreshTokenReuseAlert>()
        .SetOrder(OpenIddictServerHandlers.Protection.ValidateTokenEntry.Descriptor.Order - 1)
        .SetType(OpenIddictServerHandlerType.Custom)
        .Build();

    public async ValueTask HandleAsync(ValidateTokenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Principal is not { } principal
            || principal.GetTokenType() != TokenTypeIdentifiers.RefreshToken
            || principal.GetTokenId() is not { Length: > 0 } tokenId)
        {
            return;
        }

        var token = await tokens.FindByIdAsync(tokenId, context.CancellationToken).ConfigureAwait(false);
        if (token is null || !await tokens.HasStatusAsync(token, Statuses.Redeemed, context.CancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // The client from a closed set, never text of the request.
        var client = context.Request?.ClientId is JornadaOidc.BffClientId or JornadaOidc.MobileClientId ? context.Request.ClientId : "other";
        var authorizationId = await tokens.GetAuthorizationIdAsync(token, context.CancellationToken).ConfigureAwait(false);
        LogReuse(client, authorizationId);
    }

    [LoggerMessage(EventId = 4201, Level = LogLevel.Critical,
        Message = "A redeemed refresh token of the client {ClientId} was presented again: its authorization {AuthorizationId} and every token of the family are revoked (SEC-026 alert).")]
    private partial void LogReuse(string clientId, [PseudonymizedId] string? authorizationId);
}
