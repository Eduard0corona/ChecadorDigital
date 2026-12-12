using Microsoft.AspNetCore.Builder;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Endpoint metadata of a GET that answers, by its <c>Accept</c>, either its JSON or a page in HTML (07 API-PublicVerify, <c>GET /verify/{code}</c>: "HTML
/// o JSON por <c>Accept</c>"). The contract declares the page next to the JSON on its 200 (HtmlPageOperationTransformer of <c>Jornada.Api</c>); the
/// handler chooses.
/// </summary>
public sealed class HtmlPageMetadata
{
    /// <summary>The media type of the page.</summary>
    public const string MediaType = "text/html";
}

/// <summary>Marks a GET whose 200 is also a page in HTML.</summary>
public static class HtmlPageEndpoints
{
    /// <summary>The 200 of the endpoint is its JSON or a page in HTML, by <c>Accept</c>.</summary>
    public static RouteHandlerBuilder AnswersHtmlPage(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new HtmlPageMetadata());
    }
}
