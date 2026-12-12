using System.Reflection;
using Jornada.Api.Problems;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The codes of the host are a public contract (05 §14.5): the list is exact, a code is never renamed, and every category of
/// <see cref="ErrorType"/> maps to one of them.
/// </summary>
public sealed class ProblemCatalogTests
{
    // Written out on purpose, not derived from ProblemCodes: changing a code (or adding one without updating this list) must fail here.
    private static readonly string[] ExpectedCodes =
    [
        "ValidationFailed",
        "Unauthenticated",
        "ReauthenticationRequired",
        "Forbidden",
        "NotFound",
        "MethodNotAllowed",
        "Conflict",
        "ConcurrencyConflict",
        "PayloadTooLarge",
        "UnsupportedMediaType",
        "PreconditionRequired",
        "RateLimited",
        "DownloadLinkExpired",
        "RequestRejected",
        "IdempotencyKeyReused",
        "IdempotencyKeyRequired",
        "BusinessRuleViolated",
        "InternalError",
        "ServiceUnavailable",
    ];

    [Fact]
    public void The_catalogue_is_exactly_the_expected_list_of_stable_codes()
    {
        ProblemCodes.All.ShouldBe(ExpectedCodes);
    }

    [Fact]
    public void Codes_are_unique()
    {
        ProblemCodes.All.Distinct(StringComparer.Ordinal).Count().ShouldBe(ProblemCodes.All.Count);
    }

    [Fact]
    public void Every_constant_is_in_the_catalogue_and_every_catalogue_entry_is_a_constant()
    {
        var constants = typeof(ProblemCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!)
            .ToArray();

        constants.ShouldBe(ProblemCodes.All, ignoreOrder: true);
    }

    [Fact]
    public void Every_code_is_a_valid_stable_code_for_Error()
    {
        foreach (var code in ProblemCodes.All)
        {
            // The constructor of Error enforces PascalCase ASCII letters and digits.
            Should.NotThrow(() => Error.Failure(code, "mensaje"), code);
        }
    }

    [Fact]
    public void The_building_block_codes_are_aliased_not_copied()
    {
        ProblemCodes.ValidationFailed.ShouldBe(ErrorCodes.ValidationFailed);
        ProblemCodes.Unauthenticated.ShouldBe(ErrorCodes.Unauthenticated);
        ProblemCodes.Forbidden.ShouldBe(ErrorCodes.Forbidden);
        ProblemCodes.NotFound.ShouldBe(ErrorCodes.NotFound);
        ProblemCodes.ConcurrencyConflict.ShouldBe(ErrorCodes.ConcurrencyConflict);
        ProblemCodes.PreconditionRequired.ShouldBe(ErrorCodes.PreconditionRequired);
    }

    [Theory]
    [InlineData(ErrorType.Validation, 400, "ValidationFailed")]
    [InlineData(ErrorType.Unauthorized, 401, "Unauthenticated")]
    [InlineData(ErrorType.Forbidden, 403, "Forbidden")]
    [InlineData(ErrorType.NotFound, 404, "NotFound")]
    [InlineData(ErrorType.Conflict, 409, "Conflict")]
    [InlineData(ErrorType.PreconditionFailed, 412, "ConcurrencyConflict")]
    [InlineData(ErrorType.PreconditionRequired, 428, "PreconditionRequired")]
    [InlineData(ErrorType.BusinessRule, 422, "BusinessRuleViolated")]
    [InlineData(ErrorType.MethodNotAllowed, 405, "MethodNotAllowed")]
    [InlineData(ErrorType.RateLimited, 429, "RateLimited")]
    [InlineData(ErrorType.Gone, 410, "DownloadLinkExpired")]
    [InlineData(ErrorType.Failure, 500, "InternalError")]
    public void Each_error_type_maps_to_its_status_and_default_code(ErrorType type, int status, string code)
    {
        ProblemMapping.StatusOf(type).ShouldBe(status);
        ProblemMapping.DefaultCodeOf(type).ShouldBe(code);
    }

    [Fact]
    public void Every_error_type_has_a_mapping_whose_code_is_in_the_catalogue()
    {
        foreach (var type in Enum.GetValues<ErrorType>())
        {
            ProblemCodes.All.ShouldContain(ProblemMapping.DefaultCodeOf(type), $"{type} maps to a code outside the catalogue");
            ProblemMapping.StatusOf(type).ShouldBeInRange(400, 599);
        }
    }

    // The statuses of 07 §1.3 that the framework (a rate limiter, an If-Match check, routing) can produce without a body.
    [Theory]
    [InlineData(412, "ConcurrencyConflict")]
    [InlineData(428, "PreconditionRequired")]
    [InlineData(429, "RateLimited")]
    [InlineData(503, "ServiceUnavailable")]
    public void A_bare_status_named_in_the_catalogue_gets_the_code_of_the_catalogue(int status, string code)
    {
        var shape = ProblemMapping.ShapeOfStatus(status);

        shape.Status.ShouldBe(status);
        shape.Code.ShouldBe(code);
    }

    [Fact]
    public void Every_error_status_the_framework_can_produce_maps_to_a_code_in_the_catalogue()
    {
        for (var status = 400; status <= 599; status++)
        {
            var shape = ProblemMapping.ShapeOfStatus(status);

            ProblemCodes.All.ShouldContain(shape.Code, $"status {status} maps to a code outside the catalogue");
            shape.Status.ShouldBe(status);
            shape.Title.ShouldNotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void The_reason_of_an_error_becomes_the_extension_reason_and_an_error_without_one_has_none()
    {
        var refused = ProblemMapping.CreateProblem(Error.Conflict("PunchNotRecorded", "Tu marcaje no se registró.").WithReason("ChannelNotAllowed"));

        refused.Status.ShouldBe(409);
        refused.Detail.ShouldBe("Tu marcaje no se registró.");
        refused.Extensions["code"].ShouldBe("PunchNotRecorded");
        refused.Extensions["reason"].ShouldBe("ChannelNotAllowed");
        ProblemMapping.CreateProblem(Error.Conflict("PunchNotRecorded", "m")).Extensions.ShouldNotContainKey("reason");
    }

    [Fact]
    public void The_id_an_error_left_recorded_becomes_the_extension_of_its_name_and_an_error_without_one_has_none()
    {
        var attempt = Guid.CreateVersion7();
        var recorded = ProblemMapping.CreateProblem(
            Error.Conflict("PunchNotRecorded", "Tu marcaje no se registró.").WithReason("InactiveEmployment").WithReference("attemptId", attempt));

        recorded.Status.ShouldBe(409);
        recorded.Extensions["code"].ShouldBe("PunchNotRecorded");
        recorded.Extensions["reason"].ShouldBe("InactiveEmployment");
        recorded.Extensions["attemptId"].ShouldBe(attempt.ToString("D"), "07 §4: PunchNotRecordedProblem");
        ProblemMapping.CreateProblem(Error.Conflict("PunchNotRecorded", "m").WithReason("InactiveEmployment")).Extensions.ShouldNotContainKey("attemptId");
    }

    [Fact]
    public void The_type_uri_is_the_errors_domain_plus_the_code()
    {
        ProblemMapping.TypeUri("DpaNotAccepted").ShouldBe("https://errors.jornada.mx/DpaNotAccepted");
    }
}
