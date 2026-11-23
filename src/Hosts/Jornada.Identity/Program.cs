using Jornada.ServiceDefaults;

// Identity host skeleton (BLK-F0-003): shared defaults and probes only. OpenIddict, the BFF and MFA arrive in BLK-F0-006
// (activation codes in BLK-F1-009); there is nothing to authenticate against yet, so no endpoint besides the probes is exposed.
var builder = WebApplication.CreateBuilder(args);

// The Server response header only advertises the web server (and version) to whoever scans the host.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.AddServiceDefaults();

var app = builder.Build();

app.MapDefaultEndpoints();

app.Run();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
