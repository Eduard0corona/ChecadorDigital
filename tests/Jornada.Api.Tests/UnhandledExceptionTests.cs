using System.Net;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>SEC-047 / PRV-002: an unhandled exception answers 500 InternalError and neither the response nor the logs carry its message or stack.</summary>
public sealed class UnhandledExceptionTests(TestEndpointsApiFactory factory) : IClassFixture<TestEndpointsApiFactory>
{
    [Fact]
    public async Task SEC_047_UnhandledExceptionAnswers500InternalErrorWithNoExceptionDetails()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/throw", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var problem = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        problem["code"]!.GetValue<string>().ShouldBe("InternalError");
        problem["type"]!.GetValue<string>().ShouldBe("https://errors.jornada.mx/InternalError");
        problem["title"]!.GetValue<string>().ShouldBe("Ocurrió un error inesperado");
        problem["traceId"]!.GetValue<string>().ShouldBe(response.Headers.GetValues("X-Request-Id").Single());
        problem.ContainsKey("errors").ShouldBeFalse();

        body.ShouldNotContain(TestEndpoints.SecretInput);
        body.ShouldNotContain("InvalidOperationException");
        body.ShouldNotContain("could not be processed");
        body.ShouldNotContain(" at ");
        body.ShouldNotContain("Jornada.Api.Tests");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_UnhandledExceptionMessageAndStackNeverReachTheLogsOnlyItsTypeAndTheRequestId()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/throw", TestContext.Current.CancellationToken);
        var requestId = response.Headers.GetValues("X-Request-Id").Single();

        // The fixture is shared by the tests of this class: only the entries of THIS request count.
        var entries = factory.Logs.Entries.ToArray();
        var unhandled = entries
            .Where(e => e.Message.Contains("Unhandled exception of type", StringComparison.Ordinal) && e.Message.Contains(requestId, StringComparison.Ordinal))
            .ToArray();

        unhandled.Length.ShouldBe(1);
        unhandled[0].Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Error);
        unhandled[0].Message.ShouldContain("System.InvalidOperationException");
        unhandled[0].Message.ShouldContain(requestId);
        entries.ShouldAllBe(static e => !e.Message.Contains(TestEndpoints.SecretInput, StringComparison.Ordinal));
        entries.ShouldAllBe(static e => e.ExceptionText == null, "no log entry may carry the exception object: its message and stack can hold personal data");
    }
}
