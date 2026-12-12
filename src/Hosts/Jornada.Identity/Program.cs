using Jornada.Identity;
using Jornada.Identity.Activation;
using Jornada.Identity.Oidc;
using Jornada.Identity.Pages;
using Jornada.Infrastructure.TimeZones;
using Jornada.ServiceDefaults;

// The identity provider (05 §8, ADR-008): ASP.NET Core Identity and the OpenIddict server over the identity schema, with the pages of the session
// (Razor Pages es-MX: sign-in, second factor, choice of tenant), and the redemption of the activation codes (BLK-F1-009, ADR-IMP-005).
var builder = WebApplication.CreateBuilder(args);

// The Server response header only advertises the web server (and version) to whoever scans the host.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.AddServiceDefaults();

// Who calls (ADR-IMP-001, SEC-020): the address of the client and the public name, read only through the hops of App Service and Application Gateway.
builder.Services.AddJornadaForwardedRequest(builder.Configuration);

// The store of the tzdb versions that TzdbUpdateJob published (05 §12, Tzdb:ContainerUri); without it, the embedded tzdb.
builder.Services.AddJornadaTzdb(builder.Configuration);
builder.Services.AddJornadaIdentityServer(builder.Configuration, builder.Environment);
builder.Services.AddJornadaSessionPages(builder.Environment);

// The activation codes that the API issues (05 §8.4): the same pepper, validated at the start (it fails closed outside Development and the tests).
builder.Services.AddActivationCodeHashing();
builder.Services.AddActivationEndpoints();

var app = builder.Build();

// The tzdb of this instance (05 §12): the newest one published, checked again here, before anything reads a zone; otherwise the embedded one.
await app.Services.LoadJornadaTzdbAsync();

// The client and the public name first: HSTS, the limit of sign-in attempts per IP and the issuer of the protocol read them (ADR-IMP-001).
app.UseJornadaForwardedRequest();

// Security headers, HSTS and the limit of sign-in attempts next. OpenIddict handles the protocol endpoints inside the authentication middleware; the
// passthrough endpoints and the pages run after it.
app.UseJornadaSessionPages();
app.UseAuthentication();

app.MapDefaultEndpoints();
app.MapJornadaOidcEndpoints();
app.MapJornadaActivationEndpoints();
app.MapJornadaSessionPages();

app.Run();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
