using Jornada.Api;
using Jornada.Api.Auth;
using Jornada.Api.Concurrency;
using Jornada.Api.Idempotency;
using Jornada.Api.OpenApi;
using Jornada.Api.Problems;
using Jornada.Api.RateLimiting;
using Jornada.Api.Session;
using Jornada.Api.Verification;
using Jornada.Api.Web;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.TimeZones;
using Jornada.Modules.Reporting;
using Jornada.ServiceDefaults;

// The OpenAPI tool of the build (GetDocument.Insider) builds this host without running it and no environment is configured there,
// so it would start as Production and fail closed for lack of the pseudonymization key. Development gives it the ephemeral
// in-memory key (nothing is written or logged: the host is never started), which is the same environment the tests use.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    EnvironmentName = OpenApiBuildMode.IsActive ? Environments.Development : null,
});

// The Server response header only advertises the web server (and version) to whoever scans the host.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.AddServiceDefaults();

// Who calls (ADR-IMP-001, SEC-020): the address of the client and the public name, read only through the hops of App Service and Application Gateway.
builder.Services.AddJornadaForwardedRequest(builder.Configuration);
builder.Services.AddJornadaTransportSecurity();
builder.Services.AddJornadaTime();

// The store of the tzdb versions that TzdbUpdateJob published (05 §12, Tzdb:ContainerUri); without it, the embedded tzdb.
builder.Services.AddJornadaTzdb(builder.Configuration);

// The base maps that operation publishes (05 §13.5, Basemaps:ContainerUri): the API serves the map of the web from them (ADR-022); without it, /map is 404.
builder.Services.AddJornadaBasemaps(builder.Configuration);
builder.Services.AddJornadaProblemDetails();
builder.Services.AddJornadaOpenApi();

// The dispatcher and its decorators; every module registers its own handlers and validators in AddJornadaModules.
builder.Services.AddJornadaApplication();

// The multi-tenant persistence (05 §4.3): tenant context, interceptors, one shared connection per scope and the transactional unit of work of the commands.
builder.Services.AddJornadaPersistence(builder.Configuration);
builder.Services.AddJornadaIdempotency();

// The envelope encryption of the sensitive columns (ADR-004): the KEK of each tenant in Key Vault (Encryption:KeyVaultUri), local KEKs only in Development.
builder.Services.AddJornadaEncryption(builder.Configuration, builder.Environment);

// The activation codes of the workers (05 §8.4, BLK-F1-009): the pepper of Activation:CodePepper, validated at start (fails closed outside Development).
builder.Services.AddActivationCodeIssuing();

// The download links of the exports and the download of their files (D39, BLK-F1-029 parts 29i-1 and 29i-2): the key of Exports:DownloadLinkKey and the
// container of Exports:ContainerUri, read with the identity of the app, validated at start (both fail closed outside Development).
builder.Services.AddJornadaExportFiles(builder.Configuration);

// The CSV files of the imports (D57, BLK-F1-009 part 9f-2a): the private container of Imports:ContainerUri, written with the identity of the app. Without
// it POST /imports answers 503 before reading anything.
builder.Services.AddJornadaImportFiles(builder.Configuration);
builder.Services.AddReportingDownloads();

// The daily anchors of the WORM account (Anchors:ContainerUri), read with the identity of the app for the proofs of /integrity (05 §5.6, BLK-F1-015 part 15c).
builder.Services.AddJornadaAnchorStore(builder.Configuration);

// The public keys that verify the manifest.jws of the evidence packages (05 §5.7, ADR-IMP-011): the keys export-signing-v{n} of Key Vault
// (Exports:Signing), local keys only in Development. The API publishes them at /.well-known/jwks.json and never signs: the worker does (BLK-F1-030 part 30b).
builder.Services.AddJornadaManifestKeys(builder.Configuration, builder.Environment);

// The access tokens of Jornada.Identity and the BFF of the web (05 §8.1–§8.2), and the session endpoints of the person (07 §3).
builder.Services.AddJornadaApiAuthentication(builder.Configuration, builder.Environment);

// Who does an audited action (the person of the token or session, the IP and the user agent), for the audit log of the modules (BLK-F1-003).
builder.Services.AddJornadaAuditActor();

// Authorization by permission (05 §8.5): the roles from SQL with a cache of 60 seconds, the matrix, and the denial of whatever declares nothing.
builder.Services.AddJornadaPermissions();

// The rate limiting of 07 §1.7 (partitioned token buckets in the memory of each instance, 05 §14.7): punch-online, exports, reports, read and
// auth-sensitive.
builder.Services.AddJornadaRateLimiting();
builder.Services.AddJornadaSessionEndpoints(builder.Configuration);
builder.Services.AddJornadaBffEndpoints();
builder.Services.AddJornadaModules();
builder.Services.AddJornadaWebApp();

var app = builder.Build();

// The tzdb of this instance (05 §12): the newest one published, checked again here, before anything reads a zone; otherwise the embedded one.
await app.Services.LoadJornadaTzdbAsync();

// The client, the scheme and the public name first (ADR-IMP-001): HSTS, the rate limits, the audit log and the check of the IP of a web punch read them.
app.UseJornadaForwardedRequest();

// SEC-031: HSTS outside Development, before anything that answers, so the errors carry it too. SEC-044: the strict CSP and the other security
// headers on every answer, errors included.
app.UseJornadaTransportSecurity();
app.UseJornadaSecurityHeaders();

// Then the request id, unhandled exceptions and status code pages, all as Problem Details (05 §14.5).
app.UseJornadaProblemDetails();

// The files of the web app (apps/web, wwwroot), public and before authentication (05 §15.1: same origin as the API and the BFF).
app.UseJornadaWebApp();

// Who calls and in which tenant (from the token only, TST-053), before anything that touches data of a tenant.
app.UseJornadaApiAuthentication();

// The quotas of 07 §1.7 on the endpoints that name a policy, after the authorization (the partition is the person, and a request without a session gets
// its 401 first; the anonymous ones of auth-sensitive, by address) and before the idempotency: a 429 is never stored as the answer of a key.
app.UseJornadaRateLimiting();

// A recent authentication on the operations that declare it (05 §8.3), after the authorization and before the idempotency: its 401 is never stored.
app.UseJornadaRecentAuthentication();

// Idempotency-Key on the POSTs that declare it (07 §1.4).
app.UseJornadaIdempotency();

// If-Match on the changes of resources of configuration that declare it (07 §1.6).
app.UseJornadaIfMatch();

if (app.Environment.IsDevelopment())
{
    // The document is also written at build time to openapi/v1.json; serving it live is a development convenience only.
    app.MapOpenApi().AllowAnonymous();
}

app.MapDefaultEndpoints();

// The public keys of the signature of the evidence packages (07 API-PublicVerify, SEC-054): anonymous, outside /api/v1, with no session nor tenant.
app.MapJornadaJwks();

// Every endpoint of the API in one group, so the permission each one declares joins its policy (RequireDeclaredPermissions).
var api = app.MapGroup(string.Empty).RequireDeclaredPermissions();
api.MapJornadaSessionEndpoints();
api.MapJornadaBffEndpoints();
api.MapJornadaModules();

// Any other path outside the API answers the page of the web app, so its routes open directly (React Router decides).
app.MapJornadaWebApp();

app.Run();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
