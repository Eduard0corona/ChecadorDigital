using Jornada.Infrastructure;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The account of the E2E tests (BLK-F0-006, part 3c), in a development database: removed if it exists, then created with its password and an active
// membership in the tenant, and without a second factor, so the test enrols one (SEC-024). Configuration: ConnectionStrings:Sql, E2E:Email, E2E:Password
// and E2E:Tenant (environment variables E2E__Email and so on). Nothing it receives is written to the output.
var builder = Host.CreateApplicationBuilder(args);
if (!builder.Environment.IsDevelopment())
{
    await Console.Error.WriteLineAsync("Jornada.E2E.Seed only runs in Development (DOTNET_ENVIRONMENT=Development).").ConfigureAwait(false);
    return 2;
}

// Only warnings: the commands of EF Core say nothing about the account, but they are noise in the log of the CI job.
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Services.AddJornadaIdentityStore(builder.Configuration);
builder.Services.AddIdentityCore<JornadaUser>().AddEntityFrameworkStores<JornadaIdentityDbContext>();
using var host = builder.Build();

var configuration = host.Services.GetRequiredService<IConfiguration>();
var email = Required(configuration, "E2E:Email");
var password = Required(configuration, "E2E:Password");
var tenant = Guid.Parse(Required(configuration, "E2E:Tenant"));

await using var scope = host.Services.CreateAsyncScope();
var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
var db = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();
if (await users.FindByEmailAsync(email).ConfigureAwait(false) is { } existing)
{
    // The memberships first (their key to the account is Restrict), then the account with its tokens, factor and passkeys.
    await db.Memberships.Where(membership => membership.UserId == existing.Id).ExecuteDeleteAsync().ConfigureAwait(false);
    Check(await users.DeleteAsync(existing).ConfigureAwait(false));
}

var id = Guid.CreateVersion7();
Check(await users.CreateAsync(
    new JornadaUser { Id = id, UserName = "e2e" + id.ToString("N"), Email = email, EmailConfirmed = true, DisplayName = "Persona E2E", Status = UserStatus.Active },
    password).ConfigureAwait(false));
db.Memberships.Add(new TenantMembership { UserId = id, TenantId = tenant, Status = MembershipStatus.Active });
await db.SaveChangesAsync().ConfigureAwait(false);
Console.WriteLine("E2E account ready.");
return 0;

static string Required(IConfiguration configuration, string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"{key} is required.");

static void Check(IdentityResult result)
{
    if (!result.Succeeded)
    {
        throw new InvalidOperationException("The E2E account could not be saved: " + string.Join(", ", result.Errors.Select(static error => error.Code)));
    }
}
