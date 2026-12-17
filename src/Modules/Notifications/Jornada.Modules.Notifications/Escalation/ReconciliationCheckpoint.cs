using System.Text;
using System.Text.Json;
using Jornada.Modules.Attendance.Contracts;
using NodaTime.Text;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>
/// A checkpoint of the reconciliation as 06 ENT-MissingPunchReconciliation stores it (<c>InitialCheckpointJson</c>, <c>PeriodicCheckpointJson</c>,
/// <c>BackupCheckpointJson</c>; BLK-F1-021 part 21g-2): the position <c>(EscalatedAtUtc, OccurrenceId)</c> of the last occurrence a part processed, as
/// <c>{"escalatedAt":"…","occurrenceId":"…"}</c> and nothing else. An instant and an id: no personal data.
/// </summary>
internal static class ReconciliationCheckpoint
{
    /// <summary>The name of the instant of escalation.</summary>
    public const string EscalatedAt = "escalatedAt";

    /// <summary>The name of the occurrence.</summary>
    public const string OccurrenceId = "occurrenceId";

    /// <summary><paramref name="position"/> as it is stored: the instant in ISO 8601 (UTC) and the id in its <c>D</c> format.</summary>
    /// <param name="position">The position of the last occurrence processed.</param>
    public static string Write(EscalatedOccurrenceCursor position)
    {
        ArgumentNullException.ThrowIfNull(position);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(EscalatedAt, InstantPattern.ExtendedIso.Format(position.EscalatedAt));
            writer.WriteString(OccurrenceId, position.OccurrenceId.ToString("D"));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The position a stored checkpoint keeps; none when there is none.</summary>
    /// <param name="json">The stored checkpoint.</param>
    /// <exception cref="FormatException">It is not exactly an object with the two properties, each a string of its format.</exception>
    public static EscalatedOccurrenceCursor? Read(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2)
            {
                throw Malformed();
            }

            var escalatedAt = InstantPattern.ExtendedIso.Parse(Text(root, EscalatedAt));
            if (!escalatedAt.Success || !Guid.TryParseExact(Text(root, OccurrenceId), "D", out var occurrence))
            {
                throw Malformed();
            }

            return new EscalatedOccurrenceCursor(escalatedAt.Value, occurrence);
        }
        catch (JsonException exception)
        {
            throw new FormatException("A checkpoint of the reconciliation is not JSON.", exception);
        }
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Malformed();

    private static FormatException Malformed() =>
        new($"A checkpoint of the reconciliation is exactly {{\"{EscalatedAt}\": an instant, \"{OccurrenceId}\": an id}}.");
}
