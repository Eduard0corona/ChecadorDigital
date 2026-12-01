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
/// <param name="Ids">The ids it takes, in its path, its query or its body at any depth (07 §2.4: "IDs en ruta o cuerpo").</param>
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
    /// The ids of the body that <paramref name="body"/> does not carry with the values of <paramref name="ids"/>: every value at the path of each id (all
    /// the elements of a list) must be the one given, and there must be at least one.
    /// </summary>
    public IEnumerable<string> MissingBodyIds(JsonNode? body, IReadOnlyDictionary<string, string> ids) =>
        Ids.Where(static id => id.Location == ApiIdLocation.Body)
            .Where(id =>
            {
                var values = ValuesAt(body, id.Name.Split('.')).ToList();
                return values.Count == 0 || !ids.TryGetValue(id.Name, out var expected) || values.Exists(value => value != expected);
            })
            .Select(static id => id.Name);

    /// <summary>
    /// Whether a value named <paramref name="name"/> with <paramref name="schema"/> is one id: a UUID (<c>format: uuid</c>), or a scalar whose name says
    /// it is one (<c>id</c>, <c>…Id</c>, or an element of a list <c>…Ids</c>), which is how the contract publishes a strongly typed id or a tenant.
    /// </summary>
    private static bool IsScalarId(string? name, JsonNode? schema, bool namedAsId)
    {
        if ((string?)schema?["format"] == "uuid")
        {
            return true;
        }

        var types = Types(schema).Where(static type => type != "null").ToList();
        var scalar = types.Count == 0 ? schema?["properties"] is null && schema?["items"] is null : types.TrueForAll(static type => type is "string" or "integer");
        return scalar && (namedAsId || (name is not null && (name == "id" || IdName().IsMatch(name))));
    }

    private static IEnumerable<string> Types(JsonNode? schema) => schema?["type"] switch
    {
        JsonValue single => [(string)single!],
        JsonArray many => many.Select(static type => (string)type!),
        _ => [],
    };

    /// <summary>Follows a local <c>$ref</c> (<c>#/components/schemas/…</c>, <c>#/components/parameters/…</c>); a node without one is itself.</summary>
    private static JsonNode? Resolve(JsonObject document, JsonNode? node, out string? reference)
    {
        reference = (string?)node?["$ref"];
        if (reference is null)
        {
            return node;
        }

        JsonNode? target = document;
        foreach (var segment in reference.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            target = target?[segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)];
        }

        return target;
    }

    private static IEnumerable<string> ValuesAt(JsonNode? node, IEnumerable<string> segments)
    {
        IEnumerable<JsonNode?> current = [node];
        foreach (var segment in segments)
        {
            var list = segment.EndsWith("[]", StringComparison.Ordinal);
            var name = list ? segment[..^2] : segment;
            current = current.Select(item => item?[name]);
            if (list)
            {
                current = current.SelectMany(static item => item as JsonArray ?? []);
            }
        }

        return current.OfType<JsonValue>().Select(static value => value.ToString());
    }

    private string Value(IReadOnlyDictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) ? value : throw new InvalidOperationException($"{Id}: no value for the id {name}.");

    private static ApiOperation From(JsonObject document, string path, string method, JsonObject operation)
    {
        var security = operation["security"] as JsonArray ?? [];
        var schemes = security.OfType<JsonObject>().SelectMany(static requirement => requirement.Select(static scheme => scheme.Key)).ToHashSet(StringComparer.Ordinal);
        var declared = (operation["parameters"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var parameters = declared.Select(parameter => Resolve(document, parameter, out _)).OfType<JsonObject>().ToList();
        return new ApiOperation(
            (string?)operation["operationId"] ?? string.Empty,
            method.ToUpperInvariant(),
            path,
            Anonymous: security.Count == 0,
            Bearer: schemes.Contains("bearerAuth"),
            Cookie: schemes.Contains("bffCookie"),
            Csrf: declared.Exists(static parameter => ((string?)parameter["$ref"])?.EndsWith("/Csrf", StringComparison.Ordinal) == true)
                || parameters.Exists(static parameter => (string?)parameter["in"] == "header" && string.Equals((string?)parameter["name"], "X-CSRF", StringComparison.OrdinalIgnoreCase)),
            Permission: (string?)operation["x-permission"],
            Roles: [.. (operation["x-roles"] as JsonArray ?? []).Select(static role => (string)role!)],
            Ids: [.. ParameterIds(document, parameters), .. BodyIds(document, operation)]);
    }

    /// <summary>
    /// The ids of the path and the query (declared inline or by <c>$ref</c>, with their schema inline or by <c>$ref</c>): one id, or a list of them in
    /// the query (<c>employeeIds</c>).
    /// </summary>
    private static IEnumerable<ApiId> ParameterIds(JsonObject document, List<JsonObject> parameters) =>
        parameters
            .Where(static parameter => (string?)parameter["in"] is "path" or "query")
            .Where(parameter =>
            {
                var name = (string)parameter["name"]!;
                var schema = Resolve(document, parameter["schema"], out _);
                return IsScalarId(name, schema, namedAsId: false) || IsScalarId(name, Resolve(document, schema?["items"], out _), namedAsId: IdsName().IsMatch(name));
            })
            .Select(static parameter => new ApiId((string?)parameter["in"] == "path" ? ApiIdLocation.Path : ApiIdLocation.Query, (string)parameter["name"]!));

    /// <summary>
    /// The ids of the JSON body at any depth, named by their path (<c>employeeId</c>, <c>target.employeeId</c>, <c>entries[].punchId</c>,
    /// <c>workSiteIds[]</c>), through <c>$ref</c>, <c>allOf</c>, <c>oneOf</c> and <c>anyOf</c>; a schema that refers to itself is walked once.
    /// </summary>
    private static IEnumerable<ApiId> BodyIds(JsonObject document, JsonObject operation) =>
        Walk(document, operation["requestBody"]?["content"]?["application/json"]?["schema"], path: string.Empty, name: null, namedAsId: false, [])
            .Distinct(StringComparer.Ordinal)
            .Select(static path => new ApiId(ApiIdLocation.Body, path));

    private static IEnumerable<string> Walk(JsonObject document, JsonNode? schema, string path, string? name, bool namedAsId, HashSet<string> visiting)
    {
        schema = Resolve(document, schema, out var reference);
        if (schema is null || (reference is not null && !visiting.Add(reference)))
        {
            yield break;
        }

        foreach (var composition in new[] { "allOf", "oneOf", "anyOf" })
        {
            foreach (var part in schema[composition] as JsonArray ?? [])
            {
                foreach (var found in Walk(document, part, path, name, namedAsId, visiting))
                {
                    yield return found;
                }
            }
        }

        if (path.Length > 0 && IsScalarId(name, schema, namedAsId))
        {
            yield return path;
        }

        if (schema["items"] is { } items)
        {
            foreach (var found in Walk(document, items, path + "[]", name, namedAsId: name is not null && IdsName().IsMatch(name), visiting))
            {
                yield return found;
            }
        }

        foreach (var property in schema["properties"] as JsonObject ?? [])
        {
            foreach (var found in Walk(document, property.Value, path.Length == 0 ? property.Key : path + "." + property.Key, property.Key, namedAsId: false, visiting))
            {
                yield return found;
            }
        }

        if (reference is not null)
        {
            visiting.Remove(reference);
        }
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterPattern();

    [GeneratedRegex("[a-z]Id$", RegexOptions.CultureInvariant)]
    private static partial Regex IdName();

    [GeneratedRegex("^ids$|[a-z]Ids$", RegexOptions.CultureInvariant)]
    private static partial Regex IdsName();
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
