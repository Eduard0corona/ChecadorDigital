using Jornada.Api.Problems;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Jornada.Api.OpenApi;

/// <summary>
/// Final shape of the <c>v1</c> document (05 §14.1, 07 §1.2): metadata, the Problem Details contract of 07 §1.3, no servers and a
/// stable order. The generated file is versioned, so nothing in it may depend on the machine, the host name or the order in which the
/// endpoints happened to be discovered.
/// </summary>
internal sealed class JornadaOpenApiTransformer : IOpenApiDocumentTransformer
{
    internal const string ProblemDetailsSchemaName = "ProblemDetails";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Info = new OpenApiInfo
        {
            Title = "Jornada API",
            Version = "1.0.0",
            Description = "API REST de Jornada, registro electrónico de jornada. Versionada por ruta (/api/v1); los errores usan Problem Details (RFC 9457) con códigos estables.",
        };

        // The document is generated without a request, but a live request (MapOpenApi in Development) adds the host it was called
        // on. A real host name must never reach the versioned file, and clients choose their own base address.
        document.Servers = [];

        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);

        // Replaces the schema the framework generates for ProducesProblem: the contract of 07 §1.3 (with code and traceId) wins.
        document.Components.Schemas[ProblemDetailsSchemaName] = CreateProblemDetailsSchema();

        SortForStability(document);
        return Task.CompletedTask;
    }

    private static OpenApiSchema CreateProblemDetailsSchema() => new()
    {
        Type = JsonSchemaType.Object,
        Description = "Error RFC 9457. El campo code es el contrato estable: los clientes deciden por code, nunca por el texto.",
        AdditionalPropertiesAllowed = true,
        Required = new HashSet<string>(StringComparer.Ordinal) { "type", "title", "status", "code", "traceId" },
        Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
        {
            ["type"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "uri",
                Description = "https://errors.jornada.mx/{code}.",
            },
            ["title"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Resumen genérico en es-MX." },
            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = "400", Maximum = "599" },
            ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Description = "Explicación en es-MX, sin valores de entrada ni datos personales." },
            ["instance"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Description = "Ruta de la solicitud, sin query string." },
            ["code"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Código estable del catálogo (por ejemplo " + ProblemCodes.ValidationFailed + ")." },
            ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Identificador de la solicitud (el mismo de la cabecera X-Request-Id), para soporte." },
            ["errors"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object | JsonSchemaType.Null,
                Description = "Solo en validación: mensajes por campo, sin los valores recibidos.",
                AdditionalProperties = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema { Type = JsonSchemaType.String },
                },
            },
        },
    };

    // Ordinal order for paths, schemas and tags: moving a module registration or an endpoint declaration must not reshuffle the
    // versioned file.
    private static void SortForStability(OpenApiDocument document)
    {
        if (document.Paths is { Count: > 0 } paths)
        {
            var sorted = new OpenApiPaths();
            foreach (var (path, item) in paths.OrderBy(static p => p.Key, StringComparer.Ordinal))
            {
                sorted.Add(path, item);
            }

            document.Paths = sorted;
        }

        var schemas = document.Components!.Schemas!;
        document.Components.Schemas = schemas
            .OrderBy(static s => s.Key, StringComparer.Ordinal)
            .ToDictionary(static s => s.Key, static s => s.Value, StringComparer.Ordinal);

        if (document.Tags is { Count: > 0 } tags)
        {
            document.Tags = new SortedSet<OpenApiTag>(tags, Comparer<OpenApiTag>.Create(static (a, b) => string.CompareOrdinal(a.Name, b.Name)));
        }
    }
}
