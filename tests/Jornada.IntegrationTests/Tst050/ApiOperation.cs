using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// An operation of the OpenAPI document, as the suites of TST-050 read it (07 §7, ADR-017: the suite is generated from <c>x-roles</c>): how it is called,
/// what credentials it accepts, its permission and roles, and the ids it takes.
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
/// <param name="Ids">The ids it takes, in its path, its query or its body (07 §2.4: "IDs en ruta o cuerpo").</param>
internal sealed partial record ApiOperation(
    string Id, string Method, string Path, bool Anonymous, bool Bearer, bool Cookie, bool Csrf, string? Permission, IReadOnlyList<string> Roles, IReadOnlyList<ApiId> Ids)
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
        .. document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(operation => From(document, path.Key, operation.Key, operation.Value!.AsObject()))),
    ];

    /// <summary>The path with the values of its parameters, and the ids of its query.</summary>
    public string PathWith(IReadOnlyDictionary<string, string> values)
    {
        var path = ParameterPattern().Replace(Path, match => Uri.EscapeDataString(Value(values, match.Groups[1].Value)));
        var query = Ids.Where(static id => id.Location == ApiIdLocation.Query).Select(id => id.Name + "=" + Uri.EscapeDataString(Value(values, id.Name))).ToList();
        return query.Count == 0 ? path : path + "?" + string.Join('&', query);
    }

    /// <summary>
    /// Whether a parameter or a property is an id: a UUID (<c>format: uuid</c>, a <c>Guid</c>) or a string named <c>…Id</c> (a strongly typed id or a
    /// tenant, which the contract publishes as a plain string).
    /// </summary>
    private static bool IsId(string name, JsonNode? schema) =>
        (string?)schema?["format"] == "uuid" || (IdName().IsMatch(name) && Types(schema).Contains("string"));

    private static IEnumerable<string> Types(JsonNode? schema) => schema?["type"] switch
    {
        JsonValue single => [(string)single!],
        JsonArray many => many.Select(static type => (string)type!),
        _ => [],
    };

    private string Value(IReadOnlyDictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) ? value : throw new InvalidOperationException($"{Id}: no value for the id {name}.");

    private static ApiOperation From(JsonObject document, string path, string method, JsonObject operation)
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
            Ids: [.. ParameterIds(parameters), .. BodyIds(document, operation)]);
    }

    private static IEnumerable<ApiId> ParameterIds(List<JsonObject> parameters) =>
        parameters
            .Where(static parameter => (string?)parameter["in"] is "path" or "query" && IsId((string)parameter["name"]!, parameter["schema"]))
            .Select(static parameter => new ApiId((string?)parameter["in"] == "path" ? ApiIdLocation.Path : ApiIdLocation.Query, (string)parameter["name"]!));

    /// <summary>The ids among the properties of the JSON body (the first level: what a request names).</summary>
    private static IEnumerable<ApiId> BodyIds(JsonObject document, JsonObject operation)
    {
        var schema = operation["requestBody"]?["content"]?["application/json"]?["schema"];
        if ((string?)schema?["$ref"] is { } reference)
        {
            schema = document["components"]!["schemas"]![reference[(reference.LastIndexOf('/') + 1)..]];
        }

        return (schema?["properties"] as JsonObject ?? [])
            .Where(static property => IsId(property.Key, property.Value))
            .Select(static property => new ApiId(ApiIdLocation.Body, property.Key));
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterPattern();

    [GeneratedRegex("[a-z]Id$", RegexOptions.CultureInvariant)]
    private static partial Regex IdName();
}

/// <summary>Where an operation takes an id.</summary>
internal enum ApiIdLocation
{
    Path,
    Query,
    Body,
}

/// <summary>An id an operation takes.</summary>
internal sealed record ApiId(ApiIdLocation Location, string Name);
