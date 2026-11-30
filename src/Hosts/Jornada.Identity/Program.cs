using Jornada.Identity;
using Jornada.Identity.Oidc;
using Jornada.ServiceDefaults;

// The identity provider (05 §8, ADR-008): ASP.NET Core Identity and the OpenIddict server over the identity schema. The sign-in, MFA and tenant pages
// (Razor Pages es-MX) arrive in part 2 of BLK-F0-006; activation codes in BLK-F1-009.
var builder = WebApplication.CreateBuilder(args);

// The Server response header only advertises the web server (and version) to whoever scans the host.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.AddServiceDefaults();
builder.Services.AddJornadaIdentityServer(builder.Configuration, builder.Environment);

var app = builder.Build();

// OpenIddict handles the protocol endpoints inside the authentication middleware; the passthrough endpoints run after it.
app.UseAuthentication();

app.MapDefaultEndpoints();
app.MapJornadaOidcEndpoints();

app.Run();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
