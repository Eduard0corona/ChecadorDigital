using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>/health and /alive of the shared defaults (BLK-F0-003, 05 §16): a real host with no external dependencies.</summary>
public sealed class HealthEndpointsTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Health_and_alive_answer_200_healthy_in_every_environment(string environment)
    {
        // Production needs a pseudonymization key (fail-closed); the endpoints must still be mapped there.
        var settings = TestApp.KeySettings(TestApp.NewKey(), keyId: 1);
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder(environment, settings));
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        foreach (var path in new[] { "/health", "/alive" })
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy", path);
        }
    }

    [Fact]
    public async Task Unhealthy_dependency_fails_health_with_503_and_no_details_while_alive_stays_200()
    {
        const string secretDetail = "Server=tcp:db.internal;Password=do-not-leak";
        var builder = TestApp.CreateBuilder();
        builder.Services.AddHealthChecks().AddCheck(
            "database",
            () => HealthCheckResult.Unhealthy(secretDetail, new InvalidOperationException(secretDetail)));
        await using var app = await TestApp.StartAsync(builder);
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        health.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var body = await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldBe("Unhealthy");
        body.ShouldNotContain("database");
        body.ShouldNotContain(secretDetail);

        // Liveness only runs the checks tagged "live": a failing dependency must not make the platform restart the process.
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await alive.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Healthy");
    }

    [Theory]
    [InlineData("POST", "/health")]
    [InlineData("OPTIONS", "/health")]
    [InlineData("PUT", "/health")]
    [InlineData("DELETE", "/health")]
    [InlineData("POST", "/alive")]
    [InlineData("OPTIONS", "/alive")]
    [InlineData("PATCH", "/alive")]
    public async Task Probes_answer_only_get_and_head_and_any_other_method_runs_no_health_check(string method, string path)
    {
        // Review finding 6.6: POST and OPTIONS used to answer like GET (200) and run every health check, so any caller could make
        // the host do work. The check below counts its runs: the GET control proves it does run, and no other method may add one.
        var runs = 0;
        var builder = TestApp.CreateBuilder();
        builder.Services.AddHealthChecks().AddCheck(
            "counting",
            () =>
            {
                Interlocked.Increment(ref runs);
                return HealthCheckResult.Healthy();
            },
            tags: [ServiceDefaultsExtensions.LiveTag]);
        await using var app = await TestApp.StartAsync(builder);
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using (var control = await client.GetAsync(path, TestContext.Current.CancellationToken))
        {
            control.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        runs.ShouldBe(1, "control: GET runs the check");

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound);
        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
        runs.ShouldBe(1, $"{method} {path} must not run any health check");
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Probes_still_answer_head_for_availability_tests(string path)
    {
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder());
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var request = new HttpRequestMessage(HttpMethod.Head, path);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Alive_runs_the_checks_tagged_live_and_the_default_self_check_is_one_of_them()
    {
        var builder = TestApp.CreateBuilder();
        builder.Services.AddHealthChecks().AddCheck(
            "process-state",
            () => HealthCheckResult.Unhealthy("stuck"),
            tags: [ServiceDefaultsExtensions.LiveTag]);
        await using var app = await TestApp.StartAsync(builder);
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        // A failing liveness check must be visible on /alive (the platform restarts the process on it) ...
        alive.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await alive.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("Unhealthy");

        // ... and the check that every host gets by default is one of the liveness checks.
        var registrations = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        registrations.Single(registration => registration.Name == "self").Tags.ShouldContain(ServiceDefaultsExtensions.LiveTag);
    }

    [Fact]
    public async Task Probes_do_not_require_authentication_even_with_a_fallback_authorization_policy()
    {
        var builder = TestApp.CreateBuilder();
        builder.Services.AddAuthentication("Test").AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, DenyAllHandler>("Test", _ => { });
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapDefaultEndpoints();
        app.MapGet("/private", () => "secret");
        await using (app)
        {
            await app.StartAsync(TestContext.Current.CancellationToken);
            using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

            using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
            using var privateEndpoint = await client.GetAsync("/private", TestContext.Current.CancellationToken);

            health.StatusCode.ShouldBe(HttpStatusCode.OK);
            privateEndpoint.StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // control: the fallback policy is really in force
        }
    }
}
