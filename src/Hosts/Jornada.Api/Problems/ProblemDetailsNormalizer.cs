using Jornada.Api.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Problems;

/// <summary>
/// Final step for every Problem Details the host writes, whoever built it: an <see cref="Jornada.SharedKernel.Error"/> mapped by
/// this host, or a response produced by the framework (status code pages, routing, built-in validation). It guarantees the contract
/// of 07 §1.3: <c>type</c> from the code, es-MX <c>title</c>, stable <c>code</c>, <c>traceId</c> and the <c>X-Request-Id</c> header.
/// </summary>
internal static class ProblemDetailsNormalizer
{
    internal const string CodeKey = "code";
    internal const string TraceIdKey = "traceId";

    internal static void Normalize(HttpContext context, ProblemDetails problem)
    {
        var status = problem.Status ?? context.Response.StatusCode;
        problem.Status = status;

        if (problem.Extensions.TryGetValue(CodeKey, out var existing) && existing is string code)
        {
            // Built by ProblemMapping from an Error: title, detail and code are already ours.
        }
        else
        {
            // Produced by the framework: its title is an English reason phrase and its detail can carry internals, so both are
            // replaced by the generic shape of the status. Only the per-field errors of built-in validation are kept.
            var shape = ProblemMapping.ShapeOfStatus(status);
            code = shape.Code;
            problem.Extensions[CodeKey] = code;
            problem.Title = shape.Title;
            problem.Detail = null;
        }

        problem.Type = ProblemMapping.TypeUri(code);

        // Path only, never the query string: it can hold search terms or tokens.
        problem.Instance ??= context.Request.Path.Value;

        problem.Extensions[TraceIdKey] = RequestIds.Of(context);
        RequestIds.Stamp(context);
    }
}
