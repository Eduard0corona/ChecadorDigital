using Jornada.Application.Auditing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenIddict.Abstractions;

namespace Jornada.Api.Auth;

/// <summary>
/// The actor of the audit log in the API (BLK-F1-003 part 3c-2b): the person of the validated token or session (its <c>sub</c>, the global pseudonymous id),
/// with the IP of the connection and the user agent of the request. An audited action without an authenticated person fails instead of naming the system:
/// the API never acts on its own.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-003 note, §6): the role is null until the first audited commands (part 3c-3) say which of the roles of the person authorized the
/// action; 06 allows it (<c>ActorRole</c> vc(32)?).
/// </para>
/// <para>
/// The IP is that of the connection. Behind the Application Gateway it becomes the IP of the client once the forwarded headers trust only its subnet
/// (05 §7.6, SEC-020, BLK-F1-007); until then no host is deployed behind it.
/// </para>
/// </remarks>
internal sealed class HttpAuditActorAccessor(IHttpContextAccessor httpContextAccessor) : IAuditActorAccessor
{
    public AuditActorContext Current
    {
        get
        {
            var context = httpContextAccessor.HttpContext
                ?? throw new InvalidOperationException("The audit log of the API records the actions of a request, and there is none in progress.");
            var user = context.User;
            if (user.Identity?.IsAuthenticated != true
                || !Guid.TryParse(user.FindFirst(OpenIddictConstants.Claims.Subject)?.Value, out var person)
                || person == Guid.Empty)
            {
                throw new InvalidOperationException("An audited action of the API is done by an authenticated person, and the request has none.");
            }

            var userAgent = context.Request.Headers.UserAgent.ToString();
            return new AuditActorContext(
                Kind: "User",
                UserId: person,
                Role: null,
                SupportGrantId: null,
                IpAddress: context.Connection.RemoteIpAddress,
                UserAgent: userAgent.Length == 0 ? null : userAgent);
        }
    }
}

/// <summary>Registration of the actor of the audit log of the API.</summary>
internal static class AuditActorSetup
{
    /// <summary>Registers <see cref="HttpAuditActorAccessor"/> as the <see cref="IAuditActorAccessor"/> of the API (the audit log refuses to record without one).</summary>
    public static IServiceCollection AddJornadaAuditActor(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IAuditActorAccessor, HttpAuditActorAccessor>();
        return services;
    }
}
