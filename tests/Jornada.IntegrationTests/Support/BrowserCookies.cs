using System.Net;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The cookie jar of a test browser that applies the cookies of each answer at once, as a browser does. The handler of Microsoft.AspNetCore.Mvc.Testing
/// applies every Set-Cookie on its own: with two answers at once, the chunks of a large cookie (the session of the BFF goes in three: __Host-jornadaC1 to
/// C3) can mix, one chunk from each answer, and the ticket no longer decrypts. A real browser never sends that mixture.
/// </summary>
internal sealed class BrowserCookies(CookieContainer container) : DelegatingHandler
{
    private readonly Lock _gate = new();

    public static BrowserCookies Create() => new(new CookieContainer());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var uri = request.RequestUri ?? throw new InvalidOperationException("The request has no URI.");
        string header;
        lock (_gate)
        {
            header = container.GetCookieHeader(uri);
        }

        if (header.Length > 0)
        {
            request.Headers.Add("Cookie", header);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            lock (_gate)
            {
                foreach (var cookie in cookies)
                {
                    container.SetCookies(uri, cookie);
                }
            }
        }

        return response;
    }
}
