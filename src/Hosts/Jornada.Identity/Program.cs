using Jornada.Identity;
using Jornada.Identity.Oidc;
using Jornada.Identity.Pages;
using Jornada.ServiceDefaults;

// The identity provider (05 §8, ADR-008): ASP.NET Core Identity and the OpenIddict server over the identity schema, with the pages of the session
// (Razor Pages es-MX: sign-in, second factor, choice of tenant). Activation codes arrive in BLK-F1-009.
var builder = WebApplication.CreateBuilder(args);

// The Server response header only advertises the web server (and version) to whoever scans the host.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.AddServiceDefaults();
builder.Services.AddJornadaIdentityServer(builder.Configuration, builder.Environment);
builder.Services.AddJornadaSessionPages(builder.Environment);

var app = builder.Build();

// Security headers, HSTS and the limit of sign-in attempts first. OpenIddict handles the protocol endpoints inside the authentication middleware; the
// passthrough endpoints and the pages run after it.
app.UseJornadaSessionPages();
app.UseAuthentication();

app.MapDefaultEndpoints();
app.MapJornadaOidcEndpoints();
app.MapJornadaSessionPages();

app.Run();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
