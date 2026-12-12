namespace Jornada.Identity;

/// <summary>
/// The public origin of the host for the links it sends by mail (the link to choose a new password): the origin of the configured issuer, never the
/// <c>Host</c> of the request, which the client chooses: a forged one would mail the person a valid link to another site, and the token in it to whoever
/// runs that site. Only Development, without an issuer, takes the origin of each request.
/// </summary>
internal sealed class PublicOrigin(Uri? issuer)
{
    /// <summary>The origin (scheme and authority) the links start with.</summary>
    /// <param name="request">The request, used only in Development without an issuer.</param>
    /// <returns>The origin, without path.</returns>
    public Uri Of(HttpRequest request) =>
        new(issuer?.GetLeftPart(UriPartial.Authority) ?? request.Scheme + Uri.SchemeDelimiter + request.Host.ToUriComponent(), UriKind.Absolute);
}
