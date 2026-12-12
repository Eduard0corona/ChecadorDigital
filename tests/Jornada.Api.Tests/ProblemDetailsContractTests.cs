using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Api.Problems;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// Problem Details RFC 9457 as 05 §14.5 and 07 §1.3 require: <c>type</c> from the stable code, es-MX title, <c>traceId</c> equal to
/// <c>X-Request-Id</c>, <c>errors</c> only for validation and never a value the caller sent.
/// </summary>
public sealed class ProblemDetailsContractTests(TestEndpointsApiFactory factory) : IClassFixture<TestEndpointsApiFactory>
{
    public static TheoryData<ErrorType, HttpStatusCode, string, string> Categories => new()
    {
        { ErrorType.Validation, HttpStatusCode.BadRequest, "ValidationFailed", "La solicitud no es válida" },
        { ErrorType.Unauthorized, HttpStatusCode.Unauthorized, "Unauthenticated", "Se requiere autenticación" },
        { ErrorType.Forbidden, HttpStatusCode.Forbidden, "Forbidden", "No tienes permiso para realizar esta acción" },
        { ErrorType.NotFound, HttpStatusCode.NotFound, "NotFound", "El recurso no existe o no está disponible" },
        { ErrorType.Conflict, HttpStatusCode.Conflict, "Conflict", "La operación entra en conflicto con el estado actual" },
        { ErrorType.PreconditionRequired, HttpStatusCode.PreconditionRequired, "PreconditionRequired", "Falta la condición previa que exige la solicitud" },
        { ErrorType.BusinessRule, HttpStatusCode.UnprocessableEntity, "BusinessRuleViolated", "La solicitud no cumple una regla del negocio" },
        { ErrorType.MethodNotAllowed, HttpStatusCode.MethodNotAllowed, "MethodNotAllowed", "El método HTTP no está permitido para este recurso" },
        { ErrorType.RateLimited, HttpStatusCode.TooManyRequests, "RateLimited", "Se excedió el límite de solicitudes; intenta más tarde" },
        { ErrorType.Gone, HttpStatusCode.Gone, "DownloadLinkExpired", "El enlace ya no está vigente" },
        { ErrorType.Failure, HttpStatusCode.InternalServerError, "InternalError", "Ocurrió un error inesperado" },
    };

