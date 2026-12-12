using System.Net;
using System.Security.Claims;
using Jornada.Api.Auth;
using Jornada.Application.Auditing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The actor of the audit log in the API (<see cref="HttpAuditActorAccessor"/>, BLK-F1-003 parts 3c-2b and 3c-3a): the person of the token or session
/// with the role of the permission, the IP of the connection and the user agent, and never the system: an audited action without an authenticated person fails.
/// </summary>
public sealed class HttpAuditActorAccessorTests
{
    private static readonly Guid Person = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e01");

    [Fact]
    public void The_actor_is_the_person_of_the_token_with_the_network_of_the_request()
    {
        var context = Request(Authenticated(Person.ToString()));
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");
        context.Request.Headers.UserAgent = "Jornada/1.0 (iOS)";

        var actor = Accessor(context).Current;

        actor.ShouldBe(new AuditActorContext("User", Person, null, null, IPAddress.Parse("203.0.113.7"), "Jornada/1.0 (iOS)"));
        actor.ToString().ShouldBe("AuditActorContext { Kind = User }", "never the person or the network in a log");
    }

    [Fact]
    public void The_role_of_the_actor_is_the_one_the_permission_of_the_endpoint_was_granted_with()
    {
        var context = Request(Authenticated(Person.ToString()));
        context.Features.Set(new AuthorizingRole(Jornada.SharedKernel.Authorization.Roles.HrGeneralist));

        Accessor(context).Current.Role.ShouldBe("HrGeneralist");
    }

    [Fact]
    public void Without_a_user_agent_or_a_connection_address_the_actor_has_none()
    {
        var actor = Accessor(Request(Authenticated(Person.ToString()))).Current;

        actor.IpAddress.ShouldBeNull();
        actor.UserAgent.ShouldBeNull();
        actor.UserId.ShouldBe(Person);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void A_principal_without_a_person_is_refused(string? subject) =>
        Should.Throw<InvalidOperationException>(() => Accessor(Request(Authenticated(subject))).Current).Message.ShouldContain("authenticated person");

    [Fact]
    public void An_anonymous_request_or_none_is_refused_instead_of_naming_the_system()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Person.ToString())]));
        Should.Throw<InvalidOperationException>(() => Accessor(Request(anonymous)).Current);
        Should.Throw<InvalidOperationException>(() => new HttpAuditActorAccessor(new HttpContextAccessor()).Current).Message.ShouldContain("request");
    }

    [Fact]
    public void The_registration_gives_the_accessor_of_the_request()
    {
        var services = new ServiceCollection();
        services.AddJornadaAuditActor();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuditActorAccessor>().ShouldBeOfType<HttpAuditActorAccessor>();
    }

    private static HttpAuditActorAccessor Accessor(HttpContext context) => new(new HttpContextAccessor { HttpContext = context });

    private static DefaultHttpContext Request(ClaimsPrincipal user) => new() { User = user };

    private static ClaimsPrincipal Authenticated(string? subject) =>
        new(new ClaimsIdentity(subject is null ? [] : [new Claim("sub", subject)], authenticationType: "Bearer"));
}
