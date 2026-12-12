using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jornada.Api.Idempotency;

/// <summary>
/// The hash that compares two requests under the same <c>Idempotency-Key</c> (07 §1.4: "el hash canónico del cuerpo"): SHA-256 of the method, the path and the
/// body. A JSON body is canonicalized first (object members sorted by name, no whitespace), so the same content with another order or spacing is the same
/// request; any other body is hashed as it came.
/// </summary>
internal static class CanonicalRequestHash
{
    public static async Task<byte[]> ComputeAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, cancellationToken).ConfigureAwait(false);
        request.Body.Position = 0;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        // SUPUESTO: the method and the path take part, so a key reused on another endpoint with the same body is a mismatch, not a replay.
        hash.AppendData(Encoding.UTF8.GetBytes($"{request.Method.ToUpperInvariant()} {request.Path.Value}\n"));
        hash.AppendData(IsJson(request.ContentType) && TryCanonicalize(body.ToArray(), out var canonical) ? canonical : body.ToArray());
        return hash.GetHashAndReset();
    }

    private static bool IsJson(string? contentType) =>
        contentType is not null
        && (contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) || contentType.Contains("+json", StringComparison.OrdinalIgnoreCase));

    private static bool TryCanonicalize(byte[] json, out byte[] canonical)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output))
            {
                Write(writer, document.RootElement);
            }

            canonical = output.ToArray();
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Not JSON, or JSON whose strings are not text: a lone surrogate escaped as \uD83D parses, but it cannot be written back (InvalidOperationException).
            // Either way it is hashed as it came, and the binding of the endpoint refuses it with a 400.
            canonical = [];
            return false;
        }
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
