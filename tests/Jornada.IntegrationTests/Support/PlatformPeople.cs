using System.Collections.Concurrent;
using Jornada.Application.Authorization;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The people who hold a role of the platform in these tests. The realm of the platform (RF-PLT-006) arrives with BLK-F3-007 and a tenant never assigns
/// PLA or SUP, so the API of these tests adds those roles to chosen people over the real loading of <c>org.RoleAssignment</c> (the regulatory catalogue
/// of BLK-F1-001 and the tenants of BLK-F1-002 part 2f).
/// </summary>
internal sealed class PlatformPeople
{
    private readonly ConcurrentDictionary<Guid, Role> _roles = new();

    /// <summary>
    /// Starts Jornada.Api over the database of <paramref name="identity"/>, with the roles of the platform of these people on top of the real ones and,
    /// when given, the services a test replaces.
    /// </summary>
    public Task<ApiServer> StartApiAsync(IdentityServer identity, Action<IServiceCollection>? configure = null) => ApiServer.StartAsync(identity, services =>
    {
        var real = services.Last(static descriptor => descriptor.ServiceType == typeof(IAssignedRoles)).ImplementationType
            ?? throw new InvalidOperationException("The roles are loaded by a type of the Organization module.");
        services.AddScoped<IAssignedRoles>(provider => new PlatformRoles((IAssignedRoles)ActivatorUtilities.CreateInstance(provider, real), this));
        configure?.Invoke(services);
    });

    /// <summary>A new person with a role of the platform, a member of tenant A (a session always has one tenant), and a client of the API with their token.</summary>
    public async Task<(Guid User, HttpClient Client)> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        _roles[user] = role;
        return (user, api.CreateClient(await TokenAsync(identity, user)));
    }

    /// <summary>An access token of the mobile client for the person in tenant A.</summary>
    public static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(
            browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TestDatabase.TenantA.Value.ToString() });
        return tokens.AccessToken!;
    }

    /// <summary>The real roles of the person in the tenant, plus the role of the platform the test gave them.</summary>
    private sealed class PlatformRoles(IAssignedRoles real, PlatformPeople platform) : IAssignedRoles
    {
        public async ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken)
        {
            var roles = await real.GetAsync(user, cancellationToken).ConfigureAwait(false);
            return platform._roles.TryGetValue(user.Value, out var role) ? [.. roles, new AssignedRole(role, AssignmentScope.Tenant, null)] : roles;
        }
    }
}