    [Theory]
    [MemberData(nameof(Categories))]
    public async Task Each_error_type_maps_to_its_status_code_type_and_es_MX_title(ErrorType type, HttpStatusCode status, string code, string title)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/error/{type}", TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        problem["status"]!.GetValue<int>().ShouldBe((int)status);
        problem["code"]!.GetValue<string>().ShouldBe(code);
        problem["type"]!.GetValue<string>().ShouldBe($"https://errors.jornada.mx/{code}");
        problem["title"]!.GetValue<string>().ShouldBe(title);
        problem["instance"]!.GetValue<string>().ShouldBe($"{TestEndpoints.Prefix}/error/{type}");
    }

    [Fact]
    public async Task Trace_id_is_in_every_problem_and_equals_the_X_Request_Id_header()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/error/NotFound", TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        var traceId = problem["traceId"]!.GetValue<string>();
        traceId.ShouldNotBeNullOrWhiteSpace();
        response.Headers.GetValues("X-Request-Id").ShouldBe([traceId]);
    }

    [Fact]
    public async Task Validation_errors_carry_field_messages_and_other_categories_carry_no_errors_member()
    {
        using var client = factory.CreateClient();

        using var validation = await client.GetAsync($"{TestEndpoints.Prefix}/error/Validation", TestContext.Current.CancellationToken);
        var validationProblem = await ReadProblemAsync(validation);
        using var notFound = await client.GetAsync($"{TestEndpoints.Prefix}/error/NotFound", TestContext.Current.CancellationToken);
        var notFoundProblem = await ReadProblemAsync(notFound);

        var errors = validationProblem["errors"]!.AsObject();
        errors.Count.ShouldBe(1);
        errors["email"]!.AsArray().Select(static m => m!.GetValue<string>()).ShouldBe(["El correo no tiene un formato válido."]);
        notFoundProblem.ContainsKey("errors").ShouldBeFalse();
    }

    [Fact]
    public async Task A_module_specific_code_is_kept_as_the_stable_code_and_drives_the_type_uri()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/error/Conflict?code=DpaNotAccepted", TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        problem["code"]!.GetValue<string>().ShouldBe("DpaNotAccepted");
        problem["type"]!.GetValue<string>().ShouldBe("https://errors.jornada.mx/DpaNotAccepted");
    }

    [Fact]
    public async Task Input_values_are_never_echoed_not_even_in_instance()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"{TestEndpoints.Prefix}/error/Validation?email={TestEndpoints.SecretInput}&token=abc123",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        body.ShouldNotContain(TestEndpoints.SecretInput);
        body.ShouldNotContain("abc123");
        body.ShouldNotContain("?");
    }

    [Fact]
    public async Task Result_success_maps_to_the_chosen_response_and_failure_to_problem_details()
    {
        using var client = factory.CreateClient();

        using var ok = await client.GetAsync($"{TestEndpoints.Prefix}/result/ok", TestContext.Current.CancellationToken);
        using var unit = await client.GetAsync($"{TestEndpoints.Prefix}/result/unit", TestContext.Current.CancellationToken);
        using var failure = await client.GetAsync($"{TestEndpoints.Prefix}/result/failure", TestContext.Current.CancellationToken);
        var failureProblem = await ReadProblemAsync(failure);

        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<int>(TestContext.Current.CancellationToken)).ShouldBe(42);
        unit.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        failure.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        failureProblem["code"]!.GetValue<string>().ShouldBe("NotFound");
    }

    [Fact]
    public async Task A_route_that_does_not_exist_is_a_NotFound_problem_in_es_MX()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/no-such-resource/00000000-0000-0000-0000-000000000000", TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        problem["code"]!.GetValue<string>().ShouldBe("NotFound");
        problem["title"]!.GetValue<string>().ShouldBe("El recurso no existe o no está disponible");
        problem["type"]!.GetValue<string>().ShouldBe("https://errors.jornada.mx/NotFound");
        problem["traceId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        problem.ContainsKey("detail").ShouldBeFalse();
    }

    [Fact]
    public async Task The_wrong_HTTP_method_is_a_MethodNotAllowed_problem()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync($"{TestEndpoints.Prefix}/ok", content: null, TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        problem["code"]!.GetValue<string>().ShouldBe("MethodNotAllowed");
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed, "ConcurrencyConflict")]
    [InlineData(HttpStatusCode.PreconditionRequired, "PreconditionRequired")]
    [InlineData(HttpStatusCode.TooManyRequests, "RateLimited")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ServiceUnavailable")]
    [InlineData(HttpStatusCode.Conflict, "Conflict")]
    [InlineData(HttpStatusCode.Gone, "RequestRejected")]
    [InlineData(HttpStatusCode.BadGateway, "InternalError")]
    public async Task A_bare_status_written_by_the_framework_gets_the_code_of_the_catalogue(HttpStatusCode status, string code)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/status/{(int)status}", TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        problem["status"]!.GetValue<int>().ShouldBe((int)status);
        problem["code"]!.GetValue<string>().ShouldBe(code);
        problem["type"]!.GetValue<string>().ShouldBe($"https://errors.jornada.mx/{code}");
        problem["traceId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
    }

    // 07 §1.3: every 4xx/5xx is application/problem+json. The default writer of status code pages refuses an Accept without JSON and falls back to text/plain
    // (no code, no traceId), so the host writes the framework's bare statuses itself, whatever the client accepts.
    [Theory]
    [InlineData("GET", "/api/v1/route-that-does-not-exist", HttpStatusCode.NotFound, "NotFound")]
    [InlineData("POST", TestEndpoints.Prefix + "/ok", HttpStatusCode.MethodNotAllowed, "MethodNotAllowed")]
    [InlineData("GET", TestEndpoints.Prefix + "/status/429", HttpStatusCode.TooManyRequests, "RateLimited")]
    public async Task A_framework_error_is_problem_json_even_when_the_client_accepts_only_html(string method, string path, HttpStatusCode status, string code)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        problem["code"]!.GetValue<string>().ShouldBe(code);
        problem["traceId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task An_unsupported_content_type_is_an_UnsupportedMediaType_problem()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("name=Ana", System.Text.Encoding.UTF8, "text/plain");

        using var response = await client.PostAsync($"{TestEndpoints.Prefix}/echo", content, TestContext.Current.CancellationToken);
        var problem = await ReadProblemAsync(response);

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        problem["code"]!.GetValue<string>().ShouldBe("UnsupportedMediaType");
    }

    [Fact]
    public async Task A_malformed_body_is_a_ValidationFailed_problem_that_does_not_echo_the_payload()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent($"{{\"name\": \"{TestEndpoints.SecretInput}\"", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync($"{TestEndpoints.Prefix}/echo", content, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        JsonNode.Parse(body)!["code"]!.GetValue<string>().ShouldBe("ValidationFailed");
        body.ShouldNotContain(TestEndpoints.SecretInput);
    }

    internal static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonNode.Parse(text)!.AsObject();
    }
}
