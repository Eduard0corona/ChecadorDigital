using Jornada.Infrastructure;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The account of the E2E tests (BLK-F0-006, part 3c), in a development database: removed if it exists, then created with its password and an active
// membership in the tenant, and without a second factor, so the test enrols one (SEC-024). It holds the role of worker in that tenant (org.RoleAssignment,
// scope Self), so it may record a punch (BLK-F0-012). Configuration: ConnectionStrings:Sql, E2E:Email, E2E:Password and E2E:Tenant (environment variables
// E2E__Email and so on). Nothing it receives is written to the output.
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
var connectionString = Required(configuration, "ConnectionStrings:Sql");
if (await users.FindByEmailAsync(email).ConfigureAwait(false) is { } existing)
{
    // Its roles in the tenant (org.RoleAssignment is mutable), the memberships (their key to the account is Restrict), then the account with its tokens,
    // factor and passkeys. Its punches stay: time.Punch is append-only, and a new account never sees them (another worker).
    await ExecuteInTenantAsync(connectionString, tenant, "DELETE FROM org.RoleAssignment WHERE UserId = @user;", existing.Id).ConfigureAwait(false);
    await db.Memberships.Where(membership => membership.UserId == existing.Id).ExecuteDeleteAsync().ConfigureAwait(false);
    Check(await users.DeleteAsync(existing).ConfigureAwait(false));
}

var id = Guid.CreateVersion7();
Check(await users.CreateAsync(
    new JornadaUser { Id = id, UserName = "e2e" + id.ToString("N"), Email = email, EmailConfirmed = true, DisplayName = "Persona E2E", Status = UserStatus.Active },
    password).ConfigureAwait(false));
db.Memberships.Add(new TenantMembership { UserId = id, TenantId = tenant, Status = MembershipStatus.Active });
await db.SaveChangesAsync().ConfigureAwait(false);

// The role of worker with scope Self (06 ENT-RoleAssignment), valid from 2000-01-01 without end: Punch.Record and Punch.ViewOwn (PermissionMatrix).
await ExecuteInTenantAsync(connectionString, tenant, """
    INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
    VALUES (NEWID(), @tenant, @user, 'Employee', 'Self', NULL, '2000-01-01', NULL, @user, SYSUTCDATETIME());
    """, id).ConfigureAwait(false);
Console.WriteLine("E2E account ready.");
return 0;

// Plain SQL in the tenant (row-level security, 06 §4.1): the context of org.RoleAssignment is internal to the Organization module.
static async Task ExecuteInTenantAsync(string connectionString, Guid tenant, string sql, Guid user)
{
    await using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync().ConfigureAwait(false);
    await using var command = connection.CreateCommand();
    command.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1; " + sql;
    command.Parameters.AddWithValue("@tenant", tenant);
    command.Parameters.AddWithValue("@user", user);
    await command.ExecuteNonQueryAsync().ConfigureAwait(false);
}

static string Required(IConfiguration configuration, string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"{key} is required.");

static void Check(IdentityResult result)
{
    if (!result.Succeeded)
    {
        throw new InvalidOperationException("The E2E account could not be saved: " + string.Join(", ", result.Errors.Select(static error => error.Code)));
    }
}
