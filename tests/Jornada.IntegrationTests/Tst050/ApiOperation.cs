using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// An operation of the OpenAPI document, as the suites of TST-050 read it (07 §7, ADR-017: the suite is generated from <c>x-roles</c>): how it is called,
/// what credentials it accepts, its permission and roles, and the ids in its path.
/// </summary>
/// <param name="Id">The <c>operationId</c> (empty when the operation has none, which the coverage rejects).</param>
/// <param name="Method">The HTTP method, upper case.</param>
/// <param name="Path">The path template, such as <c>/api/v1/examples/records/{recordId}</c>.</param>
/// <param name="Anonymous">Whether it requires no caller (no <c>security</c>).</param>
/// <param name="Bearer">Whether it accepts the access token (<c>bearerAuth</c>).</param>
/// <param name="Cookie">Whether it accepts the session of the BFF (<c>bffCookie</c>).</param>
/// <param name="Csrf">Whether it declares the header <c>X-CSRF</c>.</param>
/// <param name="Permission">The <c>x-permission</c>, if any.</param>
/// <param name="Roles">The <c>x-roles</c>: the abbreviations of 07 §2.3 that may call it.</param>
/// <param name="PathIds">The parameters of the path that are ids (<c>format: uuid</c>).</param>
internal sealed partial record ApiOperation(
    string Id, string Method, string Path, bool Anonymous, bool Bearer, bool Cookie, bool Csrf, string? Permission, IReadOnlyList<string> Roles, IReadOnlyList<string> PathIds)
{
    /// <summary>The operations of the document the host serves (<c>/openapi/v1.json</c>), in the order of the document.</summary>
    public static async Task<IReadOnlyList<ApiOperation>> ReadAsync(HttpClient client)
    {
        var document = (await client.GetFromJsonAsync<JsonObject>("/openapi/v1.json", TestContext.Current.CancellationToken))!;
        return Parse(document);
    }

    /// <summary>The operations of a document.</summary>
    public static IReadOnlyList<ApiOperation> Parse(JsonObject document) =>
    [
        .. document["paths"]!.AsObject().SelectMany(static path => path.Value!.AsObject().Select(operation => From(path.Key, operation.Key, operation.Value!.AsObject()))),
    ];

    /// <summary>The path with the values of its parameters.</summary>
    public string PathWith(IReadOnlyDictionary<string, string> values) =>
        ParameterPattern().Replace(Path, match => Uri.EscapeDataString(values.TryGetValue(match.Groups[1].Value, out var value)
            ? value
            : throw new InvalidOperationException($"{Id}: no value for {{{match.Groups[1].Value}}}.")));

    private static ApiOperation From(string path, string method, JsonObject operation)
    {
        var security = operation["security"] as JsonArray ?? [];
        var schemes = security.OfType<JsonObject>().SelectMany(static requirement => requirement.Select(static scheme => scheme.Key)).ToHashSet(StringComparer.Ordinal);
        var parameters = (operation["parameters"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        return new ApiOperation(
            (string?)operation["operationId"] ?? string.Empty,
            method.ToUpperInvariant(),
            path,
            Anonymous: security.Count == 0,
            Bearer: schemes.Contains("bearerAuth"),
            Cookie: schemes.Contains("bffCookie"),
            Csrf: parameters.Exists(static parameter => ((string?)parameter["$ref"])?.EndsWith("/Csrf", StringComparison.Ordinal) == true),
            Permission: (string?)operation["x-permission"],
            Roles: [.. (operation["x-roles"] as JsonArray ?? []).Select(static role => (string)role!)],
            PathIds:
            [
                .. parameters
                    .Where(static parameter => (string?)parameter["in"] == "path" && (string?)parameter["schema"]?["format"] == "uuid")
                    .Select(static parameter => (string)parameter["name"]!),
            ]);
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterPattern();
}
